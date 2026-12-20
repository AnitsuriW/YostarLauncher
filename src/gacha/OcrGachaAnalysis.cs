using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace YostarDesktop {
 internal sealed class OcrFourStarRef {
    public StellaDraw draw;
    public string avatarKey;
 }

 internal sealed class OcrFiveStarHit {
    public StellaDraw draw;
    public string avatarKey;
    public int pullsCost;
    public string batchKey;
    public int multiGoldCount;
    public List<OcrFourStarRef> fourStarsBefore=new List<OcrFourStarRef>();
 }

 internal sealed class OcrBannerSummary {
    public string bannerName,firstTime,lastTime;
    public int totalPulls,fiveStarCount,upFiveStarCount,fourStarCount,threeStarCount;
    public double avgFiveStarPulls;
    public List<OcrFiveStarHit> fiveStars=new List<OcrFiveStarHit>();
    public List<OcrFourStarRef> unhitFourStars=new List<OcrFourStarRef>();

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

 internal sealed class OcrPoolAnalysis {
    public bool isAzupro;
    public string storageId;
    public int pityLimit,softPityStart;
    public bool isPickupPool,hasGuaranteedUp,hasSpecialRecruit;
    public int totalPulls,fiveStarCount,upFiveStarCount,fourStarCount,threeStarCount;
    public int minFiveStarPulls,maxFiveStarPulls,sinceAnyFive,sinceUpFive,latestBannerPulls;
    public int multiGoldBatches,onePullCount,luckTier;
    public double avgFiveStarPulls,nextFiveStarRate;
    public List<OcrBannerSummary> banners=new List<OcrBannerSummary>();
 }

 internal static class OcrGachaAnalyzer {
    public static bool IsPickupPool(bool isAzupro,string storageId){
        if(isAzupro)return storageId=="1" || storageId=="2";
        return storageId=="1" || storageId=="3";
    }

    public static bool HasGuaranteedUp(bool isAzupro,string storageId){
        return isAzupro && (storageId=="1" || storageId=="2");
    }

    public static bool HasSpecialRecruit(bool isAzupro,string storageId){
        return !isAzupro && storageId=="1";
    }

    public static int SoftPityStart(bool isAzupro,string storageId){
        if(!isAzupro)return 0;
        if(storageId=="1" || storageId=="9")return 71;
        if(storageId=="2" || storageId=="10")return 61;
        return 0;
    }

    public static int DefaultPityLimit(bool isAzupro,string storageId){
        if(isAzupro){
            if(storageId=="2" || storageId=="10")return 80;
            if(storageId=="8")return 30;
            return 90;
        }
        if(storageId=="3" || storageId=="4")return 120;
        if(storageId=="5")return 30;
        return 160;
    }

    // Azur Promilia exact odds:
    // - Character (1/9): base 0.8%, soft 71 (+2%/pull 71..80), high 81 (+8%/pull 81..89), cap 90 (100%).
    // - Anima (2/10): base 1.2%, soft 61 (+2%/pull 61..70), high 71 (+8%/pull 71..79), cap 80 (100%).
    // - Beginner (8): base 0.8%, 30th pull 100% if no 5* yet.
    // Stella Sora: flat 2.0% base rate (no soft pity ramp).
    public static double NextFiveStarRatePercent(bool isAzupro,string storageId,int sinceAnyFive,int totalPulls,int fiveStarCount){
        if(!isAzupro){
            int cap=DefaultPityLimit(false,storageId);
            if(storageId=="5" && totalPulls>=cap)return 0.0;
            if(sinceAnyFive+1>=cap)return 100.0;
            return 2.0;
        }
        if(storageId=="8"){
            if(totalPulls>=30)return 0.0;
            if(totalPulls+1==30 && fiveStarCount==0)return 100.0;
            return 0.8;
        }
        bool anima=storageId=="2" || storageId=="10";
        double baseRate=anima?1.2:0.8;
        int soft=anima?61:71;
        int high=anima?71:81;
        int capLimit=anima?80:90;
        int pull=sinceAnyFive+1;
        if(pull>=capLimit)return 100.0;
        int softSteps=Math.Max(0,Math.Min(pull+1,high)-soft);
        int highSteps=Math.Max(0,pull+1-high);
        return Math.Min(100.0,Math.Round(baseRate+softSteps*2.0+highSteps*8.0,2));
    }

    // 0=none, 1=legendary, 2=very lucky, 3=lucky, 4=average, 5=unlucky, 6=rough
    public static int ComputeLuckTier(bool isAzupro,string storageId,int pityLimit,int fiveStarCount,double avgPulls){
        if(fiveStarCount<=0 || avgPulls<=0.0)return 0;
        if(isAzupro){
            if(storageId=="8" || pityLimit<=30){
                if(avgPulls<=10.0)return 1;
                if(avgPulls<=15.0)return 2;
                if(avgPulls<=20.0)return 3;
                if(avgPulls<=25.0)return 4;
                if(avgPulls<=28.0)return 5;
                return 6;
            }
            if(storageId=="2" || storageId=="10" || pityLimit<=80){
                if(avgPulls<=28.0)return 1;
                if(avgPulls<=40.0)return 2;
                if(avgPulls<=50.0)return 3;
                if(avgPulls<=60.0)return 4;
                if(avgPulls<=69.0)return 5;
                return 6;
            }
            if(avgPulls<=32.0)return 1;
            if(avgPulls<=45.0)return 2;
            if(avgPulls<=58.0)return 3;
            if(avgPulls<=69.0)return 4;
            if(avgPulls<=78.0)return 5;
            return 6;
        }
        if(pityLimit<=30){
            if(avgPulls<=10.0)return 1;
            if(avgPulls<=15.0)return 2;
            if(avgPulls<=20.0)return 3;
            if(avgPulls<=25.0)return 4;
            if(avgPulls<=28.0)return 5;
            return 6;
        }
        // Stella Sora 2.0% flat base rate (expected avg ~45-50 pulls)
        if(avgPulls<=25.0)return 1;
        if(avgPulls<=35.0)return 2;
        if(avgPulls<=45.0)return 3;
        if(avgPulls<=55.0)return 4;
        if(avgPulls<=70.0)return 5;
        return 6;
    }

    public static string PullBarTone(bool isAzupro,string storageId,int pityLimit,int pullsCost){
        if(isAzupro){
            if(storageId=="8" || pityLimit<=30){
                if(pullsCost<=15)return "green";
                if(pullsCost<=24)return "gold";
                return "red";
            }
            if(storageId=="2" || storageId=="10" || pityLimit<=80){
                if(pullsCost<=35)return "green";
                if(pullsCost<=60)return "gold";
                return "red";
            }
            if(pullsCost<=40)return "green";
            if(pullsCost<=70)return "gold";
            return "red";
        }
        if(pityLimit<=30){
            if(pullsCost<=15)return "green";
            if(pullsCost<=24)return "gold";
            return "red";
        }
        if(pullsCost<=30)return "green";
        if(pullsCost<=60)return "gold";
        return "red";
    }

    public static double PullBarBaseline(bool isAzupro,string storageId,int pityLimit){
        if(isAzupro){
            if(storageId=="8" || pityLimit<=30)return 30.0;
            if(storageId=="2" || storageId=="10" || pityLimit<=80)return 80.0;
            return 90.0;
        }
        if(pityLimit<=30)return 30.0;
        return 100.0;
    }

    static string BannerKey(StellaDraw d){
        if(d==null || String.IsNullOrWhiteSpace(d.banner))return "";
        return d.banner.Trim();
    }

    // Compute full analytics directly in memory from existing StellaArchive rows (ordered newest -> oldest).
    public static OcrPoolAnalysis Analyze(bool isAzupro,string storageId,int pityLimit,IList<StellaDraw> rowsNewestFirst){
        int cap=pityLimit>0?pityLimit:DefaultPityLimit(isAzupro,storageId);
        var result=new OcrPoolAnalysis{
            isAzupro=isAzupro,
            storageId=storageId??"",
            pityLimit=cap,
            softPityStart=SoftPityStart(isAzupro,storageId),
            isPickupPool=IsPickupPool(isAzupro,storageId),
            hasGuaranteedUp=HasGuaranteedUp(isAzupro,storageId),
            hasSpecialRecruit=HasSpecialRecruit(isAzupro,storageId),
            nextFiveStarRate=NextFiveStarRatePercent(isAzupro,storageId,0,0,0)
        };
        if(rowsNewestFirst==null || rowsNewestFirst.Count==0)return result;

        var chrono=new List<StellaDraw>(rowsNewestFirst.Count);
        for(int i=rowsNewestFirst.Count-1;i>=0;i--){
            if(rowsNewestFirst[i]!=null)chrono.Add(rowsNewestFirst[i]);
        }
        if(chrono.Count==0)return result;

        // Assign 10-pull batch keys: minute timestamps with >10 draws are chunked in 10s so two back-to-back 10-pulls
        // in the same minute do not merge into a false multi-gold batch.
        var batchKeys=new string[chrono.Count];
        int runStart=0;
        while(runStart<chrono.Count){
            string t=chrono[runStart].time??"";
            string bKey=BannerKey(chrono[runStart]);
            int runEnd=runStart+1;
            while(runEnd<chrono.Count && (chrono[runEnd].time??"")==t && BannerKey(chrono[runEnd])==bKey)runEnd++;
            int runLen=runEnd-runStart;
            for(int k=0;k<runLen;k++){
                batchKeys[runStart+k]=String.IsNullOrEmpty(t)?"":("t:"+t+"#"+(k/10));
            }
            runStart=runEnd;
        }

        var bannersChrono=new List<OcrBannerSummary>();
        OcrBannerSummary currentBanner=null;
        string currentKey=null;
        int pityAny=0,pityUp=0;
        var fourBuffer=new List<OcrFourStarRef>();
        int totalFiveCostSum=0;
        int minCost=Int32.MaxValue,maxCost=0;

        for(int i=0;i<chrono.Count;i++){
            var d=chrono[i];
            string key=BannerKey(d);
            if(currentBanner==null || !String.Equals(key,currentKey,StringComparison.Ordinal)){
                currentKey=key;
                currentBanner=new OcrBannerSummary{
                    bannerName=String.IsNullOrEmpty(key)?"—":key,
                    firstTime=d.time,
                    lastTime=d.time
                };
                bannersChrono.Add(currentBanner);
            }else{
                currentBanner.lastTime=d.time;
            }

            result.totalPulls++;
            currentBanner.totalPulls++;
            pityAny++;
            pityUp++;

            string avatarKey=OcrAvatarCache.ResolveKey(isAzupro,d.id,d.type,d.name);
            if(d.stars==5){
                result.fiveStarCount++;
                currentBanner.fiveStarCount++;
                bool countsAsUp=d.up || result.hasGuaranteedUp;
                if(countsAsUp){
                    result.upFiveStarCount++;
                    currentBanner.upFiveStarCount++;
                    pityUp=0;
                }
                totalFiveCostSum+=pityAny;
                if(pityAny<minCost)minCost=pityAny;
                if(pityAny>maxCost)maxCost=pityAny;
                if(pityAny==1)result.onePullCount++;
                var fours=new List<OcrFourStarRef>(fourBuffer);
                fours.Reverse();
                currentBanner.fiveStars.Add(new OcrFiveStarHit{
                    draw=d,
                    avatarKey=avatarKey,
                    pullsCost=pityAny,
                    batchKey=batchKeys[i],
                    multiGoldCount=1,
                    fourStarsBefore=fours
                });
                pityAny=0;
                fourBuffer.Clear();
            }else if(d.stars==4){
                result.fourStarCount++;
                currentBanner.fourStarCount++;
                fourBuffer.Add(new OcrFourStarRef{draw=d,avatarKey=avatarKey});
            }else{
                result.threeStarCount++;
                currentBanner.threeStarCount++;
            }
        }

        if(currentBanner!=null){
            fourBuffer.Reverse();
            currentBanner.unhitFourStars=new List<OcrFourStarRef>(fourBuffer);
        }

        for(int b=0;b<bannersChrono.Count;b++){
            var banner=bannersChrono[b];
            var batchCounts=new Dictionary<string,int>(StringComparer.Ordinal);
            int bannerCostSum=0;
            for(int s=0;s<banner.fiveStars.Count;s++){
                var hit=banner.fiveStars[s];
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
            for(int s=0;s<banner.fiveStars.Count;s++){
                var hit=banner.fiveStars[s];
                int c;
                hit.multiGoldCount=(!String.IsNullOrEmpty(hit.batchKey) && batchCounts.TryGetValue(hit.batchKey,out c))?c:1;
            }
            banner.avgFiveStarPulls=banner.fiveStarCount>0?(double)bannerCostSum/banner.fiveStarCount:0.0;
            banner.fiveStars.Reverse();
        }

        bannersChrono.Reverse();
        result.banners=bannersChrono;
        result.latestBannerPulls=bannersChrono.Count>0?bannersChrono[0].totalPulls:0;
        result.avgFiveStarPulls=result.fiveStarCount>0?(double)totalFiveCostSum/result.fiveStarCount:0.0;
        result.minFiveStarPulls=result.fiveStarCount>0?minCost:0;
        result.maxFiveStarPulls=result.fiveStarCount>0?maxCost:0;
        result.sinceAnyFive=pityAny;
        result.sinceUpFive=pityUp;
        result.nextFiveStarRate=NextFiveStarRatePercent(isAzupro,storageId,pityAny,result.totalPulls,result.fiveStarCount);
        result.luckTier=ComputeLuckTier(isAzupro,storageId,cap,result.fiveStarCount,result.avgFiveStarPulls);
        return result;
    }
 }

 internal static class OcrAvatarCache {
    const string StellaHeadPrefix="https://raw.githubusercontent.com/AutumnVN/ssassets/main/export/assets/assetbundles/icon/head/head_";
    const string StellaDiscPrefix="https://raw.githubusercontent.com/AutumnVN/ssassets/main/export/assets/assetbundles/icon/outfit/outfit_";
    const string AzuproPortraitPrefix="https://raw.githubusercontent.com/MaratangNearl/azupro_gacha_simulator/main/public/assets/portraits/";

    static readonly Regex StellaCharId=new Regex(@"^c(\d{2,6})$",RegexOptions.Compiled);
    static readonly Regex StellaDiscId=new Regex(@"^d\d{2}(\d{3,6})$",RegexOptions.Compiled);
    static readonly Regex SafeAzuproFile=new Regex(@"^[a-z0-9-]+\.(webp|png|jpg)$",RegexOptions.Compiled);

    static readonly Dictionary<string,string> AzuproById=new Dictionary<string,string>(StringComparer.Ordinal){
        {"h101010","xiaoyu.webp"},
        {"h101014","lan-xiangzi.png"},
        {"h111001","faridah.webp"},
        {"h108002","luruka.webp"},
        {"h101008","peipei.png"},
        {"h112001","cathbelle.webp"},
        {"h107003","abby.webp"},
        {"h109002","shalle.webp"},
        {"h103002","ruby.webp"},
        {"h107002","metsa.webp"},
        {"h109001","morwyn.webp"},
        {"h199003","nono.webp"},
        {"h102001","lily.webp"},
        {"h101007","pengpeng.webp"},
        {"h108005","katalua.webp"},
        {"h108003","mitty.webp"},
        {"h107001","symphoria.webp"},
        {"h199008","maple.png"},
        {"h108001","terara.webp"},
        {"h101003","han-youyou.webp"},
        {"h112002","anais.webp"},
        {"a10122","flower.jpg"}
    };

    static readonly Dictionary<string,string> AzuproByJp=new Dictionary<string,string>(StringComparer.Ordinal){
        {"塗山小玉","xiaoyu.webp"},
        {"源千代","chiyo.png"},
        {"蘭香子","lan-xiangzi.png"},
        {"ファランタ","faridah.webp"},
        {"ルルカ","luruka.webp"},
        {"ペイペイ","peipei.png"},
        {"キャスベル","cathbelle.webp"},
        {"アビィ","abby.webp"},
        {"シャル","shalle.webp"},
        {"ルビーナ","ruby.webp"},
        {"メーツァ","metsa.webp"},
        {"モーレン","morwyn.webp"},
        {"ノノ","nono.webp"},
        {"リリィ","lily.webp"},
        {"ポンポン","pengpeng.webp"},
        {"カタル","katalua.webp"},
        {"ミィティ","mitty.webp"},
        {"シンフォーリア","symphoria.webp"},
        {"メイプル","maple.png"},
        {"テララ","terara.webp"},
        {"寒悠悠","han-youyou.webp"},
        {"アニス","anais.webp"},
        {"花ノ舞","flower.jpg"},
        {"妖影斬り","shadow.jpg"}
    };

    static readonly ConcurrentDictionary<string,BitmapImage> Memory=new ConcurrentDictionary<string,BitmapImage>(StringComparer.Ordinal);
    static readonly ConcurrentDictionary<string,bool> Missing=new ConcurrentDictionary<string,bool>(StringComparer.Ordinal);
    static readonly SemaphoreSlim Gate=new SemaphoreSlim(4,4);
    static readonly HttpClient Client=CreateClient();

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

    public static string ResolveKey(bool isAzupro,string itemId,string itemType,string jpName){
        if(isAzupro){
            string file=null;
            if(!String.IsNullOrWhiteSpace(itemId))AzuproById.TryGetValue(itemId.Trim(),out file);
            if(file==null && !String.IsNullOrWhiteSpace(jpName))
                AzuproByJp.TryGetValue(jpName.Trim().Normalize(NormalizationForm.FormKC),out file);
            return file!=null && SafeAzuproFile.IsMatch(file)?"azupro:"+file:null;
        }
        if(String.IsNullOrWhiteSpace(itemId))return null;
        string clean=itemId.Trim();
        if(StellaCharId.IsMatch(clean) || StellaDiscId.IsMatch(clean))return "nova:"+clean;
        return null;
    }

    public static bool IsStellaCharFace(string avatarKey){
        return !String.IsNullOrEmpty(avatarKey) && avatarKey.StartsWith("nova:c",StringComparison.Ordinal);
    }

    public static bool TryResolveRemote(string avatarKey,out string url,out string cachePath){
        url=null;
        cachePath=null;
        if(String.IsNullOrEmpty(avatarKey))return false;
        if(avatarKey.StartsWith("nova:",StringComparison.Ordinal)){
            string id=avatarKey.Substring(5);
            var cm=StellaCharId.Match(id);
            if(cm.Success){
                url=StellaHeadPrefix+cm.Groups[1].Value+"01_S.webp";
                cachePath=Path.Combine(Store.Profile,"images","stella-avatars",id+"_s.webp");
                return true;
            }
            var dm=StellaDiscId.Match(id);
            if(dm.Success){
                url=StellaDiscPrefix+dm.Groups[1].Value+".webp";
                cachePath=Path.Combine(Store.Profile,"images","stella-avatars",id+".webp");
                return true;
            }
            return false;
        }
        if(avatarKey.StartsWith("azupro:",StringComparison.Ordinal)){
            string file=avatarKey.Substring(7);
            if(!SafeAzuproFile.IsMatch(file))return false;
            url=AzuproPortraitPrefix+file;
            cachePath=Path.Combine(Store.Profile,"images","azupro-avatars",file);
            return true;
        }
        return false;
    }

    static BitmapImage LoadBitmap(string path){
        var image=new BitmapImage();
        using(var stream=File.OpenRead(path)){
            image.BeginInit();
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=128;
            image.StreamSource=stream;
            image.EndInit();
            image.Freeze();
        }
        return image;
    }

    public static BitmapImage TryGetCached(string avatarKey){
        string url,path;
        if(!TryResolveRemote(avatarKey,out url,out path))return null;
        BitmapImage cached;
        if(Memory.TryGetValue(avatarKey,out cached))return cached;
        if(!File.Exists(path))return null;
        try{
            var img=LoadBitmap(path);
            Memory[avatarKey]=img;
            return img;
        }catch(Exception){return null;}
    }

    public static async Task<BitmapImage> GetOrFetchAsync(string avatarKey,bool allowNetwork){
        string url,path;
        if(!TryResolveRemote(avatarKey,out url,out path))return null;
        var existing=TryGetCached(avatarKey);
        if(existing!=null || !allowNetwork || Missing.ContainsKey(avatarKey))return existing;

        await Gate.WaitAsync().ConfigureAwait(false);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            existing=TryGetCached(avatarKey);
            if(existing!=null)return existing;
            using(var resp=await Client.GetAsync(url).ConfigureAwait(false)){
                if(!resp.IsSuccessStatusCode){
                    if((int)resp.StatusCode==404)Missing[avatarKey]=true;
                    return null;
                }
                byte[] bytes=await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if(bytes==null || bytes.Length<64)return null;
                string dir=Path.GetDirectoryName(path);
                if(!String.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
                File.WriteAllBytes(tmp,bytes);
                var img=LoadBitmap(tmp);
                if(!File.Exists(path))File.Move(tmp,path);
                Memory[avatarKey]=img;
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
