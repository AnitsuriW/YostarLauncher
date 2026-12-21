using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace YostarDesktop {
 public sealed class LauncherRelease {
    public string version,tag,name,notes,htmlUrl,zipName,zipUrl,sumsUrl;
    public long zipSize;
 }

 public sealed class UpdateCheckResult {
    public bool checkedOk;
    public LauncherRelease release;
    public string error;
 }

 public sealed class UpdateProgress {
    public string stage;
    public long received,total;
    public double bytesPerSec;
    public int Percent {
        get {
            if(stage=="verifying" || stage=="extracting")return 100;
            if(total>0 && received>=0)return Math.Max(0,Math.Min(100,(int)((received*100L)/total)));
            return 0;
        }
    }
    public double Ratio {
        get {
            if(stage=="verifying" || stage=="extracting")return 1.0;
            if(total>0 && received>=0)return Math.Max(0.0,Math.Min(1.0,(double)received/total));
            return 0.0;
        }
    }
 }

 internal static class SelfUpdater {
    public const string LatestReleaseUrl="https://api.github.com/repos/AnitsuriW/YostarLauncher/releases/latest";
    public const string ReleasesPageUrl="https://github.com/AnitsuriW/YostarLauncher/releases";
    public static readonly TimeSpan AutoCheckInterval=TimeSpan.FromHours(6);

    sealed class ReleaseDto {
        public string tag_name,name,body,html_url;
        public bool draft,prerelease;
        public AssetDto[] assets;
    }
    sealed class AssetDto {
        public string name,browser_download_url;
        public long size;
    }

    static readonly string[] ProtectedRoots=new[]{"data","providers","runtime","work",".git"};
    static readonly Regex HeadingPrefix=new Regex(@"(?m)^[ \t]{0,3}#{1,6}[ \t]*",RegexOptions.Compiled);
    static readonly Regex BulletPrefix=new Regex(@"(?m)^([ \t]*)[-+*][ \t]+",RegexOptions.Compiled);
    static readonly Regex MarkdownLink=new Regex(@"\[([^\]]+)\]\((https?://[^\s\)]+)\)",RegexOptions.Compiled);
    static readonly Regex ExtraBlanks=new Regex(@"\n{3,}",RegexOptions.Compiled);
    static readonly Regex SumLine=new Regex(@"^\s*([0-9a-fA-F]{64})\s+[*]?(.+?)\s*$",RegexOptions.Compiled);
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=4*1024*1024};
    static readonly HttpClient Client=CreateClient();

    static HttpClient CreateClient(){
        OperatorUpdate.EnsureTls();
        var client=new HttpClient(new HttpClientHandler{
            UseCookies=false,
            AllowAutoRedirect=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        }){Timeout=TimeSpan.FromMinutes(10),MaxResponseContentBufferSize=64*1024*1024};
        return client;
    }

    public static string CurrentVersionString {
        get {return Assembly.GetExecutingAssembly().GetName().Version.ToString(3);}
    }

    public static string UserAgent {
        get {return "YostarLauncher/"+CurrentVersionString;}
    }

    public static Version CurrentVersion {
        get {return Store.VersionNumber(CurrentVersionString);}
    }

    public static bool AllowedDownloadHost(Uri uri){
        if(uri==null || !uri.IsAbsoluteUri)return false;
        if(!String.Equals(uri.Scheme,Uri.UriSchemeHttps,StringComparison.OrdinalIgnoreCase))return false;
        if(!String.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort)return false;
        string host=(uri.Host??"").Trim().ToLowerInvariant();
        if(String.IsNullOrEmpty(host))return false;
        if(host=="api.github.com" || host=="github.com" ||
           host=="objects.githubusercontent.com" || host=="release-assets.githubusercontent.com" ||
           host=="codeload.github.com")
            return true;
        return host.EndsWith(".githubusercontent.com",StringComparison.Ordinal);
    }

    static bool AllowedDownloadUrl(string url){
        Uri uri;
        return Uri.TryCreate(url,UriKind.Absolute,out uri) && AllowedDownloadHost(uri);
    }

    public static bool ShouldAutoCheck(Settings config,DateTimeOffset nowUtc){
        if(config==null || String.IsNullOrWhiteSpace(config.lastUpdateCheckUtc))return true;
        DateTimeOffset last;
        if(!DateTimeOffset.TryParse(config.lastUpdateCheckUtc,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out last))
            return true;
        return (nowUtc-last)>=AutoCheckInterval;
    }

    public static string FormatReleaseNotes(string markdown){
        if(String.IsNullOrWhiteSpace(markdown))
            return L.T("此版本未提供更新说明。","このバージョンのリリースノートはありません。","No release notes were provided for this release.");
        string s=markdown.Replace("\r\n","\n").Replace("\r","\n");
        s=HeadingPrefix.Replace(s,"");
        s=BulletPrefix.Replace(s,"$1• ");
        s=MarkdownLink.Replace(s,"$1");
        s=s.Replace("**","").Replace("__","").Replace("`","");
        s=ExtraBlanks.Replace(s,"\n\n").Trim();
        if(String.IsNullOrWhiteSpace(s))
            return L.T("此版本未提供更新说明。","このバージョンのリリースノートはありません。","No release notes were provided for this release.");
        return s;
    }

    public static LauncherRelease ParseRelease(string json,Version currentVersion){
        if(String.IsNullOrWhiteSpace(json))return null;
        ReleaseDto dto;
        try{dto=Json.Deserialize<ReleaseDto>(json);}
        catch(Exception){return null;}
        if(dto==null || dto.draft || dto.prerelease || String.IsNullOrWhiteSpace(dto.tag_name))return null;
        string cleanTag=dto.tag_name.Trim();
        string verText=cleanTag.TrimStart('v','V');
        Version remote=Store.VersionNumber(verText);
        if(remote==null)return null;
        if(currentVersion!=null && remote<=currentVersion)return null;
        if(dto.assets==null || dto.assets.Length==0)return null;

        string normalizedVer=remote.ToString(3);
        string preferredZip="YostarLauncher-v"+normalizedVer+".zip";
        AssetDto zipAsset=null,sumsAsset=null;
        for(int i=0;i<dto.assets.Length;i++){
            var a=dto.assets[i];
            if(a==null || String.IsNullOrWhiteSpace(a.name) || !AllowedDownloadUrl(a.browser_download_url))continue;
            if(String.Equals(a.name,preferredZip,StringComparison.OrdinalIgnoreCase)){
                zipAsset=a;
            }else if(zipAsset==null &&
                     a.name.StartsWith("YostarLauncher",StringComparison.OrdinalIgnoreCase) &&
                     a.name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)){
                zipAsset=a;
            }
            if(String.Equals(a.name,"SHA256SUMS.txt",StringComparison.OrdinalIgnoreCase)){
                sumsAsset=a;
            }
        }
        if(zipAsset==null || sumsAsset==null)return null;

        Uri htmlUri;
        string htmlUrl=ReleasesPageUrl;
        if(Uri.TryCreate(dto.html_url,UriKind.Absolute,out htmlUri) &&
           String.Equals(htmlUri.Scheme,Uri.UriSchemeHttps,StringComparison.OrdinalIgnoreCase) &&
           (String.Equals(htmlUri.Host,"github.com",StringComparison.OrdinalIgnoreCase) ||
            htmlUri.Host.EndsWith(".github.com",StringComparison.OrdinalIgnoreCase))){
            htmlUrl=htmlUri.AbsoluteUri;
        }

        string title=String.IsNullOrWhiteSpace(dto.name)?("v"+normalizedVer):dto.name.Trim();
        return new LauncherRelease{
            version=normalizedVer,
            tag=cleanTag,
            name=title,
            notes=FormatReleaseNotes(dto.body),
            htmlUrl=htmlUrl,
            zipName=zipAsset.name,
            zipUrl=zipAsset.browser_download_url,
            zipSize=zipAsset.size,
            sumsUrl=sumsAsset.browser_download_url
        };
    }

    public static string ParseSha256Sums(string text,string fileName){
        if(String.IsNullOrWhiteSpace(text) || String.IsNullOrWhiteSpace(fileName))return null;
        string target=fileName.Trim().TrimStart('.','/','\\');
        var lines=text.Replace("\r\n","\n").Replace("\r","\n").Split('\n');
        for(int i=0;i<lines.Length;i++){
            var m=SumLine.Match(lines[i]);
            if(!m.Success)continue;
            string name=m.Groups[2].Value.Trim();
            if(name.StartsWith("./",StringComparison.Ordinal) || name.StartsWith(".\\",StringComparison.Ordinal))
                name=name.Substring(2);
            if(String.Equals(name,target,StringComparison.OrdinalIgnoreCase))
                return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    public static string ComputeSha256(string filePath){
        using(var sha=SHA256.Create())
        using(var stream=File.OpenRead(filePath)){
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
    }

    public static bool VerifySha256(string filePath,string expectedHex){
        if(String.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || String.IsNullOrWhiteSpace(expectedHex))
            return false;
        string clean=expectedHex.Trim().ToLowerInvariant();
        if(clean.Length!=64)return false;
        return String.Equals(ComputeSha256(filePath),clean,StringComparison.Ordinal);
    }

    public static void ExtractSafely(string zipPath,string stagingDir){
        if(String.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            throw new FileNotFoundException("Update package missing",zipPath);
        if(Directory.Exists(stagingDir))Directory.Delete(stagingDir,true);
        Directory.CreateDirectory(stagingDir);
        string fullStaging=Path.GetFullPath(stagingDir).TrimEnd('\\','/');
        string stagingPrefix=fullStaging+Path.DirectorySeparatorChar;

        using(var archive=ZipFile.OpenRead(zipPath)){
            foreach(var entry in archive.Entries){
                string raw=entry.FullName??"";
                if(String.IsNullOrEmpty(raw))continue;
                if(raw.Contains(":") || raw.StartsWith("/") || raw.StartsWith("\\") || Path.IsPathRooted(raw))
                    throw new InvalidDataException("Unsafe archive path: "+raw);
                var segments=raw.Split(new[]{'/','\\'},StringSplitOptions.RemoveEmptyEntries);
                if(segments.Length==0)continue;
                for(int i=0;i<segments.Length;i++){
                    if(segments[i]=="." || segments[i]=="..")
                        throw new InvalidDataException("Path traversal in archive: "+raw);
                }
                for(int i=0;i<ProtectedRoots.Length;i++){
                    if(String.Equals(segments[0],ProtectedRoots[i],StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Protected directory in archive: "+raw);
                }
                string normalized=String.Join(Path.DirectorySeparatorChar.ToString(),segments);
                string destPath=Path.GetFullPath(Path.Combine(fullStaging,normalized));
                if(!destPath.StartsWith(stagingPrefix,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Archive entry escapes staging directory: "+raw);
                if((raw.EndsWith("/",StringComparison.Ordinal) || raw.EndsWith("\\",StringComparison.Ordinal)) && String.IsNullOrEmpty(entry.Name)){
                    Directory.CreateDirectory(destPath);
                    continue;
                }
                string parent=Path.GetDirectoryName(destPath);
                if(!String.IsNullOrEmpty(parent))Directory.CreateDirectory(parent);
                using(var src=entry.Open())
                using(var dst=File.Create(destPath)){
                    src.CopyTo(dst);
                }
            }
        }
        if(!File.Exists(Path.Combine(fullStaging,"Yostar Launcher.exe")))
            throw new InvalidDataException("Update package missing Yostar Launcher.exe");
    }

    static async Task<HttpResponseMessage> SendAllowedAsync(string url,HttpCompletionOption option,bool githubApi,CancellationToken ct){
        Uri current;
        if(!Uri.TryCreate(url,UriKind.Absolute,out current))
            throw new InvalidDataException("Invalid URL");
        for(int hop=0;hop<=6;hop++){
            if(!AllowedDownloadHost(current))
                throw new InvalidDataException("Untrusted host: "+current.Host);
            using(var req=new HttpRequestMessage(HttpMethod.Get,current)){
                req.Headers.TryAddWithoutValidation("User-Agent","YostarLauncher/"+CurrentVersionString);
                if(githubApi && String.Equals(current.Host,"api.github.com",StringComparison.OrdinalIgnoreCase)){
                    req.Headers.TryAddWithoutValidation("Accept","application/vnd.github+json");
                    req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version","2022-11-28");
                }
                var resp=await Client.SendAsync(req,option,ct).ConfigureAwait(false);
                int code=(int)resp.StatusCode;
                if(code==301 || code==302 || code==303 || code==307 || code==308){
                    var loc=resp.Headers.Location;
                    resp.Dispose();
                    if(loc==null)throw new InvalidDataException("Redirect missing location");
                    current=loc.IsAbsoluteUri?loc:new Uri(current,loc);
                    continue;
                }
                return resp;
            }
        }
        throw new InvalidDataException("Too many redirects");
    }

    public static async Task<UpdateCheckResult> CheckLatestAsync(Version currentVersion,Func<string,Task<string>> fetchJson=null){
        try{
            string body;
            if(fetchJson!=null){
                body=await fetchJson(LatestReleaseUrl).ConfigureAwait(false);
            }else{
                using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using(var resp=await SendAllowedAsync(LatestReleaseUrl,HttpCompletionOption.ResponseContentRead,true,cts.Token).ConfigureAwait(false)){
                    if(!resp.IsSuccessStatusCode)
                        return new UpdateCheckResult{checkedOk=false,error="HTTP "+(int)resp.StatusCode};
                    body=await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
            return new UpdateCheckResult{checkedOk=true,release=ParseRelease(body,currentVersion)};
        }catch(Exception ex){
            return new UpdateCheckResult{checkedOk=false,error=ex.Message};
        }
    }

    public static async Task<string> DownloadAndStageAsync(LauncherRelease release,Action<UpdateProgress> onProgress,CancellationToken ct){
        if(release==null)throw new ArgumentNullException("release");
        string updateRoot=Path.Combine(Store.Root,"work","update");
        string downloadDir=Path.Combine(updateRoot,"download");
        string stagingDir=Path.Combine(updateRoot,"staging");
        Directory.CreateDirectory(downloadDir);

        string sumsText;
        using(var resp=await SendAllowedAsync(release.sumsUrl,HttpCompletionOption.ResponseContentRead,false,ct).ConfigureAwait(false)){
            resp.EnsureSuccessStatusCode();
            sumsText=await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        string expectedHash=ParseSha256Sums(sumsText,release.zipName);
        if(expectedHash==null)
            throw new InvalidDataException(L.T("校验文件不包含目标安装包哈希。","SHA256SUMS.txt にパッケージのハッシュが含まれていません。","SHA256SUMS.txt does not list the release archive."));

        string safeName=Path.GetFileName(release.zipName);
        string partPath=Path.Combine(downloadDir,safeName+".part");
        string zipPath=Path.Combine(downloadDir,safeName);
        if(File.Exists(partPath))File.Delete(partPath);
        if(File.Exists(zipPath))File.Delete(zipPath);

        try{
            using(var resp=await SendAllowedAsync(release.zipUrl,HttpCompletionOption.ResponseHeadersRead,false,ct).ConfigureAwait(false)){
                resp.EnsureSuccessStatusCode();
                long total=resp.Content.Headers.ContentLength ?? release.zipSize;
                if(onProgress!=null)onProgress(new UpdateProgress{stage="downloading",received=0,total=total,bytesPerSec=0.0});
                var buffer=new byte[81920];
                var samples=new Queue<KeyValuePair<double,long>>();
                var sw=Stopwatch.StartNew();
                long received=0;
                double lastReport=-1.0,speed=0.0;
                using(var net=await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var file=new FileStream(partPath,FileMode.Create,FileAccess.Write,FileShare.None,81920,true)){
                    while(true){
                        int read=await net.ReadAsync(buffer,0,buffer.Length,ct).ConfigureAwait(false);
                        if(read<=0)break;
                        await file.WriteAsync(buffer,0,read,ct).ConfigureAwait(false);
                        received+=read;
                        double now=sw.Elapsed.TotalSeconds;
                        samples.Enqueue(new KeyValuePair<double,long>(now,received));
                        while(samples.Count>2 && now-samples.Peek().Key>3.5)samples.Dequeue();
                        var oldest=samples.Peek();
                        double dt=now-oldest.Key;
                        if(dt>=0.35)speed=(received-oldest.Value)>0?(received-oldest.Value)/dt:0.0;
                        if(now-lastReport>=0.12 || (total>0 && received>=total)){
                            lastReport=now;
                            if(onProgress!=null)onProgress(new UpdateProgress{stage="downloading",received=received,total=total,bytesPerSec=speed});
                        }
                    }
                }
            }
            File.Move(partPath,zipPath);
            if(onProgress!=null)onProgress(new UpdateProgress{stage="verifying",received=release.zipSize,total=release.zipSize,bytesPerSec=0.0});
            await Task.Run(()=>{
                if(!VerifySha256(zipPath,expectedHash))
                    throw new InvalidDataException(L.T("更新包 SHA-256 校验失败，已中止更新。","更新パッケージの SHA-256 検証に失敗しました。","Update archive SHA-256 verification failed."));
                if(onProgress!=null)onProgress(new UpdateProgress{stage="extracting",received=release.zipSize,total=release.zipSize,bytesPerSec=0.0});
                ExtractSafely(zipPath,stagingDir);
            },ct).ConfigureAwait(false);
            return stagingDir;
        }catch(Exception){
            try{if(File.Exists(partPath))File.Delete(partPath);}catch(Exception){}
            try{if(File.Exists(zipPath))File.Delete(zipPath);}catch(Exception){}
            throw;
        }
    }

    static string PsLiteral(string value){
        return "'"+(value??"").Replace("'","''")+"'";
    }

    public static void WriteApplyScript(string scriptPath,string stagingDir,string appRoot,int currentPid){
        string updateRoot=Path.Combine(appRoot,"work","update");
        string backupDir=Path.Combine(updateRoot,"backup");
        string downloadDir=Path.Combine(updateRoot,"download");
        string errorLog=Path.Combine(updateRoot,"apply-error.log");
        var sb=new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine("$targetPid = "+currentPid);
        sb.AppendLine("$stagingDir = "+PsLiteral(stagingDir));
        sb.AppendLine("$appRoot = "+PsLiteral(appRoot));
        sb.AppendLine("$backupDir = "+PsLiteral(backupDir));
        sb.AppendLine("$downloadDir = "+PsLiteral(downloadDir));
        sb.AppendLine("$errorLog = "+PsLiteral(errorLog));
        sb.AppendLine("$exeName = 'Yostar Launcher.exe'");
        sb.AppendLine("$exeTarget = Join-Path $appRoot $exeName");
        sb.AppendLine("$rootFiles = @($exeName, 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll', 'WebView2Loader.dll', 'README.md', 'LICENSE', 'THIRD_PARTY_NOTICES.md')");
        sb.AppendLine("$distDirs = @('assets', 'config', 'dicts', 'docs', 'scripts', 'src')");
        sb.AppendLine("$backupExe = $null");
        sb.AppendLine("try {");
        sb.AppendLine("    if ($targetPid -gt 0) {");
        sb.AppendLine("        Wait-Process -Id $targetPid -Timeout 30 -ErrorAction SilentlyContinue");
        sb.AppendLine("    }");
        sb.AppendLine("    Start-Sleep -Milliseconds 350");
        sb.AppendLine("    New-Item -ItemType Directory -Force -Path $backupDir | Out-Null");
        sb.AppendLine("    if (Test-Path $exeTarget -PathType Leaf) {");
        sb.AppendLine("        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'");
        sb.AppendLine("        $backupExe = Join-Path $backupDir (\"Yostar Launcher-$stamp.exe\")");
        sb.AppendLine("        Copy-Item -Path $exeTarget -Destination $backupExe -Force");
        sb.AppendLine("        Get-ChildItem -Path $backupDir -Filter 'Yostar Launcher-*.exe' -File | Sort-Object LastWriteTime -Descending | Select-Object -Skip 3 | Remove-Item -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("    }");
        sb.AppendLine("    foreach ($name in $rootFiles) {");
        sb.AppendLine("        $src = Join-Path $stagingDir $name");
        sb.AppendLine("        if (-not (Test-Path $src -PathType Leaf)) { continue }");
        sb.AppendLine("        $dst = Join-Path $appRoot $name");
        sb.AppendLine("        $copied = $false");
        sb.AppendLine("        for ($try = 0; $try -lt 10; $try++) {");
        sb.AppendLine("            try { Copy-Item -Path $src -Destination $dst -Force; $copied = $true; break }");
        sb.AppendLine("            catch { Start-Sleep -Milliseconds 350 }");
        sb.AppendLine("        }");
        sb.AppendLine("        if (-not $copied) { throw \"Failed to replace $dst\" }");
        sb.AppendLine("    }");
        sb.AppendLine("    foreach ($dir in $distDirs) {");
        sb.AppendLine("        $srcDir = Join-Path $stagingDir $dir");
        sb.AppendLine("        if (-not (Test-Path $srcDir -PathType Container)) { continue }");
        sb.AppendLine("        $dstDir = Join-Path $appRoot $dir");
        sb.AppendLine("        New-Item -ItemType Directory -Force -Path $dstDir | Out-Null");
        sb.AppendLine("        Copy-Item -Path (Join-Path $srcDir '*') -Destination $dstDir -Recurse -Force");
        sb.AppendLine("    }");
        sb.AppendLine("    if (Test-Path $stagingDir) { Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue }");
        sb.AppendLine("    if (Test-Path $downloadDir) { Remove-Item -Path $downloadDir -Recurse -Force -ErrorAction SilentlyContinue }");
        sb.AppendLine("    Start-Process -FilePath $exeTarget -WorkingDirectory $appRoot");
        sb.AppendLine("} catch {");
        sb.AppendLine("    try { $_ | Out-String | Set-Content -Path $errorLog -Encoding UTF8 } catch {}");
        sb.AppendLine("    if (-not (Test-Path $exeTarget -PathType Leaf) -and $backupExe -and (Test-Path $backupExe -PathType Leaf)) {");
        sb.AppendLine("        try { Copy-Item -Path $backupExe -Destination $exeTarget -Force } catch {}");
        sb.AppendLine("    }");
        sb.AppendLine("    if (Test-Path $exeTarget -PathType Leaf) {");
        sb.AppendLine("        try { Start-Process -FilePath $exeTarget -WorkingDirectory $appRoot } catch {}");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        string dirPath=Path.GetDirectoryName(scriptPath);
        if(!String.IsNullOrEmpty(dirPath))Directory.CreateDirectory(dirPath);
        File.WriteAllText(scriptPath,sb.ToString(),new UTF8Encoding(true));
    }

    public static void LaunchApplyScript(string stagingDir,string appRoot,int currentPid){
        string scriptPath=Path.Combine(appRoot,"work","update","apply-update.ps1");
        WriteApplyScript(scriptPath,stagingDir,appRoot,currentPid);
        var psi=new ProcessStartInfo("powershell.exe",
            "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \""+scriptPath+"\""){
            UseShellExecute=false,
            CreateNoWindow=true,
            WindowStyle=ProcessWindowStyle.Hidden,
            WorkingDirectory=appRoot
        };
        Process.Start(psi);
    }
 }
}
