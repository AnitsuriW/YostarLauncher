using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace YostarDesktop {
 public sealed class Transfer {
    public string state,reason,version,basis,filePath,runId,detail,progressWarning;
    public int percent,appliedLimitKb,protocol;
    public long seq,appliedLimitSeq,retryAt;
    public long? received,total,networkBytes,shortfall,requiredSpace,reuseBytes,downloadSize,movedBytes,cleanedBytes,cleanupDeferred;
    public string Budget {
        get {
            if(!requiredSpace.HasValue)return "";
            return L.F("预计下载 {0} · 可复用 {1} · 额外空间 {2}","ダウンロード {0} · 再利用 {1} · 追加容量 {2}",
                "Download {0} · Reuse {1} · Extra space {2}",FormatBytes(downloadSize??0),FormatBytes(reuseBytes??0),FormatBytes(requiredSpace.Value));
        }
    }
    public Dictionary<string,string> status;
    public bool IsLauncherInstaller;
    public bool exhausted;
    internal string PauseFile;
    internal CancellationTokenSource CancelSource;
    public double BytesPerSec;
    public bool CanPause {get{return state!="installing" && state!="pausing" && state!="verifying";}}
    public double Ratio {
        get {
            if(state=="installing" || state=="verifying")return 1.0;
            if(received.HasValue && total.HasValue && total.Value>0)
                return Math.Max(0.0,Math.Min(1.0,(double)received.Value/total.Value));
            return Math.Max(0.0,Math.Min(1.0,percent/100.0));
        }
    }
    public double? RemainingSeconds {
        get {
            if(state=="downloading" && BytesPerSec>1024.0 && received.HasValue && total.HasValue && total.Value>received.Value)
                return (total.Value-received.Value)/BytesPerSec;
            return null;
        }
    }
    public string CardTitle {
        get {
            if(IsLauncherInstaller){
                switch(state){
                    case "downloading":return L.T("正在下载官方启动器","公式ランチャーをダウンロード中","Downloading Official Launcher");
                    case "verifying":case "checking":return L.T("正在校验安装程序","インストーラーを検証中","Verifying Installer");
                    case "pausing":return L.T("正在暂停","一時停止中","Pausing");
                    case "paused":return L.T("下载已暂停","一時停止中","Download Paused");
                    default:return L.T("正在获取启动器链接","ランチャー情報を取得中","Fetching Launcher Info");
                }
            }
            switch(state){
                case "downloading":return L.T("正在下载","ダウンロード中","Downloading");
                case "waiting":
                    if(retryAt>0 && retryAt<=253402300799999L){
                        string local=DateTimeOffset.FromUnixTimeMilliseconds(retryAt).LocalDateTime.ToString("HH:mm:ss",CultureInfo.InvariantCulture);
                        return L.F("将在 {0} 重试","{0} に再試行","Retry at {0}",local);
                    }
                    return L.T("等待网络恢复","ネットワーク回復待ち","Waiting for Network");
                case "importing":return L.T("导入预下载资源","事前ダウンロードを適用中","Importing pre-download");
                case "checking":return L.T("校验文件中","ファイル確認中","Checking Files");
                case "installing":return L.T("正在安装","インストール中","Installing");
                case "pausing":return L.T("正在暂停","一時停止中","Pausing");
                case "paused":return L.T("下载已暂停","一時停止中","Download Paused");
                default:return L.T("正在连接","接続中","Connecting");
            }
        }
    }
    public string SizeText {
        get {
            if(state=="verifying")return L.T("正在校验 SHA-512","SHA-512 を検証中","Verifying SHA-512");
            if(received.HasValue && total.HasValue && total.Value>0)
                return String.Format("({0} / {1})",FormatBytes(received.Value),FormatBytes(total.Value));
            if(state=="checking")return L.T("正在核对本地文件","ローカルファイルを確認中","Verifying local files");
            if(state=="installing")return L.T("正在应用游戏文件","ゲームファイルを適用中","Applying game files");
            return "";
        }
    }
    public static string FormatBytes(long bytes) {
        if(bytes<0)return "0 B";
        if(bytes<1024L)return bytes+" B";
        if(bytes<1024L*1024L)return String.Format(CultureInfo.InvariantCulture,"{0:0.#} KB",bytes/1024.0);
        if(bytes<1024L*1024L*1024L)return String.Format(CultureInfo.InvariantCulture,"{0:0.#} MB",bytes/(1024.0*1024.0));
        double gb=bytes/(1024.0*1024.0*1024.0);
        return String.Format(CultureInfo.InvariantCulture,gb>=10.0?"{0:0.0} GB":"{0:0.00} GB",gb);
    }
    public static string FormatSpeed(double bytesPerSec) {
        if(bytesPerSec<=0.0 || Double.IsNaN(bytesPerSec) || Double.IsInfinity(bytesPerSec))return "-- MB/s";
        if(bytesPerSec<1024.0)return String.Format(CultureInfo.InvariantCulture,"{0:0} B/s",bytesPerSec);
        if(bytesPerSec<1024.0*1024.0)return String.Format(CultureInfo.InvariantCulture,"{0:0.#} KB/s",bytesPerSec/1024.0);
        if(bytesPerSec<1024.0*1024.0*1024.0)return String.Format(CultureInfo.InvariantCulture,"{0:0.#} MB/s",bytesPerSec/(1024.0*1024.0));
        return String.Format(CultureInfo.InvariantCulture,"{0:0.##} GB/s",bytesPerSec/(1024.0*1024.0*1024.0));
    }
    public static string FormatEta(double? seconds) {
        if(!seconds.HasValue || seconds.Value<0.0 || Double.IsNaN(seconds.Value) || Double.IsInfinity(seconds.Value))
            return "--:--:--";
        int s=(int)Math.Ceiling(Math.Min(359999.0,seconds.Value));
        return String.Format(CultureInfo.InvariantCulture,"{0:00}:{1:00}:{2:00}",s/3600,(s%3600)/60,s%60);
    }
    public string Label {
        get {
            switch(state){
                case "importing":return L.T("导入预下载资源","事前ダウンロードを適用中","Importing pre-download");
                case "checking":return L.F("检查文件 {0}%","ファイル確認中 {0}%","Checking {0}%",percent);
                case "verifying":return L.T("校验文件中","検証中","Verifying");
                case "downloading":return L.F("下载中 {0}%","ダウンロード中 {0}%","Downloading {0}%",percent);
                case "waiting":return L.F("等待网络 {0}%","再接続待ち {0}%","Waiting {0}%",percent);
                case "installing":return L.T("正在安装","インストール中","Installing");
                case "pausing":return L.T("正在暂停","一時停止中","Pausing");
                default:return L.T("正在连接","接続中","Connecting");
            }
        }
    }
    Stopwatch pauseTimer;
    int pauseRetries;
    internal static void SendPause(string file,string id){
        Store.Save(file,new{protocol=DownloadCoordinator.Protocol,runId=id,seq=1,op="pause"});
    }
    internal void RetryPause(){
        if(pauseTimer==null || pauseRetries>=2 || pauseTimer.ElapsedMilliseconds<2000)return;
        var ack=Store.Read<Transfer>(PauseFile+".ack");
        if(ack!=null && ack.protocol==DownloadCoordinator.Protocol && ack.runId==runId && ack.seq==1 && ack.state=="received"){
            pauseTimer=null;
            return;
        }
        pauseTimer.Restart();
        pauseRetries++;
        try{SendPause(PauseFile,runId);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public void Pause(){
        if(!CanPause)return;
        if(CancelSource!=null){
            state="pausing";
            BytesPerSec=0.0;
            try{CancelSource.Cancel();}catch(ObjectDisposedException){}
            return;
        }
        if(!String.IsNullOrEmpty(PauseFile)){
            try{
                SendPause(PauseFile,runId);
                pauseTimer=Stopwatch.StartNew();
                state="pausing";
                BytesPerSec=0.0;
            }catch(Exception ex){
                DownloadDiagnostics.Write("ui","","","warn","pause_write_failed",ex.Message);
            }
        }
    }
 }
 public sealed class OfficialLauncherPackage {
    public string version,fileName,downloadUrl,sha512;
    public long size;
 }
 internal sealed class TransferSpeedTracker {
    readonly Queue<KeyValuePair<double,long>> samples=new Queue<KeyValuePair<double,long>>();
    long lastTotal,lastBytes,lastReceived,lastLimitSeq;
    double lastSpeed,lastTime;
    public void Update(Transfer progress,double nowSeconds) {
        if(progress==null)return;
        if(progress.total.HasValue && progress.total.Value>0)lastTotal=progress.total.Value;
        if(progress.state=="installing"){
            samples.Clear();
            lastSpeed=0.0;
            progress.BytesPerSec=0.0;
            if(!progress.total.HasValue && lastTotal>0){
                progress.received=lastTotal;
                progress.total=lastTotal;
                progress.percent=100;
            }
            return;
        }
        if(progress.state!="downloading" || !progress.received.HasValue){
            samples.Clear();
            lastSpeed=0.0;
            progress.BytesPerSec=0.0;
            return;
        }
        long rec=progress.networkBytes??progress.received.Value;
        if(samples.Count>0 && (rec<lastBytes || progress.received.Value<lastReceived ||
            progress.appliedLimitSeq!=lastLimitSeq || nowSeconds-lastTime>10 || nowSeconds<lastTime)){
            samples.Clear();
            lastSpeed=0.0;
        }
        lastBytes=rec;
        lastReceived=progress.received.Value;
        lastLimitSeq=progress.appliedLimitSeq;
        lastTime=nowSeconds;
        samples.Enqueue(new KeyValuePair<double,long>(nowSeconds,rec));
        while(samples.Count>2 && nowSeconds-samples.Peek().Key>4.0)samples.Dequeue();
        var oldest=samples.Peek();
        double dt=nowSeconds-oldest.Key;
        long db=rec-oldest.Value;
        if(dt>=0.4)lastSpeed=db>0?db/dt:0.0;
        progress.BytesPerSec=lastSpeed;
    }
 }
 internal static class DownloadDiagnostics {
    static readonly object Sync=new object();
    const long MaxFileBytes=2L*1024L*1024L;
    const int MaxFiles=5;
    static readonly TimeSpan MaxAge=TimeSpan.FromDays(7);
    public static string LogFile {get{return Path.Combine(Store.Profile,"logs","download.log");}}
    public static string Sanitize(string value){
        if(String.IsNullOrEmpty(value))return "";
        string s=value;
        try{
            string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if(!String.IsNullOrEmpty(home))
                s=Regex.Replace(s,Regex.Escape(home),"<USER>",RegexOptions.IgnoreCase);
        }catch(Exception){}
        s=Regex.Replace(s,@"(https?://[^\s?""']+)\?[^\s""')>]+","$1?<redacted>",RegexOptions.IgnoreCase);
        s=Regex.Replace(s,@"(?i)\b(?:bearer\s+|(?:access_token|token|password|account|authorization|email)\s*[=:]\s*)[^\s,;]+","<redacted>");
        s=Regex.Replace(s,@"(?i)(?:\b[a-z]:[\\/]|\\\\)[^""'\r\n]*","<path>");
        return s.Length>500?s.Substring(0,500):s;
    }
    static void RotateIfNeeded(string logFile){
        try{
            var info=new FileInfo(logFile);
            string dir=Path.GetDirectoryName(logFile);
            DateTime cutoff=DateTime.UtcNow-MaxAge;
            if(Directory.Exists(dir)){
                foreach(string f in Directory.GetFiles(dir,"download.*.log")){
                    try{if(File.GetLastWriteTimeUtc(f)<cutoff)File.Delete(f);}catch(Exception){}
                }
            }
            if(!info.Exists || info.Length<MaxFileBytes)return;
            string oldest=Path.Combine(dir,"download."+(MaxFiles-1)+".log");
            if(File.Exists(oldest))File.Delete(oldest);
            for(int i=MaxFiles-2;i>=1;i--){
                string src=Path.Combine(dir,"download."+i+".log");
                string dst=Path.Combine(dir,"download."+(i+1)+".log");
                if(File.Exists(src))File.Move(src,dst);
            }
            File.Move(logFile,Path.Combine(dir,"download.1.log"));
        }catch(Exception){}
    }
    static readonly Queue<KeyValuePair<string,string>> Pending=new Queue<KeyValuePair<string,string>>();
    static bool draining;
    static void Drain(){
        for(;;){
            KeyValuePair<string,string> item;
            lock(Sync){
                if(Pending.Count==0){draining=false;return;}
                item=Pending.Dequeue();
            }
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(item.Key));
                RotateIfNeeded(item.Key);
                File.AppendAllText(item.Key,item.Value,new System.Text.UTF8Encoding(false));
            }catch(Exception){}
        }
    }
    public static void Write(string kind,string gameId,string runId,string state,string reason,string detail=null){
        try{
            string path=LogFile;
            var entry=new {
                ts=DateTimeOffset.Now.ToString("o",CultureInfo.InvariantCulture),kind=Sanitize(kind),
                game=Sanitize(gameId),runId=Sanitize(runId),state=Sanitize(state),
                reason=Sanitize(reason),detail=Sanitize(detail)
            };
            string line=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(entry)+Environment.NewLine;
            lock(Sync){
                if(Pending.Count>=256)Pending.Dequeue();
                Pending.Enqueue(new KeyValuePair<string,string>(path,line));
                if(!draining){draining=true;Task.Run((Action)Drain);}
            }
        }catch(Exception){}
    }
 }
 internal sealed class DirectoryLockHandle : IDisposable {
    readonly string key;
    readonly FileStream stream;
    readonly HashSet<string> activeKeys;
    bool disposed;
    public DirectoryLockHandle(string key,FileStream stream,HashSet<string> activeKeys){
        this.key=key;this.stream=stream;this.activeKeys=activeKeys;
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;
        try{if(stream!=null)stream.Dispose();}catch(Exception){}
        lock(activeKeys){activeKeys.Remove(key);}
    }
 }
 internal static partial class Store {
    static readonly HashSet<string> ActiveDirectoryLocks=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public static IDisposable AcquireDirectoryLock(string folder){
        if(String.IsNullOrWhiteSpace(folder))return null;
        string normalized;
        try{normalized=Path.GetFullPath(folder.Trim().Trim('"')).TrimEnd('\\','/').ToLowerInvariant();}
        catch(Exception){return null;}
        string hash;
        using(var sha=SHA256.Create()){
            hash=BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(normalized))).Replace("-","").ToLowerInvariant().Substring(0,24);
        }
        lock(ActiveDirectoryLocks){
            if(ActiveDirectoryLocks.Contains(hash))return null;
            ActiveDirectoryLocks.Add(hash);
        }
        FileStream fs=null;
        try{
            string localApp=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string lockDir=!String.IsNullOrEmpty(localApp)
                ? Path.Combine(localApp,"YostarLauncher","locks")
                : Path.Combine(Profile,"locks");
            Directory.CreateDirectory(lockDir);
            string lockFile=Path.Combine(lockDir,hash+".lock");
            fs=new FileStream(lockFile,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            return new DirectoryLockHandle(hash,fs,ActiveDirectoryLocks);
        }catch(Exception){
            if(fs!=null)try{fs.Dispose();}catch(Exception){}
            lock(ActiveDirectoryLocks){ActiveDirectoryLocks.Remove(hash);}
            return null;
        }
    }
    sealed class InstallReceipt {
        public string id,version,runId,state,basis,manifestHash,manifestDigest,root;
    }
    static void LogTransferResult(string kind,string gameId,string runId,Transfer result,int exitCode){
        if(!String.IsNullOrEmpty(result.progressWarning))
            DownloadDiagnostics.Write(kind,gameId,runId,"warn","progress_write_failed",result.progressWarning);
        DownloadDiagnostics.Write(kind,gameId,runId,result.state??"error",result.reason,
            "exit="+exitCode+" network="+result.networkBytes+" reuse="+result.reuseBytes+" moved="+result.movedBytes+" extra="+result.requiredSpace+
            " cleaned="+result.cleanedBytes+" deferred="+result.cleanupDeferred+(String.IsNullOrEmpty(result.detail)?"":" "+result.detail));
    }
    static bool IsTerminalState(string state){
        return state=="done" || state=="paused" || state=="error";
    }
    static Transfer ReadProgress(string result,string runId,long lastSeq,TransferSpeedTracker tracker,Stopwatch watch){
        var progress=Read<Transfer>(result);
        if(progress==null || progress.protocol!=DownloadCoordinator.Protocol || progress.runId!=runId ||
            progress.seq<=lastSeq || IsTerminalState(progress.state))return null;
        tracker.Update(progress,watch.Elapsed.TotalSeconds);
        return progress;
    }
    static Transfer ReadFinalResult(string resultPath,string expectedRunId=null){
        var finalObj=Read<Transfer>(resultPath+".final");
        if(finalObj!=null && finalObj.protocol==DownloadCoordinator.Protocol && finalObj.seq>0 && IsTerminalState(finalObj.state)){
            if(String.IsNullOrEmpty(expectedRunId) || String.Equals(finalObj.runId,expectedRunId,StringComparison.Ordinal))
                return finalObj;
        }
        var fallback=Read<Transfer>(resultPath);
        if(fallback!=null){
            if(fallback.state==null && fallback.status!=null && fallback.status.ContainsKey("startup"))
                return fallback;
            if(fallback.protocol==DownloadCoordinator.Protocol && fallback.seq>0 && IsTerminalState(fallback.state) &&
               (String.IsNullOrEmpty(expectedRunId) || String.Equals(fallback.runId,expectedRunId,StringComparison.Ordinal)))
                return fallback;
        }
        return null;
    }
    static void CleanupTransferFiles(params string[] exactFiles){
        foreach(var file in exactFiles){
            if(String.IsNullOrEmpty(file))continue;
            if(file.EndsWith(".pause",StringComparison.Ordinal))try{File.Delete(file+".ack");}catch(Exception){}
            try{if(File.Exists(file))File.Delete(file);}catch(Exception){}
        }
        if(exactFiles.Length>0 && !String.IsNullOrEmpty(exactFiles[0])){
            try{
                string dir=Path.GetDirectoryName(exactFiles[0]);
                string prefix=Path.GetFileName(exactFiles[0])+".";
                if(Directory.Exists(dir)){
                    foreach(var f in Directory.GetFiles(dir,prefix+"*.progress.new"))
                        try{File.Delete(f);}catch(Exception){}
                }
            }catch(Exception){}
        }
    }
    internal static bool HasCleanupMarkers(string stage){
        return (File.Exists(Path.Combine(stage,"owner.json")) && File.Exists(Path.Combine(stage,"last-receipt.json"))) ||
            File.Exists(Path.Combine(stage,"imports.json")) || File.Exists(Path.Combine(stage,"committed.json")) ||
            File.Exists(Path.Combine(stage,"pending-cleanup.json"));
    }
    static bool MatchesInstalled(Game g,string folder,InstallReceipt rec){
        if(rec==null || rec.id!=g.id || String.IsNullOrEmpty(rec.runId) || String.IsNullOrEmpty(rec.basis) ||
           String.IsNullOrEmpty(rec.manifestHash) || VersionNumber(rec.version)==null)return false;
        return PredownloadStore.MatchesManifest(g,folder,rec.version,rec.basis,rec.manifestDigest);
    }
    // Only a receipt for this install can turn a leftover import into cleanup-only work.
    internal static string CommittedRun(Game g,string folder,string expectedRun=null){
        string stage=Path.Combine(folder,".yostar-install");
        if(File.Exists(Path.Combine(stage,"journal.json")) || !File.Exists(Path.Combine(folder,"manifest.json")))return null;
        var local=g.Inspect(folder);
        if(local==null || VersionNumber(local.version)==null)return null;
        bool committing=File.Exists(Path.Combine(stage,"committed.json"));
        var rec=Read<InstallReceipt>(Path.Combine(stage,committing?"committed.json":"last-receipt.json"),64*1024*1024);
        if(rec==null || rec.version!=local.version || (expectedRun!=null && rec.runId!=expectedRun) ||
           (!committing && rec.state!="done") || !MatchesInstalled(g,folder,rec))return null;
        string target=Path.Combine(stage,"target.json");
        if(!committing && File.Exists(Path.Combine(stage,"owner.json")) && File.Exists(target)){
            var plan=Read<InstallReceipt>(target);
            if(plan==null || plan.id!=rec.id || plan.version!=rec.version || plan.basis!=rec.basis ||
               plan.manifestHash!=rec.manifestHash || plan.runId!=rec.runId)return null;
        }
        foreach(string name in new[]{"imports.json","pending-cleanup.json"}){
            string path=Path.Combine(stage,name);
            if(!File.Exists(path))continue;
            var marker=Read<InstallReceipt>(path,64*1024*1024);
            if(marker==null || marker.id!=rec.id || marker.runId!=rec.runId || marker.version!=rec.version ||
               (name=="imports.json" && (marker.basis!=rec.basis || marker.manifestHash!=rec.manifestHash ||
                   !String.Equals(marker.root,Path.GetFullPath(folder).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))))return null;
        }
        return rec.runId;
    }
    internal static bool InstallPending(Game g,string folder){
        string stage=Path.Combine(folder,".yostar-install");
        if(File.Exists(Path.Combine(stage,"journal.json")))return true;
        if(HasCleanupMarkers(stage))return CommittedRun(g,folder)==null;
        return File.Exists(Path.Combine(stage,"owner.json"));
    }
    static string VerifyCommittedAfterLostReceipt(Game g,string expectedRunId){
        if(String.IsNullOrEmpty(expectedRunId))return null;
        try{
            string stage=Path.Combine(g.Folder,".yostar-install");
            if(File.Exists(Path.Combine(stage,"journal.json")) || !File.Exists(Path.Combine(g.Folder,"manifest.json")))return null;
            var installed=g.Inspect(g.Folder);
            if(installed==null || String.IsNullOrEmpty(installed.version))return null;
            if(CommittedRun(g,g.Folder,expectedRunId)!=null)return installed.version;
        }catch(Exception){}
        return null;
    }
    internal static bool FinishInstalled(Game g,string folder,string version){
        string run=CommittedRun(g,folder);
        if(run==null || !IsProviderUpToDate(g))return false;
        string profile=Path.Combine(Profile,"install",g.id);
        string request=Path.Combine(profile,Guid.NewGuid().ToString("N")+".json"),result=request+".result";
        var start=Provider(g,profile,result);
        start.EnvironmentVariables["YOSTAR_INSTALL"]=request;
        Save(request,new{mode="finish",g.id,folder,version,commitRun=run,runId=run,
            protocol=DownloadCoordinator.Protocol,parent=Process.GetCurrentProcess().Id});
        try{
            using(var proc=Process.Start(start)){
                if(!proc.WaitForExit(60000)){
                    try{proc.Kill();}catch(Exception){}
                    WaitUntilProcessExited(proc,proc.Id,"cleanup",g.id,run);
                    return false;
                }
                var receipt=ReadFinalResult(result,run);
                return proc.ExitCode==0 && receipt!=null && receipt.state=="done" && receipt.version==version;
            }
        }finally{CleanupTransferFiles(result,request,result+".new",result+".final");}
    }
    static void AcknowledgeInstallReceipt(Game g,string expectedRunId){
        if(String.IsNullOrEmpty(expectedRunId))return;
        try{
            string stage=Path.Combine(g.Folder,".yostar-install");
            if(HasCleanupMarkers(stage))return;
            string recPath=Path.Combine(stage,"last-receipt.json");
            if(!File.Exists(recPath))return;
            var rec=Read<InstallReceipt>(recPath);
            if(rec!=null && rec.id==g.id && rec.state=="done" && rec.runId==expectedRunId){
                File.Delete(recPath);
                if(Directory.Exists(stage) && !Directory.EnumerateFileSystemEntries(stage).Any())
                    try{Directory.Delete(stage,false);}catch{}
            }
        }catch(Exception){}
    }
    static void WaitUntilProcessExited(Process proc,int pid,string kind,string gameId,string runId){
        bool loggedError=false;
        while(true){
            try{
                if(proc.HasExited)return;
                if(proc.WaitForExit(1000))return;
            }catch(Exception ex){
                if(!loggedError){
                    loggedError=true;
                    DownloadDiagnostics.Write(kind,gameId,runId,"warn","lingering_wait_failed",ex.Message);
                }
                if(pid>0){
                    try{
                        using(var check=Process.GetProcessById(pid)){
                            if(check.HasExited)return;
                        }
                    }catch(ArgumentException){
                        return;
                    }catch(Exception){}
                }
                Thread.Sleep(1000);
            }
        }
    }
    public static Version VersionNumber(string value) {
        Version v;
        if(value==null || !System.Text.RegularExpressions.Regex.IsMatch(value,@"\A[0-9]+(\.[0-9]+){1,3}\z") ||
           !Version.TryParse(value,out v))return null;
        return new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));
    }
    public static bool Newer(string latest,string local) {
        var remote=VersionNumber(latest);
        var installed=VersionNumber(local);
        return remote!=null && installed!=null && remote>installed;
    }
    static readonly HttpClient LauncherDownloadClient=CreateLauncherDownloadClient();
    static HttpClient CreateLauncherDownloadClient(){
        OperatorUpdate.EnsureTls();
        return new HttpClient(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){
            Timeout=TimeSpan.FromMinutes(30)
        };
    }
    static string YamlField(string yaml,string key) {
        var match=Regex.Match(yaml,"(?m)^"+key+@":[ \t]*([^\r\n#]+)");
        return match.Groups[1].Value.Trim().Trim('\'','"');
    }
    public static bool IsTrustedYostarUrl(string url){
        Uri uri;
        if(!Web(url) || !Uri.TryCreate(url,UriKind.Absolute,out uri))return false;
        return uri.IsDefaultPort && uri.Host.EndsWith(".yo-star.com",StringComparison.OrdinalIgnoreCase);
    }
    public static string ResolveLauncherFeedBase(Game g){
        if(g==null)return null;
        try{
            string yml=Path.Combine(g.LauncherFolder,"resources","app-update.yml");
            if(File.Exists(yml)){
                string raw=YamlField(File.ReadAllText(yml),"url");
                if(!String.IsNullOrEmpty(raw)){
                    string normalized=raw.TrimEnd('/')+"/";
                    if(IsTrustedYostarUrl(normalized))return normalized;
                }
            }
        }catch(Exception){}
        if(!String.IsNullOrWhiteSpace(g.launcherFeed)){
            string normalized=g.launcherFeed.Trim().TrimEnd('/')+"/";
            if(IsTrustedYostarUrl(normalized))return normalized;
        }
        return null;
    }
    public static OfficialLauncherPackage ParseLauncherLatestYaml(string yaml,string feedBaseUrl){
        if(String.IsNullOrWhiteSpace(yaml) || !IsTrustedYostarUrl(feedBaseUrl))return null;
        string version=YamlField(yaml,"version");
        if(VersionNumber(version)==null)return null;
        string rawPath=YamlField(yaml,"path");
        if(String.IsNullOrEmpty(rawPath)){
            var urlMatch=Regex.Match(yaml,@"(?m)^[ \t]*-[ \t]*url:[ \t]*([^\r\n#]+)");
            if(urlMatch.Success)rawPath=urlMatch.Groups[1].Value.Trim().Trim('\'','"');
        }
        if(String.IsNullOrWhiteSpace(rawPath) || rawPath.Contains("\\") || rawPath.Contains("..") || rawPath.Contains(":"))return null;
        if(rawPath.Any(c=>c<0x20))return null;
        Uri baseUri,resolved;
        if(!Uri.TryCreate(feedBaseUrl.TrimEnd('/')+"/",UriKind.Absolute,out baseUri))return null;
        if(!Uri.TryCreate(baseUri,rawPath,out resolved) || !IsTrustedYostarUrl(resolved.AbsoluteUri))return null;
        string fileName=Path.GetFileName(Uri.UnescapeDataString(resolved.AbsolutePath));
        if(String.IsNullOrWhiteSpace(fileName) || !fileName.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ||
           fileName.Contains("..") || fileName.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            return null;
        string sha512=YamlField(yaml,"sha512");
        if(String.IsNullOrEmpty(sha512)){
            var shaMatch=Regex.Match(yaml,@"(?m)^[ \t]+sha512:[ \t]*([^\r\n#]+)");
            if(shaMatch.Success)sha512=shaMatch.Groups[1].Value.Trim().Trim('\'','"');
        }
        if(String.IsNullOrEmpty(sha512))return null;
        try{
            var decoded=Convert.FromBase64String(sha512);
            if(decoded.Length!=64)return null;
        }catch(FormatException){return null;}
        long size=0;
        var sizeMatch=Regex.Match(yaml,@"(?m)^[ \t]*size:[ \t]*(\d+)");
        if(sizeMatch.Success)Int64.TryParse(sizeMatch.Groups[1].Value,out size);
        return new OfficialLauncherPackage{
            version=version,
            fileName=fileName,
            downloadUrl=resolved.AbsoluteUri,
            sha512=sha512,
            size=size
        };
    }
    public static bool VerifySha512Base64(string filePath,string expectedBase64){
        if(String.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || String.IsNullOrWhiteSpace(expectedBase64))return false;
        string clean=expectedBase64.Trim();
        try{
            if(Convert.FromBase64String(clean).Length!=64)return false;
        }catch(FormatException){return false;}
        using(var sha=SHA512.Create())
        using(var stream=File.OpenRead(filePath)){
            string actual=Convert.ToBase64String(sha.ComputeHash(stream));
            return String.Equals(actual,clean,StringComparison.Ordinal);
        }
    }
    static async Task<HttpResponseMessage> SendTrustedYostarAsync(string url,long rangeFrom,HttpCompletionOption option,CancellationToken ct){
        string current=url;
        for(int hop=0;hop<=5;hop++){
            if(!IsTrustedYostarUrl(current))throw new InvalidDataException("Untrusted download host");
            using(var req=new HttpRequestMessage(HttpMethod.Get,current)){
                req.Headers.TryAddWithoutValidation("User-Agent",SelfUpdater.UserAgent);
                if(rangeFrom>0)req.Headers.Range=new RangeHeaderValue(rangeFrom,null);
                var resp=await LauncherDownloadClient.SendAsync(req,option,ct).ConfigureAwait(false);
                int code=(int)resp.StatusCode;
                if(code==301 || code==302 || code==303 || code==307 || code==308){
                    var loc=resp.Headers.Location;
                    Uri baseUri=new Uri(current);
                    resp.Dispose();
                    if(loc==null)throw new InvalidDataException("Redirect missing location");
                    current=(loc.IsAbsoluteUri?loc:new Uri(baseUri,loc)).AbsoluteUri;
                    continue;
                }
                return resp;
            }
        }
        throw new InvalidDataException("Too many redirects");
    }
    public static async Task<OfficialLauncherPackage> FetchOfficialLauncherPackage(Game g,CancellationToken ct,Func<string,CancellationToken,Task<string>> fetchYaml=null){
        string feedBase=ResolveLauncherFeedBase(g);
        if(feedBase==null)throw new InvalidOperationException("Missing official launcher feed URL");
        string feedUrl=feedBase+"latest.yml";
        string yaml;
        if(fetchYaml!=null){
            yaml=await fetchYaml(feedUrl,ct).ConfigureAwait(false);
        }else{
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                using(var resp=await SendTrustedYostarAsync(feedUrl,0,HttpCompletionOption.ResponseContentRead,timeout.Token).ConfigureAwait(false)){
                    if(!resp.IsSuccessStatusCode)throw new HttpRequestException("HTTP "+(int)resp.StatusCode);
                    yaml=await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
        }
        var pkg=ParseLauncherLatestYaml(yaml,feedBase);
        if(pkg==null)throw new InvalidDataException("Invalid official launcher latest.yml");
        return pkg;
    }
    public static async Task CheckLauncher(Game g) {
        g.LauncherLatest=null;
        if(!g.HasOfficialLauncher){
            g.LauncherStatus=L.T("检查中","確認中","Checking");
            try{
                var pkg=await FetchOfficialLauncherPackage(g,CancellationToken.None);
                g.LauncherLatest=pkg.version;
                g.LauncherStatus=L.F("未安装  ·  最新 {0}","未インストール  ·  最新 {0}","Not Installed  ·  Latest {0}",pkg.version);
            }catch(Exception){
                g.LauncherStatus=L.T("未安装","未インストール","Not Installed");
            }
            return;
        }
        g.LauncherStatus=L.T("检查中","確認中","Checking");
        try {
            var info=FileVersionInfo.GetVersionInfo(g.LauncherExe);
            string local=String.Format("{0}.{1}.{2}",info.FileMajorPart,info.FileMinorPart,info.FileBuildPart);
            string feedBase=ResolveLauncherFeedBase(g);
            if(feedBase==null)throw new InvalidDataException();
            string feed=feedBase+"latest.yml";
            var latest=YamlField(await Client.GetStringAsync(feed),"version");
            if(VersionNumber(latest)==null)throw new InvalidDataException();
            g.LauncherStatus=local;
            if(Newer(latest,local)){
                g.LauncherLatest=latest;
                g.LauncherStatus+="  →  "+latest;
            } else g.LauncherStatus+=L.T("  ·  已是最新","  ·  最新","  ·  Up to date");
        } catch(Exception){g.LauncherStatus=L.T("检查失败","確認失敗","Check failed");}
    }
    public static string InstallError(string reason) {
        if(!String.IsNullOrEmpty(reason) && reason.StartsWith("startup:",StringComparison.Ordinal))
            return L.F("下载组件启动或运行异常（{0}），请重试","ダウンロードコンポーネント異常（{0}）。再試行してください。","Download component error ({0}). Please retry.",reason.Substring(8));
        switch(reason){
            case "recovery":return L.T("恢复记录损坏。再次点击重试将隔离损坏记录并重新校验文件。","復旧記録が破損しています。再試行で記録を隔離し、再検証します。","Recovery log damaged. Retry to isolate it and recheck files.");
            case "exhausted":return L.T("本轮重试次数已用完，断点已保留。再次点击重试可开启新一轮。","再試行回数の上限です。再試行で保存済みの位置から再開できます。","Retry limit reached. Retry to start a new round from saved progress.");
            case "receipt":return L.T("无法确认本次安装结果，请重新核验游戏文件。","インストール結果を確認できません。ファイルを再確認してください。","Installation result unknown. Verify the game files.");
            case "files":return L.T("游戏文件操作失败，请检查安装目录。","ゲームファイルの操作に失敗しました。","Game file operation failed. Check the installation folder.");
            case "space":return L.T("磁盘空间不足","ディスク容量が不足しています。","Insufficient disk space.");
            case "checksum":return L.T("文件校验失败，请重试","ファイルの整合性チェックに失敗しました。再試行してください。","File checksum verification failed. Please retry.");
            case "path":case "occupied":return L.T("安装目录冲突，请选择其他目录","インストール先が競合しています。別のフォルダを選択してください。","Installation folder conflict. Please choose another folder.");
            case "version":return L.T("官方启动配置已变化，请检查更新","公式起動設定が変更されました。更新を確認してください。","Official launch configuration changed. Please check for updates.");
            case "unavailable":return L.T("下载地址已失效，请重新检查更新。","ダウンロード先が無効です。更新を再確認してください。","Download URL expired. Check for updates again.");
            case "size":return L.T("下载文件大小与清单不符，请重试。","ファイルサイズが一致しません。再試行してください。","Unexpected download size. Please retry.");
            case "manifest":return L.T("官方文件清单无效","公式ファイルマニフェストが無効です。","Invalid official file manifest.");
            case "locked":return L.T("已有下载任务正在运行","別のダウンロードタスクが実行中です。","Another download task is already running.");
            case "access":return L.T("文件被占用或目录不可写","ファイルが使用中かフォルダに書き込めません。","File in use or directory is not writable.");
            case "cache_conflict":return L.T("预下载缓存目录存在冲突或归属不明，请手动检查 .predownload 目录","事前ダウンロードキャッシュが競合しています。.predownload フォルダを確認してください。","Pre-download cache directory conflict detected. Please check the .predownload folder.");
            case "provider":return L.T("下载组件未就绪，请重试或检查官方启动器","ダウンロードコンポーネントの準備ができていません。再試行してください。","Download component is not ready. Please retry or check the official launcher.");
            case "rate_limit":return L.T("服务器限流中，请稍后再试","サーバーが混み合っています。しばらくしてから再試行してください。","Server is rate-limiting requests. Please try again later.");
            case "network":return L.T("下载未完成，请检查网络后重试","ダウンロードが完了しませんでした。ネットワークを確認して再試行してください。","Download incomplete. Check your network and retry.");
            default:return L.T("下载未完成，请重试。","ダウンロードが完了しませんでした。","Download incomplete. Please retry.");
        }
    }
    public static async Task<Transfer> InstallGame(Game g,Action changed,Action onLingeringExited=null) {
        if(g.LauncherRunning() || g.MaintenanceBusy)return new Transfer{state="error",reason="locked"};
        var dirLock=AcquireDirectoryLock(g.Folder);
        if(dirLock==null){
            DownloadDiagnostics.Write("formal",g.id,"","error","locked","directory lock busy");
            return new Transfer{state="error",reason="locked"};
        }
        var profile=Path.Combine(Profile,"install",g.id);
        string runId=Guid.NewGuid().ToString("N");
        string request=Path.Combine(profile,runId+".json");
        string result=request+".result",pause=request+".pause";
        DownloadCoordinator coordinator=null;
        Process proc=null;
        Transfer returnResult=null;
        Exception pendingError=null;
        try {
            var start=Provider(g,profile,result);
            start.EnvironmentVariables["YOSTAR_INSTALL"]=request;
            coordinator=new DownloadCoordinator(runId,false,g.Folder);
            Save(request,new {g.id,g.exe,g.args,g.process,folder=g.Folder,runId,protocol=DownloadCoordinator.Protocol,
                expectedVersion=g.Current.game.game_latest_version,expectedBasis=g.Current.game.game_latest_file_path,
                moveCache=Environment.GetEnvironmentVariable("YOSTAR_COPY_CACHE_ONLY")!="1",
                retryRun=g.ExhaustedInstallRun,parent=Process.GetCurrentProcess().Id});
            g.Transfer=new Transfer{PauseFile=pause,runId=runId};
            var watch=Stopwatch.StartNew();
            var tracker=new TransferSpeedTracker();
            long lastSeq=0;
            string lastLoggedState="";
            DownloadDiagnostics.Write("formal",g.id,runId,"start","",null);
            try{changed();}catch(Exception){}
            proc=Process.Start(start);
            if(proc==null)throw new InvalidOperationException("Failed to start download process");
            while(!proc.HasExited){
                await Task.Delay(350);
                if(g.Transfer.state=="pausing"){
                    if(!proc.HasExited)g.Transfer.RetryPause();
                    continue;
                }
                var progress=await Task.Run(()=>ReadProgress(result,runId,lastSeq,tracker,watch));
                if(progress==null || g.Transfer.runId!=runId || g.Transfer.state=="pausing")continue;
                lastSeq=progress.seq;
                progress.PauseFile=pause;
                g.Transfer=progress;
                if(progress.state!=lastLoggedState){
                    lastLoggedState=progress.state??"";
                    DownloadDiagnostics.Write("formal",g.id,runId,lastLoggedState,progress.reason,progress.percent+"%");
                }
                try{changed();}catch(Exception){}
            }
            var finalResult=proc.ExitCode==3?new Transfer{state="error",reason="locked"}:(await Task.Run(()=>ReadFinalResult(result,runId))??new Transfer{state="error"});
            if(finalResult.state==null && finalResult.status!=null && finalResult.status.ContainsKey("startup")){
                finalResult.state="error";
                finalResult.reason="startup:"+finalResult.status["startup"];
            }
            if(finalResult.state=="error" && String.IsNullOrEmpty(finalResult.reason)){
                string version=VerifyCommittedAfterLostReceipt(g,runId);
                if(version!=null)finalResult=new Transfer{state="done",version=version,runId=runId};
                else finalResult.reason="receipt";
            }
            if(finalResult.state=="done"){
                var installed=g.Inspect(g.Folder);
                if(installed==null || installed.version!=finalResult.version ||
                   await Task.Run(()=>CommittedRun(g,g.Folder,runId))==null)
                    finalResult=new Transfer{state="error",reason="receipt"};
            }
            LogTransferResult("formal",g.id,runId,finalResult,proc.ExitCode);
            g.ExhaustedInstallRun=finalResult.exhausted?runId:null;
            if(finalResult.exhausted && finalResult.reason=="network")finalResult.reason="exhausted";
            if(finalResult.state=="paused" && g.Transfer!=null)
                g.LastTransfer=new Transfer{state="paused",percent=g.Transfer.percent,received=g.Transfer.received,total=g.Transfer.total};
            else if(finalResult.state=="done"){
                g.LastTransfer=null;
                AcknowledgeInstallReceipt(g,runId);
            }
            returnResult=finalResult;
        } catch(Exception ex) {
            pendingError=ex;
        }
        bool exited=true;
        if(proc!=null){
            exited=false;
            try{
                if(proc.HasExited){
                    exited=true;
                } else {
                    try{Transfer.SendPause(pause,runId);}catch(Exception){}
                    exited=await Task.Run(()=>{
                        if(proc.WaitForExit(5000))return true;
                        return proc.WaitForExit(5000);
                    }).ConfigureAwait(false);
                    if(!exited)
                        DownloadDiagnostics.Write("formal",g.id,runId,"warn","child_still_running","lock held until exit");
                }
            }catch(Exception ex){
                DownloadDiagnostics.Write("formal",g.id,runId,"warn","wait_exit_failed",ex.Message);
            }
            if(exited)try{proc.Dispose();}catch(Exception){}
        }
        g.LingeringInstall=!exited;
        g.Transfer=null;
        if(exited){
            if(coordinator!=null)coordinator.Dispose();
            CleanupTransferFiles(result,request,pause,result+".new",result+".final");
            dirLock.Dispose();
        } else {
            var lingeringProc=proc;
            var lingeringLock=dirLock;
            int lingeringPid=0;
            try{lingeringPid=lingeringProc.Id;}catch{}
            var _=Task.Run(()=>{
                WaitUntilProcessExited(lingeringProc,lingeringPid,"formal",g.id,runId);
                coordinator.Dispose();
                try{lingeringProc.Dispose();}catch(Exception){}
                CleanupTransferFiles(result,request,pause,result+".new",result+".final");
                lingeringLock.Dispose();
                g.LingeringInstall=false;
                if(onLingeringExited!=null)try{onLingeringExited();}catch(Exception){}
            });
        }
        if(pendingError!=null)throw pendingError;
        return returnResult;
    }
    static void SendLimit(PredownloadRuntime rt){
        Save(rt.LimitFile,new{protocol=DownloadCoordinator.Protocol,runId=rt.RunId,op="limit",seq=rt.PendingLimitSeq,kb=rt.PendingLimitKb});
    }
    public static bool UpdatePredownloadSpeedLimit(Game g,int speedLimitKb){
        if(g==null || g.Predownload==null || String.IsNullOrEmpty(g.Predownload.LimitFile))return false;
        var rt=g.Predownload;
        if(rt.Transfer==null || rt.Transfer.state=="pausing")return false;
        try{
            Interlocked.Increment(ref rt.PendingLimitSeq);
            rt.PendingLimitKb=speedLimitKb>0?PredownloadStore.ClampSpeedLimit(speedLimitKb):0;
            rt.LimitRetries=0;
            rt.LimitTimer=Stopwatch.StartNew();
            SendLimit(rt);
            return true;
        }catch(Exception ex){
            DownloadDiagnostics.Write("predownload",g.id,"","warn","limit_write_failed",ex.Message);
            return false;
        }
    }
    public static async Task<bool> PausePredownloadAndWaitAsync(Game g){
        if(g==null || g.Predownload==null || !g.Predownload.Active)return true;
        var transfer=g.Predownload.Transfer;
        if(transfer!=null){
            try{transfer.Pause();}catch{}
        }
        for(int i=0;i<60;i++){
            if(!g.Predownload.Active)return true;
            await Task.Delay(150);
        }
        return !g.Predownload.Active;
    }
    public static async Task<PredownloadPlan> PlanPredownloadAsync(Game g,PreloadData target,CancellationToken ct){
        if(g==null || target==null || !g.HasProvider)return null;
        var profile=Path.Combine(Profile,"predownload-plan",g.id);
        string runId=Guid.NewGuid().ToString("N");
        string request=Path.Combine(profile,runId+".json");
        string result=request+".result";
        var start=Provider(g,profile,result);
        start.EnvironmentVariables["YOSTAR_PREDOWNLOAD"]=request;
        Save(request,new{
            mode="plan",
            protocol=DownloadCoordinator.Protocol,
            g.id,
            folder=g.Folder,
            version=target.version,
            basis=target.basis,
            descriptionUrl=target.description_url??"",
            runId,
            parent=Process.GetCurrentProcess().Id
        });
        try{
            using(var proc=Process.Start(start)){
                if(proc==null)return null;
                while(!proc.HasExited){
                    if(ct.IsCancellationRequested){
                        try{proc.Kill();}catch{}
                        await Task.Run(()=>WaitUntilProcessExited(proc,proc.Id,"plan",g.id,runId)).ConfigureAwait(false);
                        return null;
                    }
                    await Task.Delay(200).ConfigureAwait(false);
                }
                var plan=Read<PredownloadPlan>(result+".final")??Read<PredownloadPlan>(result);
                if(plan==null || plan.protocol!=DownloadCoordinator.Protocol || plan.seq<=0 || plan.runId!=runId ||
                   (plan.state=="plan" && (plan.version!=target.version || plan.basis!=target.basis)))
                    return new PredownloadPlan{state="error",reason=proc.ExitCode==3?"locked":"receipt"};
                return plan;
            }
        }catch(Exception){
            return null;
        }finally{
            CleanupTransferFiles(result,request,result+".new",result+".final");
        }
    }
    public static async Task<Transfer> RunPredownloadAsync(Game g,PreloadData target,PredownloadPlan approved,int speedLimitKb,Action changed,Action onLingeringExited=null,Action onStarted=null){
        if(g.LauncherRunning() || g.MaintenanceBusy)return new Transfer{state="error",reason="locked"};
        var dirLock=AcquireDirectoryLock(g.Folder);
        if(dirLock==null){
            DownloadDiagnostics.Write("predownload",g.id,"","error","locked","directory lock busy");
            return new Transfer{state="error",reason="locked"};
        }
        var profile=Path.Combine(Profile,"predownload-run",g.id);
        string runId=Guid.NewGuid().ToString("N");
        string request=Path.Combine(profile,runId+".json");
        string result=request+".result",pause=request+".pause",limit=request+".limit";
        DownloadCoordinator coordinator=null;
        Process proc=null;
        Transfer returnResult=null;
        Exception pendingError=null;
        try{
            var start=Provider(g,profile,result);
            start.EnvironmentVariables["YOSTAR_PREDOWNLOAD"]=request;
            coordinator=new DownloadCoordinator(runId,true,g.Folder);
            Save(request,new{
                mode="download",approved,
                retryRun=g.Predownload.ExhaustedRun,
                protocol=DownloadCoordinator.Protocol,
                g.id,
                folder=g.Folder,
                version=target.version,
                basis=target.basis,
                descriptionUrl=target.description_url??"",
                speedLimitKb=speedLimitKb>0?PredownloadStore.ClampSpeedLimit(speedLimitKb):0,
                runId,
                parent=Process.GetCurrentProcess().Id
            });
            g.Predownload.AppliedLimitSeq=g.Predownload.PendingLimitSeq=0;
            g.Predownload.AppliedLimitKb=speedLimitKb;
            g.Predownload.RunId=runId;
            g.Predownload.LimitFile=limit;
            g.Predownload.ActiveVersion=target.version;
            g.Predownload.ActiveBasis=target.basis;
            g.Predownload.Status="checking";
            g.Predownload.ErrorReason=null;
            g.Predownload.Transfer=new Transfer{state="checking",PauseFile=pause,version=target.version,runId=runId};
            var watch=Stopwatch.StartNew();
            var tracker=new TransferSpeedTracker();
            long lastSeq=0;
            string lastLoggedState="";
            DownloadDiagnostics.Write("predownload",g.id,runId,"start","",target.version);
            if(changed!=null)try{changed();}catch(Exception){}
            proc=Process.Start(start);
            if(proc==null)throw new InvalidOperationException("Failed to start predownload process");
            if(onStarted!=null)onStarted();
            while(!proc.HasExited){
                await Task.Delay(350);
                var rt=g.Predownload;
                if(rt.Transfer.state=="pausing"){
                    if(!proc.HasExited)rt.Transfer.RetryPause();
                    continue;
                }
                if(rt.PendingLimitSeq>rt.AppliedLimitSeq){
                    var ack=await Task.Run(()=>Read<Transfer>(limit+".ack"));
                    if(rt.RunId!=runId || rt.Transfer.state=="pausing")continue;
                    if(ack!=null && ack.protocol==DownloadCoordinator.Protocol && ack.runId==runId && ack.state=="applied" &&
                        ack.seq==rt.PendingLimitSeq && ack.appliedLimitSeq==ack.seq && ack.appliedLimitKb==rt.PendingLimitKb){
                        g.Predownload.AppliedLimitSeq=ack.appliedLimitSeq;
                        g.Predownload.AppliedLimitKb=ack.appliedLimitKb;
                        if(changed!=null)try{changed();}catch(Exception){}
                    }else if(!proc.HasExited && rt.LimitRetries<2 && rt.LimitTimer!=null && rt.LimitTimer.ElapsedMilliseconds>=2000){
                        rt.LimitTimer.Restart();
                        rt.LimitRetries++;
                        try{SendLimit(rt);}catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                }
                var progress=await Task.Run(()=>ReadProgress(result,runId,lastSeq,tracker,watch));
                if(progress==null || rt.Transfer.runId!=runId || rt.Transfer.state=="pausing")continue;
                lastSeq=progress.seq;
                progress.PauseFile=pause;
                g.Predownload.Transfer=progress;
                g.Predownload.Status=(progress.state=="downloading" || progress.state=="waiting")?"downloading":"checking";
                if(progress.received.HasValue)g.Predownload.LastReceived=progress.received.Value;
                if(progress.total.HasValue)g.Predownload.LastTotal=progress.total.Value;
                if(progress.appliedLimitSeq>=g.Predownload.AppliedLimitSeq && progress.appliedLimitSeq<=g.Predownload.PendingLimitSeq){
                    g.Predownload.AppliedLimitSeq=progress.appliedLimitSeq;
                    g.Predownload.AppliedLimitKb=progress.appliedLimitKb;
                }
                if(progress.state!=lastLoggedState){
                    lastLoggedState=progress.state??"";
                    DownloadDiagnostics.Write("predownload",g.id,runId,lastLoggedState,progress.reason,progress.percent+"%");
                }
                if(changed!=null)try{changed();}catch(Exception){}
            }
            var finalResult=proc.ExitCode==3?new Transfer{state="error",reason="locked"}:(await Task.Run(()=>ReadFinalResult(result,runId))??new Transfer{state="error"});
            if(finalResult.state==null && finalResult.status!=null && finalResult.status.ContainsKey("startup")){
                finalResult.state="error";
                finalResult.reason="startup:"+finalResult.status["startup"];
            }
            if(finalResult.state=="error" && String.IsNullOrEmpty(finalResult.reason)){
                finalResult.reason="receipt";
                if(proc.ExitCode==4){
                    var plan=await PlanPredownloadAsync(g,target,CancellationToken.None);
                    if(plan!=null && plan.state=="plan" && (plan.complete || plan.noDownloadRequired))
                        finalResult=new Transfer{state="done",version=target.version,basis=target.basis,runId=runId};
                }
            }
            if(finalResult.state=="done" && (finalResult.version!=target.version || finalResult.basis!=target.basis))
                finalResult=new Transfer{state="error",reason="receipt"};
            LogTransferResult("predownload",g.id,runId,finalResult,proc.ExitCode);
            g.Predownload.ExhaustedRun=finalResult.exhausted?runId:null;
            if(finalResult.exhausted && finalResult.reason=="network")finalResult.reason="exhausted";
            if(finalResult.received.HasValue)g.Predownload.LastReceived=finalResult.received.Value;
            if(finalResult.total.HasValue)g.Predownload.LastTotal=finalResult.total.Value;
            returnResult=finalResult;
        }catch(Exception ex){
            pendingError=ex;
        }
        bool exited=true;
        if(proc!=null){
            exited=false;
            try{
                if(proc.HasExited){
                    exited=true;
                } else {
                    try{Transfer.SendPause(pause,runId);}catch(Exception){}
                    exited=await Task.Run(()=>{
                        if(proc.WaitForExit(5000))return true;
                        return proc.WaitForExit(5000);
                    }).ConfigureAwait(false);
                    if(!exited)
                        DownloadDiagnostics.Write("predownload",g.id,runId,"warn","child_still_running","lock held until exit");
                }
            }catch(Exception ex){
                DownloadDiagnostics.Write("predownload",g.id,runId,"warn","wait_exit_failed",ex.Message);
            }
            if(exited)try{proc.Dispose();}catch(Exception){}
        }
        g.Predownload.Lingering=!exited;
        g.Predownload.Transfer=null;
        g.Predownload.LimitFile=null;
        if(exited){
            if(coordinator!=null)coordinator.Dispose();
            CleanupTransferFiles(result,request,pause,limit,limit+".new",limit+".ack",result+".new",result+".final");
            dirLock.Dispose();
        } else {
            var lingeringProc=proc;
            var lingeringLock=dirLock;
            int lingeringPid=0;
            try{lingeringPid=lingeringProc.Id;}catch{}
            var _=Task.Run(()=>{
                WaitUntilProcessExited(lingeringProc,lingeringPid,"predownload",g.id,runId);
                coordinator.Dispose();
                try{lingeringProc.Dispose();}catch(Exception){}
                CleanupTransferFiles(result,request,pause,limit,limit+".new",limit+".ack",result+".new",result+".final");
                lingeringLock.Dispose();
                g.Predownload.Lingering=false;
                if(onLingeringExited!=null)try{onLingeringExited();}catch(Exception){}
            });
        }
        if(pendingError!=null)throw pendingError;
        return returnResult;
    }
    static bool IsDiskFull(IOException ex){
        int code=ex.HResult & 0xFFFF;
        return code==0x70 || code==0x27;
    }
    public static async Task<Transfer> DownloadOfficialLauncher(
        Game g,Action changed,string downloadDir=null,
        Func<string,CancellationToken,Task<string>> fetchYaml=null,
        Func<string,long,CancellationToken,Task<HttpResponseMessage>> requester=null){
        downloadDir=downloadDir??Path.Combine(Root,"work","downloads");
        var cts=new CancellationTokenSource();
        long received=0,total=0;
        string partPath=null;
        g.Transfer=new Transfer{state="connecting",IsLauncherInstaller=true,CancelSource=cts};
        var watch=Stopwatch.StartNew();
        var tracker=new TransferSpeedTracker();
        try{
            if(changed!=null)changed();
            var pkg=await FetchOfficialLauncherPackage(g,cts.Token,fetchYaml).ConfigureAwait(false);
            Directory.CreateDirectory(downloadDir);
            string targetPath=Path.Combine(downloadDir,pkg.fileName);
            partPath=targetPath+".part";
            if(File.Exists(targetPath)){
                g.Transfer=new Transfer{state="verifying",percent=100,received=pkg.size>0?(long?)pkg.size:null,total=pkg.size>0?(long?)pkg.size:null,IsLauncherInstaller=true,CancelSource=cts};
                if(changed!=null)changed();
                bool ok=await Task.Run(()=>VerifySha512Base64(targetPath,pkg.sha512)).ConfigureAwait(false);
                if(ok){
                    g.LastTransfer=null;
                    return new Transfer{state="done",version=pkg.version,filePath=targetPath,IsLauncherInstaller=true};
                }
                try{File.Delete(targetPath);}catch(IOException){}
            }
            long existing=File.Exists(partPath)?new FileInfo(partPath).Length:0;
            if(pkg.size>0 && existing>pkg.size){
                try{File.Delete(partPath);}catch(IOException){}
                existing=0;
            }
            total=pkg.size;
            received=existing;
            if(pkg.size==0 || existing<pkg.size){
                using(var resp=requester!=null
                    ? await requester(pkg.downloadUrl,existing,cts.Token).ConfigureAwait(false)
                    : await SendTrustedYostarAsync(pkg.downloadUrl,existing,HttpCompletionOption.ResponseHeadersRead,cts.Token).ConfigureAwait(false)){
                    FileMode mode;
                    if(resp.StatusCode==HttpStatusCode.PartialContent && existing>0){
                        var cr=resp.Content.Headers.ContentRange;
                        if(cr==null || !cr.From.HasValue || cr.From.Value!=existing)
                            return new Transfer{state="error",reason="network",IsLauncherInstaller=true};
                        mode=FileMode.Append;
                        if(total<=0 && cr.Length.HasValue)total=cr.Length.Value;
                        else if(total<=0 && resp.Content.Headers.ContentLength.HasValue)total=existing+resp.Content.Headers.ContentLength.Value;
                    }else if(resp.StatusCode==HttpStatusCode.OK){
                        existing=0;
                        received=0;
                        mode=FileMode.Create;
                        if(total<=0 && resp.Content.Headers.ContentLength.HasValue)total=resp.Content.Headers.ContentLength.Value;
                    }else{
                        return new Transfer{state="error",reason="network",IsLauncherInstaller=true};
                    }
                    var buffer=new byte[65536];
                    double lastReport=-1.0;
                    using(var src=await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using(var dst=new FileStream(partPath,mode,FileAccess.Write,FileShare.None,65536,true)){
                        while(true){
                            cts.Token.ThrowIfCancellationRequested();
                            int read=await src.ReadAsync(buffer,0,buffer.Length,cts.Token).ConfigureAwait(false);
                            if(read<=0)break;
                            await dst.WriteAsync(buffer,0,read,cts.Token).ConfigureAwait(false);
                            received+=read;
                            if(pkg.size>0 && received>pkg.size)
                                return new Transfer{state="error",reason="network",IsLauncherInstaller=true};
                            double now=watch.Elapsed.TotalSeconds;
                            if(now-lastReport>=0.18 || (total>0 && received==total)){
                                lastReport=now;
                                int pct=total>0?(int)Math.Max(0L,Math.Min(100L,(received*100L)/total)):0;
                                var snap=new Transfer{
                                    state=cts.IsCancellationRequested?"pausing":"downloading",
                                    version=pkg.version,
                                    percent=pct,
                                    received=received,
                                    total=total>0?(long?)total:null,
                                    IsLauncherInstaller=true,
                                    CancelSource=cts
                                };
                                tracker.Update(snap,now);
                                g.Transfer=snap;
                                if(changed!=null)changed();
                            }
                        }
                    }
                }
                if(pkg.size>0 && received!=pkg.size){
                    try{if(File.Exists(partPath))File.Delete(partPath);}catch(IOException){}
                    return new Transfer{state="error",reason="network",IsLauncherInstaller=true};
                }
            }
            g.Transfer=new Transfer{
                state="verifying",
                version=pkg.version,
                percent=100,
                received=total>0?(long?)total:(received>0?(long?)received:null),
                total=total>0?(long?)total:null,
                BytesPerSec=0.0,
                IsLauncherInstaller=true,
                CancelSource=cts
            };
            if(changed!=null)changed();
            bool verified=await Task.Run(()=>VerifySha512Base64(partPath,pkg.sha512)).ConfigureAwait(false);
            if(!verified){
                try{if(File.Exists(partPath))File.Delete(partPath);}catch(IOException){}
                return new Transfer{state="error",reason="checksum",IsLauncherInstaller=true};
            }
            if(File.Exists(targetPath))File.Delete(targetPath);
            File.Move(partPath,targetPath);
            g.LastTransfer=null;
            return new Transfer{state="done",version=pkg.version,filePath=targetPath,IsLauncherInstaller=true};
        }catch(OperationCanceledException){
            if(cts.IsCancellationRequested){
                int pct=total>0?(int)Math.Max(0L,Math.Min(100L,(received*100L)/total)):0;
                g.LastTransfer=new Transfer{
                    state="paused",
                    percent=pct,
                    received=received>0?(long?)received:null,
                    total=total>0?(long?)total:null,
                    IsLauncherInstaller=true
                };
                return new Transfer{state="paused",IsLauncherInstaller=true};
            }
            return new Transfer{state="error",reason="network",IsLauncherInstaller=true};
        }catch(UnauthorizedAccessException){
            return new Transfer{state="error",reason="access",IsLauncherInstaller=true};
        }catch(IOException ex){
            return new Transfer{state="error",reason=IsDiskFull(ex)?"space":"access",IsLauncherInstaller=true};
        }catch(Exception){
            return new Transfer{state="error",reason="network",IsLauncherInstaller=true};
        }finally{
            g.Transfer=null;
            cts.Dispose();
        }
    }
    public const int ProviderSchemaVersion=4;
    static readonly string[] ProviderScriptFiles=new[]{"scripts/runtime/prepare.py","scripts/runtime/feed-main.js","scripts/runtime/download-core.js","scripts/runtime/install.js","scripts/runtime/predownload.js"};
    static readonly DateTime UnixEpochUtc=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
    public static string ComputeProviderScriptHash(string rootDir=null){
        string root=rootDir??Root;
        try{
            using(var ms=new MemoryStream())
            using(var sha=SHA256.Create()){
                foreach(string rel in ProviderScriptFiles){
                    string path=Path.Combine(root,rel.Replace('/',Path.DirectorySeparatorChar));
                    if(!File.Exists(path))return null;
                    byte[] nameBytes=System.Text.Encoding.UTF8.GetBytes(rel);
                    byte[] fileBytes=File.ReadAllBytes(path);
                    ms.Write(nameBytes,0,nameBytes.Length);
                    ms.WriteByte(0);
                    ms.Write(fileBytes,0,fileBytes.Length);
                    ms.WriteByte(0);
                }
                return BitConverter.ToString(sha.ComputeHash(ms.ToArray())).Replace("-","").ToLowerInvariant();
            }
        }catch(Exception){return null;}
    }
    public static bool IsProviderUpToDate(Game g){
        if(g==null || !g.HasProvider)return false;
        return IsProviderUpToDate(g.ProviderPackageFile,g.ProviderDisplayFile,g.LauncherAsar,Root);
    }
    public static bool IsProviderUpToDate(string packageJsonPath,string displayJsPath,string launcherAsarPath,string rootDir){
        if(!File.Exists(packageJsonPath) || !File.Exists(displayJsPath) || !File.Exists(launcherAsarPath))return false;
        string mainDir=Path.GetDirectoryName(displayJsPath);
        if(String.IsNullOrEmpty(mainDir))return false;
        foreach(string req in new[]{"index.js","download-core.js","install.js","predownload.js"}){
            if(!File.Exists(Path.Combine(mainDir,req)))return false;
        }
        if(File.Exists(packageJsonPath+".new"))return false;
        var pkg=Read<ProviderPackage>(packageJsonPath);
        if(pkg==null || pkg.yostarProvider==null || pkg.yostarProvider.schema!=ProviderSchemaVersion)return false;
        if(pkg.yostarProvider.chunks!=null)foreach(var chunk in pkg.yostarProvider.chunks){
            if(String.IsNullOrEmpty(chunk) || Path.IsPathRooted(chunk) || chunk.Split('/','\\').Contains("..") ||
               !File.Exists(Path.Combine(mainDir,chunk)))return false;
        }
        var asarInfo=new FileInfo(launcherAsarPath);
        long asarMtime=(long)Math.Floor((asarInfo.LastWriteTimeUtc-UnixEpochUtc).TotalSeconds);
        if(pkg.yostarProvider.sourceSize!=asarInfo.Length || pkg.yostarProvider.sourceMtime!=asarMtime)return false;
        string expectedHash=ComputeProviderScriptHash(rootDir);
        if(expectedHash==null || !String.Equals(pkg.yostarProvider.scriptHash,expectedHash,StringComparison.OrdinalIgnoreCase))return false;
        return true;
    }
    public static async Task<bool> PrepareProviderAsync(Game g,bool force=false){
        if(g==null)return false;
        if(!force && IsProviderUpToDate(g))return true;
        if(!g.HasOfficialLauncher)return false;
        string script=Path.Combine(Root,"scripts","runtime","prepare.py");
        string desktopExe=Path.Combine(Root,"runtime","Desktop.exe");
        if(!File.Exists(script) || !File.Exists(desktopExe))return false;
        string pythonExe=LauncherSetup.FindPython(Root);
        if(String.IsNullOrEmpty(pythonExe) && Config!=null && Config.online){
            try{pythonExe=await LauncherSetup.EnsurePythonAsync(Root).ConfigureAwait(false);}
            catch(Exception){return false;}
        }
        if(String.IsNullOrEmpty(pythonExe))return false;
        return await Task.Run(()=>{
            try{
                var start=new ProcessStartInfo(pythonExe,"-X utf8 \""+script+"\" "+g.id){
                    UseShellExecute=false,
                    CreateNoWindow=true,
                    WindowStyle=ProcessWindowStyle.Hidden,
                    WorkingDirectory=Root
                };
                using(var proc=Process.Start(start)){
                    if(proc==null)return false;
                    bool ok=true;
                    if(!proc.WaitForExit(20000)){
                        ok=false;
                        try{proc.Kill();proc.WaitForExit(2000);}catch{}
                    }else{
                        ok=proc.ExitCode==0;
                    }
                    return ok && IsProviderUpToDate(g);
                }
            }catch(Exception){
                return false;
            }
        }).ConfigureAwait(false);
    }
    public static string NormalizeInstallFolder(string chosenPath,string gameId){
        if(String.IsNullOrWhiteSpace(chosenPath) || String.IsNullOrWhiteSpace(gameId))return null;
        string trimmed=chosenPath.Trim().Trim('"');
        if(String.IsNullOrWhiteSpace(trimmed) || trimmed.IndexOfAny(Path.GetInvalidPathChars())>=0)return null;
        try{
            string full=Path.GetFullPath(trimmed);
            string root=Path.GetPathRoot(full);
            if(!String.Equals(full,root,StringComparison.OrdinalIgnoreCase))
                full=full.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            string leaf=Path.GetFileName(full);
            if(!String.Equals(leaf,gameId,StringComparison.OrdinalIgnoreCase) &&
               !File.Exists(Path.Combine(full,"game-launcher-config.json")))
                full=Path.Combine(full,gameId);
            return full;
        }catch(ArgumentException){return null;}
        catch(NotSupportedException){return null;}
        catch(PathTooLongException){return null;}
    }
    public static long? TryParseStorageSizeBytes(string text){
        if(String.IsNullOrWhiteSpace(text))return null;
        var m=Regex.Match(text,@"(?i)^\s*(\d+(?:\.\d+)?)\s*(B|KB|MB|GB|TB)\s*$");
        if(!m.Success)return null;
        double value;
        if(!Double.TryParse(m.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out value) || value<0.0)
            return null;
        double scale;
        switch(m.Groups[2].Value.ToUpperInvariant()){
            case "TB":scale=1024.0*1024.0*1024.0*1024.0;break;
            case "GB":scale=1024.0*1024.0*1024.0;break;
            case "MB":scale=1024.0*1024.0;break;
            case "KB":scale=1024.0;break;
            default:scale=1.0;break;
        }
        double bytes=value*scale;
        if(bytes>=Int64.MaxValue)return null;
        return (long)Math.Round(bytes);
    }
    public static long? GetDriveAvailableSpace(string path){
        if(String.IsNullOrWhiteSpace(path))return null;
        try{
            string full=Path.GetFullPath(path.Trim().Trim('"'));
            string root=Path.GetPathRoot(full);
            if(String.IsNullOrEmpty(root))return null;
            var drive=new DriveInfo(root);
            return drive.IsReady?(long?)drive.AvailableFreeSpace:null;
        }catch(Exception){return null;}
    }
    static string NormalizePathKey(string path){
        string full=Path.GetFullPath(path.Trim().Trim('"'));
        string root=Path.GetPathRoot(full);
        if(!String.IsNullOrEmpty(root) && String.Equals(full.TrimEnd('\\','/'),root.TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase))
            return full.TrimEnd('\\','/')+@"\";
        return full.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
    }
    static bool IsSameOrAncestor(string candidate,string target){
        string a=NormalizePathKey(candidate);
        string b=NormalizePathKey(target);
        if(String.Equals(a,b,StringComparison.OrdinalIgnoreCase))return true;
        string prefix=a.EndsWith(@"\",StringComparison.Ordinal)?a:(a+@"\");
        return b.StartsWith(prefix,StringComparison.OrdinalIgnoreCase);
    }
    static bool IsStrictlyInside(string parent,string child){
        string a=NormalizePathKey(parent);
        string b=NormalizePathKey(child);
        if(String.Equals(a,b,StringComparison.OrdinalIgnoreCase))return false;
        string prefix=a.EndsWith(@"\",StringComparison.Ordinal)?a:(a+@"\");
        return b.StartsWith(prefix,StringComparison.OrdinalIgnoreCase);
    }
    static readonly Environment.SpecialFolder[] ProtectedFolders=new[]{
        Environment.SpecialFolder.Windows,
        Environment.SpecialFolder.System,
        Environment.SpecialFolder.SystemX86,
        Environment.SpecialFolder.ProgramFiles,
        Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.UserProfile,
        Environment.SpecialFolder.Desktop,
        Environment.SpecialFolder.MyDocuments,
        Environment.SpecialFolder.ApplicationData,
        Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolder.CommonApplicationData
    };
    public static bool IsSafeGameUninstallFolder(string folder,Game g){
        if(g==null || String.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder))return false;
        try{
            string full=NormalizePathKey(folder);
            string root=NormalizePathKey(Path.GetPathRoot(full));
            if(String.Equals(full,root,StringComparison.OrdinalIgnoreCase))return false;
            if(!Directory.Exists(full))return false;
            if((File.GetAttributes(full) & FileAttributes.ReparsePoint)!=0)return false;
            if(IsSameOrAncestor(full,Root) || IsSameOrAncestor(Root,full))return false;
            var parent=Directory.GetParent(Root);
            if(parent!=null && String.Equals(full,NormalizePathKey(parent.FullName),StringComparison.OrdinalIgnoreCase))return false;
            if(IsSameOrAncestor(full,g.LauncherFolder))return false;
            foreach(var sf in ProtectedFolders){
                string p=Environment.GetFolderPath(sf);
                if(!String.IsNullOrWhiteSpace(p) && IsSameOrAncestor(full,p))return false;
            }
            return g.Inspect(full)!=null;
        }catch(Exception){return false;}
    }
    public static bool IsSafeUninstallScript(string folder,string scriptName){
        if(String.IsNullOrWhiteSpace(folder) || String.IsNullOrWhiteSpace(scriptName))return false;
        string s=scriptName.Trim();
        if(s.Contains("..") || s.Contains(":") || s.StartsWith("\\") || s.StartsWith("/") || s.IndexOfAny(Path.GetInvalidPathChars())>=0)
            return false;
        string ext=Path.GetExtension(s);
        if(!String.Equals(ext,".bat",StringComparison.OrdinalIgnoreCase) &&
           !String.Equals(ext,".cmd",StringComparison.OrdinalIgnoreCase) &&
           !String.Equals(ext,".exe",StringComparison.OrdinalIgnoreCase))
            return false;
        try{
            string fullScript=Path.GetFullPath(Path.Combine(folder,s));
            return IsStrictlyInside(folder,fullScript) && File.Exists(fullScript);
        }catch(Exception){return false;}
    }
    static bool TryParseCommandLine(string raw,out string exe,out string args){
        exe=null;args="";
        if(String.IsNullOrWhiteSpace(raw))return false;
        string s=raw.Trim();
        if(s.StartsWith("\"")){
            int close=s.IndexOf('"',1);
            if(close<=1)return false;
            exe=s.Substring(1,close-1).Trim();
            args=s.Substring(close+1).Trim();
        }else{
            int idx=s.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
            if(idx<0)return false;
            exe=s.Substring(0,idx+4).Trim();
            args=s.Substring(idx+4).Trim();
        }
        return !String.IsNullOrWhiteSpace(exe);
    }
    static string StripSilentFlag(string args){
        if(String.IsNullOrWhiteSpace(args))return "";
        return Regex.Replace(args,@"(?i)(?:^|\s)/S(?=\s|$)","").Trim();
    }
    public static ProcessStartInfo ResolveOfficialUninstaller(Game g){
        if(g==null || !Directory.Exists(g.LauncherFolder))return null;
        string launcherDir=NormalizePathKey(g.LauncherFolder);
        var roots=new[]{
            Tuple.Create(RegistryHive.LocalMachine,RegistryView.Registry64),
            Tuple.Create(RegistryHive.LocalMachine,RegistryView.Registry32),
            Tuple.Create(RegistryHive.CurrentUser,RegistryView.Default)
        };
        foreach(var r in roots){
            try{
                using(var baseKey=RegistryKey.OpenBaseKey(r.Item1,r.Item2))
                using(var uninstallKey=baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")){
                    if(uninstallKey==null)continue;
                    foreach(string subName in uninstallKey.GetSubKeyNames()){
                        using(var sub=uninstallKey.OpenSubKey(subName)){
                            if(sub==null)continue;
                            string cmd=Convert.ToString(sub.GetValue("UninstallString"));
                            string exe,args;
                            if(!TryParseCommandLine(cmd,out exe,out args))continue;
                            if(!exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))continue;
                            if(!Path.IsPathRooted(exe))continue;
                            string fullExe;
                            try{fullExe=Path.GetFullPath(exe);}catch(Exception){continue;}
                            if(IsStrictlyInside(launcherDir,fullExe) && File.Exists(fullExe))
                                return new ProcessStartInfo(fullExe,StripSilentFlag(args)){
                                    WorkingDirectory=Path.GetTempPath(),
                                    UseShellExecute=true
                                };
                        }
                    }
                }
            }catch(Exception){}
        }
        string fallback=g.LauncherUninstaller;
        if(!String.IsNullOrEmpty(fallback) && IsStrictlyInside(launcherDir,fallback) && File.Exists(fallback))
            return new ProcessStartInfo(fallback,""){WorkingDirectory=Path.GetTempPath(),UseShellExecute=true};
        return null;
    }
    static void RetryIo(Action op,int attempts=8,int delayMs=200){
        for(int i=1;;i++){
            try{op();return;}
            catch(IOException){if(i>=attempts)throw;}
            catch(UnauthorizedAccessException){if(i>=attempts)throw;}
            Thread.Sleep(delayMs);
        }
    }
    static void DeleteDirectorySafe(string root){
        if(!Directory.Exists(root))return;
        var dirs=new Stack<string>();
        dirs.Push(root);
        var order=new List<string>();
        while(dirs.Count>0){
            string cur=dirs.Pop();
            if((File.GetAttributes(cur) & FileAttributes.ReparsePoint)!=0){
                RetryIo(()=>Directory.Delete(cur,false));
                continue;
            }
            foreach(string file in Directory.GetFiles(cur)){
                string targetFile=file;
                RetryIo(()=>{
                    if(!File.Exists(targetFile))return;
                    File.SetAttributes(targetFile,FileAttributes.Normal);
                    File.Delete(targetFile);
                });
            }
            foreach(string sub in Directory.GetDirectories(cur)){
                if((File.GetAttributes(sub) & FileAttributes.ReparsePoint)!=0){
                    string linkDir=sub;
                    RetryIo(()=>Directory.Delete(linkDir,false));
                }else{
                    dirs.Push(sub);
                }
            }
            order.Add(cur);
        }
        for(int i=order.Count-1;i>=0;i--){
            string dir=order[i];
            if(!Directory.Exists(dir))continue;
            try{
                RetryIo(()=>{
                    if(!Directory.Exists(dir))return;
                    File.SetAttributes(dir,FileAttributes.Normal);
                    Directory.Delete(dir,false);
                });
            }catch(Exception ex){
                if(i==0 && (ex is IOException || ex is UnauthorizedAccessException))
                    throw new IOException(L.T(
                        "游戏文件已清理，但文件夹正被资源管理器或其他程序占用，请关闭后重试。",
                        "ゲームファイルは削除されましたが、フォルダーがエクスプローラーまたは別のプロセスで使用中のため削除できませんでした。",
                        "Game files were removed, but the folder is open in File Explorer or another program. Close it and retry."),ex);
                throw;
            }
        }
    }
    public static bool TryDeleteEmptyLauncherFolder(string launcherDir){
        if(String.IsNullOrWhiteSpace(launcherDir) || !Path.IsPathRooted(launcherDir))return false;
        try{
            string full=NormalizePathKey(launcherDir);
            string driveRoot=NormalizePathKey(Path.GetPathRoot(full));
            if(String.Equals(full,driveRoot,StringComparison.OrdinalIgnoreCase))return false;
            if(IsSameOrAncestor(full,Root) || IsSameOrAncestor(Root,full))return false;
            var parent=Directory.GetParent(Root);
            if(parent!=null && String.Equals(full,NormalizePathKey(parent.FullName),StringComparison.OrdinalIgnoreCase))return false;
            foreach(var sf in ProtectedFolders){
                string p=Environment.GetFolderPath(sf);
                if(!String.IsNullOrWhiteSpace(p) && IsSameOrAncestor(full,p))return false;
            }
            for(int attempt=0;attempt<10;attempt++){
                if(!Directory.Exists(full))return true;
                if((File.GetAttributes(full) & FileAttributes.ReparsePoint)!=0)return false;
                bool hasFile=false;
                bool hasReparse=false;
                var stack=new Stack<string>();
                stack.Push(full);
                var dirs=new List<string>();
                while(stack.Count>0){
                    string cur=stack.Pop();
                    if((File.GetAttributes(cur) & FileAttributes.ReparsePoint)!=0){hasReparse=true;break;}
                    if(Directory.EnumerateFiles(cur).Any()){hasFile=true;break;}
                    foreach(string sub in Directory.GetDirectories(cur)){
                        if((File.GetAttributes(sub) & FileAttributes.ReparsePoint)!=0){hasReparse=true;break;}
                        stack.Push(sub);
                    }
                    if(hasReparse)break;
                    dirs.Add(cur);
                }
                if(hasReparse)return false;
                if(!hasFile){
                    try{
                        for(int i=dirs.Count-1;i>=0;i--){
                            string d=dirs[i];
                            if(!Directory.Exists(d))continue;
                            File.SetAttributes(d,FileAttributes.Normal);
                            Directory.Delete(d,false);
                        }
                        if(!Directory.Exists(full))return true;
                    }catch(IOException){}
                    catch(UnauthorizedAccessException){}
                }
                Thread.Sleep(350);
            }
            return !Directory.Exists(full);
        }catch(Exception){return false;}
    }
    public static void CleanupProvider(Game g){
        if(g==null || String.IsNullOrWhiteSpace(g.id))return;
        try{
            string providersRoot=Path.Combine(Root,"providers");
            string target=Path.Combine(providersRoot,g.id);
            if(!Directory.Exists(target) || !IsStrictlyInside(providersRoot,target))return;
            DeleteDirectorySafe(target);
        }catch(Exception){}
    }
    public static Task UninstallGameAsync(Game g){
        return Task.Run(()=>{
            if(g==null)throw new InvalidOperationException("Missing game");
            string folder=g.Folder;
            using(var dirLock=AcquireDirectoryLock(folder)){
                if(dirLock==null)
                    throw new InvalidOperationException(InstallError("locked"));
                if(!IsSafeGameUninstallFolder(folder,g))
                    throw new InvalidOperationException(L.T(
                        "游戏目录校验未通过，为保护系统文件已取消卸载。",
                        "ゲームフォルダの安全性確認に失敗したため、アンインストールを中止しました。",
                        "Game folder failed safety checks; uninstall aborted."));
                if(g.Running())
                    throw new InvalidOperationException(L.T(
                        "请先关闭游戏后再卸载。",
                        "アンインストールする前にゲームを終了してください。",
                        "Please close the game before uninstalling."));
                var install=g.Inspect(folder);
                if(install!=null && IsSafeUninstallScript(folder,install.gameUninstallScript)){
                    try{
                        string scriptPath=Path.GetFullPath(Path.Combine(folder,install.gameUninstallScript.Trim()));
                        string ext=Path.GetExtension(scriptPath);
                        var psi=String.Equals(ext,".exe",StringComparison.OrdinalIgnoreCase)
                            ? new ProcessStartInfo(scriptPath){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true}
                            : new ProcessStartInfo("cmd.exe","/c \""+scriptPath+"\""){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true};
                        using(var proc=Process.Start(psi)){
                            if(proc!=null && !proc.WaitForExit(60000)){
                                proc.Kill();
                                if(!proc.WaitForExit(2000))throw new TimeoutException();
                            }
                        }
                        Thread.Sleep(250);
                    }catch(Exception ex){throw new IOException(L.T("无法确认卸载完成，已保留游戏目录。","アンインストールを確認できないため、フォルダを保持しました。","Uninstall not confirmed. Game folder preserved."),ex);}
                }
                DeleteDirectorySafe(folder);
            }
        });
    }
 }
}
