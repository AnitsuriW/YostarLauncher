using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using DrawingPath=System.Windows.Shapes.Path;

[assembly:AssemblyTitle(YostarDesktop.L.AppName)]
[assembly:AssemblyProduct(YostarDesktop.L.AppName)]

namespace YostarDesktop {
 internal sealed partial class Desktop {
    readonly Window window;
    readonly Game[] games;
    readonly Dictionary<string,string> icons;
    readonly Dictionary<string,DateTime> started=new Dictionary<string,DateTime>();
    readonly DispatcherTimer slide=new DispatcherTimer(), running=new DispatcherTimer(), predownloadHideTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
    readonly bool check;
    readonly Brush selectedBrush=BrushOf("#F2F2F2");
    readonly FontFamily japanese=new FontFamily("Noto Sans JP, Meiryo, Yu Gothic Medium, Yu Gothic");
    readonly XmlLanguage japan=XmlLanguage.GetLanguage("ja-JP");
    static Brush VerticalGradient(string top,string mid,double midOffset,string bottom){
        var b=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        b.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(top),0.0));
        b.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(mid),midOffset));
        b.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(bottom),1.0));
        b.Freeze();
        return b;
    }
    sealed class ActionButtonStyle {
        public Thickness Margin;
        public HorizontalAlignment Align=HorizontalAlignment.Center;
        public ActionFont Ja,Zh,En;
        public string NormalColor="#FFFFFF",HoverColor="#FFFFFF",ShadowColor,HoverShadowColor;
        public Brush NormalBrush,HoverBrush;
        public double ShadowBlur=6,ShadowOpacity=0.85,HoverShadowBlur,HoverShadowOpacity;
    }
    static readonly Dictionary<string,ActionButtonStyle> ActionStyles=new Dictionary<string,ActionButtonStyle>{
        {"AZUPRO_JP",new ActionButtonStyle{
            Margin=new Thickness(110,20,34,20),
            NormalColor="#FFFFFF",HoverColor="#FFFFFF",
            ShadowColor="#1D4CA3",ShadowBlur=6,ShadowOpacity=0.85,
            HoverShadowColor="#4C9AFF",HoverShadowBlur=10,HoverShadowOpacity=1.0,
            Ja=new ActionFont(22,FontWeights.Black,"Noto Serif JP","Yu Mincho","BIZ UDPMincho"){OffsetY=-1.0,WrapOnSpace=true,WrapSize=15,WrapLineHeight=14.5,WrapOffsetY=0.5},
            Zh=new ActionFont(20,FontWeights.Black,"Noto Serif SC","STZhongsong","SimSun"){OffsetY=-1.0,WrapOnSpace=true,WrapSize=15.5,WrapLineHeight=15,WrapOffsetY=0.5},
            En=new ActionFont(22,FontWeights.Bold,"Georgia","Cambria","Times New Roman"){OffsetY=-0.5,WrapOnSpace=true,WrapSize=16.5,WrapLineHeight=15.5,WrapOffsetY=0.5}}},
        {"Arknights_JP",new ActionButtonStyle{
            Margin=new Thickness(35,16,70,27),Align=HorizontalAlignment.Left,
            NormalColor="#000000",HoverColor="#00B4FF",
            Ja=new ActionFont(27,FontWeights.Black,"Noto Sans JP","@tab","Meiryo","Yu Gothic"){BundledWeight=FontWeights.Bold,OffsetY=-1.5},
            Zh=new ActionFont(27,FontWeights.Black,"Noto Sans SC","Microsoft YaHei UI","SimHei"){OffsetY=-1.5},
            En=new ActionFont(24,FontWeights.Black,"Noto Sans JP","Noto Sans SC","Segoe UI","Bahnschrift","Arial"){Uppercase=true,OffsetY=0.5}}},
        {"StellaSora_JP",new ActionButtonStyle{
            Margin=new Thickness(24,15,24,17),
            NormalColor="#264278",HoverColor="#FFFFFF",
            Ja=new ActionFont(31,FontWeights.Bold,"Noto Sans JP","Meiryo","Yu Gothic"){OffsetY=-2.5},
            Zh=new ActionFont(34,FontWeights.Bold,"Noto Sans SC","Microsoft YaHei UI","DengXian"){OffsetY=-2.0},
            En=new ActionFont(24,FontWeights.ExtraBold,"@action_en","Segoe UI","Century Gothic","Arial"){Uppercase=true}}},
        {"BlueArchive_JP",new ActionButtonStyle{
            Margin=new Thickness(28,18,28,18),
            NormalColor="#4B2116",HoverColor="#2D4664",
            Ja=new ActionFont(24,FontWeights.Black,"Noto Sans JP","Meiryo","Yu Gothic"){OffsetY=-2.0},
            Zh=new ActionFont(25,FontWeights.Black,"Noto Sans SC","Microsoft YaHei UI","SimHei"){OffsetY=-2.0},
            En=new ActionFont(25,FontWeights.Black,"Segoe UI","Noto Sans JP","Arial"){OffsetY=-1.5}}},
        {"MajSoul_JP",new ActionButtonStyle{
            Margin=new Thickness(34,20,34,20),
            NormalColor="#6B2414",HoverColor="#6B2414",
            NormalBrush=VerticalGradient("#2B1C14","#642214",0.6,"#892616"),
            HoverBrush=VerticalGradient("#2B1C14","#642214",0.6,"#892616"),
            ShadowColor="#FFFBF0",ShadowBlur=5,ShadowOpacity=1.0,
            Ja=new ActionFont(28,FontWeights.Bold,"@date","UD Digi Kyokasho N","Yu Mincho","Meiryo"){BundledWeight=FontWeights.Normal,OffsetY=0.5},
            Zh=new ActionFont(31,FontWeights.Black,"STXinwei","STXingkai","Noto Serif SC","STZhongsong","KaiTi"){ExtraStroke=1.0,OffsetY=-1.5,StrokeOffsetY=0.0},
            En=new ActionFont(28,FontWeights.Bold,"@date","Georgia","Cambria"){Uppercase=true,ExtraStroke=1.3}}}
    };
    BitmapSource startArt,hoverArt,actionArt,actionHoverArt;
    Game active,installDialogGame,predownloadDialogGame;
    List<Group> groups;
    List<Banner> banners;
    int tab, page;
    bool immersive,closing,playHovered,downloadPreview,isPlayReady,marqueeRunning,updatingPredownloadLimitUi,predownloadBtnHovered,predownloadCardHovered,predownloadHoverPreview;
    bool windowActive=true,windowMinimized;
    readonly DispatcherTimer noticeTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    readonly Dictionary<Game,Tuple<string,string,string>> installErrors=new Dictionary<Game,Tuple<string,string,string>>();
    DateTime lastBgUiRefreshUtc=DateTime.MinValue;
    string marqueeText,predownloadPreviewLocalVersion;
    double marqueeClipWidth;
    TaskCompletionSource<bool> appDialogResult,installDialogResult;
    LauncherRelease pendingAppUpdate;
    bool appUpdateChecking,appUpdateApplying;
    CancellationTokenSource appUpdateCts,predownloadPlanCts;
    static string Data(string file){return Path.Combine(Store.Root,"assets",file);}
    static string Config(string file){return Path.Combine(Store.Root,"config",file);}
    static string Ui(string file){return Path.Combine(Store.Root,"src","ui",file);}
    static Brush BrushOf(string color){return (Brush)new BrushConverter().ConvertFromString(color);}
    T Get<T>(string name) where T:class {return (T)window.FindName(name);}
    Button Btn(string name){return Get<Button>(name);}
    StackPanel Stack(string name){return Get<StackPanel>(name);}
    TextBlock Text(string name){return Get<TextBlock>(name);}
    void Show(string name,bool visible){Get<UIElement>(name).Visibility=visible?Visibility.Visible:Visibility.Collapsed;}
    static Button ButtonFor(object content,string tip,Action action) {
        var b=new Button{Content=content,ToolTip=tip};
        System.Windows.Automation.AutomationProperties.SetName(b,tip);
        b.Click+=(s,e)=>action();
        return b;
    }
    void Bind(string name,Action action){Btn(name).Click+=(s,e)=>action();}
    void Save(){Store.Save(Store.SettingsFile,Store.Config);}
    void Warn(string message){
        if(check)return;
        if(window!=null && window.IsVisible && (yostar==null || !yostar.IsOpen))
            ShowAppDialogAsync(L.AppName,message,L.Ok,null,false);
        else ShowStandaloneDialog(L.AppName,message);
    }

    Task<bool> ShowAppDialogAsync(string title,string message,string confirmLabel=null,string cancelLabel=null,bool danger=false){
        if(appDialogResult!=null){appDialogResult.TrySetResult(false);appDialogResult=null;}
        var tcs=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        appDialogResult=tcs;
        var badge=Get<Border>("AppDialogBadge");
        var icon=Text("AppDialogIcon");
        icon.Text=danger?"\uE7BA":"\uE946";
        badge.Background=BrushOf(danger?"#2ED93832":"#26FFDE22");
        icon.Foreground=BrushOf(danger?"#FF7B73":"#FFDE22");
        Text("AppDialogTitle").Text=title??L.AppName;
        Text("AppDialogMessage").Text=message??"";
        var confirm=Btn("AppDialogConfirm");
        confirm.Content=String.IsNullOrEmpty(confirmLabel)?L.Ok:confirmLabel;
        confirm.Background=BrushOf(danger?"#D93832":"#FFDE22");
        confirm.Foreground=danger?Brushes.White:BrushOf("#17171B");
        var cancel=Btn("AppDialogCancel");
        bool hasCancel=!String.IsNullOrEmpty(cancelLabel);
        cancel.Content=hasCancel?cancelLabel:L.Cancel;
        cancel.Visibility=hasCancel?Visibility.Visible:Visibility.Collapsed;
        Show("AppDialog",true);
        (hasCancel && danger?cancel:confirm).Focus();
        return tcs.Task;
    }

    void CloseAppDialog(bool accepted){
        var tcs=appDialogResult;
        appDialogResult=null;
        if(Get<Grid>("AppDialog").Visibility==Visibility.Visible)Show("AppDialog",false);
        UpdatePredownloadUi();
        if(tcs!=null)tcs.TrySetResult(accepted);
    }

    static void ShowStandaloneDialog(string title,string message){
        try {
            var dlg=new Window{
                Width=420,SizeToContent=SizeToContent.Height,WindowStyle=WindowStyle.None,AllowsTransparency=true,
                Background=Brushes.Transparent,ResizeMode=ResizeMode.NoResize,
                WindowStartupLocation=WindowStartupLocation.CenterScreen,ShowInTaskbar=true,
                Title=title??L.AppName,FontFamily=L.UiFont,Language=L.UiLanguage,FontSize=13
            };
            var card=new Border{
                Background=BrushOf("#1B1B1F"),BorderBrush=BrushOf("#3C3C42"),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(16),Padding=new Thickness(24,22,24,22),Margin=new Thickness(12),
                Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=16,ShadowDepth=4,Opacity=0.45,Direction=270}
            };
            var stack=new StackPanel();
            var header=new DockPanel();
            var badge=new Border{Width=34,Height=34,CornerRadius=new CornerRadius(17),
                Background=BrushOf("#26FFDE22"),Margin=new Thickness(0,0,12,0),
                Child=new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,
                    Foreground=BrushOf("#FFDE22"),Text="\uE946",HorizontalAlignment=HorizontalAlignment.Center,
                    VerticalAlignment=VerticalAlignment.Center}};
            header.Children.Add(badge);
            header.Children.Add(new TextBlock{Text=title??L.AppName,FontSize=16,FontWeight=FontWeights.SemiBold,
                Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center});
            stack.Children.Add(header);
            stack.Children.Add(new TextBlock{Text=message??"",Foreground=BrushOf("#D2D3D8"),FontSize=14,
                LineHeight=22,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(46,10,4,0)});
            var ok=new Button{Content=L.Ok,MinWidth=88,Height=36,Padding=new Thickness(18,0,18,0),
                HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,22,0,0),
                Background=BrushOf("#FFDE22"),Foreground=BrushOf("#17171B"),FontWeight=FontWeights.SemiBold,
                Cursor=Cursors.Hand,BorderThickness=new Thickness(0)};
            ok.Click+=(s,e)=>dlg.Close();
            stack.Children.Add(ok);
            card.Child=stack;
            card.MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)dlg.DragMove();};
            dlg.KeyDown+=(s,e)=>{if(e.Key==Key.Escape || e.Key==Key.Enter)dlg.Close();};
            dlg.Content=card;
            dlg.ShowDialog();
        } catch(Exception) {
            MessageBox.Show(message,title??L.AppName,MessageBoxButton.OK,MessageBoxImage.Information);
        }
    }
    readonly BitmapSource lightIcon=Store.Image(Data("mark.png"));
    readonly BitmapSource sidebarLogo=Store.Image(Data("Yostar-logo2.png"));
    readonly BitmapSource darkIcon;
    static BitmapSource DarkWindowIcon(BitmapSource logo){
        var visual=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
        // Match the visible bounds of mark.png on its 256 px canvas.
        using(var dc=visual.RenderOpen())dc.DrawImage(logo,new Rect(21,20,218,218));
        var icon=new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);
        icon.Render(visual);
        icon.Freeze();
        return icon;
    }
    static bool DarkSystem(){
        try{
            using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")){
                if(key==null)return false;
                object mode=key.GetValue("SystemUsesLightTheme")??key.GetValue("AppsUseLightTheme");
                return Object.Equals(mode,0);
            }
        }catch(System.Security.SecurityException){return false;}
        catch(UnauthorizedAccessException){return false;}
        catch(IOException){return false;}
    }
    void ApplyIcon(bool dark){
        var icon=dark?darkIcon:lightIcon;
        if(window.Icon!=icon)window.Icon=icon;
    }
    IntPtr ThemeChanged(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled){
        const int WM_SETTINGCHANGE=0x001A,WM_THEMECHANGED=0x031A;
        if(message==WM_SETTINGCHANGE||message==WM_THEMECHANGED)
            window.Dispatcher.InvokeAsync(()=>ApplyIcon(DarkSystem()));
        return IntPtr.Zero;
    }
    void ApplyWindowLocalization(){
        window.FontFamily=L.UiFont;
        window.Language=L.UiLanguage;
        window.Title=L.AppName;
        Get<Border>("Emblem").ToolTip=L.AppName;
        var opt=Btn("Options");
        opt.ToolTip=L.T("游戏管理和显示选项","ゲーム管理・表示オプション","Game & Display Options");
        System.Windows.Automation.AutomationProperties.SetName(opt,L.T("游戏管理","ゲーム管理","Game Options"));
        var loginBtn=Btn("Login");
        loginBtn.ToolTip=L.LoginYostarId;
        System.Windows.Automation.AutomationProperties.SetName(loginBtn,L.LoginYostarId);
        Text("LoginLabel").Text=L.LoginShort;
        Text("LoginLabel").FontFamily=L.UiFont;
        var pay=Btn("Pay");
        string payLabel=L.T("充值中心","チャージセンター","Top-Up Center");
        pay.ToolTip=payLabel;
        System.Windows.Automation.AutomationProperties.SetName(pay,payLabel);
        var set=Btn("Settings");
        string setLabel=L.T("启动器设置","ランチャー設定","Launcher Settings");
        set.ToolTip=setLabel;
        System.Windows.Automation.AutomationProperties.SetName(set,setLabel);
        var min=Btn("Min");
        string minLabel=L.T("最小化","最小化","Minimize");
        min.ToolTip=minLabel;
        System.Windows.Automation.AutomationProperties.SetName(min,minLabel);
        var exit=Btn("Exit");
        exit.ToolTip=L.Close;
        System.Windows.Automation.AutomationProperties.SetName(exit,L.Close);
        var more=Btn("More");
        string moreLabel=L.T("查看全部公告","すべてのお知らせを見る","View All News");
        more.ToolTip=moreLabel;
        System.Windows.Automation.AutomationProperties.SetName(more,moreLabel);
        Text("SettingsHeading").Text=L.T("设置","設定","Settings");
        Get<RadioButton>("GeneralTab").Content=L.T("启动器设置","ランチャー設定","General");
        Get<RadioButton>("AboutTab").Content=L.T("关于","バージョン情報","About");
        var done=Btn("Done");
        done.ToolTip=L.T("关闭设置 (Esc)","設定を閉じる (Esc)","Close Settings (Esc)");
        System.Windows.Automation.AutomationProperties.SetName(done,L.T("关闭设置","設定を閉じる","Close Settings"));
        Get<GroupBox>("StartupGroup").Header=L.T("启动设置","起動設定","Startup");
        Get<CheckBox>("Minimize").Content=L.T("游戏启动后最小化","ゲーム起動後に最小化","Minimize after launching game");
        Text("MinimizeHint").Text=L.T("启动游戏后，自动最小化启动器窗口","ゲームを起動すると、ランチャーを自動で最小化します","Automatically minimize the launcher window when a game starts");
        Get<GroupBox>("UpdateGroup").Header=L.T("更新设置","更新設定","Updates");
        Get<CheckBox>("Online").Content=L.T("联网同步与检查更新","オンライン同期と更新確認","Sync online content & check for updates");
        Text("OnlineHint").Text=L.T("自动同步官方公告和活动图片，检查游戏及官方启动器版本","公式お知らせ・バナー画像を同期し、ゲームとランチャーの更新を確認します","Sync official news and banners, and check game and launcher updates");
        var logoGroup=Get<GroupBox>("LogoGroup");
        string logoHeader=L.T("游戏 Logo","ゲームロゴ","Game Logo");
        logoGroup.Header=logoHeader;
        var logoMode=Get<ListBox>("LogoMode");
        System.Windows.Automation.AutomationProperties.SetName(logoMode,logoHeader);
        Get<ListBoxItem>("LogoAuto").Content=L.T("自动识别","自動判定","Auto-detect");
        Get<ListBoxItem>("LogoAlways").Content=L.T("始终显示 Logo","常にロゴを表示","Always show logo");
        Get<ListBoxItem>("LogoOriginal").Content=L.T("仅使用官方背景","公式背景のみ使用","Original artwork only");
        Get<GroupBox>("GameManageGroup").Header=L.T("游戏管理","ゲーム管理","Game Management");
        Btn("Refresh").Content=L.T("检查更新","更新を確認","Check Updates");
        Text("GameUpdateLabel").Text=L.T("游戏更新","ゲーム更新","Game Update");
        Text("LauncherLabel").Text=L.T("官方启动器","公式ランチャー","Official Launcher");
        Btn("UpdateLauncher").Content=L.T("打开原版更新","公式ランチャーを開く","Open Official Updater");
        Text("GameDirLabel").Text=L.T("游戏目录","ゲームフォルダ","Game Folder");
        Btn("Locate").Content=L.T("选择目录","フォルダ選択","Browse");
        Text("UninstallLabel").Text=L.T("卸载","アンインストール","Uninstall");
        Btn("ReviewCaches").Content=L.T("管理预下载缓存","事前ダウンロードの管理","Manage pre-download cache");
        var ug=Btn("UninstallGame");
        string ugLabel=L.T("卸载游戏","ゲームを削除","Uninstall Game");
        ug.Content=ugLabel;
        ug.ToolTip=L.T("删除当前游戏本体文件（保留抽卡记录与账号配置）","ゲーム本体を削除します（ガチャ履歴・設定は保持）","Delete game files (keeps gacha history and settings)");
        System.Windows.Automation.AutomationProperties.SetName(ug,ugLabel);
        var ul=Btn("UninstallLauncher");
        string ulLabel=L.T("卸载启动器","ランチャーを削除","Uninstall Launcher");
        ul.Content=ulLabel;
        ul.ToolTip=L.T("调用官方启动器自带卸载程序（不影响游戏本体）","公式ランチャーのアンインストーラーを起動（ゲーム本体は保持）","Run the official launcher uninstaller (keeps game files)");
        System.Windows.Automation.AutomationProperties.SetName(ul,ulLabel);
        Get<GroupBox>("AboutPage").Header=L.T("关于","バージョン情報","About");
        Text("AppVersion").Text=SelfUpdater.CurrentVersionString;
        Text("AppUpdateLabel").Text=L.T("启动器更新","ランチャー更新","Launcher Update");
        RefreshAboutUpdateState(L.T("联网时自动检查 GitHub Releases","オンライン時に GitHub Releases を自動確認","Automatically checks GitHub Releases when online"),true);
        Text("UpdateDialogTitle").Text=L.T("发现新版本","新しいバージョンがあります","Update Available");
        Text("UpdateNotesLabel").Text=L.T("更新内容","リリースノート","Release Notes");
        Btn("UpdateOpenRelease").Content=L.T("在 GitHub 查看","GitHub で開く","View on GitHub");
        var updClose=Btn("UpdateDialogClose");
        updClose.ToolTip=L.Close;
        System.Windows.Automation.AutomationProperties.SetName(updClose,L.T("关闭更新窗口","更新ダイアログを閉じる","Close update dialog"));
        Btn("UpdateLater").Content=L.T("稍后提醒","後で通知","Later");
        Btn("UpdateNow").Content=L.T("立即更新","今すぐ更新","Update Now");
        var dlgClose=Btn("AppDialogClose");
        dlgClose.ToolTip=L.Close;
        System.Windows.Automation.AutomationProperties.SetName(dlgClose,L.T("关闭对话框","ダイアログを閉じる","Close dialog"));
        Btn("AppDialogCancel").Content=L.Cancel;
        Btn("AppDialogConfirm").Content=L.Ok;
        var instClose=Btn("InstallDialogClose");
        instClose.ToolTip=L.Close;
        System.Windows.Automation.AutomationProperties.SetName(instClose,L.T("关闭安装对话框","インストールダイアログを閉じる","Close install dialog"));
        Text("InstallPathPrompt").Text=L.T("安装位置","インストール先","Install location");
        Btn("InstallBrowse").Content=new TextBlock{Text=L.T("更改","変更","Change"),TextDecorations=TextDecorations.Underline};
        Btn("InstallLocateExisting").Content=new TextBlock{
            Text=L.T("已安装？选择游戏目录","インストール済み。起動パスを選択してください。","Already installed? Locate game folder."),
            TextDecorations=TextDecorations.Underline
        };
        Btn("InstallConfirm").Content=L.T("安装","インストール","Install");
        Text("PredownloadLimitTitle").Text=L.T("预下载速度限制","事前ダウンロード速度制限","Pre-download Speed Limit");
        Get<RadioButton>("PredownloadUnlimited").Content=L.T("不限速","制限なし","Unlimited");
        Get<RadioButton>("PredownloadLimited").Content=L.T("限速","速度制限","Limit");
        Text("PredownloadDialogTitle").Text=L.T("预下载新版本","新バージョンを事前ダウンロード","Pre-download New Version");
        Text("PredownloadNoticeText").Text=L.T(
            "预下载期间可正常游玩游戏，但会占用网络带宽。如游玩时感觉卡顿，可调整下载速度限制。",
            "事前ダウンロード中もゲームをプレイできますが、通信を行います。重くなる場合は速度制限を設定してください。",
            "You can keep playing during pre-download, though it uses network bandwidth. Adjust the speed limit if you notice lag.");
        Btn("PredownloadOpenLimit").Content=new TextBlock{Text=L.T("下载速度限制","ダウンロード速度制限","Download speed limit"),TextDecorations=TextDecorations.Underline};
        Text("PredownloadRequiredLabel").Text=L.T("所需存储空间","必要なストレージ容量","Required space");
        Text("PredownloadFreeLabel").Text=L.T("可用空间","空き容量","Available space");
        Text("PredownloadCleanupHint").Text=L.T(
            "※ 新版本上线更新时，将自动复用已预下载文件并清理旧缓存。",
            "※ 新バージョン公開後のアップデート時に、事前ダウンロードファイルを再利用し不要なファイルを削除します。",
            "Pre-downloaded files will be reused automatically when updating, and obsolete files will be cleaned up.");
        Text("PredownloadNoDownloadText").Text=L.T(
            "无需额外下载，新版本上线后可直接游玩。",
            "ダウンロードは不要です。新バージョン公開後、すぐにプレイできます。",
            "No download needed. You can play as soon as the new version is live.");
        Btn("PredownloadRetryPlan").Content=new TextBlock{Text=L.T("重试","リトライ","Retry"),TextDecorations=TextDecorations.Underline};
        Btn("PredownloadWhatIs").Content=new TextBlock{Text=L.T("什么是预下载？","事前ダウンロードとは？","What is pre-download?"),TextDecorations=TextDecorations.Underline};
        Get<CheckBox>("PredownloadIgnoreCheck").Content=L.T("不再提醒","今後は表示しない","Do not remind me");
        Btn("PredownloadStartBtn").Content=L.T("下载","ダウンロード","Download");
        Btn("PredownloadCancelBtn").Content=L.T("取消","キャンセル","Cancel");
        var pdClose=Btn("PredownloadDialogClose");
        pdClose.ToolTip=L.Close;
        System.Windows.Automation.AutomationProperties.SetName(pdClose,L.T("关闭预下载窗口","事前ダウンロードダイアログを閉じる","Close pre-download dialog"));
    }

    public Desktop(bool testing) {
        check=testing;
        Directory.CreateDirectory(Path.Combine(Store.Profile,"images"));
        Store.Config=Store.Read<Settings>(Store.SettingsFile)??new Settings();
        games=Store.Read<Game[]>(Config("games.json"));
        if(!check){
            var sunsetRules=GameSunset.LoadMergedRules(GameSunset.BundledFile,GameSunset.CachedFile);
            if(GameSunset.ApplySchedule(Store.Config,sunsetRules,DateTimeOffset.UtcNow))try{Save();}catch(Exception){}
            games=GameSunset.FilterActiveGames(games,Store.Config);
        }
        icons=Store.Read<Dictionary<string,string>>(Config("social.json"));
        foreach(var g in games)g.Load();
        PredownloadStore.Load();
        foreach(var g in games)RestorePredownloadRuntime(g);
        using(var f=File.OpenRead(Ui("Window.xaml"))) window=(Window)XamlReader.Load(f);
        ApplyWindowLocalization();
        Artwork.EnableGlass(window);
        Artwork.RoundCorners(Get<Grid>("Scene"),22);
        window.Width=Math.Min(window.Width,SystemParameters.WorkArea.Width);
        window.Height=Math.Min(window.Height,SystemParameters.WorkArea.Height);
        darkIcon=DarkWindowIcon(sidebarLogo);
        ApplyIcon(DarkSystem());
        window.SourceInitialized+=(s,e)=>{
            var source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            source.AddHook(ThemeChanged);
            window.Closed+=(sender,args)=>source.RemoveHook(ThemeChanged);
        };
        Get<Border>("Emblem").Background=new ImageBrush(sidebarLogo){Stretch=Stretch.Uniform};
        Get<Image>("Wordmark").Source=sidebarLogo;
        Artwork.RoundCorners(Get<Grid>("Stage"),18);
        Artwork.RoundCorners(Get<Grid>("NewsCard"),15);
        Artwork.RoundCorners(Get<Grid>("SocialBox"),16);
        Get<Grid>("Scene").SizeChanged+=(s,e)=>FitWallpaper();
        Artwork.Frost(Get<Grid>("Wallpaper"),Get<Border>("NewsGlass"));
        Artwork.Frost(Get<Grid>("Wallpaper"),Get<Border>("SocialGlass"));
        foreach(var g in games) {
            var portrait=new Border{Width=52,Height=52,CornerRadius=new CornerRadius(12),
                Background=new ImageBrush(Store.Image(Path.Combine(g.Assets,"icon.png"))){Stretch=Stretch.UniformToFill}};
            RenderOptions.SetBitmapScalingMode(portrait,BitmapScalingMode.HighQuality);
            var frame=new Border{Child=portrait,CornerRadius=new CornerRadius(16),BorderThickness=new Thickness(2),Padding=new Thickness(3)};
            var b=ButtonFor(frame,L.IsZh?(g.name+"  ·  "+g.jp):L.IsJa?g.jp:g.DisplayName,()=>Select(g));
            b.Tag=g;b.Margin=new Thickness(0,4,0,4);b.Padding=new Thickness(0);b.Width=62;
            Stack("Games").Children.Add(b);
        }
        Bind("Exit",()=>window.Close());
        Bind("Min",()=>window.WindowState=WindowState.Minimized);
        Bind("Login",OpenAccount);
        Bind("Pay",()=>Store.Open(active!=null?active.PaymentUrl:Store.Payment));
        Bind("More",()=>Store.Open(active.news));
        Bind("Refresh",()=>Refresh(active));
        Bind("UpdateGame",()=>Install(active));
        Bind("UpdateLauncher",()=>HandleLauncherAction(active));
        Bind("Play",Play);
        Btn("Play").MouseEnter+=(s,e)=>UpdatePlayFace(true);
        Btn("Play").MouseLeave+=(s,e)=>UpdatePlayFace(false);
        Get<Grid>("PlayHost").MouseEnter+=(s,e)=>{playHovered=true;UpdateDownloadCard();};
        Get<Grid>("PlayHost").MouseLeave+=(s,e)=>{playHovered=false;UpdateDownloadCard();};
        Get<Border>("DownloadTitleClip").SizeChanged+=(s,e)=>{
            if(Get<Border>("DownloadCard").Visibility==Visibility.Visible)SyncDownloadTitleMarquee(false);
        };
        Bind("Settings",()=>SettingsOpen(true));
        Bind("Done",()=>SettingsOpen(false));
        Get<RadioButton>("GeneralTab").Checked+=(s,e)=>SettingsPage(false);
        Get<RadioButton>("AboutTab").Checked+=(s,e)=>SettingsPage(true);
        Bind("Locate",Locate);
        Bind("ReviewCaches",()=>ReviewCaches(active));
        Bind("UninstallGame",()=>UninstallGameFlow(active));
        Bind("UninstallLauncher",()=>UninstallLauncherFlow(active));
        Bind("Options",Options);
        Bind("AppDialogConfirm",()=>CloseAppDialog(true));
        Bind("AppDialogCancel",()=>CloseAppDialog(false));
        Bind("AppDialogClose",()=>CloseAppDialog(false));
        Bind("InstallDialogClose",()=>CloseInstallDialog(false));
        Bind("InstallConfirm",ConfirmInstallDialog);
        Bind("InstallBrowse",BrowseInstallFolder);
        Bind("InstallLocateExisting",()=>{
            CloseInstallDialog(false);
            Locate();
        });
        Get<TextBox>("InstallPathInput").TextChanged+=(s,e)=>{
            if(Get<Grid>("InstallDialog").Visibility!=Visibility.Visible)return;
            Show("InstallErrorText",false);
            RefreshInstallDialogSpace();
        };
        Bind("CheckAppUpdate",()=>{
            if(pendingAppUpdate!=null)OpenUpdateDialog(pendingAppUpdate);
            else CheckAppUpdateAsync(true);
        });
        Bind("UpdateOpenRelease",()=>Store.Open(pendingAppUpdate!=null?pendingAppUpdate.htmlUrl:SelfUpdater.ReleasesPageUrl));
        Bind("UpdateDialogClose",()=>{
            if(appUpdateApplying){if(appUpdateCts!=null)appUpdateCts.Cancel();}
            else CloseUpdateDialog();
        });
        Bind("UpdateLater",()=>{
            if(appUpdateApplying){if(appUpdateCts!=null)appUpdateCts.Cancel();}
            else CloseUpdateDialog();
        });
        Bind("UpdateNow",()=>StartAppUpdateAsync());
        predownloadHideTimer.Tick+=(s,e)=>{
            predownloadHideTimer.Stop();
            if(!predownloadBtnHovered && !predownloadCardHovered)UpdatePredownloadUi();
        };
        Bind("PredownloadBtn",()=>OnPredownloadButtonClick(active));
        Btn("PredownloadBtn").MouseEnter+=(s,e)=>{
            predownloadHideTimer.Stop();
            predownloadBtnHovered=true;
            UpdatePredownloadUi();
        };
        Btn("PredownloadBtn").MouseLeave+=(s,e)=>{
            predownloadBtnHovered=false;
            UpdatePredownloadUi();
            predownloadHideTimer.Stop();
            predownloadHideTimer.Start();
        };
        Get<Border>("PredownloadHoverCard").MouseEnter+=(s,e)=>{
            predownloadHideTimer.Stop();
            predownloadCardHovered=true;
        };
        Get<Border>("PredownloadHoverCard").MouseLeave+=(s,e)=>{
            predownloadCardHovered=false;
            predownloadHideTimer.Stop();
            predownloadHideTimer.Start();
        };
        Bind("PredownloadCancelBtn",()=>CancelPredownloadAsync(active));
        Bind("PredownloadDialogClose",ClosePredownloadDialog);
        Bind("PredownloadStartBtn",()=>{
            var targetGame=predownloadDialogGame;
            if(!check && targetGame!=null){
                var plan=targetGame.Predownload.Plan;
                if(plan==null || plan.state!="plan" || !SamePredownload(targetGame,targetGame.Predownload.PlanFolder,plan.version,plan.basis)){
                    OpenPredownloadDialogAsync(targetGame);
                    return;
                }
            }
            ClosePredownloadDialog();
            if(targetGame!=null)StartPredownloadAsync(targetGame,targetGame.Predownload.Plan);
        });
        Bind("PredownloadRetryPlan",()=>{
            if(predownloadDialogGame!=null)FetchPredownloadPlanAsync(predownloadDialogGame);
        });
        Bind("PredownloadWhatIs",()=>{
            var g=predownloadDialogGame;
            if(g!=null && g.Current!=null && g.Current.preload!=null && Store.Web(g.Current.preload.description_url))
                Store.Open(g.Current.preload.description_url);
        });
        Bind("PredownloadOpenLimit",()=>{
            ClosePredownloadDialog();
            SettingsOpen(true);
            SettingsPage(false);
            window.Dispatcher.InvokeAsync(()=>{
                Get<TextBlock>("PredownloadLimitTitle").BringIntoView();
                Get<TextBox>("PredownloadLimitInput").Focus();
            },DispatcherPriority.Loaded);
        });
        Get<CheckBox>("PredownloadIgnoreCheck").Click+=(s,e)=>{
            var g=predownloadDialogGame;
            if(g==null || g.Current==null || g.Current.preload==null)return;
            var rec=PredownloadStore.GetRecord(g.id);
            rec.SetIgnored(g.Current.preload.version,Get<CheckBox>("PredownloadIgnoreCheck").IsChecked==true);
            if(!check)SavePredownload();
        };
        SyncPredownloadLimitControls();
        Get<RadioButton>("PredownloadUnlimited").Checked+=(s,e)=>{
            if(updatingPredownloadLimitUi)return;
            PredownloadStore.Config.speedLimitEnabled=false;
            Get<TextBox>("PredownloadLimitInput").IsEnabled=false;
            if(!check)SavePredownload();
            BroadcastPredownloadLimit();
        };
        Get<RadioButton>("PredownloadLimited").Checked+=(s,e)=>{
            if(updatingPredownloadLimitUi)return;
            PredownloadStore.Config.speedLimitEnabled=true;
            Get<TextBox>("PredownloadLimitInput").IsEnabled=true;
            if(!check)SavePredownload();
            BroadcastPredownloadLimit();
        };
        Get<TextBox>("PredownloadLimitInput").PreviewTextInput+=(s,e)=>{
            e.Handled=!e.Text.All(Char.IsDigit);
        };
        Get<TextBox>("PredownloadLimitInput").TextChanged+=(s,e)=>{
            if(updatingPredownloadLimitUi)return;
            int val;
            if(Int32.TryParse(Get<TextBox>("PredownloadLimitInput").Text,out val) && val>=1 && val<=99999){
                PredownloadStore.Config.speedLimitKb=val;
                if(!check)SavePredownload();
                BroadcastPredownloadLimit();
            }
        };
        Get<TextBox>("PredownloadLimitInput").LostFocus+=(s,e)=>{
            SyncPredownloadLimitControls();
        };
        window.Closed+=(s,e)=>{
            closing=true;
            CloseAppDialog(false);
            CloseInstallDialog(false);
            ClosePredownloadDialog();
            if(appUpdateCts!=null)appUpdateCts.Cancel();
            foreach(var g in games){
                if(g.Predownload.RestorePlan!=null)g.Predownload.RestorePlan.Cancel();
                if(g.Predownload.Active)try{g.Predownload.Transfer.Pause();}catch{}
            }
        };
        foreach(var zone in new[]{"DragZone","SettingsDrag"})
            Get<Grid>(zone).MouseLeftButtonDown+=(s,e)=>{if(e.ClickCount==2)Maximize();else window.DragMove();};
        if(Store.Config.logoModes==null)Store.Config.logoModes=new Dictionary<string,string>();
        var selector=Get<ListBox>("LogoMode");
        selector.SelectionChanged+=(s,e)=>{
            int index=selector.SelectedIndex;
            if(active==null || index<0 || index==Logos.Mode(active))return;
            Store.Config.logoModes[active.id]=new[]{"auto","always","original"}[index];
            if(!check)Save();
            ApplyLogo();
        };
        var online=Get<CheckBox>("Online");
        var minimize=Get<CheckBox>("Minimize");
        online.IsChecked=Store.Config.online;minimize.IsChecked=Store.Config.minimize;
        online.Click+=(s,e)=>{
            Store.Config.online=online.IsChecked==true;Save();Status();PlayState();
            if(Store.Config.online){Refresh(active);CheckOthers(active);}
            ArmVersionTimer();
        };
        minimize.Click+=(s,e)=>{Store.Config.minimize=minimize.IsChecked==true;Save();};
        slide.Tick+=(s,e)=>{if(!Get<Grid>("BannerBox").IsMouseOver)ShowBanner(page+1);};
        if(!check){
            versionTimer.Tick+=(s,e)=>{
                versionTimer.Stop();
                PollVersions(false);
                foreach(var game in games)TryCleanup(game);
                ArmVersionTimer();
            };
            window.IsVisibleChanged+=(s,e)=>ArmVersionTimer();
            foreach(var game in games)CheckInstalledCache(game);
            Microsoft.Win32.SystemEvents.PowerModeChanged+=PowerChanged;
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged+=ConnectivityChanged;
            window.Closed+=(s,e)=>{
                versionTimer.Stop();
                Microsoft.Win32.SystemEvents.PowerModeChanged-=PowerChanged;
                System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged-=ConnectivityChanged;
            };
        }
        running.Interval=TimeSpan.FromSeconds(6);running.Tick+=(s,e)=>PlayState();
        noticeTimer.Tick+=(s,e)=>ShowDownloadNotice();
        window.Activated+=(s,e)=>{
            windowActive=true;
            windowMinimized=window.WindowState==WindowState.Minimized;
            DownloadDiagnostics.Write("ui",active!=null?active.id:"","","activated","","");
            ApplyIcon(DarkSystem());
            if(active!=null){
                PlayState();
                PollVersions(true);
            }
        };
        window.Deactivated+=(s,e)=>{
            windowActive=false;
            DownloadDiagnostics.Write("ui",active!=null?active.id:"","","deactivated","","");
        };
        window.StateChanged+=(s,e)=>{
            bool min=window.WindowState==WindowState.Minimized;
            if(min!=windowMinimized){
                windowMinimized=min;
                DownloadDiagnostics.Write("ui",active!=null?active.id:"","",min?"minimized":"restored","","");
                if(!min && active!=null){PlayState();PollVersions(true);}
                ArmVersionTimer();
            }
        };
        window.Closing+=(s,e)=>{
            if(setupExecuting){
                e.Cancel=true;
                Warn(L.T("请等待初始化完成后再退出。","初期設定が完了してから終了してください。","Wait for setup to finish before closing."));
                return;
            }
            if(games.Any(g=>g.Uninstalling)){
                e.Cancel=true;
                Warn(L.T("正在卸载游戏，请等待卸载完成后再退出。","ゲームをアンインストール中です。完了後に終了してください。","A game is being uninstalled. Please wait until it finishes before exiting."));
                return;
            }
            var jobs=games.Where(g=>g.Installing).ToArray();
            var preJobs=games.Where(g=>g.Predownload.Transfer!=null).ToArray();
            bool lingering=games.Any(g=>g.LingeringInstall || (g.Predownload!=null && g.Predownload.Lingering));
            if(jobs.Length==0 && preJobs.Length==0 && !lingering && !games.Any(g=>g.MaintenanceBusy))return;
            ClosePredownloadDialog();
            if(appDialogResult!=null)CloseAppDialog(false);
            foreach(var g in games)if(g.Predownload.RestorePlan!=null)g.Predownload.RestorePlan.Cancel();
            e.Cancel=true;closing=true;
            foreach(var g in jobs)g.Transfer.Pause();
            foreach(var g in preJobs)g.Predownload.Transfer.Pause();
            if(jobs.Any(g=>g.Transfer.CanPause) || preJobs.Any(g=>g.Predownload.Transfer.CanPause)){
                closing=false;
                Warn(L.T("暂停请求发送失败，请重试。","一時停止の要求に失敗しました。","Could not request a pause. Please retry."));
            }
            PlayState();
        };
        window.PreviewKeyDown+=(s,e)=>{
            int index=(int)e.Key-(int)Key.D1;
            bool switchGame=Keyboard.Modifiers==ModifierKeys.Control && index>=0 && index<games.Length;
            if(Get<Grid>("AppDialog").Visibility==Visibility.Visible){
                if(e.Key==Key.Escape){CloseAppDialog(false);e.Handled=true;}
                else if(e.Key==Key.Enter && Btn("AppDialogCancel").Visibility!=Visibility.Visible){CloseAppDialog(true);e.Handled=true;}
                return;
            }
            if(Get<Grid>("InstallDialog").Visibility==Visibility.Visible){
                if(e.Key==Key.Escape){CloseInstallDialog(false);e.Handled=true;}
                else if(e.Key==Key.Enter && !(Keyboard.FocusedElement is Button)){ConfirmInstallDialog();e.Handled=true;}
                return;
            }
            if(Get<Grid>("PredownloadDialog").Visibility==Visibility.Visible){
                if(e.Key==Key.Escape){ClosePredownloadDialog();e.Handled=true;}
                return;
            }
            if(Get<Grid>("UpdateDialog").Visibility==Visibility.Visible){
                if(e.Key==Key.Escape){
                    if(appUpdateApplying){if(appUpdateCts!=null)appUpdateCts.Cancel();}
                    else CloseUpdateDialog();
                    e.Handled=true;
                }
                return;
            }
            if(Get<Border>("AccountShade").Visibility==Visibility.Visible){
                if(e.Key==Key.Escape){AccountBack();e.Handled=true;}
                else if(switchGame && CanSwitchAccountGame){Select(games[index]);e.Handled=true;}
                return;
            }
            if(Get<Grid>("Panel").Visibility==Visibility.Visible){
                if(e.Key==Key.Escape){SettingsOpen(false);e.Handled=true;}
                else if(e.Key==Key.F5 && Btn("Refresh").IsEnabled){Refresh(active);e.Handled=true;}
                return;
            }
            if(e.Key==Key.Escape&&immersive)ToggleImmersive();
            if(faces!=null&&e.Key==Key.F8)ToggleFonts();
            if(e.Key==Key.F5)Refresh(active);
            if(e.Key==Key.F11)ToggleImmersive();
            if(switchGame)Select(games[index]);
        };
        Select(games.FirstOrDefault(g=>g.id==Store.Config.selected)??games[0]);
        if(!check)window.Dispatcher.InvokeAsync(()=>CheckOthers(active));
        if(!check && Store.Config.online)window.Dispatcher.InvokeAsync(()=>SyncSunset());
        if(!check && Store.Config.online)window.Dispatcher.InvokeAsync(()=>CheckAppUpdateAsync(false));
    }
    void ApplyLogo(){
        Logos.Apply(active,active.Cover(),Get<Border>("GameLogo"),Get<ListBox>("LogoMode"));
    }
    void SettingsPage(bool about){
        Show("SettingsScroll",!about);
        Show("AboutPage",about);
    }
    void SettingsOpen(bool open){
        if(open){
            if(!check && active!=null && !active.HasOfficialLauncher && Directory.Exists(Path.Combine(Store.Root,"providers",active.id)))
                Store.CleanupProvider(active);
            if(active!=null){PlayState();Status();}
            Get<RadioButton>("GeneralTab").IsChecked=true;
            Get<ScrollViewer>("SettingsScroll").ScrollToTop();
        }
        Show("Panel",open);
        UpdateDownloadCard();
        var layout=Get<Grid>("Layout");
        layout.IsEnabled=!open;
        layout.Effect=open?(System.Windows.Media.Effects.Effect)window.FindResource("Frost"):null;
        Btn(open?"Done":"Settings").Focus();
    }
    void Maximize(){window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;}
    void ToggleImmersive(){
        immersive=!immersive;
        foreach(string n in new[]{"Footer","SocialBox","Login","Pay","Divider","Rail"})Show(n,!immersive);
        Get<Grid>("Layout").ColumnDefinitions[0].Width=new GridLength(immersive?0:100);
        Get<Grid>("StageFrame").Margin=immersive?new Thickness(12):new Thickness(0,12,12,12);
        UpdateDownloadCard();
        FitWallpaper();
    }
    static string ResolveStartArtwork(Game g,bool hover){
        if(!L.IsJa){
            string localizedNormal=Path.Combine(g.Assets,"start-"+L.Code+".png");
            if(File.Exists(localizedNormal)){
                if(hover){
                    string localizedHover=Path.Combine(g.Assets,"start-hover-"+L.Code+".png");
                    if(File.Exists(localizedHover))return localizedHover;
                }
                return localizedNormal;
            }
        }
        string normal=Path.Combine(g.Assets,"start.png");
        if(hover){
            string h=Path.Combine(g.Assets,"start-hover.png");
            if(File.Exists(h))return h;
        }
        return normal;
    }
    void Select(Game g) {
        if(accountRail && (!CanSwitchAccountGame || g==active))return;
        active=g;tab=page=0;
        Store.Config.selected=g.id;if(!check)Save();
        foreach(Button b in Stack("Games").Children)
            ((Border)b.Content).BorderBrush=b.Tag==g?selectedBrush:Brushes.Transparent;
        window.Title=L.AppName+" · "+g.DisplayName;
        string startPath=ResolveStartArtwork(g,false);
        string hoverPath=ResolveStartArtwork(g,true);
        startArt=Store.Image(startPath);
        hoverArt=hoverPath==startPath?startArt:Store.Image(hoverPath);
        string actPath=Path.Combine(g.Assets,"action.png");
        actionArt=File.Exists(actPath)?Store.Image(actPath):null;
        string actHoverPath=Path.Combine(g.Assets,"action-hover.png");
        actionHoverArt=File.Exists(actHoverPath)?Store.Image(actHoverPath):actionArt;
        var art=Get<Image>("PlayArt");
        Artwork.PositionButton(art,startArt,Btn("Play"));
        UpdatePlayFace(Btn("Play").IsMouseOver);
        Paint();
        if(accountRail){
            if(IsOpen("AccountMenu") || (stellaGachaMode && stellaFromDirect))CloseAccount();
            else if(section!=AccountSection.Identity)LoadSection(section);
        }
        if(!check)window.Dispatcher.InvokeAsync(()=>{
            if(active!=g || closing)return;
            if(DateTime.UtcNow-g.Checked>=TimeSpan.FromMinutes(10) && !g.Schedule.FullInFlight)
                g.Schedule.News=true;
            PollVersions(true);
        });
    }
    void Status() {
        var config=active.Inspect(active.Folder);
        string setup=SetupStatus(active);
        bool busyRun=!check && ((started.ContainsKey(active.id) && DateTime.UtcNow-started[active.id]<TimeSpan.FromSeconds(8)) || active.Running());
        Btn("Refresh").IsEnabled=setup==null&&Store.Config.online&&!active.Busy&&!active.Installing&&!active.Uninstalling;
        Btn("Locate").IsEnabled=!active.Installing&&!active.Uninstalling;
        Text("Status").Text=setup!=null?setup:!Store.Config.online
            ? L.T("离线模式 · 本地缓存","オフライン · ローカルキャッシュ","Offline · Local cache")
            : active.Uninstalling
                ? L.T("正在卸载游戏…","ゲームをアンインストール中…","Uninstalling game…")
                : active.Busy
                    ? L.T("正在刷新官方内容…","公式コンテンツを更新中…","Refreshing official content…")
                    : (active.Status??L.T("本地缓存","ローカルキャッシュ","Local cache"));
        Text("Updated").Text=String.IsNullOrEmpty(active.Current.updated)
            ? L.T("暂无公告同步记录","お知らせ同期履歴なし","No news sync history")
            : L.F("公告同步于 {0}","お知らせ同期: {0}","News synced {0}",active.Current.updated);
        string launcherText;
        if(!Store.Config.online)launcherText=L.T("离线","オフライン","Offline");
        else if(!active.HasOfficialLauncher && !active.Busy &&
                (String.IsNullOrWhiteSpace(active.LauncherStatus) || Char.IsDigit(active.LauncherStatus[0])))
            launcherText=active.LauncherLatest!=null
                ? L.F("未安装  ·  最新 {0}","未インストール  ·  最新 {0}","Not Installed  ·  Latest {0}",active.LauncherLatest)
                : L.T("未安装","未インストール","Not Installed");
        else if(String.IsNullOrWhiteSpace(active.LauncherStatus))launcherText=L.T("待检查","未確認","Pending");
        else launcherText=active.LauncherStatus;
        Text("LauncherVersion").Text=launcherText;
        bool launcherTransfer=active.Installing && active.Transfer.IsLauncherInstaller;
        Show("UpdateLauncher",Store.Config.online && (launcherTransfer || !active.HasOfficialLauncher || active.LauncherLatest!=null));
        Btn("UpdateLauncher").Content=launcherTransfer
            ? L.T("暂停","一時停止","Pause")
            : !active.HasOfficialLauncher
                ? (active.PendingLauncher?L.T("继续下载","ダウンロード再開","Resume"):L.T("下载启动器","ランチャー取得","Get Launcher"))
                : L.T("打开原版更新","公式ランチャーを開く","Open Official Updater");
        Btn("UpdateLauncher").IsEnabled=setup==null && !closing && !active.Uninstalling && (launcherTransfer?active.Transfer.CanPause:!active.Busy);
        Btn("UninstallGame").IsEnabled=!closing && !busyRun && !active.Installing && !active.Busy && !active.Uninstalling && config!=null;
        Btn("UninstallLauncher").IsEnabled=setup==null && !closing && !active.Installing && !active.Busy && !active.Uninstalling && active.HasOfficialLauncher;
        Text("UninstallHint").Text=active.Uninstalling
            ? L.T("正在删除游戏文件…","ゲームファイルを削除中…","Deleting game files…")
            : (config==null && !active.HasOfficialLauncher?L.T("均未安装","未インストール","Not installed"):"");
    }
    async void CheckOthers(Game selected) {
        foreach(var g in games.Where(item=>item!=selected)){
            if(closing||!Store.Config.online)return;
            if(active!=g && !g.Busy && !g.Installing && g.Schedule.Due(NowSeconds,false))await RefreshCore(g,true);
        }
    }
    async void SyncSunset(){
        try{
            if(await GameSunset.SyncRemoteAsync(Store.Config,GameSunset.BundledFile,GameSunset.CachedFile))Save();
        }catch(Exception){}
    }
    void RefreshAboutUpdateState(string stateText,bool buttonEnabled){
        Text("AppUpdateState").Text=stateText;
        var btn=Btn("CheckAppUpdate");
        btn.Content=pendingAppUpdate!=null
            ? L.T("查看新版本","更新内容を見る","View Update")
            : L.T("检查更新","更新を確認","Check Updates");
        btn.IsEnabled=buttonEnabled && !appUpdateApplying;
    }
    async void CheckAppUpdateAsync(bool manual){
        if(appUpdateChecking || appUpdateApplying || closing)return;
        if(!manual && !SelfUpdater.ShouldAutoCheck(Store.Config,DateTimeOffset.UtcNow))return;
        if(!Store.Config.online){
            if(manual)RefreshAboutUpdateState(L.T("当前处于离线模式","オフラインモードです","Offline mode is enabled"),true);
            return;
        }
        appUpdateChecking=true;
        RefreshAboutUpdateState(L.T("正在检查 GitHub Releases…","GitHub Releases を確認中…","Checking GitHub Releases…"),false);
        var result=await SelfUpdater.CheckLatestAsync(SelfUpdater.CurrentVersion);
        appUpdateChecking=false;
        if(closing)return;
        if(result.checkedOk){
            Store.Config.lastUpdateCheckUtc=DateTimeOffset.UtcNow.ToString("o",CultureInfo.InvariantCulture);
            if(!check)try{Save();}catch(Exception){}
        }
        if(result.release!=null){
            pendingAppUpdate=result.release;
            Show("SettingsDot",true);
            RefreshAboutUpdateState(L.F("发现新版本 {0}","新バージョン {0}","Update {0} available",pendingAppUpdate.version),true);
            bool busyUi=launcherSetup.Busy || launcherInstallers.Count>0 || Get<Grid>("AppDialog").Visibility==Visibility.Visible ||
                        Get<Border>("AccountShade").Visibility==Visibility.Visible ||
                        Get<Grid>("Panel").Visibility==Visibility.Visible ||
                        games.Any(item=>item.Installing);
            if(manual || !busyUi)OpenUpdateDialog(pendingAppUpdate);
        }else if(result.checkedOk){
            pendingAppUpdate=null;
            Show("SettingsDot",false);
            RefreshAboutUpdateState(L.T("已是最新版本","最新バージョンです","Up to date"),true);
        }else{
            RefreshAboutUpdateState(L.T("检查失败，请稍后重试","確認に失敗しました。後でお試しください","Check failed. Try again later."),true);
        }
    }
    void OpenUpdateDialog(LauncherRelease release){
        if(release==null)return;
        pendingAppUpdate=release;
        Text("UpdateVersionBadge").Text=SelfUpdater.CurrentVersionString+"  →  "+release.version;
        Text("UpdateNotesText").Text=release.notes??"";
        Get<ScrollViewer>("UpdateNotesScroll").ScrollToTop();
        Show("UpdateProgressBox",false);
        Show("UpdateErrorText",false);
        Text("UpdateErrorText").Text="";
        Get<Border>("UpdateProgressFill").Width=0;
        Btn("UpdateLater").Content=L.T("稍后提醒","後で通知","Later");
        Btn("UpdateLater").IsEnabled=true;
        Btn("UpdateNow").Content=L.T("立即更新","今すぐ更新","Update Now");
        Btn("UpdateNow").IsEnabled=true;
        Show("UpdateDialog",true);
        UpdateDownloadCard();
        Btn("UpdateNow").Focus();
    }
    void CloseUpdateDialog(){
        if(Get<Grid>("UpdateDialog").Visibility==Visibility.Visible)Show("UpdateDialog",false);
        UpdateDownloadCard();
    }
    void RenderAppUpdateProgress(UpdateProgress p){
        if(p==null)return;
        string status=p.stage=="verifying"
            ? L.T("正在校验 SHA-256…","SHA-256 を検証中…","Verifying SHA-256…")
            : p.stage=="extracting"
                ? L.T("正在解压更新文件…","更新ファイルを展開中…","Extracting update…")
                : L.F("正在下载更新  {0}%","更新をダウンロード中  {0}%","Downloading update  {0}%",p.Percent);
        Text("UpdateProgressStatus").Text=status;
        if(p.stage=="downloading" && p.total>0){
            Text("UpdateProgressMeta").Text=String.Format("{0} / {1}  ·  {2}",
                Transfer.FormatBytes(p.received),Transfer.FormatBytes(p.total),Transfer.FormatSpeed(p.bytesPerSec));
        }else if(p.stage=="downloading"){
            Text("UpdateProgressMeta").Text=Transfer.FormatBytes(p.received)+"  ·  "+Transfer.FormatSpeed(p.bytesPerSec);
        }else{
            Text("UpdateProgressMeta").Text="100%";
        }
        var track=Get<Border>("UpdateProgressTrack");
        double trackW=track.ActualWidth>0?track.ActualWidth:470.0;
        Get<Border>("UpdateProgressFill").Width=Math.Round(trackW*p.Ratio,1);
    }
    async void StartAppUpdateAsync(){
        if(pendingAppUpdate==null || appUpdateApplying || closing)return;
        if(launcherSetup.Busy || launcherInstallers.Count>0){
            Warn(L.T("请等待官方启动器安装和初始化完成后再更新。","公式ランチャーのインストールと初期設定の完了後に更新してください。","Wait for launcher installation and setup to finish before updating."));
            return;
        }
        if(games.Any(g=>g.LingeringInstall || (g.Predownload!=null && g.Predownload.Lingering))){
            Warn(L.T("正在等待后台下载进程完全退出，请稍后再试。","バックグラウンドのダウンロード終了を待っています。しばらくしてから再試行してください。","Waiting for a background download process to exit. Please try again shortly."));
            return;
        }
        if(games.Any(g=>g.Installing || g.Predownload.Active)){
            foreach(var pg in games){
                if(pg.Predownload.Active && !await Store.PausePredownloadAndWaitAsync(pg)){
                    Warn(L.T("正在等待预下载停止，请稍后再试。","事前ダウンロードの停止を待っています。しばらくしてから再試行してください。","Still waiting for predownload to stop. Please try again shortly."));
                    return;
                }
            }
        }
        if(games.Any(g=>g.Installing || g.LingeringInstall)){
            await ShowAppDialogAsync(
                L.AppName,
                L.T("请先暂停或等待当前游戏下载完成后再更新启动器。","ゲームのダウンロードを一時停止または完了してから、ランチャーを更新してください。","Please pause or wait for the active game download to finish before updating the launcher."),
                L.Ok,null,false);
            return;
        }
        appUpdateApplying=true;
        if(appUpdateCts!=null)appUpdateCts.Dispose();
        appUpdateCts=new CancellationTokenSource();
        var ct=appUpdateCts.Token;
        Show("UpdateErrorText",false);
        Show("UpdateProgressBox",true);
        RenderAppUpdateProgress(new UpdateProgress{stage="downloading",received=0,total=pendingAppUpdate.zipSize,bytesPerSec=0.0});
        Btn("UpdateNow").IsEnabled=false;
        Btn("UpdateLater").Content=L.Cancel;
        Btn("CheckAppUpdate").IsEnabled=false;
        try{
            string stagingDir=await SelfUpdater.DownloadAndStageAsync(pendingAppUpdate,p=>{
                window.Dispatcher.InvokeAsync(()=>RenderAppUpdateProgress(p));
            },ct);
            if(closing || ct.IsCancellationRequested)return;
            SelfUpdater.LaunchApplyScript(stagingDir,Store.Root,Process.GetCurrentProcess().Id);
            appUpdateApplying=false;
            closing=true;
            window.Close();
        }catch(OperationCanceledException){
            appUpdateApplying=false;
            OpenUpdateDialog(pendingAppUpdate);
        }catch(Exception ex){
            appUpdateApplying=false;
            Text("UpdateErrorText").Text=L.F("更新失败：{0}","更新に失敗しました：{0}","Update failed: {0}",ex.Message);
            Show("UpdateErrorText",true);
            Btn("UpdateLater").Content=L.T("稍后提醒","後で通知","Later");
            Btn("UpdateNow").Content=L.T("重试更新","再試行","Retry");
            Btn("UpdateNow").IsEnabled=true;
            RefreshAboutUpdateState(L.F("发现新版本 {0}","新バージョン {0}","Update {0} available",pendingAppUpdate.version),true);
        }
    }
    readonly DispatcherTimer versionTimer=new DispatcherTimer();
    void ArmVersionTimer(){
        versionTimer.Stop();
        if(check || closing)return;
        long due=long.MaxValue,now=NowSeconds;
        foreach(var g in games)
            if(g.CleanupDue>0 && !g.Sweeping)
                due=Math.Min(due,g.CleanupDue>now?g.CleanupDue:now+60);
        if(active!=null && !active.Busy && !disconnected && Store.Config.online && window.IsVisible && !windowMinimized){
            long next=active.Schedule.Next(false);
            if(next<=now && RefreshBlocked(active))next=now+15;
            due=Math.Min(due,next);
        }
        if(due==long.MaxValue)return;
        versionTimer.Interval=TimeSpan.FromSeconds(Math.Max(1,Math.Min(due-now,86400)));
        versionTimer.Start();
    }
    readonly Stopwatch versionClock=Stopwatch.StartNew();
    bool disconnected;
    long NowSeconds {get{return versionClock.ElapsedMilliseconds/1000;}}
    void PowerChanged(object sender,Microsoft.Win32.PowerModeChangedEventArgs e){
        if(e.Mode==Microsoft.Win32.PowerModes.Resume)window.Dispatcher.InvokeAsync(()=>PollVersions(true));
    }
    void ConnectivityChanged(object sender,System.Net.NetworkInformation.NetworkAvailabilityEventArgs e){
        window.Dispatcher.InvokeAsync(()=>{
            bool recovered=disconnected && e.IsAvailable;
            disconnected=!e.IsAvailable;
            if(recovered && active!=null){
                active.Schedule.Pending=true;
                active.Schedule.Retry=0;
                PollVersions(true);
            }
            ArmVersionTimer();
        });
    }
    void CloseAfterMaintenance(){
        if(closing && !games.Any(g=>g.MaintenanceBusy || g.HasActiveWriter))
            window.Dispatcher.InvokeAsync(()=>{if(closing && window.IsLoaded)window.Close();});
    }
    static bool RefreshBlocked(Game g){
        return g.MaintenanceBusy || g.HasActiveWriter || g.PreparingInstall || g.Uninstalling || g.Predownload.Preparing;
    }
    async void PollVersions(bool focus){
        try{await PollCurrent(focus);}finally{ArmVersionTimer();}
    }
    async Task PollCurrent(bool focus){
        var g=active;
        if(check || closing || disconnected || g==null || !window.IsVisible || windowMinimized ||
           !Store.Config.online || g.Busy || g.Schedule.LimitedUntil>NowSeconds)return;
        var schedule=g.Schedule;
        if(schedule.Full && !RefreshBlocked(g)){await RefreshCore(g,false);return;}
        if(!RefreshBlocked(g) && (schedule.News || (schedule.LastFormal<0 && schedule.FormalFailures==0 && g.Checked==DateTime.MinValue))){
            schedule.News=false;
            await RefreshCore(g,false,false,!schedule.Due(NowSeconds,true));
            return;
        }
        if(!schedule.Due(NowSeconds,focus))return;
        if(RefreshBlocked(g)){schedule.Pending=true;return;}
        if(!g.HasProvider)CheckInstalledCache(g);
        if(g.Inspect(g.Folder)==null || !g.HasProvider){
            schedule.Retry=NowSeconds+600;
            return;
        }
        await RefreshCore(g,true,true);
    }
    async void Refresh(Game g) {await RefreshCore(g,false);}
    async Task RefreshCore(Game g,bool versionsOnly,bool light=false,bool contentOnly=false) {
        try{await RefreshOnce(g,versionsOnly,light,contentOnly);}
        finally{ArmVersionTimer();}
    }
    async Task RefreshOnce(Game g,bool versionsOnly,bool light,bool contentOnly) {
        if(check || !Store.Config.online || closing)return;
        var schedule=g.Schedule;
        if(g.Busy || RefreshBlocked(g) || disconnected || schedule.LimitedUntil>NowSeconds){
            if(!versionsOnly)schedule.RequestFull();
            return;
        }
        schedule.BeginRefresh(versionsOnly,contentOnly);
        g.Busy=true;
        bool previousPreload=g.PreloadChecked;
        if(!contentOnly)g.PreloadChecked=false;
        g.VersionChanged=false;
        g.RetryAfter=0;
        string folder=g.Folder;
        var runtime=g.Predownload;
        Func<bool> current=()=>!closing && Store.Config.online && folder==g.Folder && runtime==g.Predownload &&
            !g.Uninstalling && !g.HasActiveWriter && !g.PreparingInstall;
        var previous=g.GameChecked;
        string priorInstall=g.CleanupIdentity;
        if(!light && !contentOnly){g.GameChecked=null;if(active==g){Status();PlayState();}}
        long started=NowSeconds;
        var launcher=light?Task.FromResult(0):Store.CheckLauncher(g);
        try{
            if(!light && g.HasOfficialLauncher && !Store.IsProviderUpToDate(g) &&
               (!await EnsureRuntimeAsync(g,false) || !await Store.PrepareProviderAsync(g,true) || !Store.IsProviderUpToDate(g)))
                throw new InvalidOperationException(Store.InstallError("provider"));
            if(current())await Store.Refresh(g,versionsOnly,()=>{if(!light && active==g && current())PlayState();},light,current,contentOnly);
        }
        catch(Exception){
            if(!contentOnly)g.GameChecked=false;
            g.Status=L.T("官方内容暂不可用 · 显示缓存","公式コンテンツは一時利用不可 · キャッシュを表示","Official content temporarily unavailable · Showing cache");
        }
        await launcher;
        g.Busy=false;
        schedule.FullInFlight=false;
        if(!current()){
            if(active==g && !closing && Store.Config.online && schedule.Full)Refresh(g);
            return;
        }
        CheckInstalledCache(g);
        if(!contentOnly)schedule.Complete(NowSeconds,g.GameChecked==true,g.PreloadChecked,g.RetryAfter);
        else schedule.LimitedUntil=Math.Max(schedule.LimitedUntil,NowSeconds+g.RetryAfter);
        bool changed=!light || previousPreload!=g.PreloadChecked || g.VersionChanged || previous!=g.GameChecked || priorInstall!=g.CleanupIdentity;
        if(!contentOnly && g.Predownload.RestoreDeferred && schedule.CanRestore(NowSeconds))changed=true;
        if(!contentOnly && changed && !RefreshBlocked(g) && (g.GameChecked==true || priorInstall!=g.CleanupIdentity))
            SyncPredownloadStateAfterRefresh(g,versionsOnly || g.GameChecked!=true);
        if(active==g){
            if(!light)Paint();
            else if(changed){Status();PlayState();UpdatePredownloadUi();}
            if((schedule.Full || schedule.News) && schedule.LimitedUntil<=NowSeconds && !RefreshBlocked(g))PollVersions(true);
        }
        if(changed || schedule.Retry>NowSeconds)
            DownloadDiagnostics.Write("version",g.id,"",g.GameChecked==true?"info":"warn",light?"poll":"refresh",
                "formal="+g.GameChecked+" preload="+g.PreloadChecked+" elapsed="+(NowSeconds-started)+" retry="+schedule.Retry);
    }
    void FitWallpaper(){
        var scene=Get<Grid>("Scene");
        var layout=Get<Grid>("Layout");
        var image=Get<Image>("Cover").Source as BitmapSource;
        var margin=Get<Grid>("StageFrame").Margin;
        double horizontal=layout.ColumnDefinitions[0].Width.Value+margin.Left+margin.Right;
        double vertical=margin.Top+margin.Bottom;
        if(image==null || scene.ActualWidth<=horizontal || scene.ActualHeight<=vertical)return;
        double scale=Math.Min(1,Math.Min((scene.ActualWidth-horizontal)/image.PixelWidth,
                                        (scene.ActualHeight-vertical)/image.PixelHeight));
        Get<Border>("GameLogo").LayoutTransform=new ScaleTransform(scale,scale);
        Get<Border>("GameLogo").Margin=new Thickness(32*scale,30*scale,0,0);
        layout.Width=horizontal+image.PixelWidth*scale;
        layout.Height=vertical+image.PixelHeight*scale;
    }
    void Paint() {
        Get<Image>("Cover").Source=Store.Image(active.Cover());
        Get<ListBox>("LogoMode").SelectedIndex=Logos.Mode(active);
        ApplyLogo();
        FitWallpaper();
        Text("FolderLabel").Text=active.DisplayName;
        Text("LogoScopeHint").Text=L.F("仅对《{0}》生效","「{0}」のみに適用","Applies to {0} only",active.DisplayName);
        Text("DirectoryLabel").Text=active.Folder;
        Text("DirectoryLabel").ToolTip=active.Folder;
        var social=Stack("Social").Children;social.Clear();
        foreach(var s in active.Links()){
            string rawChannel=s.social_media_channel;
            string iconKey=String.IsNullOrEmpty(rawChannel) || rawChannel=="官网"
                ? "globe" : (rawChannel=="Twitter"?"X":rawChannel);
            if(!icons.ContainsKey(iconKey))iconKey="globe";
            string label=String.IsNullOrEmpty(rawChannel) || rawChannel=="官网"
                ? L.T("官网","公式サイト","Official Site") : (rawChannel=="Twitter"?"X":rawChannel);
            var glyph=new DrawingPath{Data=Geometry.Parse(icons[iconKey]),Stretch=Stretch.Uniform,
                Width=20,Height=20,Fill=iconKey=="globe"?Brushes.Transparent:Brushes.White,
                Stroke=iconKey=="globe"?Brushes.White:null,StrokeThickness=iconKey=="globe"?1.6:0};
            var b=ButtonFor(glyph,active.DisplayName+" · "+label,()=>Store.Open(s.jump_url));
            b.Width=40;b.Height=43;social.Add(b);
        }
        if(faces!=null)Btn("More").ToolTip=L.T("查看全部公告","すべてのお知らせを見る","View All News")+"\n"+FontSummary()+"\n"+L.T("F8 切换原版字体","F8 で標準フォントに切替","F8 Toggle Default Fonts");
        groups=active.Groups();
        var tabs=Stack("Tabs").Children;tabs.Clear();
        foreach(var g in groups){
            int i=tabs.Count;
            var caption=new TextBlock{Text=g.typeLabel,FontFamily=japanese,Language=japan,FontSize=14,VerticalAlignment=VerticalAlignment.Center};
            var underline=new Border{Child=StyleNews(caption,"tab"),BorderThickness=new Thickness(0,0,0,3),Padding=new Thickness(0,3,0,0),Height=36};
            var b=ButtonFor(underline,g.typeLabel,()=>ShowTab(i));
            if(siteFonts)b.ToolTip=StyleNews(new TextBlock{Text=g.typeLabel,FontFamily=japanese,Language=japan},"tab");
            double spacing=groups.Count>5?4:8;
            b.Padding=new Thickness(spacing,0,spacing,0);tabs.Add(b);
        }
        ShowTab(tab<groups.Count?tab:0);
        banners=active.Banners(active.Current.news);
        if(active.id=="BlueArchive_JP" && banners.Count==2 &&
           banners[0].banner_img.Contains("91117f78c9f1d3e5775e") && banners[1].banner_img.Contains("4ac82d3ef5045a620dfe"))
            banners.Reverse();
        ShowBanner(page);
        PlayState();Status();
    }
    static string DateLabel(object value){
        var raw=Convert.ToString(value);
        long stamp;DateTime date;
        if(Int64.TryParse(raw,out stamp) && stamp>1000000000 && stamp<10000000000000L){
            var time=new DateTime(1970,1,1).AddMilliseconds(stamp<100000000000L?stamp*1000:stamp).AddHours(9);
            return time.ToString("MM/dd");
        }
        return DateTime.TryParse(raw,out date)?date.ToString("MM/dd"):raw;
    }
    void ShowTab(int index){
        tab=index;
        var tabs=Stack("Tabs").Children;
        for(int i=0;i<tabs.Count;i++){
            var b=(Button)tabs[i];b.Foreground=i==tab?Brushes.White:BrushOf("#C4FFFFFF");
            ((Border)b.Content).BorderBrush=i==tab?selectedBrush:Brushes.Transparent;
            var caption=(TextBlock)((Border)b.Content).Child;
            var normal=siteFonts&&!Original("tab")?FontWeight.FromOpenTypeWeight(Face("tab").weight):FontWeights.Normal;
            caption.FontWeight=i==tab&&normal.ToOpenTypeWeight()<700?FontWeights.Bold:normal;
            b.FontWeight=caption.FontWeight;
            if(i==tab)b.BringIntoView();
        }
        var list=Stack("Articles").Children;list.Clear();
        Get<ScrollViewer>("ArticleScroll").ScrollToTop();
        if(groups.Count==0){list.Add(ButtonFor(L.T("前往官网查看公告","公式サイトでお知らせを見る","View News on Official Site"),L.T("官网公告","公式サイト","Official News"),()=>Store.Open(active.news)));return;}
        foreach(var article in groups[tab].rows.Where(a=>a!=null && Store.Web(a.link))){
            var row=new DockPanel();
            var date=new TextBlock{Text=DateLabel(article.publishTime),Foreground=BrushOf("#C9FFFFFF"),FontSize=13,
                FontFamily=new FontFamily("Segoe UI"),Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            StyleNews(date,"date");
            DockPanel.SetDock(date,Dock.Right);row.Children.Add(date);
            row.Children.Add(StyleNews(new TextBlock{Text=article.title,TextTrimming=TextTrimming.CharacterEllipsis,
                FontFamily=japanese,Language=japan,FontSize=15,VerticalAlignment=VerticalAlignment.Center},"title"));
            var b=ButtonFor(row,article.title,()=>Store.Open(article.link));
            b.ToolTip=StyleNews(new TextBlock{Text=article.title,FontFamily=japanese,Language=japan,MaxWidth=440,TextWrapping=TextWrapping.Wrap},"title");
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Height=31;b.Padding=new Thickness(4,0,4,0);
            list.Add(b);
        }
    }
    void ShowBanner(int index){
        slide.Stop();
        var box=Get<Grid>("BannerBox");
        var row=(Grid)box.Parent;
        Show("BannerBox",banners.Count>0);
        Show("Pager",banners.Count>1);
        row.ColumnDefinitions[0].Width=new GridLength(banners.Count==0?0:0.9,GridUnitType.Star);
        if(banners.Count==0)return;
        page=index%banners.Count;
        var item=banners[page];
        var b=Btn("Banner");
        var image=Store.Image(active.BannerImage(item));
        Get<Border>("BannerFill").Background=new ImageBrush(image){Stretch=Stretch.UniformToFill};
        b.Background=new ImageBrush(image){Stretch=Stretch.Uniform};
        b.ToolTip=item.articleTitle??(Store.Web(item.jump_url)?L.T("查看活动详情","詳細を見る","View Details"):L.T("活动图片","バナー画像","Banner Image"));
        if(siteFonts&&item.articleTitle!=null)b.ToolTip=StyleNews(new TextBlock{Text=item.articleTitle,MaxWidth=440,TextWrapping=TextWrapping.Wrap},"title");
        b.Click-=OpenBanner;b.Click+=OpenBanner;
        var dots=Stack("Dots").Children;dots.Clear();
        if(banners.Count==1)return;
        for(int i=0;i<banners.Count;i++){
            int pos=i;
            var point=new Border{Background=i==page?selectedBrush:BrushOf("#80FFFFFF"),Height=5,Width=i==page?14:5,CornerRadius=new CornerRadius(3)};
            var button=ButtonFor(point,banners[i].articleTitle??L.F("活动 {0}","バナー {0}","Banner {0}",i+1),()=>ShowBanner(pos));
            if(siteFonts&&banners[i].articleTitle!=null)button.ToolTip=StyleNews(new TextBlock{Text=banners[i].articleTitle,MaxWidth=440,TextWrapping=TextWrapping.Wrap},"title");
            button.Padding=new Thickness(4,7,4,7);dots.Add(button);
        }
        if((item.articleTitle!=null || active.Current.news.banner_loop==true)&&!check){
            slide.Interval=TimeSpan.FromSeconds(Math.Max(4,Math.Min(90,active.Current.news.time_interval??7)));slide.Start();
        }
    }
    void OpenBanner(object sender,RoutedEventArgs e){if(banners.Count>0)Store.Open(banners[page].jump_url);}
    void UpdatePlayFace(bool hovered){
        var art=Get<Image>("PlayArt");
        var msg=Get<Border>("PlayMessage");
        var lbl=Text("PlayLabel");
        if(isPlayReady || actionArt==null){
            Show("PlayArt",isPlayReady);
            Show("PlayMessage",!isPlayReady);
            if(isPlayReady){
                art.Source=hovered?hoverArt:startArt;
            }else{
                msg.Background=BrushOf("#F073DFFF");
                msg.CornerRadius=new CornerRadius(30);
                msg.Width=244;
                msg.Padding=new Thickness(18,14,18,14);
                msg.Margin=new Thickness(0);
                ResetActionLabel(lbl);
                lbl.Foreground=BrushOf("#0D1C29");
                lbl.FontSize=18;
                lbl.Effect=null;
            }
            return;
        }
        Show("PlayArt",true);
        Show("PlayMessage",true);
        art.Source=hovered?actionHoverArt:actionArt;
        ActionButtonStyle style;
        if(!ActionStyles.TryGetValue(active.id,out style))
            style=new ActionButtonStyle{Margin=new Thickness(36,18,36,18),ShadowColor="#000000",ShadowBlur=5,ShadowOpacity=0.65};
        msg.Background=Brushes.Transparent;
        msg.CornerRadius=new CornerRadius(0);
        msg.Width=Double.NaN;
        msg.Padding=new Thickness(0);
        msg.Margin=style.Margin;
        StyleActionLabel(lbl,style);
        Brush fg=hovered?(style.HoverBrush??BrushOf(style.HoverColor)):(style.NormalBrush??BrushOf(style.NormalColor));
        string sc=(hovered && style.HoverShadowColor!=null)?style.HoverShadowColor:style.ShadowColor;
        double sb=(hovered && style.HoverShadowColor!=null)?style.HoverShadowBlur:style.ShadowBlur;
        double so=(hovered && style.HoverShadowColor!=null)?style.HoverShadowOpacity:style.ShadowOpacity;
        System.Windows.Media.Effects.Effect fx=sc!=null
            ? new System.Windows.Media.Effects.DropShadowEffect{
                Color=(Color)ColorConverter.ConvertFromString(sc),
                BlurRadius=sb,ShadowDepth=0,Opacity=so
              }
            : null;
        var stroke=Get<DrawingPath>("PlayLabelStroke");
        if(stroke.Visibility==Visibility.Visible){
            stroke.Fill=fg;
            stroke.Stroke=fg;
            stroke.Effect=fx;
            lbl.Effect=null;
        }else{
            lbl.Foreground=fg;
            lbl.Effect=fx;
            stroke.Effect=null;
        }
    }
    static Brush CreateMarqueeMask(){
        var brush=new LinearGradientBrush{StartPoint=new Point(0,0.5),EndPoint=new Point(1,0.5)};
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#D8FFFFFF"),0.0));
        brush.GradientStops.Add(new GradientStop(Colors.White,0.03));
        brush.GradientStops.Add(new GradientStop(Colors.White,0.90));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#00FFFFFF"),1.0));
        brush.Freeze();
        return brush;
    }
    void StopDownloadTitleMarquee(){
        var tx=(TranslateTransform)Get<StackPanel>("DownloadTitleTrack").RenderTransform;
        tx.BeginAnimation(TranslateTransform.XProperty,null);
        tx.X=0;
        Show("DownloadTitleClone",false);
        Get<Border>("DownloadTitleClip").OpacityMask=null;
        marqueeRunning=false;
    }
    void SyncDownloadTitleMarquee(bool force){
        if(Get<Border>("DownloadCard").Visibility!=Visibility.Visible){
            StopDownloadTitleMarquee();
            marqueeText=null;
            marqueeClipWidth=0;
            return;
        }
        var clip=Get<Border>("DownloadTitleClip");
        var title=Text("DownloadTitle");
        var clone=Text("DownloadTitleClone");
        double viewW=clip.ActualWidth;
        if(viewW<=1.0){
            window.Dispatcher.InvokeAsync(()=>SyncDownloadTitleMarquee(true),DispatcherPriority.Loaded);
            return;
        }
        title.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        double textW=title.DesiredSize.Width;
        if(!force && marqueeText==title.Text && Math.Abs(marqueeClipWidth-viewW)<1.0)return;
        marqueeText=title.Text;
        marqueeClipWidth=viewW;
        if(textW<=viewW+0.5){
            StopDownloadTitleMarquee();
            return;
        }
        clone.Text=title.Text;
        Show("DownloadTitleClone",true);
        clip.OpacityMask=CreateMarqueeMask();
        double cycle=textW+36.0;
        var tx=(TranslateTransform)Get<StackPanel>("DownloadTitleTrack").RenderTransform;
        if(check){
            tx.BeginAnimation(TranslateTransform.XProperty,null);
            tx.X=0;
            marqueeRunning=true;
            return;
        }
        double scrollSeconds=Math.Max(2.5,cycle/36.0);
        var anim=new DoubleAnimationUsingKeyFrames{RepeatBehavior=RepeatBehavior.Forever};
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.2))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-cycle,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.2+scrollSeconds))));
        tx.BeginAnimation(TranslateTransform.XProperty,anim);
        marqueeRunning=true;
    }
    void UpdateDownloadCard(){
        Transfer t=active==null?null:(active.Installing?active.Transfer:((active.Pending || active.PendingLauncher)?active.LastTransfer:null));
        bool visible=t!=null && (playHovered || downloadPreview) && !immersive &&
            Get<Grid>("Panel").Visibility!=Visibility.Visible &&
            Get<Border>("AccountShade").Visibility!=Visibility.Visible &&
            Get<Grid>("UpdateDialog").Visibility!=Visibility.Visible &&
            Get<Grid>("InstallDialog").Visibility!=Visibility.Visible &&
            Get<Grid>("PredownloadDialog").Visibility!=Visibility.Visible &&
            Get<Grid>("AppDialog").Visibility!=Visibility.Visible;
        Show("DownloadCard",visible);
        if(!visible){
            StopDownloadTitleMarquee();
            marqueeText=null;
            marqueeClipWidth=0;
            UpdatePredownloadUi();
            return;
        }
        Text("DownloadTitle").Text=t.CardTitle;
        Text("DownloadHint").Text=(active.Installing && t.CanPause)
            ? L.T("点击暂停","クリックで一時停止","Click to pause")
            : (t.state=="paused"?L.T("点击继续","クリックで再開","Click to resume"):"");
        Text("DownloadPercent").Text=t.percent+"%";
        Text("DownloadSize").Text=t.SizeText;
        Show("DownloadBudget",t.requiredSpace.HasValue);
        if(t.requiredSpace.HasValue){
            long? available=Store.GetDriveAvailableSpace(active.Folder);
            Text("DownloadBudget").Text=t.Budget+(available.HasValue?" · "+
                L.F("当前可用 {0}","空き容量 {0}","Available {0}",Transfer.FormatBytes(available.Value)):"");
        }
        var track=Get<Border>("DownloadTrack");
        double trackW=track.ActualWidth>0?track.ActualWidth:274.0;
        Get<Border>("DownloadFill").Width=Math.Round(trackW*t.Ratio,1);
        Text("DownloadSpeed").Text=Transfer.FormatSpeed(t.BytesPerSec);
        Text("DownloadEta").Text=Transfer.FormatEta(t.RemainingSeconds);
        SyncDownloadTitleMarquee(false);
        UpdatePredownloadUi();
    }
    void PlayState(){
        var config=active.Inspect(active.Folder);
        DateTime time;
        bool busy=!check&&((started.TryGetValue(active.id,out time)&&DateTime.UtcNow-time<TimeSpan.FromSeconds(8))||active.Running());
        var remote=active.Current.game;
        bool newer=config!=null && Store.Newer(remote.game_latest_version,config.version);
        bool required=config!=null && (Store.VersionNumber(config.version)==null || remote.Required(config.version));
        bool pending=active.Pending || active.PendingLauncher;
        bool needLauncher=!active.HasOfficialLauncher && (config==null || required);
        bool play=!busy && !pending && !required && config!=null && !active.Installing && !active.Uninstalling;
        string install=pending?L.T("继续下载","ダウンロード再開","Resume"):needLauncher?L.T("下载启动器","ランチャー取得","Get Launcher"):config==null?L.T("安装","インストール","Install"):L.T("更新游戏","アップデート","Update");
        string action=active.Uninstalling?L.T("卸载中…","削除中…","Uninstalling…"):active.Installing?active.Transfer.Label:busy?L.T("游戏运行中","起動中","Running"):play?L.T("启动游戏","ゲーム起動","Launch"):install;
        string setup=SetupStatus(active);
        if(setup!=null && !play && !active.Installing)action=setup;
        isPlayReady=play;
        Text("PlayLabel").Text=action;
        UpdatePlayFace(Btn("Play").IsMouseOver);
        bool hasCard=active.Installing || (pending && active.LastTransfer!=null);
        Btn("Play").ToolTip=hasCard?null:(action+" · "+active.DisplayName);
        System.Windows.Automation.AutomationProperties.SetName(Btn("Play"),action+" · "+active.DisplayName);
        Btn("Play").IsEnabled=!busy && !closing && !active.Uninstalling && (active.Installing?active.Transfer.CanPause:play||(setup==null && Store.Config.online));
        Show("UpdateGame",(active.Installing && !active.Transfer.IsLauncherInstaller) || (!needLauncher && (active.Pending||newer||required||config==null)));
        Btn("UpdateGame").Content=active.Installing?L.T("暂停","一時停止","Pause"):install;
        Btn("UpdateGame").IsEnabled=!busy && !closing && !active.Uninstalling && (active.Installing?active.Transfer.CanPause:setup==null && Store.Config.online);
        if(busy)running.Start();else running.Stop();
        string label=L.T("日服","","JP");
        if(config!=null){
            label+=(label.Length>0?"   /   ":"")+config.version;
            if(newer)label+="  →  "+remote.game_latest_version;
        }
        Text("Version").Text=label;
        Text("GameUpdateState").Text=active.Uninstalling?L.T("正在卸载…","アンインストール中…","Uninstalling…"):active.Installing?active.Transfer.Label:pending?L.T("已暂停","一時停止中","Paused"):
            config==null?L.T("未安装","未インストール","Not Installed"):required?L.T("需要更新","要アップデート","Update Required"):newer?L.T("有新版本","更新あり","Update Available"):
            !Store.Config.online?L.T("离线","オフライン","Offline"):active.GameChecked==true?L.T("已是最新","最新","Up to date"):active.GameChecked==false?L.T("检查失败","確認失敗","Check failed"):active.Busy?L.T("检查中","確認中","Checking"):L.T("待检查","未確認","Pending");
        UpdateDownloadCard();
    }
    void Play(){
        if(active.LingeringInstall)return;
        var config=active.Inspect(active.Folder);
        if(active.Installing){PauseInstall(active.Transfer);return;}
        if(active.PreparingInstall || active.Uninstalling)return;
        if(!active.HasOfficialLauncher && (config==null || active.Current.game.Required(config.version) || active.PendingLauncher)){
            DownloadOfficialLauncherFlow(active);return;
        }
        if(active.Pending || config==null || Store.VersionNumber(config.version)==null || active.Current.game.Required(config.version)){
            Install(active);return;
        }
        if(active.Running()){PlayState();return;}
        try{
            Process.Start(active.StartInfo());
            started[active.id]=DateTime.UtcNow;
            PlayState();
            if(Store.Config.minimize)window.WindowState=WindowState.Minimized;
        }catch(System.ComponentModel.Win32Exception e){if(e.NativeErrorCode!=1223)Warn(e.Message);}
    }
    void OpenLauncher(Game g){
        if(g.HasActiveWriter || g.MaintenanceBusy || g.Predownload.Preparing || g.Uninstalling){
            Warn(Store.InstallError("locked"));return;
        }
        try {
            Process.Start(new ProcessStartInfo(g.LauncherExe){WorkingDirectory=g.LauncherFolder,UseShellExecute=true});
        }catch(Exception error){Warn(error.Message);}
    }
    void CloseInstallDialog(bool accepted){
        var tcs=installDialogResult;
        installDialogResult=null;
        installDialogGame=null;
        if(Get<Grid>("InstallDialog").Visibility==Visibility.Visible)Show("InstallDialog",false);
        UpdateDownloadCard();
        if(tcs!=null)tcs.TrySetResult(accepted);
    }
    void RefreshInstallDialogSpace(){
        var g=installDialogGame;
        if(g==null)return;
        string raw=Get<TextBox>("InstallPathInput").Text;
        string normalized=Store.NormalizeInstallFolder(raw,g.id)??raw;
        long? need=g.Current!=null && g.Current.game!=null?Store.TryParseStorageSizeBytes(g.Current.game.decompression_size):null;
        long? free=Store.GetDriveAvailableSpace(normalized);
        var freeText=Text("InstallFreeSpace");
        if(free.HasValue){
            freeText.Text=L.F("可用空间：{0}","空き容量：{0}","Available: {0}",Transfer.FormatBytes(free.Value));
            freeText.Foreground=BrushOf((need.HasValue && free.Value<need.Value)?"#FF7B73":"#B4B8C0");
        }else{
            freeText.Text=L.T("可用空间：--","空き容量：--","Available: --");
            freeText.Foreground=BrushOf("#B4B8C0");
        }
    }
    void BrowseInstallFolder(){
        var g=installDialogGame;
        if(g==null)return;
        string current=Store.NormalizeInstallFolder(Get<TextBox>("InstallPathInput").Text,g.id)??g.Folder;
        string initial=Directory.Exists(current)?current:Path.GetDirectoryName(current);
        using(var dialog=new Forms.FolderBrowserDialog{
            Description=g.DisplayName+((g.Current!=null && g.Current.game!=null && !String.IsNullOrEmpty(g.Current.game.decompression_size))?"  "+g.Current.game.decompression_size:""),
            SelectedPath=Directory.Exists(initial)?initial:Path.GetPathRoot(g.Folder),
            ShowNewFolderButton=true
        }){
            if(dialog.ShowDialog()!=Forms.DialogResult.OK)return;
            string normalized=Store.NormalizeInstallFolder(dialog.SelectedPath,g.id);
            if(normalized!=null)Get<TextBox>("InstallPathInput").Text=normalized;
        }
    }
    void ConfirmInstallDialog(){
        var g=installDialogGame;
        if(g==null)return;
        string folder=Store.NormalizeInstallFolder(Get<TextBox>("InstallPathInput").Text,g.id);
        var err=Text("InstallErrorText");
        if(folder==null){
            err.Text=L.T("请输入有效的安装路径。","有効なインストールパスを入力してください。","Please enter a valid installation path.");
            Show("InstallErrorText",true);
            return;
        }
        Get<TextBox>("InstallPathInput").Text=folder;
        if(Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() &&
           g.Inspect(folder)==null && !File.Exists(Path.Combine(folder,".yostar-install","owner.json"))){
            err.Text=L.T("目录已被占用，请选择其他安装位置。","選択したフォルダには他のファイルが存在します。別の場所を選択してください。","Selected folder is not empty. Please choose another location.");
            Show("InstallErrorText",true);
            return;
        }
        long? need=g.Current!=null && g.Current.game!=null?Store.TryParseStorageSizeBytes(g.Current.game.decompression_size):null;
        long? free=Store.GetDriveAvailableSpace(folder);
        if(need.HasValue && free.HasValue && free.Value<need.Value){
            err.Text=L.T("磁盘空间不足，请选择其他盘符或清理空间。","ディスク容量が不足しています。別のドライブを選択するか空き容量を確保してください。","Insufficient disk space. Please choose another drive or free up space.");
            Show("InstallErrorText",true);
            return;
        }
        Store.Config.folders[g.id]=folder;
        if(!check)Save();
        CloseInstallDialog(g.Inspect(folder)==null || g.Pending);
    }
    Task<bool> ShowInstallDialogAsync(Game g){
        if(installDialogResult!=null){installDialogResult.TrySetResult(false);installDialogResult=null;}
        var tcs=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        installDialogResult=tcs;
        installDialogGame=g;
        Get<Border>("InstallGameIcon").Background=new ImageBrush(Store.Image(Path.Combine(g.Assets,"icon.png"))){Stretch=Stretch.UniformToFill};
        Text("InstallDialogTitle").Text=L.F("安装 {0}","{0} をインストール","Install {0}",g.DisplayName);
        string sizeText=g.Current!=null && g.Current.game!=null && !String.IsNullOrWhiteSpace(g.Current.game.decompression_size)
            ? g.Current.game.decompression_size.Trim() : "--";
        Text("InstallRequiredSpace").Text=L.F("所需存储空间：{0}","必要なストレージ容量：{0}","Required space: {0}",sizeText);
        Get<TextBox>("InstallPathInput").Text=g.Folder;
        Show("InstallErrorText",false);
        RefreshInstallDialogSpace();
        Show("InstallDialog",true);
        UpdateDownloadCard();
        Btn("InstallConfirm").Focus();
        return tcs.Task;
    }
    void HandleLauncherAction(Game g){
        if(g==null)return;
        if(g.Installing && g.Transfer.IsLauncherInstaller){g.Transfer.Pause();PlayState();Status();return;}
        if(!g.HasOfficialLauncher){DownloadOfficialLauncherFlow(g);return;}
        OpenLauncher(g);
    }
    async void DownloadOfficialLauncherFlow(Game g){
        if(g.Installing){g.Transfer.Pause();PlayState();Status();return;}
        if(check||closing||!Store.Config.online)return;
        try{
            var result=await Store.DownloadOfficialLauncher(g,()=>{
                window.Dispatcher.InvokeAsync(()=>{if(active==g && !closing){PlayState();Status();}});
            });
            if(result.state=="done" && !closing){
                g.Status=L.F("已下载官方启动器 {0}，正在启动安装程序…","公式ランチャー {0} をダウンロードしました。インストーラーを起動しています…","Downloaded official launcher {0}. Starting installer…",result.version);
                if(active==g)Status();
                try{
                    var installer=Process.Start(new ProcessStartInfo(result.filePath){UseShellExecute=true});
                    await WatchOfficialInstallAsync(g,installer);
                }catch(System.ComponentModel.Win32Exception e){
                    if(e.NativeErrorCode==1223){
                        Warn(L.F("已取消启动安装程序。校验通过的安装包已保存在：\n{0}\n再次点击下载即可直接运行。","インストーラーの起動がキャンセルされました。検証済みのファイルは以下に保存されています：\n{0}\nもう一度クリックすると直接起動できます。","Installer launch was cancelled. The verified package is saved at:\n{0}\nClick Download again to launch it.",result.filePath));
                    }else{
                        Warn(e.Message);
                    }
                }
            }else if(result.state!="paused" && !closing){
                Warn(Store.InstallError(result.reason));
            }
        }catch(Exception error){if(!closing)Warn(error.Message);}
        finally{
            if(active==g && !closing)Paint();
            if(closing && !games.Any(item=>item.Installing) && !games.Any(item=>item.Predownload.Active))window.Close();
        }
    }
    void PauseInstall(Transfer transfer){
        transfer.Pause();
        if(transfer.CanPause)Warn(L.T("无法暂停下载，请重试。","一時停止できませんでした。","Could not pause download. Please retry."));
        PlayState();
        Status();
    }
    async void Install(Game g){
        if(g.Installing){PauseInstall(g.Transfer);return;}
        if(g.LingeringInstall){
            Warn(L.T("上一个下载进程仍在退出，请稍后再试。","前回のダウンロードプロセスが終了中です。しばらくしてから再試行してください。","The previous download process is still exiting. Please try again shortly."));
            return;
        }
        if(check||closing||!Store.Config.online||g.Running()||g.Uninstalling)return;
        if(!g.HasOfficialLauncher){DownloadOfficialLauncherFlow(g);return;}
        if(g.PreparingInstall || g.Sweeping)return;
        g.PreparingInstall=true;
        bool attempted=false;
        try {
            if(predownloadDialogGame==g)ClosePredownloadDialog();
            if(g.Predownload.RestorePlan!=null)g.Predownload.RestorePlan.Cancel();
            if(!await EnsureRuntimeAsync(g,true) || active!=g || !Store.Config.online)return;
            if(!Store.IsProviderUpToDate(g)){
                bool prepared=await Store.PrepareProviderAsync(g,true);
                if(!prepared || !Store.IsProviderUpToDate(g)){
                    bool openOfficial=await ShowAppDialogAsync(
                        L.AppName,
                        L.T("已检测到官方启动器，但本地同步组件尚未就绪。是否直接打开官方启动器进行下载或更新？",
                            "公式ランチャーは検出されましたが、ローカル同期コンポーネントが未準備です。公式ランチャーを開きますか？",
                            "The official launcher is installed, but local sync components are not ready. Open the official launcher instead?"),
                        L.T("打开官方启动器","公式ランチャーを開く","Open Official Launcher"),
                        L.Cancel,false);
                    if(openOfficial)OpenLauncher(g);
                    return;
                }
            }
            if(!g.Pending && g.Inspect(g.Folder)==null && !await ShowInstallDialogAsync(g))return;
            string folder=g.Folder;
            if(g.Predownload.Active && !await Store.PausePredownloadAndWaitAsync(g)){
                Warn(L.T("正在等待预下载停止，请稍后再试。","事前ダウンロードの停止を待っています。しばらくしてから再試行してください。","Still waiting for predownload to stop. Please try again shortly."));
                return;
            }
            for(int i=0;i<60 && (g.Predownload.DialogPlans>0 || g.Predownload.PlanCalculating || g.Predownload.Preparing);i++)
                await Task.Delay(150);
            if(g.Predownload.DialogPlans>0 || g.Predownload.PlanCalculating || g.Predownload.Preparing){
                Warn(PredownloadStore.ErrorMessage("locked"));
                return;
            }
            if(active!=g || !Store.Config.online || closing || g.HasActiveWriter || g.Uninstalling || g.Running() || g.Folder!=folder)return;
            if(g.LauncherRunning()){Warn(Store.InstallError("locked"));return;}
            installErrors.Remove(g);
            string lastTransferState=null;
            attempted=true;
            var result=await Store.InstallGame(g,()=>{
                if(active!=g)return;
                string curState=g.Transfer!=null?g.Transfer.state:null;
                if(curState!=lastTransferState){
                    lastTransferState=curState;
                    lastBgUiRefreshUtc=DateTime.UtcNow;
                    if(!windowMinimized){PlayState();Status();}
                } else if(g.Transfer!=null){
                    if(windowMinimized)return;
                    if((!windowActive || !playHovered) && (DateTime.UtcNow-lastBgUiRefreshUtc).TotalMilliseconds<1000.0)return;
                    lastBgUiRefreshUtc=DateTime.UtcNow;
                    Text("PlayLabel").Text=g.Transfer.Label;
                    UpdatePlayFace(Btn("Play").IsMouseOver);
                    Text("GameUpdateState").Text=g.Transfer.Label;
                    UpdateDownloadCard();
                }
            },()=>{
                window.Dispatcher.InvokeAsync(()=>{
                    if(active==g && !closing)Paint();
                    if(closing && !games.Any(item=>item.HasActiveWriter))window.Close();
                });
            });
            if(result.state=="done"){
                var installed=g.Inspect(g.Folder);
                if(installed==null || installed.version!=result.version)Warn(L.T("安装检查失败，请重新选择游戏目录。","インストール確認に失敗しました。ゲームフォルダを再選択してください。","Installation check failed. Please re-select the game folder."));
                else {g.Current.game.game_latest_version=result.version;g.GameChecked=true;CheckInstalledCache(g,result.runId??"");Refresh(g);}
            } else if(result.state!="paused" && !closing){
                if(result.reason=="version")g.Schedule.Full=true;
                string message=Store.InstallError(result.reason);
                if(result.reason=="space" && result.requiredSpace.HasValue){
                    message+="\n"+result.Budget;
                    if(result.shortfall>0)message+="\n"+L.F("计入其他任务后至少还需 {0}","他のタスクを含めて不足 {0}",
                        "Additional space needed including other tasks: {0}",Transfer.FormatBytes(result.shortfall.Value));
                }
                installErrors[g]=Tuple.Create(folder,g.Current.game.game_latest_version,message);
                noticeTimer.Start();
            }
        }catch(Exception error){if(!closing)Warn(error.Message);}
        finally {
            g.PreparingInstall=false;
            if(attempted)g.Schedule.Pending=true;
            if(!closing && g.Schedule.Full)Refresh(g);
            else if(!closing && attempted && active==g)PollVersions(false);
            if(active==g)Paint();
            if(closing && !games.Any(item=>item.HasActiveWriter))window.Close();
        }
    }
    void Locate(){
        if(active.Sweeping || active.HasActiveWriter || active.PreparingInstall || active.Predownload.Preparing || active.Uninstalling)return;
        using(var dialog=new Forms.FolderBrowserDialog{Description=L.F("选择 {0} 的游戏安装目录","{0} のゲームフォルダを選択","Select {0} installation folder",active.DisplayName),SelectedPath=active.Folder,ShowNewFolderButton=false}){
            if(dialog.ShowDialog()!=Forms.DialogResult.OK)return;
            if(active.Inspect(dialog.SelectedPath)==null){Warn(L.T("请选择包含正确游戏程序和 game-launcher-config.json 的安装目录。","正しいゲーム実行ファイルと game-launcher-config.json を含むフォルダを選択してください。","Select a folder containing the game executable and game-launcher-config.json."));return;}
            if(active.Predownload.PlanCalculating || active.Predownload.DialogPlans>0 || active.HasActiveWriter || active.Sweeping)return;
            Store.Config.folders[active.id]=dialog.SelectedPath;
            active.Predownload=new PredownloadRuntime();
            RestorePredownloadRuntime(active);
            CheckInstalledCache(active);
            Save();Paint();Refresh(active);
        }
    }
    async void UninstallGameFlow(Game g){
        if(g==null || check || closing || g.MaintenanceBusy || g.Predownload.Preparing || g.Installing || g.LingeringInstall || g.PreparingInstall || g.Busy || g.Uninstalling)return;
        string folder=g.Folder,runId=g.Predownload.RunId;
        if(g.Inspect(g.Folder)==null){PlayState();Status();return;}
        if(g.Running()){
            Warn(L.T("游戏正在运行，请先关闭游戏后再卸载。","ゲームが起動中です。終了してからアンインストールしてください。","The game is currently running. Please close it before uninstalling."));
            return;
        }
        if(!Store.IsSafeGameUninstallFolder(g.Folder,g)){
            Warn(L.T("当前游戏目录未通过安全校验，无法执行卸载，请检查游戏目录设置。","現在のゲームフォルダが安全性確認に失敗したため、アンインストールできません。フォルダ設定を確認してください。","The game folder failed safety checks and cannot be uninstalled automatically. Please check the game folder setting."));
            return;
        }
        bool ok=await ShowAppDialogAsync(
            L.F("卸载 {0}","{0} をアンインストール","Uninstall {0}",g.DisplayName),
            L.F("将永久删除以下目录中的游戏本体文件：\n{0}\n\n本操作不会删除 Yostar Launcher 内的抽卡记录、账号登录与启动器设置。",
                "以下のフォルダ内のゲーム本体ファイルを完全に削除します：\n{0}\n\nYostar Launcher 内のガチャ履歴・ログイン情報・ランチャー設定は保持されます。",
                "This will permanently delete game files in:\n{0}\n\nGacha history, account session, and settings inside Yostar Launcher will be kept.",g.Folder),
            L.T("卸载游戏","ゲームを削除","Uninstall Game"),
            L.Cancel,true);
        if(!ok || closing || g.MaintenanceBusy || g.Predownload.Preparing || g.LauncherRunning() || g.Installing || g.LingeringInstall || g.PreparingInstall || g.Busy || g.Uninstalling ||
           g.Folder!=folder || g.Predownload.RunId!=runId)return;
        g.Uninstalling=true;
        g.Status=L.T("正在卸载游戏…","ゲームをアンインストール中…","Uninstalling game…");
        if(active==g){PlayState();Status();}
        try{
            if(g.Predownload.Active && !await Store.PausePredownloadAndWaitAsync(g)){
                Warn(L.T("正在等待预下载停止，请稍后再试。","事前ダウンロードの停止を待っています。しばらくしてから再試行してください。","Still waiting for predownload to stop. Please try again shortly."));
                return;
            }
            if(closing || g.HasActiveWriter || g.Folder!=folder || g.Predownload.RunId!=runId)return;
            await Store.UninstallGameAsync(g);
            g.GameChecked=null;
            g.LastTransfer=null;
            g.Status=L.T("已卸载游戏","ゲームをアンインストールしました","Game uninstalled");
        }catch(Exception ex){
            g.Status=L.T("卸载失败","アンインストール失敗","Uninstall failed");
            if(!closing)Warn(L.F("卸载失败：{0}","アンインストールに失敗しました：{0}","Uninstall failed: {0}",ex.Message));
        }finally{
            g.Uninstalling=false;
            if(active==g && !closing)Paint();
        }
    }
    async void UninstallLauncherFlow(Game g){
        if(g==null || check || closing || g.Busy || g.Uninstalling || !g.HasOfficialLauncher)return;
        if(g.HasActiveWriter || g.MaintenanceBusy || g.PreparingInstall || g.Predownload.Preparing){
            Warn(Store.InstallError("locked"));
            return;
        }
        if(g.LauncherRunning()){
            Warn(L.T("官方启动器正在运行，请先关闭后再卸载。","公式ランチャーが起動中です。終了してからアンインストールしてください。","The official launcher is currently running. Please close it before uninstalling."));
            return;
        }
        var psi=Store.ResolveOfficialUninstaller(g);
        if(psi==null){
            Warn(L.F("未在官方启动器目录中找到卸载程序：\n{0}","公式ランチャーのフォルダ内にアンインストーラーが見つかりませんでした：\n{0}","Could not find the official uninstaller inside:\n{0}",g.LauncherFolder));
            return;
        }
        bool ok=await ShowAppDialogAsync(
            L.F("卸载 {0} 官方启动器","{0} 公式ランチャーを削除","Uninstall {0} Official Launcher",g.DisplayName),
            L.F("即将启动官方启动器卸载程序：\n{0}\n\n卸载官方启动器不会删除游戏本体；完成后将自动清理本地同步组件。",
                "公式ランチャーのアンインストーラーを起動します：\n{0}\n\nゲーム本体は削除されません。完了後にローカル同期コンポーネントを自動削除します。",
                "Launch the official launcher uninstaller:\n{0}\n\nGame files will not be deleted. Local sync components will be cleaned up automatically after uninstall.",g.LauncherFolder),
            L.T("卸载启动器","ランチャーを削除","Uninstall Launcher"),
            L.Cancel,true);
        if(!ok || closing || g.HasActiveWriter || g.MaintenanceBusy || g.PreparingInstall || g.Predownload.Preparing ||
           g.Busy || g.Uninstalling || !g.HasOfficialLauncher || g.LauncherRunning())return;
        Process uninstProc=null;
        try{
            uninstProc=Process.Start(psi);
        }catch(System.ComponentModel.Win32Exception e){
            if(e.NativeErrorCode!=1223)Warn(e.Message);
            return;
        }catch(Exception ex){
            Warn(ex.Message);
            return;
        }
        g.Status=L.T("已启动官方启动器卸载程序，完成后将自动更新状态","公式ランチャーのアンインストーラーを起動しました。完了後に自動更新します","Launched official launcher uninstaller. Status will update automatically.");
        if(active==g)Status();
        WatchLauncherUninstallAsync(g,uninstProc);
    }
    void SyncPredownloadLimitControls(){
        updatingPredownloadLimitUi=true;
        try{
            var cfg=PredownloadStore.Config;
            Get<RadioButton>("PredownloadUnlimited").IsChecked=!cfg.speedLimitEnabled;
            Get<RadioButton>("PredownloadLimited").IsChecked=cfg.speedLimitEnabled;
            var input=Get<TextBox>("PredownloadLimitInput");
            input.Text=cfg.speedLimitKb.ToString(CultureInfo.InvariantCulture);
            input.IsEnabled=cfg.speedLimitEnabled;
        }finally{
            updatingPredownloadLimitUi=false;
        }
    }
    void CheckInstalledCache(Game g,string runId=null){
        if(check || closing)return;
        var local=g.Inspect(g.Folder);
        if(local==null || Store.VersionNumber(local.version)==null)return;
        string key=g.id+"|"+Path.GetFullPath(g.Folder).TrimEnd('\\').ToLowerInvariant();
        string identity=key+"|"+local.version;
        if(runId==null && identity==g.CleanupIdentity)return;
        g.CleanupIdentity=identity;
        g.CleanupDue=0;
        var tickets=PredownloadStore.Config.cleanup;
        if(Directory.Exists(Path.Combine(g.Folder,PredownloadStore.DirectoryName)) ||
           Store.HasCleanupMarkers(Path.Combine(g.Folder,".yostar-install"))){
            CleanupTicket previous;
            tickets.TryGetValue(key,out previous);
            var ticket=new CleanupTicket{version=local.version,runId=runId,reason="verify"};
            if(previous!=null && previous.version==local.version && runId==null){
                ticket.nextUtc=previous.nextUtc;
                ticket.runId=previous.runId;
            }
            tickets[key]=ticket;
            g.CleanupDue=NowSeconds+Math.Max(5,Math.Min(1800,(ticket.nextUtc-DateTime.UtcNow.Ticks)/TimeSpan.TicksPerSecond));
        }else if(!tickets.Remove(key))return;
        SavePredownload();
    }
    async void TryCleanup(Game g){
        if(check || closing || g.Sweeping || g.CleanupDue==0 || g.CleanupDue>NowSeconds ||
           g.Busy || RefreshBlocked(g) || g.Running() || g.LauncherRunning())return;
        // An unfinished install must resume before maintenance can run. Its
        // completion schedules a fresh ticket even when the version is unchanged.
        if(g.Pending){g.CleanupDue=0;return;}
        string folder=g.Folder,key=g.id+"|"+Path.GetFullPath(folder).TrimEnd('\\').ToLowerInvariant();
        var tickets=PredownloadStore.Config.cleanup;
        CleanupTicket ticket;
        if(!tickets.TryGetValue(key,out ticket) || ticket==null){g.CleanupDue=0;return;}
        g.Sweeping=true;
        try{
            var result=await Task.Run(()=>PredownloadStore.Sweep(g,folder,ticket.version));
            CleanupTicket current;
            if(!tickets.TryGetValue(key,out current) || current!=ticket)return;
            g.CleanupDue=0;
            if(result.Retry){
                ticket.reason="busy";
                if(ticket.attempts<3){
                    int seconds=new[]{60,300,1800}[ticket.attempts++];
                    ticket.nextUtc=DateTime.UtcNow.AddSeconds(seconds).Ticks;
                    g.CleanupDue=NowSeconds+seconds;
                }
            }else tickets.Remove(key);
            DownloadDiagnostics.Write("cleanup",g.id,ticket.runId??"",result.Retry?"warn":"info","sweep",
                "removed="+result.Removed+" bytes="+result.Bytes+" kept="+result.Skipped+" retry="+ticket.attempts);
            SavePredownload();
        }finally{g.Sweeping=false;ArmVersionTimer();CloseAfterMaintenance();}
    }
    void SavePredownload(){
        try{PredownloadStore.Save();}
        catch(Exception ex){
            DownloadDiagnostics.Write("predownload","","","warn","settings_save_failed",ex.Message);
            if(!closing && appDialogResult==null)Warn(L.T("预下载设置或状态未能保存。","事前ダウンロードの設定または状態を保存できませんでした。","Could not save pre-download settings or status."));
        }
    }
    static bool SamePredownload(Game g,string folder,string version,string basis){
        if(g.Folder!=folder || g.Pending || g.Current==null || g.Current.game==null ||
           !PredownloadStore.IsSameTarget(g.Current.preload,version,basis))return false;
        var installed=g.Inspect(folder);
        return installed!=null && g.Current.game.Offers(g.Current.preload,installed.version);
    }
    void BroadcastPredownloadLimit(){
        int kb=PredownloadStore.EffectiveSpeedLimitKb;
        foreach(var g in games){
            if(g.Predownload.Transfer!=null && !Store.UpdatePredownloadSpeedLimit(g,kb))
                Warn(L.T("限速未能应用，请重试。","速度制限を適用できませんでした。","Could not apply speed limit. Please retry."));
        }
        UpdatePredownloadUi();
    }
    void RestorePredownloadRuntime(Game g){
        if(g==null)return;
        var rec=PredownloadStore.GetRecord(g.id);
        var installed=g.Inspect(g.Folder);
        if(installed!=null && rec.ConsumeInstalled(g.Folder,installed.version)){if(!check && window!=null)SavePredownload();}
        if(!String.Equals(g.Folder,rec.gameFolder,StringComparison.OrdinalIgnoreCase))return;
        if(!String.IsNullOrEmpty(rec.completedVersion) && g.Current!=null &&
           PredownloadStore.IsSameTarget(g.Current.preload,rec.completedVersion,rec.completedBasis) &&
           installed!=null){
            // Restore the identity only. A directory can survive missing or corrupt files.
            g.Predownload.Status="idle";
            g.Predownload.ActiveVersion=rec.completedVersion;
            g.Predownload.ActiveBasis=rec.completedBasis;
            return;
        }
        if(rec.paused && g.Current!=null && PredownloadStore.IsSameTarget(g.Current.preload,rec.pausedVersion,rec.pausedBasis)){
            if(installed!=null && Directory.Exists(PredownloadStore.CacheVersionDir(g.Folder,g.Current.preload.version,g.Current.preload.basis))){
                g.Predownload.Status="paused";
                g.Predownload.ActiveVersion=g.Current.preload.version;
                g.Predownload.ActiveBasis=g.Current.preload.basis;
                g.Predownload.LastReceived=rec.lastReceived;
                g.Predownload.LastTotal=rec.lastTotal;
            }
        }
    }
    async void SyncPredownloadStateAfterRefresh(Game g,bool versionsOnly){
        if(g==null || closing)return;
        string folder=g.Folder,runId=g.Predownload.RunId;
        var installed=g.Inspect(g.Folder);
        var remote=g.Current!=null?g.Current.game:null;
        var target=g.Current!=null?g.Current.preload:null;
        string localVer=installed!=null?installed.version:null;
        string lowest=remote!=null?remote.game_lowest_version:null;
        var rec=PredownloadStore.GetRecord(g.id);
        if(rec.ConsumeInstalled(folder,localVer)){
            if(g.Predownload.Status=="completed" && !Store.Newer(g.Predownload.ActiveVersion,localVer))
                g.Predownload.Status="idle";
            if(!check)SavePredownload();
        }
        bool forceUpdate=!String.IsNullOrEmpty(localVer) && !String.IsNullOrEmpty(lowest) && Store.Newer(lowest,localVer);
        if(installed==null || forceUpdate || g.Pending){
            if(g.Predownload.Active)await Store.PausePredownloadAndWaitAsync(g);
            if(active==g && !closing)UpdatePredownloadUi();
            return;
        }
        bool dirty=false;
        if(target!=null && Store.Newer(target.version,localVer)){
            var rt=g.Predownload;
            if(!check && rt.Status=="idle" && !rt.PlanCalculating && !rt.Preparing && !g.HasActiveWriter &&
               !g.PreparingInstall && !g.Uninstalling && predownloadDialogGame!=g &&
               PredownloadStore.IsSameTarget(target,rt.ActiveVersion,rt.ActiveBasis) &&
               PredownloadStore.IsSameTarget(target,rec.completedVersion,rec.completedBasis)){
                rt.RestoreDeferred=!g.PreloadChecked || !g.Schedule.CanRestore(NowSeconds);
                if(rt.RestoreDeferred || g.LauncherRunning())return;
                rt.PlanCalculating=true;
                rt.RestorePlan=new CancellationTokenSource();
                PredownloadPlan plan;
                try{plan=await Store.PlanPredownloadAsync(g,target,rt.RestorePlan.Token);}
                catch(Exception ex){
                    DownloadDiagnostics.Write("predownload",g.id,runId,"warn","restore_check_failed",ex.Message);
                    return;
                }finally{rt.PlanCalculating=false;rt.RestorePlan.Dispose();rt.RestorePlan=null;CloseAfterMaintenance();}
                if(closing || g.PreparingInstall || rt.RunId!=runId || rt.Status!="idle" || g.HasActiveWriter || g.Uninstalling ||
                   !SamePredownload(g,folder,target.version,target.basis) ||
                   !PredownloadStore.IsSameTarget(target,rec.completedVersion,rec.completedBasis))return;
                if(plan!=null && plan.state=="plan"){
                    if(plan.complete || plan.noDownloadRequired)rt.Status="completed";
                    else{
                        rec.completedVersion=rec.completedBasis=null;
                        rec.completionNotified=rec.completionDismissed=false;
                        rec.UnmarkStarted(target.version);
                        dirty=true;
                    }
                }
            }
            if(!String.IsNullOrEmpty(g.Predownload.ActiveVersion) &&
               !PredownloadStore.IsSameTarget(target,g.Predownload.ActiveVersion,g.Predownload.ActiveBasis)){
                // UI replacement is not evidence that a cached version has been installed.
                if(g.Predownload.Active && !await Store.PausePredownloadAndWaitAsync(g)){
                    if(active==g && !closing)UpdatePredownloadUi();
                    return;
                }
                var latestTarget=g.Current!=null?g.Current.preload:null;
                if(g.Folder!=folder || g.Predownload.RunId!=runId || closing || !PredownloadStore.IsSameTarget(latestTarget,target.version,target.basis)){
                    if(active==g && !closing)UpdatePredownloadUi();
                    return;
                }
                target=latestTarget;
                // Keep earlier versions and bases available to the formal installer.
                g.Predownload.Status="idle";
                g.Predownload.ErrorReason=null;
                g.Predownload.Plan=null;
                g.Predownload.ActiveVersion=null;
                g.Predownload.ActiveBasis=null;
                g.Predownload.LastReceived=0;
                g.Predownload.LastTotal=0;
                rec.paused=false;
                dirty=true;
            }
            if(dirty && !check)SavePredownload();
            if(active==g && !closing)UpdatePredownloadUi();
            bool busyUi=Get<Grid>("Panel").Visibility==Visibility.Visible ||
                        Get<Border>("AccountShade").Visibility==Visibility.Visible ||
                        Get<Grid>("UpdateDialog").Visibility==Visibility.Visible ||
                        Get<Grid>("InstallDialog").Visibility==Visibility.Visible ||
                        Get<Grid>("PredownloadDialog").Visibility==Visibility.Visible ||
                        Get<Grid>("AppDialog").Visibility==Visibility.Visible;
            if(!check && !versionsOnly && g.PreloadChecked && !busyUi && !g.Running() && active==g && !g.Installing && !g.Uninstalling &&
               PredownloadStore.ShouldAutoPrompt(rec,g.Folder,target.version,target.basis,localVer,lowest,g.Predownload.AutoPromptedKey)){
                g.Predownload.AutoPromptedKey=PredownloadStore.TargetKey(target.version,target.basis);
                OpenPredownloadDialogAsync(g);
            }
            return;
        }
        // Target was authoritatively withdrawn or is no longer newer than installed version: stop any active task and reset runtime state.
        if(g.Predownload.Active && !await Store.PausePredownloadAndWaitAsync(g)){
            if(active==g && !closing)UpdatePredownloadUi();
            return;
        }
        if(g.Folder!=folder || g.Predownload.RunId!=runId || closing)return;
        var recheckTarget=g.Current!=null?g.Current.preload:null;
        if(recheckTarget!=null && Store.Newer(recheckTarget.version,localVer)){
            if(active==g && !closing)UpdatePredownloadUi();
            return;
        }
        if(g.Predownload.Status!="idle" || !String.IsNullOrEmpty(g.Predownload.ActiveVersion)){
            g.Predownload.Status="idle";
            g.Predownload.ErrorReason=null;
            g.Predownload.Plan=null;
            g.Predownload.ActiveVersion=null;
            g.Predownload.ActiveBasis=null;
            g.Predownload.LastReceived=0;
            g.Predownload.LastTotal=0;
            rec.paused=false;
            dirty=true;
        }
        if(dirty && !check)SavePredownload();
        if(active==g && !closing)UpdatePredownloadUi();
    }
    void SetPredownloadIcon(string mode){
        Show("PredownloadIconCloud",mode=="cloud");
        Show("PredownloadIconPause",mode=="pause");
        Show("PredownloadIconResume",mode=="resume");
        Show("PredownloadIconCheck",mode=="check");
        Show("PredownloadIconGlyphHost",mode=="glyph");
    }
    void UpdatePredownloadArc(double ratio,bool showTrack,string strokeHex){
        var track=Get<System.Windows.Shapes.Ellipse>("PredownloadProgressTrack");
        var arc=Get<DrawingPath>("PredownloadArc");
        track.Visibility=showTrack?Visibility.Visible:Visibility.Collapsed;
        if(!showTrack){
            arc.Visibility=Visibility.Collapsed;
            arc.Data=null;
            return;
        }
        arc.Stroke=BrushOf(strokeHex);
        double clamped=Math.Max(0.0,Math.Min(1.0,ratio));
        if(clamped<=0.001){
            arc.Visibility=Visibility.Collapsed;
            arc.Data=null;
            return;
        }
        const double cx=29.0,cy=29.0,r=27.5;
        var figure=new PathFigure{StartPoint=new Point(cx,cy-r),IsClosed=false,IsFilled=false};
        if(clamped>=0.999){
            figure.Segments.Add(new ArcSegment(new Point(cx,cy+r),new Size(r,r),0,false,SweepDirection.Clockwise,true));
            figure.Segments.Add(new ArcSegment(new Point(cx,cy-r),new Size(r,r),0,false,SweepDirection.Clockwise,true));
        }else{
            double angle=clamped*2.0*Math.PI-Math.PI/2.0;
            var end=new Point(cx+r*Math.Cos(angle),cy+r*Math.Sin(angle));
            figure.Segments.Add(new ArcSegment(end,new Size(r,r),0,clamped>0.5,SweepDirection.Clockwise,true));
        }
        var geo=new PathGeometry();
        geo.Figures.Add(figure);
        geo.Freeze();
        arc.Data=geo;
        arc.Visibility=Visibility.Visible;
    }
    async void OnPredownloadButtonClick(Game g){
        if(g==null || g.Current==null || g.Current.preload==null || closing)return;
        var target=g.Current.preload;
        string st=g.Predownload.Status;
        if(st=="pausing")return;
        if(st=="downloading" || st=="paused" || st=="checking"){
            TogglePredownload(g);
            return;
        }
        if(st=="failed"){
            RetryPredownload(g);
            return;
        }
        if(st=="completed" && PredownloadStore.IsSameTarget(target,g.Predownload.ActiveVersion,g.Predownload.ActiveBasis)){
            await ShowAppDialogAsync(
                L.T("预下载已完成","事前ダウンロード完了","Pre-download Complete"),
                L.F("{0} 已完成预下载，新版本上线后可直接快速更新游玩。",
                    "{0} のダウンロードが完了しました。新バージョン公開後、すぐに更新してプレイできます。",
                    "{0} has finished pre-downloading. You can update quickly when the new version goes live.",target.version),
                L.Ok,null,false);
            return;
        }
        OpenPredownloadDialogAsync(g);
    }
    void ShowDownloadNotice(){
        var g=active;
        if(check || closing || !windowActive || windowMinimized || g==null || !window.IsVisible){
            noticeTimer.Stop();
            return;
        }
        if(immersive || g.Installing || g.Uninstalling || (yostar!=null && yostar.IsOpen) ||
           Get<Grid>("Panel").IsVisible || Get<Border>("AccountShade").IsVisible ||
           Get<Grid>("UpdateDialog").IsVisible || Get<Grid>("InstallDialog").IsVisible ||
           Get<Grid>("PredownloadDialog").IsVisible || Get<Grid>("AppDialog").IsVisible)return;
        noticeTimer.Stop();
        Tuple<string,string,string> err;
        if(installErrors.TryGetValue(g,out err)){
            installErrors.Remove(g);
            if(g.Folder==err.Item1 && g.Current!=null && g.Current.game!=null && g.Current.game.game_latest_version==err.Item2){
                Warn(err.Item3);
                return;
            }
        }
        if(g.Predownload.Status!="completed")return;
        var rec=PredownloadStore.GetRecord(g.id);
        if(rec.completionNotified || rec.completionDismissed ||
           !SamePredownload(g,rec.gameFolder,rec.completedVersion,rec.completedBasis) ||
           !PredownloadStore.IsSameTarget(g.Current.preload,g.Predownload.ActiveVersion,g.Predownload.ActiveBasis))return;
        ShowAppDialogAsync(
            L.T("预下载完成","事前ダウンロード完了","Pre-download Complete"),
            L.F("{0} 已完成预下载，新版本上线后可直接快速更新游玩。",
                "{0} のダウンロードが完了しました。新バージョン公開後、すぐに更新してプレイできます。",
                "{0} has finished pre-downloading. You can update quickly when the new version goes live.",rec.completedVersion),
            L.Ok,null,false);
        if(Get<Grid>("AppDialog").IsVisible){
            rec.completionNotified=true;
            SavePredownload();
        }
    }
    void UpdatePredownloadUi(){
        if(!check && active!=null && !closing && windowActive && !windowMinimized &&
           (installErrors.ContainsKey(active) || active.Predownload.Status=="completed"))noticeTimer.Start();
        bool hideForOverlay=active==null || immersive ||
            Get<Border>("DownloadCard").Visibility==Visibility.Visible ||
            Get<Grid>("Panel").Visibility==Visibility.Visible ||
            Get<Border>("AccountShade").Visibility==Visibility.Visible ||
            Get<Grid>("UpdateDialog").Visibility==Visibility.Visible ||
            Get<Grid>("InstallDialog").Visibility==Visibility.Visible ||
            Get<Grid>("PredownloadDialog").Visibility==Visibility.Visible ||
            Get<Grid>("AppDialog").Visibility==Visibility.Visible;
        if(hideForOverlay || active.Installing || active.Uninstalling){
            Show("PredownloadBtnHost",false);
            Show("PredownloadHoverCard",false);
            return;
        }
        var target=active.Current!=null?active.Current.preload:null;
        var remote=active.Current!=null?active.Current.game:null;
        var installed=active.Inspect(active.Folder);
        string localVer=(check && predownloadPreviewLocalVersion!=null)?predownloadPreviewLocalVersion:(installed!=null?installed.version:null);
        if(active.Pending || remote==null || !remote.Offers(target,localVer)){
            Show("PredownloadBtnHost",false);
            Show("PredownloadHoverCard",false);
            return;
        }
        var rt=active.Predownload;
        Show("PredownloadBtnHost",true);
        var circleBg=Get<System.Windows.Shapes.Ellipse>("PredownloadCircleBg");
        var glyph=Text("PredownloadBtnGlyph");
        var btn=Btn("PredownloadBtn");
        string st=rt.Status;
        bool isComplete=st=="completed" && PredownloadStore.IsSameTarget(target,rt.ActiveVersion,rt.ActiveBasis);
        bool isFailed=st=="failed";
        bool isProgress=st=="checking" || st=="downloading" || st=="pausing" || st=="paused";
        bool showCard=isProgress && (predownloadBtnHovered || predownloadCardHovered || predownloadHoverPreview);

        if(isComplete){
            circleBg.Fill=BrushOf(predownloadBtnHovered?"#FFE75F":"#FFDD1F");
            SetPredownloadIcon("check");
            UpdatePredownloadArc(0,false,"#FFDD1F");
            btn.ToolTip=L.F("预下载已完成 {0}","事前ダウンロード完了 {0}","Pre-download complete {0}",target.version);
            btn.IsEnabled=!closing;
        }else if(isFailed){
            circleBg.Fill=BrushOf(predownloadBtnHovered?"#E54842":"#D93832");
            glyph.Text=predownloadBtnHovered?"\uE72C":"\uE7BA";
            glyph.Foreground=Brushes.White;
            SetPredownloadIcon("glyph");
            UpdatePredownloadArc(0,false,"#FFDD1F");
            btn.ToolTip=PredownloadStore.ErrorMessage(rt.ErrorReason)+
                (rt.ErrorReason=="space" && rt.Shortfall>0 ? L.F(" · 还需 {0}"," · 不足 {0}"," · Short by {0}",Transfer.FormatBytes(rt.Shortfall)):"")+"\n"+L.T("点击重试","クリックでリトライ","Click to retry");
            btn.IsEnabled=!closing;
        }else if(isProgress){
            bool isPaused=st=="paused";
            bool isPausing=st=="pausing";
            bool isChecking=st=="checking";
            var t=rt.Transfer;
            long recBytes=t!=null && t.received.HasValue?t.received.Value:rt.LastReceived;
            long totBytes=t!=null && t.total.HasValue?t.total.Value:(rt.LastTotal>0?rt.LastTotal:target.size);
            int pct=isChecking?0:(t!=null?Math.Min(99,t.percent):(totBytes>0?(int)Math.Min(99,(recBytes*100)/totBytes):0));
            double ratio=isChecking?0.0:(totBytes>0?Math.Max(0.0,Math.Min(1.0,(double)recBytes/totBytes)):(pct/100.0));
            bool btnHover=predownloadBtnHovered || predownloadHoverPreview;
            circleBg.Fill=BrushOf(btnHover?"#FFE75F":"#FFDD1F");
            if(isChecking || isPausing){
                glyph.Text="\uE895";
                glyph.Foreground=BrushOf("#3F434C");
                SetPredownloadIcon("glyph");
                UpdatePredownloadArc(ratio,isPausing,"#A69024");
            }else if(isPaused){
                SetPredownloadIcon("resume");
                UpdatePredownloadArc(ratio,true,"#A69024");
            }else{
                SetPredownloadIcon(btnHover?"pause":"cloud");
                UpdatePredownloadArc(ratio,true,"#FFDD1F");
            }
            btn.IsEnabled=!isPausing && !closing;
            btn.ToolTip=null;
            Text("PredownloadCardTitle").Text=isPaused
                ? L.F("预下载已暂停 · {0}","一時停止中 · {0}","Paused · {0}",target.version)
                : isPausing
                    ? L.F("正在暂停 · {0}","一時停止中 · {0}","Pausing · {0}",target.version)
                    : isChecking
                        ? L.F("校验文件中 · {0}","ファイル確認中 · {0}","Checking · {0}",target.version)
                        : (t!=null && t.state=="waiting")
                            ? t.CardTitle+" · "+target.version
                            : L.F("预下载中 · {0}","事前ダウンロード中 · {0}","Pre-downloading · {0}",target.version);
            Text("PredownloadPercentText").Text=isChecking?"--":(pct+"%");
            string sizeText=totBytes>0?(Transfer.FormatBytes(recBytes)+" / "+Transfer.FormatBytes(totBytes)):Transfer.FormatBytes(recBytes);
            Text("PredownloadSizeText").Text=sizeText;
            var track=Get<Border>("PredownloadTrack");
            double trackW=track.ActualWidth>0?track.ActualWidth:276.0;
            Get<Border>("PredownloadFill").Width=Math.Round(trackW*ratio,1);
            string speedText=t!=null?Transfer.FormatSpeed(t.BytesPerSec):"--";
            int limit=t!=null?rt.AppliedLimitKb:PredownloadStore.EffectiveSpeedLimitKb;
            string limitSuffix=limit>0?L.F(" (限速 {0} KB/s)"," (制限 {0} KB/s)"," (limit {0} KB/s)",limit):"";
            if(t!=null && rt.PendingLimitSeq>rt.AppliedLimitSeq)
                limitSuffix+=L.T("（待确认）","（確認待ち）"," (pending)");
            Text("PredownloadSpeedText").Text=speedText+limitSuffix;
            Text("PredownloadEtaText").Text=t!=null?Transfer.FormatEta(t.RemainingSeconds):"--";
            Text("PredownloadCardHint").Text=isPaused
                ? L.T("点击圆形按钮继续预下载","丸ボタンをクリックして再開","Click the round button to resume")
                : isChecking
                    ? L.T("正在校验本地文件，请稍候…","ローカルファイルを確認しています…","Verifying local files…")
                    : L.T("点击圆形按钮暂停 · 预下载期间可正常游玩","丸ボタンをクリックして一時停止 · プレイ可能","Click the round button to pause · Playable while downloading");
            Btn("PredownloadCancelBtn").IsEnabled=!isPausing && !closing;
        }else{
            circleBg.Fill=BrushOf(predownloadBtnHovered?"#FFE75F":"#FFDD1F");
            SetPredownloadIcon("cloud");
            UpdatePredownloadArc(0,false,"#FFDD1F");
            btn.ToolTip=L.F("预下载 {0}","事前ダウンロード {0}","Pre-download {0}",target.version);
            btn.IsEnabled=!closing;
        }
        if(!active.PreloadChecked && active.GameChecked.HasValue && btn.ToolTip!=null)
            btn.ToolTip+="\n"+L.T("预下载配置未刷新，显示上次结果。","事前ダウンロード情報は前回の結果です。","Showing the last known pre-download configuration.");
        Show("PredownloadHoverCard",showCard);
    }
    void OpenPredownloadDialogAsync(Game g){
        if(g==null || g.Sweeping || g.PreparingInstall || g.Pending || g.Current==null || g.Current.preload==null)return;
        var target=g.Current.preload;
        predownloadDialogGame=g;
        Text("PredownloadBudget").Text="";
        Text("PredownloadDialogVersion").Text=target.version;
        var rec=PredownloadStore.GetRecord(g.id);
        Get<CheckBox>("PredownloadIgnoreCheck").IsChecked=rec.IsIgnored(target.version);
        Show("PredownloadWhatIs",Store.Web(target.description_url));
        Show("PredownloadNoDownloadText",false);
        Show("PredownloadInfoStack",true);
        Show("PredownloadDialogErrorRow",false);
        Btn("PredownloadStartBtn").IsEnabled=false;
        Text("PredownloadFreeSpace").Text="--";
        Text("PredownloadFreeSpace").Foreground=BrushOf("#B4B8C0");
        Text("PredownloadRequiredSpace").Text=L.T("准备中…","準備中…","Preparing…");
        Show("PredownloadDialog",true);
        UpdateDownloadCard();
        Btn("PredownloadStartBtn").Focus();
        if(!check)FetchPredownloadPlanAsync(g);
    }
    void ApplyPredownloadPlanUi(Game g,PredownloadPlan plan,string error){
        if(predownloadDialogGame!=g || Get<Grid>("PredownloadDialog").Visibility!=Visibility.Visible)return;
        long? free=DownloadCoordinator.Available(g.Folder,plan!=null?plan.volume:null);
        Text("PredownloadFreeSpace").Text=free.HasValue?Transfer.FormatBytes(free.Value):"--";
        if(plan==null || plan.state!="plan"){
            Show("PredownloadDialogErrorRow",true);
            Text("PredownloadDialogErrorText").Text=PredownloadStore.ErrorMessage(error??(plan!=null?plan.reason:"network"));
            Text("PredownloadRequiredSpace").Text="--";
            Btn("PredownloadStartBtn").IsEnabled=false;
            return;
        }
        if(plan.noDownloadRequired || plan.complete){
            Text("PredownloadNoDownloadText").Text=plan.complete
                ? L.T("预下载缓存已齐，等待版本上线。","事前ダウンロード済みです。公開をお待ちください。","Pre-download ready. Waiting for release.")
                : L.T("本地游戏文件已满足要求，无需预下载。","事前ダウンロードは不要です。","Local files are up to date. No pre-download needed.");
            Show("PredownloadInfoStack",false);
            Show("PredownloadNoDownloadText",true);
            Show("PredownloadDialogErrorRow",false);
            Btn("PredownloadStartBtn").IsEnabled=false;
            return;
        }
        Show("PredownloadNoDownloadText",false);
        Show("PredownloadInfoStack",true);
        Show("PredownloadDialogErrorRow",false);
        Text("PredownloadBudget").Text=L.F("剩余下载 {0} · 已缓存 {1} · 资源总量 {2}",
            "残り {0} · キャッシュ {1} · 合計 {2}","Remaining {0} · Cached {1} · Total {2}",
            Transfer.FormatBytes(plan.remainingDownloadSize),Transfer.FormatBytes(plan.cachedBytes),Transfer.FormatBytes(plan.downloadSize));
        Text("PredownloadRequiredSpace").Text=Transfer.FormatBytes(plan.requiredSpace);
        bool lowSpace=free.HasValue && free.Value<plan.requiredSpace;
        Text("PredownloadFreeSpace").Foreground=BrushOf(lowSpace?"#FF7B73":"#B4B8C0");
        if(lowSpace){
            Show("PredownloadDialogErrorRow",true);
            Text("PredownloadDialogErrorText").Text=PredownloadStore.ErrorMessage("space")+
                L.F(" · 还需 {0}"," · 不足 {0}"," · Short by {0}",Transfer.FormatBytes(plan.requiredSpace-free.Value));
        }
        Btn("PredownloadStartBtn").IsEnabled=!lowSpace;
    }
    async void FetchPredownloadPlanAsync(Game g){
        if(g==null || g.Current==null || g.Current.preload==null || check)return;
        var target=g.Current.preload;
        string folder=g.Folder;
        g.Predownload.Plan=null;
        if(predownloadPlanCts!=null){try{predownloadPlanCts.Cancel();}catch{}predownloadPlanCts.Dispose();}
        predownloadPlanCts=new CancellationTokenSource();
        var ct=predownloadPlanCts.Token;
        var runtime=g.Predownload;
        Text("PredownloadRequiredSpace").Text=L.T("准备中…","準備中…","Preparing…");
        Show("PredownloadDialogErrorRow",false);
        Btn("PredownloadStartBtn").IsEnabled=false;
        runtime.DialogPlans++;
        try{
            if(runtime.RestorePlan!=null)runtime.RestorePlan.Cancel();
            while(!ct.IsCancellationRequested && (runtime.PlanCalculating || runtime.DialogPlans>1))await Task.Delay(100);
            if(ct.IsCancellationRequested || closing)return;
            if(g.LauncherRunning()){ApplyPredownloadPlanUi(g,null,"locked");return;}
            if(!g.HasOfficialLauncher || !await EnsureRuntimeAsync(g,true) || ct.IsCancellationRequested){
                if(!ct.IsCancellationRequested)ApplyPredownloadPlanUi(g,null,"provider");
                return;
            }
            if(!Store.IsProviderUpToDate(g)){
                bool ok=await Store.PrepareProviderAsync(g,true);
                if(ct.IsCancellationRequested)return;
                if(!ok || !Store.IsProviderUpToDate(g)){
                    ApplyPredownloadPlanUi(g,null,"provider");
                    return;
                }
            }
            if(!SamePredownload(g,folder,target.version,target.basis)){ApplyPredownloadPlanUi(g,null,"unavailable");return;}
            var plan=await Store.PlanPredownloadAsync(g,target,ct);
            if(ct.IsCancellationRequested)return;
            if(!SamePredownload(g,folder,target.version,target.basis)){ApplyPredownloadPlanUi(g,null,"unavailable");return;}
            g.Predownload.PlanFolder=folder;
            g.Predownload.Plan=plan;
            if(runtime==g.Predownload && runtime.ApplyReadyPlan(plan,target,folder,PredownloadStore.GetRecord(g.id))){
                SavePredownload();
                UpdatePredownloadUi();
            }
            ApplyPredownloadPlanUi(g,plan,plan!=null?plan.reason:"receipt");
        }catch(Exception){
            if(!ct.IsCancellationRequested)ApplyPredownloadPlanUi(g,null,"files");
        }finally{runtime.DialogPlans--;CloseAfterMaintenance();}
    }
    void ClosePredownloadDialog(){
        if(predownloadPlanCts!=null){try{predownloadPlanCts.Cancel();}catch{}predownloadPlanCts.Dispose();predownloadPlanCts=null;}
        predownloadDialogGame=null;
        if(Get<Grid>("PredownloadDialog").Visibility==Visibility.Visible)Show("PredownloadDialog",false);
        UpdateDownloadCard();
    }
    async void StartPredownloadAsync(Game g,PredownloadPlan approved=null){
        if(g==null || g.Current==null || g.Current.preload==null || check || closing || g.Installing || g.Uninstalling || g.Predownload.Active)return;
        if(g.MaintenanceBusy || g.Pending || g.Predownload.Preparing || g.PreparingInstall || g.LingeringInstall)return;
        if(g.LauncherRunning()){Warn(Store.InstallError("locked"));return;}
        string folder=g.Folder;
        var target=g.Current.preload;
        var rec=PredownloadStore.GetRecord(g.id);
        if(approved==null && String.Equals(folder,rec.gameFolder,StringComparison.OrdinalIgnoreCase))approved=rec.approved;
        if(approved==null || String.IsNullOrEmpty(approved.manifestHash) ||
           !PredownloadStore.IsSameTarget(target,approved.version,approved.basis)){
            OpenPredownloadDialogAsync(g);
            return;
        }
        g.Predownload.Preparing=true;
        bool resultReceived=false;
        try{
            if(!g.HasOfficialLauncher || !await EnsureRuntimeAsync(g,true))return;
            if(!Store.IsProviderUpToDate(g)){
                if(!await Store.PrepareProviderAsync(g,true) || !Store.IsProviderUpToDate(g)){
                    g.Predownload.Status="failed";
                    g.Predownload.ErrorReason="provider";
                    if(active==g)UpdatePredownloadUi();
                    return;
                }
            }
            if(closing || !Store.Config.online || g.LauncherRunning() || g.HasActiveWriter || g.PreparingInstall || g.Uninstalling || !SamePredownload(g,folder,target.version,target.basis))return;
            string lastPreState=null;
            DateTime lastPreUiUtc=DateTime.MinValue;
            var result=await Store.RunPredownloadAsync(g,target,approved,PredownloadStore.EffectiveSpeedLimitKb,()=>{
                string updateRun=g.Predownload.RunId;
                window.Dispatcher.InvokeAsync(()=>{
                    if(active!=g || closing || windowMinimized || updateRun!=g.Predownload.RunId || g.Predownload.Transfer==null)return;
                    string cur=g.Predownload.Transfer!=null?g.Predownload.Transfer.state:g.Predownload.Status;
                    if(cur==lastPreState && (!windowActive || (!predownloadBtnHovered && !predownloadCardHovered)) &&
                       (DateTime.UtcNow-lastPreUiUtc).TotalMilliseconds<1000.0)return;
                    lastPreState=cur;
                    lastPreUiUtc=DateTime.UtcNow;
                    UpdatePredownloadUi();
                });
            },()=>{
                window.Dispatcher.InvokeAsync(()=>{
                    if(active==g && !closing)UpdatePredownloadUi();
                    if(closing && !games.Any(item=>item.HasActiveWriter))window.Close();
                });
            },()=>{
                rec.MarkStarted(target.version);
                rec.approved=approved;
                rec.paused=false;
                rec.completionDismissed=false;
                rec.gameFolder=folder;
                SavePredownload();
            });
            if(!SamePredownload(g,folder,target.version,target.basis))return;
            resultReceived=true;
            if(result.state=="done"){
                g.Predownload.Status="completed";
                g.Predownload.ActiveVersion=target.version;
                g.Predownload.ActiveBasis=target.basis;
                rec.approved=null;
                rec.completedVersion=target.version;
                rec.completedBasis=target.basis;
                rec.completionDismissed=false;
                rec.completionNotified=false;
                rec.paused=false;
                SavePredownload();
                if(active==g && !closing)UpdatePredownloadUi();
            }else if(result.state=="paused"){
                g.Predownload.Status="paused";
                rec.paused=true;
                rec.pausedVersion=target.version;
                rec.pausedBasis=target.basis;
                rec.lastReceived=g.Predownload.LastReceived;
                rec.lastTotal=g.Predownload.LastTotal;
                SavePredownload();
            }else{
                g.Predownload.Status="failed";
                g.Predownload.ErrorReason=result.reason??"files";
                g.Predownload.Shortfall=result.shortfall??0;
                if(result.reason=="plan_changed"){
                    rec.approved=null;
                    if(active==g && !closing && windowActive && !g.Running() && predownloadDialogGame==null)
                        OpenPredownloadDialogAsync(g);
                }
                rec.paused=false;
                SavePredownload();
            }
        }catch(Exception ex){
            if(resultReceived){
                DownloadDiagnostics.Write("predownload",g.id,"","warn","notification_failed",ex.Message);
                return;
            }
            g.Predownload.Status="failed";
            g.Predownload.ErrorReason="files";
        }finally{
            g.Predownload.Preparing=false;
            g.Schedule.Pending=true;
            if(active==g && !closing){UpdatePredownloadUi();PollVersions(false);}
            if(closing && !games.Any(item=>item.HasActiveWriter))window.Close();
        }
    }
    void TogglePredownload(Game g){
        if(g==null || closing)return;
        if(g.Predownload.Transfer!=null){
            g.Predownload.Transfer.Pause();
            if(g.Predownload.Transfer.state=="pausing")
                g.Predownload.Status="pausing";
            else
                Warn(L.T("暂时无法暂停预下载，请稍后再试。","事前ダウンロードを一時停止できませんでした。しばらくしてから再試行してください。","Unable to pause pre-download right now. Please try again shortly."));
            UpdatePredownloadUi();
        }else if(g.Predownload.Active){
            return;
        }else if(g.Predownload.Status=="paused" || g.Predownload.Status=="failed"){
            StartPredownloadAsync(g);
        }
    }
    void RetryPredownload(Game g){
        if(g==null || closing)return;
        StartPredownloadAsync(g);
    }
    async void ReviewCaches(Game g){
        if(check || closing || g==null)return;
        string folder=g.Folder;
        if(g.Busy || RefreshBlocked(g) || g.Pending || g.Running() || g.LauncherRunning()){
            Warn(Store.InstallError("locked"));return;
        }
        g.Sweeping=true;
        Btn("ReviewCaches").IsEnabled=false;
        try{
            var choices=await Task.Run(()=>PredownloadStore.ReviewCaches(folder,g.id));
            if(closing || active!=g || folder!=g.Folder)return;
            if(choices.Count==0){Warn(L.T("没有可确认的缓存。","削除可能なキャッシュはありません。","No verified cache files."));return;}
            foreach(var choice in choices){
                if(closing || active!=g || folder!=g.Folder)return;
                string leaf=PredownloadStore.CacheDirName(choice.Version,choice.Basis);
                bool ok=await ShowAppDialogAsync(g.DisplayName+" · "+choice.Version,
                    Path.Combine(folder,PredownloadStore.DirectoryName,leaf)+"\n"+
                    L.F("删除约 {0} 已确认缓存？之后可能需要重新下载。","確認済みの約 {0} を削除しますか？再ダウンロードが必要になる場合があります。",
                        "Delete {0} of verified cache? You may need to download it again.",Transfer.FormatBytes(choice.Bytes)),
                    L.T("删除","削除","Delete"),L.T("跳过","スキップ","Skip"),true);
                if(!ok || closing || active!=g || folder!=g.Folder)continue;
                var removed=new CleanupResult();
                bool clean=await Task.Run(()=>{
                    using(var lease=Store.AcquireDirectoryLock(folder)){
                        var size=new CleanupResult();
                        return lease!=null && g.Inspect(folder)!=null && !g.LauncherRunning() && !g.Running() && !g.Pending &&
                            PredownloadStore.DeleteCacheVersionSafe(folder,choice.Version,choice.Basis,g.id,size,true) &&
                            size.Bytes==choice.Bytes &&
                            PredownloadStore.DeleteCacheVersionSafe(folder,choice.Version,choice.Basis,g.id,removed);
                    }
                });
                if(clean || removed.Bytes>0)ForgetCache(g,folder,choice.Version,choice.Basis);
                if(!clean && !closing)await ShowAppDialogAsync(g.DisplayName,
                    L.T("已保留变化、占用或归属不明的文件。","変更中、使用中または所有元不明のファイルは保持しました。","Changed, busy or unknown files were kept."));
            }
        }catch(Exception){if(!closing)Warn(Store.InstallError("files"));}
        finally{Btn("ReviewCaches").IsEnabled=true;g.Sweeping=false;ArmVersionTimer();CloseAfterMaintenance();}
    }
    void ForgetCache(Game g,string folder,string version,string basis){
        var rec=PredownloadStore.GetRecord(g.id);
        if(!String.Equals(rec.gameFolder,folder,StringComparison.OrdinalIgnoreCase))return;
        if(rec.completedVersion==version && rec.completedBasis==basis){
            rec.completedVersion=rec.completedBasis=null;rec.completionNotified=rec.completionDismissed=false;
        }
        if(rec.pausedVersion==version && rec.pausedBasis==basis){rec.paused=false;rec.lastReceived=rec.lastTotal=0;}
        if(rec.approved!=null && rec.approved.version==version && rec.approved.basis==basis)rec.approved=null;
        if(g.Predownload.ActiveVersion==version && g.Predownload.ActiveBasis==basis && !g.HasActiveWriter){
            rec.UnmarkStarted(version);
            g.Predownload=new PredownloadRuntime();
        }
        SavePredownload();
        if(active==g && !closing)UpdatePredownloadUi();
    }
    async void CancelPredownloadAsync(Game g){
        if(g==null || g.Current==null || g.Current.preload==null || closing)return;
        string boundFolder=g.Folder;
        var boundTarget=g.Current.preload;
        string runId=g.Predownload.RunId;
        Func<bool> stillCurrent=()=>!closing && g.Predownload.RunId==runId &&
            SamePredownload(g,boundFolder,boundTarget.version,boundTarget.basis);
        var size=new CleanupResult();
        await Task.Run(()=>PredownloadStore.DeleteCacheVersionSafe(boundFolder,boundTarget.version,boundTarget.basis,g.id,size,true));
        if(!stillCurrent())return;
        bool ok=await ShowAppDialogAsync(
            L.T("取消预下载","事前ダウンロードをキャンセル","Cancel Pre-download"),
            L.F("删除 {0} 的已确认缓存（约 {1}）？之后可能需要重新下载。",
                "{0} の確認済みキャッシュ（約 {1}）を削除しますか？再ダウンロードが必要になる場合があります。",
                "Delete verified cache for {0} (about {1})? A new download may be needed.",boundTarget.version,Transfer.FormatBytes(size.Bytes)),
            L.T("确认取消","キャンセルする","Cancel Pre-download"),
            L.Cancel,true);
        if(!ok || !stillCurrent())return;
        bool sameActive=PredownloadStore.IsSameTarget(boundTarget,g.Predownload.ActiveVersion,g.Predownload.ActiveBasis);
        if(sameActive && g.Predownload.Active && !await Store.PausePredownloadAndWaitAsync(g)){
            Warn(L.T("正在等待预下载停止，请稍后再试。","事前ダウンロードの停止を待っています。しばらくしてから再試行してください。","Still waiting for predownload to stop. Please try again shortly."));
            return;
        }
        if(!stillCurrent() || g.HasActiveWriter || g.Uninstalling || g.PreparingInstall || g.Sweeping)return;
        bool deleted;
        using(var dirLock=Store.AcquireDirectoryLock(boundFolder)){
            if(dirLock==null){
                Warn(L.T("目录正被其他任务占用，请稍后再试。","フォルダが他のタスクで使用中です。しばらくしてから再試行してください。","The folder is busy with another task. Please try again later."));
                return;
            }
            g.Sweeping=true;
            try{
                deleted=await Task.Run(()=>!g.LauncherRunning() &&
                    PredownloadStore.DeleteCacheVersionSafe(boundFolder,boundTarget.version,boundTarget.basis,g.id));
            }finally{g.Sweeping=false;ArmVersionTimer();CloseAfterMaintenance();}
        }
        if(!deleted){
            Warn(L.T("部分缓存被占用或归属不明，已保留。","使用中または所有元不明のファイルを保持しました。","Busy or unrecognized cache files were preserved."));
            return;
        }
        var rec=PredownloadStore.GetRecord(g.id);
        rec.approved=null;
        rec.UnmarkStarted(boundTarget.version);
        if(String.Equals(rec.completedVersion,boundTarget.version,StringComparison.Ordinal) &&
           String.Equals(rec.completedBasis??"",boundTarget.basis??"",StringComparison.Ordinal)){
            rec.completedVersion=null;
            rec.completedBasis=null;
            rec.completionDismissed=false;
        }
        if(PredownloadStore.IsSameTarget(boundTarget,g.Predownload.ActiveVersion,g.Predownload.ActiveBasis) && !g.Predownload.Active){
            rec.paused=false;
            rec.lastReceived=0;
            rec.lastTotal=0;
            g.Predownload.Status="idle";
            g.Predownload.ErrorReason=null;
            g.Predownload.ActiveVersion=null;
            g.Predownload.ActiveBasis=null;
            g.Predownload.LastReceived=0;
            g.Predownload.LastTotal=0;
        }
        if(!check)SavePredownload();
        if(active==g)UpdatePredownloadUi();
    }
    void DismissPredownloadComplete(Game g){
        if(g==null)return;
        var rec=PredownloadStore.GetRecord(g.id);
        rec.completionDismissed=true;
        if(!check)SavePredownload();
        if(active==g)UpdatePredownloadUi();
    }
    async void WatchLauncherUninstallAsync(Game g,Process proc){
        try{
            for(int i=0;i<150;i++){
                await Task.Delay(1200);
                if(closing)return;
                if(!g.HasOfficialLauncher){
                    for(int w=0;w<16 && !closing && proc!=null;w++){
                        try{if(proc.HasExited)break;}catch{break;}
                        await Task.Delay(300);
                    }
                    if(closing)return;
                    if(g.HasActiveWriter || g.PreparingInstall || g.Predownload.Preparing || g.Busy)return;
                    Store.CleanupProvider(g);
                    await Task.Run(()=>Store.TryDeleteEmptyLauncherFolder(g.LauncherFolder));
                    g.LauncherLatest=null;
                    g.LauncherStatus=L.T("未安装","未インストール","Not Installed");
                    g.Status=L.T("已卸载官方启动器","公式ランチャーをアンインストールしました","Official launcher uninstalled");
                    if(active==g && !closing)Paint();
                    return;
                }
            }
        }finally{
            if(proc!=null){try{proc.Dispose();}catch{}}
        }
    }
    ContextMenu OptionsMenu(){
        var menu=new ContextMenu{
            PlacementTarget=Btn("Options"),
            Placement=System.Windows.Controls.Primitives.PlacementMode.Top,
            HorizontalOffset=-12,
            VerticalOffset=4,
            FontFamily=L.UiFont,
            Language=L.UiLanguage,
            Style=(Style)window.FindResource("LauncherContextMenu")
        };
        var itemStyle=(Style)window.FindResource("LauncherMenuItem");
        var sepStyle=(Style)window.FindResource("LauncherMenuSeparator");
        var iconFont=new FontFamily("Segoe MDL2 Assets");
        var iconBrush=BrushOf("#B8BCC6");
        Action<string,string,string,Action> add=(glyph,title,shortcut,action)=>{
            var icon=new TextBlock{
                Text=glyph,FontFamily=iconFont,FontSize=14,Foreground=iconBrush,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center
            };
            var item=new MenuItem{Header=title,Icon=icon,InputGestureText=shortcut??"",Style=itemStyle};
            item.Click+=(s,e)=>action();
            menu.Items.Add(item);
        };
        add("\uF12B",L.T("选择游戏目录","ゲームフォルダを選択","Select Game Folder"),null,Locate);
        add("\uED25",L.T("打开游戏目录","ゲームフォルダを開く","Open Game Folder"),null,()=>{if(Directory.Exists(active.Folder))Process.Start("explorer.exe","\""+active.Folder+"\"");else Locate();});
        add("\uE774",L.T("游戏官网","公式サイト","Official Website"),null,()=>Store.Open(active.site));
        if(IsOcrGachaGame(active.accountKey))add("\uE81C",L.GachaTitle,null,OpenStellaGachaDirect);
        menu.Items.Add(new Separator{Style=sepStyle});
        add(window.WindowState==WindowState.Maximized?"\uE923":"\uE922",L.T("最大化或还原","最大化 / 元に戻す","Maximize / Restore"),null,Maximize);
        add("\uE740",L.T("沉浸模式","没入モード","Immersive Mode"),"F11",ToggleImmersive);
        return menu;
    }
    void Options(){OptionsMenu().IsOpen=true;}
    void Snapshot(string file,int width,int height) {
        var grid=Get<Grid>("Scene");
        grid.Measure(new Size(width,height));grid.Arrange(new Rect(0,0,width,height));grid.UpdateLayout();
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        image.Render(grid);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));
        using(var stream=File.Create(Path.Combine(Store.Profile,file)))enc.Save(stream);
    }
    void WaitForLogo(){
        var selector=Get<ListBox>("LogoMode");
        if(selector.SelectedIndex!=0)return;
        var frame=new DispatcherFrame();
        var elapsed=Stopwatch.StartNew();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};
        timer.Tick+=(s,e)=>{
            if(selector.ToolTip!=null || elapsed.Elapsed.TotalSeconds>30)frame.Continue=false;
        };
        timer.Start();
        try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
        if(selector.ToolTip==null)throw new TimeoutException("Logo detection timed out: "+active.id);
    }
    static void CheckStartArtwork(BitmapSource face,string path){
        var original=Store.Image(path);
        if(face.PixelWidth!=original.PixelWidth || face.PixelHeight!=original.PixelHeight || face.Format!=original.Format)
            throw new Exception("Start artwork format changed: "+path);
        int stride=(original.PixelWidth*original.Format.BitsPerPixel+7)/8;
        var expected=new byte[stride*original.PixelHeight];
        var actual=new byte[expected.Length];
        original.CopyPixels(expected,stride,0);
        face.CopyPixels(actual,stride,0);
        if(!actual.SequenceEqual(expected))throw new Exception("Start artwork recoloured: "+path);
    }
    void Check(){
        // Exercise the initial request made before the dispatcher loop starts.
        WaitForLogo();
        foreach(bool dark in new[]{false,true,false}){
            ApplyIcon(dark);
            if(window.Icon!=(dark?darkIcon:lightIcon) || ((ImageBrush)Get<Border>("Emblem").Background).ImageSource!=sidebarLogo)
                throw new Exception("Incorrect launcher icon");
        }
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(darkIcon));
        using(var stream=File.Create(Path.Combine(Store.Profile,"dark-icon.png")))enc.Save(stream);
        ApplyIcon(DarkSystem());
        var panel=Get<Grid>("Panel");
        SettingsOpen(true);
        Snapshot("settings.png",1392,758);
        SettingsOpen(false);
        foreach(string name in new[]{"Status","Updated","Version","Refresh"})
            if(!panel.IsAncestorOf(Get<FrameworkElement>(name)))throw new Exception("Expected in settings: "+name);
        foreach(var g in games){
            Select(g);
            WaitForLogo();
            var selector=Get<ListBox>("LogoMode");
            var overlay=Get<Border>("GameLogo");
            if(selector.SelectedIndex!=Logos.Mode(g))throw new Exception("Incorrect logo mode");
            var original=selector.SelectedIndex;
            var automatic=overlay.Visibility;
            selector.SelectedIndex=1;
            if(overlay.Visibility!=Visibility.Visible || overlay.Background==null)throw new Exception("Missing overlay: "+g.id);
            selector.SelectedIndex=2;
            if(overlay.Visibility!=Visibility.Collapsed)throw new Exception("Overlay not hidden: "+g.id);
            selector.SelectedIndex=original;
            WaitForLogo();
            if(overlay.Visibility!=automatic || (original==0 && Convert.ToString(selector.ToolTip).Contains(L.LogoUnavailableMarker)))
                throw new Exception("Logo detection failed: "+g.id);
            if(faces!=null)VerifyFonts(g);
            var installedInfo=g.Inspect(g.Folder);
            if(installedInfo!=null){
                var entry=g.StartInfo();
                if(!File.Exists(entry.FileName))throw new Exception("Missing game executable: "+g.id);
                if(!Text("Version").Text.Contains(installedInfo.version))
                    throw new Exception("Incorrect version for "+g.id);
            }else{
                if(Get<Border>("PlayMessage").Visibility!=Visibility.Visible)
                    throw new Exception("Uninstalled game missing styled action label: "+g.id);
            }
            if(groups.Count<1||g.Links().Count<3)throw new Exception("Missing game data: "+g.id);
            if(Get<Image>("PlayArt").Visibility!=Visibility.Visible || startArt==null || hoverArt==null)
                throw new Exception("Missing start artwork: "+g.id);
            var normal=ResolveStartArtwork(g,false);
            var hover=ResolveStartArtwork(g,true);
            CheckStartArtwork(startArt,normal);
            CheckStartArtwork(hoverArt,hover);
            if(!String.IsNullOrEmpty(g.Current.updated)&&!Text("Updated").Text.Contains(g.Current.updated))
                throw new Exception("Incorrect settings for "+g.id);
            for(int i=0;i<groups.Count;i++){
                ShowTab(i);
                for(int j=0;j<groups.Count;j++){
                    var t=(Button)Stack("Tabs").Children[j];
                    var border=(Border)t.Content;
                    if(border.BorderBrush!=(j==i?selectedBrush:Brushes.Transparent) ||
                       (j==i && (t.Foreground!=Brushes.White || ((TextBlock)border.Child).FontWeight.ToOpenTypeWeight()<700)))
                        throw new Exception("Tab highlight failed: "+g.id);
                }
                var button=(Button)Stack("Tabs").Children[i];
                if(((TextBlock)((Border)button.Content).Child).Text!=groups[i].typeLabel)
                    throw new Exception("Wrong news label: "+g.id);
            }
            for(int i=0;i<banners.Count;i++){
                ShowBanner(i);
                if(((ImageBrush)Btn("Banner").Background).Stretch!=Stretch.Uniform)
                    throw new Exception("Distorted banner: "+g.id);
            }
            ShowTab(0);ShowBanner(0);
            Snapshot(g.id+".png",1392,758);
            var cover=Get<Image>("Cover");
            var bitmap=(BitmapSource)cover.Source;
            if(bitmap.PixelWidth==1280 && bitmap.PixelHeight==734 &&
               (cover.ActualWidth!=1280 || cover.ActualHeight!=734))
                throw new Exception("Unexpected wallpaper size: "+g.id+" "+cover.RenderSize);
            Snapshot(g.id+"-compact.png",1000,620);
            if(Get<Viewbox>("TabFit").ActualWidth<=0)throw new Exception("Clipped tabs: "+g.id);
            Btn("Settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(panel.Visibility!=Visibility.Visible)throw new Exception("Cannot open settings");
            Btn("Done").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(panel.Visibility!=Visibility.Collapsed)throw new Exception("Cannot close settings");
            Console.WriteLine(g.id+" "+groups.Count+" tabs, "+banners.Count+" banners, "+g.Links().Count+" links");
        }
        Select(games[0]);
        WaitForLogo();
        ToggleImmersive();
        if(Btn("Login").Visibility!=Visibility.Collapsed || Btn("Pay").Visibility!=Visibility.Collapsed)
            throw new Exception("Account buttons in immersive mode");
        ToggleImmersive();
        if(Btn("Login").Visibility!=Visibility.Visible || Btn("Pay").Visibility!=Visibility.Visible)
            throw new Exception("Missing account buttons");
        var optMenu=OptionsMenu();
        optMenu.ApplyTemplate();
        optMenu.Measure(new Size(360,420));
        optMenu.Arrange(new Rect(optMenu.DesiredSize));
        optMenu.UpdateLayout();
        var option=(MenuItem)optMenu.Items[0];
        option.ApplyTemplate();
        if(optMenu.Template==null || optMenu.Template.FindName("MenuChrome",optMenu)==null ||
           option.Template==null || option.Template.FindName("Body",option)==null)
            throw new Exception("Missing game options style");
        var sep=optMenu.Items.OfType<Separator>().FirstOrDefault();
        if(sep!=null)sep.ApplyTemplate();
        if(sep==null || sep.Template==null || sep.Template.FindName("Line",sep)==null)
            throw new Exception("Missing game options separator style");
        int mw=Math.Max(1,(int)Math.Ceiling(optMenu.DesiredSize.Width));
        int mh=Math.Max(1,(int)Math.Ceiling(optMenu.DesiredSize.Height));
        var menuBmp=new RenderTargetBitmap(mw,mh,96,96,PixelFormats.Pbgra32);
        var menuVis=new DrawingVisual();
        using(var dc=menuVis.RenderOpen()){
            dc.DrawRectangle(BrushOf("#121215"),null,new Rect(0,0,mw,mh));
            dc.DrawRectangle(new VisualBrush(optMenu),null,new Rect(0,0,mw,mh));
        }
        menuBmp.Render(menuVis);
        var menuPng=new PngBitmapEncoder();
        menuPng.Frames.Add(BitmapFrame.Create(menuBmp));
        using(var mf=File.Create(Path.Combine(Store.Profile,"options-menu.png")))menuPng.Save(mf);
        active.Transfer=new Transfer{state="downloading",percent=26,received=56623104L,total=22655952486L,BytesPerSec=10485760.0};
        downloadPreview=true;
        PlayState();
        if(Get<Border>("DownloadCard").Visibility!=Visibility.Visible ||
           Text("DownloadPercent").Text!="26%" ||
           !Text("DownloadSize").Text.Contains("54 MB") ||
           !Text("DownloadSize").Text.Contains("21.1 GB") ||
           !Text("DownloadSpeed").Text.Contains("10 MB/s") ||
           Text("DownloadEta").Text=="--:--:--")
            throw new Exception("Download hover card verification failed");
        Snapshot("download-hover.png",1392,758);
        SyncDownloadTitleMarquee(true);
        if(marqueeRunning || Text("DownloadTitleClone").Visibility!=Visibility.Collapsed)
            throw new Exception("Short download title should not marquee");
        active.Transfer=new Transfer{state="downloading",IsLauncherInstaller=true,percent=41,received=74763468L,total=179935641L,BytesPerSec=15833497.6};
        PlayState();
        window.UpdateLayout();
        SyncDownloadTitleMarquee(true);
        if((L.IsJa || L.IsEn) && (!marqueeRunning || Text("DownloadTitleClone").Visibility!=Visibility.Visible))
            throw new Exception("Overflowing launcher download title did not activate marquee");
        if(marqueeRunning){
            window.UpdateLayout();
            var mTrack=Get<StackPanel>("DownloadTitleTrack");
            double mTitleW=Text("DownloadTitle").DesiredSize.Width;
            double mClipW=Get<Border>("DownloadTitleClip").ActualWidth;
            if(mTrack.ActualWidth<mTitleW*2.0+35.0)
                throw new Exception("DownloadTitleTrack pre-clipped: track="+mTrack.ActualWidth+" expected>="+(mTitleW*2.0+35.0));
            ((TranslateTransform)mTrack.RenderTransform).X=-Math.Max(0.0,mTitleW-mClipW+12.0);
        }
        Snapshot("download-hover-marquee.png",1392,758);
        active.Transfer=null;
        downloadPreview=false;
        PlayState();
        if(Get<Border>("DownloadCard").Visibility!=Visibility.Collapsed || marqueeRunning)
            throw new Exception("Download hover card did not hide cleanly");
        var sheetVis=new DrawingVisual();
        int sheetW=280*4+20,sheetH=games.Length*100+20;
        using(var dc=sheetVis.RenderOpen()){
            dc.DrawRectangle(BrushOf("#1A1A22"),null,new Rect(0,0,sheetW,sheetH));
            for(int r=0;r<games.Length;r++){
                Select(games[r]);
                WaitForLogo();
                var states=new[]{
                    Tuple.Create(true,"",false),
                    Tuple.Create(false,L.T("安装","インストール","Install"),false),
                    Tuple.Create(false,L.T("安装","インストール","Install"),true),
                    Tuple.Create(false,L.F("检查文件 {0}%","ファイル確認中 {0}%","Checking {0}%",67),false)
                };
                for(int c=0;c<states.Length;c++){
                    isPlayReady=states[c].Item1;
                    Text("PlayLabel").Text=states[c].Item2;
                    UpdatePlayFace(states[c].Item3);
                    var pbtn=Btn("Play");
                    pbtn.Measure(new Size(264,84));
                    pbtn.Arrange(new Rect(0,0,264,84));
                    pbtn.UpdateLayout();
                    var cellBmp=new RenderTargetBitmap(264,84,96,96,PixelFormats.Pbgra32);
                    cellBmp.Render(pbtn);
                    cellBmp.Freeze();
                    dc.DrawImage(cellBmp,new Rect(18+c*280,18+r*100,264,84));
                }
            }
        }
        var sheetBmp=new RenderTargetBitmap(sheetW,sheetH,96,96,PixelFormats.Pbgra32);
        sheetBmp.Render(sheetVis);
        var sheetPng=new PngBitmapEncoder();
        sheetPng.Frames.Add(BitmapFrame.Create(sheetBmp));
        using(var sf=File.Create(Path.Combine(Store.Profile,"action-buttons-check.png")))sheetPng.Save(sf);
        var azu=games.FirstOrDefault(g=>g.id=="AZUPRO_JP")??games[0];
        Select(azu);
        WaitForLogo();
        isPlayReady=false;
        Text("PlayLabel").Text=L.T("安装","インストール","Install");
        UpdatePlayFace(false);
        if(Get<Image>("PlayArt").Visibility!=Visibility.Visible || Get<Border>("PlayMessage").Visibility!=Visibility.Visible)
            throw new Exception("Styled install action button did not show art and text");
        Snapshot("install-button-azupro.png",1392,758);
        ShowInstallDialogAsync(azu);
        if(Get<Grid>("InstallDialog").Visibility!=Visibility.Visible ||
           !Get<TextBox>("InstallPathInput").Text.EndsWith(azu.id,StringComparison.OrdinalIgnoreCase))
            throw new Exception("InstallDialog self-test failed");
        Text("InstallRequiredSpace").Text=L.F("所需存储空间：{0}","必要なストレージ容量：{0}","Required space: {0}","78.3 GB");
        Text("InstallFreeSpace").Text=L.F("可用空间：{0}","空き容量：{0}","Available: {0}","178.4 GB");
        Snapshot("install-dialog.png",1392,758);
        var instCard=Get<Border>("InstallDialogCard");
        var freeText=Text("InstallFreeSpace");
        var locateExisting=Btn("InstallLocateExisting");
        var freeRect=freeText.TransformToAncestor(instCard).TransformBounds(new Rect(freeText.RenderSize));
        var locateExistingRect=locateExisting.TransformToAncestor(instCard).TransformBounds(new Rect(locateExisting.RenderSize));
        freeText.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        if(freeRect.Width+0.5<freeText.DesiredSize.Width)
            throw new Exception("InstallFreeSpace clipped: actual="+freeRect.Width+" desired="+freeText.DesiredSize.Width);
        if(freeRect.Right+8>locateExistingRect.Left)
            throw new Exception("InstallFreeSpace and InstallLocateExisting overlap: gap="+(locateExistingRect.Left-freeRect.Right));
        CloseInstallDialog(false);
        PlayState();
        Select(games[0]);
        WaitForLogo();
        CheckAccount();
        SettingsOpen(true);
        var scroll=Get<ScrollViewer>("SettingsScroll");
        var card=Get<Border>("SettingsCard");
        var size=card.RenderSize;
        Snapshot("settings-compact.png",1000,620);
        if(card.RenderSize!=size || size.Width>=1000 || size.Height>=620)
            throw new Exception("Settings dialog must stay compact when resizing");
        scroll.ScrollToBottom();
        Btn("UpdateLauncher").Visibility=Visibility.Visible;
        Btn("UpdateLauncher").Content=L.T("下载启动器","ランチャー取得","Get Launcher");
        Snapshot("settings-game.png",1000,620);
        var ulRect=Btn("UpdateLauncher").TransformToAncestor(card).TransformBounds(new Rect(Btn("UpdateLauncher").RenderSize));
        var locRect=Btn("Locate").TransformToAncestor(card).TransformBounds(new Rect(Btn("Locate").RenderSize));
        if(ulRect.Bottom+6>locRect.Top)
            throw new Exception("UpdateLauncher and Locate buttons are too close: gap="+(locRect.Top-ulRect.Bottom));
        var manageGroup=Get<GroupBox>("GameManageGroup");
        var ugBtn=Btn("UninstallGame");
        var ulaBtn=Btn("UninstallLauncher");
        if(!manageGroup.IsAncestorOf(ugBtn) || !manageGroup.IsAncestorOf(ulaBtn))
            throw new Exception("Expected uninstall buttons inside GameManageGroup");
        var ugRect=ugBtn.TransformToAncestor(card).TransformBounds(new Rect(ugBtn.RenderSize));
        var ulaRect=ulaBtn.TransformToAncestor(card).TransformBounds(new Rect(ulaBtn.RenderSize));
        if(ugRect.Right+6>ulaRect.Left)
            throw new Exception("UninstallGame and UninstallLauncher buttons overlap: gap="+(ulaRect.Left-ugRect.Right));
        if(locRect.Bottom+6>ugRect.Top)
            throw new Exception("Locate and UninstallGame buttons are too close: gap="+(ugRect.Top-locRect.Bottom));
        if(ulaRect.Right>card.RenderSize.Width)
            throw new Exception("UninstallLauncher button clipped past SettingsCard: right="+ulaRect.Right);
        Status();
        if(scroll.VerticalOffset<=0)throw new Exception("Settings did not scroll");
        Get<RadioButton>("AboutTab").IsChecked=true;
        Snapshot("settings-about.png",1154,645);
        var aboutBox=Get<GroupBox>("AboutPage");
        if(Text("AppVersion").Text!=SelfUpdater.CurrentVersionString)
            throw new Exception("Unexpected AppVersion text: "+Text("AppVersion").Text);
        if(!aboutBox.IsAncestorOf(Btn("CheckAppUpdate")) || !aboutBox.IsAncestorOf(Text("AppUpdateState")))
            throw new Exception("Expected update controls in AboutPage");
        if(scroll.Visibility!=Visibility.Collapsed || Get<GroupBox>("AboutPage").Visibility!=Visibility.Visible)
            throw new Exception("Cannot switch settings page");
        SettingsOpen(false);
        var sampleRelease=new LauncherRelease{
            version="1.3.0",
            tag="v1.3.0",
            name="Yostar Launcher v1.3.0",
            htmlUrl=SelfUpdater.ReleasesPageUrl,
            notes=SelfUpdater.FormatReleaseNotes(L.T(
                "### 本次更新\n- 新增启动器自动更新提示弹窗与 Release Notes 预览\n- 支持下载进度显示、SHA-256 安全校验与自动重启应用更新\n- 优化无感下线规则同步，保留现有玩家配置与登录会话",
                "### 更新内容\n- ランチャーの自動更新ダイアログとリリースノート表示に対応\n- ダウンロード進捗・SHA-256 検証・自動再起動を実装\n- ゲーム終了設定のバックグラウンド同期を最適化",
                "### What's New\n- Added proactive launcher auto-update modal with Release Notes\n- Verified archive downloads with SHA-256 and safe self-replacement\n- Preserves user settings, cache, and provider runtimes across updates"))
        };
        OpenUpdateDialog(sampleRelease);
        if(Get<Grid>("UpdateDialog").Visibility!=Visibility.Visible ||
           Text("UpdateVersionBadge").Text!=SelfUpdater.CurrentVersionString+"  →  1.3.0" ||
           String.IsNullOrWhiteSpace(Text("UpdateNotesText").Text))
            throw new Exception("UpdateDialog self-test failed");
        Snapshot("update-dialog.png",1392,758);
        CloseUpdateDialog();
        pendingAppUpdate=null;
        if(Get<Grid>("UpdateDialog").Visibility!=Visibility.Collapsed)
            throw new Exception("UpdateDialog failed to close");
        SettingsOpen(true);
        Snapshot("settings-reference.png",1154,645);
        var preview=new RenderTargetBitmap(1155,648,144,144,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
            dc.DrawRectangle(new VisualBrush(card),null,new Rect(size));
        preview.Render(drawing);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(preview));
        using(var file=File.Create(Path.Combine(Store.Profile,"settings-150.png")))png.Save(file);
        if(scroll.Visibility!=Visibility.Visible || scroll.VerticalOffset!=0)
            throw new Exception("Cannot return to launcher settings");
        // Predownload UI & dialog self-test (AZUPRO_JP circular button + hover card)
        var savedGame=active;
        var azuGame=games.FirstOrDefault(g=>g.id=="AZUPRO_JP");
        if(azuGame!=null){Select(azuGame);WaitForLogo();}
        var savedPreload=active.Current.preload;
        var savedLowest=active.Current.game.game_lowest_version;
        var savedLatest=active.Current.game.game_latest_version;
        var savedStatus=active.Predownload.Status;
        var savedVer=active.Predownload.ActiveVersion;
        var savedBasis=active.Predownload.ActiveBasis;
        var savedRec=PredownloadStore.GetRecord(active.id);
        bool savedLimitEnabled=PredownloadStore.Config.speedLimitEnabled;
        int savedLimitKb=PredownloadStore.Config.speedLimitKb;
        try{
            SettingsOpen(false);
            predownloadPreviewLocalVersion="1.0.2";
            active.Current.game.game_lowest_version="1.0.0";
            active.Current.game.game_latest_version=predownloadPreviewLocalVersion;
            active.Current.preload=new PreloadData{
                version="1.1.0",basis="prod/AZUPRO_JP/1.1.0",size=2L*1024*1024*1024,
                description_url="https://azurpromilia.jp/news/1"
            };
            active.Predownload.Status="idle";
            predownloadHoverPreview=false;
            UpdatePredownloadUi();
            window.UpdateLayout();
            var pdHost=Get<Grid>("PredownloadBtnHost");
            var pdBtn=Btn("PredownloadBtn");
            if(pdHost.Visibility!=Visibility.Visible || pdBtn.Visibility!=Visibility.Visible)
                throw new Exception("PredownloadBtn did not become visible");
            string pdTip=Convert.ToString(pdBtn.ToolTip)??"";
            if(!pdTip.Contains("1.1.0") || pdTip.Contains("v1.1.0"))
                throw new Exception("PredownloadBtn tooltip invalid: "+pdTip);
            var stageEl=Get<Grid>("Stage");
            Rect pdRect=pdHost.TransformToAncestor(stageEl).TransformBounds(new Rect(pdHost.RenderSize));
            Rect playRect=Btn("Play").TransformToAncestor(stageEl).TransformBounds(new Rect(Btn("Play").RenderSize));
            Rect newsRect=Get<Grid>("NewsCard").TransformToAncestor(stageEl).TransformBounds(new Rect(Get<Grid>("NewsCard").RenderSize));
            if(pdRect.IntersectsWith(playRect) || pdRect.IntersectsWith(newsRect) || pdRect.Right>playRect.Left+2)
                throw new Exception("PredownloadBtn placement invalid: pd="+pdRect+" play="+playRect+" news="+newsRect);
            Snapshot("predownload-entry.png",1392,758);

            active.Predownload.Status="downloading";
            active.Predownload.Transfer=new Transfer{state="downloading",percent=42,received=450L*1024*1024,total=1073L*1024*1024,BytesPerSec=12.5*1024*1024};
            predownloadHoverPreview=true;
            UpdatePredownloadUi();
            window.UpdateLayout();
            var pdCard=Get<Border>("PredownloadHoverCard");
            string cardTitle=Text("PredownloadCardTitle").Text;
            if(Get<DrawingPath>("PredownloadArc").Data==null || pdCard.Visibility!=Visibility.Visible || Get<Border>("PredownloadFill").Width<=0 || !cardTitle.Contains("1.1.0") || cardTitle.Contains("v1.1.0"))
                throw new Exception("PredownloadHoverCard self-test failed: title="+cardTitle);
            if(Get<Canvas>("PredownloadIconPause").Visibility!=Visibility.Visible)
                throw new Exception("PredownloadBtn hover must display pause icon while downloading");
            if(!Btn("Play").IsEnabled)
                throw new Exception("Play button must stay enabled during pre-download");
            Snapshot("predownload-progress.png",1392,758);
            Rect pdRectNow=pdHost.TransformToAncestor(stageEl).TransformBounds(new Rect(pdHost.RenderSize));
            Rect playRectNow=Btn("Play").TransformToAncestor(stageEl).TransformBounds(new Rect(Btn("Play").RenderSize));
            Rect pdCardRect=pdCard.TransformToAncestor(stageEl).TransformBounds(new Rect(pdCard.RenderSize));
            double pdCenterX=(pdRectNow.Left+pdRectNow.Right)/2.0;
            double pdCardCenterX=(pdCardRect.Left+pdCardRect.Right)/2.0;
            if(Math.Abs(pdCardCenterX-pdCenterX)>4.0 || pdCardRect.Bottom>playRectNow.Top+1.0)
                throw new Exception("PredownloadHoverCard placement invalid: card="+pdCardRect+" pd="+pdRectNow+" play="+playRectNow);

            predownloadHoverPreview=false;
            active.Predownload.Transfer=null;
            active.Predownload.Status="completed";
            active.Predownload.ActiveVersion="1.1.0";
            active.Predownload.ActiveBasis="prod/AZUPRO_JP/1.1.0";
            savedRec.completedVersion="1.1.0";
            savedRec.completedBasis="prod/AZUPRO_JP/1.1.0";
            savedRec.completionDismissed=false;
            UpdatePredownloadUi();
            window.UpdateLayout();
            string compTip=Convert.ToString(pdBtn.ToolTip)??"";
            if(Get<DrawingPath>("PredownloadIconCheck").Visibility!=Visibility.Visible || !compTip.Contains("1.1.0") || compTip.Contains("v1.1.0"))
                throw new Exception("Predownload completed button self-test failed");
            Snapshot("predownload-complete.png",1392,758);

            active.Predownload.Status="failed";
            active.Predownload.ErrorReason="network";
            UpdatePredownloadUi();
            if(Get<Grid>("PredownloadIconGlyphHost").Visibility!=Visibility.Visible || Text("PredownloadBtnGlyph").Text!="\uE7BA")
                throw new Exception("Predownload failed button self-test failed");

            OpenPredownloadDialogAsync(active);
            ApplyPredownloadPlanUi(active,new PredownloadPlan{state="plan",version="1.1.0",basis="prod/AZUPRO_JP/1.1.0",downloadSize=2L*1024*1024*1024,requiredSpace=1536L*1024*1024},null);
            window.UpdateLayout();
            if(Get<Grid>("PredownloadDialog").Visibility!=Visibility.Visible || Text("PredownloadDialogVersion").Text!="1.1.0" || Btn("PredownloadWhatIs").Visibility!=Visibility.Visible)
                throw new Exception("PredownloadDialog self-test failed");
            Snapshot("predownload-dialog.png",1392,758);
            ClosePredownloadDialog();
            if(Get<Grid>("PredownloadDialog").Visibility!=Visibility.Collapsed)
                throw new Exception("PredownloadDialog failed to close");

            Get<RadioButton>("PredownloadLimited").IsChecked=true;
            Get<TextBox>("PredownloadLimitInput").Text="2048";
            if(!PredownloadStore.Config.speedLimitEnabled || PredownloadStore.Config.speedLimitKb!=2048)
                throw new Exception("Predownload speed limit settings binding failed");
        }finally{
            predownloadHoverPreview=false;
            predownloadPreviewLocalVersion=null;
            active.Current.preload=savedPreload;
            active.Current.game.game_lowest_version=savedLowest;
            active.Current.game.game_latest_version=savedLatest;
            active.Predownload.Transfer=null;
            active.Predownload.Status=savedStatus;
            active.Predownload.ActiveVersion=savedVer;
            active.Predownload.ActiveBasis=savedBasis;
            savedRec.completedVersion=null;
            savedRec.completedBasis=null;
            savedRec.completionDismissed=false;
            PredownloadStore.Config.speedLimitEnabled=savedLimitEnabled;
            PredownloadStore.Config.speedLimitKb=savedLimitKb;
            SyncPredownloadLimitControls();
            if(savedGame!=null && active!=savedGame){Select(savedGame);WaitForLogo();}
            UpdatePredownloadUi();
        }
        window.Close();
    }
    [STAThread]
    static int Main(string[] args){
        L.ApplyArgs(args);
        OperatorUpdate.EnsureTls();
        bool testing=args.Contains("--self-test");
        if(testing){
            string basePreview=Assembly.GetExecutingAssembly().GetManifestResourceInfo("map.json")==null?
                Path.Combine(Store.Root,"work","preview"):Path.Combine(Store.Root,"work","font-trial","preview");
            Store.Profile=L.ExplicitOverride?Path.Combine(Path.GetDirectoryName(basePreview),Path.GetFileName(basePreview)+"-"+L.Code):basePreview;
        }
        AppDomain.CurrentDomain.UnhandledException+=(s,e)=>{
            try{File.AppendAllText(Path.Combine(Store.Root,"work","font-trial","crash.log"),DateTime.Now+" "+e.ExceptionObject+Environment.NewLine);}catch{}
        };
        try{
            bool owner;
            using(var mutex=new Mutex(true,testing?"YostarPersonalLauncherCheck":"YostarPersonalLauncher",out owner)){
                if(!owner){ShowStandaloneDialog(L.AppName,L.T("请先退出正在运行的 Yostar Launcher。","実行中の Yostar Launcher を先に終了してください。","Please close the running Yostar Launcher instance first."));return 0;}
                var app=new Application();
                Desktop desktop=null;
                app.DispatcherUnhandledException+=(s,e)=>{if(!testing){if(desktop!=null)desktop.Warn(e.Exception.Message);else ShowStandaloneDialog(L.AppName,e.Exception.Message);e.Handled=true;}};
                desktop=new Desktop(testing);
                if(testing)desktop.Check();
                else app.Run(desktop.window);
            }
            return 0;
        }catch(Exception e){
            if(testing)File.WriteAllText(Path.Combine(Store.Profile,"error.txt"),e.ToString());
            else ShowStandaloneDialog(L.AppName,e.Message);
            return 1;
        }
    }
 }
}
