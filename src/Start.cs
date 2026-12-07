using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using DrawingPath=System.Windows.Shapes.Path;

[assembly:AssemblyTitle("悠星启动器")]
[assembly:AssemblyProduct("悠星启动器 · 个人版")]
[assembly:AssemblyVersion("1.2.3.0")]

namespace YostarDesktop {
 internal sealed partial class Desktop {
    readonly Window window;
    readonly Game[] games;
    readonly Dictionary<string,string> icons;
    readonly Dictionary<string,DateTime> started=new Dictionary<string,DateTime>();
    readonly DispatcherTimer slide=new DispatcherTimer(), running=new DispatcherTimer();
    readonly bool check;
    readonly Brush cyan=BrushOf("#73DFFF");
    readonly FontFamily japanese=new FontFamily("Noto Sans JP, Meiryo, Yu Gothic Medium, Yu Gothic");
    readonly XmlLanguage japan=XmlLanguage.GetLanguage("ja-JP");
    BitmapSource startArt,hoverArt;
    Game active;
    List<Group> groups;
    List<Banner> banners;
    int tab, page;
    bool immersive,closing;
    static string Data(string file){return Path.Combine(Store.Root,"assets",file);}
    static string Src(string file){return Path.Combine(Store.Root,"src",file);}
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
    void Warn(string message){MessageBox.Show(window,message,"悠星启动器",MessageBoxButton.OK,MessageBoxImage.Information);}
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
    public Desktop(bool testing) {
        check=testing;
        Directory.CreateDirectory(Path.Combine(Store.Profile,"images"));
        Store.Config=Store.Read<Settings>(Store.SettingsFile)??new Settings();
        games=Store.Read<Game[]>(Src("games.json"));
        icons=Store.Read<Dictionary<string,string>>(Src("social.json"));
        foreach(var g in games)g.Load();
        using(var f=File.OpenRead(Src("Window.xaml"))) window=(Window)XamlReader.Load(f);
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
        Get<Image>("Wordmark").Source=Store.Image(Data("yostar-sdk.png"));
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
            var b=ButtonFor(frame,g.name+"  ·  "+g.jp,()=>Select(g));
            b.Tag=g;b.Margin=new Thickness(0,4,0,4);b.Padding=new Thickness(0);b.Width=62;
            Stack("Games").Children.Add(b);
        }
        Bind("Exit",()=>window.Close());
        Bind("Min",()=>window.WindowState=WindowState.Minimized);
        Bind("Pay",()=>Store.Open(Store.Payment));
        Bind("More",()=>Store.Open(active.news));
        Bind("Refresh",()=>Refresh(active));
        Bind("UpdateGame",()=>Install(active));
        Bind("UpdateLauncher",()=>OpenLauncher(active));
        Bind("Play",Play);
        Btn("Play").MouseEnter+=(s,e)=>Get<Image>("PlayArt").Source=hoverArt;
        Btn("Play").MouseLeave+=(s,e)=>Get<Image>("PlayArt").Source=startArt;
        Bind("Settings",()=>SettingsOpen(true));
        Bind("Done",()=>SettingsOpen(false));
        Bind("Locate",Locate);
        Bind("Options",Options);
        Get<Grid>("DragZone").MouseLeftButtonDown+=(s,e)=>{if(e.ClickCount==2)Maximize();else window.DragMove();};
        var online=Get<CheckBox>("Online");
        var minimize=Get<CheckBox>("Minimize");
        online.IsChecked=Store.Config.online;minimize.IsChecked=Store.Config.minimize;
        online.Click+=(s,e)=>{
            Store.Config.online=online.IsChecked==true;Save();Status();PlayState();
            if(Store.Config.online){Refresh(active);CheckOthers(active);}
        };
        minimize.Click+=(s,e)=>{Store.Config.minimize=minimize.IsChecked==true;Save();};
        slide.Tick+=(s,e)=>{if(!Get<Grid>("BannerBox").IsMouseOver)ShowBanner(page+1);};
        running.Interval=TimeSpan.FromSeconds(6);running.Tick+=(s,e)=>PlayState();
        window.Activated+=(s,e)=>{ApplyIcon(DarkSystem());if(active!=null)PlayState();};
        window.Closing+=(s,e)=>{
            var jobs=games.Where(g=>g.Installing).ToArray();
            if(jobs.Length==0)return;
            e.Cancel=true;closing=true;
            foreach(var g in jobs)g.Transfer.Pause();
            PlayState();
        };
        window.PreviewKeyDown+=(s,e)=>{
            if(Get<Grid>("Panel").Visibility==Visibility.Visible){
                if(e.Key==Key.Escape)SettingsOpen(false);
                return;
            }
            if(e.Key==Key.Escape&&immersive)ToggleImmersive();
            if(faces!=null&&e.Key==Key.F8)ToggleFonts();
            if(e.Key==Key.F5)Refresh(active);
            if(e.Key==Key.F11)ToggleImmersive();
            int index=(int)e.Key-(int)Key.D1;
            if(Keyboard.Modifiers==ModifierKeys.Control && index>=0 && index<games.Length)Select(games[index]);
        };
        Select(games.FirstOrDefault(g=>g.id==Store.Config.selected)??games[0]);
        if(!check)window.Dispatcher.InvokeAsync(()=>CheckOthers(active));
    }
    void SettingsOpen(bool open){
        Show("Panel",open);
        Get<Grid>("Stage").IsEnabled=!open;
        Get<Border>("Rail").IsEnabled=!open;
        Btn(open?"Done":"Settings").Focus();
    }
    void Maximize(){window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;}
    void ToggleImmersive(){
        immersive=!immersive;
        foreach(string n in new[]{"Footer","SocialBox","Pay","Divider","Rail"})Show(n,!immersive);
        Get<Grid>("Layout").ColumnDefinitions[0].Width=new GridLength(immersive?0:100);
        Get<Grid>("StageFrame").Margin=immersive?new Thickness(12):new Thickness(0,12,12,12);
        FitWallpaper();
    }
    void Select(Game g) {
        active=g;tab=page=0;
        Store.Config.selected=g.id;if(!check)Save();
        foreach(Button b in Stack("Games").Children)
            ((Border)b.Content).BorderBrush=b.Tag==g?cyan:Brushes.Transparent;
        window.Title="悠星启动器 · "+g.name;
        startArt=Store.Image(Path.Combine(g.Assets,"start.png"));
        string hover=Path.Combine(g.Assets,"start-hover.png");
        hoverArt=File.Exists(hover)?Store.Image(hover):startArt;
        var art=Get<Image>("PlayArt");
        Artwork.PositionButton(art,startArt,Btn("Play"));
        art.Source=Btn("Play").IsMouseOver?hoverArt:startArt;
        Paint();
        if(!check && DateTime.UtcNow-g.Checked>TimeSpan.FromMinutes(10))
            window.Dispatcher.InvokeAsync(()=>Refresh(g));
    }
    void Status() {
        Btn("Refresh").IsEnabled=Store.Config.online&&!active.Busy&&!active.Installing;
        Btn("Locate").IsEnabled=!active.Installing;
        Text("Status").Text=!Store.Config.online?"离线模式 · 本地缓存":active.Busy?"正在刷新官方内容…":active.Status;
        Text("Updated").Text=String.IsNullOrEmpty(active.Current.updated)?"暂无公告同步记录":"公告同步于 "+active.Current.updated;
        Text("LauncherVersion").Text=Store.Config.online?active.LauncherStatus:"离线";
        Show("UpdateLauncher",Store.Config.online && active.LauncherLatest!=null);
        Btn("UpdateLauncher").IsEnabled=!active.Installing&&!active.Busy;
    }
    async void CheckOthers(Game selected) {
        foreach(var g in games.Where(item=>item!=selected)){
            if(closing||!Store.Config.online)return;
            if(!g.Busy && !g.Installing)await RefreshCore(g,true);
        }
    }
    async void Refresh(Game g) {await RefreshCore(g,false);}
    async Task RefreshCore(Game g,bool versionsOnly) {
        if(check||g.Busy||g.Installing||!Store.Config.online||closing)return;
        g.Busy=true;g.GameChecked=null;
        var launcher=Store.CheckLauncher(g);
        if(active==g){Status();PlayState();}
        try{await Store.Refresh(g,versionsOnly,()=>{if(active==g&&!closing)PlayState();});}
        catch(Exception){g.GameChecked=false;g.Status="官方内容暂不可用 · 显示缓存";}
        await launcher;
        g.Busy=false;
        if(!versionsOnly)g.Checked=DateTime.UtcNow;
        if(active==g && !closing){
            Paint();
            if(versionsOnly && DateTime.UtcNow-g.Checked>TimeSpan.FromMinutes(10))Refresh(g);
        }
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
        layout.Width=horizontal+image.PixelWidth*scale;
        layout.Height=vertical+image.PixelHeight*scale;
    }
    void Paint() {
        Artwork.Wallpaper(active,Get<Image>("Cover"),Get<Border>("GameLogo"));
        FitWallpaper();
        Text("FolderLabel").Text=active.name;
        Text("DirectoryLabel").Text=active.Folder;
        Text("DirectoryLabel").ToolTip=active.Folder;
        var social=Stack("Social").Children;social.Clear();
        foreach(var s in active.Links()){
            string key=s.social_media_channel??"官网";
            if(key=="Twitter")key="X";
            bool outline=!icons.ContainsKey(key);
            var glyph=new DrawingPath{Data=Geometry.Parse(icons[outline?"globe":key]),Stretch=Stretch.Uniform,
                Width=20,Height=20,Fill=outline?Brushes.Transparent:Brushes.White,
                Stroke=outline?Brushes.White:null,StrokeThickness=outline?1.6:0};
            var b=ButtonFor(glyph,active.name+" · "+key,()=>Store.Open(s.jump_url));
            b.Width=40;b.Height=43;social.Add(b);
        }
        if(faces!=null)Btn("More").ToolTip="查看全部公告\n"+FontSummary()+"\nF8 切换原版字体";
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
            ((Border)b.Content).BorderBrush=i==tab?cyan:Brushes.Transparent;
            var caption=(TextBlock)((Border)b.Content).Child;
            var normal=siteFonts&&!Original("tab")?FontWeight.FromOpenTypeWeight(Face("tab").weight):FontWeights.Normal;
            caption.FontWeight=i==tab&&normal.ToOpenTypeWeight()<700?FontWeights.Bold:normal;
            b.FontWeight=caption.FontWeight;
            if(i==tab)b.BringIntoView();
        }
        var list=Stack("Articles").Children;list.Clear();
        Get<ScrollViewer>("ArticleScroll").ScrollToTop();
        if(groups.Count==0){list.Add(ButtonFor("前往官网查看公告","官网公告",()=>Store.Open(active.news)));return;}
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
        b.ToolTip=item.articleTitle??(Store.Web(item.jump_url)?"查看活动详情":"活动图片");
        if(siteFonts&&item.articleTitle!=null)b.ToolTip=StyleNews(new TextBlock{Text=item.articleTitle,MaxWidth=440,TextWrapping=TextWrapping.Wrap},"title");
        b.Click-=OpenBanner;b.Click+=OpenBanner;
        var dots=Stack("Dots").Children;dots.Clear();
        if(banners.Count==1)return;
        for(int i=0;i<banners.Count;i++){
            int pos=i;
            var point=new Border{Background=i==page?cyan:Brushes.White,Height=5,Width=i==page?14:5,CornerRadius=new CornerRadius(3)};
            var button=ButtonFor(point,banners[i].articleTitle??"活动 "+(i+1),()=>ShowBanner(pos));
            if(siteFonts&&banners[i].articleTitle!=null)button.ToolTip=StyleNews(new TextBlock{Text=banners[i].articleTitle,MaxWidth=440,TextWrapping=TextWrapping.Wrap},"title");
            button.Padding=new Thickness(4,7,4,7);dots.Add(button);
        }
        if((item.articleTitle!=null || active.Current.news.banner_loop==true)&&!check){
            slide.Interval=TimeSpan.FromSeconds(Math.Max(4,Math.Min(90,active.Current.news.time_interval??7)));slide.Start();
        }
    }
    void OpenBanner(object sender,RoutedEventArgs e){if(banners.Count>0)Store.Open(banners[page].jump_url);}
    void PlayState(){
        var config=active.Inspect(active.Folder);
        DateTime time;
        bool busy=!check&&((started.TryGetValue(active.id,out time)&&DateTime.UtcNow-time<TimeSpan.FromSeconds(8))||active.Running());
        var remote=active.Current.game;
        bool newer=config!=null && Store.Newer(remote.game_latest_version,config.version);
        bool required=config!=null && Store.Newer(remote.game_lowest_version,config.version);
        bool pending=active.Pending;
        bool play=!busy && !pending && !required && config!=null && !active.Installing;
        string install=pending?"继续下载":config==null?"下载游戏":"更新游戏";
        string action=active.Installing?active.Transfer.Label:busy?"游戏运行中":play?"启动游戏":install;
        Show("PlayArt",play);
        Show("PlayMessage",!play);
        Text("PlayLabel").Text=action;
        Btn("Play").ToolTip=active.Installing && active.Transfer.CanPause?"暂停下载":action+" · "+active.name;
        System.Windows.Automation.AutomationProperties.SetName(Btn("Play"),action+" · "+active.name);
        Btn("Play").IsEnabled=!busy && !closing && (active.Installing?active.Transfer.CanPause:play||Store.Config.online);
        Show("UpdateGame",active.Installing||pending||newer||required||config==null);
        Btn("UpdateGame").Content=active.Installing?"暂停":install;
        Btn("UpdateGame").IsEnabled=!busy && !closing && (active.Installing?active.Transfer.CanPause:Store.Config.online);
        if(busy)running.Start();else running.Stop();
        string label="日服";
        if(config!=null){
            label+="   /   v"+config.version;
            if(newer)label+="  →  v"+remote.game_latest_version;
        }
        Text("Version").Text=label;
        Text("GameUpdateState").Text=active.Installing?active.Transfer.Label:pending?"已暂停":
            config==null?"未安装":required?"需要更新":newer?"有新版本":
            !Store.Config.online?"离线":active.GameChecked==true?"已是最新":active.GameChecked==false?"检查失败":active.Busy?"检查中":"待检查";
    }
    void Play(){
        var config=active.Inspect(active.Folder);
        if(active.Installing || active.Pending || config==null || Store.Newer(active.Current.game.game_lowest_version,config.version)){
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
        try {
            Process.Start(new ProcessStartInfo(g.LauncherExe){WorkingDirectory=g.LauncherFolder,UseShellExecute=true});
        }catch(Exception error){Warn(error.Message);}
    }
    bool ChooseInstallFolder(Game g){
        using(var dialog=new Forms.FolderBrowserDialog{
            Description=g.name+"  "+g.Current.game.decompression_size,
            SelectedPath=Path.GetDirectoryName(g.Folder),ShowNewFolderButton=true
        }){
            if(dialog.ShowDialog()!=Forms.DialogResult.OK)return false;
            string folder=dialog.SelectedPath;
            if(!String.Equals(Path.GetFileName(folder),g.id,StringComparison.OrdinalIgnoreCase))
                folder=Path.Combine(folder,g.id);
            if(Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() &&
               g.Inspect(folder)==null && !File.Exists(Path.Combine(folder,".yostar-install","owner.json"))){
                Warn("目录已被占用，请选择其他安装位置。");return false;
            }
            Store.Config.folders[g.id]=folder;Save();
            return g.Inspect(folder)==null || g.Pending;
        }
    }
    async void Install(Game g){
        if(g.Installing){g.Transfer.Pause();PlayState();return;}
        if(check||closing||!Store.Config.online||g.Running())return;
        try {
            if(!g.Pending && g.Inspect(g.Folder)==null && !ChooseInstallFolder(g))return;
            var result=await Store.InstallGame(g,()=>{
                if(active==g){PlayState();Status();}
            });
            if(result.state=="done"){
                var installed=g.Inspect(g.Folder);
                if(installed==null || installed.version!=result.version)Warn("安装检查失败，请重新选择游戏目录。");
                else {g.Current.game.game_latest_version=result.version;g.GameChecked=true;Refresh(g);}
            } else if(result.state!="paused" && !closing)Warn(Store.InstallError(result.reason));
        }catch(Exception error){if(!closing)Warn(error.Message);}
        finally {
            if(active==g)Paint();
            if(closing && !games.Any(item=>item.Installing))window.Close();
        }
    }
    void Locate(){
        if(active.Installing)return;
        using(var dialog=new Forms.FolderBrowserDialog{Description="选择 "+active.name+" 的游戏安装目录",SelectedPath=active.Folder,ShowNewFolderButton=false}){
            if(dialog.ShowDialog()!=Forms.DialogResult.OK)return;
            if(active.Inspect(dialog.SelectedPath)==null){Warn("请选择包含正确游戏程序和 game-launcher-config.json 的安装目录。");return;}
            Store.Config.folders[active.id]=dialog.SelectedPath;Save();Paint();
        }
    }
    void Options(){
        var menu=new ContextMenu{PlacementTarget=Btn("Options"),Placement=System.Windows.Controls.Primitives.PlacementMode.Top};
        Action<string,Action> add=(title,action)=>{
            var item=new MenuItem{Header=title,Padding=new Thickness(12,8,12,8)};
            item.Click+=(s,e)=>action();menu.Items.Add(item);
        };
        add("选择游戏目录",Locate);
        add("打开游戏目录",()=>{if(Directory.Exists(active.Folder))Process.Start("explorer.exe","\""+active.Folder+"\"");else Locate();});
        add("游戏官网",()=>Store.Open(active.site));
        menu.Items.Add(new Separator());
        add("最大化或还原",Maximize);
        add("沉浸模式    F11",ToggleImmersive);
        menu.IsOpen=true;
    }
    void Snapshot(string file,int width,int height) {
        var grid=Get<Grid>("Scene");
        grid.Measure(new Size(width,height));grid.Arrange(new Rect(0,0,width,height));grid.UpdateLayout();
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        image.Render(grid);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));
        using(var stream=File.Create(Path.Combine(Store.Profile,file)))enc.Save(stream);
    }
    void Check(){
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
        foreach(string name in new[]{"Status","Updated","Version","Refresh"})
            if(!panel.IsAncestorOf(Get<FrameworkElement>(name)))throw new Exception("Expected in settings: "+name);
        foreach(var g in games){
            Select(g);
            if(faces!=null)VerifyFonts(g);
            var entry=g.StartInfo();
            if(!File.Exists(entry.FileName)||groups.Count<1||g.Links().Count<3)throw new Exception("Missing game data: "+g.id);
            if(Get<Image>("PlayArt").Visibility!=Visibility.Visible || startArt==null || hoverArt==null)
                throw new Exception("Missing start artwork: "+g.id);
            if(!Text("Version").Text.Contains(g.Inspect(g.Folder).version) ||
               (!String.IsNullOrEmpty(g.Current.updated)&&!Text("Updated").Text.Contains(g.Current.updated)))
                throw new Exception("Incorrect settings for "+g.id);
            for(int i=0;i<groups.Count;i++){
                ShowTab(i);
                for(int j=0;j<groups.Count;j++){
                    var t=(Button)Stack("Tabs").Children[j];
                    var border=(Border)t.Content;
                    if(border.BorderBrush!=(j==i?cyan:Brushes.Transparent) ||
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
        ToggleImmersive();ToggleImmersive();
        SettingsOpen(true);Snapshot("settings.png",1392,758);
        window.Close();
    }
    [STAThread]
    static int Main(string[] args){
        bool testing=args.Contains("--self-test");
        if(testing)Store.Profile=Assembly.GetExecutingAssembly().GetManifestResourceInfo("map.json")==null?
            Path.Combine(Store.Root,"work","preview"):Path.Combine(Store.Root,"work","font-trial","preview");
        AppDomain.CurrentDomain.UnhandledException+=(s,e)=>{
            try{File.AppendAllText(Path.Combine(Store.Root,"work","font-trial","crash.log"),DateTime.Now+" "+e.ExceptionObject+Environment.NewLine);}catch{}
        };
        try{
            bool owner;
            using(var mutex=new Mutex(true,testing?"YostarPersonalLauncherCheck":"YostarPersonalLauncher",out owner)){
                if(!owner){MessageBox.Show("请先退出正在运行的悠星启动器。");return 0;}
                var app=new Application();
                app.DispatcherUnhandledException+=(s,e)=>{if(!testing){MessageBox.Show(e.Exception.Message,"悠星启动器");e.Handled=true;}};
                var desktop=new Desktop(testing);
                if(testing)desktop.Check();
                else app.Run(desktop.window);
            }
            return 0;
        }catch(Exception e){
            if(testing)File.WriteAllText(Path.Combine(Store.Profile,"error.txt"),e.ToString());
            else MessageBox.Show(e.Message,"悠星启动器");
            return 1;
        }
    }
 }
}
