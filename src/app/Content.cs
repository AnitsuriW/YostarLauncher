using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace YostarDesktop {
 // Time is supplied by the window's monotonic clock, in seconds.
 internal sealed class VersionSchedule {
    internal long LastFormal=-1,LastPreload=-1,Retry,LimitedUntil;
    internal int FormalFailures,PreloadFailures;
    internal bool Pending,Full,FullInFlight,News;
    VersionData fallback;
    internal bool Accept(VersionData current,VersionData next,string local){
        // A single high cached response must not permanently pin the launcher.
        // Confirm rollback twice and never accept a version below the installation.
        bool valid=new VersionData().Accepts(next,local);
        bool accept=valid && (current==null || current.Accepts(next,local) ||
            (fallback!=null && fallback.game_latest_version==next.game_latest_version &&
             fallback.game_lowest_version==next.game_lowest_version &&
             fallback.game_latest_file_path==next.game_latest_file_path));
        fallback=valid && !accept?next:null;
        return accept;
    }
    internal void BeginRefresh(bool versionsOnly,bool contentOnly){
        if(!versionsOnly)Full=News=false;
        FullInFlight=!versionsOnly && !contentOnly;
        if(!contentOnly)Pending=false;
    }
    internal void RequestFull(){
        if(!FullInFlight)Full=true;
    }
    internal bool CanRestore(long now){
        return FormalFailures==0 && PreloadFailures==0 && LastPreload>=0 && Retry<=now && LimitedUntil<=now;
    }
    internal long Next(bool focus){
        if(Full || News)return LimitedUntil;
        if(Pending || FormalFailures>0 || PreloadFailures>0 || LastFormal<0 || LastPreload<0)
            return Math.Max(Retry,LimitedUntil);
        return Math.Max(Math.Max(Retry,LimitedUntil),Math.Min(LastFormal,LastPreload)+(focus?120:600));
    }
    internal bool Due(long now,bool focus){
        return now>=Next(focus);
    }
    internal void Complete(long now,bool game,bool preload,int retryAfter){
        if(game)LastFormal=now;
        if(preload)LastPreload=now;
        FormalFailures=game?0:Math.Min(4,FormalFailures+1);
        PreloadFailures=preload?0:Math.Min(4,PreloadFailures+1);
        LimitedUntil=Math.Max(LimitedUntil,now+retryAfter);
        Retry=now+new[]{0,60,180,300,600}[Math.Max(FormalFailures,PreloadFailures)];
    }
 }
 public sealed class Game {
    public string id, accountKey, name, jp, en, site, news, cdn, launcherFeed, payment, exe, process;
    public string PaymentUrl {
        get {
            Uri uri;
            if(!String.IsNullOrWhiteSpace(payment) && Store.Web(payment) && Uri.TryCreate(payment,UriKind.Absolute,out uri) &&
               uri.IsDefaultPort && String.Equals(uri.Host,"payment.yostar.co.jp",StringComparison.OrdinalIgnoreCase))
                return uri.AbsoluteUri;
            return Store.Payment;
        }
    }
    public string[] args;
    public string DisplayName {
        get {
            if(L.IsJa)return !String.IsNullOrEmpty(jp)?jp:name;
            if(L.IsEn)return System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase((en??jp??name).ToLowerInvariant());
            return name;
        }
    }
    public string Assets { get {return Path.Combine(Store.Root,"assets",id);} }
    public string LocalFile { get {return Path.Combine(Store.Profile,id+".json");} }
    public string Folder {
        get {string dir; return Store.Config.folders.TryGetValue(id,out dir)?dir:Path.Combine(Directory.GetParent(Store.Root).FullName,id);}
    }
    public Install Inspect(string dir) {
        var info=Store.Read<Install>(Path.Combine(dir,"game-launcher-config.json"));
        if(info==null || info.tag!=id || String.IsNullOrEmpty(info.name)) return null;
        string file=info.name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?info.name:info.name+".exe";
        if(!String.Equals(file,exe,StringComparison.OrdinalIgnoreCase) ||
           !(info.@params??new string[0]).SequenceEqual(args) || !File.Exists(Path.Combine(dir,exe)) ||
           (process!=null && !File.Exists(Path.Combine(dir,process)))) return null;
        return info;
    }
    public ProcessStartInfo StartInfo() {
        if(Inspect(Folder)==null) throw new InvalidOperationException(L.T(
            "游戏目录或启动配置已变化，请重新选择安装目录。",
            "ゲームフォルダまたは起動設定が変更されました。インストール先を再選択してください。",
            "Game folder or launch configuration changed. Please select the installation folder again."));
        var start=new ProcessStartInfo(Path.Combine(Folder,exe),String.Join(" ",args));
        start.WorkingDirectory=Folder;
        start.UseShellExecute=true;
        // The publisher's Blue Archive run.bat requests elevation for this loader.
        if(id=="BlueArchive_JP") start.Verb="runas";
        return start;
    }
    public bool Running() {
        foreach(string name in new[]{exe,process}.Where(x=>x!=null)) {
            var found=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name));
            foreach(var p in found) p.Dispose();
            if(found.Length>0) return true;
        }
        return false;
    }
    public string ImageUrl(string value) {
        if(String.IsNullOrWhiteSpace(value)) return null;
        Uri uri;
        if(!Uri.TryCreate(new Uri("https://launcher-pkg-"+cdn+"-jp.yo-star.com/"),value,out uri)) return null;
        if(!Store.Web(uri.AbsoluteUri)) return null;
        return uri.Host.EndsWith(".yo-star.com",StringComparison.OrdinalIgnoreCase) ||
               uri.Host.EndsWith(".yostar.co.jp",StringComparison.OrdinalIgnoreCase)?uri.AbsoluteUri:null;
    }
    public Content Seed, Current;
    public string Status="本地缓存";
    public string LauncherStatus="",LauncherLatest;
    public bool? GameChecked;
    public Transfer Transfer;
    public Transfer LastTransfer;
    public bool LingeringInstall,PreparingInstall;
    public string ExhaustedInstallRun;
    public PredownloadRuntime Predownload=new PredownloadRuntime();
    public bool HasActivePredownload {get{return Predownload!=null && Predownload.Active;}}
    internal bool HasPlan {get{return Predownload.PlanCalculating || Predownload.DialogPlans>0;}}
    internal bool MaintenanceBusy {get{return Sweeping || HasPlan;}}
    public bool HasActiveWriter {get{return Installing || LingeringInstall || HasActivePredownload;}}
    public bool Installing {get{return Transfer!=null;}}
    public bool Pending {get{return Store.InstallPending(this,Folder);}}
    public string LauncherFolder {get{return Path.Combine(Directory.GetParent(Store.Root).FullName,id+"_Gamelauncher");}}
    public string LauncherExe {get{return Path.Combine(LauncherFolder,id+"_Gamelauncher.exe");}}
    public string LauncherAsar {get{return Path.Combine(LauncherFolder,"resources","app.asar");}}
    public bool HasOfficialLauncher {get{return File.Exists(LauncherExe) && File.Exists(LauncherAsar);}}
    public string ProviderExe {get{return Path.Combine(Store.Root,"providers",id,"Content.exe");}}
    public string ProviderPackageFile {get{return Path.Combine(Store.Root,"providers",id,"resources","app","package.json");}}
    public string ProviderDisplayFile {get{return Path.Combine(Store.Root,"providers",id,"resources","app","out","main","display.js");}}
    // prepare.py links Content.exe first and writes package.json last.
    public bool HasProvider {get{return HasOfficialLauncher && File.Exists(ProviderExe) && File.Exists(ProviderPackageFile);}}
    public bool PendingLauncher {get{return LastTransfer!=null && LastTransfer.IsLauncherInstaller && LastTransfer.state=="paused";}}
    public bool Busy,Uninstalling;
    internal readonly VersionSchedule Schedule=new VersionSchedule();
    internal bool PreloadChecked,VersionChanged;
    internal int RetryAfter;
    internal string CleanupIdentity;
    internal long CleanupDue;
    internal bool Sweeping;
    public DateTime Checked;
    public bool LauncherRunning() {
        var found=Process.GetProcessesByName(id+"_Gamelauncher");
        foreach(var p in found)p.Dispose();
        return found.Length>0;
    }
    public string LauncherUninstaller {
        get {
            string exact=Path.Combine(LauncherFolder,"Uninstall "+id+"_Gamelauncher.exe");
            if(File.Exists(exact))return exact;
            try{
                if(Directory.Exists(LauncherFolder))
                    return Directory.EnumerateFiles(LauncherFolder,"Uninstall *.exe").FirstOrDefault();
            }catch(Exception){}
            return null;
        }
    }
    public string WallpaperUrl(Base config) {
        string url=ImageUrl(config.launcher_background_img);
        if(id=="BlueArchive_JP" && url!=null &&
            new Uri(url).AbsolutePath.EndsWith("/82f20f8436deddb6bcdceddfa3b1955b.jpg",StringComparison.OrdinalIgnoreCase))
            return null;
        return url;
    }
    public string Cover() {
        string url=WallpaperUrl(Current.@base);
        if(id=="BlueArchive_JP" && url==null)return Path.Combine(Assets,"default.png");
        string fallback=Path.Combine(Assets,Seed.cover??"default.png");
        return Store.ImageFile(url,fallback);
    }
    public string BannerImage(Banner b) {
        var saved=Seed.news.operations_banner_list.FirstOrDefault(x=>x.banner_img==b.banner_img);
        string fallback=(saved==null || String.IsNullOrEmpty(saved.local))?null:Path.Combine(Assets,saved.local);
        return Store.ImageFile(ImageUrl(b.banner_img),fallback);
    }
    IEnumerable<Banner> OfficialBanners(News n) {
        return (n.operations_banner_list??new Banner[0])
            .Where(b=>n.operations_resource_open!=false && b!=null && BannerImage(b)!=null);
    }
    public List<Banner> Banners(News n) {
        var official=OfficialBanners(n).ToList();
        if(official.Count!=0 || id!="AZUPRO_JP")return official;
        return NewsPictures(n).Where(b=>BannerImage(b)!=null).ToList();
    }
    IEnumerable<Banner> NewsPictures(News n) {
        var saved=Groups(Seed.news).SelectMany(t=>t.rows).ToList();
        var seen=new HashSet<string>();
        foreach(var a in Groups(n).SelectMany(t=>t.rows)) {
            if(a==null || !Store.Web(a.link) || new Uri(a.link).Host!="azurpromilia.jp")continue;
            var original=saved.FirstOrDefault(x=>x.link==a.link);
            string url=a.thumbnail??(original==null?null:original.thumbnail);
            if(!Store.Web(url) || ImageUrl(url)==null || !seen.Add(a.link))continue;
            yield return new Banner{banner_img=url,jump_url=a.link,articleTitle=a.title??a.link};
        }
    }
    public async Task<bool> CacheNewsPictures(News n) {
        if(id!="AZUPRO_JP" || OfficialBanners(n).Any())return true;
        var urls=NewsPictures(n).Select(b=>ImageUrl(b.banner_img)).Distinct().Take(6);
        var results=await Task.WhenAll(urls.Select(Store.Download));
        return results.All(ok=>ok);
    }
    public List<Group> Groups() {return Groups(Current.news);}
    static List<Group> Groups(News n) {
        var groups=new List<Group>();
        if(n.news_list!=null && n.news_list.code==0 && n.news_list.data!=null)
            groups.AddRange(n.news_list.data.news??new Group[0]);
        if(groups.Count==0) foreach(var t in n.notice_list??new Notice[0])
            groups.Add(new Group{typeLabel=t.notice_type,rows=(t.notice_detail_list??new NoticeRow[0])
                .Select(x=>new Article{title=x.notice_title,link=x.jump_url,publishTime=x.notice_time}).ToArray()});
        return groups.Where(t=>t!=null && t.rows!=null && t.rows.Any(r=>r!=null && Store.Web(r.link))).ToList();
    }
    public List<SocialLink> Links() {
        var links=new List<SocialLink>{new SocialLink{social_media_channel="官网",jump_url=site}};
        if(Current.social.social_media_resource_open!=false)
            foreach(var s in Current.social.social_media_resource_list??new SocialLink[0]) {
                if(s==null || !Store.Web(s.jump_url)) continue;
                if(s.social_media_channel=="官网") links[0]=s;
                else links.Add(s);
            }
        return links;
    }
    public void Load() {
        Status=L.T("本地缓存","ローカルキャッシュ","Local cache");
        Seed=Store.Read<Content>(Path.Combine(Assets,"seed.json"));
        if(Seed==null) throw new IOException(L.F("找不到官方内容缓存：{0}","公式コンテンツのキャッシュが見つかりません：{0}","Official content cache not found: {0}",DisplayName));
        Current=Store.Read<Content>(LocalFile)??new Content();
        Current.MergeDefaults(Seed);
    }
 }
 public sealed class Install { public string tag,name,version,gameUninstallScript; public string[] @params; }
 public sealed class ProviderPackage {public string version;public ProviderMeta yostarProvider;}
 public sealed class ProviderMeta {public int schema;public long sourceSize,sourceMtime;public string scriptHash;public string[] chunks;}
 public sealed class Settings {
    public Dictionary<string,string> logoModes=new Dictionary<string,string>();
    public string selected="Arknights_JP";
    public bool online=true,minimize=true;
    public bool gachaChineseNames,stellaMonitorMute;
    public Dictionary<string,string> folders=new Dictionary<string,string>();
    public string[] retiredGames=new string[0];
    public string lastUpdateCheckUtc;
 }
 public sealed class Content {
    public string cover,updated;
    public Base @base;
    public News news;
    public Social social;
    public VersionData game;
    public PreloadData preload;
    public int retryAfter;
    public Dictionary<string,string> status;
    public void MergeDefaults(Content old) {
        @base=@base??old.@base;news=news??old.news;social=social??old.social;game=game??old.game;
        updated=updated??old.updated;
    }
 }
 public sealed class Base {public string launcher_background_img,preload_desc;}
 public sealed class VersionData {
    public string game_latest_version,game_lowest_version,game_latest_file_path,decompression_size;
    public bool Required(string local){return (local!=null && Store.VersionNumber(local)==null) || Store.Newer(game_lowest_version,local);}
    public bool Accepts(VersionData next,string local){
        if(next==null || (local!=null && Store.VersionNumber(local)==null) || Store.VersionNumber(next.game_latest_version)==null ||
           Store.Newer(game_latest_version,next.game_latest_version) || Store.Newer(local,next.game_latest_version))return false;
        return String.IsNullOrEmpty(next.game_lowest_version) ||
            (Store.VersionNumber(next.game_lowest_version)!=null && !next.Required(next.game_latest_version));
    }
    public bool Offers(PreloadData target,string local){
        return target!=null && !Required(local) && Store.Newer(target.version,local) &&
            (String.IsNullOrEmpty(game_latest_version) || Store.Newer(target.version,game_latest_version));
    }
 }
 public sealed class Social {public bool? social_media_resource_open;public SocialLink[] social_media_resource_list;}
 public sealed class SocialLink {public string social_media_channel,jump_url;}
 public sealed class News {
    public bool? operations_resource_open,banner_loop;
    public int? time_interval;
    public Banner[] operations_banner_list=new Banner[0];
    public NewsList news_list;
    public Notice[] notice_list;
 }
 public sealed class Banner {public string banner_img,jump_url,local,articleTitle;}
 public sealed class NewsList {public int? code;public GroupsData data;}
 public sealed class GroupsData {public Group[] news;}
 public sealed class Group {public string typeLabel;public Article[] rows;}
 public sealed class Article {public string title,link,thumbnail;public object publishTime;}
 public sealed class Notice {public string notice_type;public NoticeRow[] notice_detail_list;}
 public sealed class NoticeRow {public string notice_time,jump_url,notice_title;}

 internal static partial class Store {
    public const string Account="https://account.yostar.co.jp/";
    public const string Payment="https://payment.yostar.co.jp/";
    public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
    public static string Profile=Path.Combine(Root,"data");
    public static Settings Config;
    public static string SettingsFile {get{return Path.Combine(Profile,"settings.json");}}
    public static T Read<T>(string path) where T:class {
        return Read<T>(path,2*1024*1024);
    }
    public static T Read<T>(string path,int maxLength,bool reportBusy=false) where T:class {
        try{
            string json;
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(stream,Encoding.UTF8))
                json=reader.ReadToEnd();
            return new JavaScriptSerializer{MaxJsonLength=maxLength}.Deserialize<T>(json);
        }
        catch(IOException){if(reportBusy)throw;return null;}catch(UnauthorizedAccessException){if(reportBusy)throw;return null;}catch(ArgumentException){return null;}catch(InvalidOperationException){return null;}
    }
    public static void Save(string path,object data) {
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(data),new UTF8Encoding(false));
            if(File.Exists(path)) File.Replace(tmp,path,null);
            else File.Move(tmp,path);
        } finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static bool Web(string value) {
        Uri u;
        return Uri.TryCreate(value,UriKind.Absolute,out u) && u.Scheme==Uri.UriSchemeHttps &&
               u.UserInfo.Length==0 && !String.IsNullOrEmpty(u.Host);
    }
    public static void Open(string url) {
        if(Web(url)) Process.Start(new ProcessStartInfo(new Uri(url).AbsoluteUri){UseShellExecute=true});
    }
    public static BitmapImage Image(string path) {
        var image=new BitmapImage();
        using(var stream=File.OpenRead(path)) {
            image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;
            image.EndInit();image.Freeze();
        }
        return image;
    }
    static string MediaPath(string url) {
        using(var hash=SHA256.Create()) {
            var digest=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(url))).Replace("-","");
            return Path.Combine(Profile,"images",digest+".img");
        }
    }
    public static string ImageFile(string url,string fallback) {
        return url!=null && File.Exists(MediaPath(url))?MediaPath(url):fallback;
    }
    static readonly HttpClient Client=new HttpClient(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){
        Timeout=TimeSpan.FromSeconds(16),MaxResponseContentBufferSize=25000000
    };
    public static async Task<bool> Download(string url) {
        if(url==null) return false;
        var path=MediaPath(url);
        if(File.Exists(path)) return true;
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            byte[] bytes=await Client.GetByteArrayAsync(url).ConfigureAwait(false);
            File.WriteAllBytes(tmp,bytes);
            Image(tmp);
            if(!File.Exists(path))File.Move(tmp,path);
            return true;
        } catch(Exception){return false;}
        finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
    static ProcessStartInfo Provider(Game g,string profile,string output) {
        var dir=Path.Combine(Root,"providers",g.id);
        Directory.CreateDirectory(profile);
        var start=new ProcessStartInfo(Path.Combine(dir,"Content.exe"),"--in-process-gpu --user-data-dir=\""+profile+"\"");
        start.UseShellExecute=false;start.CreateNoWindow=true;start.WindowStyle=ProcessWindowStyle.Hidden;
        start.WorkingDirectory=dir;
        start.EnvironmentVariables.Remove("ELECTRON_RUN_AS_NODE");
        start.EnvironmentVariables.Remove("NODE_OPTIONS");
        start.EnvironmentVariables.Remove("YOSTAR_INSTALL");
        start.EnvironmentVariables.Remove("YOSTAR_VERSION_ONLY");
        start.EnvironmentVariables.Remove("YOSTAR_CONTENT_ONLY");
        start.EnvironmentVariables["YOSTAR_PUBLIC_RESULT"]=output;
        return start;
    }
    public static async Task<Content> Fetch(Game g,bool versionsOnly,bool contentOnly=false) {
        if(!g.HasProvider || !IsProviderUpToDate(g))return null;
        var profile=Path.Combine(Profile,"content",g.id);
        var output=Path.Combine(profile,Guid.NewGuid().ToString("N")+".json");
        var start=Provider(g,profile,output);
        if(versionsOnly)start.EnvironmentVariables["YOSTAR_VERSION_ONLY"]="1";
        if(contentOnly)start.EnvironmentVariables["YOSTAR_CONTENT_ONLY"]="1";
        return await Task.Run(()=>{
            try {
                using(var proc=Process.Start(start)) {
                    if(!proc.WaitForExit(23000)) {proc.Kill();proc.WaitForExit(2000);}
                }
                return Read<Content>(output);
            } finally {
                foreach(var file in new[]{output,output+".tmp"}) if(File.Exists(file))File.Delete(file);
            }
        });
    }
    public static async Task Refresh(Game g,bool versionsOnly,Action versionChanged,bool light,Func<bool> current,bool contentOnly) {
        Content value=await Fetch(g,versionsOnly,contentOnly);
        if(!light && current() && value!=null && value.status!=null && value.status.ContainsKey("startup") && g.HasOfficialLauncher){
            if(await PrepareProviderAsync(g,true))value=await Fetch(g,versionsOnly,contentOnly);
        }
        if(!current())return;
        g.RetryAfter=value==null?0:value.retryAfter;
        var installed=g.Inspect(g.Folder);
        var previous=g.Current.game;
        var oldTarget=g.Current.preload;
        if(!contentOnly)g.GameChecked=g.Schedule.Accept(g.Current.game,value==null?null:value.game,installed==null?null:installed.version);
        if(!contentOnly && g.GameChecked==true){
            g.Current.game=value.game;
            string preloadStatus=value.status!=null && value.status.ContainsKey("preload")?value.status["preload"]:null;
            if(versionsOnly && value.preload!=null && String.IsNullOrEmpty(value.preload.description_url) && g.Current.@base!=null)
                value.preload.description_url=g.Current.@base.preload_desc;
            if(preloadStatus=="none" || (preloadStatus=="ok" && value.preload!=null))
                g.Current.preload=value.preload;
            // A fresh formal release supersedes a cached preload even when its endpoint timed out.
            if(g.Current.preload!=null && !Newer(g.Current.preload.version,value.game.game_latest_version))
                g.Current.preload=null;
            value.preload=g.Current.preload;
            g.PreloadChecked=preloadStatus=="none" || (preloadStatus=="ok" && value.preload!=null);
            g.VersionChanged=previous==null || previous.game_latest_version!=value.game.game_latest_version ||
                previous.game_lowest_version!=value.game.game_lowest_version || previous.game_latest_file_path!=value.game.game_latest_file_path ||
                (oldTarget==null ? value.preload!=null : !PredownloadStore.IsSameTarget(value.preload,oldTarget.version,oldTarget.basis));
            if(!light || g.VersionChanged)Save(g.LocalFile,g.Current);
        } else if(value!=null){
            value.game=null;
        }
        versionChanged();
        if(versionsOnly)return;
        if(value==null || value.status==null || !value.status.Values.Contains("ok")) {
            await g.CacheNewsPictures(g.Current.news);
            g.Status=value!=null && value.status!=null && value.status.Values.Contains("ENOTFOUND")
                ? L.T("域名解析失败 · 显示缓存","DNS 名前解決に失敗 · キャッシュを表示","DNS lookup failed · Showing cache")
                : L.T("暂时无法获取官方内容 · 显示缓存","公式コンテンツを取得できません · キャッシュを表示","Official content unavailable · Showing cache");
            return;
        }
        bool complete=value.status.Count>=(contentOnly?3:4) && value.status.Where(kv=>kv.Key!="preload").All(kv=>kv.Value=="ok");
        bool gotNews=value.news!=null;
        if(gotNews)value.updated=DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        string pStatus=value.status!=null && value.status.ContainsKey("preload")?value.status["preload"]:null;
        if(value.game==null || pStatus!="none" && (pStatus!="ok" || value.preload==null))value.preload=g.Current.preload;
        value.MergeDefaults(g.Current);
        value.status=null;
        var urls=(value.news.operations_banner_list??new Banner[0]).Where(b=>b!=null).Select(b=>g.ImageUrl(b.banner_img))
            .Concat(new[]{g.WallpaperUrl(value.@base)}).Where(u=>u!=null).Distinct().ToList();
        var results=await Task.WhenAll(urls.Select(Download));
        complete &= await g.CacheNewsPictures(value.news);
        if(!current())return;
        Save(g.LocalFile,value);
        g.Current=value;
        if(gotNews)g.Checked=DateTime.UtcNow;
        g.Status=complete && results.All(ok=>ok)
            ? L.T("已同步官方内容","公式コンテンツを同期しました","Official content synced")
            : L.T("部分内容使用缓存","一部のコンテンツはキャッシュを表示","Partially showing cached content");
    }
 }
}
