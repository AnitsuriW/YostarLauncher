using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace YostarDesktop {
 internal sealed partial class Desktop {
    Grid accountPanel;
    YostarId yostar;
    AccountSection section;
    AccountGame selectedGame;
    string nickname;
    bool sample,busy,accountRail;
    readonly SemaphoreSlim accountRequests=new SemaphoreSlim(1,1);
    bool CanSwitchAccountGame {get{return accountRail && Stack("Games").IsEnabled && accountPanel.IsEnabled;}}
    int revision;
    readonly Dictionary<string,int> sampleRevisions=new Dictionary<string,int>();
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
        Part<Border>("Backdrop").MouseLeftButtonDown+=(s,e)=>CloseAccount();
        Part<Border>("Dim").MouseLeftButtonDown+=(s,e)=>AccountBack();
        On("Close",CloseAccount);
        On("Back",AccountBack);
        On("Preview",()=>{
            sample=true;
            sampleRevisions.Clear();
            SetNickname("Hikari");
            LoadSection(AccountSection.Player);
        });
        On("Personal",()=>LoadSection(AccountSection.Player));
        On("Devices",()=>LoadSection(AccountSection.Devices));
        On("Transfers",()=>LoadSection(AccountSection.Transfers));
        On("Refresh",()=>LoadSection(section));
        On("SignOut",SignOut);
        On("Verify",VerifyAccount);
        On("Official",ManageAtSite);
        On("CardClose",AccountBack);
        On("Reveal",()=>{
            if(!sample){ManageAtSite();return;}
            if(check)return;
            try {
                Clipboard.SetText(AccountText("Protected").Text);
                Command("Reveal").Content="已复制示例码";
            } catch(System.Runtime.InteropServices.ExternalException){Command("Reveal").Content="复制失败，请重试";}
        });
        On("Reissue",()=>ConfirmTransfer(true));
        On("Cancel",()=>ConfirmTransfer(false));
        On("Continue",()=>{
            if(!sample){ManageAtSite();return;}
            sampleRevisions[selectedGame.key]++;
            ShowTransfer();
        });
        Get<Grid>("Scene").SizeChanged+=(s,e)=>{
            if(IsOpen("AccountMenu"))PositionMenu();
            if(accountRail)PositionDrawer();
        };
        Get<Grid>("Layout").SizeChanged+=(s,e)=>{if(accountRail)PositionDrawer();};
        window.Closed+=(s,e)=>{revision++;if(yostar!=null)yostar.Dispose();};
    }

    void SetNickname(string value){
        nickname=value;
        string display=value==null?"登录":String.IsNullOrWhiteSpace(value)?"Yostar ID":value;
        Text("LoginLabel").Text=(sample?"示例 · ":"")+display;
        Show("LoginDot",value!=null);
        string tip=value==null?"登录日本 Yostar ID":Text("LoginLabel").Text+" · 个人中心";
        Btn("Login").ToolTip=tip;
        System.Windows.Automation.AutomationProperties.SetName(Btn("Login"),tip);
    }

    void OpenAccount(){
        if(closing || busy)return;
        InitAccount();
        if(nickname==null){Welcome("");return;}
        DisplayAccount(true);
        Command("SignOut").Content=sample?"退出预览":"退出登录";
        PositionMenu();
        Command("Personal").Focus();
    }

    void PositionMenu(){
        var scene=Get<Grid>("Scene");
        var login=Btn("Login");
        Point p=login.TranslatePoint(new Point(0,login.ActualHeight),scene);
        Part<Border>("AccountMenu").Margin=new Thickness(Math.Max(8,Math.Min(p.X,scene.ActualWidth-204)),p.Y+7,0,0);
    }

    // Leave the launcher's existing game buttons outside the account overlay.
    void PositionDrawer(){
        var layout=Get<Grid>("Layout");
        double edge=(Get<Grid>("Scene").ActualWidth-layout.ActualWidth)/2+layout.ColumnDefinitions[0].ActualWidth;
        Get<Border>("AccountShade").Margin=new Thickness(accountRail?Math.Max(0,edge):0,0,0,0);
    }

    void DisplayAccount(bool menu){
        accountRail=!menu && section!=AccountSection.Identity;
        var layout=Get<Grid>("Layout");
        var stage=Get<Grid>("StageFrame");
        var blur=(System.Windows.Media.Effects.Effect)window.FindResource("Frost");
        layout.IsEnabled=accountRail;
        layout.Effect=menu || accountRail?null:blur;
        stage.IsEnabled=Btn("Options").IsEnabled=!accountRail;
        stage.Effect=accountRail?blur:null;
        Stack("Games").IsEnabled=true;
        PositionDrawer();
        Part<Border>("Backdrop").Background=menu?Brushes.Transparent:BrushOf("#64000000");
        Visible("AccountMenu",menu);
        Visible("Drawer",!menu);
        Visible("Sample",sample);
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
        if(IsOpen("Modal") && IsOpen("Confirmation"))ConfirmTransfer(false);
        else if(accountRail && section!=AccountSection.Player)LoadSection(AccountSection.Player);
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
        Get<Grid>("Layout").IsEnabled=Get<Grid>("StageFrame").IsEnabled=true;
        Btn("Options").IsEnabled=Stack("Games").IsEnabled=true;
        Get<Grid>("Layout").Effect=Get<Grid>("StageFrame").Effect=null;
        Btn("Login").Focus();
    }

    void ClearRows(){
        Part<StackPanel>("Items").Children.Clear();
        foreach(string name in new[]{"Nickname","Summary","GameTitle","UserId","TransferTitle","Protected","ConfirmHint"})
            AccountText(name).Text="";
        Part<Border>("GameIcon").Background=null;
        Part<Border>("TransferIcon").Child=null;
        selectedGame=null;
    }

    void VerifyAccount(){
        if(check || busy)return;
        try {
            if(yostar==null){
                var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                         "YostarLauncher","YostarID-JP");
                yostar=new YostarId(window,Src("YostarId.xaml"),profile);
            }
            var result=yostar.Open(AccountSection.Identity,null);
            if(result==null)return;
            SetNickname(result.nickname);
            CloseAccount();
        } catch(Exception){Feedback("无法打开 Yostar ID 验证窗口，请检查 WebView2 运行时。");}
    }

    async void SignOut(){
        if(busy)return;
        if(!sample && MessageBox.Show(window,"清除启动器保存的官网会话和本次显示的资料？游戏和外部浏览器不受影响。",
            "退出登录",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        busy=true;
        accountPanel.IsEnabled=false;
        try {
            if(!sample)await yostar.ClearSession();
            sample=false;
            SetNickname(null);
            CloseAccount();
        } catch(Exception){
            if(window.IsVisible)Warn("清除会话失败，请重试或在官网退出登录。");
        } finally {busy=false;accountPanel.IsEnabled=true;}
    }

    async void ManageAtSite(){
        if(sample || busy || check || yostar==null || !accountRail ||
            (section!=AccountSection.Devices && section!=AccountSection.Transfers) ||
            selectedGame==null || !selectedGame.active || selectedGame.key!=active.accountKey ||
            String.IsNullOrEmpty(selectedGame.uid))return;
        try {
            yostar.Open(section,active.jp+"  ·  UID "+selectedGame.uid);
            await LoadAccount(section==AccountSection.Devices?section:AccountSection.Player,true);
        }catch(Exception){Feedback("无法打开官方管理页面，请重试。");}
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
        Visible("Official",false);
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
            AccountData result=sample?Demo(game.accountKey):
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
            Command("Official").Content="在官网管理设备";
            Visible("Official",!sample && devices.Length>0);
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

    static Border DeviceRow(AccountDevice device){
        var row=new DockPanel();
        var icon=RowText(device.type=="Windows"?"\uE7F4":"\uE8EA",20,"#D7D7DF");
        icon.FontFamily=new FontFamily("Segoe MDL2 Assets");
        icon.Width=37;
        row.Children.Add(icon);
        var stack=new StackPanel();
        string name=String.Join(" · ",new[]{device.type,device.model}.Where(v=>!String.IsNullOrEmpty(v)).Distinct());
        stack.Children.Add(RowText(name.Length==0?"デバイス":name,14,"#F5F5F8"));
        string last=device.last>0?DateTimeOffset.FromUnixTimeSeconds(device.last).ToLocalTime().ToString("yyyy/MM/dd  HH:mm"):"—";
        var date=RowText("最終ログイン   "+last,12,"#B0B0BB");
        date.Margin=new Thickness(0,4,0,0);
        stack.Children.Add(date);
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
        if(sample && !sampleRevisions.ContainsKey(game.key))sampleRevisions[game.key]=0;
        AccountText("Protected").Text=sample?"DEMO-"+game.key.ToUpperInvariant()+"-"+sampleRevisions[game.key].ToString("D3"):"仅在官网显示";
        AccountText("TransferHint").Text=sample?"示例数据，仅演示界面。再发行不会改变真实账号。":"请在官网核对当前游戏和 UID。引继码只在官网显示。";
        Part<Border>("TransferIcon").Child=new Border{CornerRadius=new CornerRadius(12),Background=Part<Border>("GameIcon").Background};
        Command("Reveal").Content=sample?"复制示例码":"在官网查看并复制";
        ConfirmTransfer(false);
    }

    void ConfirmTransfer(bool confirm){
        Stack("Games").IsEnabled=!confirm;
        Visible("Transfer",!confirm);
        Visible("Confirmation",confirm);
        AccountText("ConfirmHint").Text=active.jp+"  ·  UID "+selectedGame.uid+
            (sample?"\n只会更新本地示例码。":"\n请在官网核对游戏和 UID，再确认再发行。");
        Command("Continue").Content=sample?"模拟再发行":"前往官网确认";
        Command(confirm?"Cancel":"CardClose").Focus();
    }

    static AccountData Demo(string key){
        AccountGame game;
        switch(key){
            case "nova":game=new AccountGame{uid="DEMO-1000",name="Hikari",level="53"};break;
            case "mj":game=new AccountGame{uid="DEMO-1002",name="Hikari",level3="雀士 2",level4="雀傑 1"};break;
            case "ark":game=new AccountGame{uid="DEMO-1003",name="ドクター",level="96"};break;
            case "ba":game=new AccountGame{uid="DEMO-1004",name="先生",level="88"};break;
            case "azurpro":game=new AccountGame{uid="DEMO-1005",name="Hikari",level="35"};break;
            default:return new AccountData{nickname="Hikari"};
        }
        game.key=key;
        game.active=true;
        game.devices=new[]{
            new AccountDevice{type="Windows",model="Desktop",last=1796682600},
            new AccountDevice{type="iOS",model="iPhone",last=1796534700},
            new AccountDevice{type="Android",model="Pixel",last=1796484700}
        }.Take(key=="mj"?1:key=="ark"?3:2).ToArray();
        return new AccountData{nickname="Hikari",game=game};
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

    void CheckAccount(){
        OpenAccount();
        Snapshot("yostar-login.png",1392,758);
        AccountClick("Preview");
        Snapshot("yostar-profile.png",1000,620);
        var rows=Part<StackPanel>("Items").Children;
        if(rows.Count!=1 || selectedGame.key!="ark" || !Text("LoginLabel").Text.Contains("Hikari"))
            throw new Exception("Expected the current player only");
        CloseAccount();
        OpenAccount();
        Snapshot("yostar-id.png",1000,620);
        AccountClick("Personal");
        CheckAccountSwitch("MajSoul_JP","mj","DEMO-1002");
        Snapshot("yostar-majsoul.png",1000,620);
        if(((StackPanel)((Border)rows[0]).Child).Children.Count!=4)throw new Exception("Mahjong ranks missing");
        AccountClick("Devices");
        if(rows.Count!=1)throw new Exception("Wrong mahjong devices");
        CheckAccountSwitch("Arknights_JP","ark","DEMO-1003");
        Snapshot("yostar-devices.png",1000,620);
        if(section!=AccountSection.Devices || rows.Count!=3)throw new Exception("Wrong Arknights devices");
        AccountClick("Back");
        AccountClick("Transfers");
        if(!IsOpen("Modal") || AccountText("UserId").Text!="DEMO-1003")throw new Exception("Transfer selection");
        CheckAccountSwitch("StellaSora_JP","nova","DEMO-1000");
        Snapshot("yostar-code.png",1000,620);
        if(!IsOpen("Modal") || AccountText("UserId").Text!="DEMO-1000")throw new Exception("Stale transfer UID");
        AccountClick("Reissue");
        Snapshot("yostar-confirm.png",1000,620);
        if(CanSwitchAccountGame || !AccountText("ConfirmHint").Text.Contains("DEMO-1000"))
            throw new Exception("Reissue must lock its target");
        AccountBack();
        if(!IsOpen("Transfer") || sampleRevisions["nova"]!=0)throw new Exception("Cancel reissue");
        AccountClick("Reissue");
        AccountClick("Continue");
        if(!AccountText("Protected").Text.EndsWith("001"))throw new Exception("Preview reissue");
        CheckAccountSwitch("BlueArchive_JP","ba","DEMO-1004");
        if(AccountText("Protected").Text!="DEMO-BA-000")throw new Exception("Cross-game transfer state");
        AccountClick("CardClose");
        CheckAccountSwitch("AZUPRO_JP","azurpro","DEMO-1005");
        if(IsOpen("Modal") || AccountText("UserId").Text!="")throw new Exception("Stale transfer content");
        CheckAccountSwitch("Arknights_JP","ark","DEMO-1003");
        CloseAccount();
        OpenAccount();
        AccountClick("SignOut");
        if(nickname!=null || rows.Count!=0 || Text("LoginLabel").Text!="登录" || selectedGame!=null || accountRail ||
           !Get<Grid>("StageFrame").IsEnabled || !Btn("Options").IsEnabled)
            throw new Exception("Account data or overlay persisted");
    }
 }
}
