using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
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
    bool sample,busy;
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
            LoadSection(AccountSection.Games);
        });
        On("Personal",()=>LoadSection(AccountSection.Games));
        On("Devices",()=>LoadSection(AccountSection.Devices));
        On("Transfers",()=>LoadSection(AccountSection.Transfers));
        On("Refresh",()=>LoadSection(section));
        On("SignOut",SignOut);
        On("Verify",VerifyAccount);
        On("Official",()=>ManageAtSite(null));
        On("CardClose",HideTransfer);
        On("Reveal",()=>{
            if(!sample){ManageAtSite(selectedGame);return;}
            if(check)return;
            try {
                Clipboard.SetText(AccountText("Protected").Text);
                Command("Reveal").Content="已复制示例码";
            } catch(System.Runtime.InteropServices.ExternalException){Command("Reveal").Content="复制失败，请重试";}
        });
        On("Reissue",()=>ConfirmTransfer(true));
        On("Cancel",()=>ConfirmTransfer(false));
        On("Continue",()=>{
            if(!sample){ManageAtSite(selectedGame);return;}
            sampleRevisions[selectedGame.key]++;
            ShowTransfer(selectedGame);
        });
        Get<Grid>("Scene").SizeChanged+=(s,e)=>{if(IsOpen("AccountMenu"))PositionMenu();};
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

    void DisplayAccount(bool menu){
        var layout=Get<Grid>("Layout");
        layout.IsEnabled=false;
        layout.Effect=menu?null:(System.Windows.Media.Effects.Effect)window.FindResource("Frost");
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
        if(IsOpen("Modal")){
            if(IsOpen("Confirmation"))ConfirmTransfer(false);else HideTransfer();
        } else if(!busy && !IsOpen("AccountMenu") && (section==AccountSection.Transfers || section==AccountSection.Devices)){
            LoadSection(AccountSection.Games);
        } else CloseAccount();
    }

    void CloseAccount(){
        revision++;
        if(busy && accountPanel.IsEnabled && yostar!=null)yostar.CancelRead();
        ClearRows();
        Visible("AccountMenu",false);
        Show("AccountShade",false);
        Get<Grid>("Layout").IsEnabled=true;
        Get<Grid>("Layout").Effect=null;
        Btn("Login").Focus();
    }

    void ClearRows(){
        Part<StackPanel>("Items").Children.Clear();
        AccountText("Nickname").Text=AccountText("UserId").Text=AccountText("Protected").Text="";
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

    async void ManageAtSite(AccountGame game){
        if(sample || busy || check || yostar==null)return;
        if(IsOpen("Modal"))HideTransfer();
        try {
            yostar.Open(section,game==null?null:GameName(game));
            await LoadAccount(section,true);
        }catch(Exception){Feedback("无法打开官方管理页面，请重试。");}
    }

    async void LoadSection(AccountSection page){
        if(!busy)await LoadAccount(page,false);
    }

    async Task LoadAccount(AccountSection page,bool returned){
        int request=++revision;
        busy=true;
        section=page;
        bool gamesPage=page==AccountSection.Games;
        DisplayAccount(false);
        Visible("Welcome",false);
        Visible("Profile",true);
        Visible("Manage",gamesPage);
        Visible("Official",!gamesPage && !sample);
        Visible("Back",!gamesPage);
        Visible("Refresh",true);
        Visible("Loading",true);
        Command("Refresh").IsEnabled=Command("Back").IsEnabled=Command("Official").IsEnabled=false;
        Part<StackPanel>("Manage").IsEnabled=false;
        Command("Official").Content=page==AccountSection.Devices?"在官网管理设备":"在官网管理引继码";
        AccountText("Title").Text=gamesPage?"个人中心":page==AccountSection.Devices?"デバイス管理":"引継ぎコード管理";
        ClearRows();
        AccountText("Nickname").Text=returned?"Yostar ID":Text("LoginLabel").Text;
        AccountText("Summary").Text="正在读取账号资料…";
        Feedback("");
        Part<ScrollViewer>("ListScroll").ScrollToTop();
        Command("Close").Focus();
        try {
            AccountData result=sample?Demo():returned?await yostar.ReturnToProfile(page):await yostar.Read(page);
            if(request!=revision)return;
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
            AccountText("Nickname").Text=String.IsNullOrWhiteSpace(nickname)?"Yostar ID":nickname;
            RenderAccount(result.games);
        } catch(Exception) {
            if(request==revision)Feedback("资料格式有变化，请在 Yostar ID 中心核对。");
        } finally {
            busy=false;
            Visible("Loading",false);
            Command("Refresh").IsEnabled=Command("Back").IsEnabled=true;
            Command("Official").IsEnabled=!sample;
            Part<StackPanel>("Manage").IsEnabled=true;
        }
    }

    static string GameName(AccountGame game){
        switch(game.key){
            case "azur":return "アズールレーン";
            case "ark":return "アークナイツ";
            case "ba":return "ブルーアーカイブ";
            case "mj":return "雀魂";
            case "nova":return "ステラソラ";
            case "azurpro":return "アズールプロミリア";
            default:return game.key??"Yostar";
        }
    }
    static Border AccountIcon(AccountGame game,double size){
        string id=null;
        switch(game.key){
            case "ark":id="Arknights_JP";break;
            case "ba":id="BlueArchive_JP";break;
            case "mj":id="MajSoul_JP";break;
            case "nova":id="StellaSora_JP";break;
            case "azurpro":id="AZUPRO_JP";break;
        }
        var icon=new Border{Width=size,Height=size,CornerRadius=new CornerRadius(size*.22),VerticalAlignment=VerticalAlignment.Center};
        if(id!=null)icon.Background=new ImageBrush(Store.Image(Data(Path.Combine(id,"icon.png")))){Stretch=Stretch.UniformToFill};
        else {
            icon.Background=new LinearGradientBrush(Color.FromRgb(100,208,250),Color.FromRgb(32,80,180),65);
            icon.Child=new TextBlock{Text=game.key=="azur"?"⚓":"Y",FontFamily=new FontFamily("Segoe UI Symbol"),
                Foreground=Brushes.White,FontSize=size*.56,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        }
        return icon;
    }
    static TextBlock RowText(string text,double size,string color){
        return new TextBlock{Text=text,FontSize=size,Foreground=BrushOf(color),TextTrimming=TextTrimming.CharacterEllipsis,
            VerticalAlignment=VerticalAlignment.Center,ToolTip=text};
    }
    static string Attributes(AccountGame game){
        return String.Join("   ·   ",new[]{game.name,String.IsNullOrEmpty(game.level)?null:"Lv. "+game.level,game.server,
            String.IsNullOrEmpty(game.level3)?null:"三麻 "+game.level3,String.IsNullOrEmpty(game.level4)?null:"四麻 "+game.level4}
            .Where(v=>!String.IsNullOrEmpty(v)));
    }

    void RenderAccount(AccountGame[] games){
        bool main=section==AccountSection.Games,devices=section==AccountSection.Devices;
        AccountText("Summary").Text=main?"連携中のゲーム   ·   "+games.Length:
            devices?"选择游戏查看设备和最近登录时间（本地时间）":"选择游戏，查看引继码管理选项";
        var items=Part<StackPanel>("Items").Children;
        if(games.Length==0)items.Add(RowText("暂无关联的游戏",14,"#C0C0CB"));
        foreach(var game in games){
            var row=new DockPanel();
            var image=AccountIcon(game,main?48:40);
            image.Margin=new Thickness(0,0,14,0);
            row.Children.Add(image);
            var details=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            var title=RowText(GameName(game),14,"#FFFFFF");
            title.FontWeight=FontWeights.SemiBold;
            details.Children.Add(title);
            var card=new StackPanel();
            if(main){
                string info=Attributes(game);
                if(info.Length>0)details.Children.Add(RowText(info,13,"#DFDFE6"));
                details.Children.Add(RowText(String.IsNullOrEmpty(game.uid)?"ゲームデータなし":"UID  "+game.uid,12,"#AAABB6"));
                row.Children.Add(details);
                card.Children.Add(new Border{Child=row,Padding=new Thickness(15,10,15,10)});
            }else{
                var list=game.devices??new AccountDevice[0];
                var indicator=RowText("›",22,"#C0C0C9");
                DockPanel.SetDock(indicator,Dock.Right);
                row.Children.Add(indicator);
                string status=devices?list.Length+" 台のデバイス":String.IsNullOrEmpty(game.uid)?"連携済み":"UID  "+game.uid;
                details.Children.Add(RowText(game.active?status:"現在利用できません",12,"#BEBEC8"));
                row.Children.Add(details);
                var expanded=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(15,0,15,10)};
                var button=ButtonFor(row,GameName(game),()=>{
                    if(!devices){ShowTransfer(game);return;}
                    bool show=expanded.Visibility!=Visibility.Visible;
                    expanded.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                    indicator.Text=show?"−":"›";
                    if(show && expanded.Children.Count==0)RenderDevices(game,expanded,list);
                });
                button.IsEnabled=game.active;
                button.Padding=new Thickness(15,10,15,10);
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                card.Children.Add(button);
                card.Children.Add(expanded);
            }
            items.Add(new Border{Child=card,Margin=new Thickness(0,0,6,8),CornerRadius=new CornerRadius(10),Background=BrushOf("#27272D")});
        }
    }

    void RenderDevices(AccountGame game,StackPanel panel,AccountDevice[] devices){
        if(devices.Length==0)panel.Children.Add(RowText("デバイスはありません",13,"#BBBBC5"));
        foreach(var device in devices){
            var stack=new StackPanel();
            string name=String.Join(" · ",new[]{device.type,device.model}.Where(v=>!String.IsNullOrEmpty(v)).Distinct());
            stack.Children.Add(RowText(name.Length==0?"デバイス":name,13,"#F5F5F8"));
            string last=device.last>0?DateTimeOffset.FromUnixTimeSeconds(device.last).ToLocalTime().ToString("yyyy/MM/dd  HH:mm"):"—";
            stack.Children.Add(RowText("最終ログイン   "+last,12,"#B0B0BB"));
            panel.Children.Add(new Border{Child=stack,Padding=new Thickness(0,8,0,8),BorderBrush=BrushOf("#404047"),BorderThickness=new Thickness(0,1,0,0)});
        }
        if(!sample && devices.Length>0){
            var manage=ButtonFor("前往官网选择并删除设备","在官网确认设备",()=>ManageAtSite(game));
            manage.Foreground=BrushOf("#FFDF46");
            manage.HorizontalAlignment=HorizontalAlignment.Right;
            panel.Children.Add(manage);
        }
    }

    void ShowTransfer(AccountGame game){
        selectedGame=game;
        Visible("Modal",true);
        Part<Border>("Drawer").IsEnabled=false;
        AccountText("TransferTitle").Text=GameName(game);
        AccountText("UserId").Text=String.IsNullOrEmpty(game.uid)?"—":game.uid;
        if(sample && !sampleRevisions.ContainsKey(game.key))sampleRevisions[game.key]=0;
        AccountText("Protected").Text=sample?"DEMO-"+game.key.ToUpperInvariant()+"-"+sampleRevisions[game.key].ToString("D3"):"仅在官网显示";
        AccountText("TransferHint").Text=sample?"示例数据，仅演示界面。再发行不会改变真实账号。":"请在官网选择同一款游戏并核对 UID。引继码只在官网显示。";
        Part<Border>("TransferIcon").Child=AccountIcon(game,60);
        Command("Reveal").Content=sample?"复制示例码":"在官网查看并复制";
        ConfirmTransfer(false);
    }
    void ConfirmTransfer(bool confirm){
        Visible("Transfer",!confirm);
        Visible("Confirmation",confirm);
        AccountText("ConfirmHint").Text=sample?"只会更新本地示例码。":"请在官网核对「"+GameName(selectedGame)+"」和 UID，再确认再发行。";
        Command("Continue").Content=sample?"模拟再发行":"前往官网确认";
        Command(confirm?"Cancel":"CardClose").Focus();
    }
    void HideTransfer(){
        Visible("Modal",false);
        Part<Border>("Drawer").IsEnabled=true;
        AccountText("Protected").Text=AccountText("UserId").Text="";
        selectedGame=null;
        Command("Back").Focus();
    }

    static AccountData Demo(){
        var examples=new[]{
            new AccountGame{key="nova",name="Hikari",level="53"},
            new AccountGame{key="azur",name="みなと",level="104",server="横須賀"},
            new AccountGame{key="mj",name="Hikari",level3="雀士 2",level4="雀傑 1"},
            new AccountGame{key="ark",name="ドクター",level="96"},
            new AccountGame{key="ba",name="先生",level="88"},
            new AccountGame{key="azurpro",name="Hikari",level="35"}
        };
        for(int i=0;i<examples.Length;i++){
            examples[i].uid="DEMO-100"+i;
            examples[i].active=true;
            examples[i].devices=new[]{
                new AccountDevice{type="Windows",model="Desktop",last=1796682600},
                new AccountDevice{type="iOS",model="iPhone",last=1796534700}
            };
        }
        return new AccountData{nickname="Hikari",games=examples};
    }

    void AccountClick(string name){
        var button=Command(name);
        if(!button.IsEnabled || button.Visibility!=Visibility.Visible)throw new Exception("Inaccessible account action: "+name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    void CheckAccount(){
        OpenAccount();
        Snapshot("yostar-login.png",1392,758);
        AccountClick("Preview");
        Snapshot("yostar-profile.png",1000,620);
        var rows=Part<StackPanel>("Items").Children;
        if(rows.Count!=6 || !Text("LoginLabel").Text.Contains("Hikari"))throw new Exception("Nickname or games missing");
        CloseAccount();
        OpenAccount();
        Snapshot("yostar-id.png",1000,620);
        AccountClick("Personal");
        AccountClick("Devices");
        ((Button)((StackPanel)((Border)rows[0]).Child).Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Snapshot("yostar-devices.png",1000,620);
        AccountClick("Back");
        AccountClick("Transfers");
        ((Button)((StackPanel)((Border)rows[0]).Child).Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Snapshot("yostar-code.png",1000,620);
        AccountClick("Reissue");
        Snapshot("yostar-confirm.png",1000,620);
        AccountBack();
        if(!IsOpen("Transfer") || sampleRevisions["nova"]!=0)throw new Exception("Cancel reissue");
        AccountClick("Reissue");
        AccountClick("Continue");
        if(!AccountText("Protected").Text.EndsWith("001"))throw new Exception("Preview reissue");
        AccountBack();
        AccountBack();
        AccountBack();
        OpenAccount();
        AccountClick("SignOut");
        if(nickname!=null || rows.Count!=0 || Text("LoginLabel").Text!="登录" || AccountText("UserId").Text!="")
            throw new Exception("Account data persisted");
    }
 }
}
