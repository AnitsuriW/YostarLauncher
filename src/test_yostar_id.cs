// Compile with -TestYostarId. Only synthetic pages in a fresh, isolated WebView2 profile.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace YostarDesktop {
 internal sealed partial class YostarId {
    static void Require(bool value,string failure){
        if(!value)throw new Exception(failure);
    }
    static async Task Until(Func<bool> condition,string message){
        var watch=Stopwatch.StartNew();
        while(!condition()){
            if(watch.Elapsed.TotalSeconds>8)throw new TimeoutException(message);
            await Task.Delay(60);
        }
    }

    bool signed,unavailable,redirect,unexpected,leaked;
    readonly List<string> paths=new List<string>();
    void ServeFixtures(CoreWebView2 core){
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        core.WebMessageReceived+=(s,e)=>{
            string raw=e.WebMessageAsJson;
            if(raw.Contains("SENSITIVE"))leaked=true;
        };
        core.WebResourceRequested+=(s,e)=>{
            string url=e.Request.Uri;
            bool official=Official(url);
            string path=new Uri(url).AbsolutePath;
            int status=200;
            string headers="Cache-Control: no-store\r\n";
            string body="<title>test</title>";
            if(!official || e.Request.Method!="GET")unexpected=true;
            if(path.StartsWith("/api/")){
                paths.Add(path);
                string data="";
                switch(path){
                    case "/api/user/detail":
                        data=@"{""yostar"":{""nickname"":""テスト名"",""email"":""SENSITIVE""}}";
                        break;
                    case "/api/user/game-list":
                        data=@"[{""key"":""azur"",""playerInfo"":{""uid"":""00042"",""level"":72,""serverName"":""A"",""nickname"":""Player""},""userInfo"":{""transCode"":""SENSITIVE""}},
                                {""key"":""mj"",""playerInfo"":{""level3"":""three"",""level4"":""four""}},
                                {""key"":""unknown"",""playerInfo"":null}]";
                        break;
                    case "/api/device":
                        data=@"[{""key"":""mj"",""isActive"":false},{""key"":""azur"",""isActive"":true,""deviceList"":[
                            {""deviceId"":""SENSITIVE"",""id"":""SENSITIVE"",""deviceType"":""iOS"",""deviceModel"":""Phone"",""lastLoginAt"":1},
                            {""deviceType"":""Windows"",""deviceModel"":""PC"",""lastLoginAt"":1700000000}]}]";
                        break;
                    case "/api/transcode":
                        data=@"[{""key"":""azur"",""isActive"":true,""userInfo"":{""transCode"":""SENSITIVE""}}]";
                        break;
                    default: unexpected=true;break;
                }
                headers+="Content-Type: application/json; charset=utf-8\r\n";
                body=signed?"{\"code\":0,\"data\":"+data+"}":"{\"code\":401}";
                if(unavailable)status=503;
                if(redirect){status=302;headers+="Location: https://example.invalid/blocked\r\n";}
            }else{
                headers+="Content-Type: text/html; charset=utf-8\r\n";
                if(path=="/")body+="<button>登録&amp;ログイン</button>";
                if(path=="/user")body+="<button>ログアウト</button>";
            }
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)),
                status,status==200?"OK":"Other",headers);
        };
    }

    async Task CheckSession(){
        Require(!Official("file:///C:/test") && !Official("http://account.yostar.co.jp/") &&
                !Official("https://example.test@account.yostar.co.jp/") && !Official("javascript:void(0)") &&
                !Official(Store.Payment) && !Official("https://account.yostar.co.jp.example.test/") &&
                !Official("https://account.yostar.co.jp:444/"),"origin filtering");
        panel.Show();
        await Initialize();
        var core=view.CoreWebView2;
        Require(!core.Settings.AreHostObjectsAllowed && !core.Settings.IsPasswordAutosaveEnabled &&
                !core.Settings.IsGeneralAutofillEnabled,"browser settings");
        ServeFixtures(core);
        Select();
        await Until(()=>loaded,"account page");
        Require(paths.Count==0 && verified==null,"no requests while entering verification");
        CheckIdentity(true);
        await Until(()=>!checking,"guest response");
        Require(panel.IsVisible && verified==null,"guest is not signed in");
        signed=true;
        core.Navigate(Store.Account+"user");
        await Until(()=>verified!=null && !panel.IsVisible,"verified account");
        Require(verified.nickname=="テスト名" && verified.games==null,"identity only");

        paths.Clear();
        var games=await Read(AccountSection.Games);
        Require(games.error==null && games.games.Length==3 && games.games[0].uid=="00042" &&
                games.games[0].server=="A" && games.games[0].level=="72" &&
                games.games[1].level3=="three" && games.games[1].level4=="four","playerInfo");
        Require(paths.Count==2 && paths[1]=="/api/user/game-list","on-demand read");
        var devices=await Read(AccountSection.Devices);
        Require(devices.error==null && !devices.games[0].active && devices.games[1].uid=="00042" &&
                devices.games[1].devices[0].model=="PC" && devices.games[1].devices[1].last==1,"joined and sorted devices");
        var codes=await Read(AccountSection.Transfers);
        Require(codes.error==null && codes.games.Length==1 && codes.games[0].active &&
                codes.games[0].uid=="00042" && codes.games[0].devices==null && !leaked,"safe fields only");
        redirect=true;
        Require((await Read(AccountSection.Games)).error=="unavailable" && !unexpected,"no redirect");
        redirect=false;
        unavailable=true;
        Require((await Read(AccountSection.Games)).error=="unavailable","network failure");
        unavailable=false;
        foreach(var section in new[]{AccountSection.Devices,AccountSection.Transfers}){
            string route=section==AccountSection.Devices?"device":"trans-code";
            var close=CloseManagement(core,Store.Account+route);
            Open(section,"Test");
            await close;
            var refreshed=await ReturnToProfile(section);
            Require(refreshed.error==null && core.Source==Store.Account+"user","refresh after management "+section+" "+refreshed.error+" "+loaded+" "+core.Source+" "+paths.Count+" "+reading);
        }
        signed=false;
        Require((await Read(AccountSection.Games)).error=="guest","expired session");
        Require(!leaked && !unexpected,"unexpected data or requests");
        await ClearSession();
        Require(view==null && !panel.IsVisible,"clear session");
    }
    async Task CloseManagement(CoreWebView2 core,string expected){
        try {
            await Until(()=>panel.IsVisible && loaded && core.Source==expected,"management page "+expected);
            Require(panel.Width==952,"management window size");
        } finally {Dismiss();}
    }

    [STAThread]
    static int Main(){
        string work=Path.Combine(Store.Root,"work","yostar-id-tests");
        Directory.CreateDirectory(work);
        string log=Path.Combine(work,"result.txt");
        File.WriteAllText(log,"Starting");
        var app=new Application();
        var owner=new Window{Width=1000,Height=620,WindowStyle=WindowStyle.None,AllowsTransparency=true,
            ShowInTaskbar=false,ShowActivated=false,Left=-5000,Top=-5000};
        app.DispatcherUnhandledException+=(s,e)=>{File.WriteAllText(log,e.Exception.ToString());e.Handled=true;app.Shutdown(2);};
        owner.Loaded+=async(s,e)=>{
            try {
                File.WriteAllText(log,"Loaded");
                using(var test=new YostarId(owner,Path.Combine(Store.Root,"src","YostarId.xaml"),
                      Path.Combine(work,Guid.NewGuid().ToString("N")))){
                    await test.CheckSession();
                }
                File.WriteAllText(log,"OK");
                app.Shutdown(0);
            }catch(Exception ex){File.WriteAllText(log,ex.ToString());app.Shutdown(1);}
        };
        return app.Run(owner);
    }
 }
}
