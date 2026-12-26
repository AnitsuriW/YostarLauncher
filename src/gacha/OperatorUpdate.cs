using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace YostarDesktop {
 internal sealed class OperatorUpdate {
    const string Source="https://raw.githubusercontent.com/";
    const string RevisionUrl=Source+"MusicOnline/AK-Dataknights/main/data/.game-data-sha";
    const string GameData=Source+"ArknightsAssets/ArknightsGamedata/";
    // The bundled 2026-12-11 snapshot already contains this many Japanese names.
    const int JapaneseBaseline=448;
    const int EnglishBaseline=400;
    static readonly HttpClient client;
    static OperatorUpdate(){
        EnsureTls();
        client=new HttpClient(new HttpClientHandler{
            UseCookies=false,AllowAutoRedirect=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        }){Timeout=TimeSpan.FromSeconds(60),MaxResponseContentBufferSize=64*1024*1024};
        client.DefaultRequestHeaders.UserAgent.ParseAdd(SelfUpdater.UserAgent);
    }
    // csc.exe builds without TargetFramework 4.7+ default to SSL 3.0 / TLS 1.0, which GitHub rejects.
    internal static void EnsureTls(){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
    }

    // Avoid materializing skills, attributes and other large nested game data.
    [DataContract] sealed class Character {
        [DataMember] public string name;
        [DataMember] public string profession;
    }
    [DataContract] sealed class Patches {
        [DataMember] public Dictionary<string,Character> patchChars;
    }

    readonly Func<string,Task<byte[]>> fetch;
    readonly string path;
    public string FilePath {get{return path;}}
    string verifiedVersion,verifiedText;
    public OperatorUpdate(string file,Func<string,Task<byte[]>> download=null){
        path=file;
        fetch=download??client.GetByteArrayAsync;
    }

    static T Parse<T>(byte[] bytes){
        var settings=new DataContractJsonSerializerSettings{UseSimpleDictionaryFormat=true};
        using(var stream=new MemoryStream(bytes,false))
            return (T)new DataContractJsonSerializer(typeof(T),settings).ReadObject(stream);
    }

    async Task<Dictionary<string,string>> Names(string version,string server){
        var root=GameData+version+"/"+server+"/gamedata/excel/";
        var entries=Parse<Dictionary<string,Character>>(await fetch(root+"character_table.json").ConfigureAwait(false));
        var patches=Parse<Patches>(await fetch(root+"char_patch_table.json").ConfigureAwait(false));
        if(entries==null || patches==null || patches.patchChars==null || patches.patchChars.Count==0)
            throw new InvalidDataException();
        var names=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var pair in entries.Concat(patches.patchChars)){
            var row=pair.Value;
            if(row==null || String.IsNullOrEmpty(row.profession))throw new InvalidDataException();
            // Same exclusions as Dataknights, including the duplicate temporary Shalem.
            if(row.profession=="TOKEN" || row.profession=="TRAP" || pair.Key=="char_512_aprot")continue;
            if(!Regex.IsMatch(pair.Key,@"^char_[a-zA-Z0-9_]+$") || names.ContainsKey(pair.Key) ||
               String.IsNullOrWhiteSpace(row.name) || row.name.Length>96 || row.name.Any(Char.IsControl))
                throw new InvalidDataException();
            names.Add(pair.Key,row.name.Trim());
        }
        return names;
    }

    static Dictionary<string,OperatorName> Join(Dictionary<string,string> cn,Dictionary<string,string> jp,Dictionary<string,string> en){
        Dictionary<string,string> keys;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("operator-keys.json"))
        using(var reader=new StreamReader(stream,Encoding.UTF8))
            keys=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(reader.ReadToEnd());
        if(keys.Keys.Any(id=>!cn.ContainsKey(id)))throw new InvalidDataException();
        // Preserve legacy slugs. Use a stable game ID for new operators, even when names collide.
        foreach(var id in cn.Keys.Except(keys.Keys).OrderBy(id=>id,StringComparer.Ordinal).ToArray())
            keys.Add(id,id.Substring(5).Replace('_','-'));
        var result=new Dictionary<string,OperatorName>(StringComparer.Ordinal);
        foreach(var pair in keys){
            string japanese,english;
            jp.TryGetValue(pair.Key,out japanese);
            en.TryGetValue(pair.Key,out english);
            if(result.ContainsKey(pair.Value))throw new InvalidDataException();
            result.Add(pair.Value,new OperatorName{cn=cn[pair.Key],jp=japanese,en=english});
        }
        if(result.Values.Count(o=>o.jp!=null)<JapaneseBaseline ||
           result.Values.Count(o=>o.en!=null)<EnglishBaseline)throw new InvalidDataException();
        return result;
    }

    static string Format(Dictionary<string,OperatorName> entries){
        var json=new JavaScriptSerializer();
        var rows=entries.Select(p=>"  "+json.Serialize(p.Key)+": {\n    \"cn\": "+json.Serialize(p.Value.cn)+
            ",\n    \"jp\": "+json.Serialize(p.Value.jp)+
            ",\n    \"en\": "+json.Serialize(p.Value.en)+"\n  }");
        return "{\n"+String.Join(",\n",rows)+"\n}\n";
    }

    string ReadLocal(){return File.Exists(path)?File.ReadAllText(path,Encoding.UTF8):null;}

    public async Task<string> Run(){
        // Both regions must come from the same snapshot, even if upstream updates during the download.
        var version=Encoding.ASCII.GetString(await fetch(RevisionUrl).ConfigureAwait(false)).Trim();
        if(!Regex.IsMatch(version,"^[0-9a-f]{40}$"))throw new InvalidDataException();
        var before=ReadLocal();
        if(verifiedVersion==version && before==verifiedText)
            return L.T("干员名对照表已是最新。","オペレーター対応表は最新です。","Operator table is already up to date.");
        var regions=await Task.WhenAll(Names(version,"cn"),Names(version,"jp"),Names(version,"en")).ConfigureAwait(false);
        var updated=Join(regions[0],regions[1],regions[2]);
        var previous=Store.Read<Dictionary<string,OperatorName>>(path);
        if(previous!=null){
            foreach(var pair in previous){
                OperatorName current;
                if(!updated.TryGetValue(pair.Key,out current) ||
                   (pair.Value!=null && !String.IsNullOrWhiteSpace(pair.Value.jp) && current.jp==null) ||
                   (pair.Value!=null && !String.IsNullOrWhiteSpace(pair.Value.en) && current.en==null))
                    throw new InvalidDataException();
            }
        }
        bool same=previous!=null && previous.Count==updated.Count && previous.All(p=>p.Value!=null &&
            p.Value.cn==updated[p.Key].cn && p.Value.jp==updated[p.Key].jp && p.Value.en==updated[p.Key].en);
        if(ReadLocal()!=before)throw new IOException("Local file changed during update");
        if(!same){
            var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(tmp,Format(updated),new UTF8Encoding(false));
                if(OperatorName.Load(tmp,false).Count==0 || OperatorName.Load(tmp,true).Count==0)throw new InvalidDataException();
                if(before==null)File.Move(tmp,path);
                else File.Replace(tmp,path,path+".bak");
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        verifiedText=ReadLocal();
        verifiedVersion=version;
        int jpCount=updated.Values.Count(o=>o.jp!=null);
        int enCount=updated.Values.Count(o=>o.en!=null);
        return same
            ? L.F("对照表已是最新，共 {0} 条，其中 {1} 条有日文名。","対応表は最新です（全 {0} 件、うち日本語 {1} 件）。","Table is up to date ({0} entries, {1} with English names).",updated.Count,L.IsEn?enCount:jpCount)
            : L.F("对照表已更新，共 {0} 条，其中 {1} 条有日文名。","対応表を更新しました（全 {0} 件、うち日本語 {1} 件）。","Table updated ({0} entries, {1} with English names).",updated.Count,L.IsEn?enCount:jpCount);
    }
 }
}
