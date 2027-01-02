using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace YostarDesktop {
 public sealed class PreloadData {
    public string version,basis,description_url;
    public long size;
    public long? decompression_size;
 }
 public sealed class PredownloadPlan {
    public string state,version,basis,reason,runId,volume;
    public string manifestHash;
    public long downloadSize,cachedBytes,remainingDownloadSize,requiredSpace,seq;
    public int protocol;
    public int fileCount;
    public bool noDownloadRequired,complete;
 }
 public sealed class PredownloadConfig {
    public Dictionary<string,CleanupTicket> cleanup=new Dictionary<string,CleanupTicket>();
    public bool speedLimitEnabled;
    public int speedLimitKb=1024;
    public Dictionary<string,PredownloadGameRecord> games=new Dictionary<string,PredownloadGameRecord>(StringComparer.OrdinalIgnoreCase);
 }
 public sealed class CleanupTicket {
    public string version,reason,runId;
    public int attempts;
    public long nextUtc;
 }
 internal sealed class CleanupResult {
    internal long Bytes;
    internal int Removed,Skipped;
    internal bool Retry;
 }
 public sealed class PredownloadGameRecord {
    public List<string> ignoredVersions=new List<string>();
    public List<string> startedVersions=new List<string>();
    public string completedVersion,completedBasis,gameFolder,pausedVersion,pausedBasis;
    public PredownloadPlan approved;
    public bool completionDismissed,completionNotified,paused;
    public long lastReceived,lastTotal;

    public bool ConsumeInstalled(string folder,string local){
        if(!String.Equals(folder,gameFolder,StringComparison.OrdinalIgnoreCase) ||
           Store.VersionNumber(local)==null || Store.VersionNumber(completedVersion)==null ||
           Store.Newer(completedVersion,local))return false;
        if(!paused || (pausedVersion==completedVersion && pausedBasis==completedBasis)){
            paused=false;
            lastReceived=lastTotal=0;
        }
        completedVersion=completedBasis=null;
        completionDismissed=completionNotified=false;
        return true;
    }
    public bool IsIgnored(string version){
        return !String.IsNullOrEmpty(version) && ignoredVersions!=null &&
               ignoredVersions.Any(v=>String.Equals(v,version,StringComparison.Ordinal));
    }
    public void SetIgnored(string version,bool ignored){
        if(String.IsNullOrEmpty(version))return;
        if(ignoredVersions==null)ignoredVersions=new List<string>();
        ignoredVersions.RemoveAll(v=>String.Equals(v,version,StringComparison.Ordinal));
        if(ignored)ignoredVersions.Add(version);
    }
    public bool HasStarted(string version){
        return !String.IsNullOrEmpty(version) && startedVersions!=null &&
               startedVersions.Any(v=>String.Equals(v,version,StringComparison.Ordinal));
    }
    public void MarkStarted(string version){
        if(String.IsNullOrEmpty(version))return;
        if(startedVersions==null)startedVersions=new List<string>();
        if(!HasStarted(version))startedVersions.Add(version);
    }
    public void UnmarkStarted(string version){
        if(String.IsNullOrEmpty(version) || startedVersions==null)return;
        startedVersions.RemoveAll(v=>String.Equals(v,version,StringComparison.Ordinal));
    }
 }
 public sealed class PredownloadRuntime {
    public Transfer Transfer;
    public string LimitFile,RunId,PlanFolder;
    public string ExhaustedRun;
    public string Status="idle";
    public string ErrorReason;
    public string ActiveVersion,ActiveBasis;
    public long LastReceived,LastTotal,Shortfall;
    public PredownloadPlan Plan;
    public bool PlanCalculating;
    internal bool RestoreDeferred;
    internal bool ApplyReadyPlan(PredownloadPlan plan,PreloadData target,string folder,PredownloadGameRecord rec){
        if(plan==null || plan.state!="plan" || !(plan.complete || plan.noDownloadRequired) ||
            !PredownloadStore.IsSameTarget(target,plan.version,plan.basis) || Active)return false;
        Status="completed";
        ActiveVersion=plan.version;
        ActiveBasis=plan.basis;
        ErrorReason=PlanError=null;
        LastReceived=LastTotal=plan.downloadSize;
        RestoreDeferred=false;
        rec.completedVersion=plan.version;
        rec.completedBasis=plan.basis;
        rec.gameFolder=folder;
        rec.approved=null;
        rec.paused=false;
        rec.completionNotified=true; // The open plan dialog already tells the user.
        rec.MarkStarted(plan.version);
        return true;
    }
    internal int DialogPlans;
    internal System.Threading.CancellationTokenSource RestorePlan;
    public string PlanError;
    public string AutoPromptedKey;
    public bool Lingering,Preparing;
    public int AppliedLimitKb;
    internal int PendingLimitKb,LimitRetries;
    internal System.Diagnostics.Stopwatch LimitTimer;
    public long AppliedLimitSeq,PendingLimitSeq;
    public bool Active {get{return Transfer!=null || Lingering;}}
    public bool Running {get{return Status=="checking" || Status=="downloading" || Status=="pausing" || Lingering;}}
 }

 internal static class PredownloadStore {
    public const string DirectoryName=".predownload";
    public const int DefaultSpeedLimitKb=1024;
    public const int MinSpeedLimitKb=1;
    public const int MaxSpeedLimitKb=99999;

    static PredownloadConfig config;
    public static string ConfigFile {get{return Path.Combine(Store.Profile,"predownload.json");}}
    public static PredownloadConfig Config {
        get {
            if(config==null)config=Load();
            return config;
        }
    }
    public static int EffectiveSpeedLimitKb {
        get {
            var cfg=Config;
            return cfg.speedLimitEnabled?ClampSpeedLimit(cfg.speedLimitKb):0;
        }
    }
    public static int ClampSpeedLimit(int kb){
        if(kb<MinSpeedLimitKb)return MinSpeedLimitKb;
        if(kb>MaxSpeedLimitKb)return MaxSpeedLimitKb;
        return kb;
    }
    public static PredownloadConfig Load(string filePath=null){
        string target=filePath??ConfigFile;
        var loaded=Store.Read<PredownloadConfig>(target)??new PredownloadConfig();
        if(loaded.cleanup==null)loaded.cleanup=new Dictionary<string,CleanupTicket>();
        if(loaded.games==null)loaded.games=new Dictionary<string,PredownloadGameRecord>(StringComparer.OrdinalIgnoreCase);
        loaded.speedLimitKb=ClampSpeedLimit(loaded.speedLimitKb<=0?DefaultSpeedLimitKb:loaded.speedLimitKb);
        if(filePath==null)config=loaded;
        return loaded;
    }
    public static void Save(PredownloadConfig value=null,string filePath=null){
        var target=filePath??ConfigFile;
        var data=value??Config;
        data.speedLimitKb=ClampSpeedLimit(data.speedLimitKb<=0?DefaultSpeedLimitKb:data.speedLimitKb);
        if(data.games==null)data.games=new Dictionary<string,PredownloadGameRecord>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        Store.Save(target,data);
        if(filePath==null)config=data;
    }
    public static PredownloadGameRecord GetRecord(string gameId){
        if(String.IsNullOrEmpty(gameId))return new PredownloadGameRecord();
        var cfg=Config;
        PredownloadGameRecord rec;
        if(!cfg.games.TryGetValue(gameId,out rec) || rec==null){
            rec=new PredownloadGameRecord();
            cfg.games[gameId]=rec;
        }
        if(rec.ignoredVersions==null)rec.ignoredVersions=new List<string>();
        if(rec.startedVersions==null)rec.startedVersions=new List<string>();
        return rec;
    }
    public static string CacheDirName(string version,string basis){
        string encoded=Uri.EscapeDataString(version??"");
        if(encoded.Length>60)encoded=encoded.Substring(0,60);
        string hex;
        using(var sha=SHA256.Create()){
            byte[] digest=sha.ComputeHash(Encoding.UTF8.GetBytes((version??"")+"\0"+(basis??"")));
            hex=BitConverter.ToString(digest).Replace("-","").ToLowerInvariant().Substring(0,16);
        }
        return "v-"+encoded+"-"+hex;
    }
    public static string CacheVersionDir(string gameFolder,string version,string basis){
        return Path.Combine(Path.GetFullPath(gameFolder),DirectoryName,CacheDirName(version,basis));
    }
    public static string CacheDataDir(string gameFolder,string version,string basis){
        return Path.Combine(CacheVersionDir(gameFolder,version,basis),"data");
    }
    public static bool IsSameTarget(PreloadData a,string version,string basis){
        return a!=null && !String.IsNullOrEmpty(version) &&
               String.Equals(a.version,version,StringComparison.Ordinal) &&
               String.Equals(a.basis??"",basis??"",StringComparison.Ordinal);
    }
    public static string TargetKey(string version,string basis){
        return (version??"")+"\0"+(basis??"");
    }
    public static bool ShouldAutoPrompt(
        PredownloadGameRecord rec,
        string gameFolder,
        string targetVersion,
        string targetBasis,
        string localVersion,
        string lowestVersion,
        string alreadyPromptedKey){
        if(String.IsNullOrWhiteSpace(targetVersion) || String.IsNullOrWhiteSpace(localVersion))return false;
        if(!String.IsNullOrWhiteSpace(lowestVersion) && Store.Newer(lowestVersion,localVersion))return false;
        if(!Store.Newer(targetVersion,localVersion))return false;
        if(String.Equals(alreadyPromptedKey,TargetKey(targetVersion,targetBasis),StringComparison.Ordinal) ||
           String.Equals(alreadyPromptedKey,targetVersion,StringComparison.Ordinal))return false;
        if(rec!=null && rec.IsIgnored(targetVersion))return false;
        if(rec!=null && rec.HasStarted(targetVersion)){
            if(String.Equals(rec.completedVersion,targetVersion,StringComparison.Ordinal) &&
               String.Equals(rec.completedBasis??"",targetBasis??"",StringComparison.Ordinal))
                return false;
            try{
                if(!String.IsNullOrWhiteSpace(gameFolder) && Directory.Exists(CacheVersionDir(gameFolder,targetVersion,targetBasis)))
                    return false;
            }catch(Exception){return false;}
        }
        return true;
    }
    static bool HasReparsePoint(string root,string target){
        try{
            string fullRoot=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            string fullTarget=Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            if(Directory.Exists(fullRoot) && (File.GetAttributes(fullRoot) & FileAttributes.ReparsePoint)!=0)return true;
            if(!fullTarget.StartsWith(fullRoot+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return true;
            string rel=fullTarget.Substring(fullRoot.Length+1);
            string cur=fullRoot;
            foreach(string part in rel.Split(new[]{Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar},StringSplitOptions.RemoveEmptyEntries)){
                cur=Path.Combine(cur,part);
                if(Directory.Exists(cur) && (File.GetAttributes(cur) & FileAttributes.ReparsePoint)!=0)return true;
            }
            return false;
        }catch(Exception){return true;}
    }
    sealed class CacheMeta {
        public string id,version,basis,manifestHash;
        public Dictionary<string,string> trustedPartials,cleanupOnly;
    }
    sealed class GameConfigOwner {
        public string tag;
    }
    static bool HasReparsePointDeep(string dir){
        try{
            var stack=new Stack<string>();
            stack.Push(dir);
            while(stack.Count>0){
                string cur=stack.Pop();
                if(!Directory.Exists(cur))continue;
                if((File.GetAttributes(cur) & FileAttributes.ReparsePoint)!=0)return true;
                foreach(string file in Directory.GetFiles(cur)){
                    if((File.GetAttributes(file) & FileAttributes.ReparsePoint)!=0)return true;
                }
                foreach(string sub in Directory.GetDirectories(cur))stack.Push(sub);
            }
            return false;
        }catch(Exception){return true;}
    }
    sealed class InstalledEntry {public string path;}
    sealed class InstalledManifest {
        public string name,version,basis;
        public InstalledEntry[] files;
    }
    internal static bool MatchesManifest(Game g,string folder,string version,string basis=null,string digest=null){
        string file=Path.Combine(folder,"manifest.json");
        try{
            using(var input=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                var manifest=Store.Read<InstalledManifest>(file,64*1024*1024);
                if(manifest==null || manifest.name!=g.id || manifest.version!=version ||
                   (basis!=null && manifest.basis!=basis) || manifest.files==null ||
                   !manifest.files.Any(item=>item!=null && item.path!=null &&
                       String.Equals(item.path.TrimStart('/'),g.exe,StringComparison.OrdinalIgnoreCase)))return false;
                if(digest==null)return true;
                using(var sha=SHA256.Create())
                    return String.Equals(BitConverter.ToString(sha.ComputeHash(input)).Replace("-",""),digest,StringComparison.OrdinalIgnoreCase);
            }
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    // Keep both publisher records open without sharing writes while confirming an external upgrade.
    internal static CleanupResult Sweep(Game g,string folder,string version){
        var result=new CleanupResult();
        try{
            string pre=Path.Combine(folder,DirectoryName),stage=Path.Combine(folder,".yostar-install");
            using(var lease=Store.AcquireDirectoryLock(folder)){
                if(!Directory.Exists(pre) && !Store.HasCleanupMarkers(stage))return result;
                if(HasReparsePoint(folder,pre)){result.Skipped++;return result;}
                if(lease==null || g.Running() || g.LauncherRunning() || HasReparsePoint(folder,stage) ||
                   Store.InstallPending(g,folder)){result.Retry=true;return result;}
                string cfg=Path.Combine(folder,"game-launcher-config.json"),mf=Path.Combine(folder,"manifest.json");
                if(((File.GetAttributes(cfg)|File.GetAttributes(mf))&FileAttributes.ReparsePoint)!=0){result.Skipped++;return result;}
                using(File.Open(cfg,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(File.Open(mf,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    var installed=g.Inspect(folder);
                    if(installed==null || installed.version!=version || Store.VersionNumber(version)==null ||
                       !MatchesManifest(g,folder,version)){
                        result.Retry=true;
                        return result;
                    }
                    if(Store.HasCleanupMarkers(stage) && !Store.FinishInstalled(g,folder,version)){
                        result.Retry=true;
                        return result;
                    }
                    if(!Directory.Exists(pre))return result;
                    foreach(string dir in Directory.GetDirectories(pre,"v-*")){
                        if(HasReparsePoint(folder,dir)){result.Skipped++;continue;}
                        string file=Path.Combine(dir,"meta.json");
                        if(!File.Exists(file) || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0){result.Skipped++;continue;}
                        var meta=Store.Read<CacheMeta>(file,64*1024*1024,true);
                        if(meta==null || meta.id!=g.id || Store.VersionNumber(meta.version)==null || String.IsNullOrEmpty(meta.basis) ||
                           Path.GetFileName(dir)!=CacheDirName(meta.version,meta.basis)){result.Skipped++;continue;}
                        if(Store.Newer(meta.version,version))continue;
                        if(g.LauncherRunning() || g.Running()){result.Retry=true;break;}
                        if(DeleteCacheVersionSafe(folder,meta.version,meta.basis,g.id,result))result.Removed++;
                        else result.Skipped++;
                    }
                }
            }
        }catch(Exception){result.Retry=true;}
        return result;
    }
    internal sealed class CacheChoice {
        internal string Version,Basis;
        internal long Bytes;
    }
    internal static List<CacheChoice> ReviewCaches(string folder,string id){
        var choices=new List<CacheChoice>();
        string pre=Path.Combine(folder,DirectoryName);
        if(!Directory.Exists(pre) || HasReparsePoint(folder,pre))return choices;
        foreach(string dir in Directory.GetDirectories(pre,"v-*")){
            string file=Path.Combine(dir,"meta.json");
            if(HasReparsePoint(folder,dir) || !File.Exists(file) || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)continue;
            var m=Store.Read<CacheMeta>(file,64*1024*1024,true);
            if(m==null || m.id!=id || Store.VersionNumber(m.version)==null || String.IsNullOrEmpty(m.basis) ||
                Path.GetFileName(dir)!=CacheDirName(m.version,m.basis))continue;
            var result=new CleanupResult();
            if(DeleteCacheVersionSafe(folder,m.version,m.basis,id,result,true) && result.Bytes>0)
                choices.Add(new CacheChoice{Version=m.version,Basis=m.basis,Bytes=result.Bytes});
        }
        return choices;
    }
    internal static bool DeleteCacheVersionSafe(string gameFolder,string version,string basis,string expectedGameId=null,CleanupResult result=null,bool measure=false){
        if(String.IsNullOrWhiteSpace(gameFolder) || String.IsNullOrWhiteSpace(version) || !Path.IsPathRooted(gameFolder))
            return false;
        try{
            string fullRoot=Path.GetFullPath(gameFolder).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            string preRoot=Path.Combine(fullRoot,DirectoryName);
            string targetDir=Path.Combine(preRoot,CacheDirName(version,basis));
            if(!Directory.Exists(targetDir))return true;
            if(HasReparsePoint(fullRoot,targetDir) || HasReparsePointDeep(targetDir))return false;
            if(String.IsNullOrEmpty(expectedGameId))return false;
            {
                string configFile=Path.Combine(fullRoot,"game-launcher-config.json");
                if(File.Exists(configFile)){
                    var cfg=Store.Read<GameConfigOwner>(configFile);
                    if(cfg==null || !String.Equals(cfg.tag,expectedGameId,StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                string metaFile=Path.Combine(targetDir,"meta.json");
                if(!File.Exists(metaFile))return false;
                var meta=Store.Read<CacheMeta>(metaFile,64*1024*1024,true);
                if(meta==null ||
                   String.IsNullOrEmpty(meta.id) || !String.Equals(meta.id,expectedGameId,StringComparison.OrdinalIgnoreCase) ||
                   String.IsNullOrEmpty(meta.version) || !String.Equals(meta.version,version,StringComparison.Ordinal) ||
                   meta.basis==null || !String.Equals(meta.basis,basis??"",StringComparison.Ordinal))
                    return false;
                // Only delete entries the download worker actually registered.
                string data=Path.Combine(targetDir,"data");
                foreach(var owned in new[]{meta.trustedPartials,meta.cleanupOnly}){
                    if(owned==null || String.IsNullOrEmpty(meta.manifestHash))continue;
                    foreach(var item in owned){
                        if(item.Value!=meta.manifestHash || String.IsNullOrEmpty(item.Key) ||
                           item.Key.Split('/').Any(p=>p.Length==0 || p=="." || p==".." ||
                               p.EndsWith(".") || p.EndsWith(" ") || p.IndexOfAny(Path.GetInvalidFileNameChars())>=0))continue;
                        string file=Path.Combine(data,item.Key.Replace('/',Path.DirectorySeparatorChar)+".tmp");
                        if(File.Exists(file)){
                            if(HasReparsePoint(fullRoot,file) || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return false;
                            long size=new FileInfo(file).Length;
                            if(!measure){
                                try{File.Delete(file);}
                                catch(IOException){
                                    if(result==null)throw;
                                    System.Threading.Thread.Sleep(120);
                                    if(HasReparsePoint(fullRoot,file) || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return false;
                                    File.Delete(file);
                                }
                            }
                            if(result!=null)result.Bytes+=size;
                        }
                        if(measure)continue;
                        for(string dir=Path.GetDirectoryName(file);dir!=data && Directory.Exists(dir) &&
                            !Directory.EnumerateFileSystemEntries(dir).Any();dir=Path.GetDirectoryName(dir))
                            Directory.Delete(dir,false);
                    }
                }
                if(measure)return true;
                if(Directory.Exists(data) && !Directory.EnumerateFileSystemEntries(data).Any())Directory.Delete(data,false);
                if(Directory.EnumerateFileSystemEntries(targetDir).Any(p=>!String.Equals(p,metaFile,StringComparison.OrdinalIgnoreCase)))return false;
                File.Delete(metaFile);
            }
            Directory.Delete(targetDir,false);
            if(Directory.Exists(preRoot) && !Directory.EnumerateFileSystemEntries(preRoot).Any()){
                try{Directory.Delete(preRoot,false);}catch{}
            }
            return true;
        }catch(Exception){if(result!=null)result.Retry=true;return false;}
    }
    public static string ErrorMessage(string reason){
        switch(reason){
            case "plan_changed":return L.T("预下载清单或所需容量已变化，请重新确认。","事前ダウンロードの内容または容量が変わりました。再度ご確認ください。","Pre-download contents or size changed. Please confirm again.");
            case "receipt":return L.T("无法确认预下载结果，请重新检查缓存。","事前ダウンロードのキャッシュを再確認してください。","Pre-download result unknown. Recheck the cache.");
            case "recovery":case "exhausted":case "files":case "size":case "manifest":return Store.InstallError(reason);
            case "space":return L.T("磁盘空间不足，无法预下载","ストレージの空き容量が不足しています","Not enough disk space for pre-download");
            case "network":return L.T("网络连接异常，请稍后重试","通信エラーが発生しました。しばらくしてからお試しください","Network error. Please try again later");
            case "unavailable":return L.T("当前预下载版本已失效，请重新检查更新","この事前ダウンロードバージョンは利用できなくなりました","This pre-download version is no longer available");
            case "path":return L.T("请先安装游戏后再进行预下载","ゲームをインストールしてから事前ダウンロードを行ってください","Install the game before pre-downloading");
            case "access":return L.T("目录权限不足或文件被占用","フォルダーのアクセス権を確認してください","Folder permission denied or file in use");
            case "checksum":return L.T("文件校验失败，请重试","ファイルの検証に失敗しました。再試行してください","File checksum verification failed. Please retry");
            case "locked":return L.T("已有预下载任务正在运行","別の事前ダウンロードが実行中です","Another pre-download task is running");
            case "cache_conflict":return L.T("预下载缓存目录存在冲突或归属不明，请手动检查 .predownload 目录","事前ダウンロードキャッシュが競合しています。.predownload フォルダを確認してください","Pre-download cache directory conflict detected. Please check the .predownload folder");
            case "provider":return L.T("下载组件未就绪，请重试或检查官方启动器","ダウンロードコンポーネントの準備ができていません。再試行してください","Download component is not ready. Please retry or check the official launcher");
            case "rate_limit":return L.T("服务器限流中，请稍后再试","サーバーが混み合っています。しばらくしてから再試行してください","Server is rate-limiting requests. Please try again later");
            default:return L.T("预下载未能完成，请重试","事前ダウンロードに失敗しました。リトライしてください","Pre-download failed. Please retry");
        }
    }
 }
}
