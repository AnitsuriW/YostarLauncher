using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace YostarDesktop {
 public sealed class Transfer {
    public string state,reason,version;
    public int percent;
    public long? received,total;
    internal string PauseFile;
    public double BytesPerSec;
    public bool CanPause {get{return state!="installing" && state!="pausing";}}
    public double Ratio {
        get {
            if(state=="installing")return 1.0;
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
            switch(state){
                case "downloading":return L.T("正在下载","ダウンロード中","Downloading");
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
                case "checking":return L.F("检查文件  {0}%","ファイル確認中  {0}%","Checking  {0}%",percent);
                case "downloading":return L.F("下载中  {0}%","ダウンロード中  {0}%","Downloading  {0}%",percent);
                case "installing":return L.T("正在安装","インストール中","Installing");
                case "pausing":return L.T("正在暂停","一時停止中","Pausing");
                default:return L.T("正在连接","接続中","Connecting");
            }
        }
    }
    public void Pause(){
        if(!CanPause)return;
        File.WriteAllText(PauseFile,"");
        state="pausing";
        BytesPerSec=0.0;
    }
 }
 internal sealed class TransferSpeedTracker {
    readonly Queue<KeyValuePair<double,long>> samples=new Queue<KeyValuePair<double,long>>();
    long lastTotal;
    double lastSpeed;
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
        long rec=progress.received.Value;
        if(samples.Count>0 && rec<samples.Peek().Value){
            samples.Clear();
            lastSpeed=0.0;
        }
        samples.Enqueue(new KeyValuePair<double,long>(nowSeconds,rec));
        while(samples.Count>2 && nowSeconds-samples.Peek().Key>4.0)samples.Dequeue();
        var oldest=samples.Peek();
        double dt=nowSeconds-oldest.Key;
        long db=rec-oldest.Value;
        if(dt>=0.4)lastSpeed=db>0?db/dt:0.0;
        progress.BytesPerSec=lastSpeed;
    }
 }
 internal static partial class Store {
    public static Version VersionNumber(string value) {
        Version v;
        if(!Version.TryParse(value,out v))return null;
        return new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));
    }
    public static bool Newer(string latest,string local) {
        var remote=VersionNumber(latest);
        var installed=VersionNumber(local);
        return remote!=null && installed!=null && remote>installed;
    }
    static string YamlField(string yaml,string key) {
        var match=Regex.Match(yaml,"(?m)^"+key+@":[ \t]*([^\r\n#]+)");
        return match.Groups[1].Value.Trim().Trim('\'','"');
    }
    public static async Task CheckLauncher(Game g) {
        g.LauncherLatest=null;
        g.LauncherStatus=L.T("检查中","確認中","Checking");
        try {
            var info=FileVersionInfo.GetVersionInfo(g.LauncherExe);
            string local=String.Format("{0}.{1}.{2}",info.FileMajorPart,info.FileMinorPart,info.FileBuildPart);
            var config=File.ReadAllText(Path.Combine(g.LauncherFolder,"resources","app-update.yml"));
            var feed=YamlField(config,"url").TrimEnd('/')+"/latest.yml";
            if(!Web(feed) || !new Uri(feed).Host.EndsWith(".yo-star.com",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            var latest=YamlField(await Client.GetStringAsync(feed),"version");
            if(VersionNumber(latest)==null)throw new InvalidDataException();
            g.LauncherStatus="v"+local;
            if(Newer(latest,local)){
                g.LauncherLatest=latest;
                g.LauncherStatus+="  →  v"+latest;
            } else g.LauncherStatus+=L.T("  ·  已是最新","  ·  最新","  ·  Up to date");
        } catch(Exception){g.LauncherStatus=L.T("检查失败","確認失敗","Check failed");}
    }
    public static string InstallError(string reason) {
        switch(reason){
            case "space":return L.T("磁盘空间不足","ディスク容量が不足しています。","Insufficient disk space.");
            case "checksum":return L.T("文件校验失败，请重试","ファイルの整合性チェックに失敗しました。再試行してください。","File checksum verification failed. Please retry.");
            case "path":case "occupied":return L.T("安装目录冲突，请选择其他目录","インストール先が競合しています。別のフォルダを選択してください。","Installation folder conflict. Please choose another folder.");
            case "version":return L.T("官方启动配置已变化，请检查更新","公式起動設定が変更されました。更新を確認してください。","Official launch configuration changed. Please check for updates.");
            case "manifest":return L.T("官方文件清单无效","公式ファイルマニフェストが無効です。","Invalid official file manifest.");
            case "locked":return L.T("已有下载任务正在运行","別のダウンロードタスクが実行中です。","Another download task is already running.");
            case "access":return L.T("文件被占用或目录不可写","ファイルが使用中かフォルダに書き込めません。","File in use or directory is not writable.");
            default:return L.T("下载未完成，请检查网络后重试","ダウンロードが完了しませんでした。ネットワークを確認して再試行してください。","Download incomplete. Check your network and retry.");
        }
    }
    public static async Task<Transfer> InstallGame(Game g,Action changed) {
        var profile=Path.Combine(Profile,"install",g.id);
        string request=Path.Combine(profile,Guid.NewGuid().ToString("N")+".json");
        string result=request+".result",pause=request+".pause";
        var start=Provider(g,profile,result);
        start.EnvironmentVariables["YOSTAR_INSTALL"]=request;
        Save(request,new {g.id,g.exe,g.args,g.process,folder=g.Folder,parent=Process.GetCurrentProcess().Id});
        g.Transfer=new Transfer{PauseFile=pause};
        var watch=Stopwatch.StartNew();
        var tracker=new TransferSpeedTracker();
        try {
            changed();
            using(var proc=Process.Start(start)){
                while(!proc.HasExited){
                    await Task.Delay(350);
                    var progress=Read<Transfer>(result);
                    if(progress==null || g.Transfer.state=="pausing")continue;
                    progress.PauseFile=pause;
                    tracker.Update(progress,watch.Elapsed.TotalSeconds);
                    g.Transfer=progress;
                    changed();
                }
                var finalResult=proc.ExitCode==3?new Transfer{state="error",reason="locked"}:(Read<Transfer>(result)??new Transfer{state="error"});
                if(finalResult.state=="paused" && g.Transfer!=null)
                    g.LastTransfer=new Transfer{state="paused",percent=g.Transfer.percent,received=g.Transfer.received,total=g.Transfer.total};
                else if(finalResult.state=="done")
                    g.LastTransfer=null;
                return finalResult;
            }
        } finally {
            g.Transfer=null;
            foreach(var file in new[]{request,result,pause,result+".new"})
                try{File.Delete(file);}catch(IOException){}
        }
    }
 }
}
