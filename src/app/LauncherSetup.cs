using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Documents;

namespace YostarDesktop {
 // Owned by the UI dispatcher. Startup checks, activation and the installer can
 // discover the first launcher concurrently. Share the attempt, including consent.
 internal sealed class LauncherSetup {
    Task<bool> attempt;
    internal bool Busy {get{return attempt!=null && !attempt.IsCompleted;}}
    internal Task<bool> EnsureAsync(bool retry,Func<Task<bool>> initialize){
        if(Busy)return attempt;
        if(attempt!=null && !retry && attempt.Status==TaskStatus.RanToCompletion && !attempt.Result)
            return attempt;
        return attempt=initialize();
    }

    sealed class Manifest {
        public string revision;
        public Dictionary<string,string> files;
    }
    static readonly Manifest manifest=ReadManifest();
    static Manifest ReadManifest(){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("setup-manifest.json"))
        using(var reader=new StreamReader(stream))
            return new JavaScriptSerializer().Deserialize<Manifest>(reader.ReadToEnd());
    }
    static readonly HttpClient client=new HttpClient(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){
        Timeout=TimeSpan.FromSeconds(25),MaxResponseContentBufferSize=256*1024
    };
    internal static string DownloadUrl(string file){
        return "https://raw.githubusercontent.com/AnitsuriW/YostarLauncher/"+manifest.revision+"/scripts/"+file;
    }
    internal static bool RuntimeReady {get{return File.Exists(Path.Combine(Store.Root,"runtime","Desktop.exe"));}}
    static void Verify(string file,byte[] bytes){
        string text=new UTF8Encoding(false,true).GetString(bytes).Replace("\r\n","\n");
        using(var sha=SHA256.Create()){
            string digest=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");
            if(digest!=manifest.files[file])throw new InvalidDataException(L.F(
                "{0} 与此版本不匹配，已停止初始化。请重新解压完整发布包。",
                "{0} がこのバージョンと一致しません。配布 ZIP を再展開してください。",
                "{0} does not match this build. Extract the full release ZIP again.",file));
        }
    }
    // Only restore missing files. Never replace a locally edited script.
    internal static async Task<bool> EnsureScriptsAsync(string root,Func<string,Task<bool>> confirm,
            Func<string,Task<byte[]>> download=null){
        string scripts=Path.Combine(root,"scripts");
        var missing=manifest.files.Keys.Where(f=>!File.Exists(Path.Combine(scripts,f))).ToList();
        if(missing.Count>0){
            string link=DownloadUrl(missing.Contains("setup.ps1")?"setup.ps1":missing[0]);
            if(!await confirm(link))return false;
            foreach(string file in missing){
                string url=DownloadUrl(file);
                var bytes=await (download==null?client.GetByteArrayAsync(url):download(url));
                Verify(file,bytes);
                string path=Path.Combine(scripts,file);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    File.WriteAllBytes(temp,bytes);
                    File.Move(temp,path);
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }
        }
        foreach(string file in manifest.files.Keys)Verify(file,File.ReadAllBytes(Path.Combine(scripts,file)));
        return true;
    }
    internal static Task RunAsync(string root){
        return Task.Run(()=>{
            var shell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            var script=Path.Combine(root,"scripts","setup.ps1");
            var start=new ProcessStartInfo(shell,"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+script+"\" -UseBundledLauncher"){
                UseShellExecute=false,WorkingDirectory=root,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
            };
            using(var process=Process.Start(start)){
                if(!process.WaitForExit(180000)){
                    process.Kill();
                    throw new TimeoutException(L.T("初始化超时。","セットアップがタイムアウトしました。","Setup timed out."));
                }
                if(process.ExitCode!=0 || !File.Exists(Path.Combine(root,"runtime","Desktop.exe")))
                    throw new InvalidOperationException(L.T(
                        "初始化失败。请确认已安装 Python 3，可运行 python 命令，且启动器目录可写。",
                        "初期化に失敗しました。Python 3 の python コマンドとフォルダーの書き込み権限を確認してください。",
                        "Setup failed. Check that Python 3 is available as python and the launcher folder is writable."));
            }
        });
    }
 }

 internal sealed partial class Desktop {
    readonly LauncherSetup launcherSetup=new LauncherSetup();
    readonly HashSet<Game> launcherInstallers=new HashSet<Game>();
    bool setupExecuting;

    string SetupStatus(Game g){
        if(launcherInstallers.Contains(g))return L.T("正在安装启动器","ランチャーをインストール中","Installing launcher");
        if(launcherSetup.Busy && g.HasOfficialLauncher)return L.T("正在初始化","初期設定中","Setting up");
        return null;
    }

    Task<bool> ConfirmSetupDownload(string url){
        var answer=ShowAppDialogAsync(
            L.T("补齐初始化文件","セットアップファイルの復元","Restore setup files"),
            L.T("缺少初始化文件。要从 GitHub 下载缺失文件、校验并运行 setup.ps1 吗？",
                "不足しているファイルを GitHub からダウンロードし、検証後に setup.ps1 を実行しますか？",
                "Download the missing files from GitHub, verify them and run setup.ps1?"),
            L.T("下载并运行","ダウンロードして実行","Download and run"),L.Cancel);
        var link=new Hyperlink(new Run("GitHub · AnitsuriW/YostarLauncher")){
            ToolTip=url,Foreground=BrushOf("#79CCFF")
        };
        link.Click+=(s,e)=>CloseAppDialog(true);
        var message=Text("AppDialogMessage");
        message.Inlines.Add(new LineBreak());
        message.Inlines.Add(link);
        return answer;
    }

    async Task<bool> InitializeRuntimeAsync(Game game){
        // Publish the shared task before opening a dialog or changing the UI.
        await Task.Yield();
        PlayState();Status();
        try{
            if(!await LauncherSetup.EnsureScriptsAsync(Store.Root,ConfirmSetupDownload))return false;
            if(closing || !Store.Config.online || !game.HasOfficialLauncher)return false;
            setupExecuting=true;
            await LauncherSetup.RunAsync(Store.Root);
            if(!game.HasProvider)throw new InvalidOperationException(L.T(
                "未生成游戏同步组件。","同期コンポーネントが作成されませんでした。","The game sync component was not created."));
            return true;
        }catch(Exception ex){
            if(!closing)Warn(L.F("{0}\n请检查网络和安装目录，点击「安装」可重试。",
                "{0}\n接続とインストール先を確認し、「インストール」で再試行してください。",
                "{0}\nCheck your connection and install folder, then click Install to retry.",ex.Message));
            return false;
        }finally{setupExecuting=false;}
    }

    async Task<bool> EnsureRuntimeAsync(Game g,bool retry){
        if(closing || !Store.Config.online || appUpdateApplying || launcherInstallers.Contains(g) || !g.HasOfficialLauncher)return false;
        if(!launcherSetup.Busy && (g.HasProvider || LauncherSetup.RuntimeReady))return true;
        if(!InstallFilesReady(g)){
            if(retry)Warn(L.F("请确认官方启动器已在 {0} 安装完成。","公式ランチャーが {0} にインストールされているか確認してください。","Check that the official launcher finished installing in {0}.",g.LauncherFolder));
            return false;
        }
        var ready=await launcherSetup.EnsureAsync(retry,()=>InitializeRuntimeAsync(g));
        if(!closing){PlayState();Status();}
        return ready && !closing && g.HasOfficialLauncher;
    }

    static bool InstallFilesReady(Game g){
        if(!g.HasOfficialLauncher || !Directory.Exists(Path.Combine(g.LauncherFolder,"locales")))return false;
        try{
            // A child installer may still be writing either file.
            using(var exe=File.OpenRead(g.LauncherExe))
            using(var asar=File.OpenRead(g.LauncherAsar))return exe.Length>0 && asar.Length>0;
        }catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }

    async Task WatchOfficialInstallAsync(Game g,Process installer){
        launcherInstallers.Add(g);
        try{
            if(active==g){PlayState();Status();}
            // Some installers hand off to a child. Process exit alone is not success.
            using(installer){
                while(!closing && installer!=null && !installer.HasExited)await Task.Delay(1000);
            }
            for(int i=0;i<10 && !closing && !InstallFilesReady(g);i++)await Task.Delay(500);
        }finally{launcherInstallers.Remove(g);}
        if(closing)return;
        if(!InstallFilesReady(g)){
            g.Status=L.F("未检测到官方启动器，请确认安装目录为 {0}","公式ランチャーのインストール先を確認してください：{0}",
                "Official launcher not detected. Check the install folder: {0}",g.LauncherFolder);
            if(active==g){PlayState();Status();}
            // A cancelled installer must leave the UI usable. Keep watching for
            // a detached installer without requiring the window to regain focus.
            for(int i=0;i<450 && !InstallFilesReady(g);i++){
                await Task.Delay(2000);
                if(closing || g.Installing || launcherInstallers.Contains(g))return;
            }
            if(!InstallFilesReady(g))return;
        }
        g.Status=L.T("已检测到官方启动器","公式ランチャーを検出しました","Official launcher detected");
        if(await EnsureRuntimeAsync(g,false))Refresh(g);
    }
 }
}
