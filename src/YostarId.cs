using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace YostarDesktop {
 internal enum AccountSection { Identity, Player, Devices, Transfers }
 internal sealed class AccountData {
    public string nickname,error;
    public AccountGame game;
    public static AccountData Failure(string error="unavailable"){return new AccountData{error=error};}
 }
 internal sealed class AccountGame {
    public string key,uid,name,level,server,level3,level4;
    public bool active;
    public AccountDevice[] devices;
 }
 internal sealed class AccountDevice {
    public string type,model;
    public long last;
 }

 // Only the official tab handles verification, deletion and transfer credentials.
 internal sealed partial class YostarId : IDisposable {
    readonly Window panel;
    readonly string profile;
    readonly string reader;
    WebView2 view;
    Window popup;
    bool initializing,disposed,reading,loaded,checking;
    ulong navigation;
    int generation;
    AccountSection purpose;
    AccountData verified;
    TaskCompletionSource<AccountData> pending;
    T Find<T>(string name) where T:class {return (T)panel.FindName(name);}
    Button Button(string name){return Find<Button>(name);}
    static string Destination(AccountSection section){
        return Store.Account+(section==AccountSection.Devices?"device":section==AccountSection.Transfers?"trans-code":"");
    }
    static bool Https(string url){
        Uri uri;
        return Uri.TryCreate(url,UriKind.Absolute,out uri) && uri.Scheme=="https" &&
               uri.IsDefaultPort && uri.UserInfo.Length==0 && uri.Host.Length!=0;
    }
    static bool Official(string url){
        return Https(url) && new Uri(url).IdnHost=="account.yostar.co.jp";
    }

    public YostarId(Window owner,string markup,string userData){
        profile=userData;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("account-read.js"))
        using(var source=new StreamReader(stream))reader=source.ReadToEnd();
        using(var file=File.OpenRead(markup))panel=(Window)XamlReader.Load(file);
        panel.Owner=owner;
        panel.Icon=owner.Icon;
        Button("ClosePage").Click+=(s,e)=>Dismiss();
        Button("Reload").Click+=(s,e)=>Select();
        Button("Retry").Click+=(s,e)=>Select();
        Button("Finished").Click+=(s,e)=>{if(purpose==AccountSection.Identity)CheckIdentity(true);else Dismiss();};
        Button("External").Click+=(s,e)=>Store.Open(Destination(purpose));
        panel.Closing+=(s,e)=>{if(!disposed){e.Cancel=true;Dismiss();}};
        panel.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Dismiss();}};
    }

    public AccountData Open(AccountSection section,string game){
        purpose=section;
        verified=null;
        bool login=section==AccountSection.Identity;
        var owner=panel.Owner;
        var corner=PresentationSource.FromVisual(owner).CompositionTarget.TransformFromDevice.Transform(
            owner.PointToScreen(new Point()));
        panel.Width=login?Math.Max(448,Math.Min(560,owner.ActualWidth*.38)):Math.Min(1060,owner.ActualWidth-48);
        panel.Height=login?owner.ActualHeight:Math.Min(804,owner.ActualHeight-40);
        panel.Left=corner.X+(owner.ActualWidth-panel.Width)*(login?1:.5);
        panel.Top=corner.Y+(owner.ActualHeight-panel.Height)/2;
        panel.Title=login?"Yostar ID":section==AccountSection.Devices?"デバイス管理":"引継ぎコード管理";
        Find<TextBlock>("Caption").Text=panel.Title;
        Find<TextBlock>("Origin").Text="account.yostar.co.jp";
        Find<TextBlock>("GameHint").Text=String.IsNullOrEmpty(game)?"":"请在官网核对  "+game;
        Button("Finished").Content=login?"已完成验证":"完成并刷新";
        Message("正在连接 Yostar ID 中心…",true);
        panel.Dispatcher.InvokeAsync(Select,DispatcherPriority.Loaded);
        panel.ShowDialog();
        return verified;
    }

    void Message(string text,bool busy){
        Find<Grid>("PageHost").Visibility=Visibility.Hidden;
        Find<TextBlock>("Notice").Text=text;
        Find<ProgressBar>("Busy").Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        Button("Retry").Visibility=busy?Visibility.Collapsed:Visibility.Visible;
        Button("Finished").IsEnabled=false;
    }

    async void Select(){
        if(disposed || !panel.IsVisible || initializing || popup!=null)return;
        Message("正在连接 Yostar ID 中心…",true);
        try {
            if(view==null){
                initializing=true;
                await Initialize();
            }
            if(!disposed && panel.IsVisible)view.CoreWebView2.Navigate(Destination(purpose));
        } catch(Exception) { if(!disposed)Failed(); }
        finally {initializing=false;}
    }

    async Task Initialize(){
        view=new WebView2{CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=profile}};
        Find<Grid>("PageHost").Children.Add(view);
        await view.EnsureCoreWebView2Async(null);
        if(disposed)return;
        var core=view.CoreWebView2;
        Secure(core);
        core.NavigationStarting+=(s,e)=>{
            if(e.Cancel)return;
            navigation=e.NavigationId;
            loaded=false;
            CancelRead();
        };
        core.SourceChanged+=(s,e)=>{
            if(disposed || !panel.IsVisible)return;
            Find<TextBlock>("Origin").Text=Https(core.Source)?new Uri(core.Source).IdnHost:"";
            if(!e.IsNewDocument && loaded)CheckIdentity(false);
        };
        core.NavigationCompleted+=Loaded;
        core.NewWindowRequested+=OpenPopup;
        core.WindowCloseRequested+=(s,e)=>panel.Dispatcher.InvokeAsync(Dismiss);
        core.ProcessFailed+=(s,e)=>{
            if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited ||
               e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)
                panel.Dispatcher.InvokeAsync(()=>{if(view!=null && view.CoreWebView2==core)Failed();});
        };
    }
    static void Secure(CoreWebView2 core){
        var settings=core.Settings;
        settings.AreHostObjectsAllowed=false;
        settings.IsWebMessageEnabled=true;
        settings.IsGeneralAutofillEnabled=false;
        settings.IsPasswordAutosaveEnabled=false;
        settings.IsBuiltInErrorPageEnabled=false;
        settings.AreDefaultContextMenusEnabled=false;
        core.NavigationStarting+=(s,e)=>{if(e.Uri!="about:blank" && !Https(e.Uri))e.Cancel=true;};
        core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
        core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.DownloadStarting+=(s,e)=>e.Cancel=true;
        core.ServerCertificateErrorDetected+=(s,e)=>e.Action=CoreWebView2ServerCertificateErrorAction.Cancel;
    }

    void Loaded(object sender,CoreWebView2NavigationCompletedEventArgs e){
        if(disposed || e.NavigationId!=navigation || view==null || view.CoreWebView2!=sender)return;
        var core=(CoreWebView2)sender;
        loaded=e.IsSuccess && e.HttpStatusCode<400 && Https(core.Source);
        if(!panel.IsVisible || core.Source=="about:blank")return;
        if(!loaded){
            if(e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                Message("官网暂时无法打开，请检查网络后重试。",false);
            return;
        }
        Find<Grid>("PageHost").Visibility=Visibility.Visible;
        Find<TextBlock>("Notice").Text="";
        Find<ProgressBar>("Busy").Visibility=Visibility.Collapsed;
        Button("Finished").IsEnabled=true;
        view.Focus();
        CheckIdentity(false);
    }

    void Failed(){
        ResetView();
        Message("无法打开验证窗口，请检查 Microsoft Edge WebView2 运行时。",false);
    }

    async void CheckIdentity(bool manual){
        if(checking || disposed || purpose!=AccountSection.Identity || !panel.IsVisible || popup!=null || view==null)return;
        var core=view.CoreWebView2;
        if(!loaded || !Official(core.Source))return;
        if(!manual && new Uri(core.Source).AbsolutePath.TrimEnd('/')!="/user")return;
        checking=true;
        try {
            int current=generation;
            var result=await Read(AccountSection.Identity,null);
            if(disposed || !panel.IsVisible || current!=generation)return;
            if(result.error==null){
                verified=result;
                Dismiss();
            } else {
                Find<TextBlock>("GameHint").Text=result.error=="guest"?"请先在官网登录":"资料读取失败，请点「已完成验证」重试";
            }
        } finally {checking=false;}
    }

    public void CancelRead(){
        generation++;
        if(pending!=null)pending.TrySetResult(AccountData.Failure());
    }

    // Fetch in the original tab. No cookie access, auth requests or replay of HAR traffic.
    public async Task<AccountData> Read(AccountSection section,string gameKey){
        if(disposed || reading || view==null || !loaded)return AccountData.Failure();
        if(section!=AccountSection.Identity && String.IsNullOrWhiteSpace(gameKey))return AccountData.Failure();
        var core=view.CoreWebView2;
        if(!Official(core.Source))return AccountData.Failure("guest");
        int current=generation;
        string nonce=Guid.NewGuid().ToString("N");
        var next=new TaskCompletionSource<AccountData>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<CoreWebView2WebMessageReceivedEventArgs> handler=(s,e)=>{
            if(current!=generation || !Official(e.Source) || !Official(core.Source))return;
            try {
                string msg=e.TryGetWebMessageAsString();
                if(msg==null || msg.Length>1024*1024 || !msg.StartsWith(nonce,StringComparison.Ordinal))return;
                var data=new JavaScriptSerializer{RecursionLimit=10}.Deserialize<AccountData>(msg.Substring(nonce.Length));
                if(data==null || data.error!=null || data.nickname==null || data.nickname.Length>96 ||
                    (data.game!=null && (section==AccountSection.Identity || data.game.key!=gameKey)))
                    next.TrySetResult(AccountData.Failure(data!=null && data.error=="guest"?"guest":"unavailable"));
                else next.TrySetResult(data);
            } catch(Exception){ /* Ignore unrelated messages from site scripts. */ }
        };
        reading=true;
        pending=next;
        try {
            core.WebMessageReceived+=handler;
            var deadline=Task.Delay(13000);
            string args=new JavaScriptSerializer().Serialize(new[]{section.ToString(),nonce,gameKey});
            var script=core.ExecuteScriptAsync("void ("+reader+").apply(null,"+args+")");
            if(await Task.WhenAny(script,deadline)!=script)return AccountData.Failure();
            await script;
            if(await Task.WhenAny(next.Task,deadline)!=next.Task || generation!=current)return AccountData.Failure();
            return await next.Task;
        } catch(Exception){return AccountData.Failure();}
        finally {
            if(!disposed && view!=null)core.WebMessageReceived-=handler;
            reading=false;
            pending=null;
        }
    }

    // Replace any sensitive management screen with the account landing page before refreshing.
    public async Task<AccountData> ReturnToProfile(AccountSection section,string gameKey){
        if(view==null || disposed)return AccountData.Failure();
        var core=view.CoreWebView2;
        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<CoreWebView2NavigationCompletedEventArgs> done=(s,e)=>{
            if(e.NavigationId==navigation && core.Source!="about:blank" &&
                e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)ready.TrySetResult(loaded);
        };
        core.NavigationCompleted+=done;
        try {
            core.Navigate(Store.Account+"user");
            if(await Task.WhenAny(ready.Task,Task.Delay(12000))!=ready.Task || !await ready.Task)return AccountData.Failure();
            if(!Official(core.Source) || new Uri(core.Source).AbsolutePath.TrimEnd('/')!="/user")return AccountData.Failure("guest");
            return await Read(section,gameKey);
        } catch(Exception){return AccountData.Failure();}
        finally {if(!disposed && view!=null)core.NavigationCompleted-=done;}
    }

    async void OpenPopup(object sender,CoreWebView2NewWindowRequestedEventArgs e){
        e.Handled=true;
        if(popup!=null || !panel.IsVisible || (!Https(e.Uri) && e.Uri!="about:blank"))return;
        using(var wait=e.GetDeferral()){
            var child=new WebView2();
            var dialog=new Window{Owner=panel,Title=Https(e.Uri)?new Uri(e.Uri).IdnHost:"",ShowInTaskbar=false,Content=child,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(780,panel.Owner.ActualWidth-40),Height=panel.Height-40};
            popup=dialog;
            dialog.Closed+=(s,args)=>{child.Dispose();popup=null;};
            try {
                dialog.Show();
                await child.EnsureCoreWebView2Async(((CoreWebView2)sender).Environment);
                if(dialog!=popup)return;
                var core=child.CoreWebView2;
                Secure(core);
                core.Settings.IsWebMessageEnabled=false;
                core.SourceChanged+=(s,args)=>dialog.Title=Https(core.Source)?new Uri(core.Source).IdnHost:"";
                core.NewWindowRequested+=(s,args)=>args.Handled=true;
                core.WindowCloseRequested+=(s,args)=>dialog.Dispatcher.InvokeAsync(dialog.Close);
                e.NewWindow=core;
            } catch(Exception) {
                if(dialog==popup)dialog.Close();
            }
        }
    }

    public async Task ClearSession(){
        if(initializing || popup!=null)throw new InvalidOperationException();
        CancelRead();
        if(view==null)await Initialize();
        var core=view.CoreWebView2;
        var blank=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<CoreWebView2NavigationCompletedEventArgs> ready=(s,e)=>{
            if(core.Source=="about:blank")blank.TrySetResult(e.IsSuccess);
        };
        core.NavigationCompleted+=ready;
        try {
            core.Stop();
            core.Navigate("about:blank");
            if(await Task.WhenAny(blank.Task,Task.Delay(5000))!=blank.Task || !await blank.Task)
                throw new InvalidOperationException();
        } finally {if(!disposed && view!=null)core.NavigationCompleted-=ready;}
        await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile);
        ResetView();
    }

    void Dismiss(){
        if(disposed)return;
        CancelRead();
        if(popup!=null)popup.Close();
        Find<TextBlock>("GameHint").Text="";
        panel.Hide();
        if(purpose==AccountSection.Identity && verified==null && view!=null && !initializing){
            try{view.CoreWebView2.Navigate("about:blank");}catch(Exception){ResetView();}
        }
    }

    void ResetView(){
        loaded=false;
        CancelRead();
        if(view==null)return;
        Find<Grid>("PageHost").Children.Remove(view);
        view.Dispose();
        view=null;
    }

    public void Dispose(){
        disposed=true;
        if(popup!=null)popup.Close();
        ResetView();
        panel.Close();
    }
 }
}
