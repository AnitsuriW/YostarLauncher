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
        return new GachaDraw{name=d.name,pool=d.pool,time=d.time,stars=d.stars};
    }

    public static bool SameDraw(GachaDraw a,GachaDraw b){
        if(a==null || b==null)return false;
        return String.Equals(a.name,b.name,StringComparison.Ordinal) &&
               String.Equals(a.pool,b.pool,StringComparison.Ordinal) &&
               String.Equals(a.time,b.time,StringComparison.Ordinal) &&
               a.stars==b.stars;
    }

    static bool ValidDraw(GachaDraw row){
        return row!=null && !String.IsNullOrWhiteSpace(row.name) && row.name.Length<=96 &&
               row.pool!=null && row.pool.Length<=96 && row.time!=null && row.time.Length==19 &&
               row.stars>=0 && row.stars<=6;
    }

    public static ArkArchive Load(string path,string uid){
        try{
            if(!String.IsNullOrEmpty(path) && File.Exists(path)){
                var data=Json.Deserialize<ArkArchive>(File.ReadAllText(path,Encoding.UTF8));
                if(data!=null){
                    var cleanPools=new Dictionary<string,List<GachaDraw>>(StringComparer.Ordinal);
                    if(data.pools!=null){
                        foreach(var kv in data.pools){
                            if(String.IsNullOrWhiteSpace(kv.Key) || kv.Value==null)continue;
                            cleanPools[kv.Key]=kv.Value.Where(ValidDraw).Select(Clone).ToList();
                        }
                    }
                    data.pools=cleanPools;
                    if(data.completedPools==null)data.completedPools=new string[0];
                    if(String.IsNullOrEmpty(data.uid))data.uid=uid;
                    return data;
                }
            }
        }catch(Exception){}
        return new ArkArchive{uid=uid};
    }

    public static void Save(string path,ArkArchive archive){
        if(String.IsNullOrEmpty(path) || archive==null)return;
        archive.version=1;
        archive.updatedAt=DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        string dir=Path.GetDirectoryName(path);
        if(!String.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(tmp,Json.Serialize(archive),new UTF8Encoding(false));
            if(!File.Exists(tmp))throw new IOException("Missing temporary archive file");
            if(File.Exists(path))File.Replace(tmp,path,path+".bak");
            else File.Move(tmp,path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }

    // Merge newly fetched (newest -> oldest) draws into existing archive using longest tail-head overlap alignment.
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
                added=Math.Max(0,n-m);
                return fetchedCopy;
            }
            added=bestStart;
            var merged=new List<GachaDraw>(bestStart+m);
            for(int k=0;k<bestStart;k++)merged.Add(fetchedCopy[k]);
            merged.AddRange(existingCopy);
            return merged;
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
