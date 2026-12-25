using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace YostarDesktop {
 internal sealed class StellaItem {
    public string id,type,jp,cn,en,icon;
    public int stars;
 }
 internal sealed class StellaStorage {
    public string id,jp,cn,en;
    public int pity;
 }
 internal sealed class StellaBanner {
    public string jp,cn,en,storage;
 }
 internal sealed class StellaCatalogData {
    public StellaItem[] items;
    public StellaStorage[] storages;
    public StellaBanner[] banners;
 }

 internal sealed class StellaCatalog {
    public readonly List<StellaItem> Items=new List<StellaItem>();
    public readonly List<StellaStorage> Storages=new List<StellaStorage>();
    public readonly List<StellaBanner> Banners=new List<StellaBanner>();
    readonly Dictionary<string,StellaItem> itemByJp=new Dictionary<string,StellaItem>(StringComparer.Ordinal);
    readonly Dictionary<string,StellaItem> itemByCompact=new Dictionary<string,StellaItem>(StringComparer.Ordinal);
    readonly Dictionary<string,StellaItem> itemByFold=new Dictionary<string,StellaItem>(StringComparer.Ordinal);
    readonly Dictionary<string,StellaItem> itemById=new Dictionary<string,StellaItem>(StringComparer.Ordinal);
    readonly Dictionary<string,StellaStorage> storageById=new Dictionary<string,StellaStorage>(StringComparer.Ordinal);
    readonly Dictionary<string,string> bannerCnByJp=new Dictionary<string,string>(StringComparer.Ordinal);
    readonly Dictionary<string,string> bannerCnByCompact=new Dictionary<string,string>(StringComparer.Ordinal);
    readonly Dictionary<string,string> bannerCnByFold=new Dictionary<string,string>(StringComparer.Ordinal);
    readonly Dictionary<string,string> bannerEnByJp=new Dictionary<string,string>(StringComparer.Ordinal);
    readonly Dictionary<string,string> bannerEnByCompact=new Dictionary<string,string>(StringComparer.Ordinal);
    readonly Dictionary<string,string> bannerEnByFold=new Dictionary<string,string>(StringComparer.Ordinal);

    static void IndexUniqueItem(Dictionary<string,StellaItem> map,string key,StellaItem item){
        if(String.IsNullOrEmpty(key))return;
        StellaItem existing;
        if(!map.TryGetValue(key,out existing))map[key]=item;
        else if(existing!=null && existing!=item)map[key]=null;
    }

    static void IndexUniqueBanner(Dictionary<string,string> map,string key,string value){
        if(String.IsNullOrEmpty(key) || String.IsNullOrWhiteSpace(value))return;
        string existing;
        if(!map.TryGetValue(key,out existing))map[key]=value;
        else if(existing!=null && !String.Equals(existing,value,StringComparison.Ordinal))map[key]=null;
    }

    public static readonly StellaStorage[] DefaultStorages=new[]{
        new StellaStorage{id="1",jp="巡遊者ピックアップガチャ",cn="旅人限时招募",en="Limited Trekker Banner",pity=160},
        new StellaStorage{id="3",jp="ロスレコピックアップガチャ",cn="秘纹限时招募",en="Limited Disc Banner",pity=120},
        new StellaStorage{id="2",jp="常設巡遊者ガチャ",cn="旅人常驻招募",en="Permanent Trekker Banner",pity=160},
        new StellaStorage{id="4",jp="常設ロスレコガチャ",cn="秘纹常驻招募",en="Permanent Disc Banner",pity=120},
        new StellaStorage{id="5",jp="スタートダッシュ採用",cn="幸运启封",en="Opening Act",pity=30},
        new StellaStorage{id="6",jp="周年限定おまけ付ガチャ",cn="周年特选招募",en="Anniversary Exclusive Recruitment",pity=160}
    };

    public static readonly StellaStorage[] AzuproDefaultStorages=new[]{
        new StellaStorage{id="1",jp="星弦の観測",cn="弦定观测",en="Limited Character Observation",pity=90},
        new StellaStorage{id="2",jp="絆心の観測",cn="羁点观测",en="Limited Anima Observation",pity=80},
        new StellaStorage{id="8",jp="始源の観測",cn="始源观测",en="Beginner Observation",pity=30},
        new StellaStorage{id="9",jp="恒常観測",cn="恒常观测",en="Standard Character Observation",pity=90},
        new StellaStorage{id="10",jp="恒序観測",cn="恒序观测",en="Standard Anima Observation",pity=80}
    };

    public static StellaCatalog Load(string path,StellaStorage[] fallbackStorages=null){
        var catalog=new StellaCatalog();
        try{
            var data=File.Exists(path)?Store.Read<StellaCatalogData>(path):null;
            if(data!=null){
                if(data.items!=null){
                    foreach(var item in data.items){
                        if(item==null || String.IsNullOrWhiteSpace(item.jp))continue;
                        item.jp=item.jp.Trim();
                        if(item.cn!=null)item.cn=item.cn.Trim();
                        if(item.en!=null)item.en=item.en.Trim();
                        if(item.icon!=null)item.icon=item.icon.Trim();
                        catalog.Items.Add(item);
                        if(!catalog.itemByJp.ContainsKey(item.jp))catalog.itemByJp[item.jp]=item;
                        IndexUniqueItem(catalog.itemByCompact,Compact(item.jp),item);
                        IndexUniqueItem(catalog.itemByFold,Fold(item.jp),item);
                        if(!String.IsNullOrWhiteSpace(item.id) && !catalog.itemById.ContainsKey(item.id))catalog.itemById[item.id]=item;
                    }
                }
                if(data.storages!=null){
                    foreach(var s in data.storages){
                        if(s==null || String.IsNullOrWhiteSpace(s.id) || String.IsNullOrWhiteSpace(s.jp))continue;
                        s.jp=s.jp.Trim();
                        if(s.cn!=null)s.cn=s.cn.Trim();
                        if(s.en!=null)s.en=s.en.Trim();
                        catalog.Storages.Add(s);
                        if(!catalog.storageById.ContainsKey(s.id))catalog.storageById[s.id]=s;
                    }
                }
                if(data.banners!=null){
                    foreach(var b in data.banners){
                        if(b==null || String.IsNullOrWhiteSpace(b.jp))continue;
                        b.jp=b.jp.Trim();
                        if(b.cn!=null)b.cn=b.cn.Trim();
                        if(b.en!=null)b.en=b.en.Trim();
                        catalog.Banners.Add(b);
                        string compact=Compact(b.jp),folded=Fold(b.jp);
                        if(!String.IsNullOrWhiteSpace(b.cn)){
                            if(!catalog.bannerCnByJp.ContainsKey(b.jp))catalog.bannerCnByJp[b.jp]=b.cn;
                            IndexUniqueBanner(catalog.bannerCnByCompact,compact,b.cn);
                            IndexUniqueBanner(catalog.bannerCnByFold,folded,b.cn);
                        }
                        if(!String.IsNullOrWhiteSpace(b.en)){
                            if(!catalog.bannerEnByJp.ContainsKey(b.jp))catalog.bannerEnByJp[b.jp]=b.en;
                            IndexUniqueBanner(catalog.bannerEnByCompact,compact,b.en);
                            IndexUniqueBanner(catalog.bannerEnByFold,folded,b.en);
                        }
                    }
                }
            }
        }catch(Exception){}
        if(catalog.Storages.Count==0){
            foreach(var s in (fallbackStorages??DefaultStorages)){
                catalog.Storages.Add(s);
                catalog.storageById[s.id]=s;
            }
        }
        return catalog;
    }

    public StellaItem FindItemById(string id){
        StellaItem item;
        return !String.IsNullOrWhiteSpace(id) && itemById.TryGetValue(id,out item)?item:null;
    }

    public StellaStorage FindStorage(string id){
        StellaStorage s;
        return !String.IsNullOrWhiteSpace(id) && storageById.TryGetValue(id,out s)?s:null;
    }

    public StellaItem FindItem(string id,string jp){
        StellaItem item=FindItemById(id);
        if(item==null && !String.IsNullOrWhiteSpace(jp)){
            string key=jp.Trim();
            if(!itemByJp.TryGetValue(key,out item) || item==null){
                string compact=Compact(key);
                if(compact.Length>0)itemByCompact.TryGetValue(compact,out item);
            }
            if(item==null){
                string folded=Fold(key);
                if(folded.Length>0)itemByFold.TryGetValue(folded,out item);
            }
        }
        return item;
    }

    public string ResolveId(string id,string jp){
        var item=FindItem(id,jp);
        if(item!=null && !String.IsNullOrWhiteSpace(item.id))return item.id;
        return !String.IsNullOrWhiteSpace(id)?id.Trim():null;
    }

    public string DisplayItem(string jp,string id,bool translated,bool? useEnglish=null){
        StellaItem item=FindItem(id,jp);
        if(translated && item!=null){
            string target=(useEnglish??L.IsEn)?item.en:item.cn;
            if(!String.IsNullOrWhiteSpace(target))return target;
        }
        return item!=null?item.jp:(jp??"");
    }

    public string ResolveIcon(string id,string jp){
        StellaItem item=FindItem(id,jp);
        return item!=null && !String.IsNullOrWhiteSpace(item.icon)?item.icon:null;
    }

    public string DisplayBanner(string jp,bool translated,bool? useEnglish=null){
        if(String.IsNullOrWhiteSpace(jp))return "";
        string key=jp.Trim(),val;
        if(translated){
            bool en=useEnglish??L.IsEn;
            var byJp=en?bannerEnByJp:bannerCnByJp;
            var byCompact=en?bannerEnByCompact:bannerCnByCompact;
            var byFold=en?bannerEnByFold:bannerCnByFold;
            if(byJp.TryGetValue(key,out val) && !String.IsNullOrWhiteSpace(val))return val;
            string compact=Compact(key);
            if(compact.Length>0 && byCompact.TryGetValue(compact,out val) && !String.IsNullOrWhiteSpace(val))return val;
            string folded=Fold(key);
            if(folded.Length>0 && byFold.TryGetValue(folded,out val) && !String.IsNullOrWhiteSpace(val))return val;
        }
        return key;
    }

    public string DisplayStorage(string id,bool translated,bool? useEnglish=null){
        var s=FindStorage(id);
        if(s==null)return id??"";
        if(translated){
            string target=(useEnglish??L.IsEn)?s.en:s.cn;
            if(!String.IsNullOrWhiteSpace(target))return target;
        }
        return s.jp;
    }

    // Fold width, kana voicing/size, and decorative punctuation for resilient Japanese OCR alignment.
    public static string Fold(string raw){
        if(String.IsNullOrEmpty(raw))return "";
        string s=raw.Normalize(NormalizationForm.FormKD);
        var sb=new StringBuilder(s.Length);
        foreach(char ch in s){
            // Strip combining dakuten/handakuten marks (U+3099, U+309A) and non-spacing marks.
            if(ch=='\u3099' || ch=='\u309A')continue;
            if(Char.IsWhiteSpace(ch) || Char.IsControl(ch))continue;
            if("・·.,、。!！?？★☆♥♡~～「」『』()（）[]【】'\"′`ー―−‐-_:：/／".IndexOf(ch)>=0)continue;
            char c=SmallKanaToLarge(ch);
            // Fold hiragana to katakana so occasional kana script confusion still aligns.
            if(c>='\u3041' && c<='\u3096')c=(char)(c+0x60);
            sb.Append(Char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    static char SmallKanaToLarge(char c){
        switch(c){
            case 'ぁ':return 'あ'; case 'ぃ':return 'い'; case 'ぅ':return 'う'; case 'ぇ':return 'え'; case 'ぉ':return 'お';
            case 'っ':return 'つ'; case 'ゃ':return 'や'; case 'ゅ':return 'ゆ'; case 'ょ':return 'よ'; case 'ゎ':return 'わ';
            case 'ァ':return 'ア'; case 'ィ':return 'イ'; case 'ゥ':return 'ウ'; case 'ェ':return 'エ'; case 'ォ':return 'オ';
            case 'ッ':return 'ツ'; case 'ャ':return 'ヤ'; case 'ュ':return 'ユ'; case 'ョ':return 'ヨ'; case 'ヮ':return 'ワ';
            case 'ヶ':return 'ケ'; case 'ヵ':return 'カ';
            default:return c;
        }
    }

    public static string Compact(string raw){
        if(String.IsNullOrEmpty(raw))return "";
        string s=raw.Normalize(NormalizationForm.FormKC);
        var sb=new StringBuilder(s.Length);
        foreach(char ch in s){
            if(!Char.IsWhiteSpace(ch) && !Char.IsControl(ch))sb.Append(ch);
        }
        return sb.ToString();
    }

    public static int EditDistance(string a,string b){
        if(a==b)return 0;
        if(a.Length==0)return b.Length;
        if(b.Length==0)return a.Length;
        var prev=new int[b.Length+1];
        var curr=new int[b.Length+1];
        for(int j=0;j<=b.Length;j++)prev[j]=j;
        for(int i=1;i<=a.Length;i++){
            curr[0]=i;
            for(int j=1;j<=b.Length;j++){
                int cost=a[i-1]==b[j-1]?0:1;
                curr[j]=Math.Min(Math.Min(curr[j-1]+1,prev[j]+1),prev[j-1]+cost);
            }
            var t=prev;prev=curr;curr=t;
        }
        return prev[b.Length];
    }

    public StellaItem MatchItem(string rawOcr,string typeHint,int visualStars){
        string clean=Compact(rawOcr);
        if(clean.Length==0 || Items.Count==0)return null;
        StellaItem exact;
        if(itemByJp.TryGetValue(clean,out exact))return exact;
        string folded=Fold(clean);
        if(folded.Length==0)return null;

        // First try strict subset matching visual stars & type hint, then relaxed subsets.
        var tiers=new List<List<StellaItem>>();
        if(visualStars>=3 && visualStars<=5 && !String.IsNullOrEmpty(typeHint))
            tiers.Add(Items.Where(i=>i.stars==visualStars && i.type==typeHint).ToList());
        if(visualStars>=3 && visualStars<=5)
            tiers.Add(Items.Where(i=>i.stars==visualStars).ToList());
        if(!String.IsNullOrEmpty(typeHint))
            tiers.Add(Items.Where(i=>i.type==typeHint).ToList());
        tiers.Add(Items);

        foreach(var pool in tiers){
            if(pool.Count==0)continue;
            // Exact folded match inside this tier.
            var exactFolded=pool.Where(i=>Fold(i.jp)==folded).ToList();
            if(exactFolded.Count==1)return exactFolded[0];
            if(exactFolded.Count>1)return exactFolded.OrderBy(i=>EditDistance(clean,Compact(i.jp))).First();
        }

        // Fuzzy Levenshtein alignment: prioritize visual (stars + type) constrained pool first.
        foreach(var pool in tiers){
            if(pool.Count==0)continue;
            bool constrained=pool!=Items;
            StellaItem best=null;
            int bestDist=int.MaxValue,secondDist=int.MaxValue;
            foreach(var item in pool){
                string target=Fold(item.jp);
                if(target.Length==0)continue;
                int dist=EditDistance(folded,target);
                if(dist<bestDist){secondDist=bestDist;bestDist=dist;best=item;}
                else if(dist<secondDist){secondDist=dist;}
            }
            if(best==null)continue;
            int maxLen=Math.Max(folded.Length,Fold(best.jp).Length);
            if(maxLen<=1)continue;
            if(maxLen==2){
                // Accept 1-char OCR stroke confusion (e.g. 長開 -> 長閑) when unique inside the visual tier.
                if(bestDist==1 && constrained && secondDist>=2)return best;
                continue;
            }
            if(maxLen==3){
                if(bestDist<=1 && (secondDist>bestDist || constrained))return best;
                continue;
            }
            int limit=Math.Max(1,maxLen/3);
            if(bestDist<=limit && (secondDist>bestDist || bestDist*2<maxLen))return best;
        }
        return null;
    }

    public StellaStorage MatchStorage(string rawOcr){
        string clean=Compact(rawOcr);
        if(clean.Length==0)return null;
        foreach(var s in Storages)if(Compact(s.jp)==clean)return s;
        string folded=Fold(clean);
        if(folded.Length==0)return null;
        foreach(var s in Storages)if(Fold(s.jp)==folded)return s;
        // Keyword disambiguation for partial OCR of the 6 official JP pool names.
        if(folded.Contains("ヒツクアツフ") || folded.Contains("ヒツク")){
            if(folded.Contains("ロスレコ"))return FindStorage("3");
            if(folded.Contains("巡遊者") || folded.Contains("巡"))return FindStorage("1");
        }
        if(folded.Contains("常設")){
            if(folded.Contains("ロスレコ"))return FindStorage("4");
            if(folded.Contains("巡遊者") || folded.Contains("巡"))return FindStorage("2");
        }
        if(folded.Contains("スタート") || folded.Contains("タツシユ"))return FindStorage("5");
        if(folded.Contains("周年"))return FindStorage("6");

        // Azur Promilia sidebar pool names and gacha_type aliases (prefer exact 常/序 before fuzzy).
        if(folded.Contains("星弦"))return FindStorage("1");
        if(folded.Contains("絆心"))return FindStorage("2");
        if(folded.Contains("始源") || folded.Contains("初心者"))return FindStorage("8");
        if(folded.Contains("常設キヤラクタ") || folded.Contains("恒常"))return FindStorage("9");
        if(folded.Contains("常設アニマ") || folded.Contains("恒序"))return FindStorage("10");

        StellaStorage best=null;
        int bestDist=int.MaxValue;
        foreach(var s in Storages){
            int d=EditDistance(folded,Fold(s.jp));
            if(d<bestDist){bestDist=d;best=s;}
        }
        return best!=null && bestDist<=Math.Max(2,Fold(best.jp).Length/3)?best:null;
    }

    public StellaBanner FindBanner(string jp){
        if(String.IsNullOrWhiteSpace(jp))return null;
        string clean=Compact(jp),folded=Fold(clean);
        foreach(var b in Banners)if(Compact(b.jp)==clean || Fold(b.jp)==folded)return b;
        return null;
    }

    public string MatchBanner(string rawOcr,string storageId){
        string clean=Compact(rawOcr);
        if(clean.Length==0)return "";
        string folded=Fold(clean);
        if(folded.Length==0)return clean;
        var scoped=String.IsNullOrEmpty(storageId)?Banners:Banners.Where(b=>b.storage==storageId).ToList();
        foreach(var pool in new[]{scoped,Banners}){
            if(pool.Count==0)continue;
            foreach(var b in pool)if(Compact(b.jp)==clean || Fold(b.jp)==folded)return b.jp;
            StellaBanner best=null;
            int bestDist=int.MaxValue,secondDist=int.MaxValue;
            foreach(var b in pool){
                int d=EditDistance(folded,Fold(b.jp));
                if(d<bestDist){secondDist=bestDist;bestDist=d;best=b;}
                else if(d<secondDist){secondDist=d;}
            }
            if(best!=null){
                int maxLen=Math.Max(folded.Length,Fold(best.jp).Length);
                int limit=Math.Max(1,maxLen/3);
                if(maxLen>=3 && bestDist<=limit)return best.jp;
            }
        }
        return clean;
    }
 }

 internal sealed class StellaCatalogUpdate {
    const string Source="https://raw.githubusercontent.com/Hiro420/StellaSoraData/main/";
    internal static HttpClient CreateClient(){
        OperatorUpdate.EnsureTls();
        var c=new HttpClient(new HttpClientHandler{
            UseCookies=false,AllowAutoRedirect=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        }){Timeout=TimeSpan.FromSeconds(45),MaxResponseContentBufferSize=32*1024*1024};
        c.DefaultRequestHeaders.UserAgent.ParseAdd(SelfUpdater.UserAgent);
        return c;
    }

    static readonly HttpClient client=CreateClient();

    [DataContract] sealed class RawChar {
        [DataMember] public string Name;
        [DataMember] public int Grade;
    }
    [DataContract] sealed class RawDisc {
        [DataMember] public int Id;
    }
    [DataContract] sealed class RawItem {
        [DataMember] public string Title;
        [DataMember] public int Rarity;
    }
    [DataContract] sealed class RawStorage {
        [DataMember] public string Name;
    }
    [DataContract] sealed class RawGacha {
        [DataMember] public string Name;
        [DataMember] public int StorageId;
    }

    readonly Func<string,Task<byte[]>> fetch;
    readonly string path;
    public string FilePath {get{return path;}}

    public StellaCatalogUpdate(string file,Func<string,Task<byte[]>> download=null){
        path=file;
        fetch=download??client.GetByteArrayAsync;
    }

    internal static T Parse<T>(byte[] bytes){
        var settings=new DataContractJsonSerializerSettings{UseSimpleDictionaryFormat=true};
        using(var stream=new MemoryStream(bytes,false))
            return (T)new DataContractJsonSerializer(typeof(T),settings).ReadObject(stream);
    }

    async Task<T> LoadJson<T>(string rel){
        return Parse<T>(await fetch(Source+rel).ConfigureAwait(false));
    }

    static int NumericKey(string k){
        int n;return Int32.TryParse(k,out n)?n:int.MaxValue;
    }

    internal static string Format(StellaCatalogData data){
        var j=new JavaScriptSerializer();
        var sb=new StringBuilder();
        sb.Append("{\n  \"items\": [\n");
        for(int i=0;i<data.items.Length;i++){
            var it=data.items[i];
            sb.Append("    {\"id\":").Append(j.Serialize(it.id))
              .Append(",\"type\":").Append(j.Serialize(it.type))
              .Append(",\"stars\":").Append(it.stars)
              .Append(",\"jp\":").Append(j.Serialize(it.jp))
              .Append(",\"cn\":").Append(j.Serialize(it.cn));
            if(!String.IsNullOrWhiteSpace(it.en))sb.Append(",\"en\":").Append(j.Serialize(it.en));
            if(!String.IsNullOrWhiteSpace(it.icon))sb.Append(",\"icon\":").Append(j.Serialize(it.icon));
            sb.Append(i+1<data.items.Length?"},\n":"}\n");
        }
        sb.Append("  ],\n  \"storages\": [\n");
        for(int i=0;i<data.storages.Length;i++){
            var s=data.storages[i];
            sb.Append("    {\"id\":").Append(j.Serialize(s.id))
              .Append(",\"jp\":").Append(j.Serialize(s.jp))
              .Append(",\"cn\":").Append(j.Serialize(s.cn));
            if(!String.IsNullOrWhiteSpace(s.en))sb.Append(",\"en\":").Append(j.Serialize(s.en));
            sb.Append(",\"pity\":").Append(s.pity)
              .Append(i+1<data.storages.Length?"},\n":"}\n");
        }
        sb.Append("  ],\n  \"banners\": [\n");
        for(int i=0;i<data.banners.Length;i++){
            var b=data.banners[i];
            sb.Append("    {\"jp\":").Append(j.Serialize(b.jp))
              .Append(",\"cn\":").Append(j.Serialize(b.cn));
            if(!String.IsNullOrWhiteSpace(b.en))sb.Append(",\"en\":").Append(j.Serialize(b.en));
            sb.Append(",\"storage\":").Append(j.Serialize(b.storage))
              .Append(i+1<data.banners.Length?"},\n":"}\n");
        }
        sb.Append("  ]\n}\n");
        return sb.ToString();
    }

    public async Task<string> Run(){
        var charsTask=LoadJson<Dictionary<string,RawChar>>("JP/bin/Character.json");
        var cJpTask=LoadJson<Dictionary<string,string>>("JP/language/ja_JP/Character.json");
        var cCnTask=LoadJson<Dictionary<string,string>>("JP/language/zh_CN/Character.json");
        var cEnTask=LoadJson<Dictionary<string,string>>("EN/language/en_US/Character.json");
        var discsTask=LoadJson<Dictionary<string,RawDisc>>("JP/bin/Disc.json");
        var itemsTask=LoadJson<Dictionary<string,RawItem>>("JP/bin/Item.json");
        var iJpTask=LoadJson<Dictionary<string,string>>("JP/language/ja_JP/Item.json");
        var iCnTask=LoadJson<Dictionary<string,string>>("JP/language/zh_CN/Item.json");
        var iEnTask=LoadJson<Dictionary<string,string>>("EN/language/en_US/Item.json");
        var gsTask=LoadJson<Dictionary<string,RawStorage>>("JP/bin/GachaStorage.json");
        var gsJpTask=LoadJson<Dictionary<string,string>>("JP/language/ja_JP/GachaStorage.json");
        var gsCnTask=LoadJson<Dictionary<string,string>>("JP/language/zh_CN/GachaStorage.json");
        var gsEnTask=LoadJson<Dictionary<string,string>>("EN/language/en_US/GachaStorage.json");
        var gTask=LoadJson<Dictionary<string,RawGacha>>("JP/bin/Gacha.json");
        var gJpTask=LoadJson<Dictionary<string,string>>("JP/language/ja_JP/Gacha.json");
        var gCnTask=LoadJson<Dictionary<string,string>>("JP/language/zh_CN/Gacha.json");
        var gEnTask=LoadJson<Dictionary<string,string>>("EN/language/en_US/Gacha.json");
        await Task.WhenAll(charsTask,cJpTask,cCnTask,cEnTask,discsTask,itemsTask,iJpTask,iCnTask,iEnTask,
                           gsTask,gsJpTask,gsCnTask,gsEnTask,gTask,gJpTask,gCnTask,gEnTask).ConfigureAwait(false);

        var chars=charsTask.Result;var cJp=cJpTask.Result;var cCn=cCnTask.Result;var cEn=cEnTask.Result;
        var discs=discsTask.Result;var items=itemsTask.Result;var iJp=iJpTask.Result;var iCn=iCnTask.Result;var iEn=iEnTask.Result;
        var gs=gsTask.Result;var gsJp=gsJpTask.Result;var gsCn=gsCnTask.Result;var gsEn=gsEnTask.Result;
        var gachas=gTask.Result;var gJp=gJpTask.Result;var gCn=gCnTask.Result;var gEn=gEnTask.Result;
        if(chars==null || discs==null || items==null || gs==null || gachas==null)throw new InvalidDataException();

        var itemList=new List<StellaItem>();
        int charCount=0,discCount=0;
        foreach(var pair in chars.OrderBy(p=>NumericKey(p.Key))){
            if(pair.Value==null || String.IsNullOrEmpty(pair.Value.Name))continue;
            int stars=6-pair.Value.Grade;
            string jp,cn,en=null;
            if(!cJp.TryGetValue(pair.Value.Name,out jp) || String.IsNullOrWhiteSpace(jp) || stars<3 || stars>5)continue;
            cCn.TryGetValue(pair.Value.Name,out cn);
            if(cEn!=null)cEn.TryGetValue(pair.Value.Name,out en);
            itemList.Add(new StellaItem{id="c"+pair.Key,type="character",stars=stars,jp=jp.Trim(),cn=String.IsNullOrWhiteSpace(cn)?null:cn.Trim(),en=String.IsNullOrWhiteSpace(en)?null:en.Trim()});
            charCount++;
        }
        foreach(var pair in discs.OrderBy(p=>NumericKey(p.Key))){
            RawItem raw;
            if(!items.TryGetValue(pair.Key,out raw) || raw==null || String.IsNullOrEmpty(raw.Title))continue;
            int stars=6-raw.Rarity;
            string jp,cn,en=null;
            if(!iJp.TryGetValue(raw.Title,out jp) || String.IsNullOrWhiteSpace(jp) || stars<3 || stars>5)continue;
            iCn.TryGetValue(raw.Title,out cn);
            if(iEn!=null)iEn.TryGetValue(raw.Title,out en);
            itemList.Add(new StellaItem{id="d"+pair.Key,type="disc",stars=stars,jp=jp.Trim(),cn=String.IsNullOrWhiteSpace(cn)?null:cn.Trim(),en=String.IsNullOrWhiteSpace(en)?null:en.Trim()});
            discCount++;
        }
        var pityMap=new Dictionary<string,int>{{"1",160},{"2",160},{"3",120},{"4",120},{"5",30},{"6",160}};
        var orderMap=new Dictionary<string,int>{{"1",0},{"3",1},{"2",2},{"4",3},{"5",4},{"6",5}};
        var storageList=new List<StellaStorage>();
        foreach(var pair in gs.OrderBy(p=>{int o;return orderMap.TryGetValue(p.Key,out o)?o:99;})){
            if(pair.Value==null || String.IsNullOrEmpty(pair.Value.Name))continue;
            string jp,cn,en=null;
            if(!gsJp.TryGetValue(pair.Value.Name,out jp) || String.IsNullOrWhiteSpace(jp))continue;
            gsCn.TryGetValue(pair.Value.Name,out cn);
            if(gsEn!=null)gsEn.TryGetValue(pair.Value.Name,out en);
            int pity;if(!pityMap.TryGetValue(pair.Key,out pity))pity=160;
            storageList.Add(new StellaStorage{id=pair.Key,jp=jp.Trim(),cn=String.IsNullOrWhiteSpace(cn)?null:cn.Trim(),en=String.IsNullOrWhiteSpace(en)?null:en.Trim(),pity=pity});
        }
        var bannerList=new List<StellaBanner>();
        var seenBanner=new HashSet<string>(StringComparer.Ordinal);
        foreach(var pair in gachas.OrderBy(p=>NumericKey(p.Key))){
            if(pair.Value==null || String.IsNullOrEmpty(pair.Value.Name))continue;
            string jp,cn,en=null;
            if(!gJp.TryGetValue(pair.Value.Name,out jp) || String.IsNullOrWhiteSpace(jp))continue;
            gCn.TryGetValue(pair.Value.Name,out cn);
            if(gEn!=null)gEn.TryGetValue(pair.Value.Name,out en);
            string sid=pair.Value.StorageId.ToString();
            string key=sid+"|"+jp.Trim();
            if(!seenBanner.Add(key))continue;
            bannerList.Add(new StellaBanner{jp=jp.Trim(),cn=String.IsNullOrWhiteSpace(cn)?null:cn.Trim(),en=String.IsNullOrWhiteSpace(en)?null:en.Trim(),storage=sid});
        }
        if(charCount<40 || discCount<100 || storageList.Count<4 || bannerList.Count<10)
            throw new InvalidDataException("Incomplete Stella Sora catalog");

        var updated=new StellaCatalogData{
            items=itemList.ToArray(),
            storages=storageList.ToArray(),
            banners=bannerList.ToArray()
        };
        string serialized=Format(updated);
        string before=File.Exists(path)?File.ReadAllText(path,Encoding.UTF8):null;
        bool same=before==serialized;
        if(!same){
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(tmp,serialized,new UTF8Encoding(false));
                if(StellaCatalog.Load(tmp).Items.Count<140)throw new InvalidDataException();
                if(before==null)File.Move(tmp,path);
                else File.Replace(tmp,path,path+".bak");
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        return same
            ? L.F("词典已是最新，含 {0} 名巡游者、{1} 张秘纹、{2} 个卡池。","辞書は最新です（巡遊者 {0}、ロスレコ {1}、ガチャ {2}）。","Dictionary is up to date ({0} Trekkers, {1} Discs, {2} banners).",charCount,discCount,bannerList.Count)
            : L.F("词典已更新，含 {0} 名巡游者、{1} 张秘纹、{2} 个卡池。","辞書を更新しました（巡遊者 {0}、ロスレコ {1}、ガチャ {2}）。","Dictionary updated ({0} Trekkers, {1} Discs, {2} banners).",charCount,discCount,bannerList.Count);
    }
 }

 internal sealed class AzuproCatalogUpdate {
    const string Source="https://raw.githubusercontent.com/X-Zero-L/AzurPromiliaData/main/";
    const string PortraitCatalogUrl="https://raw.githubusercontent.com/MaratangNearl/azupro_gacha_simulator/main/public/catalog.js";
    const string PortraitNamesUrl="https://raw.githubusercontent.com/MaratangNearl/azupro_gacha_simulator/main/public/locales/names.js";
    static readonly Regex SafeIconFile=new Regex(@"^[a-z0-9-]+\.(webp|png|jpg)$",RegexOptions.Compiled);
    static readonly Regex CharDefRx=new Regex(@"character\(\s*'([a-z0-9-]+)'\s*,\s*\d+(?:\s*,\s*'([a-z0-9]+)')?\s*\)",RegexOptions.Compiled);
    static readonly Regex ExplicitImgRx=new Regex(@"id\s*:\s*'([a-z0-9-]+)'[^\{\}]{0,160}?image\s*:\s*'/(?:[a-z0-9_-]+/)*([a-z0-9-]+\.(?:webp|png|jpg))'",RegexOptions.Compiled);
    static readonly Regex NameEntryRx=new Regex(@"(?:'([a-z0-9-]+)'|\b([a-z][a-z0-9-]*))\s*:\s*\{([^\{\}]+)\}",RegexOptions.Compiled);
    static readonly Regex JaNameRx=new Regex(@"\bja\s*:\s*'((?:\\.|[^'\\])*)'",RegexOptions.Compiled);
    static readonly Regex CnNameRx=new Regex(@"'zh-Hans'\s*:\s*'((?:\\.|[^'\\])*)'",RegexOptions.Compiled);
    static readonly Regex EnNameRx=new Regex(@"\ben\s*:\s*'((?:\\.|[^'\\])*)'",RegexOptions.Compiled);
    static readonly HttpClient client=StellaCatalogUpdate.CreateClient();

    [DataContract] sealed class TableRow {
        [DataMember] public int id;
        [DataMember] public int rarity;
        [DataMember] public string name;
        [DataMember] public int gachaId;
        [DataMember] public int gachaType;
        [DataMember] public string gachaName;
    }
    [DataContract] sealed class TableData {
        [DataMember] public TableRow[] rows;
        [DataMember] public Dictionary<string,Dictionary<string,string>> texts;
    }

    readonly Func<string,Task<byte[]>> fetch;
    readonly string path;
    public string FilePath {get{return path;}}

    public AzuproCatalogUpdate(string file,Func<string,Task<byte[]>> download=null){
        path=file;
        fetch=download??client.GetByteArrayAsync;
    }

    async Task<TableData> LoadTable(string rel){
        return StellaCatalogUpdate.Parse<TableData>(await fetch(Source+rel).ConfigureAwait(false));
    }

    static string Lookup(TableData t,string key){
        if(t==null || t.texts==null || String.IsNullOrEmpty(key))return null;
        foreach(var lang in t.texts.Values){
            string val;
            if(lang!=null && lang.TryGetValue(key,out val) && !String.IsNullOrWhiteSpace(val))return val.Trim();
        }
        return null;
    }

    internal static Dictionary<string,string> ParsePortraitIndex(string catalogJs,string namesJs){
        var index=new Dictionary<string,string>(StringComparer.Ordinal);
        if(String.IsNullOrEmpty(catalogJs) || String.IsNullOrEmpty(namesJs))return index;
        var slugToFile=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(Match m in CharDefRx.Matches(catalogJs)){
            string slug=m.Groups[1].Value;
            string ext=m.Groups[2].Success && !String.IsNullOrEmpty(m.Groups[2].Value)?m.Groups[2].Value:"webp";
            string file=slug+"."+ext;
            if(SafeIconFile.IsMatch(file) && !slugToFile.ContainsKey(slug))slugToFile[slug]=file;
        }
        foreach(Match m in ExplicitImgRx.Matches(catalogJs)){
            string slug=m.Groups[1].Value;
            string file=m.Groups[2].Value;
            if(SafeIconFile.IsMatch(file) && !slugToFile.ContainsKey(slug))slugToFile[slug]=file;
        }
        foreach(Match m in NameEntryRx.Matches(namesJs)){
            string slug=m.Groups[1].Success?m.Groups[1].Value:m.Groups[2].Value;
            string file;
            if(!slugToFile.TryGetValue(slug,out file))continue;
            string body=m.Groups[3].Value;
            var jaM=JaNameRx.Match(body);
            if(jaM.Success && !String.IsNullOrWhiteSpace(jaM.Groups[1].Value)){
                string k="jp:"+jaM.Groups[1].Value.Trim().Normalize(NormalizationForm.FormKC);
                if(!index.ContainsKey(k))index[k]=file;
            }
            var cnM=CnNameRx.Match(body);
            if(cnM.Success && !String.IsNullOrWhiteSpace(cnM.Groups[1].Value)){
                string k="cn:"+cnM.Groups[1].Value.Trim();
                if(!index.ContainsKey(k))index[k]=file;
            }
        }
        return index;
    }

    static string UnescapeJsSingleQuoted(string raw){
        return raw==null?null:raw.Replace("\\'","'").Replace("\\\\","\\").Trim();
    }

    internal static Dictionary<string,string> ParseEnglishNameIndex(string namesJs){
        var index=new Dictionary<string,string>(StringComparer.Ordinal);
        if(String.IsNullOrEmpty(namesJs))return index;
        foreach(Match m in NameEntryRx.Matches(namesJs)){
            string body=m.Groups[3].Value;
            var enM=EnNameRx.Match(body);
            if(!enM.Success)continue;
            string en=UnescapeJsSingleQuoted(enM.Groups[1].Value);
            if(String.IsNullOrWhiteSpace(en))continue;
            var jaM=JaNameRx.Match(body);
            if(jaM.Success){
                string ja=UnescapeJsSingleQuoted(jaM.Groups[1].Value);
                if(!String.IsNullOrWhiteSpace(ja)){
                    string k="jp:"+ja.Normalize(NormalizationForm.FormKC);
                    if(!index.ContainsKey(k))index[k]=en;
                }
            }
            var cnM=CnNameRx.Match(body);
            if(cnM.Success){
                string cn=UnescapeJsSingleQuoted(cnM.Groups[1].Value);
                if(!String.IsNullOrWhiteSpace(cn)){
                    string k="cn:"+cn;
                    if(!index.ContainsKey(k))index[k]=en;
                }
            }
        }
        return index;
    }

    sealed class CommunityMetadata {
        public Dictionary<string,string> portraits=new Dictionary<string,string>(StringComparer.Ordinal);
        public Dictionary<string,string> englishNames=new Dictionary<string,string>(StringComparer.Ordinal);
    }

    async Task<CommunityMetadata> TryLoadCommunityMetadata(){
        var meta=new CommunityMetadata();
        try{
            var catT=fetch(PortraitCatalogUrl);
            var namesT=fetch(PortraitNamesUrl);
            await Task.WhenAll(catT,namesT).ConfigureAwait(false);
            string catJs=Encoding.UTF8.GetString(catT.Result);
            string namesJs=Encoding.UTF8.GetString(namesT.Result);
            meta.portraits=ParsePortraitIndex(catJs,namesJs);
            meta.englishNames=ParseEnglishNameIndex(namesJs);
        }catch(Exception){}
        return meta;
    }

    static string LookupIcon(Dictionary<string,string> portraitIndex,StellaCatalog existing,string itemId,string jp,string cn){
        string file=null;
        if(portraitIndex!=null && portraitIndex.Count>0){
            if(!String.IsNullOrWhiteSpace(jp))portraitIndex.TryGetValue("jp:"+jp.Trim().Normalize(NormalizationForm.FormKC),out file);
            if(String.IsNullOrEmpty(file) && !String.IsNullOrWhiteSpace(cn))portraitIndex.TryGetValue("cn:"+cn.Trim(),out file);
        }
        if(String.IsNullOrEmpty(file) && existing!=null)file=existing.ResolveIcon(itemId,jp);
        return !String.IsNullOrEmpty(file) && SafeIconFile.IsMatch(file)?file:null;
    }

    static string LookupEnglishName(Dictionary<string,string> enIndex,StellaCatalog existing,string itemId,string jp,string cn){
        string en=null;
        if(enIndex!=null && enIndex.Count>0){
            if(!String.IsNullOrWhiteSpace(jp))enIndex.TryGetValue("jp:"+jp.Trim().Normalize(NormalizationForm.FormKC),out en);
            if(String.IsNullOrWhiteSpace(en) && !String.IsNullOrWhiteSpace(cn))enIndex.TryGetValue("cn:"+cn.Trim(),out en);
        }
        if(String.IsNullOrWhiteSpace(en) && existing!=null){
            var prev=existing.FindItem(itemId,jp);
            if(prev!=null && !String.IsNullOrWhiteSpace(prev.en))en=prev.en;
        }
        return String.IsNullOrWhiteSpace(en)?null:en.Trim();
    }

    public async Task<string> Run(){
        var existing=StellaCatalog.Load(path,StellaCatalog.AzuproDefaultStorages);
        var jpHeroT=LoadTable("JP/tables/hero.json");
        var cnHeroT=LoadTable("CN/tables/hero.json");
        var jpSoulT=LoadTable("JP/tables/soulessence.json");
        var cnSoulT=LoadTable("CN/tables/soulessence.json");
        var jpGachaT=LoadTable("JP/tables/gacha.json");
        var cnGachaT=LoadTable("CN/tables/gacha.json");
        var metaT=TryLoadCommunityMetadata();
        await Task.WhenAll(jpHeroT,cnHeroT,jpSoulT,cnSoulT,jpGachaT,cnGachaT,metaT).ConfigureAwait(false);

        var jpHero=jpHeroT.Result;var cnHero=cnHeroT.Result;
        var jpSoul=jpSoulT.Result;var cnSoul=cnSoulT.Result;
        var jpGacha=jpGachaT.Result;var cnGacha=cnGachaT.Result;
        var meta=metaT.Result;
        var portraitIndex=meta.portraits;
        var enIndex=meta.englishNames;
        if(jpHero==null || jpHero.rows==null || jpSoul==null || jpSoul.rows==null || jpGacha==null || jpGacha.rows==null)
            throw new InvalidDataException("Incomplete Azur Promilia tables");

        var cnHeroMap=new Dictionary<int,string>();
        if(cnHero!=null && cnHero.rows!=null){
            foreach(var r in cnHero.rows){string v=Lookup(cnHero,r.name);if(v!=null)cnHeroMap[r.id]=v;}
        }
        var cnSoulMap=new Dictionary<int,string>();
        if(cnSoul!=null && cnSoul.rows!=null){
            foreach(var r in cnSoul.rows){string v=Lookup(cnSoul,r.name);if(v!=null)cnSoulMap[r.id]=v;}
        }
        var cnGachaMap=new Dictionary<int,string>();
        if(cnGacha!=null && cnGacha.rows!=null){
            foreach(var r in cnGacha.rows){string v=Lookup(cnGacha,r.gachaName);if(v!=null)cnGachaMap[r.gachaId]=v;}
        }

        var itemList=new List<StellaItem>();
        var seenJp=new HashSet<string>(StringComparer.Ordinal);
        int heroCount=0,soulCount=0;
        foreach(var r in jpHero.rows.OrderBy(x=>x.id)){
            string jp=Lookup(jpHero,r.name);
            int stars=r.rarity+1;
            if(String.IsNullOrWhiteSpace(jp) || stars<3 || stars>5 || !seenJp.Add(jp))continue;
            string cn;cnHeroMap.TryGetValue(r.id,out cn);
            string id="h"+r.id;
            string en=LookupEnglishName(enIndex,existing,id,jp,cn);
            string icon=LookupIcon(portraitIndex,existing,id,jp,cn);
            itemList.Add(new StellaItem{id=id,type="character",stars=stars,jp=jp,cn=cn,en=en,icon=icon});
            heroCount++;
        }
        foreach(var r in jpSoul.rows.OrderBy(x=>x.id)){
            string jp=Lookup(jpSoul,r.name);
            int stars=r.rarity+1;
            if(String.IsNullOrWhiteSpace(jp) || stars<3 || stars>5 || !seenJp.Add(jp))continue;
            string cn;cnSoulMap.TryGetValue(r.id,out cn);
            string id="a"+r.id;
            string en=LookupEnglishName(enIndex,existing,id,jp,cn);
            string icon=LookupIcon(portraitIndex,existing,id,jp,cn);
            itemList.Add(new StellaItem{id=id,type="anima",stars=stars,jp=jp,cn=cn,en=en,icon=icon});
            soulCount++;
        }
        var bannerList=new List<StellaBanner>();
        var seenBanner=new HashSet<string>(StringComparer.Ordinal);
        foreach(var r in jpGacha.rows.OrderBy(x=>x.gachaId)){
            string jp=Lookup(jpGacha,r.gachaName);
            if(String.IsNullOrWhiteSpace(jp))continue;
            string sid=r.gachaType.ToString();
            if(!seenBanner.Add(sid+"|"+jp))continue;
            string cn;cnGachaMap.TryGetValue(r.gachaId,out cn);
            var prevBanner=existing.FindBanner(jp);
            string en=prevBanner!=null && !String.IsNullOrWhiteSpace(prevBanner.en)?prevBanner.en.Trim():null;
            bannerList.Add(new StellaBanner{jp=jp,cn=cn,en=en,storage=sid});
        }
        if(heroCount<10 || soulCount<30 || bannerList.Count<4)
            throw new InvalidDataException("Incomplete Azur Promilia catalog");

        var updated=new StellaCatalogData{
            items=itemList.ToArray(),
            storages=StellaCatalog.AzuproDefaultStorages,
            banners=bannerList.ToArray()
        };
        string serialized=StellaCatalogUpdate.Format(updated);
        string before=File.Exists(path)?File.ReadAllText(path,Encoding.UTF8):null;
        bool same=before==serialized;
        if(!same){
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(tmp,serialized,new UTF8Encoding(false));
                if(StellaCatalog.Load(tmp,StellaCatalog.AzuproDefaultStorages).Items.Count<40)throw new InvalidDataException();
                if(before==null)File.Move(tmp,path);
                else File.Replace(tmp,path,path+".bak");
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        return same
            ? L.F("词典已是最新，含 {0} 名角色、{1} 个アニマ、{2} 个卡池。","辞書は最新です（キャラクター {0}、アニマ {1}、ガチャ {2}）。","Dictionary is up to date ({0} Characters, {1} Anima, {2} banners).",heroCount,soulCount,bannerList.Count)
            : L.F("词典已更新，含 {0} 名角色、{1} 个アニマ、{2} 个卡池。","辞書を更新しました（キャラクター {0}、アニマ {1}、ガチャ {2}）。","Dictionary updated ({0} Characters, {1} Anima, {2} banners).",heroCount,soulCount,bannerList.Count);
    }
 }
}
