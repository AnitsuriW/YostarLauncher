// Compile with -TestYostarId. Only synthetic pages in a fresh, isolated WebView2 profile.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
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

    bool signed,received,hostOnlyReceived,unavailable;
    void ServeFixtures(CoreWebView2 core){
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        core.WebResourceRequested+=(s,e)=>{
            string html="",cookie="";
            if(e.Request.Uri==Store.Account){
                html=signed?"<div><button><i></i><span>ログアウト</span></button></div>":"<button>登録&amp;ログイン</button>";
                if(signed)cookie="Set-Cookie: fixture=ok; Domain=yostar.co.jp; Path=/; Secure; HttpOnly; SameSite=Lax\r\n"+
                    "Set-Cookie: single=only; Path=/; Secure; HttpOnly; SameSite=Lax\r\n";
            } else if(e.Request.Uri==Store.Payment){
                received=e.Request.Headers.Contains("Cookie") && e.Request.Headers.GetHeader("Cookie").Contains("fixture=ok");
                hostOnlyReceived=e.Request.Headers.Contains("Cookie") && e.Request.Headers.GetHeader("Cookie").Contains("single=only");
                html="<title>0</title><header><button onclick='document.title=Number(document.title)+1'>ログイン</button></header>"+
                    "<form><button onclick='document.title=99'>ログイン</button></form>";
            }
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                unavailable?503:200,unavailable?"Unavailable":"OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\n"+cookie);
        };
    }

    async Task CheckSession(){
        Require(!Https("file:///C:/test") && !Https("http://example.test/") &&
                !Https("https://example.test@account.yostar.co.jp/") && !Https("javascript:void(0)"),"unsafe scheme");
        Position();
        panel.Show();
        Message("Test",true);
        await Initialize();
        var core=view.CoreWebView2;
        Require(!core.Settings.AreHostObjectsAllowed && !core.Settings.IsWebMessageEnabled &&
                !core.Settings.IsPasswordAutosaveEnabled && !core.Settings.IsGeneralAutofillEnabled,"browser settings");
        ServeFixtures(core);
        Select(false);
        await Until(()=>observe.IsEnabled,"account page");
        Require(!accountReady && panel.Width==440 && panel.Title=="Yostar ID","guest drawer");
        signed=true;
        Select(false);
        await Until(()=>accountReady,"signed in");
        Dismiss();
        await Until(()=>core.Source=="about:blank","dismissed");
        var paymentCheck=CheckPayment(core);
        Open(true);
        await paymentCheck;
        Require(received && !hostOnlyReceived,"incorrect cookie scope between fixture sites");
        signed=false;
        unavailable=true;
        panel.Show();
        Select(false);
        await Until(()=>Button("Retry").Visibility==Visibility.Visible,"network error");
        unavailable=false;
        Button("Retry").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        await Until(()=>!accountReady,"session ended");
        await ClearSession();
        Require(view==null && !panel.IsVisible && !accountReady,"clear session");
        panel.Show();
        await Initialize();
        ServeFixtures(view.CoreWebView2);
        Select(true);
        await Until(()=>observe.IsEnabled,"payment after logout");
        await Task.Delay(1150);
        Require(!received && view.CoreWebView2.DocumentTitle=="0","stale session or unexpected login");
        Dismiss();
    }

    async Task CheckPayment(CoreWebView2 core){
        try {
            await Until(()=>core.DocumentTitle=="1","payment login entry");
            Require(panel.Width==952 && panel.Title=="充值中心","payment layout");
            await Task.Delay(1150);
            Require(core.DocumentTitle=="1","payment login must run only once");
            await core.ExecuteScriptAsync("document.querySelector('header').remove()");
            Require(await core.ExecuteScriptAsync(PageState+"(true)")=="null","cannot submit payment forms");
            core.Navigate("https://payment.yostar.co.jp.example.test/");
            await Until(()=>panel.Title=="外部网页","external origin");
            Require(await core.ExecuteScriptAsync(PageState+"(true)")=="null","external page inspected");
        }finally {Dismiss();}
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
                      Path.Combine(work,Guid.NewGuid().ToString("N")),result=>{})){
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
