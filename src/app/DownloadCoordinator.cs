using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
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
    sealed class Ticket {
        public DownloadCoordinator owner;
        public int id;
    }
    sealed class Message {
        public string op,runId;
        public int id,protocol;
    }
    readonly NamedPipeServerStream pipe;
    readonly HashSet<int> active=new HashSet<int>();
    readonly string runId;
    readonly bool preload;
    bool closed;
    StreamWriter writer;
    Task writes=Task.FromResult(0);

    internal DownloadCoordinator(string id,bool pre){
        runId=id;
        preload=pre;
        var security=new PipeSecurity();
        using(var user=WindowsIdentity.GetCurrent())
            security.AddAccessRule(new PipeAccessRule(user.User,PipeAccessRights.FullControl,AccessControlType.Allow));
        pipe=new NamedPipeServerStream("YostarDownload-"+id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,4096,4096,security);
        lock(Jobs)Jobs.Add(this);
        Task.Run((Func<Task>)Serve);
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
                    }else if(msg.op=="release"){
                        active.Remove(msg.id);
                        Waiting.RemoveAll(t=>t.owner==this && t.id==msg.id);
                        Dispatch();
                    }else if(msg.op=="take" && msg.id>lastId && active.Count+Waiting.Count(t=>t.owner==this)<WorkerLimit){
                        lastId=msg.id;
                        Waiting.Add(new Ticket{owner=this,id=msg.id});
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
    void Reply(int id){
        writes=writes.ContinueWith(_=>{
            try{writer.WriteLine("{\"id\":"+id+"}");}
            catch(Exception){pipe.Dispose();}
        },TaskScheduler.Default);
    }
    static void Dispatch(){
        while(Waiting.Count>0 && Jobs.Sum(j=>j.active.Count)<GlobalLimit){
            bool reserve=!Jobs.Any(j=>j.preload && j.active.Count>0);
            int i=Waiting.FindIndex(t=>t.owner.preload==reserve);
            if(i<0)i=0;
            var ticket=Waiting[i];
            Waiting.RemoveAt(i);
            ticket.owner.active.Add(ticket.id);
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
