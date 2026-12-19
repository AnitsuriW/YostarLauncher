using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace YostarDesktop {
 internal sealed class ArkArchive {
    public int version=1;
    public string uid;
    public string updatedAt;
    public string[] completedPools=new string[0];
    public Dictionary<string,List<GachaDraw>> pools=new Dictionary<string,List<GachaDraw>>(StringComparer.Ordinal);
    [ScriptIgnore] public bool Corrupted;
    [ScriptIgnore] public bool RecoveredFromBackup;
    [ScriptIgnore] public bool MainFileWasCorrupt;

    public List<GachaDraw> GetPool(string type){
        if(String.IsNullOrEmpty(type) || pools==null)return new List<GachaDraw>();
        List<GachaDraw> list;
        return pools.TryGetValue(type,out list) && list!=null?list:new List<GachaDraw>();
    }

    public bool IsComplete(string type){
        if(String.IsNullOrEmpty(type) || completedPools==null)return false;
        for(int i=0;i<completedPools.Length;i++){
            if(String.Equals(completedPools[i],type,StringComparison.Ordinal))return true;
        }
        return false;
    }

    public void MarkComplete(string type){
        if(String.IsNullOrEmpty(type) || IsComplete(type))return;
        var list=completedPools!=null?completedPools.ToList():new List<string>();
        list.Add(type);
        completedPools=list.ToArray();
    }
 }

 internal static class ArkGachaStore {
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=64*1024*1024};

    static string SanitizeUid(string uid){
        if(String.IsNullOrWhiteSpace(uid))return "default";
        string clean=Regex.Replace(uid.Trim(),@"[^a-zA-Z0-9_-]","");
        return String.IsNullOrEmpty(clean)?"default":clean;
    }

    public static string ArchivePath(string uid){
        return Path.Combine(Store.Profile,"gacha","Arknights_JP",SanitizeUid(uid)+".json");
    }

    public static GachaDraw Clone(GachaDraw d){
        if(d==null)return null;
        return new GachaDraw{name=d.name,pool=d.pool,time=d.time,stars=d.stars,charId=d.charId,poolId=d.poolId,type=d.type,at=d.at};
    }

    static bool OptMatch(string a,string b){
        return String.IsNullOrEmpty(a) || String.IsNullOrEmpty(b) || String.Equals(a,b,StringComparison.Ordinal);
    }

    public static bool SameDraw(GachaDraw a,GachaDraw b){
        if(a==null || b==null)return false;
        return String.Equals(a.name,b.name,StringComparison.Ordinal) &&
               String.Equals(a.pool,b.pool,StringComparison.Ordinal) &&
               String.Equals(a.time,b.time,StringComparison.Ordinal) &&
               a.stars==b.stars &&
               OptMatch(a.charId,b.charId) &&
               OptMatch(a.poolId,b.poolId) &&
               OptMatch(a.type,b.type) &&
               (!a.at.HasValue || !b.at.HasValue || a.at.Value==b.at.Value);
    }

    static void EnrichDraw(GachaDraw target,GachaDraw source){
        if(target==null || source==null)return;
        if(String.IsNullOrEmpty(target.charId) && !String.IsNullOrEmpty(source.charId))target.charId=source.charId;
        if(String.IsNullOrEmpty(target.poolId) && !String.IsNullOrEmpty(source.poolId))target.poolId=source.poolId;
        if(String.IsNullOrEmpty(target.type) && !String.IsNullOrEmpty(source.type))target.type=source.type;
        if(!target.at.HasValue && source.at.HasValue)target.at=source.at;
    }

    static bool ValidDraw(GachaDraw row){
        return row!=null && !String.IsNullOrWhiteSpace(row.name) && row.name.Length<=96 &&
               row.pool!=null && row.pool.Length<=96 && row.time!=null && row.time.Length==19 &&
               row.stars>=0 && row.stars<=6 &&
               (row.charId==null || row.charId.Length<=128) &&
               (row.poolId==null || row.poolId.Length<=128) &&
               (row.type==null || row.type.Length<=96);
    }

    static bool TryReadFile(string file,string uid,out ArkArchive loaded){
        loaded=null;
        try{
            if(String.IsNullOrEmpty(file) || !File.Exists(file))return false;
            var data=Json.Deserialize<ArkArchive>(File.ReadAllText(file,Encoding.UTF8));
            if(data==null || data.version<1 || data.pools==null)return false;
            var cleanPools=new Dictionary<string,List<GachaDraw>>(StringComparer.Ordinal);
            foreach(var kv in data.pools){
                if(String.IsNullOrWhiteSpace(kv.Key) || kv.Value==null)continue;
                cleanPools[kv.Key]=kv.Value.Where(ValidDraw).Select(Clone).ToList();
            }
            data.pools=cleanPools;
            if(data.completedPools==null)data.completedPools=new string[0];
            if(String.IsNullOrEmpty(data.uid))data.uid=uid;
            loaded=data;
            return true;
        }catch(Exception){return false;}
    }

    static void MoveCorruptAside(string path){
        try{
            if(String.IsNullOrEmpty(path) || !File.Exists(path))return;
            string dest=path+".corrupt";
            if(File.Exists(dest))dest=path+"."+DateTime.UtcNow.ToString("yyyyMMddHHmmss")+".corrupt";
            File.Move(path,dest);
        }catch(Exception){}
    }

    public static ArkArchive Load(string path,string uid){
        if(String.IsNullOrEmpty(path))return new ArkArchive{uid=uid};
        bool hasMain=File.Exists(path);
        ArkArchive loaded;
        if(hasMain && TryReadFile(path,uid,out loaded))return loaded;
        if(TryReadFile(path+".bak",uid,out loaded)){
            if(hasMain){
                MoveCorruptAside(path);
                loaded.MainFileWasCorrupt=File.Exists(path);
            }
            loaded.RecoveredFromBackup=true;
            return loaded;
        }
        return new ArkArchive{uid=uid,Corrupted=hasMain};
    }

    public static void Save(string path,ArkArchive archive){
        if(String.IsNullOrEmpty(path) || archive==null)return;
        if(archive.Corrupted)throw new InvalidOperationException("Archive is corrupted; refusing to overwrite disk files.");
        archive.version=1;
        archive.updatedAt=DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        string dir=Path.GetDirectoryName(path);
        if(!String.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(tmp,Json.Serialize(archive),new UTF8Encoding(false));
            if(!File.Exists(tmp))throw new IOException("Missing temporary archive file");
            if(File.Exists(path)){
                ArkArchive existingCheck;
                if(!archive.MainFileWasCorrupt && TryReadFile(path,archive.uid,out existingCheck)){
                    File.Replace(tmp,path,path+".bak");
                }else{
                    MoveCorruptAside(path);
                    if(File.Exists(path))File.Delete(path);
                    File.Move(tmp,path);
                }
            }else File.Move(tmp,path);
            archive.MainFileWasCorrupt=false;
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }

    // Merge newly fetched (newest -> oldest) draws into existing archive using longest tail-head overlap alignment
    // with dual-anchor middle-gap healing if an incomplete older sync left a gap.
    public static List<GachaDraw> MergePool(List<GachaDraw> existing,List<GachaDraw> fetched,out int added,out int overlapLen){
        var existingCopy=(existing??new List<GachaDraw>()).Where(ValidDraw).Select(Clone).ToList();
        var fetchedCopy=(fetched??new List<GachaDraw>()).Where(ValidDraw).Select(Clone).ToList();
        int m=existingCopy.Count,n=fetchedCopy.Count;
        if(n==0){added=0;overlapLen=0;return existingCopy;}
        if(m==0){added=n;overlapLen=0;return fetchedCopy;}

        int bestStart=-1,bestLen=0;
        string existingHeadTime=existingCopy[0].time??"";
        for(int start=0;start<n;start++){
            bool chronoOk=true;
            for(int k=0;k<start;k++){
                if(String.CompareOrdinal(fetchedCopy[k].time??"",existingHeadTime)<0){chronoOk=false;break;}
            }
            if(!chronoOk)continue;
            int len=Math.Min(n-start,m);
            bool match=true;
            for(int j=0;j<len;j++){
                if(!SameDraw(fetchedCopy[start+j],existingCopy[j])){match=false;break;}
            }
            if(match && len>bestLen){bestStart=start;bestLen=len;}
        }

        if(bestStart>=0 && bestLen>=1){
            overlapLen=bestLen;
            if(bestStart+m<=n){
                for(int j=0;j<m;j++)EnrichDraw(fetchedCopy[bestStart+j],existingCopy[j]);
                added=Math.Max(0,n-m);
                return fetchedCopy;
            }
            for(int j=0;j<bestLen;j++)EnrichDraw(existingCopy[j],fetchedCopy[bestStart+j]);
            added=bestStart;
            var merged=new List<GachaDraw>(bestStart+m);
            for(int k=0;k<bestStart;k++)merged.Add(fetchedCopy[k]);
            merged.AddRange(existingCopy);
            return merged;
        }

        // Dual-anchor middle-gap repair: fetched covers existingCopy[0..h-1] + missing gap + existingCopy[h..].
        if(m>=2 && n>=3){
            int bestPre=-1,bestH=0,bestTailStart=-1,bestTLen=0,bestScore=0;
            for(int pre=0;pre<=n-3;pre++){
                bool chronoPre=true;
                for(int k=0;k<pre;k++){
                    if(String.CompareOrdinal(fetchedCopy[k].time??"",existingHeadTime)<0){chronoPre=false;break;}
                }
                if(!chronoPre)continue;
                int maxH=0;
                int hCap=Math.Min(m-1,n-pre-2);
                while(maxH<hCap && SameDraw(fetchedCopy[pre+maxH],existingCopy[maxH]))maxH++;
                for(int h=maxH;h>=1;h--){
                    int rem=m-h;
                    string gapMax=existingCopy[h-1].time??"";
                    string gapMin=existingCopy[h].time??"";
                    int minTail=pre+h+1;
                    for(int tailStart=minTail;tailStart<n;tailStart++){
                        int tLen=Math.Min(n-tailStart,rem);
                        if(tailStart+tLen<n && tLen<rem)continue;
                        if(tLen<Math.Min(3,rem))continue;
                        bool gapOk=true;
                        for(int g=pre+h;g<tailStart;g++){
                            string gt=fetchedCopy[g].time??"";
                            if(String.CompareOrdinal(gt,gapMax)>0 || String.CompareOrdinal(gt,gapMin)<0){gapOk=false;break;}
                        }
                        if(!gapOk)continue;
                        bool tailOk=true;
                        for(int j=0;j<tLen;j++){
                            if(!SameDraw(fetchedCopy[tailStart+j],existingCopy[h+j])){tailOk=false;break;}
                        }
                        if(tailOk && h+tLen>bestScore){
                            bestScore=h+tLen;bestPre=pre;bestH=h;bestTailStart=tailStart;bestTLen=tLen;
                        }
                    }
                }
            }
            if(bestScore>0){
                overlapLen=bestScore;
                int rem=m-bestH;
                if(bestTailStart+rem<=n){
                    for(int j=0;j<bestH;j++)EnrichDraw(fetchedCopy[bestPre+j],existingCopy[j]);
                    for(int j=0;j<rem;j++)EnrichDraw(fetchedCopy[bestTailStart+j],existingCopy[bestH+j]);
                    added=Math.Max(0,n-m);
                    return fetchedCopy;
                }
                for(int j=0;j<bestTLen;j++)EnrichDraw(existingCopy[bestH+j],fetchedCopy[bestTailStart+j]);
                added=bestTailStart-bestH;
                var healed=new List<GachaDraw>(bestTailStart+rem);
                for(int k=0;k<bestTailStart;k++)healed.Add(fetchedCopy[k]);
                for(int k=bestH;k<m;k++)healed.Add(existingCopy[k]);
                return healed;
            }
        }

        overlapLen=0;
        if(String.CompareOrdinal(fetchedCopy[n-1].time??"",existingHeadTime)>=0){
            added=n;
            var merged=new List<GachaDraw>(n+m);
            merged.AddRange(fetchedCopy);
            merged.AddRange(existingCopy);
            return merged;
        }
        added=0;
        return existingCopy;
    }

    // True when any record still retained by the server (the newest serverCount rows) lacks raw metadata.
    public static bool NeedsBackfill(List<GachaDraw> rows,int serverCount){
        if(rows==null)return false;
        int limit=Math.Min(rows.Count,Math.Max(0,serverCount));
        for(int i=0;i<limit;i++){
            var r=rows[i];
            if(r!=null && (!r.at.HasValue || String.IsNullOrEmpty(r.charId)))return true;
        }
        return false;
    }

    // Order-independent union of two copies of the same pool (e.g. in-memory vs. externally edited file).
    // Rows sharing a timestamp belong to one pull; keep the larger batch and enrich it from the other copy.
    public static List<GachaDraw> UnionPool(List<GachaDraw> a,List<GachaDraw> b){
        var left=(a??new List<GachaDraw>()).Where(ValidDraw).Select(Clone).ToList();
        var right=(b??new List<GachaDraw>()).Where(ValidDraw).Select(Clone).ToList();
        if(right.Count==0)return left;
        if(left.Count==0)return right;
        var byTimeL=new Dictionary<string,List<GachaDraw>>(StringComparer.Ordinal);
        var byTimeR=new Dictionary<string,List<GachaDraw>>(StringComparer.Ordinal);
        foreach(var r in left){List<GachaDraw> l;if(!byTimeL.TryGetValue(r.time,out l))byTimeL[r.time]=l=new List<GachaDraw>();l.Add(r);}
        foreach(var r in right){List<GachaDraw> l;if(!byTimeR.TryGetValue(r.time,out l))byTimeR[r.time]=l=new List<GachaDraw>();l.Add(r);}
        var times=byTimeL.Keys.Concat(byTimeR.Keys).Distinct(StringComparer.Ordinal).ToList();
        times.Sort((x,y)=>String.CompareOrdinal(y,x));
        var result=new List<GachaDraw>(Math.Max(left.Count,right.Count));
        foreach(string t in times){
            List<GachaDraw> la,lb;
            byTimeL.TryGetValue(t,out la);
            byTimeR.TryGetValue(t,out lb);
            la=la??new List<GachaDraw>();lb=lb??new List<GachaDraw>();
            var primary=lb.Count>la.Count?lb:la;
            var other=primary==la?lb:la;
            var used=new bool[other.Count];
            foreach(var row in primary){
                for(int i=0;i<other.Count;i++){
                    if(!used[i] && SameDraw(row,other[i])){used[i]=true;EnrichDraw(row,other[i]);break;}
                }
            }
            result.AddRange(primary);
        }
        return result;
    }

    // Fold an on-disk archive into the in-memory copy so external imports are never overwritten.
    public static void MergeArchiveInto(ArkArchive target,ArkArchive disk){
        if(target==null || disk==null || disk.pools==null)return;
        if(target.pools==null)target.pools=new Dictionary<string,List<GachaDraw>>(StringComparer.Ordinal);
        foreach(var kv in disk.pools){
            if(String.IsNullOrWhiteSpace(kv.Key))continue;
            target.pools[kv.Key]=UnionPool(target.GetPool(kv.Key),kv.Value);
        }
        if(disk.completedPools!=null){
            foreach(string t in disk.completedPools)target.MarkComplete(t);
        }
    }

    public static bool ReachedAnchor(List<GachaDraw> existing,int overlapLen,bool wasComplete,int serverTotalCount,int mergedCount){
        return wasComplete && existing!=null && existing.Count>0 &&
               overlapLen>=Math.Min(3,existing.Count) && serverTotalCount<=mergedCount;
    }

    public static GachaMenu MergePoolTypes(GachaMenu serverMenu,ArkArchive archive){
        var baseMenu=serverMenu??GachaMenu.Fallback;
        var list=new List<string>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        if(baseMenu.types!=null){
            foreach(string t in baseMenu.types){
                if(!String.IsNullOrWhiteSpace(t) && seen.Add(t))list.Add(t);
            }
        }
        if(archive!=null && archive.pools!=null){
            foreach(var kv in archive.pools){
                if(kv.Value!=null && kv.Value.Count>0 && !String.IsNullOrWhiteSpace(kv.Key) && seen.Add(kv.Key))
                    list.Add(kv.Key);
            }
        }
        int defIdx=baseMenu.defaultIndex;
        if(defIdx<0 || defIdx>=list.Count)defIdx=0;
        return new GachaMenu{types=list.ToArray(),defaultIndex=defIdx};
    }

    public static GachaPage BuildPage(string type,List<GachaDraw> rows,int requestedIndex){
        var list=rows??new List<GachaDraw>();
        int count=list.Count;
        int totalPages=count<=0?1:1+(count-1)/GachaPage.Size;
        int index=Math.Max(1,Math.Min(requestedIndex,totalPages));
        int first=(index-1)*GachaPage.Size;
        var slice=list.Skip(first).Take(GachaPage.Size).Select(Clone).ToArray();
        return new GachaPage{type=type,index=index,count=count,rows=slice};
    }
 }
}
