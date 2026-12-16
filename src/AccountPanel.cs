using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Media;

namespace YostarDesktop {
 internal sealed partial class Desktop {
    Grid accountPanel;
    YostarId yostar;
    AccountSection section;
    AccountGame selectedGame;
    AccountDevice reviewedDevice;
    string nickname,copiedTransfer;
    bool busy,mutating,accountRail;
    readonly SemaphoreSlim accountRequests=new SemaphoreSlim(1,1);
    bool CanSwitchAccountGame {get{return accountRail && !mutating && Stack("Games").IsHitTestVisible && accountPanel.IsEnabled;}}
    int revision;
    const string AccountGuest="登录已失效，请重新验证。";
    T Part<T>(string name) where T:class {return (T)accountPanel.FindName(name);}
    Button Command(string name){return Part<Button>(name);}
    TextBlock AccountText(string name){return Part<TextBlock>(name);}
    void Visible(string name,bool yes){Part<UIElement>(name).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    bool IsOpen(string name){return Part<UIElement>(name).Visibility==Visibility.Visible;}
    void On(string name,Action action){Command(name).Click+=(s,e)=>action();}

    void InitAccount(){
        if(accountPanel!=null)return;
        using(var input=File.OpenRead(Src("AccountPanel.xaml")))accountPanel=(Grid)XamlReader.Load(input);
        Get<Border>("AccountShade").Child=accountPanel;
        Part<Image>("Brand").Source=sidebarLogo;
        Part<Border>("Backdrop").MouseLeftButtonDown+=(s,e)=>{if(!mutating && (yostar==null || !yostar.IsOpen))CloseAccount();};
        Part<Border>("Dim").MouseLeftButtonDown+=(s,e)=>AccountBack();
        On("Close",CloseAccount);
        On("Back",AccountBack);
        On("Personal",()=>LoadSection(AccountSection.Player));
        On("Devices",()=>LoadSection(AccountSection.Devices));
        On("Transfers",()=>LoadSection(AccountSection.Transfers));
        InitGacha();
        InitStellaGacha();
        On("Refresh",()=>{if(stellaGachaMode)RefreshStellaGacha();else if(section==AccountSection.Gacha)RefreshGacha();else LoadSection(section);});
        On("SignOut",SignOut);
        On("Verify",VerifyAccount);
        On("CardClose",AccountBack);
        On("Copy",CopyTransfer);
        On("Reissue",()=>ShowConfirmation(null));
        On("Cancel",AccountBack);
        On("Continue",ConfirmAction);
        Get<Grid>("Scene").SizeChanged+=(s,e)=>{
            if(accountRail)PositionDrawer();
            if(IsOpen("AccountMenu"))PositionMenu();
        };
        Get<Grid>("Layout").SizeChanged+=(s,e)=>{if(accountRail)PositionDrawer();};
        window.Closed+=(s,e)=>{revision++;if(yostar!=null)yostar.Dispose();};
    }

    void SetNickname(string value){
        nickname=value;
        Text("LoginLabel").Text=value==null?"ログイン":String.IsNullOrWhiteSpace(value)?"Yostar ID":value;
        Show("LoginDot",value!=null);
        string tip=value==null?"登录 Yostar ID":Text("LoginLabel").Text+" · 个人中心";
        Btn("Login").ToolTip=tip;
        System.Windows.Automation.AutomationProperties.SetName(Btn("Login"),tip);
    }

    void OpenAccount(){
        if(closing || busy || mutating)return;
        InitAccount();
        if(nickname==null){Welcome("");return;}
        DisplayAccount(true);
        PositionMenu();
        Part<Border>("AccountMenu").Focus();
    }

    void PositionMenu(){
        var scene=Get<Grid>("Scene");
        var login=Btn("Login");
        Point p=login.TranslatePoint(new Point(0,login.ActualHeight),scene);
        double offset=Get<Border>("AccountShade").Margin.Left;
        Part<Border>("AccountMenu").Margin=new Thickness(Math.Max(8,Math.Min(p.X,scene.ActualWidth-204)-offset),p.Y+7,0,0);
    }

    // Leave the launcher's existing game buttons outside the account overlay.
    void PositionDrawer(){
        var layout=Get<Grid>("Layout");
        double edge=(Get<Grid>("Scene").ActualWidth-layout.ActualWidth)/2+layout.ColumnDefinitions[0].ActualWidth;
        Get<Border>("AccountShade").Margin=new Thickness(accountRail?Math.Max(0,edge):0,0,0,0);
    }

    // Disable interaction during confirmation without applying the disabled button style.
    void LockGames(bool locked){
        var buttons=Stack("Games");
        buttons.IsHitTestVisible=!locked;
        KeyboardNavigation.SetTabNavigation(buttons,locked?KeyboardNavigationMode.None:KeyboardNavigationMode.Continue);
    }

    void DisplayAccount(bool menu){
        accountRail=true;
        var stage=Get<Grid>("StageFrame");
        stage.IsHitTestVisible=false;
        KeyboardNavigation.SetTabNavigation(stage,KeyboardNavigationMode.None);
        Btn("Options").IsHitTestVisible=Btn("Options").IsTabStop=false;
        stage.Effect=menu?null:(System.Windows.Media.Effects.Effect)window.FindResource("Frost");
        LockGames(false);
        PositionDrawer();
        Part<Border>("Backdrop").Background=menu?Brushes.Transparent:BrushOf("#64000000");
        Visible("AccountMenu",menu);
        Visible("Drawer",!menu);
        Visible("Modal",false);
        Part<Border>("Drawer").IsEnabled=true;
        Show("AccountShade",true);
    }

    void Feedback(string message){
        AccountText("Feedback").Text=message;
        Visible("Feedback",!String.IsNullOrEmpty(message));
    }

    void Welcome(string message){
        section=AccountSection.Identity;
        DisplayAccount(false);
        foreach(string name in new[]{"Profile","Back","Refresh"})Visible(name,false);
        Visible("Welcome",true);
        AccountText("Title").Text="";
        Feedback(message);
        Command("Verify").Focus();
    }

    void ConfirmMessage(string message){
        AccountText("ConfirmError").Text=message;
        Visible("ConfirmError",!String.IsNullOrEmpty(message));
    }

    void AccountBack(){
        if(!accountPanel.IsEnabled || mutating)return;
        if(yostar!=null && yostar.IsOpen){yostar.Dismiss();return;}
        if(section==AccountSection.Gacha && GachaPools.IsDropDownOpen){GachaPools.IsDropDownOpen=false;return;}
        if(IsOpen("Modal") && IsOpen("Confirmation"))CloseConfirmation();
        else if(stellaGachaMode && stellaFromDirect)CloseAccount();
        else if(!IsOpen("AccountMenu") && (section==AccountSection.Devices || section==AccountSection.Transfers ||
                section==AccountSection.Gacha))LoadSection(AccountSection.Player);
        else CloseAccount();
    }

    void CloseAccount(){
        revision++;
        if((busy || mutating) && accountPanel.IsEnabled && yostar!=null)yostar.CancelRead();
        busy=mutating=accountRail=false;
        ClearRows();
        Visible("AccountMenu",false);
        Visible("Modal",false);
        Show("AccountShade",false);
        Get<Grid>("StageFrame").IsHitTestVisible=true;
        KeyboardNavigation.SetTabNavigation(Get<Grid>("StageFrame"),KeyboardNavigationMode.Continue);
        Btn("Options").IsHitTestVisible=Btn("Options").IsTabStop=true;
        Get<Grid>("StageFrame").Effect=null;
        LockGames(false);
        Btn("Login").Focus();
    }

    void ClearRows(){
        ClearGacha();
        Part<StackPanel>("Items").Children.Clear();
        foreach(string name in new[]{"Nickname","Summary","GameTitle","UserId","TransferTitle","TransferCode","ConfirmHint","GuideNote","ConfirmError","TransferNote"})
            AccountText(name).Text="";
        Visible("Confirmation",false);
        Visible("ConfirmError",false);
        Part<Border>("DeviceBadge").Child=null;
        Part<Border>("GameIcon").Background=null;
        Part<Border>("TransferIcon").Child=null;
        selectedGame=null;
        reviewedDevice=null;
    }

    async Task<AccountData> ShowLogin(){
        busy=true;
        LockGames(true);
        Visible("Modal",false);
        Visible("Drawer",false);
        try {
            return await yostar.OpenLoginAsync();
        } finally {
            busy=false;
            LockGames(false);
            Visible("Drawer",true);
            Part<Border>("Drawer").IsEnabled=true;
        }
    }

    async void VerifyAccount(){
        if(check || busy || mutating)return;
        try {
            if(yostar==null){
                var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                         "YostarLauncher","YostarID-JP");
                yostar=new YostarId(window,accountPanel,Src("YostarId.xaml"),profile);
            }
            var result=await ShowLogin();
            if(result==null){Command("Verify").Focus();return;}
            SetNickname(result.nickname);
            CloseAccount();
        } catch(Exception){Feedback("无法打开 Yostar ID 验证面板，请检查 WebView2 运行时。");}
    }

    async void SignOut(){
        if(busy || mutating)return;
        if(!check && MessageBox.Show(window,"清除启动器保存的官网会话和本次显示的资料？游戏和外部浏览器不受影响。",
            "退出登录",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        busy=true;
        accountPanel.IsEnabled=false;
        try {
            if(!check)await yostar.ClearSession();
            SetNickname(null);
            CloseAccount();
        } catch(Exception){
            if(window.IsVisible)Warn("清除会话失败，请重试或在官网退出登录。");
        } finally {busy=false;accountPanel.IsEnabled=true;}
    }

    async void LoadSection(AccountSection page,string successNotice=null,string failureNotice=null){
        // A game switch out of Arknights leaves its exclusive history view.
        if(page==AccountSection.Gacha)page=AccountSection.Player;
        if(mutating)return;
        int request=++revision;
        var game=active;
        if(busy && yostar!=null)yostar.CancelRead();
        busy=true;
        section=page;
        bool player=page==AccountSection.Player;
        DisplayAccount(false);
        ClearRows();
        Visible("Welcome",false);
        Visible("Profile",true);
        Visible("Manage",player);
        Visible("Gacha",player && (game.accountKey=="ark" || game.accountKey=="nova" || game.accountKey=="azurpro"));
        Visible("Back",!player);
        Visible("Refresh",true);
        Visible("Loading",true);
        Command("Refresh").IsEnabled=false;
        Part<StackPanel>("Manage").IsEnabled=false;
        AccountText("Title").Text=player?"个人中心":page==AccountSection.Devices?"デバイス管理":"引継ぎコード管理";
        Part<Border>("GameIcon").Background=new ImageBrush(Store.Image(Path.Combine(game.Assets,"icon.png"))){Stretch=Stretch.UniformToFill};
        AccountText("GameTitle").Text=game.jp;
        AccountText("Nickname").Text=nickname;
        AccountText("Summary").Text="正在读取账号资料…";
        Feedback("");
        Part<ScrollViewer>("ListScroll").ScrollToTop();
        Command("Close").Focus();

        // A shared tab can process only one read at a time. Drop superseded requests
        // before issuing a read and again before applying its response to the panel.
        await accountRequests.WaitAsync();
        try {
            if(request!=revision || game!=active)return;
            AccountData result=check?TestPlayer(game.accountKey):await yostar.Read(page,game.accountKey);
            if(request!=revision || game!=active)return;
            if(result.error=="guest"){
                SetNickname(null);
                Welcome(AccountGuest);
                return;
            }
            if(result.error!=null){
                AccountText("Summary").Text="暂时无法读取资料";
                Feedback(failureNotice??"请检查网络后刷新，或重新登录 Yostar ID。");
                return;
            }
            SetNickname(result.nickname);
            AccountText("Nickname").Text=String.IsNullOrWhiteSpace(nickname)?"—":nickname;
            RenderAccount(result.game);
            if(!String.IsNullOrEmpty(successNotice) && selectedGame!=null)Feedback(successNotice);
        } catch(Exception) {
            if(request==revision){
                AccountText("Summary").Text="资料读取失败，请刷新后重试。";
                if(!String.IsNullOrEmpty(failureNotice))Feedback(failureNotice);
            }
        } finally {
            accountRequests.Release();
            if(request==revision){
                busy=false;
                Visible("Loading",false);
                Command("Refresh").IsEnabled=true;
            }
        }
    }

    static TextBlock RowText(string text,double size,string color){
        return new TextBlock{Text=text,FontSize=size,Foreground=BrushOf(color),TextTrimming=TextTrimming.CharacterEllipsis,
            VerticalAlignment=VerticalAlignment.Center,ToolTip=text};
    }
    static void PlayerField(StackPanel facts,string label,string value){
        if(String.IsNullOrWhiteSpace(value))return;
        var row=new DockPanel();
        var key=RowText(label,13,"#AFAFBC");
        key.Width=146;
        row.Children.Add(key);
        var detail=RowText(value,15,"#F5F5FA");
        detail.TextAlignment=TextAlignment.Right;
        detail.FontWeight=FontWeights.SemiBold;
        row.Children.Add(detail);
        double divider=facts.Children.Count==0?0:1;
        facts.Children.Add(new Border{Child=row,Padding=new Thickness(0,16,0,16),
            BorderBrush=BrushOf("#3A3A42"),BorderThickness=new Thickness(0,divider,0,0)});
    }

    void RenderAccount(AccountGame game){
        var summary=AccountText("Summary");
        var items=Part<StackPanel>("Items").Children;
        if(game==null || game.key!=active.accountKey || String.IsNullOrWhiteSpace(game.uid)){
            summary.Text="此 Yostar ID 暂无该游戏的角色资料。";
            return;
        }
        bool player=section==AccountSection.Player;
        if(!player && !game.active){
            summary.Text=section==AccountSection.Devices?"当前游戏暂不支持设备管理。":"当前游戏暂不支持引继码管理。";
            return;
        }
        selectedGame=game;
        if(section==AccountSection.Devices){
            var devices=game.devices??new AccountDevice[0];
            summary.Text="UID  "+game.uid+"     ·     "+game.deviceCount+" 台设备"+
                (game.deviceCount>devices.Length?"（显示前 "+devices.Length+" 台）":"");
            if(devices.Length==0)items.Add(RowText("暂无登录设备",14,"#C0C0CB"));
            foreach(var device in devices)items.Add(DeviceRow(device));
            return;
        }
        summary.Text="プレイヤー情報";
        var facts=new StackPanel();
        PlayerField(facts,"ニックネーム",game.name);
        PlayerField(facts,"ゲームユーザーID",game.uid);
        PlayerField(facts,"レベル",game.level);
        PlayerField(facts,"サーバー",game.server);
        PlayerField(facts,"三麻段位",game.level3);
        PlayerField(facts,"四麻段位",game.level4);
        items.Add(new Border{Child=facts,Background=BrushOf("#27272D"),CornerRadius=new CornerRadius(12),
            Padding=new Thickness(18,2,18,2)});
        if(player)Part<StackPanel>("Manage").IsEnabled=true;
        else ShowTransfer();
    }

    FrameworkElement DeviceIcon(string type){
        string platform=(type??"").Trim().ToLowerInvariant();
        if(platform=="windows")platform="pc";
        if(platform=="browser")platform="web";
        if(platform=="iphone" || platform=="ipad")platform="ios";
        var art=accountPanel.TryFindResource("device-"+platform) as DrawingImage;
        if(art!=null)return new Image{Source=art,Width=32,Height=32,Margin=new Thickness(0,0,14,0)};
        var icon=RowText("\uE772",21,"#DDDDDD");
        icon.FontFamily=new FontFamily("Segoe MDL2 Assets");
        icon.Width=46;
        return icon;
    }

    static string DeviceName(AccountDevice device){
        string name=String.Join(" · ",new[]{device.type,device.model}.Where(v=>!String.IsNullOrEmpty(v)).Distinct());
        return name.Length==0?"デバイス":name;
    }
    static string LastLogin(AccountDevice device){
        return device.last>0?DateTimeOffset.FromUnixTimeSeconds(device.last).ToLocalTime().ToString("yyyy/MM/dd  HH:mm"):"—";
    }
    Border DeviceRow(AccountDevice device){
        var row=new DockPanel();
        row.Children.Add(DeviceIcon(device.type));
        var stack=new StackPanel();
        string name=DeviceName(device);
        stack.Children.Add(RowText(name,14,"#F5F5F8"));
        string last=LastLogin(device);
        var date=RowText("最終ログイン   "+last,12,"#B0B0BB");
        date.Margin=new Thickness(0,4,0,0);
        stack.Children.Add(date);
        string target=name+"  ·  "+last+"（本地时间）";
        var remove=ButtonFor("削除","删除设备 "+target,()=>ShowConfirmation(device));
        remove.IsEnabled=!String.IsNullOrWhiteSpace(device.id) && !String.IsNullOrWhiteSpace(device.deviceId);
        remove.Foreground=BrushOf("#FF9288");
        remove.Background=BrushOf("#403037");
        remove.Padding=new Thickness(13,6,13,6);
        remove.Margin=new Thickness(10,0,0,0);
        remove.VerticalAlignment=VerticalAlignment.Center;
        DockPanel.SetDock(remove,Dock.Right);
        row.Children.Add(remove);
        row.Children.Add(stack);
        return new Border{Child=row,Padding=new Thickness(16,12,16,12),Margin=new Thickness(0,0,0,8),
            Background=BrushOf("#27272D"),CornerRadius=new CornerRadius(10)};
    }

    void ShowTransfer(){
        Visible("Modal",true);
        Part<Border>("Drawer").IsEnabled=false;
        AccountText("TransferTitle").Text=active.jp;
        Part<Border>("TransferIcon").Child=new Border{CornerRadius=new CornerRadius(12),Background=Part<Border>("GameIcon").Background};
        Visible("Confirmation",false);
        Visible("Transfer",true);
        RenderTransfer();
        Command(Command("Copy").IsEnabled?"Copy":"CardClose").Focus();
    }

    void RenderTransfer(string note=null){
        var game=selectedGame;
        bool hasUid=!String.IsNullOrWhiteSpace(game.sdkUid);
        bool hasCode=!String.IsNullOrWhiteSpace(game.transCode);
        AccountText("UserId").Text=hasUid?game.sdkUid:"—";
        var code=AccountText("TransferCode");
        code.Text=hasCode?game.transCode:"未発行";
        code.Foreground=BrushOf(hasCode?"#17171B":"#60616A");
        code.FontWeight=hasCode?FontWeights.SemiBold:FontWeights.Normal;
        Command("Reissue").IsEnabled=hasUid && !String.IsNullOrWhiteSpace(game.pid);
        Command("Copy").IsEnabled=hasUid && hasCode;
        if(note!=null)AccountText("TransferNote").Text=note;
        else if(!hasUid || String.IsNullOrWhiteSpace(game.pid))
            AccountText("TransferNote").Text="未能获取该游戏的 SDK UID，请刷新后重试。";
        else if(!hasCode)
            AccountText("TransferNote").Text="当前尚未生成引继码，可点击「再発行」生成。";
        else AccountText("TransferNote").Text="请妥善保管引继码。再发行后，旧码将立即失效。";
    }

    [DllImport("user32.dll",SetLastError=true)]
    static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool CloseClipboard();
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool EmptyClipboard();
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr SetClipboardData(uint uFormat,IntPtr hMem);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern IntPtr GlobalAlloc(uint uFlags,UIntPtr dwBytes);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern IntPtr GlobalFree(IntPtr hMem);

    // WPF's Clipboard.SetText flushes OLE data in a second lock that races with Windows
    // clipboard history and third-party clipboard listeners, throwing CLIPBRD_E_CANT_OPEN
    // even after the text is already placed on the clipboard. Write CF_UNICODETEXT in one lock.
    internal static bool TrySetClipboardText(IntPtr owner,string text){
        const uint CF_UNICODETEXT=13,GMEM_MOVEABLE=0x0002;
        bool opened=false;
        for(int attempt=0;attempt<10;attempt++){
            if(OpenClipboard(owner)){opened=true;break;}
            Thread.Sleep(15);
        }
        if(!opened)return false;
        try {
            if(!EmptyClipboard())return false;
            byte[] bytes=Encoding.Unicode.GetBytes(text+"\0");
            IntPtr mem=GlobalAlloc(GMEM_MOVEABLE,(UIntPtr)bytes.Length);
            if(mem==IntPtr.Zero)return false;
            IntPtr ptr=GlobalLock(mem);
            if(ptr==IntPtr.Zero){GlobalFree(mem);return false;}
            try {Marshal.Copy(bytes,0,ptr,bytes.Length);}
            finally {GlobalUnlock(mem);}
            if(SetClipboardData(CF_UNICODETEXT,mem)==IntPtr.Zero){GlobalFree(mem);return false;}
            return true;
        } finally {CloseClipboard();}
    }

    void CopyTransfer(){
        if(mutating || !CanManage() || section!=AccountSection.Transfers || !IsOpen("Transfer"))return;
        if(String.IsNullOrWhiteSpace(selectedGame.sdkUid) || String.IsNullOrWhiteSpace(selectedGame.transCode))return;
        string payload="ゲームユーザーID:"+selectedGame.sdkUid+"\n引継ぎコード:"+selectedGame.transCode;
        if(check){
            copiedTransfer=payload;
            AccountText("TransferNote").Text="已复制到剪贴板（コピーしました）。";
            return;
        }
        if(TrySetClipboardText(new WindowInteropHelper(window).Handle,payload))
            AccountText("TransferNote").Text="已复制到剪贴板（コピーしました）。";
        else
            AccountText("TransferNote").Text="无法访问剪贴板，请重试。";
    }

    bool CanManage(){
        return !busy && accountRail && selectedGame!=null && selectedGame.active &&
            selectedGame.key==active.accountKey && !String.IsNullOrWhiteSpace(selectedGame.uid) &&
            (section==AccountSection.Devices || section==AccountSection.Transfers);
    }

    void ShowConfirmation(AccountDevice device){
        bool removing=section==AccountSection.Devices;
        if(mutating || !CanManage() || removing!=(device!=null))return;
        if(removing){
            if(selectedGame.devices==null || !selectedGame.devices.Contains(device) ||
               String.IsNullOrWhiteSpace(device.id) || String.IsNullOrWhiteSpace(device.deviceId))return;
        }else if(String.IsNullOrWhiteSpace(selectedGame.pid) || String.IsNullOrWhiteSpace(selectedGame.sdkUid)){
            return;
        }
        reviewedDevice=device;
        LockGames(true);
        Part<Border>("Drawer").IsEnabled=false;
        Visible("Modal",true);
        Visible("Transfer",false);
        Visible("Confirmation",true);
        Visible("ReissueBadge",!removing);
        Visible("DeviceBadge",removing);
        Part<Border>("DeviceBadge").Child=removing?DeviceIcon(device.type):null;
        AccountText("GuideTitle").Text=removing?"このデバイスの情報を削除しますか？":"再発行しますか？";
        AccountText("ConfirmHint").Text=removing
            ? active.jp+"  ·  UID "+selectedGame.uid+"\n"+DeviceName(device)+"\n最終ログイン   "+LastLogin(device)+"（本地时间）"
            : active.jp+"  ·  ゲームユーザーID "+selectedGame.sdkUid;
        AccountText("GuideNote").Text=removing
            ? "次回のログイン時、改めてログイン情報を入力する必要があります。"
            : "再発行すると、以前の引継ぎコードは使用できなくなります。";
        ConfirmMessage("");
        var cancel=Command("Cancel");
        cancel.Content="キャンセル";
        cancel.IsEnabled=true;
        var confirm=Command("Continue");
        confirm.Content=removing?"削除":"再発行";
        confirm.Background=removing?BrushOf("#D93832"):(Brush)accountPanel.FindResource("Gold");
        confirm.Foreground=removing?Brushes.White:BrushOf("#17171B");
        confirm.IsEnabled=true;
        System.Windows.Automation.AutomationProperties.SetName(confirm,removing?"确认删除该设备":"确认再发行引继码");
        cancel.Focus();
    }

    void CloseConfirmation(){
        reviewedDevice=null;
        LockGames(false);
        bool transfer=section==AccountSection.Transfers;
        Visible("Confirmation",false);
        Visible("Transfer",transfer);
        Visible("Modal",transfer);
        Part<Border>("Drawer").IsEnabled=!transfer;
        Part<Border>("DeviceBadge").Child=null;
        AccountText("ConfirmHint").Text="";
        ConfirmMessage("");
        Command(transfer?"Reissue":"Refresh").Focus();
    }

    async void ConfirmAction(){
        if(mutating || !CanManage() || !IsOpen("Modal") || !IsOpen("Confirmation"))return;
        bool removing=section==AccountSection.Devices;
        var game=active;
        var current=selectedGame;
        var target=reviewedDevice;
        if(removing && (target==null || String.IsNullOrWhiteSpace(target.id) || String.IsNullOrWhiteSpace(target.deviceId)))return;
        if(!removing && (String.IsNullOrWhiteSpace(current.pid) || String.IsNullOrWhiteSpace(current.sdkUid)))return;

        mutating=true;
        int request=++revision;
        var cancel=Command("Cancel");
        var confirm=Command("Continue");
        cancel.IsEnabled=false;
        confirm.IsEnabled=false;
        confirm.Content=removing?"削除中…":"再発行中…";
        ConfirmMessage("");

        await accountRequests.WaitAsync();
        AccountData result=null;
        try {
            if(request!=revision || game!=active || current!=selectedGame)return;
            if(removing)
                result=check?TestDeleteDevice(game.accountKey,target):await yostar.DeleteDevice(game.accountKey,target.id,target.deviceId);
            else
                result=check?TestReissueTransfer(game.accountKey,current.pid,current.sdkUid):await yostar.ReissueTransfer(game.accountKey,current.pid,current.sdkUid);
        } catch(Exception) {
            result=AccountData.Failure();
        } finally {
            accountRequests.Release();
            if(request==revision){
                mutating=false;
                cancel.IsEnabled=true;
                confirm.IsEnabled=true;
                confirm.Content=removing?"削除":"再発行";
            }
        }
        if(result==null || request!=revision || game!=active || current!=selectedGame)return;
        if(result.error=="guest"){
            ClearRows();
            SetNickname(null);
            Welcome(AccountGuest);
            return;
        }
        if(result.error!=null || !result.ok){
            ConfirmMessage(removing?"删除设备失败，请检查网络或刷新列表后重试。":"再发行失败，请检查网络或刷新后重试。");
            confirm.Focus();
            return;
        }
        if(removing){
            string label=DeviceName(target);
            CloseConfirmation();
            LoadSection(AccountSection.Devices,"已删除设备："+label,"设备已删除，但刷新列表失败，请点击刷新。");
            return;
        }
        if(result.game!=null){
            current.sdkUid=result.game.sdkUid;
            current.transCode=result.game.transCode;
        }
        CloseConfirmation();
        RenderTransfer("引继码已再发行，旧码已失效。");
        Command("Copy").Focus();
    }

    Dictionary<string,List<AccountDevice>> testDevices;
    Dictionary<string,string> testCodes;
    bool testActionFail;
    int testReissueSeq;

    void ResetAccountTestState(){
        testActionFail=false;
        testReissueSeq=0;
        copiedTransfer=null;
        testDevices=new Dictionary<string,List<AccountDevice>>();
        testCodes=new Dictionary<string,string>{
            {"nova","STELLA-CODE-001"},
            {"mj","MJ-CODE-001"},
            {"ark",""},
            {"ba","BA-CODE-001"},
            {"azurpro","AZUPRO-CODE-001"}
        };
        foreach(var key in new[]{"nova","mj","ark","ba","azurpro"}){
            testDevices[key]=new[]{
                new AccountDevice{id="1001",deviceId="dev-"+key+"-1",type="PC",model="Windows",last=1796682600},
                new AccountDevice{id="1002",deviceId="dev-"+key+"-2",type="Web",model="Chrome",last=1796641200},
                new AccountDevice{id="1003",deviceId="dev-"+key+"-3",type="iOS",model="iPhone",last=1796534700},
                new AccountDevice{id="1004",deviceId="dev-"+key+"-4",type="Android",model="Pixel",last=1796484700}
            }.Take(key=="mj"?1:key=="ark"?4:2).ToList();
        }
    }

    AccountData TestDeleteDevice(string key,AccountDevice target){
        if(testActionFail)return AccountData.Failure();
        List<AccountDevice> list;
        if(testDevices==null || !testDevices.TryGetValue(key,out list))return AccountData.Failure();
        int removed=list.RemoveAll(d=>d.id==target.id && d.deviceId==target.deviceId);
        return removed==1?new AccountData{ok=true}:AccountData.Failure();
    }

    AccountData TestReissueTransfer(string key,string pid,string sdkUid){
        if(testActionFail || testCodes==null || !testCodes.ContainsKey(key))return AccountData.Failure();
        string fresh="REISSUED-"+key.ToUpperInvariant()+"-"+(++testReissueSeq);
        testCodes[key]=fresh;
        return new AccountData{ok=true,game=new AccountGame{key=key,pid=pid,sdkUid=sdkUid,transCode=fresh,active=true}};
    }

    AccountData TestPlayer(string key){
        if(testDevices==null)ResetAccountTestState();
        AccountGame game;
        switch(key){
            case "nova":game=new AccountGame{uid="DEMO-1000",name="Hikari",level="53",pid="JP-NOVA",sdkUid="90000000001"};break;
            case "mj":game=new AccountGame{uid="DEMO-1002",name="Hikari",level3="雀士 2",level4="雀傑 1",pid="JP-MJ",sdkUid="90000000002"};break;
            case "ark":game=new AccountGame{uid="DEMO-1003",name="ドクター",level="96",pid="JP-AK",sdkUid="90000000003"};break;
            case "ba":game=new AccountGame{uid="DEMO-1004",name="先生",level="88",pid="JP-BA",sdkUid="90000000004"};break;
            case "azurpro":game=new AccountGame{uid="DEMO-1005",name="Hikari",level="35",pid="JP-AZUPRO",sdkUid="90000000005"};break;
            default:return new AccountData{nickname="テスト"};
        }
        game.key=key;
        game.active=true;
        game.devices=testDevices[key].Select(d=>new AccountDevice{id=d.id,deviceId=d.deviceId,type=d.type,model=d.model,last=d.last}).ToArray();
        game.deviceCount=game.devices.Length;
        game.transCode=testCodes[key];
        return new AccountData{nickname="テスト",game=game};
    }

    void AccountClick(string name){
        var button=Command(name);
        if(!button.IsEnabled || button.Visibility!=Visibility.Visible)throw new Exception("Inaccessible account action: "+name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    void CheckAccountSwitch(string id,string key,string uid){
        var target=Stack("Games").Children.Cast<Button>().Single(b=>((Game)b.Tag).id==id);
        var scene=Get<Grid>("Scene");
        scene.Measure(new Size(1000,620));
        scene.Arrange(new Rect(0,0,1000,620));
        scene.UpdateLayout();
        var point=target.TranslatePoint(new Point(target.ActualWidth/2,target.ActualHeight/2),scene);
        // The self-test renders off screen. Raw visual hits can include collapsed panels.
        DependencyObject hit=null;
        VisualTreeHelper.HitTest(scene,node=>{
            var item=node as UIElement;
            return item!=null && (item.Visibility!=Visibility.Visible || !item.IsHitTestVisible)
                ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue;
        },result=>{hit=result.VisualHit;return HitTestResultBehavior.Stop;},new PointHitTestParameters(point));
        if(!target.IsEnabled || hit==null || (hit!=target && !target.IsAncestorOf(hit)))
            throw new Exception("Game rail covered: "+id+" "+hit);
        target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(active.id!=id || selectedGame==null || selectedGame.key!=key || selectedGame.uid!=uid ||
           AccountText("GameTitle").Text!=active.jp || !IsOpen("Profile"))
            throw new Exception("Incorrect account selection: "+id);
    }

    void CheckRail(){
        var layout=Get<Grid>("Layout");
        var rail=Get<Border>("Rail");
        if(!Stack("Games").IsEnabled || layout.Effect!=null || rail.Effect is System.Windows.Media.Effects.BlurEffect ||
           Get<Border>("AccountShade").Margin.Left<rail.TranslatePoint(new Point(rail.ActualWidth,0),Get<Grid>("Scene")).X)
            throw new Exception("Game rail is dimmed or covered");
        foreach(Button button in Stack("Games").Children)
            if(!button.IsEnabled || button.Opacity!=1)throw new Exception("Game icon dimmed");
    }
    void CheckAccount(){
        ResetAccountTestState();
        OpenAccount();
        Snapshot("yostar-login.png",1392,758);
        if(accountPanel.FindName("Preview")!=null || Text("LoginLabel").Text!="ログイン" ||
           System.Windows.Automation.AutomationProperties.GetName(Btn("Login"))!="登录 Yostar ID" ||
           System.Windows.Automation.AutomationProperties.GetName(Command("Verify"))!="登录 Yostar ID")
            throw new Exception("Incorrect login controls");
        CheckRail();
        CloseAccount();
        SetNickname("テスト");
        OpenAccount();
        AccountClick("Personal");
        Snapshot("yostar-profile.png",1000,620);
        var rows=Part<StackPanel>("Items").Children;
        if(rows.Count!=1 || selectedGame.key!="ark" || Text("LoginLabel").Text!="テスト")
            throw new Exception("Expected the current player only");
        CheckGacha();
        CloseAccount();
        Snapshot("yostar-before-menu.png",1000,620);
        OpenAccount();
        Snapshot("yostar-id.png",1000,620);
        if(!Get<Grid>("StageFrame").IsEnabled || Get<Grid>("StageFrame").Effect!=null ||
           Command("Personal").IsKeyboardFocused || !Btn("Settings").IsEnabled)
            throw new Exception("Opening the account menu changed other buttons");
        CheckRail();
        AccountClick("Personal");
        CheckAccountSwitch("MajSoul_JP","mj","DEMO-1002");
        Snapshot("yostar-majsoul.png",1000,620);
        if(((StackPanel)((Border)rows[0]).Child).Children.Count!=4)throw new Exception("Mahjong ranks missing");
        AccountClick("Devices");
        if(rows.Count!=1)throw new Exception("Wrong mahjong devices");
        CheckAccountSwitch("Arknights_JP","ark","DEMO-1003");
        Snapshot("yostar-devices.png",1000,620);
        var platforms=new[]{"PC","Web","iOS","Android"};
        if(platforms.Select(t=>(DeviceIcon(t) as Image).Source).Distinct().Count()!=4)
            throw new Exception("Platform graphics missing");
        if(section!=AccountSection.Devices || rows.Count!=4)throw new Exception("Wrong Arknights devices");
        var remove=((DockPanel)((Border)rows[0]).Child).Children.OfType<Button>().Single();
        remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Snapshot("yostar-device-guide.png",1000,620);
        if(!IsOpen("Confirmation") || !IsOpen("DeviceBadge") || IsOpen("Transfer") || CanSwitchAccountGame ||
           !AccountText("ConfirmHint").Text.Contains("Windows") || !AccountText("ConfirmHint").Text.Contains("DEMO-1003") ||
           (string)Command("Continue").Content!="削除" || yostar!=null)
            throw new Exception("Expected native device delete confirmation");
        CheckRail();
        AccountBack();
        if(IsOpen("Modal") || !CanSwitchAccountGame || rows.Count!=4 || AccountText("ConfirmHint").Text!="")
            throw new Exception("Cannot cancel device delete");
        remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        testActionFail=true;
        AccountClick("Continue");
        if(!IsOpen("Confirmation") || !IsOpen("ConfirmError") || rows.Count!=4)
            throw new Exception("Device delete failure should remain on confirmation");
        testActionFail=false;
        AccountClick("Continue");
        if(IsOpen("Modal") || section!=AccountSection.Devices || rows.Count!=3 || !CanSwitchAccountGame ||
           !AccountText("Feedback").Text.Contains("已删除设备") || reviewedDevice!=null)
            throw new Exception("Device delete did not refresh list");
        Snapshot("yostar-devices-refreshed.png",1000,620);
        remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(IsOpen("Modal"))throw new Exception("Stale device selected after delete");
        AccountClick("Back");
        AccountClick("Transfers");
        if(!IsOpen("Modal") || AccountText("UserId").Text!="90000000003" ||
           AccountText("TransferCode").Text!="未発行" || Command("Copy").IsEnabled || !Command("Reissue").IsEnabled)
            throw new Exception("Unissued transfer code state");
        Snapshot("yostar-ark-guide.png",1000,620);
        AccountClick("Reissue");
        if(!IsOpen("Confirmation") || CanSwitchAccountGame || !AccountText("ConfirmHint").Text.Contains("90000000003"))
            throw new Exception("Arknights reissue confirmation");
        AccountClick("Continue");
        if(!IsOpen("Transfer") || IsOpen("Confirmation") || !CanSwitchAccountGame ||
           AccountText("TransferCode").Text!="REISSUED-ARK-1" || !Command("Copy").IsEnabled ||
           !AccountText("TransferNote").Text.Contains("已再发行"))
            throw new Exception("Arknights reissue did not update code");
        CheckAccountSwitch("StellaSora_JP","nova","DEMO-1000");
        Snapshot("yostar-code.png",1000,620);
        if(!IsOpen("Modal") || AccountText("UserId").Text!="90000000001" ||
           AccountText("TransferCode").Text!="STELLA-CODE-001" || !Command("Copy").IsEnabled)
            throw new Exception("Stale transfer code or UID");
        AccountClick("Copy");
        if(copiedTransfer!="ゲームユーザーID:90000000001\n引継ぎコード:STELLA-CODE-001" ||
           !AccountText("TransferNote").Text.Contains("已复制"))
            throw new Exception("Transfer copy payload mismatch");
        AccountClick("Reissue");
        Snapshot("yostar-confirm.png",1000,620);
        CheckRail();
        if(CanSwitchAccountGame || !AccountText("ConfirmHint").Text.Contains("90000000001") ||
           IsOpen("DeviceBadge") || !IsOpen("ReissueBadge") || (string)Command("Continue").Content!="再発行" || yostar!=null)
            throw new Exception("Reissue must lock its target");
        AccountBack();
        if(!IsOpen("Transfer") || !CanSwitchAccountGame || AccountText("TransferCode").Text!="STELLA-CODE-001")
            throw new Exception("Cancel reissue changed code");
        AccountClick("Reissue");
        testActionFail=true;
        AccountClick("Continue");
        if(!IsOpen("Confirmation") || !IsOpen("ConfirmError") || AccountText("TransferCode").Text!="STELLA-CODE-001")
            throw new Exception("Reissue failure should remain on confirmation");
        testActionFail=false;
        AccountClick("Continue");
        if(!IsOpen("Transfer") || IsOpen("Confirmation") || !CanSwitchAccountGame ||
           AccountText("TransferCode").Text!="REISSUED-NOVA-2" || !AccountText("TransferNote").Text.Contains("已再发行"))
            throw new Exception("Reissue did not update transfer card");
        AccountClick("Copy");
        if(copiedTransfer!="ゲームユーザーID:90000000001\n引継ぎコード:REISSUED-NOVA-2")
            throw new Exception("Copy did not use reissued code");
        CheckAccountSwitch("BlueArchive_JP","ba","DEMO-1004");
        if(AccountText("UserId").Text!="90000000004" || AccountText("TransferCode").Text!="BA-CODE-001" ||
           AccountText("TransferNote").Text.Contains("已再发行"))
            throw new Exception("Cross-game transfer state");
        AccountClick("CardClose");
        CheckAccountSwitch("AZUPRO_JP","azurpro","DEMO-1005");
        if(IsOpen("Modal") || AccountText("UserId").Text!="" || AccountText("TransferCode").Text!="")
            throw new Exception("Stale transfer content");
        CheckStellaGacha();
        CheckAzuproGacha();
        CheckAccountSwitch("Arknights_JP","ark","DEMO-1003");
        CloseAccount();
        OpenAccount();
        AccountClick("SignOut");
        if(nickname!=null || rows.Count!=0 || Text("LoginLabel").Text!="ログイン" || selectedGame!=null || accountRail ||
           !Get<Grid>("StageFrame").IsHitTestVisible || !Btn("Options").IsHitTestVisible)
            throw new Exception("Account data or overlay persisted");
    }
 }
}
