using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace YostarDesktop {
 // One pipe per worker. A grant belongs to one request until release or confirmed process exit.
 internal sealed class DownloadCoordinator : IDisposable {
    internal const int Protocol=1;
    const int GlobalLimit=6, WorkerLimit=4;
    static readonly List<DownloadCoordinator> Jobs=new List<DownloadCoordinator>();
    static readonly List<Ticket> Waiting=new List<Ticket>();
    static readonly Stopwatch Clock=Stopwatch.StartNew();
    static readonly Dictionary<string,long> Hosts=new Dictionary<string,long>(), Services=new Dictionary<string,long>();
    sealed class Ticket {
        public DownloadCoordinator owner;
        public int id;
        public string host;
        public string[] origins;
    }
    sealed class Message {
        public string op,runId;
        public int id,protocol;
        public string host;
        public string[] origins;
        public long retryAfterMs;
        public long bytes;
        public string volume;
        public bool service;
    }
    readonly NamedPipeServerStream pipe;
    readonly Dictionary<int,Ticket> active=new Dictionary<int,Ticket>();
    readonly string runId;
    readonly bool preload;
    readonly string folder;
    string volume;
    long reserved;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetDiskFreeSpaceEx(string path,out long available,IntPtr total,IntPtr free);
    bool closed;
    StreamWriter writer;
    Task writes=Task.FromResult(0);

    internal DownloadCoordinator(string id,bool pre,string root){
        runId=id;
        preload=pre;
        folder=root;
        var security=new PipeSecurity();
        using(var user=WindowsIdentity.GetCurrent())
            security.AddAccessRule(new PipeAccessRule(user.User,PipeAccessRights.FullControl,AccessControlType.Allow));
        pipe=new NamedPipeServerStream("YostarDownload-"+id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,4096,4096,security);
        lock(Jobs)Jobs.Add(this);
        Task.Run((Func<Task>)Serve);
    }
    // Use the worker's volume identity for the preview as well as the binding reservation.
    internal static long? Available(string folder,string volume,DownloadCoordinator except=null){
        if(String.IsNullOrEmpty(volume))return null;
        lock(Jobs){
            long free;
            if(!GetDiskFreeSpaceEx(folder,out free,IntPtr.Zero,IntPtr.Zero))return null;
            foreach(var job in Jobs)
                if(job!=except && job.volume==volume)free-=job.reserved;
            return Math.Max(0,free);
        }
    }
    async Task Serve(){
        try{
            await Task.Factory.FromAsync(pipe.BeginWaitForConnection,pipe.EndWaitForConnection,null).ConfigureAwait(false);
            var json=new JavaScriptSerializer{MaxJsonLength=8192};
            var reader=new StreamReader(pipe,Encoding.UTF8);
            writer=new StreamWriter(pipe,new UTF8Encoding(false)){AutoFlush=true};
            bool ready=false;
            int lastId=0;
            while(true){
                string line=await reader.ReadLineAsync().ConfigureAwait(false);
                if(line==null)break;
                var msg=json.Deserialize<Message>(line);
                lock(Jobs){
                    if(closed)return;
                    if(!ready){
                        if(msg.op!="hello" || msg.protocol!=Protocol || msg.runId!=runId)return;
                        ready=true;
                        Reply(msg.id);
                    }else if(msg.op=="space"){
                        if(msg.bytes<0 || String.IsNullOrEmpty(msg.volume))return;
                        var available=Available(folder,msg.volume,this);
                        if(!available.HasValue)Reply(msg.id,0,false,"files");
                        else if(msg.bytes>available.Value)Reply(msg.id,0,false,"space",msg.bytes-available.Value);
                        else{volume=msg.volume;reserved=msg.bytes;Reply(msg.id);}
                    }else if(msg.op=="reduce"){
                        if(msg.bytes>=0 && msg.bytes<=reserved)reserved=msg.bytes;
                    }else if(msg.op=="restore" && msg.retryAfterMs>0){
                        // A restarted worker republishes still-active Retry-After deadlines.
                        Remember(msg.host,msg.origins,msg.retryAfterMs,msg.origins!=null);
                    }else if(msg.op=="release"){
                        Ticket grant;
                        if(msg.retryAfterMs>0 && active.TryGetValue(msg.id,out grant)){
                            Remember(grant.host,grant.origins,msg.retryAfterMs,msg.service);
                        }
                        active.Remove(msg.id);
                        Waiting.RemoveAll(t=>t.owner==this && t.id==msg.id);
                        Dispatch();
                    }else if(msg.op=="take" && msg.id>lastId && active.Count+Waiting.Count(t=>t.owner==this)<WorkerLimit){
                        lastId=msg.id;
                        Waiting.Add(new Ticket{owner=this,id=msg.id,host=msg.host??"",origins=msg.origins??new string[0]});
                        Dispatch();
                    }else return;
                }
            }
        }catch(Exception ex){
            if(!closed)DownloadDiagnostics.Write("queue","",runId,"warn","channel",ex.GetType().Name);
        }finally{
            // Losing the pipe cannot prove that an in-flight writer has stopped.
            lock(Jobs){closed=true; Waiting.RemoveAll(t=>t.owner==this);}
            pipe.Dispose();
        }
    }
    // Called under Jobs. Never block the scheduler on a reader or on the UI thread.
    void Reply(int id,long waitMs=0,bool service=false,string error=null,long shortfall=0){
        string line=new JavaScriptSerializer().Serialize(new{id,waitMs,service,error,shortfall});
        writes=writes.ContinueWith(_=>{
            try{writer.WriteLine(line);}
            catch(Exception){pipe.Dispose();}
        },TaskScheduler.Default);
    }
    static void Remember(string host,string[] origins,long milliseconds,bool service){
        var limits=service?Services:Hosts;
        long until=Clock.ElapsedMilliseconds+Math.Min(milliseconds,9007199254740991L);
        foreach(string key in service?origins:new[]{host})
            if(!String.IsNullOrEmpty(key))limits[key]=Math.Max(Deadline(limits,key),until);
    }
    static long Deadline(Dictionary<string,long> limits,string key){
        long until;
        if(!limits.TryGetValue(key,out until))return 0;
        if(until>Clock.ElapsedMilliseconds)return until;
        limits.Remove(key);
        return 0;
    }
    static void Dispatch(){
        while(Waiting.Count>0 && Jobs.Sum(j=>j.active.Count)<GlobalLimit){
            bool reserve=!Jobs.Any(j=>j.preload && j.active.Count>0);
            int i=Waiting.FindIndex(t=>t.owner.preload==reserve);
            if(i<0)i=0;
            var ticket=Waiting[i];
            Waiting.RemoveAt(i);
            long service=ticket.origins.Select(o=>Deadline(Services,o)).DefaultIfEmpty().Max();
            long host=Deadline(Hosts,ticket.host);
            long wait=Math.Max(service,host)-Clock.ElapsedMilliseconds;
            if(wait>0){
                ticket.owner.Reply(ticket.id,wait,service>=host);
                continue;
            }
            ticket.owner.active.Add(ticket.id,ticket);
            ticket.owner.Reply(ticket.id);
        }
    }
    public void Dispose(){
        lock(Jobs){
            closed=true;
            Waiting.RemoveAll(t=>t.owner==this);
            Jobs.Remove(this);
            Dispatch();
        }
        pipe.Dispose();
    }
 }
}
