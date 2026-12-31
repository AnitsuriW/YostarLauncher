using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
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
    internal const string PortablePythonVersion="3.12.10";
    internal const string PortablePythonUrl="https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip";
    internal const string PortablePythonSha256="4acbed6dd1c744b0376e3b1cf57ce906f9dc9e95e68824584c8099a63025a3c3";
    internal const string NumpyWheelUrl="https://files.pythonhosted.org/packages/36/fa/8c9210162ca1b88529ab76b41ba02d433fd54fecaf6feb70ef9f124683f1/numpy-2.2.6-cp312-cp312-win_amd64.whl";
    internal const string NumpyWheelSha256="c1f9540be57940698ed329904db803cf7a402f3fc200bfe599334c9bd84a40b2";
    internal const string OpenCvWheelUrl="https://files.pythonhosted.org/packages/f2/35/0858e9e71b36948eafbc5e835874b63e515179dc3b742cbe3d76bc683439/opencv_python_headless-4.12.0.88-cp37-abi3-win_amd64.whl";
    internal const string OpenCvWheelSha256="86b413bdd6c6bf497832e346cd5371995de148e579b9774f8eba686dee3f5528";
    static readonly HttpClient pythonClient=new HttpClient(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){
        Timeout=TimeSpan.FromSeconds(180),MaxResponseContentBufferSize=64*1024*1024
    };
    static readonly SemaphoreSlim pythonLock=new SemaphoreSlim(1,1);
    static readonly SemaphoreSlim openCvLock=new SemaphoreSlim(1,1);
    internal static string PortablePythonDir(string root){return Path.Combine(root,"runtime","python");}
    internal static string PortablePythonExe(string root){return Path.Combine(PortablePythonDir(root),"python.exe");}
    internal static string DownloadUrl(string file){
        return "https://raw.githubusercontent.com/AnitsuriW/YostarLauncher/"+manifest.revision+"/scripts/"+file;
    }
    internal static bool RuntimeReady {get{return File.Exists(Path.Combine(Store.Root,"runtime","Desktop.exe"));}}
    internal static bool IsValidPython(string exePath){
        if(String.IsNullOrWhiteSpace(exePath))return false;
        try{
            if(!File.Exists(exePath))return false;
            if(new FileInfo(exePath).Length==0)return false;
            var start=new ProcessStartInfo(exePath,"-X utf8 -c \"import sys; raise SystemExit(0 if sys.version_info>=(3,8) else 1)\""){
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardOutput=true,RedirectStandardError=true
            };
            using(var process=Process.Start(start)){
                if(process==null)return false;
                var stdout=process.StandardOutput.ReadToEndAsync();
                var stderr=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(5000)){
                    try{process.Kill();}catch{}
                    return false;
                }
                return process.ExitCode==0;
            }
        }catch(System.ComponentModel.Win32Exception){return false;}
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
        catch(InvalidOperationException){return false;}
    }
    static string ResolvePyLauncher(string pyExe){
        if(String.IsNullOrWhiteSpace(pyExe) || !File.Exists(pyExe))return null;
        try{
            if(new FileInfo(pyExe).Length==0)return null;
            var start=new ProcessStartInfo(pyExe,"-3 -c \"import sys; print(sys.executable)\""){
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
            };
            using(var process=Process.Start(start)){
                if(process==null)return null;
                var stdout=process.StandardOutput.ReadToEndAsync();
                var stderr=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(5000)){
                    try{process.Kill();}catch{}
                    return null;
                }
                if(process.ExitCode!=0)return null;
                string line=(stdout.Result??"").Trim().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                return IsValidPython(line)?line:null;
            }
        }catch(Exception){return null;}
    }
    static IEnumerable<string> PathEntries(){
        string raw=Environment.GetEnvironmentVariable("PATH")??"";
        foreach(string part in raw.Split(new[]{Path.PathSeparator},StringSplitOptions.RemoveEmptyEntries)){
            string dir=part.Trim().Trim('"');
            if(!String.IsNullOrWhiteSpace(dir))yield return dir;
        }
    }
    static IEnumerable<string> EnumerateSystemPythons(){
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 1. Scan PATH for python.exe / python3.exe (skip 0-byte WindowsApps stubs)
        foreach(string dir in PathEntries()){
            foreach(string name in new[]{"python.exe","python3.exe"}){
                string cand;
                try{cand=Path.Combine(dir,name);}catch(ArgumentException){continue;}
                if(!seen.Add(cand))continue;
                if(cand.IndexOf(@"\Microsoft\WindowsApps\",StringComparison.OrdinalIgnoreCase)>=0){
                    try{if(!File.Exists(cand) || new FileInfo(cand).Length==0)continue;}
                    catch{continue;}
                }
                if(IsValidPython(cand))yield return cand;
            }
        }
        // 2. Try Windows Python Launcher (py.exe -3)
        var pyCandidates=new List<string>();
        foreach(string dir in PathEntries()){
            try{pyCandidates.Add(Path.Combine(dir,"py.exe"));}catch(ArgumentException){}
        }
        string winDir=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if(!String.IsNullOrWhiteSpace(winDir))pyCandidates.Add(Path.Combine(winDir,"py.exe"));
        string localAppData=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(!String.IsNullOrWhiteSpace(localAppData))
            pyCandidates.Add(Path.Combine(localAppData,"Programs","Python","Launcher","py.exe"));
        foreach(string py in pyCandidates){
            if(!seen.Add(py))continue;
            string resolved=ResolvePyLauncher(py);
            if(resolved!=null && seen.Add(resolved))yield return resolved;
        }
        // 3. Scan standard install roots (newest version first)
        var roots=new List<string>();
        if(!String.IsNullOrWhiteSpace(localAppData))roots.Add(Path.Combine(localAppData,"Programs","Python"));
        string progFiles=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if(!String.IsNullOrWhiteSpace(progFiles))roots.Add(progFiles);
        string progFilesX86=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if(!String.IsNullOrWhiteSpace(progFilesX86))roots.Add(progFilesX86);
        foreach(string baseDir in roots){
            if(!Directory.Exists(baseDir))continue;
            string[] dirs;
            try{dirs=Directory.GetDirectories(baseDir,"Python3*");}catch{continue;}
            foreach(string d in dirs.OrderByDescending(x=>x,StringComparer.OrdinalIgnoreCase)){
                string cand=Path.Combine(d,"python.exe");
                if(!seen.Add(cand))continue;
                if(IsValidPython(cand))yield return cand;
            }
        }
    }
    internal static string FindSystemPython(){
        return EnumerateSystemPythons().FirstOrDefault();
    }
    internal static bool HasOpenCv(string exePath){
        if(String.IsNullOrWhiteSpace(exePath))return false;
        try{
            if(!File.Exists(exePath) || new FileInfo(exePath).Length==0)return false;
            var start=new ProcessStartInfo(exePath,"-E -B -c \"import cv2, numpy\""){
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardOutput=true,RedirectStandardError=true
            };
            using(var process=Process.Start(start)){
                if(process==null)return false;
                var stdout=process.StandardOutput.ReadToEndAsync();
                var stderr=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(10000)){
                    try{process.Kill();}catch{}
                    return false;
                }
                return process.ExitCode==0;
            }
        }catch(Exception){return false;}
    }
    internal static string FindOpenCvPython(string root){
        foreach(string cand in EnumerateSystemPythons()){
            if(HasOpenCv(cand))return cand;
        }
        string portable=PortablePythonExe(root);
        return HasOpenCv(portable)?portable:null;
    }
    internal static string FindPython(string root){
        string sysPy=FindSystemPython();
        if(sysPy!=null)return sysPy;
        string portable=PortablePythonExe(root);
        return IsValidPython(portable)?portable:null;
    }
    static void ExtractZipSafely(byte[] zipBytes,string targetDir,bool skipDistInfo=false){
        Directory.CreateDirectory(targetDir);
        string fullTarget=Path.GetFullPath(targetDir).TrimEnd('\\','/');
        string prefix=fullTarget+Path.DirectorySeparatorChar;
        using(var mem=new MemoryStream(zipBytes))
        using(var archive=new ZipArchive(mem,ZipArchiveMode.Read)){
            foreach(var entry in archive.Entries){
                string raw=entry.FullName??"";
                if(String.IsNullOrEmpty(raw))continue;
                if(raw.Contains(":") || raw.StartsWith("/") || raw.StartsWith("\\") || Path.IsPathRooted(raw))
                    throw new InvalidDataException("Unsafe archive path: "+raw);
                var segments=raw.Split(new[]{'/','\\'},StringSplitOptions.RemoveEmptyEntries);
                if(segments.Length==0)continue;
                foreach(string seg in segments){
                    if(seg=="." || seg=="..")throw new InvalidDataException("Path traversal in archive: "+raw);
                }
                if(skipDistInfo && segments[0].EndsWith(".dist-info",StringComparison.OrdinalIgnoreCase))continue;
                string normalized=String.Join(Path.DirectorySeparatorChar.ToString(),segments);
                string destPath=Path.GetFullPath(Path.Combine(fullTarget,normalized));
                if(!destPath.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Archive entry escapes target directory: "+raw);
                if((raw.EndsWith("/",StringComparison.Ordinal) || raw.EndsWith("\\",StringComparison.Ordinal)) && String.IsNullOrEmpty(entry.Name)){
                    Directory.CreateDirectory(destPath);
                    continue;
                }
                string parent=Path.GetDirectoryName(destPath);
                if(!String.IsNullOrEmpty(parent))Directory.CreateDirectory(parent);
                using(var src=entry.Open())
                using(var dst=File.Create(destPath))src.CopyTo(dst);
            }
        }
    }
    static void EnableSitePackagesPth(string pythonDir){
        if(!Directory.Exists(pythonDir))return;
        foreach(string pth in Directory.GetFiles(pythonDir,"python*._pth")){
            string content=File.ReadAllText(pth,Encoding.UTF8);
            var lines=content.Replace("\r\n","\n").Split('\n');
            if(lines.Any(l=>String.Equals(l.Trim(),"site-packages",StringComparison.OrdinalIgnoreCase)))continue;
            string sep=content.EndsWith("\n",StringComparison.Ordinal)?"":"\n";
            File.WriteAllText(pth,content+sep+"site-packages\n",new UTF8Encoding(false));
        }
    }
    static async Task<byte[]> DownloadVerifiedAsync(string url,string expectedSha256,Func<string,Task<byte[]>> download,string label){
        byte[] bytes=await (download!=null
            ? download(url)
            : pythonClient.GetByteArrayAsync(url)).ConfigureAwait(false);
        string expected=expectedSha256.Trim().ToLowerInvariant();
        string actual;
        using(var sha=SHA256.Create())
            actual=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        if(!String.Equals(actual,expected,StringComparison.Ordinal))
            throw new InvalidDataException(label);
        return bytes;
    }
    internal static async Task<string> EnsureOpenCvPythonAsync(
            string root,
            Func<string,Task<byte[]>> download=null,
            Func<string> findOpenCv=null,
            Func<string,bool> validatePython=null,
            Func<string,bool> validateOpenCv=null,
            string expectedPythonSha256=null,
            string expectedNumpySha256=null,
            string expectedOpenCvSha256=null){
        var checkOpenCv=validateOpenCv??HasOpenCv;
        string existing=findOpenCv!=null?findOpenCv():FindOpenCvPython(root);
        if(!String.IsNullOrEmpty(existing) && checkOpenCv(existing))return existing;
        await openCvLock.WaitAsync().ConfigureAwait(false);
        try{
            existing=findOpenCv!=null?findOpenCv():FindOpenCvPython(root);
            if(!String.IsNullOrEmpty(existing) && checkOpenCv(existing))return existing;
            string portableDir=PortablePythonDir(root);
            string portableExe=PortablePythonExe(root);
            // Always keep portable wheels isolated under runtime\python, never touch system Python.
            await EnsurePythonAsync(root,download,()=>null,expectedPythonSha256,validatePython).ConfigureAwait(false);
            if(checkOpenCv(portableExe))return portableExe;
            byte[] numpyBytes=await DownloadVerifiedAsync(
                NumpyWheelUrl,expectedNumpySha256??NumpyWheelSha256,download,
                L.T("NumPy 依赖校验失败（SHA-256 不匹配）。","NumPy パッケージの SHA-256 検証に失敗しました。","NumPy wheel failed SHA-256 verification.")).ConfigureAwait(false);
            byte[] cvBytes=await DownloadVerifiedAsync(
                OpenCvWheelUrl,expectedOpenCvSha256??OpenCvWheelSha256,download,
                L.T("OpenCV 依赖校验失败（SHA-256 不匹配）。","OpenCV パッケージの SHA-256 検証に失敗しました。","OpenCV wheel failed SHA-256 verification.")).ConfigureAwait(false);
            string staging=Path.Combine(portableDir,".site-"+Guid.NewGuid().ToString("N"));
            string siteDir=Path.Combine(portableDir,"site-packages");
            try{
                ExtractZipSafely(numpyBytes,staging,true);
                ExtractZipSafely(cvBytes,staging,true);
                if(Directory.Exists(siteDir))Directory.Delete(siteDir,true);
                Directory.Move(staging,siteDir);
                EnableSitePackagesPth(portableDir);
            }finally{
                if(Directory.Exists(staging)){
                    try{Directory.Delete(staging,true);}catch{}
                }
            }
            if(!checkOpenCv(portableExe))
                throw new InvalidOperationException(L.T(
                    "便携版 OpenCV 环境加载失败。",
                    "ポータブル OpenCV 環境を読み込めませんでした。",
                    "Portable OpenCV environment failed to load."));
            return portableExe;
        }finally{openCvLock.Release();}
    }
    internal static async Task<string> EnsurePythonAsync(
            string root,
            Func<string,Task<byte[]>> download=null,
            Func<string> findSystem=null,
            string expectedSha256=null,
            Func<string,bool> validate=null){
        var checkValid=validate??IsValidPython;
        string sysPy=findSystem!=null?findSystem():FindSystemPython();
        if(!String.IsNullOrEmpty(sysPy) && checkValid(sysPy))return sysPy;
        string portableExe=PortablePythonExe(root);
        if(checkValid(portableExe))return portableExe;
        await pythonLock.WaitAsync().ConfigureAwait(false);
        try{
            if(checkValid(portableExe))return portableExe;
            byte[] bytes=await (download!=null
                ? download(PortablePythonUrl)
                : pythonClient.GetByteArrayAsync(PortablePythonUrl)).ConfigureAwait(false);
            string expected=(expectedSha256??PortablePythonSha256).Trim().ToLowerInvariant();
            string actual;
            using(var sha=SHA256.Create())
                actual=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            if(!String.Equals(actual,expected,StringComparison.Ordinal))
                throw new InvalidDataException(L.T(
                    "便携版 Python 运行环境校验失败（SHA-256 不匹配），已停止安装。",
                    "ポータブル Python パッケージの SHA-256 検証に失敗しました。",
                    "Portable Python package failed SHA-256 verification."));
            string runtimeDir=Path.Combine(root,"runtime");
            Directory.CreateDirectory(runtimeDir);
            string staging=Path.Combine(runtimeDir,".python-"+Guid.NewGuid().ToString("N"));
            try{
                ExtractZipSafely(bytes,staging);
                string stagedExe=Path.Combine(staging,"python.exe");
                if(!checkValid(stagedExe))
                    throw new InvalidOperationException(L.T(
                        "便携版 Python 运行环境解压后无法正常运行。",
                        "展開後のポータブル Python を起動できませんでした。",
                        "Extracted portable Python failed to run."));
                string targetDir=PortablePythonDir(root);
                if(Directory.Exists(targetDir))Directory.Delete(targetDir,true);
                Directory.Move(staging,targetDir);
            }finally{
                if(Directory.Exists(staging)){
                    try{Directory.Delete(staging,true);}catch{}
                }
            }
            return portableExe;
        }finally{pythonLock.Release();}
    }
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
    internal static Task RunAsync(string root,string pythonExe=null){
        return Task.Run(()=>{
            var shell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            var script=Path.Combine(root,"scripts","setup.ps1");
            string args="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+script+"\" -UseBundledLauncher";
            if(!String.IsNullOrWhiteSpace(pythonExe))args+=" -PythonPath \""+pythonExe+"\"";
            var start=new ProcessStartInfo(shell,args){
                UseShellExecute=false,WorkingDirectory=root,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
            };
            using(var process=Process.Start(start)){
                if(!process.WaitForExit(180000)){
                    process.Kill();
                    throw new TimeoutException(L.T("初始化超时。","セットアップがタイムアウトしました。","Setup timed out."));
                }
                if(process.ExitCode!=0 || !File.Exists(Path.Combine(root,"runtime","Desktop.exe")))
                    throw new InvalidOperationException(L.T(
                        "初始化失败。请确认网络正常且启动器目录可写。",
                        "初期化に失敗しました。ネットワーク接続とフォルダーの書き込み権限を確認してください。",
                        "Setup failed. Check your network connection and folder write permissions."));
            }
        });
    }
 }

 internal sealed partial class Desktop {
    readonly LauncherSetup launcherSetup=new LauncherSetup();
    readonly HashSet<Game> launcherInstallers=new HashSet<Game>();
    bool setupExecuting,setupPreparingPython;

    string SetupStatus(Game g){
        if(launcherInstallers.Contains(g))return L.T("正在安装启动器","ランチャーをインストール中","Installing launcher");
        if(setupPreparingPython && g.HasOfficialLauncher)return L.T("正在准备 Python","Python を準備中","Preparing Python");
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
            string pythonExe=LauncherSetup.FindPython(Store.Root);
            if(String.IsNullOrEmpty(pythonExe)){
                setupPreparingPython=true;
                PlayState();Status();
                pythonExe=await LauncherSetup.EnsurePythonAsync(Store.Root);
                setupPreparingPython=false;
                PlayState();Status();
            }
            if(closing || !Store.Config.online || !game.HasOfficialLauncher)return false;
            setupExecuting=true;
            await LauncherSetup.RunAsync(Store.Root,pythonExe);
            if(!game.HasProvider)throw new InvalidOperationException(L.T(
                "未生成游戏同步组件。","同期コンポーネントが作成されませんでした。","The game sync component was not created."));
            return true;
        }catch(Exception ex){
            if(!closing)Warn(L.F("{0}\n请检查网络和安装目录，点击「安装」可重试。",
                "{0}\n接続とインストール先を確認し、「インストール」で再試行してください。",
                "{0}\nCheck your connection and install folder, then click Install to retry.",ex.Message));
            return false;
        }finally{setupPreparingPython=false;setupExecuting=false;}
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
