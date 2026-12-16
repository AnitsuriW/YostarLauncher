using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace YostarDesktop {
 internal sealed partial class Desktop {
    static readonly string StellaCatalogFile=Path.Combine(Store.Root,"stella-i18n.json");
    static readonly string AzuproCatalogFile=Path.Combine(Store.Root,"azupro-i18n.json");
    StellaCatalog stellaCatalog;
    StellaCatalogUpdate stellaCatalogUpdate;
    AzuproCatalogUpdate azuproCatalogUpdate;
    StellaArchive stellaArchive;
    string stellaArchivePath;
    string ocrGameKey="nova";
    string stellaStorageId="1";
    int stellaPage=1;
    bool stellaGachaMode,stellaFromDirect,stellaMonitoring,stellaBusyOcr;
    DispatcherTimer stellaMonitorTimer,stellaPulseTimer;
    StellaCaptureSession stellaSession;
    ulong stellaLastFrameHash,stellaLastOcrHash,stellaRetryHash;
    int stellaRetryCount;
    string stellaMonitorNote,stellaMonitorTone;

    internal static bool IsOcrGachaGame(string key){return key=="nova" || key=="azurpro";}
    bool IsAzupro{get{return ocrGameKey=="azurpro";}}

    void InitStellaGacha(){
        if(!check){
            stellaCatalogUpdate=new StellaCatalogUpdate(StellaCatalogFile);
            azuproCatalogUpdate=new AzuproCatalogUpdate(AzuproCatalogFile);
        }
        On("StellaMonitor",ToggleStellaMonitor);
        On("StellaCapture",StellaCaptureOnce);
        On("StellaImportImages",StellaImportImagesDialog);
        On("StellaImportJson",StellaImportJsonDialog);
        On("StellaExportJson",StellaExportJsonDialog);
        On("StellaClearPool",StellaClearCurrentPool);
        On("StellaSoundToggle",ToggleStellaSound);
        var panel=Part<Grid>("GachaPanel");
        panel.DragOver+=(s,e)=>{
            if(!stellaGachaMode)return;
            e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
            e.Handled=true;
        };
        panel.Drop+=(s,e)=>{
            if(!stellaGachaMode || !e.Data.GetDataPresent(DataFormats.FileDrop))return;
            var files=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(files!=null && files.Length>0)HandleStellaDroppedFiles(files);
        };
        stellaMonitorTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
        stellaMonitorTimer.Tick+=(s,e)=>StellaMonitorTick();
        stellaPulseTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(260)};
        stellaPulseTimer.Tick+=(s,e)=>{stellaPulseTimer.Stop();ApplyStellaStatsBarStyle(false);};
        window.Closed+=(s,e)=>StopStellaMonitor(false);
    }

    void EnsureStellaCatalog(bool reload=false){
        if(reload || stellaCatalog==null){
            stellaCatalog=IsAzupro
                ? StellaCatalog.Load(AzuproCatalogFile,StellaCatalog.AzuproDefaultStorages)
                : StellaCatalog.Load(StellaCatalogFile);
        }
        GachaChinese.IsEnabled=stellaCatalog.Items.Count>0;
        GachaChinese.ToolTip=GachaChinese.IsEnabled
            ? (IsAzupro?"未收录的角色/アニマ保留日文原名":"未收录的巡游者/秘纹保留日文原名")
            : (IsAzupro?"未能读取 azupro-i18n.json，请点击更新词典。":"未能读取 stella-i18n.json，请点击更新词典。");
        var choice=Store.Config.gachaChineseNames && GachaChinese.IsEnabled?GachaChinese:GachaJapanese;
        choice.IsChecked=true;
        Visible("GachaLanguage",true);
    }

    void OpenStellaGachaDirect(){
        if(closing || busy || mutating || !IsOcrGachaGame(active.accountKey))return;
        InitAccount();
        OpenStellaGacha(true);
    }

    void OpenStellaGacha(bool direct){
        if(!IsOcrGachaGame(active.accountKey))return;
        StopStellaMonitor(false);
        revision++;
        if(ocrGameKey!=active.accountKey){
            ocrGameKey=active.accountKey;
            stellaCatalog=null;
            stellaStorageId=null;
        }
        stellaGachaMode=true;
        stellaFromDirect=direct;
        section=AccountSection.Gacha;
        DisplayAccount(false);
        Part<StackPanel>("Items").Children.Clear();
        Visible("Welcome",false);
        Visible("Profile",true);
        Visible("Manage",false);
        Visible("ListScroll",false);
        Visible("Back",true);
        Visible("Refresh",true);
        Visible("Loading",false);
        Command("Refresh").IsEnabled=true;
        Command("Refresh").ToolTip="重新读取本地抽卡记录与词典";
        Part<Border>("Drawer").Width=680;
        Part<Border>("GameIcon").Background=new ImageBrush(Store.Image(Path.Combine(active.Assets,"icon.png"))){Stretch=Stretch.UniformToFill};
        AccountText("GameTitle").Text=active.jp;
        string uid=!direct && selectedGame!=null && selectedGame.key==active.accountKey && !String.IsNullOrWhiteSpace(selectedGame.uid)
            ? selectedGame.uid : null;
        AccountText("Nickname").Text=String.IsNullOrEmpty(nickname)?"本地 OCR 存档":nickname;
        AccountText("Title").Text="ガチャ記録";
        AccountText("Summary").Text=uid!=null?"UID  "+uid+"  ·  本地 OCR 存档":"本地 OCR 存档（支持窗口监测、拖入截图或 JSON）";
        Feedback("");

        AccountText("GachaLangLabel").Text="名称";
        AccountText("GachaColName").Text=IsAzupro?"キャラクター / アニマ":"巡遊者 / ロスレコ";
        AccountText("GachaColPool").Text=IsAzupro?"ガチャ名":"ガチャ名称";
        AccountText("GachaColTime").Text=IsAzupro?"ガチャ日時":"獲得日時";
        Part<ColumnDefinition>("GachaColW0").Width=new GridLength(252);
        Part<ColumnDefinition>("GachaColW2").Width=new GridLength(148);
        Command("UpdateOperatorNames").Content="更新词典";
        Command("UpdateOperatorNames").ToolTip=IsAzupro
            ? "从 GitHub 更新アズールプロミリア中日文名称与卡池词典"
            : "从 GitHub 更新ステラソラ中日文名称与卡池词典";
        Part<Grid>("GachaPanel").AllowDrop=true;
        Visible("GachaPanel",true);
        Visible("GachaFallback",false);
        Visible("StellaToolbar",true);
        Visible("StellaStatsBar",true);
        UpdateStellaMonitorButton();
        UpdateStellaSoundButton();
        ApplyStellaStatsBarStyle(false);

        EnsureStellaCatalog(true);
        stellaArchivePath=StellaGachaStore.ArchivePath(active.id,uid);
        stellaArchive=check?(IsAzupro?BuildTestAzuproArchive():BuildTestStellaArchive()):StellaGachaStore.Load(stellaArchivePath,uid);
        if(String.IsNullOrEmpty(stellaStorageId) || stellaCatalog.FindStorage(stellaStorageId)==null)
            stellaStorageId=stellaCatalog.Storages.Count>0?stellaCatalog.Storages[0].id:"1";
        stellaPage=1;
        PopulateStellaPools();
        RenderStellaView();
        Command("Back").Focus();
    }

    void RefreshStellaGacha(){
        if(!stellaGachaMode)return;
        EnsureStellaCatalog(true);
        if(!check && !String.IsNullOrEmpty(stellaArchivePath))
            stellaArchive=StellaGachaStore.Load(stellaArchivePath,stellaArchive!=null?stellaArchive.uid:null);
        PopulateStellaPools();
        RenderStellaView();
    }

    void PopulateStellaPools(){
        bool cn=GachaChinese.IsChecked==true;
        var labels=stellaCatalog.Storages.Select(s=>stellaCatalog.DisplayStorage(s.id,cn)).ToArray();
        int idx=stellaCatalog.Storages.FindIndex(s=>s.id==stellaStorageId);
        if(idx<0){idx=0;stellaStorageId=stellaCatalog.Storages[0].id;}
        settingPools=true;
        try{
            GachaPools.ItemsSource=labels;
            GachaPools.SelectedIndex=idx;
            GachaPools.ToolTip=labels[idx];
            Visible("GachaPools",true);
        }finally{settingPools=false;}
    }

    void OnStellaPoolSelected(int index){
        if(!stellaGachaMode || index<0 || index>=stellaCatalog.Storages.Count)return;
        string nextId=stellaCatalog.Storages[index].id;
        if(nextId==stellaStorageId)return;
        stellaStorageId=nextId;
        stellaPage=1;
        GachaPools.ToolTip=GachaPools.SelectedItem as string;
        RenderStellaView();
    }

    void RenderStellaView(){
        if(!stellaGachaMode || stellaArchive==null)return;
        bool cn=GachaChinese.IsChecked==true;
        List<StellaDraw> all;
        if(!stellaArchive.pools.TryGetValue(stellaStorageId,out all) || all==null)all=new List<StellaDraw>();
        var storage=stellaCatalog.FindStorage(stellaStorageId);
        int pityLimit=storage!=null?storage.pity:160;
        var stats=StellaGachaStore.ComputeStats(all,pityLimit);
        if(stellaMonitoring && !String.IsNullOrEmpty(stellaMonitorNote)){
            AccountText("StellaStatsText").Text=stellaMonitorNote;
            string fg=stellaMonitorTone=="done"?"#7EE6AE":stellaMonitorTone=="miss"?"#FFA68C":"#FFDC7F";
            AccountText("StellaStatsText").Foreground=BrushOf(fg);
        }else if(stats.total==0){
            string histPage=IsAzupro?"提供確率 → 履歴":"ガチャ履歴";
            AccountText("StellaStatsText").Text="暂无记录。在游戏内打开「"+histPage+"」后点「开始监测」翻页，或直接拖入截图 / JSON。";
            AccountText("StellaStatsText").Foreground=BrushOf("#C8C8D2");
        }else{
            string pityText;
            if(IsAzupro){
                string soft=stellaStorageId=="1"?"（71+ 软保底，不歪）":stellaStorageId=="2"?"（61+ 软保底，不歪）":"";
                pityText="已垫 "+stats.sinceAnyFive+"/"+pityLimit+soft;
            }else if(stellaStorageId=="1")
                pityText="UP 保底 "+stats.sinceUpFive+"/"+pityLimit+"  ·  当期 "+stats.latestBannerPulls+"/120";
            else if(stellaStorageId=="3")
                pityText="UP 保底 "+stats.sinceUpFive+"/"+pityLimit;
            else
                pityText="已垫 "+stats.sinceAnyFive+"/"+pityLimit;
            string fiveSummary=stats.fiveStars>0
                ? String.Format("5★ {0}（{1:F2}%，均 {2:F1} 抽）",stats.fiveStars,stats.fiveRate,stats.avgFive)
                : "5★ 0";
            AccountText("StellaStatsText").Text="共 "+stats.total+" 抽  ·  "+fiveSummary+"  ·  "+pityText;
            AccountText("StellaStatsText").Foreground=BrushOf("#EAEAF0");
        }

        int totalPages=all.Count<=0?1:1+(all.Count-1)/GachaPage.Size;
        if(stellaPage<1)stellaPage=1;
        if(stellaPage>totalPages)stellaPage=totalPages;
        int first=(stellaPage-1)*GachaPage.Size;
        var slice=all.Skip(first).Take(GachaPage.Size).ToArray();
        AccountText("GachaCount").Text=all.Count==0?"0 件":
            (first+1)+"–"+(first+slice.Length)+"  /  "+all.Count+" 件";
        Visible("GachaCount",true);
        Command("StellaExportJson").IsEnabled=stellaArchive.pools.Values.Any(v=>v!=null && v.Count>0);
        Command("StellaClearPool").IsEnabled=all.Count>0 && !stellaMonitoring;

        GachaRows.Children.Clear();
        GachaNumbers.Children.Clear();
        if(all.Count==0){
            GachaNotice("该卡池暂无记录。\n点上方「开始监测」翻页自动采集，或拖入游戏截图。",false);
            return;
        }
        Visible("GachaBlank",false);
        Visible("GachaTable",true);
        Visible("GachaPages",true);
        foreach(var row in slice)GachaRows.Children.Add(StellaDrawRow(row,cn));
        Command("GachaPrev").IsEnabled=stellaPage>1;
        Command("GachaNext").IsEnabled=stellaPage<totalPages;
        int lastPage=0;
        int start=Math.Max(1,Math.Min(stellaPage-2,totalPages-4));
        foreach(int number in Enumerable.Range(start,Math.Min(5,totalPages)).Concat(new[]{1,totalPages}).Distinct().OrderBy(i=>i)){
            if(number>lastPage+1)GachaNumbers.Children.Add(RowText(" … ",12,"#ACACAC"));
            int destination=number;
            var chip=ButtonFor(number.ToString(),number+" ページ",()=>{stellaPage=destination;RenderStellaView();});
            chip.Padding=new Thickness(6,0,6,0);
            chip.MinWidth=chip.Height=32;
            chip.Margin=new Thickness(2,0,2,0);
            if(number==stellaPage){
                chip.Foreground=Brushes.Black;
                chip.Background=BrushOf("#EEEEEE");
                chip.FontWeight=FontWeights.SemiBold;
                chip.Focusable=chip.IsHitTestVisible=false;
            }
            GachaNumbers.Children.Add(chip);
            lastPage=number;
        }
    }

    Border StellaDrawRow(StellaDraw row,bool cn){
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(252)});
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(148)});
        string tone=row.stars==5?"#FFDC38":row.stars==4?"#CCABF6":"#C8C8CB";
        var line=new DockPanel{Margin=new Thickness(0,0,10,0)};
        var badge=RowText(row.stars>0?"★ "+row.stars:"—",12,tone);
        badge.TextAlignment=TextAlignment.Center;
        badge.FontWeight=FontWeights.SemiBold;
        line.Children.Add(new Border{Child=badge,Width=40,Height=24,CornerRadius=new CornerRadius(6),
            Background=BrushOf("#21"+tone.Substring(1)),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,7,0)});
        if(row.up){
            var up=RowText("UP",10,"#FFFFFF");
            up.TextAlignment=TextAlignment.Center;
            up.FontWeight=FontWeights.Bold;
            line.Children.Add(new Border{Child=up,Width=26,Height=20,CornerRadius=new CornerRadius(4),
                Background=BrushOf("#D93832"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)});
        }
        bool isChar=row.type=="character";
        var kind=RowText(IsAzupro?(isChar?"角":"灵"):(isChar?"旅":"秘"),11,isChar?"#7DE4E8":"#B5BFD4");
        kind.TextAlignment=TextAlignment.Center;
        kind.ToolTip=IsAzupro?(isChar?"キャラクター":"アニマ"):(isChar?"巡遊者":"ロスレコ");
        line.Children.Add(new Border{Child=kind,Width=22,Height=20,CornerRadius=new CornerRadius(4),
            Background=BrushOf(isChar?"#223AC8D0":"#246E7D9B"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,7,0)});
        string shownName=stellaCatalog.DisplayItem(row.name,row.id,cn);
        var name=RowText(shownName,14,row.stars>=5?tone:row.stars==4?"#E8DBFF":"#F3F3F3");
        name.ToolTip=row.name;
        name.FontWeight=FontWeights.SemiBold;
        line.Children.Add(name);
        grid.Children.Add(line);

        string shownBanner=String.IsNullOrEmpty(row.banner)?"—":stellaCatalog.DisplayBanner(row.banner,cn);
        var pool=RowText(shownBanner,13,"#D6D6DB");
        pool.ToolTip=String.IsNullOrEmpty(row.banner)?"—":row.banner;
        Grid.SetColumn(pool,1);
        grid.Children.Add(pool);

        var time=RowText(row.time??"—",13,"#C6C6CC");
        time.FontFamily=new FontFamily("Segoe UI");
        time.TextAlignment=TextAlignment.Right;
        Grid.SetColumn(time,2);
        grid.Children.Add(time);
        return new Border{Child=grid,Padding=new Thickness(16,0,16,0),BorderThickness=new Thickness(0,1,0,0),
            BorderBrush=BrushOf("#373739"),Background=row.stars==5?BrushOf("#14FFDC38"):Brushes.Transparent};
    }

    void UpdateStellaMonitorButton(){
        var btn=Command("StellaMonitor");
        btn.Content=stellaMonitoring?"停止监测":"开始监测";
        btn.Background=stellaMonitoring?BrushOf("#D93832"):(Brush)accountPanel.FindResource("Gold");
        btn.Foreground=stellaMonitoring?Brushes.White:BrushOf("#17171B");
        Command("StellaCapture").IsEnabled=!stellaMonitoring;
        Command("StellaClearPool").IsEnabled=!stellaMonitoring && stellaArchive!=null &&
            !String.IsNullOrEmpty(stellaStorageId) && stellaArchive.pools.ContainsKey(stellaStorageId) &&
            stellaArchive.pools[stellaStorageId].Count>0;
    }

    void UpdateStellaSoundButton(){
        if(accountPanel==null)return;
        var btn=Command("StellaSoundToggle");
        bool muted=Store.Config!=null && Store.Config.stellaMonitorMute;
        btn.Content=muted?"\uE74F":"\uE767";
        btn.Foreground=BrushOf(muted?"#767680":(stellaMonitoring?"#FFDC7F":"#D8D8E2"));
        btn.ToolTip=muted?"翻页提示音：已静音（点击开启）":"翻页提示音：开（每采完一页轻响提示，点击静音）";
    }

    void ToggleStellaSound(){
        if(Store.Config==null)return;
        Store.Config.stellaMonitorMute=!Store.Config.stellaMonitorMute;
        if(!check)Save();
        UpdateStellaSoundButton();
        if(!check && !Store.Config.stellaMonitorMute)StellaChime.PlayPage();
    }

    void ApplyStellaStatsBarStyle(bool pulse){
        if(accountPanel==null)return;
        var bar=Part<Border>("StellaStatsBar");
        if(bar==null)return;
        if(!stellaMonitoring){
            bar.Background=BrushOf("#25252A");
            bar.BorderBrush=BrushOf("#34343A");
            return;
        }
        if(pulse){
            if(stellaMonitorTone=="miss"){
                bar.Background=BrushOf("#402524");
                bar.BorderBrush=BrushOf("#FF8A6B");
            }else{
                bar.Background=BrushOf("#213B2F");
                bar.BorderBrush=BrushOf("#5CE098");
            }
            return;
        }
        if(stellaMonitorTone=="done"){
            bar.Background=BrushOf("#1D2F27");
            bar.BorderBrush=BrushOf("#3E9B68");
        }else if(stellaMonitorTone=="miss"){
            bar.Background=BrushOf("#302223");
            bar.BorderBrush=BrushOf("#B85E4C");
        }else{
            bar.Background=BrushOf("#25252A");
            bar.BorderBrush=BrushOf("#34343A");
        }
    }

    void PulseStellaStatsBar(){
        if(check || stellaPulseTimer==null)return;
        ApplyStellaStatsBarStyle(true);
        stellaPulseTimer.Stop();
        stellaPulseTimer.Start();
    }

    void ToggleStellaMonitor(){
        if(!stellaGachaMode)return;
        if(stellaMonitoring){StopStellaMonitor(true);return;}
        if(!check && !StellaOcr.IsJapaneseOcrAvailable()){
            Feedback("未检测到 Windows 日语 OCR 组件，请在 Windows 设置 → 语言 中安装日语。");
            return;
        }
        stellaMonitoring=true;
        stellaLastFrameHash=0;
        stellaLastOcrHash=0;
        stellaRetryHash=0;
        stellaRetryCount=0;
        stellaSession=new StellaCaptureSession(stellaArchive);
        stellaMonitorTone="normal";
        string histPage=IsAzupro?"提供確率 → 履歴":"ガチャ履歴";
        stellaMonitorNote="监测中 · 请在游戏内打开「"+histPage+"」并逐页翻看（采完每页有轻提示音）…";
        UpdateStellaMonitorButton();
        UpdateStellaSoundButton();
        ApplyStellaStatsBarStyle(false);
        RenderStellaView();
        Feedback("");
        if(!check)stellaMonitorTimer.Start();
    }

    void StopStellaMonitor(bool showSummary){
        bool was=stellaMonitoring;
        stellaMonitoring=false;
        stellaMonitorNote=null;
        stellaMonitorTone=null;
        if(stellaMonitorTimer!=null)stellaMonitorTimer.Stop();
        if(stellaPulseTimer!=null)stellaPulseTimer.Stop();
        if(accountPanel!=null && IsOpen("StellaToolbar")){
            UpdateStellaMonitorButton();
            UpdateStellaSoundButton();
            ApplyStellaStatsBarStyle(false);
        }
        if(was && showSummary && stellaGachaMode){
            if(stellaSession!=null){
                int pages=stellaSession.TouchedStorages().Sum(s=>stellaSession.CapturedPageCount(s));
                var missing=stellaSession.MissingPages(stellaStorageId,true);
                int tot=stellaSession.KnownTotalPages(stellaStorageId);
                if(pages==0){
                    Feedback("已停止监测。");
                }else if(stellaSession.IsComplete(stellaStorageId)){
                    Feedback("已停止监测，本轮已完整采集全部 "+tot+" 页并保存。");
                }else if(missing.Count>0 && missing.Count<=12){
                    Feedback("已停止监测，本轮共采集 "+pages+(tot>0?"/"+tot:"")+" 页（漏掉第 "+
                        String.Join("、",missing.Take(8))+(missing.Count>8?" 等":"")+" 页，可重新开始监测翻回补采）。");
                }else{
                    Feedback("已停止监测，本轮共采集 "+pages+(tot>0?"/"+tot:"")+" 页并已自动保存。");
                }
            }
            RenderStellaView();
        }
    }

    async void StellaMonitorTick(){
        if(!stellaMonitoring || stellaBusyOcr || !stellaGachaMode)return;
        stellaBusyOcr=true;
        try{
            bool azupro=IsAzupro;
            var catalog=stellaCatalog;
            int knownTotal=stellaSession!=null?stellaSession.KnownTotalPages(stellaStorageId):0;
            var outcome=await Task.Run(async ()=>{
                string err;
                using(var bmp=azupro?AzuproOcr.CaptureGameWindow(out err):StellaOcr.CaptureGameWindow(out err)){
                    if(bmp==null)return Tuple.Create(err,0UL,false,(StellaPageResult)null);
                    bool validHdr;
                    ulong hash=azupro?AzuproOcr.ComputeTableHash(bmp,out validHdr):StellaOcr.ComputeTableHash(bmp,out validHdr);
                    if(!validHdr)return Tuple.Create("wait",0UL,false,(StellaPageResult)null);
                    if(hash==stellaLastOcrHash)return Tuple.Create("same",hash,true,(StellaPageResult)null);
                    if(hash!=stellaLastFrameHash)return Tuple.Create("settling",hash,true,(StellaPageResult)null);
                    var page=azupro
                        ? await AzuproOcr.RecognizeAsync(bmp,catalog,knownTotal).ConfigureAwait(false)
                        : await StellaOcr.RecognizeAsync(bmp,catalog,knownTotal).ConfigureAwait(false);
                    return Tuple.Create((string)null,hash,true,page);
                }
            });
            if(!stellaMonitoring || !stellaGachaMode)return;
            if(outcome.Item1=="same")return;
            if(outcome.Item1=="settling"){
                stellaLastFrameHash=outcome.Item2;
                return;
            }
            if(outcome.Item1=="wait"){
                stellaLastFrameHash=0;
                stellaMonitorTone="normal";
                string histPage=IsAzupro?"提供確率 → 履歴":"ガチャ履歴";
                stellaMonitorNote="监测中 · 请在游戏内打开「"+histPage+"」并收起下拉菜单…";
                ApplyStellaStatsBarStyle(false);
                RenderStellaView();
                return;
            }
            if(outcome.Item1!=null){
                stellaLastFrameHash=0;
                stellaMonitorTone="normal";
                stellaMonitorNote="监测中 · "+outcome.Item1;
                ApplyStellaStatsBarStyle(false);
                RenderStellaView();
                return;
            }
            var result=outcome.Item4;
            if(result==null || !result.Valid){
                if(result!=null && result.error=="no_ocr"){
                    StopStellaMonitor(false);
                    Feedback("未检测到 Windows 日语 OCR 组件，请在 Windows 设置中安装日语语言包。");
                }else if(result!=null && result.error=="occluded"){
                    stellaLastOcrHash=outcome.Item2;
                    stellaMonitorTone="normal";
                    stellaMonitorNote="监测中 · 下拉菜单遮挡表格，收起后自动识别…";
                    ApplyStellaStatsBarStyle(false);
                    RenderStellaView();
                }else if(result!=null && result.error=="incomplete_rows"){
                    if(stellaRetryHash!=outcome.Item2){stellaRetryHash=outcome.Item2;stellaRetryCount=0;}
                    stellaRetryCount++;
                    stellaMonitorTone="miss";
                    if(stellaRetryCount>=3){
                        stellaLastOcrHash=outcome.Item2;
                        stellaMonitorNote="监测中 · 本页仅识别出 "+result.rows.Count+" 条记录，已跳过避免残缺（请来回翻页重试）";
                        if(!check && (Store.Config==null || !Store.Config.stellaMonitorMute))StellaChime.PlayMiss();
                    }else{
                        stellaMonitorNote="监测中 · 正在复核本页完整记录（已识别 "+result.rows.Count+" 条）…";
                    }
                    ApplyStellaStatsBarStyle(false);
                    RenderStellaView();
                }else if(result!=null && result.error=="unknown_pool"){
                    stellaMonitorTone="miss";
                    stellaMonitorNote="监测中 · 正在识别当前卡池，请稍候或轻移鼠标离开卡池栏…";
                    ApplyStellaStatsBarStyle(false);
                    RenderStellaView();
                }else if(result!=null && result.error=="empty_rows"){
                    stellaMonitorTone="normal";
                    stellaMonitorNote="监测中 · 当前页暂无记录或正在加载…";
                    ApplyStellaStatsBarStyle(false);
                    RenderStellaView();
                }
                return;
            }
            // In live monitoring, require a parsed page number and chronological consistency so pages never overwrite each other.
            string conflict=null;
            if(result.page<=0 || (stellaSession!=null && !stellaSession.CanAcceptPage(result,out conflict))){
                if(stellaRetryHash!=outcome.Item2){stellaRetryHash=outcome.Item2;stellaRetryCount=0;}
                stellaRetryCount++;
                stellaMonitorTone="miss";
                if(stellaRetryCount>=3){
                    stellaLastOcrHash=outcome.Item2;
                    stellaMonitorNote=conflict!=null
                        ? "监测中 · 页码校验冲突（"+conflict+"），已拦截以保护已有记录"
                        : "监测中 · 无法确认当前页码，请稍停或重新翻页重试…";
                    if(!check && (Store.Config==null || !Store.Config.stellaMonitorMute))StellaChime.PlayMiss();
                }else{
                    stellaMonitorNote="监测中 · 正在重新核对当前页码，请稍停片刻…";
                }
                ApplyStellaStatsBarStyle(false);
                RenderStellaView();
                return;
            }
            stellaRetryHash=0;
            stellaRetryCount=0;
            stellaLastOcrHash=outcome.Item2;
            ApplyCapturedPage(result,true);
        }catch(Exception){
        }finally{stellaBusyOcr=false;}
    }

    void ApplyCapturedPage(StellaPageResult result,bool fromMonitor){
        string s=result.storage;
        if(stellaSession==null)stellaSession=new StellaCaptureSession(stellaArchive);
        int prevMissing=stellaSession.MissingPages(s).Count;
        bool wasComplete=stellaSession.IsComplete(s);
        bool wasTouched=prevMissing==0 && stellaSession.TouchesBaseline(s);
        bool isNewPage=stellaSession.RecordPage(result);
        int added;
        var merged=StellaGachaStore.MergePool(stellaSession.Baseline(s),stellaSession.OrderedRows(s),out added);
        stellaArchive.pools[s]=merged;
        if(!check && !String.IsNullOrEmpty(stellaArchivePath))StellaGachaStore.Save(stellaArchivePath,stellaArchive);
        bool cn=GachaChinese.IsChecked==true;
        string poolLabel=stellaCatalog.DisplayStorage(s,cn);
        if(stellaStorageId!=s){
            stellaStorageId=s;
            stellaPage=1;
            PopulateStellaPools();
        }
        if(fromMonitor){
            int cap=stellaSession.CapturedPageCount(s);
            int tot=stellaSession.KnownTotalPages(s);
            string curPg=result.page>0?("第 "+result.page+(tot>0?"/"+tot:"")+" 页 · "):"";
            string progress=tot>0?(cap+"/"+tot+" 页"):(cap+" 页");
            string note="监测中 · "+poolLabel+" · "+curPg+"已采 "+progress+(added>0?"（+"+added+" 条）":(!isNewPage?"（本页已采）":""));
            var missing=stellaSession.MissingPages(s);
            bool nowComplete=stellaSession.IsComplete(s);
            bool nowTouched=missing.Count==0 && stellaSession.TouchesBaseline(s);
            if(nowComplete){
                stellaMonitorTone="done";
                note="监测中 · "+poolLabel+" · 全部 "+tot+" 页已采齐！可点击「停止监测」";
            }else if(missing.Count>0){
                stellaMonitorTone="miss";
                note+=" · 漏掉第 "+String.Join("、",missing.Take(5))+(missing.Count>5?" 等":"")+" 页";
            }else if(nowTouched){
                stellaMonitorTone="done";
                note+=" · 已与历史衔接，可停止监测";
            }else{
                stellaMonitorTone="normal";
            }
            stellaMonitorNote=note;
            if(isNewPage){
                if((nowComplete && !wasComplete) || (nowTouched && !wasTouched)){
                    if(!check && (Store.Config==null || !Store.Config.stellaMonitorMute))StellaChime.PlayDone();
                    PulseStellaStatsBar();
                }else if(missing.Count>prevMissing){
                    if(!check && (Store.Config==null || !Store.Config.stellaMonitorMute))StellaChime.PlayMiss();
                    PulseStellaStatsBar();
                }else{
                    if(!check && (Store.Config==null || !Store.Config.stellaMonitorMute))StellaChime.PlayPage();
                    PulseStellaStatsBar();
                }
            }else{
                ApplyStellaStatsBarStyle(false);
            }
        }else{
            string pgText=result.page>0?(" 第 "+result.page+"/"+result.totalPages+" 页"):"";
            Feedback("已识别 "+poolLabel+pgText+"（"+result.rows.Count+" 条，净新增 "+added+" 条）。");
        }
        RenderStellaView();
    }

    async void StellaCaptureOnce(){
        if(!stellaGachaMode || stellaBusyOcr || stellaMonitoring)return;
        if(!StellaOcr.IsJapaneseOcrAvailable()){
            Feedback("未检测到 Windows 日语 OCR 组件，请在 Windows 设置 → 语言 中安装日语。");
            return;
        }
        stellaBusyOcr=true;
        Command("StellaCapture").IsEnabled=false;
        Feedback("正在抓取游戏窗口并识别…");
        try{
            bool azupro=IsAzupro;
            var catalog=stellaCatalog;
            string capErr=null;
            var result=await Task.Run(async ()=>{
                using(var bmp=azupro?AzuproOcr.CaptureGameWindow(out capErr):StellaOcr.CaptureGameWindow(out capErr)){
                    if(bmp==null)return null;
                    return azupro
                        ? await AzuproOcr.RecognizeAsync(bmp,catalog).ConfigureAwait(false)
                        : await StellaOcr.RecognizeAsync(bmp,catalog).ConfigureAwait(false);
                }
            });
            if(!stellaGachaMode)return;
            if(capErr!=null){Feedback(capErr);return;}
            if(result==null || !result.Valid){
                string histPage=azupro?"提供確率 → 履歴":"ガチャ履歴";
                Feedback(result!=null && result.error=="occluded"?"下拉菜单遮挡了表格，请收起后再抓取。":
                    result!=null && result.error=="incomplete_rows"?"当前页仅识别出 "+result.rows.Count+" 条记录（未满整页），已跳过避免残缺，请重试。":
                    "未识别到「"+histPage+"」表格，请确认游戏内已打开抽卡历史页。");
                return;
            }
            stellaSession=new StellaCaptureSession(stellaArchive);
            ApplyCapturedPage(result,false);
        }catch(Exception){
            if(stellaGachaMode)Feedback("识别失败，请重试。");
        }finally{
            stellaBusyOcr=false;
            if(stellaGachaMode && !stellaMonitoring)Command("StellaCapture").IsEnabled=true;
        }
    }

    void StellaImportImagesDialog(){
        if(!stellaGachaMode || stellaBusyOcr)return;
        using(var dlg=new Forms.OpenFileDialog{
            Title=IsAzupro?"选择アズールプロミリア抽卡历史截图（可多选）":"选择ステラソラ抽卡历史截图（可多选）",
            Filter="图片文件 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            Multiselect=true
        }){
            if(dlg.ShowDialog()!=Forms.DialogResult.OK || dlg.FileNames.Length==0)return;
            ImportStellaImagesAsync(dlg.FileNames);
        }
    }

    async void HandleStellaDroppedFiles(string[] files){
        if(!stellaGachaMode || stellaBusyOcr)return;
        var images=files.Where(f=>{
            string ext=Path.GetExtension(f).ToLowerInvariant();
            return ext==".png" || ext==".jpg" || ext==".jpeg" || ext==".bmp";
        }).ToArray();
        var jsons=files.Where(f=>Path.GetExtension(f).Equals(".json",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(images.Length>0)await ImportStellaImagesCore(images);
        if(jsons.Length>0){
            int total=0;
            foreach(var j in jsons){
                try{total+=StellaGachaStore.ImportJson(j,stellaArchive,stellaCatalog);}catch(Exception){}
            }
            if(!check && !String.IsNullOrEmpty(stellaArchivePath))StellaGachaStore.Save(stellaArchivePath,stellaArchive);
            RenderStellaView();
            Feedback("已导入 "+jsons.Length+" 个 JSON 文件，新增 "+total+" 条记录。");
        }
    }

    async void ImportStellaImagesAsync(string[] files){
        await ImportStellaImagesCore(files);
    }

    async Task ImportStellaImagesCore(string[] files){
        if(!stellaGachaMode || stellaBusyOcr)return;
        if(!StellaOcr.IsJapaneseOcrAvailable()){
            Feedback("未检测到 Windows 日语 OCR 组件，请在 Windows 设置 → 语言 中安装日语。");
            return;
        }
        StopStellaMonitor(false);
        stellaBusyOcr=true;
        Command("StellaImportImages").IsEnabled=false;
        Visible("Loading",true);
        Feedback("正在识别 "+files.Length+" 张截图…");
        try{
            bool azupro=IsAzupro;
            var catalog=stellaCatalog;
            var session=new StellaCaptureSession(stellaArchive);
            int ok=0,skipped=0;
            await Task.Run(async ()=>{
                foreach(var file in files){
                    try{
                        using(var bmp=new System.Drawing.Bitmap(file)){
                            var page=azupro
                                ? await AzuproOcr.RecognizeAsync(bmp,catalog).ConfigureAwait(false)
                                : await StellaOcr.RecognizeAsync(bmp,catalog).ConfigureAwait(false);
                            if(page!=null && page.Valid){session.RecordPage(page);ok++;}
                            else skipped++;
                        }
                    }catch(Exception){skipped++;}
                }
            });
            if(!stellaGachaMode)return;
            int totalAdded=0;
            string firstPool=null;
            foreach(var s in session.TouchedStorages()){
                int added;
                stellaArchive.pools[s]=StellaGachaStore.MergePool(session.Baseline(s),session.OrderedRows(s),out added);
                totalAdded+=added;
                if(firstPool==null)firstPool=s;
            }
            if(ok>0 && !check && !String.IsNullOrEmpty(stellaArchivePath))
                StellaGachaStore.Save(stellaArchivePath,stellaArchive);
            if(firstPool!=null && firstPool!=stellaStorageId){
                stellaStorageId=firstPool;
                stellaPage=1;
                PopulateStellaPools();
            }
            RenderStellaView();
            Feedback(ok==0
                ?"未识别到有效的抽卡历史截图（跳过 "+skipped+" 张）。"
                :"已识别 "+ok+" 张截图"+(skipped>0?"（跳过 "+skipped+" 张无效/遮挡图）":"")+"，净新增 "+totalAdded+" 条记录。");
        }finally{
            stellaBusyOcr=false;
            Visible("Loading",false);
            if(stellaGachaMode)Command("StellaImportImages").IsEnabled=true;
        }
    }

    void StellaImportJsonDialog(){
        if(!stellaGachaMode || stellaBusyOcr)return;
        using(var dlg=new Forms.OpenFileDialog{
            Title=IsAzupro?"导入アズールプロミリア抽卡记录 JSON":"导入ステラソラ抽卡记录 JSON",
            Filter="JSON 文件 (*.json)|*.json"
        }){
            if(dlg.ShowDialog()!=Forms.DialogResult.OK)return;
            try{
                int added=StellaGachaStore.ImportJson(dlg.FileName,stellaArchive,stellaCatalog);
                if(!check && !String.IsNullOrEmpty(stellaArchivePath))StellaGachaStore.Save(stellaArchivePath,stellaArchive);
                RenderStellaView();
                Feedback("JSON 导入完成，净新增 "+added+" 条记录。");
            }catch(Exception){Feedback("JSON 格式无效或无法读取。");}
        }
    }

    void StellaExportJsonDialog(){
        if(!stellaGachaMode || stellaArchive==null)return;
        using(var dlg=new Forms.SaveFileDialog{
            Title=IsAzupro?"导出アズールプロミリア抽卡记录备份":"导出ステラソラ抽卡记录备份",
            Filter="JSON 文件 (*.json)|*.json",
            FileName=(IsAzupro?"azupro-gacha-":"stella-gacha-")+DateTime.Now.ToString("yyyyMMdd")+".json"
        }){
            if(dlg.ShowDialog()!=Forms.DialogResult.OK)return;
            try{
                StellaGachaStore.ExportJson(dlg.FileName,stellaArchive);
                Feedback("已导出抽卡记录备份。");
            }catch(Exception){Feedback("导出失败，请检查目标路径权限。");}
        }
    }

    void StellaClearCurrentPool(){
        if(!stellaGachaMode || stellaMonitoring || stellaArchive==null || String.IsNullOrEmpty(stellaStorageId))return;
        List<StellaDraw> list;
        if(!stellaArchive.pools.TryGetValue(stellaStorageId,out list) || list==null || list.Count==0)return;
        string label=stellaCatalog.DisplayStorage(stellaStorageId,GachaChinese.IsChecked==true);
        if(!check && MessageBox.Show(window,"清空「"+label+"」当前保存的 "+list.Count+" 条本地记录？\n清空后可重新扫描该卡池。",
            "清空当前池记录",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        stellaArchive.pools[stellaStorageId]=new List<StellaDraw>();
        stellaSession=null;
        stellaPage=1;
        if(!check && !String.IsNullOrEmpty(stellaArchivePath))StellaGachaStore.Save(stellaArchivePath,stellaArchive);
        RenderStellaView();
        Feedback("已清空「"+label+"」的本地记录。");
    }

    async void UpdateStellaCatalog(){
        var button=Command("UpdateOperatorNames");
        bool azupro=IsAzupro;
        if((azupro?azuproCatalogUpdate==null:stellaCatalogUpdate==null) || !button.IsEnabled || !stellaGachaMode)return;
        string expectedKey=ocrGameKey;
        button.IsEnabled=false;
        button.Content="更新中…";
        Feedback("");
        string status;
        try{
            status=await Task.Run(()=>(azupro?azuproCatalogUpdate.Run():stellaCatalogUpdate.Run()));
            if(stellaGachaMode && ocrGameKey==expectedKey){
                EnsureStellaCatalog(true);
                PopulateStellaPools();
                RenderStellaView();
            }
        }catch(HttpRequestException){status="无法从 GitHub 获取词典，请检查网络后重试。";}
        catch(TaskCanceledException){status="下载超时，已保留当前词典。";}
        catch(UnauthorizedAccessException){status="无法写入词典，请检查启动器目录权限。";}
        catch(IOException){status="词典文件被占用，请检查后重试。";}
        catch(Exception){status="词典校验失败，已保留当前版本。";}
        finally{
            button.Content=stellaGachaMode?"更新词典":"更新对照表";
            button.IsEnabled=true;
        }
        if(stellaGachaMode)Feedback(status);
    }

    static StellaArchive BuildTestStellaArchive(){
        var a=new StellaArchive{uid="DEMO-1000"};
        a.pools["1"]=new List<StellaDraw>{
            new StellaDraw{id="d212003",type="disc",name="死出の舞踏会",banner="杯に浮かぶ笑顔は茜色",time="2026/12/11 04:54",storage="1",stars=3},
            new StellaDraw{id="d211003",type="disc",name="薄暮",banner="杯に浮かぶ笑顔は茜色",time="2026/12/11 04:54",storage="1",stars=3},
            new StellaDraw{id="d212006",type="disc",name="幸運の光",banner="杯に浮かぶ笑顔は茜色",time="2026/12/11 04:54",storage="1",stars=3},
            new StellaDraw{id="c121",type="character",name="カエデ",banner="杯に浮かぶ笑顔は茜色",time="2026/12/11 04:54",storage="1",stars=5,up=true},
            new StellaDraw{id="d212007",type="disc",name="風に乗って",banner="杯に浮かぶ笑顔は茜色",time="2026/12/11 04:54",storage="1",stars=3},
            new StellaDraw{id="c127",type="character",name="テレサ",banner="杯に浮かぶ笑顔は茜色",time="2026/12/11 04:54",storage="1",stars=4}
        };
        a.pools["3"]=new List<StellaDraw>{
            new StellaDraw{id="d212005",type="disc",name="情熱ステップ",banner="これが私のタカラモノ",time="2026/12/10 04:13",storage="3",stars=3},
            new StellaDraw{id="d212009",type="disc",name="闇に消える",banner="これが私のタカラモノ",time="2026/12/09 19:14",storage="3",stars=3},
            new StellaDraw{id="d211005",type="disc",name="寒煙",banner="アイウィルロックユー",time="2026/12/08 05:08",storage="3",stars=3}
        };
        return a;
    }

    void CheckStellaGacha(){
        CheckAccountSwitch("StellaSora_JP","nova","DEMO-1000");
        if(!IsOpen("Gacha"))throw new Exception("Stella Sora gacha button missing");
        AccountClick("Gacha");
        if(!stellaGachaMode || !IsOpen("StellaToolbar") || !IsOpen("StellaStatsBar") || GachaRows.Children.Count!=6)
            throw new Exception("Stella Sora gacha view did not render");
        if(!AccountText("StellaStatsText").Text.Contains("UP 保底 3/160") ||
           !AccountText("StellaStatsText").Text.Contains("当期 6/120"))
            throw new Exception("Stella Sora pity calculation mismatch: "+AccountText("StellaStatsText").Text);
        Snapshot("yostar-stella-gacha.png",1392,758);
        GachaChinese.IsChecked=true;
        Snapshot("yostar-stella-gacha-cn.png",1000,620);
        if(GachaPools.SelectedItem as string!="旅人限时招募")
            throw new Exception("Stella Sora Chinese storage translation failed");
        GachaPools.SelectedIndex=1;
        if(stellaStorageId!="3" || GachaRows.Children.Count!=3)
            throw new Exception("Stella Sora pool switch failed");
        GachaJapanese.IsChecked=true;
        AccountClick("StellaMonitor");
        if(!stellaMonitoring || (string)Command("StellaMonitor").Content!="停止监测")
            throw new Exception("Stella Sora monitor toggle on failed");
        bool beforeMute=Store.Config.stellaMonitorMute;
        AccountClick("StellaSoundToggle");
        if(Store.Config.stellaMonitorMute==beforeMute)
            throw new Exception("Stella Sora sound toggle failed");
        AccountClick("StellaSoundToggle");
        if(Store.Config.stellaMonitorMute!=beforeMute)
            throw new Exception("Stella Sora sound toggle restore failed");
        StellaChime.SelfCheck();
        AccountClick("StellaMonitor");
        if(stellaMonitoring || (string)Command("StellaMonitor").Content!="开始监测")
            throw new Exception("Stella Sora monitor toggle off failed");
        AccountBack();
        if(stellaGachaMode || IsOpen("StellaToolbar") || section!=AccountSection.Player)
            throw new Exception("Stella Sora back to profile failed");
    }

    static StellaArchive BuildTestAzuproArchive(){
        var a=new StellaArchive{uid="DEMO-1005"};
        a.pools["1"]=new List<StellaDraw>{
            new StellaDraw{id="a10014",type="anima",name="疑心",banner="桃花の契り",time="2026/11/26 19:19",storage="1",stars=3},
            new StellaDraw{id="a10060",type="anima",name="宵祭り",banner="桃花の契り",time="2026/11/26 19:19",storage="1",stars=3},
            new StellaDraw{id="a10068",type="anima",name="蒼鷹のトーテム",banner="桃花の契り",time="2026/11/26 19:19",storage="1",stars=3},
            new StellaDraw{id="h101010",type="character",name="塗山小玉",banner="桃花の契り",time="2026/11/26 19:19",storage="1",stars=5},
            new StellaDraw{id="a10015",type="anima",name="暗星花",banner="桃花の契り",time="2026/11/26 19:19",storage="1",stars=3},
            new StellaDraw{id="a10132",type="anima",name="木漏れ日の眼差し",banner="桃花の契り",time="2026/11/26 14:09",storage="1",stars=4}
        };
        a.pools["2"]=new List<StellaDraw>{
            new StellaDraw{id="a10130",type="anima",name="メイドの羽休め",banner="花霞を胸に",time="2026/12/01 09:02",storage="2",stars=4},
            new StellaDraw{id="a10067",type="anima",name="水境の霊",banner="花霞を胸に",time="2026/12/01 09:02",storage="2",stars=3},
            new StellaDraw{id="a10122",type="anima",name="花ノ舞",banner="花霞を胸に",time="2026/12/01 09:02",storage="2",stars=5}
        };
        return a;
    }

    void CheckAzuproGacha(){
        CheckAccountSwitch("AZUPRO_JP","azurpro","DEMO-1005");
        if(!IsOpen("Gacha"))throw new Exception("Azupro gacha button missing");
        AccountClick("Gacha");
        if(!stellaGachaMode || !IsAzupro || !IsOpen("StellaToolbar") || !IsOpen("StellaStatsBar") || GachaRows.Children.Count!=6)
            throw new Exception("Azupro gacha view did not render");
        if(!AccountText("StellaStatsText").Text.Contains("已垫 3/90（71+ 软保底，不歪）"))
            throw new Exception("Azupro pity calculation mismatch: "+AccountText("StellaStatsText").Text);
        Snapshot("yostar-azupro-gacha.png",1392,758);
        GachaChinese.IsChecked=true;
        Snapshot("yostar-azupro-gacha-cn.png",1000,620);
        if(GachaPools.SelectedItem as string!="弦定观测")
            throw new Exception("Azupro Chinese storage translation failed: "+GachaPools.SelectedItem);
        GachaPools.SelectedIndex=1;
        if(stellaStorageId!="2" || GachaRows.Children.Count!=3 || !AccountText("StellaStatsText").Text.Contains("已垫 2/80（61+ 软保底，不歪）"))
            throw new Exception("Azupro pool switch failed: "+AccountText("StellaStatsText").Text);
        GachaJapanese.IsChecked=true;
        AccountClick("StellaMonitor");
        if(!stellaMonitoring || (string)Command("StellaMonitor").Content!="停止监测")
            throw new Exception("Azupro monitor toggle on failed");
        AccountClick("StellaMonitor");
        if(stellaMonitoring || (string)Command("StellaMonitor").Content!="开始监测")
            throw new Exception("Azupro monitor toggle off failed");
        AccountBack();
        if(stellaGachaMode || IsOpen("StellaToolbar") || section!=AccountSection.Player)
            throw new Exception("Azupro back to profile failed");
    }
 }

 // Lightweight in-memory PCM chimes for zero-input manual paging feedback.
 internal static class StellaChime {
    const int SampleRate=22050;
    static readonly object Sync=new object();
    static MemoryStream pageStream,doneStream,missStream;
    static SoundPlayer pagePlayer,donePlayer,missPlayer;
    static bool loaded;

    static double ToneEnv(double t,double start,double attack,double decay){
        double dt=t-start;
        if(dt<0)return 0;
        double a=dt<attack?dt/attack:1.0;
        return a*Math.Exp(-dt*decay);
    }

    static byte[] BuildWav(int durationMs,Func<double,double> sampleFn){
        int count=SampleRate*durationMs/1000;
        int dataBytes=count*2;
        using(var ms=new MemoryStream(44+dataBytes))
        using(var w=new BinaryWriter(ms,System.Text.Encoding.ASCII)){
            w.Write(new[]{'R','I','F','F'});
            w.Write(36+dataBytes);
            w.Write(new[]{'W','A','V','E','f','m','t',' '});
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(SampleRate);
            w.Write(SampleRate*2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write(new[]{'d','a','t','a'});
            w.Write(dataBytes);
            for(int i=0;i<count;i++){
                double t=i/(double)SampleRate;
                double v=Math.Max(-1.0,Math.Min(1.0,sampleFn(t)));
                w.Write((short)Math.Round(v*32767.0));
            }
            w.Flush();
            return ms.ToArray();
        }
    }

    static SoundPlayer LoadPlayer(byte[] wav,out MemoryStream holder){
        holder=new MemoryStream(wav,false);
        var player=new SoundPlayer(holder);
        player.Load();
        return player;
    }

    static void EnsureLoaded(){
        if(loaded)return;
        lock(Sync){
            if(loaded)return;
            // Soft 65ms A5 marimba-like ping: crisp page-captured confirmation.
            var pageWav=BuildWav(65,t=>{
                double env=ToneEnv(t,0,0.003,52.0);
                double wave=Math.Sin(2*Math.PI*880.0*t)+0.22*Math.Sin(2*Math.PI*1760.0*t);
                return 0.17*env*wave;
            });
            // Pleasant 240ms C6 -> E6 ascending two-note chime: complete or baseline reached.
            var doneWav=BuildWav(240,t=>{
                double n1=ToneEnv(t,0.0,0.004,24.0)*(Math.Sin(2*Math.PI*1046.5*t)+0.18*Math.Sin(2*Math.PI*2093.0*t));
                double n2=ToneEnv(t,0.085,0.004,18.0)*(Math.Sin(2*Math.PI*1318.5*t)+0.18*Math.Sin(2*Math.PI*2637.0*t));
                return 0.19*(n1+n2);
            });
            // Gentle 175ms G4 -> E4 low double-tap: skipped page alert.
            var missWav=BuildWav(175,t=>{
                double n1=ToneEnv(t,0.0,0.004,34.0)*Math.Sin(2*Math.PI*392.0*t);
                double n2=ToneEnv(t,0.085,0.004,28.0)*Math.Sin(2*Math.PI*329.6*t);
                return 0.22*(n1+n2);
            });
            pagePlayer=LoadPlayer(pageWav,out pageStream);
            donePlayer=LoadPlayer(doneWav,out doneStream);
            missPlayer=LoadPlayer(missWav,out missStream);
            loaded=true;
        }
    }

    public static void SelfCheck(){
        EnsureLoaded();
        if(pagePlayer==null || donePlayer==null || missPlayer==null)
            throw new Exception("Stella chime players failed to initialize");
    }

    public static void PlayPage(){try{EnsureLoaded();pagePlayer.Play();}catch(Exception){}}
    public static void PlayDone(){try{EnsureLoaded();donePlayer.Play();}catch(Exception){}}
    public static void PlayMiss(){try{EnsureLoaded();missPlayer.Play();}catch(Exception){}}
 }
}
