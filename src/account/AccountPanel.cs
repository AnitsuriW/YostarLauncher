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
    T Part<T>(string name) where T:class {return (T)accountPanel.FindName(name);}
    Button Command(string name){return Part<Button>(name);}
    TextBlock AccountText(string name){return Part<TextBlock>(name);}
    void Visible(string name,bool yes){Part<UIElement>(name).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    bool IsOpen(string name){return Part<UIElement>(name).Visibility==Visibility.Visible;}
    void On(string name,Action action){Command(name).Click+=(s,e)=>action();}

    void ApplyAccountLocalization(){
        accountPanel.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,L.UiFont);
        accountPanel.Language=L.UiLanguage;
        Command("Personal").Content=L.ProfileTitle;
        Command("SignOut").Content=L.SignOutTitle;
        var close=Command("Close");
        close.ToolTip=L.T("关闭 (Esc)","閉じる (Esc)","Close (Esc)");
        System.Windows.Automation.AutomationProperties.SetName(close,L.Close);
        var refresh=Command("Refresh");
        string refTip=L.T("刷新资料","更新","Refresh");
        refresh.ToolTip=refTip;
        System.Windows.Automation.AutomationProperties.SetName(refresh,refTip);
        var back=Command("Back");
        string backLabel=L.T("返回","戻る","Back");
        back.ToolTip=backLabel;
        System.Windows.Automation.AutomationProperties.SetName(back,backLabel);
        System.Windows.Automation.AutomationProperties.SetName(Part<RadioButton>("GachaJapanese"),L.T("显示日文名称","日本語名を表示","Show Japanese names"));
        var gachaLocal=Part<RadioButton>("GachaChinese");
        gachaLocal.Content=L.IsEn?"English":"中文";
        System.Windows.Automation.AutomationProperties.SetName(gachaLocal,L.T("显示中文名称","中国語名を表示","Show English names"));
        AccountText("WelcomeTitle").Text=L.T("登录日本 Yostar ID","Yostar ID にログイン","Sign in to Yostar ID (JP)");
        AccountText("WelcomeDesc").Text=L.T("在 Yostar ID 中心完成邮箱和人机验证后，即可查看当前游戏的角色和设备。","Yostar ID センターで認証を完了すると、ゲームデータやデバイスを確認できます。","Complete verification in Yostar ID Center to view game profiles and devices.");
        AccountText("WelcomeCenterName").Text=L.T("Yostar ID 中心","Yostar ID センター","Yostar ID Center");
        System.Windows.Automation.AutomationProperties.SetName(Command("Verify"),L.LoginYostarId);
        AccountText("VerifyLabel").Text=L.LoginShort;
        AccountText("VerifyLabel").FontFamily=L.UiFont;
        GachaPools.FontFamily=L.UiFont;
        System.Windows.Automation.AutomationProperties.SetName(GachaPools,L.T("选择卡池","ガチャを選択","Select Banner Pool"));
        AccountText("GachaFallback").Text=L.T("临时列表","一時リスト","Fallback List");
        AccountText("GachaFallback").ToolTip=L.T("暂无法获取官网最新卡池列表，当前展示已知卡池，可点右上角刷新重试。","最新の一覧を取得できないため既知のガチャを表示しています。右上の更新ボタンで再取得できます。","Showing known pools because the live catalog is unavailable. Click Refresh to retry.");
        Command("GachaRetry").Content=L.T("重新加载","再読み込み","Retry");
        Command("GachaPrev").Content=L.T("‹  上一页","‹  前へ","‹  Prev");
        System.Windows.Automation.AutomationProperties.SetName(Command("GachaPrev"),L.T("上一页","前のページ","Previous page"));
        Command("GachaNext").Content=L.T("下一页  ›","次へ  ›","Next  ›");
        System.Windows.Automation.AutomationProperties.SetName(Command("GachaNext"),L.T("下一页","次のページ","Next page"));
        AccountText("DevicesLabel").Text=L.DevicesTitle;
        AccountText("TransfersLabel").Text=L.TransfersTitle;
        AccountText("GachaLabel").Text=L.GachaTitle;
        System.Windows.Automation.AutomationProperties.SetName(Command("Gacha"),L.GachaTitle);
        AccountText("TransferUidLabel").Text=L.T("游戏用户 ID","ゲームユーザーID","Game User ID");
        AccountText("TransferCodeLabel").Text=L.T("引继码","引継ぎコード","Transfer Code");
        Command("Reissue").Content=L.ReissueBtn;
        Command("Reissue").ToolTip=L.T("再发行引继码（旧码将失效）","引継ぎコードを再発行（旧コードは無効になります）","Reissue transfer code (old code becomes invalid)");
        Command("Copy").Content=L.T("复制","コピーする","Copy");
        System.Windows.Automation.AutomationProperties.SetName(Command("Copy"),L.T("复制游戏用户 ID 和引继码","ゲームユーザーID と引継ぎコードをコピー","Copy User ID and Transfer Code"));
        System.Windows.Automation.AutomationProperties.SetName(Command("CardClose"),L.Close);
        Command("StellaCapture").Content=L.T("抓取当前页","現在ページ取得","Capture Page");
        Command("StellaCapture").ToolTip=L.T("手动抓取当前游戏窗口中的抽卡历史页","現在のゲーム画面の履歴ページを手動で読み取ります","Capture the current in-game gacha history page");
        Command("StellaImportImages").Content=L.T("导入截图","画像読込","Import Images");
        Command("StellaImportImages").ToolTip=L.T("批量导入游戏抽卡历史截图（也可直接拖入面板）","履歴スクリーンショットを一括読み込みします（ドラッグ＆ドロップ対応）","Import gacha history screenshots (or drag and drop here)");
        Command("StellaImportJson").Content=L.T("导入 JSON","JSON 読込","Import JSON");
        Command("StellaImportJson").ToolTip=L.T("导入本启动器备份或 StellaDB / ssgacha 导出的 JSON","バックアップまたは StellaDB / ssgacha の JSON を読み込みます","Import Yostar Launcher backup or StellaDB / ssgacha JSON");
        Command("StellaExportJson").Content=L.T("导出 JSON","JSON 出力","Export JSON");
        Command("StellaExportJson").ToolTip=L.T("导出当前抽卡记录备份","現在のガチャ履歴を JSON に出力します","Export gacha history backup");
        Command("StellaClearPool").Content=L.T("清空","消去","Clear");
        Command("StellaClearPool").ToolTip=L.T("清空当前选中卡池的记录（用于重新完整扫描）","現在選択中のガチャの履歴を消去します","Clear records for the selected banner");
        System.Windows.Automation.AutomationProperties.SetName(Command("StellaSoundToggle"),L.T("翻页提示音","取得完了音","Capture Chime"));
    }

    void InitAccount(){
        if(accountPanel!=null)return;
        using(var input=File.OpenRead(Ui("AccountPanel.xaml")))accountPanel=(Grid)XamlReader.Load(input);
        ApplyAccountLocalization();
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
        window.Closed+=(s,e)=>{revision++;ResetArkSession();if(yostar!=null)yostar.Dispose();};
    }

    void SetNickname(string value){
        if(value==null)ResetArkSession();
        nickname=value;
        Text("LoginLabel").Text=value==null?L.LoginShort:String.IsNullOrWhiteSpace(value)?"Yostar ID":value;
        Show("LoginDot",value!=null);
        string tip=value==null?L.LoginYostarId:Text("LoginLabel").Text+" · "+L.ProfileTitle;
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
        if(section==AccountSection.Gacha && arkAnalysisOpen){SetArkAnalysisMode(false);return;}
        if(section==AccountSection.Gacha && ocrAnalysisOpen){SetOcrAnalysisMode(false);return;}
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
                yostar=new YostarId(window,accountPanel,Ui("YostarId.xaml"),profile);
            }
            var result=await ShowLogin();
            if(result==null){Command("Verify").Focus();return;}
            SetNickname(result.nickname);
            CloseAccount();
        } catch(Exception){Feedback(L.T("无法打开 Yostar ID 验证面板，请检查 WebView2 运行时。","Yostar ID 認証パネルを開けません。WebView2 ランタイムを確認してください。","Failed to open Yostar ID panel. Check WebView2 Runtime."));}
    }

    async void SignOut(){
        if(busy || mutating)return;
        if(!check && !await ShowAppDialogAsync(L.SignOutTitle,
            L.T("清除启动器保存的官网会话和本次显示的资料？游戏和外部浏览器不受影响。","ランチャーに保存されたセッションと表示中の情報を消去しますか？ゲームや外部ブラウザには影響しません。","Clear the launcher's saved session and displayed data? Games and your external browser are unaffected."),
            L.SignOutTitle,L.Cancel,true))return;
        busy=true;
        accountPanel.IsEnabled=false;
        try {
            ResetArkSession();
            if(!check)await yostar.ClearSession();
            SetNickname(null);
            CloseAccount();
        } catch(Exception){
            if(window.IsVisible)Warn(L.T("清除会话失败，请重试或在官网退出登录。","セッションの消去に失敗しました。再試行するか公式サイトでログアウトしてください。","Failed to clear session. Please retry or sign out on the official website."));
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
        AccountText("Title").Text=player?L.ProfileTitle:page==AccountSection.Devices?L.DevicesTitle:L.TransfersTitle;
        Part<Border>("GameIcon").Background=new ImageBrush(Store.Image(Path.Combine(game.Assets,"icon.png"))){Stretch=Stretch.UniformToFill};
        AccountText("GameTitle").Text=game.DisplayName;
        AccountText("Nickname").Text=nickname;
        AccountText("Summary").Text=L.T("正在读取账号资料…","アカウント情報を読み込み中…","Loading account details…");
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
                Welcome(L.AccountGuest);
                return;
            }
            if(result.error!=null){
                AccountText("Summary").Text=L.T("暂时无法读取资料","情報を読み込めません","Unable to load details");
                Feedback(failureNotice??L.T("请检查网络后刷新，或重新登录 Yostar ID。","ネットワークを確認して更新するか、Yostar ID に再ログインしてください。","Check your network and refresh, or sign in to Yostar ID again."));
                return;
            }
            SetNickname(result.nickname);
            AccountText("Nickname").Text=String.IsNullOrWhiteSpace(nickname)?"—":nickname;
            RenderAccount(result.game);
            if(!String.IsNullOrEmpty(successNotice) && selectedGame!=null)Feedback(successNotice);
        } catch(Exception) {
            if(request==revision){
                AccountText("Summary").Text=L.T("资料读取失败，请刷新后重试。","読み込みに失敗しました。更新して再試行してください。","Failed to load details. Refresh and retry.");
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
            summary.Text=L.T("此 Yostar ID 暂无该游戏的角色资料。","この Yostar ID にはこのゲームの連携データがありません。","No character data for this game on this Yostar ID.");
            return;
        }
        bool player=section==AccountSection.Player;
        if(!player && !game.active){
            summary.Text=section==AccountSection.Devices
                ? L.T("当前游戏暂不支持设备管理。","このゲームではデバイス管理を利用できません。","Device management is unavailable for this game.")
                : L.T("当前游戏暂不支持引继码管理。","このゲームでは引継ぎコード管理を利用できません。","Transfer code management is unavailable for this game.");
            return;
        }
        selectedGame=game;
        if(section==AccountSection.Devices){
            var devices=game.devices??new AccountDevice[0];
            summary.Text=L.F("UID  {0}     ·     {1} 台设备","UID  {0}     ·     {1} 台のデバイス","UID  {0}     ·     {1} device(s)",game.uid,game.deviceCount)+
                (game.deviceCount>devices.Length?L.F("（显示前 {0} 台）","（先頭 {0} 台を表示）"," (showing first {0})",devices.Length):"");
            if(devices.Length==0)items.Add(RowText(L.T("暂无登录设备","ログイン中のデバイスはありません","No devices found"),14,"#C0C0CB"));
            foreach(var device in devices)items.Add(DeviceRow(device));
            return;
        }
        summary.Text=L.T("玩家信息","プレイヤー情報","Player Info");
        var facts=new StackPanel();
        PlayerField(facts,L.T("昵称","ニックネーム","Nickname"),game.name);
        PlayerField(facts,L.T("游戏用户 ID","ゲームユーザーID","Game User ID"),game.uid);
        PlayerField(facts,L.T("等级","レベル","Level"),game.level);
        PlayerField(facts,L.T("服务器","サーバー","Server"),game.server);
        PlayerField(facts,L.T("三麻段位","三麻段位","3-Player Rank"),game.level3);
        PlayerField(facts,L.T("四麻段位","四麻段位","4-Player Rank"),game.level4);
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
        return name.Length==0?L.T("设备","デバイス","Device"):name;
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
        var date=RowText(L.T("最后登录","最終ログイン","Last Login")+"   "+last,12,"#B0B0BB");
        date.Margin=new Thickness(0,4,0,0);
        stack.Children.Add(date);
        string target=name+"  ·  "+last+L.T("（本地时间）","（ローカル時刻）"," (Local)");
        var remove=ButtonFor(L.DeleteBtn,L.F("删除设备 {0}","デバイスを削除: {0}","Remove device {0}",target),()=>ShowConfirmation(device));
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
        AccountText("TransferTitle").Text=active.DisplayName;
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
        code.Text=hasCode?game.transCode:L.Unissued;
        code.Foreground=BrushOf(hasCode?"#17171B":"#60616A");
        code.FontWeight=hasCode?FontWeights.SemiBold:FontWeights.Normal;
        Command("Reissue").IsEnabled=hasUid && !String.IsNullOrWhiteSpace(game.pid);
        Command("Copy").IsEnabled=hasUid && hasCode;
        if(note!=null)AccountText("TransferNote").Text=note;
        else if(!hasUid || String.IsNullOrWhiteSpace(game.pid))
            AccountText("TransferNote").Text=L.T("未能获取该游戏的 SDK UID，请刷新后重试。","ゲームユーザーID を取得できませんでした。更新して再試行してください。","Could not retrieve Game User ID. Refresh and retry.");
        else if(!hasCode)
            AccountText("TransferNote").Text=L.T("当前尚未生成引继码，可点击「重新发行」生成。","引継ぎコードは未発行です。「再発行」を押して作成できます。","No transfer code yet. Click Reissue to generate one.");
        else AccountText("TransferNote").Text=L.T("请妥善保管引继码。再发行后，旧码将立即失效。","引継ぎコードは大切に保管してください。再発行すると旧コードは無効になります。","Keep your transfer code safe. Reissuing invalidates the old code.");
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
            AccountText("TransferNote").Text=L.T("已复制到剪贴板。","クリップボードにコピーしました。","Copied to clipboard.");
            return;
        }
        if(TrySetClipboardText(new WindowInteropHelper(window).Handle,payload))
            AccountText("TransferNote").Text=L.T("已复制到剪贴板。","クリップボードにコピーしました。","Copied to clipboard.");
        else
            AccountText("TransferNote").Text=L.T("无法访问剪贴板，请重试。","クリップボードにアクセスできませんでした。再試行してください。","Unable to access clipboard. Please retry.");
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
        AccountText("GuideTitle").Text=removing
            ? L.T("确认删除此设备信息？","このデバイスの情報を削除しますか？","Remove this device?")
            : L.T("确认重新发行引继码？","再発行しますか？","Reissue transfer code?");
        AccountText("ConfirmHint").Text=removing
            ? active.DisplayName+"  ·  UID "+selectedGame.uid+"\n"+DeviceName(device)+"\n"+L.T("最后登录","最終ログイン","Last Login")+"   "+LastLogin(device)+L.T("（本地时间）","（ローカル時刻）"," (Local)")
            : active.DisplayName+"  ·  "+L.T("游戏用户 ID","ゲームユーザーID","Game User ID")+" "+selectedGame.sdkUid;
        AccountText("GuideNote").Text=removing
            ? L.T("删除后，下次在该设备登录需要重新输入账号验证。","次回のログイン時、改めてログイン情報を入力する必要があります。","You will need to verify your account again on your next login.")
            : L.T("重新发行后，之前的引继码将立即失效。","再発行すると、以前の引継ぎコードは使用できなくなります。","Your previous transfer code will become invalid immediately.");
        ConfirmMessage("");
        var cancel=Command("Cancel");
        cancel.Content=L.Cancel;
        cancel.IsEnabled=true;
        var confirm=Command("Continue");
        confirm.Content=removing?L.DeleteBtn:L.ReissueBtn;
        confirm.Background=removing?BrushOf("#D93832"):(Brush)accountPanel.FindResource("Gold");
        confirm.Foreground=removing?Brushes.White:BrushOf("#17171B");
        confirm.IsEnabled=true;
        System.Windows.Automation.AutomationProperties.SetName(confirm,removing
            ? L.T("确认删除该设备","デバイス削除を確定","Confirm device removal")
            : L.T("确认重新发行引继码","再発行を確定","Confirm transfer code reissue"));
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
        confirm.Content=removing?L.T("删除中…","削除中…","Removing…"):L.T("发行中…","再発行中…","Reissuing…");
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
                confirm.Content=removing?L.DeleteBtn:L.ReissueBtn;
            }
        }
        if(result==null || request!=revision || game!=active || current!=selectedGame)return;
        if(result.error=="guest"){
            ClearRows();
            SetNickname(null);
            Welcome(L.AccountGuest);
            return;
        }
        if(result.error!=null || !result.ok){
            ConfirmMessage(removing
                ? L.T("删除设备失败，请检查网络或刷新列表后重试。","デバイスの削除に失敗しました。ネットワークや一覧を確認して再試行してください。","Failed to remove device. Check your network and try again.")
                : L.T("再发行失败，请检查网络或刷新后重试。","再発行に失敗しました。ネットワークを確認して再試行してください。","Failed to reissue transfer code. Check your network and try again."));
            confirm.Focus();
            return;
        }
        if(removing){
            string label=DeviceName(target);
            CloseConfirmation();
            LoadSection(AccountSection.Devices,
                L.F("已删除设备：{0}","デバイスを削除しました：{0}","Removed device: {0}",label),
                L.T("设备已删除，但刷新列表失败，请点击刷新。","デバイスを削除しましたが一覧の更新に失敗しました。更新を押してください。","Device removed, but refreshing the list failed. Click Refresh."));
            return;
        }
        if(result.game!=null){
            current.sdkUid=result.game.sdkUid;
            current.transCode=result.game.transCode;
        }
        CloseConfirmation();
        RenderTransfer(L.T("引继码已再发行，旧码已失效。","引継ぎコードを再発行しました。旧コードは無効です。","Transfer code reissued. Your old code is now invalid."));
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
           AccountText("GameTitle").Text!=active.DisplayName || !IsOpen("Profile"))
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
        if(accountPanel.FindName("Preview")!=null || Text("LoginLabel").Text!=L.LoginShort ||
           System.Windows.Automation.AutomationProperties.GetName(Btn("Login"))!=L.LoginYostarId ||
           System.Windows.Automation.AutomationProperties.GetName(Command("Verify"))!=L.LoginYostarId)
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
           (string)Command("Continue").Content!=L.DeleteBtn || yostar!=null)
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
           !AccountText("Feedback").Text.Contains("Windows") || reviewedDevice!=null)
            throw new Exception("Device delete did not refresh list");
        Snapshot("yostar-devices-refreshed.png",1000,620);
        remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(IsOpen("Modal"))throw new Exception("Stale device selected after delete");
        AccountClick("Back");
        AccountClick("Transfers");
        if(!IsOpen("Modal") || AccountText("UserId").Text!="90000000003" ||
           AccountText("TransferCode").Text!=L.Unissued || Command("Copy").IsEnabled || !Command("Reissue").IsEnabled)
            throw new Exception("Unissued transfer code state");
        Snapshot("yostar-ark-guide.png",1000,620);
        AccountClick("Reissue");
        if(!IsOpen("Confirmation") || CanSwitchAccountGame || !AccountText("ConfirmHint").Text.Contains("90000000003"))
            throw new Exception("Arknights reissue confirmation");
        AccountClick("Continue");
        if(!IsOpen("Transfer") || IsOpen("Confirmation") || !CanSwitchAccountGame ||
           AccountText("TransferCode").Text!="REISSUED-ARK-1" || !Command("Copy").IsEnabled ||
           !AccountText("TransferNote").Text.Contains(L.T("已再发行","再発行しました","reissued")))
            throw new Exception("Arknights reissue did not update code");
        CheckAccountSwitch("StellaSora_JP","nova","DEMO-1000");
        Snapshot("yostar-code.png",1000,620);
        if(!IsOpen("Modal") || AccountText("UserId").Text!="90000000001" ||
           AccountText("TransferCode").Text!="STELLA-CODE-001" || !Command("Copy").IsEnabled)
            throw new Exception("Stale transfer code or UID");
        AccountClick("Copy");
        if(copiedTransfer!="ゲームユーザーID:90000000001\n引継ぎコード:STELLA-CODE-001" ||
           !AccountText("TransferNote").Text.Contains(L.T("已复制","コピー","Copied")))
            throw new Exception("Transfer copy payload mismatch");
        AccountClick("Reissue");
        Snapshot("yostar-confirm.png",1000,620);
        CheckRail();
        if(CanSwitchAccountGame || !AccountText("ConfirmHint").Text.Contains("90000000001") ||
           IsOpen("DeviceBadge") || !IsOpen("ReissueBadge") || (string)Command("Continue").Content!=L.ReissueBtn || yostar!=null)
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
           AccountText("TransferCode").Text!="REISSUED-NOVA-2" || !AccountText("TransferNote").Text.Contains(L.T("已再发行","再発行しました","reissued")))
            throw new Exception("Reissue did not update transfer card");
        AccountClick("Copy");
        if(copiedTransfer!="ゲームユーザーID:90000000001\n引継ぎコード:REISSUED-NOVA-2")
            throw new Exception("Copy did not use reissued code");
        CheckAccountSwitch("BlueArchive_JP","ba","DEMO-1004");
        if(AccountText("UserId").Text!="90000000004" || AccountText("TransferCode").Text!="BA-CODE-001" ||
           AccountText("TransferNote").Text.Contains(L.T("已再发行","再発行しました","reissued")))
            throw new Exception("Cross-game transfer state");
        AccountClick("CardClose");
        CheckAccountSwitch("AZUPRO_JP","azurpro","DEMO-1005");
        if(IsOpen("Modal") || AccountText("UserId").Text!="" || AccountText("TransferCode").Text!="")
            throw new Exception("Stale transfer content");
        CheckStellaGacha();
        CheckAzuproGacha();
        CheckAccountSwitch("Arknights_JP","ark","DEMO-1003");
        CloseAccount();
        var dlgTask=ShowAppDialogAsync(L.SignOutTitle,
            L.T("清除启动器保存的官网会话和本次显示的资料？游戏和外部浏览器不受影响。","ランチャーに保存されたセッションと表示中の情報を消去しますか？ゲームや外部ブラウザには影響しません。","Clear the launcher's saved session and displayed data? Games and your external browser are unaffected."),
            L.SignOutTitle,L.Cancel,true);
        if(Get<Grid>("AppDialog").Visibility!=Visibility.Visible)throw new Exception("Styled AppDialog did not open");
        Snapshot("yostar-dialog.png",1000,620);
        Btn("AppDialogCancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(dlgTask.GetAwaiter().GetResult() || Get<Grid>("AppDialog").Visibility==Visibility.Visible)
            throw new Exception("Styled AppDialog cancel failed");
        var dlgOkTask=ShowAppDialogAsync(L.AppName,L.T("测试确认按钮反馈。","確認ボタンのテスト。","Testing confirm dialog."),L.Ok,null,false);
        Btn("AppDialogConfirm").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!dlgOkTask.GetAwaiter().GetResult() || Get<Grid>("AppDialog").Visibility==Visibility.Visible)
            throw new Exception("Styled AppDialog confirm failed");
        OpenAccount();
        AccountClick("SignOut");
        if(nickname!=null || rows.Count!=0 || Text("LoginLabel").Text!=L.LoginShort || selectedGame!=null || accountRail ||
           !Get<Grid>("StageFrame").IsHitTestVisible || !Btn("Options").IsHitTestVisible)
            throw new Exception("Account data or overlay persisted");
    }
 }
}
