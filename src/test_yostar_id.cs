// Compile with -TestYostarId. Only synthetic pages in a fresh, isolated WebView2 profile.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

namespace YostarDesktop {
 internal sealed partial class YostarId {
    [StructLayout(LayoutKind.Sequential)]
    struct ScreenBounds {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd,out ScreenBounds bounds);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    bool FitsPageSlot(){
        var slot=Find<Grid>("PageHost");
        ScreenBounds bounds;
        if(surface==null || !IsWindowVisible(surface.Handle) ||
           GetWindow(surface.Handle,4)!=new WindowInteropHelper(owner).Handle ||
           !GetWindowRect(surface.Handle,out bounds) || slot.ActualHeight<150 || slot.ActualWidth<350)return false;
        var top=slot.PointToScreen(new Point());
        var bottom=slot.PointToScreen(new Point(slot.ActualWidth,slot.ActualHeight));
        return Math.Abs(top.X-bounds.Left)<=1 && Math.Abs(top.Y-bounds.Top)<=1 &&
               Math.Abs(bottom.X-bounds.Right)<=1 && Math.Abs(bottom.Y-bounds.Bottom)<=1;
    }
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
                        data=@"[{""key"":""azur"",""playerInfo"":{""uid"":""SENSITIVE""}},
                                {""key"":""ark"",""playerInfo"":{""uid"":""00042"",""level"":72,""serverName"":""A"",""nickname"":""Player""},""userInfo"":{""transCode"":""SENSITIVE""}},
                                {""key"":""mj"",""playerInfo"":{""uid"":""0400"",""level3"":""three"",""level4"":""four""}},
                                {""key"":""unknown"",""playerInfo"":null}]";
                        break;
                    case "/api/device":
                        data=@"[{""key"":""mj"",""isActive"":false,""deviceList"":[{""deviceModel"":""SENSITIVE""}]},
                                {""key"":""azur"",""isActive"":true,""deviceList"":[{""deviceModel"":""SENSITIVE""}]},
                                {""key"":""ark"",""isActive"":true,""deviceList"":[
                            {""deviceId"":""SENSITIVE"",""id"":""SENSITIVE"",""deviceType"":""iOS"",""deviceModel"":""Phone"",""lastLoginAt"":1},
                            {""deviceType"":""Windows"",""deviceModel"":""PC"",""lastLoginAt"":1700000000}]}]";
                        break;
                    case "/api/transcode":
                        data=@"[{""key"":""ark"",""isActive"":true,""userInfo"":{""transCode"":""SENSITIVE""}}]";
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
        await Initialize();
        var core=view.CoreWebView2;
        Require(!core.Settings.AreHostObjectsAllowed && !core.Settings.IsPasswordAutosaveEnabled &&
                !core.Settings.IsGeneralAutofillEnabled,"browser settings");
        ServeFixtures(core);
        var login=OpenAsync(AccountSection.Identity,null,null);
        await Until(()=>loaded,"account page");
        await Until(FitsPageSlot,"verification panel placement");
        owner.Left+=30;
        owner.Height+=42;
        await Until(FitsPageSlot,"follow launcher position and size");
        Require(Window.GetWindow(panel)==owner && panel.IsVisible && panel.Width==488,
                "verification must be hosted in the launcher");
        Require(paths.Count==0 && !login.IsCompleted,"no requests while entering verification");
        CheckIdentity(true);
        await Until(()=>!checking,"guest response");
        Require(panel.IsVisible && !login.IsCompleted,"guest is not signed in");
        signed=true;
        core.Navigate(Store.Account+"user");
        await Until(()=>login.IsCompleted && !panel.IsVisible,"verified account");
        var verified=await login;
        Require(!IsWindowVisible(surface.Handle),"verification surface still visible");
        Require(verified.nickname=="テスト名" && verified.game==null,"identity only");

        paths.Clear();
        var player=await Read(AccountSection.Player,"ark");
        Require(player.error==null && player.game.key=="ark" && player.game.uid=="00042" &&
                player.game.server=="A" && player.game.level=="72","only selected player");
        Require(paths.Count==2 && paths[1]=="/api/user/game-list","on-demand read");
        var mahjong=await Read(AccountSection.Player,"mj");
        Require(mahjong.game.uid=="0400" && mahjong.game.level3=="three" && mahjong.game.level4=="four","mahjong ranks");
        var devices=await Read(AccountSection.Devices,"ark");
        Require(devices.error==null && devices.game.active && devices.game.uid=="00042" &&
                devices.game.devices.Length==2 && devices.game.devices[0].model=="PC" &&
                devices.game.devices[1].last==1,"join devices by key, not list position");
        var inactive=await Read(AccountSection.Devices,"mj");
        Require(!inactive.game.active && inactive.game.devices==null,"inactive page leaked devices");
        var codes=await Read(AccountSection.Transfers,"ark");
        Require(codes.error==null && codes.game.active && codes.game.uid=="00042" &&
                codes.game.devices==null && !leaked,"safe fields only");
        var absent=await Read(AccountSection.Transfers,"mj");
        Require(!absent.game.active && absent.game.uid=="0400","no fallback to another game");
        paths.Clear();
        var unlinked=await Read(AccountSection.Devices,"ba");
        Require(unlinked.error==null && unlinked.game==null && paths.Count==2,"unlinked game should not request devices");
        var empty=await Read(AccountSection.Transfers,"unknown");
        Require(empty.game.uid=="" && !empty.game.active && paths.Count==4,"no player, no management");
        Require((await Read(AccountSection.Player,"")).error=="unavailable" && paths.Count==4,"empty game key");
        var superseded=Read(AccountSection.Devices,"ark");
        CancelRead();
        Require((await superseded).error!=null,"cancel previous game read");
        var switched=await Read(AccountSection.Devices,"mj");
        Require(switched.game.key=="mj" && switched.game.devices==null,"late result after a switch");
        redirect=true;
        Require((await Read(AccountSection.Player,"ark")).error=="unavailable" && !unexpected,"no redirect");
        redirect=false;
        unavailable=true;
        Require((await Read(AccountSection.Player,"ark")).error=="unavailable","network failure");
        unavailable=false;
        foreach(var section in new[]{AccountSection.Devices,AccountSection.Transfers}){
            string route=section==AccountSection.Devices?"device":"trans-code";
            var managed=OpenAsync(section,"テスト · UID 00042","確認");
            await Until(()=>panel.IsVisible && loaded && core.Source==Store.Account+route,"management page "+route);
            await Until(FitsPageSlot,"management panel placement");
            Require(Window.GetWindow(panel)==owner && Application.Current.Windows.Count==1 &&
                    view.IsVisible && panel.Width==760 && Find<TextBlock>("GameHint").Text.Contains("00042"),
                    "management must stay inside the launcher");
            Button("Finished").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await managed;
            Require(!panel.IsVisible && !IsWindowVisible(surface.Handle) && !IsOpen &&
                    Find<TextBlock>("GameHint").Text=="","clear management context");
            var refreshed=await ReturnToProfile(section,"ark");
            Require(refreshed.error==null && refreshed.game.key=="ark" && core.Source==Store.Account+"user","refresh after management "+section+" "+refreshed.error+" "+loaded+" "+core.Source+" "+paths.Count+" "+reading);
        }
        signed=false;
        Require((await Read(AccountSection.Player,"ark")).error=="guest","expired session");
        Require(!leaked && !unexpected,"unexpected data or requests");
        await ClearSession();
        Require(view==null && surface==null && !panel.IsVisible,"clear session");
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
        var host=new Grid();
        owner.Content=host;
        owner.Loaded+=async(s,e)=>{
            try {
                File.WriteAllText(log,"Loaded");
                using(var test=new YostarId(owner,host,Path.Combine(Store.Root,"src","YostarId.xaml"),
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
