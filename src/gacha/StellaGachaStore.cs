using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace YostarDesktop {
 internal sealed class StellaArchive {
    public int version=1;
    public string uid;
    public string updatedAt;
    public Dictionary<string,List<StellaDraw>> pools=new Dictionary<string,List<StellaDraw>>();
 }

 internal sealed class StellaPoolStats {
    public int total,fiveStars,fourStars,threeStars,sinceAnyFive,sinceUpFive,pityLimit,latestBannerPulls;
    public string latestBanner;
    public double fiveRate {get{return total>0?fiveStars*100.0/total:0;}}
    public double avgFive {get{return fiveStars>0?(total-sinceAnyFive)/(double)fiveStars:0;}}
 }

 internal sealed class StellaCaptureSession {
    readonly Dictionary<string,SortedDictionary<int,List<StellaDraw>>> numbered=new Dictionary<string,SortedDictionary<int,List<StellaDraw>>>();
    readonly Dictionary<string,List<StellaDraw>> unnumbered=new Dictionary<string,List<StellaDraw>>();
    readonly Dictionary<string,int> totalPages=new Dictionary<string,int>();
    readonly Dictionary<string,List<StellaDraw>> baseline=new Dictionary<string,List<StellaDraw>>();

    public StellaCaptureSession(StellaArchive current){
        if(current!=null && current.pools!=null){
            foreach(var kv in current.pools){
                if(kv.Value!=null)baseline[kv.Key]=kv.Value.Select(StellaGachaStore.Clone).ToList();
            }
        }
    }

    public List<StellaDraw> Baseline(string storage){
        List<StellaDraw> list;
        return baseline.TryGetValue(storage,out list)?list:new List<StellaDraw>();
    }

    static bool SameRowList(List<StellaDraw> a,List<StellaDraw> b){
        if(a==null || b==null || a.Count!=b.Count)return false;
        for(int i=0;i<a.Count;i++){
            if(!StellaGachaStore.SameDraw(a[i],b[i]))return false;
        }
        return true;
    }

    // Verify chronological monotonicity and prevent a misread page number (e.g. 70->10) from overwriting another page.
    public bool CanAcceptPage(StellaPageResult page,out string reason){
        reason=null;
        if(page==null || !page.Valid){reason=L.T("无效页面","無効なページ","Invalid page");return false;}
        for(int i=0;i<page.rows.Count-1;i++){
            if(String.CompareOrdinal(page.rows[i].time??"",page.rows[i+1].time??"")<0){
                reason=L.T("页内时间顺序异常","ページ内の日時順序が不正です","Invalid chronological order");
                return false;
            }
        }
        if(page.page<=0)return true;
        SortedDictionary<int,List<StellaDraw>> map;
        if(!numbered.TryGetValue(page.storage,out map) || map.Count==0)return true;
        List<StellaDraw> existing;
        if(map.TryGetValue(page.page,out existing) && existing.Count>0){
            if(!SameRowList(existing,page.rows) && page.rows.Count<=existing.Count){
                reason=L.F("与已采第 {0} 页内容冲突","取得済みの {0} ページ目と内容が一致しません","Conflicts with captured page {0}",page.page);
                return false;
            }
        }
        string newest=page.rows[0].time??"";
        string oldest=page.rows[page.rows.Count-1].time??"";
        foreach(var kv in map){
            if(kv.Key==page.page || kv.Value.Count==0)continue;
            if(kv.Key<page.page){
                string prevOldest=kv.Value[kv.Value.Count-1].time??"";
                if(String.CompareOrdinal(prevOldest,newest)<0){
                    reason=L.F("第 {0} 页时间晚于第 {1} 页","{0} ページ目の日時が {1} ページ目より新しいです","Page {0} is newer than page {1}",page.page,kv.Key);
                    return false;
                }
            }else{
                string nextNewest=kv.Value[0].time??"";
                if(String.CompareOrdinal(oldest,nextNewest)<0){
                    reason=L.F("第 {0} 页时间早于第 {1} 页","{0} ページ目の日時が {1} ページ目より古いです","Page {0} is older than page {1}",page.page,kv.Key);
                    return false;
                }
            }
        }
        return true;
    }

    public bool RecordPage(StellaPageResult page){
        string _;
        if(!CanAcceptPage(page,out _))return false;
        string s=page.storage;
        if(page.totalPages>0)totalPages[s]=page.totalPages;
        var copy=page.rows.Select(StellaGachaStore.Clone).ToList();
        if(page.page>0){
            SortedDictionary<int,List<StellaDraw>> map;
            if(!numbered.TryGetValue(s,out map))numbered[s]=map=new SortedDictionary<int,List<StellaDraw>>();
            bool isNew=!map.ContainsKey(page.page);
            map[page.page]=copy;
            return isNew;
        }
        List<StellaDraw> extra;
        if(!unnumbered.TryGetValue(s,out extra))unnumbered[s]=extra=new List<StellaDraw>();
        int added;
        unnumbered[s]=StellaGachaStore.MergePool(extra,copy,out added);
        return added>0;
    }

    public int CapturedPageCount(string storage){
        SortedDictionary<int,List<StellaDraw>> map;
        return numbered.TryGetValue(storage,out map)?map.Count:0;
    }

    public int KnownTotalPages(string storage){
        int t;return totalPages.TryGetValue(storage,out t)?t:0;
    }

    public List<int> MissingPages(string storage,bool includeTail=false){
        var missing=new List<int>();
        SortedDictionary<int,List<StellaDraw>> map;
        if(!numbered.TryGetValue(storage,out map) || map.Count==0)return missing;
        int upper=includeTail && KnownTotalPages(storage)>map.Keys.Last()?KnownTotalPages(storage):map.Keys.Last();
        int lower=includeTail?1:map.Keys.First();
        for(int p=lower;p<=upper;p++)if(!map.ContainsKey(p))missing.Add(p);
        return missing;
    }

    public bool IsComplete(string storage){
        int tot=KnownTotalPages(storage);
        return tot>0 && CapturedPageCount(storage)==tot && MissingPages(storage,true).Count==0;
    }

    public List<StellaDraw> OrderedRows(string storage){
        var list=new List<StellaDraw>();
        SortedDictionary<int,List<StellaDraw>> map;
        if(numbered.TryGetValue(storage,out map)){
            foreach(var kv in map)list.AddRange(kv.Value.Select(StellaGachaStore.Clone));
        }
        List<StellaDraw> extra;
        if(unnumbered.TryGetValue(storage,out extra) && extra.Count>0){
            int _;
            list=StellaGachaStore.MergePool(list,extra,out _);
        }
        return list;
    }

    public bool TouchesBaseline(string storage){
        var baseRows=Baseline(storage);
        if(baseRows.Count==0)return false;
        var fresh=OrderedRows(storage);
        if(fresh.Count==0)return false;
        int minOverlap=Math.Min(3,Math.Min(fresh.Count,baseRows.Count));
        return StellaGachaStore.FindHeadOverlap(fresh,baseRows)>=minOverlap;
    }

    public IEnumerable<string> TouchedStorages(){
        return numbered.Keys.Union(unnumbered.Keys).Distinct();
    }
 }

 internal static class StellaGachaStore {
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=64*1024*1024};

    public static StellaDraw Clone(StellaDraw d){
        return new StellaDraw{id=d.id,type=d.type,name=d.name,banner=d.banner,time=d.time,storage=d.storage,stars=d.stars,up=d.up};
    }

    public static bool SameDraw(StellaDraw a,StellaDraw b){
        if(a==null || b==null)return false;
        return a.time==b.time && a.name==b.name && a.stars==b.stars &&
               a.type==b.type && a.banner==b.banner && a.up==b.up;
    }

    static string SafeAccount(string uid){
        if(String.IsNullOrWhiteSpace(uid))return "local";
        string clean=Regex.Replace(uid.Trim(),@"[^a-zA-Z0-9_-]","");
        return String.IsNullOrEmpty(clean)?"local":clean;
    }

    public static string ArchivePath(string uid){
        return ArchivePath("StellaSora_JP",uid);
    }

    public static string ArchivePath(string gameId,string uid){
        string dir=String.IsNullOrEmpty(gameId)?"StellaSora_JP":gameId;
        return Path.Combine(Store.Profile,"gacha",dir,SafeAccount(uid)+".json");
    }

    public static StellaArchive Load(string path,string uid){
        try{
            if(File.Exists(path)){
                var data=Json.Deserialize<StellaArchive>(File.ReadAllText(path,Encoding.UTF8));
                if(data!=null){
                    if(data.pools==null)data.pools=new Dictionary<string,List<StellaDraw>>();
                    if(String.IsNullOrEmpty(data.uid))data.uid=uid;
                    return data;
                }
            }
        }catch(Exception){}
        return new StellaArchive{uid=uid};
    }

    public static void Save(string path,StellaArchive archive){
        archive.updatedAt=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        string dir=Path.GetDirectoryName(path);
        if(!String.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(tmp,Json.Serialize(archive),new UTF8Encoding(false));
            if(File.Exists(path))File.Replace(tmp,path,null);
            else File.Move(tmp,path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }

    static int FindUniqueSlice(List<StellaDraw> haystack,List<StellaDraw> needle,int offset,int len){
        int found=-1;
        for(int j=0;j<=haystack.Count-len;j++){
            bool ok=true;
            for(int i=0;i<len;i++){
                if(!SameDraw(haystack[j+i],needle[offset+i])){ok=false;break;}
            }
            if(ok){
                if(found>=0)return -1;
                found=j;
            }
        }
        return found;
    }

    // Returns overlap length when existing[0..overlap-1] matches a suffix/slice of fresh starting at some k >= 0.
    public static int FindHeadOverlap(List<StellaDraw> fresh,List<StellaDraw> existing){
        int best=0;
        for(int k=0;k<fresh.Count;k++){
            int avail=Math.Min(fresh.Count-k,existing.Count);
            if(avail<=best)break;
            bool match=true;
            for(int i=0;i<avail;i++){
                if(!SameDraw(fresh[k+i],existing[i])){match=false;break;}
            }
            if(match){best=avail;break;}
        }
        return best;
    }

    // Merge fresh (newest-first) into existing (newest-first) with exact sequence overlap deduplication.
    public static List<StellaDraw> MergePool(List<StellaDraw> existing,List<StellaDraw> fresh,out int added){
        existing=existing??new List<StellaDraw>();
        fresh=fresh??new List<StellaDraw>();
        if(existing.Count==0){added=fresh.Count;return fresh.Select(Clone).ToList();}
        if(fresh.Count==0){added=0;return existing.Select(Clone).ToList();}

        // 1. Check if fresh is already a contiguous sub-slice of existing (re-scanning old page).
        if(fresh.Count<=existing.Count){
            for(int j=0;j<=existing.Count-fresh.Count;j++){
                bool sub=true;
                for(int i=0;i<fresh.Count;i++){
                    if(!SameDraw(existing[j+i],fresh[i])){sub=false;break;}
                }
                if(sub){added=0;return existing.Select(Clone).ToList();}
            }
        }

        // 2. Standard incremental scan: existing's head matches inside fresh at index k.
        for(int k=0;k<fresh.Count;k++){
            int avail=Math.Min(fresh.Count-k,existing.Count);
            bool match=true;
            for(int i=0;i<avail;i++){
                if(!SameDraw(fresh[k+i],existing[i])){match=false;break;}
            }
            if(match){
                // Prefer longer tail between existing and fresh[k..].
                var merged=new List<StellaDraw>(k+Math.Max(existing.Count,fresh.Count-k));
                for(int i=0;i<k;i++)merged.Add(Clone(fresh[i]));
                if(existing.Count>=fresh.Count-k){
                    foreach(var d in existing)merged.Add(Clone(d));
                }else{
                    for(int i=k;i<fresh.Count;i++)merged.Add(Clone(fresh[i]));
                }
                added=merged.Count-existing.Count;
                return merged;
            }
        }

        // 3. Deeper tail scan: existing's tail overlaps fresh's head.
        int maxTail=Math.Min(existing.Count,fresh.Count);
        for(int len=maxTail;len>=1;len--){
            int start=existing.Count-len;
            bool match=true;
            for(int i=0;i<len;i++){
                if(!SameDraw(existing[start+i],fresh[i])){match=false;break;}
            }
            if(match){
                var merged=existing.Select(Clone).ToList();
                for(int i=len;i<fresh.Count;i++)merged.Add(Clone(fresh[i]));
                added=merged.Count-existing.Count;
                return merged;
            }
        }

        // 3b. Gap-filling superset re-scan: fresh matches both the head and tail of existing while having more rows.
        int anchor=Math.Min(5,Math.Min(existing.Count,fresh.Count));
        if(anchor>=3 && fresh.Count>existing.Count){
            bool headOk=true,tailOk=true;
            for(int i=0;i<anchor;i++){
                if(!SameDraw(fresh[i],existing[i])){headOk=false;break;}
                if(!SameDraw(fresh[fresh.Count-1-i],existing[existing.Count-1-i])){tailOk=false;break;}
            }
            if(headOk && tailOk){
                added=fresh.Count-existing.Count;
                return fresh.Select(Clone).ToList();
            }
        }

        // 3c. Local middle-gap splice: scanning adjacent pages around a gap (e.g. 54 -> 55 -> 56) cleanly inserts the missing page.
        if(existing.Count>=10 && fresh.Count>=11){
            int a=FindUniqueSlice(existing,fresh,0,5);
            int b=FindUniqueSlice(existing,fresh,fresh.Count-5,5);
            if(a>=0 && b>a && fresh.Count>(b+5-a)){
                var merged=new List<StellaDraw>(existing.Count-(b+5-a)+fresh.Count);
                for(int i=0;i<a;i++)merged.Add(Clone(existing[i]));
                for(int i=0;i<fresh.Count;i++)merged.Add(Clone(fresh[i]));
                for(int i=b+5;i<existing.Count;i++)merged.Add(Clone(existing[i]));
                added=merged.Count-existing.Count;
                return merged;
            }
        }

        // 4. Disjoint strictly newer or strictly older chunks.
        string freshOldest=fresh[fresh.Count-1].time??"";
        string freshNewest=fresh[0].time??"";
        string existNewest=existing[0].time??"";
        string existOldest=existing[existing.Count-1].time??"";
        if(String.CompareOrdinal(freshOldest,existNewest)>0){
            var merged=fresh.Select(Clone).ToList();
            merged.AddRange(existing.Select(Clone));
            added=fresh.Count;
            return merged;
        }
        if(String.CompareOrdinal(existOldest,freshNewest)>0){
            var merged=existing.Select(Clone).ToList();
            merged.AddRange(fresh.Select(Clone));
            added=fresh.Count;
            return merged;
        }

        // 5. Fallback for overlapping unaligned chunks: group by timestamp descending, multiset dedup per minute.
        var byTime=new SortedDictionary<string,List<StellaDraw>>(Comparer<string>.Create((a,b)=>String.CompareOrdinal(b,a)));
        foreach(var d in existing){
            string t=d.time??"";
            List<StellaDraw> bucket;
            if(!byTime.TryGetValue(t,out bucket))byTime[t]=bucket=new List<StellaDraw>();
            bucket.Add(Clone(d));
        }
        int newCount=0;
        var freshByTime=new Dictionary<string,List<StellaDraw>>();
        foreach(var d in fresh){
            string t=d.time??"";
            List<StellaDraw> bucket;
            if(!freshByTime.TryGetValue(t,out bucket))freshByTime[t]=bucket=new List<StellaDraw>();
            bucket.Add(d);
        }
        foreach(var kv in freshByTime){
            List<StellaDraw> bucket;
            if(!byTime.TryGetValue(kv.Key,out bucket)){
                byTime[kv.Key]=kv.Value.Select(Clone).ToList();
                newCount+=kv.Value.Count;
                continue;
            }
            // Add only occurrences in fresh that exceed existing count for the exact same pull signature in this minute.
            var existingCounts=new Dictionary<string,int>();
            foreach(var d in bucket){
                string sig=d.name+"|"+d.stars+"|"+d.type+"|"+d.banner+"|"+(d.up?"1":"0");
                int c;existingCounts[sig]=existingCounts.TryGetValue(sig,out c)?c+1:1;
            }
            var seenFresh=new Dictionary<string,int>();
            var extras=new List<StellaDraw>();
            foreach(var d in kv.Value){
                string sig=d.name+"|"+d.stars+"|"+d.type+"|"+d.banner+"|"+(d.up?"1":"0");
                int sc;sc=seenFresh.TryGetValue(sig,out sc)?sc+1:1;
                seenFresh[sig]=sc;
                int ec;if(!existingCounts.TryGetValue(sig,out ec) || sc>ec)extras.Add(Clone(d));
            }
            if(extras.Count>0){
                bucket.InsertRange(0,extras);
                newCount+=extras.Count;
            }
        }
        var result=new List<StellaDraw>();
        foreach(var kv in byTime)result.AddRange(kv.Value);
        added=newCount;
        return result;
    }

    static readonly string[] DrawTimeFormats=new[]{
        "yyyy/MM/dd HH:mm","yyyy/MM/dd HH:mm:ss","yyyy-MM-dd HH:mm","yyyy-MM-dd HH:mm:ss"
    };

    static bool TryParseDrawTime(string raw,out DateTime time){
        time=default(DateTime);
        if(String.IsNullOrWhiteSpace(raw))return false;
        return DateTime.TryParseExact(raw.Trim(),DrawTimeFormats,CultureInfo.InvariantCulture,DateTimeStyles.None,out time);
    }

    // Count pulls belonging to the latest banner's current run (including pulls interleaved with concurrent rerun banners,
    // while stopping if the same banner name last appeared >30 days earlier in a previous run).
    public static int CountLatestBannerRunPulls(IList<StellaDraw> rowsNewestFirst){
        if(rowsNewestFirst==null || rowsNewestFirst.Count==0)return 0;
        string target=rowsNewestFirst[0]!=null && !String.IsNullOrWhiteSpace(rowsNewestFirst[0].banner)
            ? rowsNewestFirst[0].banner.Trim() : "";
        if(target.Length==0)return 0;
        int count=0;
        DateTime? prevMatched=null;
        for(int i=0;i<rowsNewestFirst.Count;i++){
            var d=rowsNewestFirst[i];
            if(d==null || !String.Equals((d.banner??"").Trim(),target,StringComparison.Ordinal))continue;
            DateTime cur;
            if(TryParseDrawTime(d.time,out cur)){
                if(prevMatched.HasValue && (prevMatched.Value-cur).TotalDays>30.0)break;
                prevMatched=cur;
            }
            count++;
        }
        return count;
    }

    public static StellaPoolStats ComputeStats(List<StellaDraw> rows,int pityLimit){
        var st=new StellaPoolStats{pityLimit=pityLimit};
        if(rows==null || rows.Count==0)return st;
        st.total=rows.Count;
        st.latestBanner=rows[0].banner??"";
        bool foundAny=false,foundUp=false;
        for(int i=0;i<rows.Count;i++){
            var d=rows[i];
            if(d.stars==5){
                st.fiveStars++;
                if(!foundAny){st.sinceAnyFive=i;foundAny=true;}
                if(d.up && !foundUp){st.sinceUpFive=i;foundUp=true;}
            }else if(d.stars==4)st.fourStars++;
            else st.threeStars++;
        }
        st.latestBannerPulls=CountLatestBannerRunPulls(rows);
        if(!foundAny)st.sinceAnyFive=rows.Count;
        if(!foundUp)st.sinceUpFive=rows.Count;
        return st;
    }

    public static void ExportJson(string path,StellaArchive archive){
        File.WriteAllText(path,Json.Serialize(archive),new UTF8Encoding(false));
    }

    // Import launcher archive JSON or StellaDB/ssgacha exported JSON cleanly into target archive.
    public static int ImportJson(string path,StellaArchive target,StellaCatalog catalog){
        string raw=File.ReadAllText(path,Encoding.UTF8);
        var root=Json.DeserializeObject(raw);
        int totalAdded=0;
        var dict=root as Dictionary<string,object>;
        if(dict!=null && dict.ContainsKey("pools")){
            var imported=Json.Deserialize<StellaArchive>(raw);
            if(imported!=null && imported.pools!=null){
                foreach(var kv in imported.pools){
                    if(kv.Value==null || kv.Value.Count==0)continue;
                    var clean=kv.Value.Where(d=>d!=null && !String.IsNullOrWhiteSpace(d.name) && !String.IsNullOrWhiteSpace(d.time)).ToList();
                    foreach(var d in clean)d.storage=kv.Key;
                    List<StellaDraw> cur;
                    if(!target.pools.TryGetValue(kv.Key,out cur))cur=new List<StellaDraw>();
                    int added;
                    target.pools[kv.Key]=MergePool(cur,clean,out added);
                    totalAdded+=added;
                }
            }
            return totalAdded;
        }
        // Support StellaDB / ssgacha JSON ({ regions: { jp: { history: [...] } } } or { history: [...] })
        var histories=new List<object[]>();
        if(dict!=null){
            if(dict.ContainsKey("history") && dict["history"] is object[])histories.Add((object[])dict["history"]);
            if(dict.ContainsKey("regions") && dict["regions"] is Dictionary<string,object>){
                var regs=(Dictionary<string,object>)dict["regions"];
                foreach(var rv in regs.Values){
                    var rd=rv as Dictionary<string,object>;
                    if(rd!=null && rd.ContainsKey("history") && rd["history"] is object[])
                        histories.Add((object[])rd["history"]);
                }
            }
        }
        if(histories.Count>0){
            var byPool=new Dictionary<string,List<StellaDraw>>();
            foreach(var hist in histories){
                foreach(var entryObj in hist){
                    var entry=entryObj as Dictionary<string,object>;
                    if(entry==null)continue;
                    string sid=entry.ContainsKey("storageId") && entry["storageId"]!=null?entry["storageId"].ToString():"";
                    if(String.IsNullOrEmpty(sid))continue;
                    long ts=0;
                    if(entry.ContainsKey("time") && entry["time"]!=null)Int64.TryParse(entry["time"].ToString(),out ts);
                    string timeStr=ts>0?DateTimeOffset.FromUnixTimeSeconds(ts).ToOffset(TimeSpan.FromHours(9)).ToString("yyyy/MM/dd HH:mm"):"";
                    if(String.IsNullOrEmpty(timeStr))continue;
                    var ids=entry.ContainsKey("ids")?entry["ids"] as object[]:null;
                    if(ids==null)continue;
                    List<StellaDraw> list;
                    if(!byPool.TryGetValue(sid,out list))byPool[sid]=list=new List<StellaDraw>();
                    foreach(var idObj in ids){
                        if(idObj==null)continue;
                        string rawId=idObj.ToString();
                        var item=catalog.FindItemById("c"+rawId)??catalog.FindItemById("d"+rawId);
                        list.Add(new StellaDraw{
                            id=item!=null?item.id:rawId,
                            type=item!=null?item.type:"disc",
                            name=item!=null?item.jp:rawId,
                            banner="",
                            time=timeStr,
                            storage=sid,
                            stars=item!=null?item.stars:3,
                            up=false
                        });
                    }
                }
            }
            foreach(var kv in byPool){
                List<StellaDraw> cur;
                if(!target.pools.TryGetValue(kv.Key,out cur))cur=new List<StellaDraw>();
                int added;
                target.pools[kv.Key]=MergePool(cur,kv.Value,out added);
                totalAdded+=added;
            }
            return totalAdded;
        }
        throw new InvalidDataException(L.T("不支持的抽卡记录 JSON 格式","対応していないガチャ履歴 JSON 形式です。","Unsupported gacha JSON format."));
    }
 }
}
