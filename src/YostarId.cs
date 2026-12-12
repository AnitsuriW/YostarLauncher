using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace YostarDesktop {
 internal sealed partial class Desktop {
    YostarId yostar;

    void SetYostarState(bool signedIn){
        Text("LoginLabel").Text=signedIn?"Yostar ID":"登录";
        Show("LoginDot",signedIn);
        string tip=signedIn?"管理日本 Yostar ID":"登录日本 Yostar ID";
        Btn("Login").ToolTip=tip;
        System.Windows.Automation.AutomationProperties.SetName(Btn("Login"),tip);
    }

    void OpenYostar(bool payment){
        if(check || closing)return;
        var layout=Get<Grid>("Layout");
        try {
            if(yostar==null){
                var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                         "YostarLauncher","YostarID-JP");
                yostar=new YostarId(window,Src("YostarId.xaml"),profile,SetYostarState);
            }
            layout.Effect=(System.Windows.Media.Effects.Effect)window.FindResource("Frost");
            Show("AccountShade",true);
            yostar.Open(payment);
        } catch(Exception) {
            if(MessageBox.Show(window,"无法打开内置网页。是否改用默认浏览器访问官网？浏览器使用自己的登录状态。",
                "悠星启动器",MessageBoxButton.YesNo,MessageBoxImage.Information)==MessageBoxResult.Yes)
                Store.Open(payment?Store.Payment:Store.Account);
        } finally {
            Show("AccountShade",false);
            layout.Effect=null;
            Btn(payment?"Pay":"Login").Focus();
        }
    }
 }

 // A regular, owned WPF window keeps the browser out of the layered launcher HWND.
 internal sealed partial class YostarId : IDisposable {
    readonly Window panel;
    readonly string profile;
    readonly Action<bool> state;
    readonly DispatcherTimer observe=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(850)};
    WebView2 view;
    Window popup;
    bool payment,initializing,clearing,disposed,accountReady,observing,tryLogin;
    ulong navigation;
    int generation;
    DateTime loginDeadline;
    string Home {get{return payment?Store.Payment:Store.Account;}}
    T Find<T>(string name) where T:class {return (T)panel.FindName(name);}
    Button Button(string name){return Find<Button>(name);}

    public YostarId(Window owner,string markup,string userData,Action<bool> update){
        profile=userData;
        state=update;
        using(var file=File.OpenRead(markup))panel=(Window)XamlReader.Load(file);
        panel.Owner=owner;
        panel.Icon=owner.Icon;
        Button("ClosePage").Click+=(s,e)=>Dismiss();
        Button("SwitchSite").Click+=(s,e)=>Select(!payment);
        Button("Reload").Click+=(s,e)=>Select(payment);
        Button("Retry").Click+=(s,e)=>Select(payment);
        Button("External").Click+=(s,e)=>Store.Open(Home);
        Button("Forget").Click+=(s,e)=>Forget();
        Button("Forget").IsEnabled=false;
        panel.Closing+=(s,e)=>{if(!disposed){e.Cancel=true;Dismiss();}};
        panel.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Dismiss();}};
        observe.Tick+=(s,e)=>Observe();
    }

    public void Open(bool pay){
        payment=pay;
        Position();
        Message("正在连接官网…",true);
        panel.Dispatcher.InvokeAsync(()=>Select(pay),DispatcherPriority.Loaded);
        panel.ShowDialog();
    }

    void Position(){
        var owner=panel.Owner;
        var topLeft=PresentationSource.FromVisual(owner).CompositionTarget.TransformFromDevice.Transform(
            owner.PointToScreen(new Point()));
        double width=owner.ActualWidth,height=owner.ActualHeight;
        panel.Width=payment?Math.Min(1200,width-48):Math.Max(440,Math.Min(550,width*.37));
        panel.Height=payment?Math.Min(850,height-48):height;
        panel.Left=topLeft.X+(width-panel.Width)*(payment ? .5 : 1);
        panel.Top=topLeft.Y+(height-panel.Height)/2;
        Button("SwitchSite").Content=payment?"Yostar ID":"充值中心";
        Site(Home);
    }

    static bool Https(string url){
        Uri uri;
        return Uri.TryCreate(url,UriKind.Absolute,out uri) && uri.Scheme=="https" &&
               uri.IsDefaultPort && uri.UserInfo.Length==0 && uri.Host.Length!=0;
    }

    void Site(string url){
        string host=Https(url)?new Uri(url).IdnHost:"";
        panel.Title=host=="account.yostar.co.jp"?"Yostar ID":host=="payment.yostar.co.jp"?"充值中心":"外部网页";
        Find<TextBlock>("Caption").Text=panel.Title;
        Find<TextBlock>("Origin").Text=host;
        Find<TextBlock>("Origin").ToolTip=host;
    }

    void Message(string text,bool busy){
        observe.Stop();
        Find<Grid>("PageHost").Visibility=Visibility.Hidden;
        Find<TextBlock>("Notice").Text=text;
        Find<ProgressBar>("Busy").Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        Button("Retry").Visibility=busy?Visibility.Collapsed:Visibility.Visible;
        Button("Forget").IsEnabled=view!=null && !clearing && !initializing;
    }

    async void Select(bool pay){
        if(disposed || !panel.IsVisible || initializing || clearing || popup!=null)return;
        payment=pay;
        Position();
        generation++;
        Message("正在连接官网…",true);
        try {
            if(view==null){
                initializing=true;
                await Initialize();
            }
            if(!panel.IsVisible)return;
            tryLogin=payment && accountReady;
            view.CoreWebView2.Navigate(Home);
        } catch(Exception) { if(!disposed)Failed(); }
        finally {
            initializing=false;
            if(!disposed)Button("Forget").IsEnabled=view!=null;
        }
    }

    async Task Initialize(){
        view=new WebView2{CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=profile}};
        Find<Grid>("PageHost").Children.Add(view);
        await view.EnsureCoreWebView2Async(null);
        if(disposed)return;
        var core=view.CoreWebView2;
        Secure(core);
        core.SourceChanged+=(s,e)=>{if(panel.IsVisible)Site(core.Source);};
        core.NavigationStarting+=(s,e)=>{
            if(e.Cancel || e.Uri=="about:blank")return;
            navigation=e.NavigationId;
            if(observe.IsEnabled)tryLogin=false;
            observe.Stop();
            generation++;
        };
        core.NavigationCompleted+=Loaded;
        core.NewWindowRequested+=OpenPopup;
        core.WindowCloseRequested+=(s,e)=>panel.Dispatcher.InvokeAsync(Dismiss);
        core.ProcessFailed+=(s,e)=>{
            if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited ||
               e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)
                panel.Dispatcher.InvokeAsync(()=>{if(view!=null && view.CoreWebView2==core && !clearing)Failed();});
        };
    }

    static void Secure(CoreWebView2 core){
        var settings=core.Settings;
        settings.AreHostObjectsAllowed=false;
        settings.IsWebMessageEnabled=false;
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
        if(disposed || clearing || !panel.IsVisible || e.NavigationId!=navigation || view==null || view.CoreWebView2!=sender)return;
        var core=(CoreWebView2)sender;
        if(!e.IsSuccess || e.HttpStatusCode>=400){
            if(e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                Message("官网暂时无法打开，请检查网络后重试。",false);
            return;
        }
        if(!Https(core.Source))return;
        Site(core.Source);
        Find<Grid>("PageHost").Visibility=Visibility.Visible;
        view.Focus();
        loginDeadline=DateTime.UtcNow.AddSeconds(10);
        observe.Start();
        if(!payment)Observe();
    }

    void Failed(){
        ResetView();
        Message("内置网页无法启动。\n请检查 Microsoft Edge WebView2 运行时。",false);
    }

    // Only look for public navigation labels. Never inspect form values, tokens or cookies.
    const string PageState=@"(allowLogin => {
        const account = location.origin === 'https://account.yostar.co.jp'
        const pay = location.origin === 'https://payment.yostar.co.jp'
        if (!account && !pay) return
        const labels = [...document.querySelectorAll('button,a,[role=button],span,div,li,p,h1,h2,h3,b,strong')]
        const matches = pattern => labels.filter(n => n.childElementCount < 4 && pattern.test(n.textContent.trim()) &&
            n.getClientRects().length && getComputedStyle(n).visibility === 'visible' &&
            ![...n.children].some(c => pattern.test(c.textContent.trim())))
        if (matches(/^ログアウト$/).length) return 'signed'
        if (account) {
            if (matches(/^(登録\s*[&＆]\s*ログイン|認証コード送信|ログイン)$/).length) return 'guest'
            if (matches(/^(アカウント情報|マイページ|基本情報)$/).length &&
                matches(/^(ゲーム情報|ゲーム連携情報|連携済みゲーム|連携アカウント)$/).length) return 'signed'
            return
        }
        if (!allowLogin || !/^\/(index\/?)?$/.test(location.pathname) || location.search || location.hash) return
        if (document.querySelector('input:focus,dialog[open],[aria-modal=true],input[type=email],input[type=password]')) return
        const items = matches(/^ログイン$/).filter(n => {
            if (n.closest('form,dialog,[role=dialog],button[type=submit]')) return false
            const rect = n.getBoundingClientRect()
            const target = document.elementFromPoint(rect.x + rect.width/2,rect.y + rect.height/2)
            return rect.top >= 0 && rect.top < 130 && n.contains(target) &&
                (n.closest('header,nav,[role=banner],a,button,[role=button]') || getComputedStyle(n).cursor === 'pointer')
        })
        if (items.length === 1) {
            items[0].click()
            return 'opened'
        }
    })";

    async void Observe(){
        if(observing || view==null || popup!=null)return;
        int current=generation;
        observing=true;
        try {
            var core=view.CoreWebView2;
            if(!Https(core.Source))return;
            var host=new Uri(core.Source).IdnHost;
            bool attempt=tryLogin && DateTime.UtcNow<loginDeadline;
            if(host!="account.yostar.co.jp" && (host!="payment.yostar.co.jp" || !attempt)){
                if(host=="payment.yostar.co.jp")tryLogin=false;
                return;
            }
            string result=await core.ExecuteScriptAsync(PageState+(attempt?"(true)":"(false)"));
            if(current!=generation || !panel.IsVisible)return;
            if(result=="\"opened\""){tryLogin=false;return;}
            if(result!="\"signed\"" && result!="\"guest\"")return;
            tryLogin=false;
            bool signed=result=="\"signed\"";
            if(accountReady==signed)return;
            accountReady=signed;
            state(signed);
        } catch(InvalidOperationException) { observe.Stop(); }
        catch(System.Runtime.InteropServices.COMException) { observe.Stop(); }
        finally { observing=false; }
    }

    // Keep OAuth and payment popups in the same environment, including window.opener.
    async void OpenPopup(object sender,CoreWebView2NewWindowRequestedEventArgs e){
        e.Handled=true;
        if(popup!=null || !panel.IsVisible || clearing || (!Https(e.Uri) && e.Uri!="about:blank"))return;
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
                core.SourceChanged+=(s,args)=>dialog.Title=Https(core.Source)?new Uri(core.Source).IdnHost:"";
                core.NewWindowRequested+=(s,args)=>args.Handled=true;
                core.WindowCloseRequested+=(s,args)=>dialog.Dispatcher.InvokeAsync(dialog.Close);
                e.NewWindow=core;
            } catch(Exception) {
                if(dialog==popup)dialog.Close();
            }
        }
    }

    async void Forget(){
        if(view==null || initializing || clearing || popup!=null)return;
        if(MessageBox.Show(panel,"清除启动器内日本 Yostar ID 和充值中心的登录数据？游戏和默认浏览器不受影响。",
            "清除本机登录",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
        await ClearSession();
    }

    async Task ClearSession(){
        clearing=true;
        generation++;
        Message("正在清除本机登录…",true);
        try {
            var core=view.CoreWebView2;
            var blank=new TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> ready=(s,e)=>{
                if(core.Source=="about:blank")blank.TrySetResult(e.IsSuccess);
            };
            core.NavigationCompleted+=ready;
            try {
                core.Stop();
                core.Navigate("about:blank");
                if(await Task.WhenAny(blank.Task,Task.Delay(5000))!=blank.Task || !blank.Task.Result)
                    throw new InvalidOperationException();
            } finally {core.NavigationCompleted-=ready;}
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile);
            accountReady=false;
            state(false);
            ResetView();
        } catch(Exception) {
            Message("未能清除登录数据。请重新打开官网，确认登录状态。",false);
            return;
        } finally {clearing=false;Button("Forget").IsEnabled=view!=null;}
        Dismiss();
    }

    void Dismiss(){
        if(clearing || disposed)return;
        generation++;
        observe.Stop();
        if(popup!=null)popup.Close();
        panel.Hide();
        // Reuse the same tab, including its per-origin session storage, without
        // leaving an account or checkout document running behind the launcher.
        if(view!=null && !initializing){
            try { view.CoreWebView2.Navigate("about:blank"); }
            catch(Exception){ResetView();}
        }
    }

    void ResetView(){
        observe.Stop();
        generation++;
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
