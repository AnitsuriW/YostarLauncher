using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Media;

namespace YostarDesktop {
 internal sealed partial class Desktop {
    Grid accountPanel;
    YostarId yostar;
    AccountSection section;
    AccountGame selectedGame;
    string nickname;
    bool busy,accountRail;
    readonly SemaphoreSlim accountRequests=new SemaphoreSlim(1,1);
    bool CanSwitchAccountGame {get{return accountRail && Stack("Games").IsHitTestVisible && accountPanel.IsEnabled;}}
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
        Part<Border>("Backdrop").MouseLeftButtonDown+=(s,e)=>{if(yostar==null || !yostar.IsOpen)CloseAccount();};
        Part<Border>("Dim").MouseLeftButtonDown+=(s,e)=>AccountBack();
        On("Close",CloseAccount);
        On("Back",AccountBack);
        On("Personal",()=>LoadSection(AccountSection.Player));
        On("Devices",()=>LoadSection(AccountSection.Devices));
        On("Transfers",()=>LoadSection(AccountSection.Transfers));
        On("Refresh",()=>LoadSection(section));
        On("SignOut",SignOut);
        On("Verify",VerifyAccount);
        On("CardClose",AccountBack);
        On("Reveal",()=>ManageAccount("核对游戏和 UID 后，在下方查看或复制引继码。"));
        On("Reissue",()=>ConfirmTransfer(true));
        On("Cancel",()=>ConfirmTransfer(false));
        On("Continue",()=>ManageAccount("请核对游戏和 UID，再选择「再発行」。确认后旧码将失效。"));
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
        if(closing || busy)return;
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

    void AccountBack(){
        if(!accountPanel.IsEnabled)return;
        if(yostar!=null && yostar.IsOpen){yostar.Dismiss();return;}
        if(IsOpen("Modal") && IsOpen("Confirmation"))ConfirmTransfer(false);
        else if(!IsOpen("AccountMenu") && (section==AccountSection.Devices || section==AccountSection.Transfers))LoadSection(AccountSection.Player);
        else CloseAccount();
    }

    void CloseAccount(){
        revision++;
        if(busy && accountPanel.IsEnabled && yostar!=null)yostar.CancelRead();
        busy=accountRail=false;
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
        Part<StackPanel>("Items").Children.Clear();
        foreach(string name in new[]{"Nickname","Summary","GameTitle","UserId","TransferTitle","ConfirmHint"})
            AccountText(name).Text="";
        Part<Border>("GameIcon").Background=null;
        Part<Border>("TransferIcon").Child=null;
        selectedGame=null;
    }

    async Task<AccountData> ShowYostar(AccountSection purpose,string game,string instruction){
        busy=true;
        LockGames(true);
        Visible("Modal",false);
        Visible("Drawer",false);
        try {
            return await yostar.OpenAsync(purpose,game,instruction);
        } finally {
            busy=false;
            LockGames(false);
            Visible("Drawer",true);
            Part<Border>("Drawer").IsEnabled=true;
        }
    }

    async void VerifyAccount(){
        if(check || busy)return;
        try {
            if(yostar==null){
                var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                         "YostarLauncher","YostarID-JP");
                yostar=new YostarId(window,accountPanel,Src("YostarId.xaml"),profile);
            }
            var result=await ShowYostar(AccountSection.Identity,null,null);
            if(result==null){Command("Verify").Focus();return;}
            SetNickname(result.nickname);
            CloseAccount();
        } catch(Exception){Feedback("无法打开 Yostar ID 验证面板，请检查 WebView2 运行时。");}
    }

    async void SignOut(){
        if(busy)return;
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

    async void ManageAccount(string instruction){
        if(busy || check || yostar==null || !accountRail ||
            (section!=AccountSection.Devices && section!=AccountSection.Transfers) ||
            selectedGame==null || !selectedGame.active || selectedGame.key!=active.accountKey ||
            String.IsNullOrEmpty(selectedGame.uid))return;
        try {
            var page=section;
            await ShowYostar(page,active.jp+"  ·  UID "+selectedGame.uid,instruction);
            if(window.IsVisible)await LoadAccount(page,true);
        }catch(Exception){Feedback("无法载入 Yostar ID 管理面板，请重试。");}
    }

    async void LoadSection(AccountSection page){await LoadAccount(page,false);}

    async Task LoadAccount(AccountSection page,bool returned){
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
        Visible("Back",!player);
        Visible("Refresh",true);
        Visible("Loading",true);
        Command("Refresh").IsEnabled=false;
        Part<StackPanel>("Manage").IsEnabled=false;
        AccountText("Title").Text=player?"个人中心":page==AccountSection.Devices?"デバイス管理":"引継ぎコード管理";
        Part<Border>("GameIcon").Background=new ImageBrush(Store.Image(Path.Combine(game.Assets,"icon.png"))){Stretch=Stretch.UniformToFill};
        AccountText("GameTitle").Text=game.jp;
        AccountText("Nickname").Text=returned?"":nickname;
        AccountText("Summary").Text="正在读取账号资料…";
        Feedback("");
        Part<ScrollViewer>("ListScroll").ScrollToTop();
        Command("Close").Focus();

        // A shared tab can process only one read at a time. Drop superseded requests
        // before issuing a read and again before applying its response to the panel.
        await accountRequests.WaitAsync();
        try {
            if(request!=revision || game!=active)return;
            AccountData result=check?TestPlayer(game.accountKey):
                returned?await yostar.ReturnToProfile(page,game.accountKey):await yostar.Read(page,game.accountKey);
            if(request!=revision || game!=active)return;
            if(result.error=="guest"){
                SetNickname(null);
                Welcome(AccountGuest);
                return;
            }
            if(result.error!=null){
                if(returned){SetNickname(null);Welcome("无法确认当前账号，请重新验证。");return;}
                AccountText("Summary").Text="暂时无法读取资料";
                Feedback("请检查网络后刷新，或重新登录 Yostar ID。");
                return;
            }
            SetNickname(result.nickname);
            AccountText("Nickname").Text=String.IsNullOrWhiteSpace(nickname)?"—":nickname;
            RenderAccount(result.game);
        } catch(Exception) {
            if(request==revision)AccountText("Summary").Text="资料读取失败，请刷新后重试。";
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
            summary.Text="UID  "+game.uid+"     ·     "+devices.Length+" 台设备";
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

    Border DeviceRow(AccountDevice device){
        var row=new DockPanel();
        row.Children.Add(DeviceIcon(device.type));
        var stack=new StackPanel();
        string name=String.Join(" · ",new[]{device.type,device.model}.Where(v=>!String.IsNullOrEmpty(v)).Distinct());
        if(name.Length==0)name="デバイス";
        stack.Children.Add(RowText(name,14,"#F5F5F8"));
        string last=device.last>0?DateTimeOffset.FromUnixTimeSeconds(device.last).ToLocalTime().ToString("yyyy/MM/dd  HH:mm"):"—";
        var date=RowText("最終ログイン   "+last,12,"#B0B0BB");
        date.Margin=new Thickness(0,4,0,0);
        stack.Children.Add(date);
        string target=name+"  ·  "+last+"（本地时间）";
        var remove=ButtonFor("削除","删除设备 "+target,()=>ManageAccount("请核对设备后在下方确认删除  "+target));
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
        var game=selectedGame;
        Visible("Modal",true);
        Part<Border>("Drawer").IsEnabled=false;
        AccountText("TransferTitle").Text=active.jp;
        AccountText("UserId").Text=game.uid;
        Part<Border>("TransferIcon").Child=new Border{CornerRadius=new CornerRadius(12),Background=Part<Border>("GameIcon").Background};
        ConfirmTransfer(false);
    }

    void ConfirmTransfer(bool confirm){
        LockGames(confirm);
        Visible("Transfer",!confirm);
        Visible("Confirmation",confirm);
        AccountText("ConfirmHint").Text=active.jp+"  ·  UID "+selectedGame.uid+"\n下一步由 Yostar ID 中心确认。";
        Command(confirm?"Cancel":"CardClose").Focus();
    }

    static AccountData TestPlayer(string key){
        AccountGame game;
        switch(key){
            case "nova":game=new AccountGame{uid="DEMO-1000",name="Hikari",level="53"};break;
            case "mj":game=new AccountGame{uid="DEMO-1002",name="Hikari",level3="雀士 2",level4="雀傑 1"};break;
            case "ark":game=new AccountGame{uid="DEMO-1003",name="ドクター",level="96"};break;
            case "ba":game=new AccountGame{uid="DEMO-1004",name="先生",level="88"};break;
            case "azurpro":game=new AccountGame{uid="DEMO-1005",name="Hikari",level="35"};break;
            default:return new AccountData{nickname="テスト"};
        }
        game.key=key;
        game.active=true;
        game.devices=new[]{
            new AccountDevice{type="PC",model="Windows",last=1796682600},
            new AccountDevice{type="Web",model="Chrome",last=1796641200},
            new AccountDevice{type="iOS",model="iPhone",last=1796534700},
            new AccountDevice{type="Android",model="Pixel",last=1796484700}
        }.Take(key=="mj"?1:key=="ark"?4:2).ToArray();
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
        AccountClick("Back");
        AccountClick("Transfers");
        if(!IsOpen("Modal") || AccountText("UserId").Text!="DEMO-1003")throw new Exception("Transfer selection");
        CheckAccountSwitch("StellaSora_JP","nova","DEMO-1000");
        Snapshot("yostar-code.png",1000,620);
        if(!IsOpen("Modal") || AccountText("UserId").Text!="DEMO-1000")throw new Exception("Stale transfer UID");
        AccountClick("Reissue");
        Snapshot("yostar-confirm.png",1000,620);
        CheckRail();
        if(CanSwitchAccountGame || !AccountText("ConfirmHint").Text.Contains("DEMO-1000"))
            throw new Exception("Reissue must lock its target");
        AccountBack();
        if(!IsOpen("Transfer") || !CanSwitchAccountGame)throw new Exception("Cancel reissue");
        CheckAccountSwitch("BlueArchive_JP","ba","DEMO-1004");
        if(AccountText("UserId").Text!="DEMO-1004")throw new Exception("Cross-game transfer state");
        AccountClick("CardClose");
        CheckAccountSwitch("AZUPRO_JP","azurpro","DEMO-1005");
        if(IsOpen("Modal") || AccountText("UserId").Text!="")throw new Exception("Stale transfer content");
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
