using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace YostarDesktop {
 internal sealed class ArkFiveStarRef {
    public GachaDraw draw;
    public string charId;
 }

 internal sealed class ArkSixStarHit {
    public GachaDraw draw;
    public string charId;
    public int pullsCost;
    public string batchKey;
    public int multiGoldCount;
    public List<ArkFiveStarRef> fiveStarsBefore=new List<ArkFiveStarRef>();
 }

 internal sealed class ArkBannerSummary {
    public string poolName,poolId,firstTime,lastTime;
    public int totalPulls,sixStarCount,fiveStarCount,fourStarCount,threeStarCount;
    public int unhitPity;
    public double avgSixStarPulls;
    public List<ArkSixStarHit> sixStars=new List<ArkSixStarHit>();
    public List<ArkFiveStarRef> unhitFiveStars=new List<ArkFiveStarRef>();

    public string DateRange {
        get {
            string a=ShortDate(firstTime),b=ShortDate(lastTime);
            if(String.IsNullOrEmpty(a))return b;
            if(String.IsNullOrEmpty(b) || a==b)return a;
            return a+" – "+b;
        }
    }

    static string ShortDate(string time){
        if(String.IsNullOrEmpty(time) || time.Length<10)return "";
        return time.Substring(5,2)+"."+time.Substring(8,2);
    }
 }

 internal sealed class ArkPoolAnalysis {
    public string poolType;
    public bool independentBannerPity;
    public int totalPulls,sixStarCount,fiveStarCount,fourStarCount,threeStarCount;
    public int minSixStarPulls,maxSixStarPulls,currentPity,nextSixStarRate;
    public int multiGoldBatches,onePullCount,luckTier;
    public double avgSixStarPulls;
    public List<ArkBannerSummary> banners=new List<ArkBannerSummary>();
 }

 internal static class ArkGachaAnalyzer {
    public static bool IsIndependentBannerPity(string poolType){
        return String.Equals(poolType,"リミテッドスカウト",StringComparison.Ordinal);
    }

    // Arknights 6-star soft pity: pulls 1..50 (padded 0..49) = 2%; pull 51 (padded 50) = 4%, +2% each pull up to 100% at pull 99.
    public static int NextSixStarRatePercent(int currentPity){
        if(currentPity<50)return 2;
        return Math.Min(100,2+(currentPity-49)*2);
    }

    // 0=none, 1=legendary(<=22), 2=very lucky(<=28), 3=lucky(<=34.5), 4=average(<=42), 5=unlucky(<=52), 6=rough(>52)
    public static int ComputeLuckTier(int sixStarCount,double avgPulls){
        if(sixStarCount<=0 || avgPulls<=0.0)return 0;
        if(avgPulls<=22.0)return 1;
        if(avgPulls<=28.0)return 2;
        if(avgPulls<=34.5)return 3;
        if(avgPulls<=42.0)return 4;
        if(avgPulls<=52.0)return 5;
        return 6;
    }

    public static string PullBarTone(int pullsCost){
        if(pullsCost<=30)return "green";
        if(pullsCost<=50)return "gold";
        return "red";
    }

    static string BannerKey(GachaDraw d){
        if(d==null)return "";
        if(!String.IsNullOrWhiteSpace(d.pool))return d.pool.Trim();
        return d.poolId??"";
    }

    static string BatchKey(GachaDraw d){
        if(d==null)return "";
        if(d.at.HasValue && d.at.Value>0)return "at:"+d.at.Value;
        return "t:"+(d.time??"");
    }

    // Compute full pool analytics directly from the existing Archive draw list (ordered newest -> oldest).
    public static ArkPoolAnalysis Analyze(string poolType,IList<GachaDraw> rowsNewestFirst,Func<string,string,string> resolveCharId=null){
        bool independent=IsIndependentBannerPity(poolType);
        var result=new ArkPoolAnalysis{
            poolType=poolType??"",
            independentBannerPity=independent,
            nextSixStarRate=2
        };
        if(rowsNewestFirst==null || rowsNewestFirst.Count==0)return result;

        var chrono=new List<GachaDraw>(rowsNewestFirst.Count);
        for(int i=rowsNewestFirst.Count-1;i>=0;i--){
            if(rowsNewestFirst[i]!=null)chrono.Add(rowsNewestFirst[i]);
        }
        if(chrono.Count==0)return result;

        var bannersChrono=new List<ArkBannerSummary>();
        ArkBannerSummary currentBanner=null;
        string currentKey=null;
        int pity=0;
        var fiveBuffer=new List<ArkFiveStarRef>();
        int totalSixCostSum=0;
        int minCost=Int32.MaxValue,maxCost=0;

        for(int i=0;i<chrono.Count;i++){
            var d=chrono[i];
            string key=BannerKey(d);
            if(currentBanner==null || !String.Equals(key,currentKey,StringComparison.Ordinal)){
                if(currentBanner!=null && independent){
                    currentBanner.unhitPity=pity;
                    fiveBuffer.Reverse();
                    currentBanner.unhitFiveStars=new List<ArkFiveStarRef>(fiveBuffer);
                    pity=0;
                    fiveBuffer.Clear();
                }
                currentKey=key;
                currentBanner=new ArkBannerSummary{
                    poolName=String.IsNullOrWhiteSpace(d.pool)?"—":d.pool.Trim(),
                    poolId=d.poolId,
                    firstTime=d.time,
                    lastTime=d.time
                };
                bannersChrono.Add(currentBanner);
            }else{
                if(String.IsNullOrEmpty(currentBanner.poolId) && !String.IsNullOrEmpty(d.poolId))currentBanner.poolId=d.poolId;
                currentBanner.lastTime=d.time;
            }

            result.totalPulls++;
            currentBanner.totalPulls++;
            pity++;

            string cid=resolveCharId!=null?resolveCharId(d.name,d.charId):d.charId;
            if(d.stars==6){
                result.sixStarCount++;
                currentBanner.sixStarCount++;
                totalSixCostSum+=pity;
                if(pity<minCost)minCost=pity;
                if(pity>maxCost)maxCost=pity;
                if(pity==1)result.onePullCount++;
                var fives=new List<ArkFiveStarRef>(fiveBuffer);
                fives.Reverse();
                currentBanner.sixStars.Add(new ArkSixStarHit{
                    draw=d,
                    charId=cid,
                    pullsCost=pity,
                    batchKey=BatchKey(d),
                    multiGoldCount=1,
                    fiveStarsBefore=fives
                });
                pity=0;
                fiveBuffer.Clear();
            }else if(d.stars==5){
                result.fiveStarCount++;
                currentBanner.fiveStarCount++;
                fiveBuffer.Add(new ArkFiveStarRef{draw=d,charId=cid});
            }else if(d.stars==4){
                result.fourStarCount++;
                currentBanner.fourStarCount++;
            }else if(d.stars==3){
                result.threeStarCount++;
                currentBanner.threeStarCount++;
            }
        }

        if(currentBanner!=null){
            currentBanner.unhitPity=pity;
            fiveBuffer.Reverse();
            currentBanner.unhitFiveStars=new List<ArkFiveStarRef>(fiveBuffer);
        }

        for(int b=0;b<bannersChrono.Count;b++){
            var banner=bannersChrono[b];
            var batchCounts=new Dictionary<string,int>(StringComparer.Ordinal);
            int bannerCostSum=0;
            for(int s=0;s<banner.sixStars.Count;s++){
                var hit=banner.sixStars[s];
                bannerCostSum+=hit.pullsCost;
                if(!String.IsNullOrEmpty(hit.batchKey)){
                    int c;
                    batchCounts.TryGetValue(hit.batchKey,out c);
                    batchCounts[hit.batchKey]=c+1;
                }
            }
            foreach(var kv in batchCounts){
                if(kv.Value>=2)result.multiGoldBatches++;
            }
            for(int s=0;s<banner.sixStars.Count;s++){
                var hit=banner.sixStars[s];
                int c;
                hit.multiGoldCount=(!String.IsNullOrEmpty(hit.batchKey) && batchCounts.TryGetValue(hit.batchKey,out c))?c:1;
            }
            banner.avgSixStarPulls=banner.sixStarCount>0?(double)bannerCostSum/banner.sixStarCount:0.0;
            banner.sixStars.Reverse();
        }

        bannersChrono.Reverse();
        result.banners=bannersChrono;
        result.avgSixStarPulls=result.sixStarCount>0?(double)totalSixCostSum/result.sixStarCount:0.0;
        result.minSixStarPulls=result.sixStarCount>0?minCost:0;
        result.maxSixStarPulls=result.sixStarCount>0?maxCost:0;
        result.currentPity=pity;
        result.nextSixStarRate=NextSixStarRatePercent(pity);
        result.luckTier=ComputeLuckTier(result.sixStarCount,result.avgSixStarPulls);
        return result;
    }
 }

 internal static class ArkAvatarCache {
    const string SourcePrefix="https://raw.githubusercontent.com/yuanyan3060/ArknightsGameResource/main/avatar/";
    static readonly Regex SafeCharId=new Regex(@"^char_[a-zA-Z0-9_]+$",RegexOptions.Compiled);
    static readonly ConcurrentDictionary<string,BitmapImage> Memory=new ConcurrentDictionary<string,BitmapImage>(StringComparer.Ordinal);
    static readonly ConcurrentDictionary<string,bool> Missing=new ConcurrentDictionary<string,bool>(StringComparer.Ordinal);
    static readonly SemaphoreSlim Gate=new SemaphoreSlim(4,4);
    static readonly HttpClient Client=CreateClient();
    static readonly object MapLock=new object();
    static Dictionary<string,string> jpToCharId;

    static HttpClient CreateClient(){
        OperatorUpdate.EnsureTls();
        var client=new HttpClient(new HttpClientHandler{
            UseCookies=false,
            AllowAutoRedirect=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        }){Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=2*1024*1024};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("YostarLauncher/1.2.5");
        return client;
    }

    public static bool ValidCharId(string charId){
        return !String.IsNullOrEmpty(charId) && charId.Length<=64 && SafeCharId.IsMatch(charId);
    }

    static void EnsureReverseMap(string operatorDictPath){
        if(jpToCharId!=null)return;
        lock(MapLock){
            if(jpToCharId!=null)return;
            var map=new Dictionary<string,string>(StringComparer.Ordinal);
            try{
                Dictionary<string,string> keyByCharId=null;
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("operator-keys.json")){
                    if(stream!=null){
                        using(var reader=new StreamReader(stream,Encoding.UTF8))
                            keyByCharId=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(reader.ReadToEnd());
                    }
                }
                var slugToCharId=new Dictionary<string,string>(StringComparer.Ordinal);
                if(keyByCharId!=null){
                    foreach(var kv in keyByCharId){
                        if(ValidCharId(kv.Key) && !String.IsNullOrWhiteSpace(kv.Value) && !slugToCharId.ContainsKey(kv.Value))
                            slugToCharId[kv.Value]=kv.Key;
                    }
                }
                var dict=Store.Read<Dictionary<string,OperatorName>>(operatorDictPath);
                if(dict!=null){
                    foreach(var kv in dict){
                        if(kv.Value==null || String.IsNullOrWhiteSpace(kv.Value.jp))continue;
                        string cid;
                        if(!slugToCharId.TryGetValue(kv.Key,out cid)){
                            string inferred="char_"+kv.Key.Replace('-','_');
                            if(ValidCharId(inferred))cid=inferred;
                        }
                        if(ValidCharId(cid)){
                            string normJp=kv.Value.jp.Trim().Normalize(NormalizationForm.FormKC);
                            if(!map.ContainsKey(normJp))map[normJp]=cid;
                        }
                    }
                }
            }catch(Exception){}
            jpToCharId=map;
        }
    }

    public static string ResolveCharId(string jpName,string explicitCharId,string operatorDictPath=null){
        if(ValidCharId(explicitCharId))return explicitCharId;
        if(String.IsNullOrWhiteSpace(jpName))return null;
        EnsureReverseMap(operatorDictPath??Path.Combine(Store.Root,"dicts","character-i18n-new.json"));
        string cid;
        return jpToCharId!=null && jpToCharId.TryGetValue(jpName.Trim().Normalize(NormalizationForm.FormKC),out cid)?cid:null;
    }

    public static string CachePath(string charId){
        return Path.Combine(Store.Profile,"images","ark-avatars",charId+".png");
    }

    static BitmapImage LoadBitmap(string path){
        var image=new BitmapImage();
        using(var stream=File.OpenRead(path)){
            image.BeginInit();
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=64;
            image.StreamSource=stream;
            image.EndInit();
            image.Freeze();
        }
        return image;
    }

    public static BitmapImage TryGetCached(string charId){
        if(!ValidCharId(charId))return null;
        BitmapImage cached;
        if(Memory.TryGetValue(charId,out cached))return cached;
        string path=CachePath(charId);
        if(!File.Exists(path))return null;
        try{
            var img=LoadBitmap(path);
            Memory[charId]=img;
            return img;
        }catch(Exception){return null;}
    }

    public static async Task<BitmapImage> GetOrFetchAsync(string charId,bool allowNetwork){
        if(!ValidCharId(charId))return null;
        var existing=TryGetCached(charId);
        if(existing!=null || !allowNetwork || Missing.ContainsKey(charId))return existing;

        await Gate.WaitAsync().ConfigureAwait(false);
        string path=CachePath(charId);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            existing=TryGetCached(charId);
            if(existing!=null)return existing;
            using(var resp=await Client.GetAsync(SourcePrefix+charId+".png").ConfigureAwait(false)){
                if(!resp.IsSuccessStatusCode){
                    if((int)resp.StatusCode==404)Missing[charId]=true;
                    return null;
                }
                byte[] bytes=await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if(bytes==null || bytes.Length<64)return null;
                string dir=Path.GetDirectoryName(path);
                if(!String.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
                File.WriteAllBytes(tmp,bytes);
                var img=LoadBitmap(tmp);
                if(!File.Exists(path))File.Move(tmp,path);
                Memory[charId]=img;
                return img;
            }
        }catch(Exception){return null;}
        finally{
            try{if(File.Exists(tmp))File.Delete(tmp);}catch(Exception){}
            Gate.Release();
        }
    }
 }
}
