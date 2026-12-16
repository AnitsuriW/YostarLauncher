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
    string googleAuthId,googleAuthUrl,googleOriginalUrl;
    bool allowInAppGoogleOnce;
    internal Action<string> OpenExternalBrowser=url=>Store.Open(url);
    internal Func<string> ReadClipboardText=()=>{
        for(int i=0;i<4;i++){
            try { return Clipboard.ContainsText()?Clipboard.GetText():""; }
            catch(Exception){ System.Threading.Thread.Sleep(35); }
        }
        return null;
    };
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
        ApplyYostarIdLocalization();
        host.Children.Add(panel);
        owner.LocationChanged+=PositionPage;
        owner.StateChanged+=PositionPage;
        Find<Grid>("PageHost").LayoutUpdated+=PositionPage;
        Find<Grid>("PageHost").IsVisibleChanged+=(s,e)=>PositionPage(s,EventArgs.Empty);
        Button("ClosePage").Click+=(s,e)=>Dismiss();
        Button("Reload").Click+=(s,e)=>Select();
        Button("Retry").Click+=(s,e)=>Select();
        Button("Finished").Click+=(s,e)=>CheckIdentity(true);
        Button("PasteGoogleUrl").Click+=(s,e)=>PasteExternalGoogleCallback();
        Button("SubmitGoogleUrl").Click+=(s,e)=>SubmitExternalGoogleCallback(Find<TextBox>("GoogleCallbackInput").Text);
        Button("ReopenGoogle").Click+=(s,e)=>{if(!String.IsNullOrEmpty(googleAuthUrl))OpenExternalGoogleBrowser(googleAuthUrl);};
        Button("UseInAppGoogle").Click+=(s,e)=>FallbackToInAppGoogle();
        Button("CancelGoogle").Click+=(s,e)=>CancelExternalGoogleAuth(true);
        Find<TextBox>("GoogleCallbackInput").KeyDown+=(s,e)=>{
            if(e.Key==Key.Enter){
                e.Handled=true;
                SubmitExternalGoogleCallback(Find<TextBox>("GoogleCallbackInput").Text);
            }
        };
    }

    void ApplyYostarIdLocalization(){
        panel.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,L.UiFont);
        panel.Language=L.UiLanguage;
        var close=Button("ClosePage");
        close.ToolTip=L.T("关闭 (Esc)","閉じる (Esc)","Close (Esc)");
        System.Windows.Automation.AutomationProperties.SetName(close,L.Close);
        var reload=Button("Reload");
        string reloadLabel=L.T("重新加载","再読み込み","Reload");
        reload.ToolTip=reloadLabel;
        System.Windows.Automation.AutomationProperties.SetName(reload,reloadLabel);
        Button("Finished").Content=L.T("已完成验证","認証完了","Done");
        Button("Retry").Content=reloadLabel;
        Find<TextBlock>("GoogleAuthTitle").Text=L.T("已在默认浏览器打开 Google 授权","既定のブラウザで Google 認証を開きました","Opened Google Sign-In in Browser");
        Find<TextBlock>("GoogleAuthDesc").Text=L.T(
            "1. 在系统浏览器点选已登录的 Google 账号，直到显示「認証完了」。\n2. 复制浏览器地址栏完整链接（Ctrl+L → Ctrl+C），再点击下方按钮完成登录。",
            "1. ブラウザで Google アカウントを選択し、「認証完了」画面が表示されるまで進めます。\n2. アドレスバーの URL をコピー（Ctrl+L → Ctrl+C）し、下のボタンを押してログインします。",
            "1. Choose your Google account in the browser until \"認証完了\" appears.\n2. Copy the full address bar URL (Ctrl+L → Ctrl+C), then click below to sign in.");
        Button("PasteGoogleUrl").Content=L.T("读取剪贴板并完成登录","クリップボードから読み取ってログイン","Paste from Clipboard & Sign In");
        Find<TextBox>("GoogleCallbackInput").ToolTip=L.T(
            "也可以直接把浏览器「認証完了」页面的完整链接粘贴到这里后按回车",
            "「認証完了」ページの URL をここに貼り付けて Enter キーを押すこともできます",
            "Or paste the full URL from the \"認証完了\" page here and press Enter");
        Button("SubmitGoogleUrl").Content=L.T("提交","送信","Submit");
        Button("ReopenGoogle").Content=L.T("重新打开浏览器","ブラウザをもう一度開く","Reopen Browser");
        Button("UseInAppGoogle").Content=L.T("改用内置窗口登录","内蔵ウィンドウでログイン","Use Built-in Window");
        Button("CancelGoogle").Content=L.T("取消返回","キャンセル","Cancel");
    }

    void LoginHint(string message){
        Find<TextBlock>("Instruction").Text=message;
        Find<Border>("Context").Visibility=String.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
    }

    // Keep a single browser session attached to the launcher's page slot.
    public Task<AccountData> OpenLoginAsync(){
        if(disposed || IsOpen)throw new InvalidOperationException();
        Find<TextBlock>("Origin").Text="account.yostar.co.jp";
        Message(L.T("正在连接 Yostar ID 中心…","Yostar ID センターに接続中…","Connecting to Yostar ID Center…"),true);
        completion=new TaskCompletionSource<AccountData>(TaskCreationOptions.RunContinuationsAsynchronously);
        panel.Visibility=Visibility.Visible;
        Button("ClosePage").Focus();
        panel.Dispatcher.InvokeAsync(Select,DispatcherPriority.Loaded);
        return completion.Task;
    }

    void Message(string text,bool busy){
        CancelExternalGoogleAuth(false);
        LoginHint("");
        Find<Grid>("PageHost").Visibility=Visibility.Hidden;
        Find<TextBlock>("Notice").Text=text;
        Find<ProgressBar>("Busy").Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        Button("Retry").Visibility=busy?Visibility.Collapsed:Visibility.Visible;
        Button("Finished").IsEnabled=false;
    }

    internal static bool TryBuildExternalGoogleAuthUrl(string uri,out string externalUrl,out string authId){
        externalUrl=null;
        authId=null;
        if(!Official(uri))return false;
        var parsed=new Uri(uri);
        if(!String.Equals(parsed.AbsolutePath,"/api/user/third/auth",StringComparison.OrdinalIgnoreCase))return false;
        string channel=null,action=null,existingAuthId=null;
        foreach(string part in parsed.Query.TrimStart('?').Split(new[]{'&'},StringSplitOptions.RemoveEmptyEntries)){
            int eq=part.IndexOf('=');
            string k=Uri.UnescapeDataString(eq>=0?part.Substring(0,eq):part);
            string v=eq>=0?Uri.UnescapeDataString(part.Substring(eq+1).Replace('+',' ')):"";
            if(String.Equals(k,"channel",StringComparison.OrdinalIgnoreCase))channel=v;
            else if(String.Equals(k,"action",StringComparison.OrdinalIgnoreCase))action=v;
            else if(String.Equals(k,"authId",StringComparison.OrdinalIgnoreCase))existingAuthId=v;
        }
        if(channel!="google" || action!="third_login" || !String.IsNullOrEmpty(existingAuthId))return false;
        authId=Guid.NewGuid().ToString("D");
        externalUrl=parsed.GetLeftPart(UriPartial.Authority)
            +"/api/user/third/auth?channel=google&action=third_login&path=/google&authId="
            +Uri.EscapeDataString(authId);
        return true;
    }

    static string UnescapePart(string text){
        if(String.IsNullOrEmpty(text))return "";
        try { return Uri.UnescapeDataString(text); }
        catch(UriFormatException) { return text; }
    }

    static void ParseGoogleQueryParts(string rawQuery,out string token,out string channel,out string authId){
        token="";
        channel="";
        authId="";
        foreach(string part in rawQuery.Split(new[]{'&'},StringSplitOptions.RemoveEmptyEntries)){
            int eq=part.IndexOf('=');
            string k=UnescapePart(eq>=0?part.Substring(0,eq):part);
            string v=eq>=0?UnescapePart(part.Substring(eq+1)):"";
            if(String.Equals(k,"oauthToken",StringComparison.OrdinalIgnoreCase))token=v;
            else if(String.Equals(k,"channel",StringComparison.OrdinalIgnoreCase))channel=v;
            else if(String.Equals(k,"authId",StringComparison.OrdinalIgnoreCase))authId=v;
        }
    }

    static void ParseGoogleQuery(string query,out string token,out string channel,out string authId){
        token="";
        channel="";
        authId="";
        if(String.IsNullOrEmpty(query))return;
        string trimmed=query.TrimStart('?');
        ParseGoogleQueryParts(trimmed,out token,out channel,out authId);
        if(String.IsNullOrEmpty(token) &&
           (trimmed.IndexOf("%3D",StringComparison.OrdinalIgnoreCase)>=0 ||
            trimmed.IndexOf("%26",StringComparison.OrdinalIgnoreCase)>=0)){
            string decoded=UnescapePart(trimmed);
            if(decoded!=trimmed)ParseGoogleQueryParts(decoded.TrimStart('?'),out token,out channel,out authId);
        }
    }

    internal static bool TryParseExternalGoogleCallback(string raw,string expectedAuthId,out string callbackUrl,out string error){
        callbackUrl=null;
        error=null;
        string cleaned=(raw??"").Trim().Trim('"','\'','<','>');
        if(cleaned.Length==0){error="empty";return false;}
        Uri parsed;
        if(!Uri.TryCreate(cleaned,UriKind.Absolute,out parsed) || !Official(cleaned) ||
           !String.Equals(parsed.AbsolutePath.TrimEnd('/'),"/google",StringComparison.OrdinalIgnoreCase)){
            error="invalid_url";
            return false;
        }
        string token,channel,authId;
        ParseGoogleQuery(parsed.Query,out token,out channel,out authId);
        if(!String.IsNullOrEmpty(expectedAuthId) && !String.Equals(authId,expectedAuthId,StringComparison.OrdinalIgnoreCase)){
            error="mismatch";
            return false;
        }
        if(String.IsNullOrWhiteSpace(token) || token.Length>4096 || token.IndexOfAny(new[]{'\r','\n','\0'})>=0){
            error="missing_token";
            return false;
        }
        if(!String.IsNullOrEmpty(channel) && !String.Equals(channel,"google",StringComparison.OrdinalIgnoreCase)){
            error="invalid_url";
            return false;
        }
        callbackUrl=Store.Account.TrimEnd('/')+"/login?action=third_login&channel=google&oauthToken="+Uri.EscapeDataString(token);
        return true;
    }

    void ShowGoogleError(string message){
        var err=Find<TextBlock>("GoogleAuthError");
        err.Text=message??"";
        err.Visibility=String.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
    }

    void OpenExternalGoogleBrowser(string url){
        try {
            OpenExternalBrowser(url);
        } catch(Exception) {
            ShowGoogleError(L.T(
                "无法自动拉起系统默认浏览器，请确认默认浏览器设置后点「重新打开浏览器」，或改用内置窗口登录。",
                "既定のブラウザを開けませんでした。設定を確認して「ブラウザをもう一度開く」を押すか、内蔵ウィンドウをお試しください。",
                "Could not open your default browser. Check default browser settings or use the built-in window."));
        }
    }

    void CancelExternalGoogleAuth(bool restorePage){
        googleAuthId=null;
        googleAuthUrl=null;
        googleOriginalUrl=null;
        Find<TextBox>("GoogleCallbackInput").Text="";
        ShowGoogleError("");
        Find<StackPanel>("GoogleAuthBox").Visibility=Visibility.Collapsed;
        if(restorePage && !disposed && IsOpen && loaded){
            Find<Grid>("PageHost").Visibility=Visibility.Visible;
            Button("Finished").IsEnabled=true;
            PositionPage(null,EventArgs.Empty);
            if(view!=null)view.Focus();
        }
    }

    void StartExternalGoogleAuth(string originalUrl,string extUrl,string authId){
        googleOriginalUrl=originalUrl;
        googleAuthId=authId;
        googleAuthUrl=extUrl;
        Find<TextBox>("GoogleCallbackInput").Text="";
        ShowGoogleError("");
        Find<Grid>("PageHost").Visibility=Visibility.Hidden;
        PositionPage(null,EventArgs.Empty);
        Button("Finished").IsEnabled=false;
        Find<StackPanel>("GoogleAuthBox").Visibility=Visibility.Visible;
        Button("PasteGoogleUrl").Focus();
        OpenExternalGoogleBrowser(extUrl);
    }

    void PasteExternalGoogleCallback(){
        string text=ReadClipboardText();
        if(text==null){
            ShowGoogleError(L.T(
                "无法读取剪贴板，请直接把链接粘贴到下方输入框后点「提交」。",
                "クリップボードを読み取れませんでした。下の入力欄に URL を貼り付けて送信してください。",
                "Could not access clipboard. Paste the URL into the box below and click Submit."));
            return;
        }
        if(String.IsNullOrWhiteSpace(text)){
            ShowGoogleError(L.T(
                "剪贴板为空，请先在浏览器「認証完了」页面按 Ctrl+L、Ctrl+C 复制完整地址栏。",
                "クリップボードが空です。「認証完了」ページで Ctrl+L → Ctrl+C を押して URL をコピーしてください。",
                "Clipboard is empty. Copy the full URL on the \"認証完了\" page (Ctrl+L, Ctrl+C)."));
            return;
        }
        SubmitExternalGoogleCallback(text);
    }

    void SubmitExternalGoogleCallback(string raw){
        if(disposed || !IsOpen || view==null)return;
        string callbackUrl,err;
        if(!TryParseExternalGoogleCallback(raw,googleAuthId,out callbackUrl,out err)){
            if(err=="empty")
                ShowGoogleError(L.T(
                    "请先复制或粘贴浏览器「認証完了」页面的完整链接。",
                    "ブラウザの「認証完了」ページの URL をコピーまたは貼り付けてください。",
                    "Please copy or paste the full URL from the \"認証完了\" page."));
            else if(err=="mismatch")
                ShowGoogleError(L.T(
                    "该链接属于旧的授权会话，请复制本次「認証完了」页面的地址栏链接，或点「重新打开浏览器」。",
                    "古い認証セッションの URL です。今回の「認証完了」ページの URL をコピーするか、もう一度ブラウザを開いてください。",
                    "This URL belongs to an older session. Copy the URL from the latest \"認証完了\" page or reopen the browser."));
            else if(err=="missing_token")
                ShowGoogleError(L.T(
                    "链接中未包含授权凭证，请确认浏览器已显示「認証完了」后再复制完整地址栏。",
                    "URL に認証トークンが含まれていません。「認証完了」画面が表示されてから全文をコピーしてください。",
                    "No auth token found in URL. Ensure \"認証完了\" is shown and copy the full address bar."));
            else
                ShowGoogleError(L.T(
                    "链接无效：请复制 account.yostar.co.jp/google?...（認証完了）页面的完整地址栏。",
                    "無効な URL です：account.yostar.co.jp/google?...（認証完了）のアドレスバー全文をコピーしてください。",
                    "Invalid URL: copy the full URL from the account.yostar.co.jp/google?... page."));
            return;
        }
        Find<TextBox>("GoogleCallbackInput").Text="";
        Message(L.T("正在完成 Yostar ID 登录…","Yostar ID ログインを完了しています…","Completing Yostar ID sign-in…"),true);
        view.CoreWebView2.Navigate(callbackUrl);
    }

    void FallbackToInAppGoogle(){
        if(disposed || !IsOpen || view==null)return;
        string target=!String.IsNullOrEmpty(googleOriginalUrl)?googleOriginalUrl:Store.Account;
        Message(L.T("正在内置窗口打开 Google 登录…","内蔵ウィンドウで Google ログインを開いています…","Opening Google sign-in in built-in window…"),true);
        allowInAppGoogleOnce=true;
        view.CoreWebView2.Navigate(target);
    }

    async void Select(){
        if(disposed || !IsOpen || initializing || popup!=null)return;
        allowInAppGoogleOnce=false;
        Message(L.T("正在连接 Yostar ID 中心…","Yostar ID センターに接続中…","Connecting to Yostar ID Center…"),true);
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
            string extUrl,authId;
            if(IsOpen && !allowInAppGoogleOnce && TryBuildExternalGoogleAuthUrl(e.Uri,out extUrl,out authId)){
                e.Cancel=true;
                StartExternalGoogleAuth(e.Uri,extUrl,authId);
                return;
            }
            allowInAppGoogleOnce=false;
            CancelExternalGoogleAuth(false);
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
                Message(L.T("官网暂时无法打开，请检查网络后重试。","公式サイトを開けませんでした。ネットワークを確認して再試行してください。","Unable to open official site. Check your network and retry."),false);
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
        Message(L.T("无法加载 Yostar ID 面板，请检查 Microsoft Edge WebView2 运行时。","Yostar ID パネルを読み込めません。Microsoft Edge WebView2 ランタイムを確認してください。","Failed to load Yostar ID panel. Check Microsoft Edge WebView2 Runtime."),false);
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
                LoginHint(result.error=="guest"
                    ? L.T("请先完成邮箱验证。","先に認証を完了してください。","Please complete verification first.")
                    : L.T("资料读取失败，请点「已完成验证」重试。","情報の読み込みに失敗しました。「認証完了」を押して再試行してください。","Failed to read profile. Click Done to retry."));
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
        string extUrl,authId;
        if(IsOpen && !allowInAppGoogleOnce && TryBuildExternalGoogleAuthUrl(e.Uri,out extUrl,out authId)){
            StartExternalGoogleAuth(e.Uri,extUrl,authId);
            return;
        }
        allowInAppGoogleOnce=false;
        if(popup!=null || !IsOpen || (!Https(e.Uri) && e.Uri!="about:blank"))return;
        using(var wait=e.GetDeferral()){
            var child=new WebView2();
            var dialog=new Window{Owner=owner,Title=Https(e.Uri)?new Uri(e.Uri).IdnHost:"",ShowInTaskbar=false,Content=child,
                Background=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(25,25,29)),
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
        allowInAppGoogleOnce=false;
        CancelExternalGoogleAuth(false);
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
