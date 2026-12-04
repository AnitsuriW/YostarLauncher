using System;
using System.Diagnostics;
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
    public bool CanPause {get{return state!="installing" && state!="pausing";}}
    public string Label {
        get {
            switch(state){
                case "checking":return "检查文件  "+percent+"%";
                case "downloading":return "下载中  "+percent+"%";
                case "installing":return "正在安装";
                case "pausing":return "正在暂停";
                default:return "正在连接";
            }
        }
    }
    public void Pause(){
        if(!CanPause)return;
        File.WriteAllText(PauseFile,"");
        state="pausing";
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
        g.LauncherStatus="检查中";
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
            } else g.LauncherStatus+="  ·  已是最新";
        } catch(Exception){g.LauncherStatus="检查失败";}
    }
    public static string InstallError(string reason) {
        switch(reason){
            case "space":return "磁盘空间不足";
            case "checksum":return "文件校验失败，请重试";
            case "path":case "occupied":return "安装目录冲突，请选择其他目录";
            case "version":return "官方启动配置已变化，请检查更新";
            case "manifest":return "官方文件清单无效";
            case "locked":return "已有下载任务正在运行";
            case "access":return "文件被占用或目录不可写";
            default:return "下载未完成，请检查网络后重试";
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
        try {
            changed();
            using(var proc=Process.Start(start)){
                while(!proc.HasExited){
                    await Task.Delay(350);
                    var progress=Read<Transfer>(result);
                    if(progress==null || g.Transfer.state=="pausing")continue;
                    progress.PauseFile=pause;
                    g.Transfer=progress;
                    changed();
                }
                if(proc.ExitCode==3)return new Transfer{state="error",reason="locked"};
                return Read<Transfer>(result)??new Transfer{state="error"};
            }
        } finally {
            g.Transfer=null;
            foreach(var file in new[]{request,result,pause,result+".new"})
                try{File.Delete(file);}catch(IOException){}
        }
    }
 }
}
