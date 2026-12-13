using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace YostarDesktop {
 internal enum AccountSection { Identity, Player, Devices, Transfers, GachaTypes, Gacha }
 internal sealed class AccountData {
    public string nickname,error;
    public bool ok;
    public AccountGame game;
    public GachaMenu menu;
    public GachaPage gacha;
    public static AccountData Failure(string error="unavailable"){return new AccountData{error=error};}
 }
 internal sealed class AccountGame {
    public string key,uid,name,level,server,level3,level4,pid,sdkUid,transCode;
    public bool active;
    public int deviceCount;
    public AccountDevice[] devices;
 }
 internal sealed class AccountDevice {
    public string id,deviceId,type,model;
    public long last;
 }

 // Only login presents a WebView. Account panels call official ID Center APIs in that session.
 internal sealed partial class YostarId : IDisposable {
    readonly Window owner;
    readonly Grid panel;
    TaskCompletionSource<AccountData> completion;
    public bool IsOpen {get{return completion!=null;}}
    readonly string profile;
    readonly string reader;
    WebView2 view;
    HwndSource surface;
    Rect surfaceRect=Rect.Empty;
    Window popup;
    bool initializing,disposed,reading,loaded,checking;
    ulong navigation;
    int generation;
    TaskCompletionSource<AccountData> pending;
    T Find<T>(string name) where T:class {return (T)panel.FindName(name);}
    Button Button(string name){return Find<Button>(name);}
    static bool Https(string url){
        Uri uri;
        return Uri.TryCreate(url,UriKind.Absolute,out uri) && uri.Scheme=="https" &&
               uri.IsDefaultPort && uri.UserInfo.Length==0 && uri.Host.Length!=0;
    }
    static bool Official(string url){
        return Https(url) && new Uri(url).IdnHost=="account.yostar.co.jp";
    }

    public YostarId(Window owner,Grid host,string markup,string userData){
        profile=userData;
        this.owner=owner;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("account-read.js"))
        using(var source=new StreamReader(stream))reader=source.ReadToEnd();
        using(var file=File.OpenRead(markup))panel=(Grid)XamlReader.Load(file);
        host.Children.Add(panel);
        owner.LocationChanged+=PositionPage;
        owner.StateChanged+=PositionPage;
        Find<Grid>("PageHost").LayoutUpdated+=PositionPage;
        Find<Grid>("PageHost").IsVisibleChanged+=(s,e)=>PositionPage(s,EventArgs.Empty);
        Button("ClosePage").Click+=(s,e)=>Dismiss();
        Button("Reload").Click+=(s,e)=>Select();
        Button("Retry").Click+=(s,e)=>Select();
        Button("Finished").Click+=(s,e)=>CheckIdentity(true);
    }

    void LoginHint(string message){
        Find<TextBlock>("Instruction").Text=message;
        Find<Border>("Context").Visibility=String.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
    }

    // Keep a single browser session attached to the launcher's page slot.
    public Task<AccountData> OpenLoginAsync(){
        if(disposed || IsOpen)throw new InvalidOperationException();
        Find<TextBlock>("Origin").Text="account.yostar.co.jp";
        Message("正在连接 Yostar ID 中心…",true);
        completion=new TaskCompletionSource<AccountData>(TaskCreationOptions.RunContinuationsAsynchronously);
        panel.Visibility=Visibility.Visible;
        Button("ClosePage").Focus();
        panel.Dispatcher.InvokeAsync(Select,DispatcherPriority.Loaded);
        return completion.Task;
    }

    void Message(string text,bool busy){
        LoginHint("");
        Find<Grid>("PageHost").Visibility=Visibility.Hidden;
        Find<TextBlock>("Notice").Text=text;
        Find<ProgressBar>("Busy").Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        Button("Retry").Visibility=busy?Visibility.Collapsed:Visibility.Visible;
        Button("Finished").IsEnabled=false;
    }

    async void Select(){
        if(disposed || !IsOpen || initializing || popup!=null)return;
        Message("正在连接 Yostar ID 中心…",true);
        try {
            if(view==null){
                initializing=true;
                await Initialize();
            }
            if(!disposed && IsOpen)view.CoreWebView2.Navigate(Store.Account);
        } catch(Exception) { if(!disposed)Failed(); }
        finally {initializing=false;}
    }

    // WPF's transparent launcher cannot host an ordinary WebView2 child directly.
    // Attach an opaque tool surface only to the page slot, below the WPF header.
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);

    void PositionPage(object sender,EventArgs args){
        if(surface==null || surface.IsDisposed || disposed)return;
        var slot=Find<Grid>("PageHost");
        if(!IsOpen || !slot.IsVisible || slot.ActualWidth<1 || slot.ActualHeight<1 ||
           owner.WindowState==WindowState.Minimized || PresentationSource.FromVisual(slot)==null){
            if(!surfaceRect.IsEmpty)SetWindowPos(surface.Handle,IntPtr.Zero,0,0,0,0,0x97);
            surfaceRect=Rect.Empty;
            return;
        }
        var bounds=new Rect(slot.PointToScreen(new Point()),slot.PointToScreen(new Point(slot.ActualWidth,slot.ActualHeight)));
        if(bounds==surfaceRect)return;
        if(SetWindowPos(surface.Handle,IntPtr.Zero,(int)Math.Round(bounds.X),(int)Math.Round(bounds.Y),
                        (int)Math.Round(bounds.Width),(int)Math.Round(bounds.Height),0x54))
            surfaceRect=bounds;
    }

    async Task Initialize(){
        surface=new HwndSource(new HwndSourceParameters("Yostar ID"){
            ParentWindow=new WindowInteropHelper(owner).Handle,
            WindowStyle=unchecked((int)0x82000000),ExtendedWindowStyle=0x80,Width=1,Height=1
        });
        surface.SizeToContent=SizeToContent.Manual;
        surface.AddHook((IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)=>{
            if(msg==0x10 && !disposed){handled=true;panel.Dispatcher.InvokeAsync(()=>Dismiss());}
            return IntPtr.Zero;
        });
        view=new WebView2{CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=profile}};
        view.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Dismiss();}};
        surface.RootVisual=new Grid{Children={view}};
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
            if(disposed || !IsOpen)return;
            Find<TextBlock>("Origin").Text=Https(core.Source)?new Uri(core.Source).IdnHost:"";
            if(!e.IsNewDocument && loaded)CheckIdentity(false);
        };
        core.NavigationCompleted+=Loaded;
        core.NewWindowRequested+=OpenPopup;
        core.WindowCloseRequested+=(s,e)=>panel.Dispatcher.InvokeAsync(()=>Dismiss());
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
        if(!IsOpen || core.Source=="about:blank")return;
        if(!loaded){
            if(e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                Message("官网暂时无法打开，请检查网络后重试。",false);
            return;
        }
        Find<Grid>("PageHost").Visibility=Visibility.Visible;
        Find<TextBlock>("Notice").Text="";
        Find<ProgressBar>("Busy").Visibility=Visibility.Collapsed;
        Button("Finished").IsEnabled=true;
        PositionPage(null,EventArgs.Empty);
        view.Focus();
        CheckIdentity(false);
    }

    void Failed(){
        ResetView();
        Message("无法加载 Yostar ID 面板，请检查 Microsoft Edge WebView2 运行时。",false);
    }

    async void CheckIdentity(bool manual){
        if(checking || disposed || !IsOpen || popup!=null || view==null)return;
        var core=view.CoreWebView2;
        if(!loaded || !Official(core.Source))return;
        if(!manual && new Uri(core.Source).AbsolutePath.TrimEnd('/')!="/user")return;
        checking=true;
        try {
            int current=generation;
            var result=await Read(AccountSection.Identity,null);
            if(disposed || !IsOpen || current!=generation)return;
            if(result.error==null){
                Dismiss(result);
            } else {
                LoginHint(result.error=="guest"?"请先完成邮箱验证。":"资料读取失败，请点「已完成验证」重试。");
            }
        } finally {checking=false;}
    }

    public void CancelRead(){
        generation++;
        if(pending!=null)pending.TrySetResult(AccountData.Failure());
    }

    static bool ValidToken(string value){
        return !String.IsNullOrWhiteSpace(value) && value.Length<=128;
    }

    // Fetch in the original tab. No cookie access, auth requests or replay of HAR traffic.
    public Task<AccountData> Read(AccountSection section,string gameKey,GachaQuery query=null){
        if(section!=AccountSection.Identity && String.IsNullOrWhiteSpace(gameKey))return Task.FromResult(AccountData.Failure());
        if((section==AccountSection.GachaTypes || section==AccountSection.Gacha) && gameKey!="ark")
            return Task.FromResult(AccountData.Failure());
        if(section==AccountSection.Gacha && (query==null || query.index<1 || String.IsNullOrWhiteSpace(query.type)))
            return Task.FromResult(AccountData.Failure());
        return Invoke(section.ToString(),gameKey,query,data=>{
            if(section==AccountSection.GachaTypes)
                return data.menu!=null && data.menu.Valid()?data:AccountData.Failure();
            if(section==AccountSection.Gacha)
                return data.gacha!=null && data.gacha.Valid(query)?data:AccountData.Failure();
            if(data.nickname==null || data.nickname.Length>96)return AccountData.Failure();
            if(data.game!=null){
                if(section==AccountSection.Identity || data.game.key!=gameKey)return AccountData.Failure();
                if(section!=AccountSection.Transfers && data.game.transCode!=null)return AccountData.Failure();
                if(section==AccountSection.Devices && data.game.active){
                    if(data.game.devices==null)return AccountData.Failure();
                    foreach(var d in data.game.devices){
                        if(d==null || (d.id!=null && d.id.Length>128) || (d.deviceId!=null && d.deviceId.Length>128))
                            return AccountData.Failure();
                    }
                }
                if(section==AccountSection.Transfers && data.game.active){
                    if(!ValidToken(data.game.pid) || (data.game.sdkUid!=null && data.game.sdkUid.Length>128) ||
                       (data.game.transCode!=null && data.game.transCode.Length>128))
                        return AccountData.Failure();
                }
            }
            return data;
        });
    }

    public Task<AccountData> DeleteDevice(string gameKey,string id,string deviceId){
        if(String.IsNullOrWhiteSpace(gameKey) || !ValidToken(id) || !ValidToken(deviceId))
            return Task.FromResult(AccountData.Failure());
        return Invoke("DeleteDevice",gameKey,new{id=id,deviceId=deviceId},
            data=>data.ok?data:AccountData.Failure());
    }

    public Task<AccountData> ReissueTransfer(string gameKey,string pid,string sdkUid){
        if(String.IsNullOrWhiteSpace(gameKey) || !ValidToken(pid) || !ValidToken(sdkUid))
            return Task.FromResult(AccountData.Failure());
        return Invoke("ReissueTransfer",gameKey,new{pid=pid,uid=sdkUid},
            data=>data.ok && data.game!=null && data.game.key==gameKey && data.game.pid==pid &&
                  ValidToken(data.game.sdkUid) && ValidToken(data.game.transCode)
                ? data : AccountData.Failure());
    }

    async Task<AccountData> Invoke(string action,string gameKey,object payload,Func<AccountData,AccountData> validate){
        if(disposed || reading || view==null || !loaded)return AccountData.Failure();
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
                if(data==null || data.error!=null)
                    next.TrySetResult(AccountData.Failure(data!=null && data.error=="guest"?"guest":"unavailable"));
                else next.TrySetResult(validate(data));
            } catch(Exception){ /* Ignore unrelated messages from site scripts. */ }
        };
        reading=true;
        pending=next;
        try {
            core.WebMessageReceived+=handler;
            var deadline=Task.Delay(18000);
            string args=new JavaScriptSerializer().Serialize(new object[]{action,nonce,gameKey,payload});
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

    async void OpenPopup(object sender,CoreWebView2NewWindowRequestedEventArgs e){
        e.Handled=true;
        if(popup!=null || !IsOpen || (!Https(e.Uri) && e.Uri!="about:blank"))return;
        using(var wait=e.GetDeferral()){
            var child=new WebView2();
            var dialog=new Window{Owner=owner,Title=Https(e.Uri)?new Uri(e.Uri).IdnHost:"",ShowInTaskbar=false,Content=child,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(780,owner.ActualWidth-40),Height=owner.ActualHeight-40};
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

    public void Dismiss(AccountData result=null){
        if(!IsOpen)return;
        var finished=completion;
        completion=null;
        CancelRead();
        if(popup!=null)popup.Close();
        LoginHint("");
        panel.Visibility=Visibility.Collapsed;
        if(!disposed && result==null && view!=null && !initializing){
            try{view.CoreWebView2.Navigate("about:blank");}catch(Exception){ResetView();}
        }
        finished.TrySetResult(result);
    }

    void ResetView(){
        loaded=false;
        CancelRead();
        if(surface!=null && !surface.IsDisposed)surface.RootVisual=null;
        if(view!=null)view.Dispose();
        view=null;
        if(surface!=null && !surface.IsDisposed)surface.Dispose();
        surface=null;
        surfaceRect=Rect.Empty;
    }

    public void Dispose(){
        disposed=true;
        Dismiss();
        ResetView();
        owner.LocationChanged-=PositionPage;
        owner.StateChanged-=PositionPage;
        Find<Grid>("PageHost").LayoutUpdated-=PositionPage;
        ((Grid)panel.Parent).Children.Remove(panel);
    }
 }
}
