using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace YostarDesktop {
 public sealed class SunsetRule {
    public string retireAt;
 }

 internal static class GameSunset {
    public const string RemoteUrl="https://raw.githubusercontent.com/AnitsuriW/YostarLauncher/main/config/sunset.json";
    public static string BundledFile {get{return Path.Combine(Store.Root,"config","sunset.json");}}
    public static string CachedFile {get{return Path.Combine(Store.Profile,"sunset.json");}}

    static readonly Regex IsoTime=new Regex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2})?(Z|[+-]\d{2}:\d{2})$",RegexOptions.Compiled);
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=1024*1024};
    static readonly HttpClient Client=CreateClient();

    static HttpClient CreateClient(){
        OperatorUpdate.EnsureTls();
        var c=new HttpClient(new HttpClientHandler{
            UseCookies=false,AllowAutoRedirect=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        }){Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=1024*1024};
        c.DefaultRequestHeaders.UserAgent.ParseAdd("YostarLauncher/1.2.5");
        return c;
    }

    public static bool TryParseTime(string value,out DateTimeOffset time){
        time=DateTimeOffset.MinValue;
        if(String.IsNullOrWhiteSpace(value))return false;
        string s=value.Trim();
        if(!IsoTime.IsMatch(s))return false;
        return DateTimeOffset.TryParse(s,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out time);
    }

    public static Dictionary<string,SunsetRule> ParseRules(string raw){
        if(String.IsNullOrWhiteSpace(raw))return null;
        try{
            var dict=Json.Deserialize<Dictionary<string,SunsetRule>>(raw);
            if(dict==null)return null;
            var clean=new Dictionary<string,SunsetRule>(StringComparer.Ordinal);
            foreach(var kv in dict){
                if(String.IsNullOrWhiteSpace(kv.Key) || kv.Key.Length>64 || kv.Value==null)return null;
                string retire=String.IsNullOrWhiteSpace(kv.Value.retireAt)?null:kv.Value.retireAt.Trim();
                if(retire!=null){
                    DateTimeOffset parsed;
                    if(!TryParseTime(retire,out parsed))return null;
                }
                clean[kv.Key.Trim()]=new SunsetRule{retireAt=retire};
            }
            return clean;
        }catch(Exception){return null;}
    }

    static Dictionary<string,SunsetRule> ReadRulesFile(string path){
        try{
            if(!String.IsNullOrEmpty(path) && File.Exists(path))
                return ParseRules(File.ReadAllText(path,System.Text.Encoding.UTF8));
        }catch(Exception){}
        return null;
    }

    public static Dictionary<string,SunsetRule> LoadMergedRules(string bundledPath,string cachedPath){
        var merged=new Dictionary<string,SunsetRule>(StringComparer.Ordinal);
        var bundled=ReadRulesFile(bundledPath);
        if(bundled!=null){
            foreach(var kv in bundled)merged[kv.Key]=new SunsetRule{retireAt=kv.Value.retireAt};
        }
        var cached=ReadRulesFile(cachedPath);
        if(cached!=null){
            foreach(var kv in cached){
                SunsetRule existing;
                if(kv.Value.retireAt!=null || !merged.TryGetValue(kv.Key,out existing) || existing.retireAt==null)
                    merged[kv.Key]=new SunsetRule{retireAt=kv.Value.retireAt};
            }
        }
        return merged;
    }

    public static bool IsRetired(Settings config,string gameId){
        if(config==null || config.retiredGames==null || String.IsNullOrEmpty(gameId))return false;
        for(int i=0;i<config.retiredGames.Length;i++){
            if(String.Equals(config.retiredGames[i],gameId,StringComparison.Ordinal))return true;
        }
        return false;
    }

    public static bool ApplySchedule(Settings config,Dictionary<string,SunsetRule> rules,DateTimeOffset nowUtc){
        if(config==null || rules==null || rules.Count==0)return false;
        var list=config.retiredGames!=null?config.retiredGames.ToList():new List<string>();
        bool changed=false;
        foreach(var kv in rules){
            if(kv.Value==null || String.IsNullOrEmpty(kv.Value.retireAt))continue;
            DateTimeOffset cutoff;
            if(!TryParseTime(kv.Value.retireAt,out cutoff))continue;
            if(nowUtc>=cutoff && !IsRetired(config,kv.Key) && !list.Contains(kv.Key)){
                list.Add(kv.Key);
                changed=true;
            }
        }
        if(changed)config.retiredGames=list.ToArray();
        return changed;
    }

    public static Game[] FilterActiveGames(Game[] allGames,Settings config){
        if(allGames==null || allGames.Length==0 || config==null)return allGames;
        var active=allGames.Where(g=>g!=null && !IsRetired(config,g.id)).ToArray();
        return active.Length>0?active:allGames;
    }

    static async Task<Tuple<string,DateTimeOffset?>> FetchRemote(string url){
        using(var resp=await Client.GetAsync(url).ConfigureAwait(false)){
            if(!resp.IsSuccessStatusCode)return null;
            string body=await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            return Tuple.Create(body,resp.Headers.Date);
        }
    }

    public static async Task<bool> SyncRemoteAsync(Settings config,string bundledPath,string cachedPath,Func<string,Task<Tuple<string,DateTimeOffset?>>> fetch=null){
        try{
            var loader=fetch??FetchRemote;
            var reply=await loader(RemoteUrl).ConfigureAwait(false);
            if(reply==null || String.IsNullOrWhiteSpace(reply.Item1))return false;
            var remote=ParseRules(reply.Item1);
            if(remote==null)return false;
            string dir=Path.GetDirectoryName(cachedPath);
            if(!String.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
            Store.Save(cachedPath,remote);
            var merged=LoadMergedRules(bundledPath,cachedPath);
            DateTimeOffset nowUtc=reply.Item2.HasValue?reply.Item2.Value.ToUniversalTime():DateTimeOffset.UtcNow;
            return ApplySchedule(config,merged,nowUtc);
        }catch(Exception){return false;}
    }
 }
}
