using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace YostarDesktop {
 internal sealed class GachaMenu {
    public string[] types;
    public int defaultIndex;

    public bool Valid(){
        return types!=null && types.Length>0 && types.Distinct().Count()==types.Length &&
            types.All(t=>!String.IsNullOrWhiteSpace(t) && t.Length<=96);
    }

    // Only the public pool labels from the ID Center. History is always fetched for the selected pool.
    public static readonly GachaMenu Fallback=new GachaMenu{defaultIndex=1,types=new[]{
        "スタンダードスカウト","中堅スカウト","リミテッドスカウト","スペシャルスカウト",
        "仮面舞踏会スカウト","泡影に迷いてスカウト","ハンター凱旋スカウト"
    }};
 }

 internal sealed class GachaQuery {
    public string type;
    public int index;
 }

 internal sealed class GachaDraw {
    public string name,pool,time,charId,poolId,type;
    public int stars;
    public long? at;
 }

 internal sealed class OperatorName {
    public string cn,jp,en;

    // The history response supplies the displayed Japanese name, not the dictionary key.
    public static Dictionary<string,string> Load(string path,bool english=false){
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        try{
            var entries=Store.Read<Dictionary<string,OperatorName>>(path);
            if(entries==null)return result;
            foreach(var entry in entries.Values){
                string raw=entry==null?null:(english?entry.en:entry.cn);
                if(entry==null || String.IsNullOrWhiteSpace(entry.jp) || String.IsNullOrWhiteSpace(raw))continue;
                string key=entry.jp.Trim().Normalize(NormalizationForm.FormKC);
                string value=raw.Trim(),previous;
                // Class changes may share a name. Don't guess if the translations differ.
                result[key]=result.TryGetValue(key,out previous) && previous!=value?null:value;
            }
        }catch(UnauthorizedAccessException){return result;}
        catch(ArgumentException){result.Clear();}
        return result;
    }
 }

 internal sealed class GachaPage {
    public const int Size=10;
    public string type;
    public int index,count;
    public GachaDraw[] rows;
    public int Pages {get{return count<=0?1:1+(count-1)/Size;}}

    public bool Valid(GachaQuery query){
        if(count<0 || index<1 || index>Pages || rows==null ||
           rows.Length!=Math.Min(Size,count-(index-1)*Size))return false;
        if(type!=query.type || index!=Math.Min(query.index,Pages))return false;
        return rows.All(row=>row!=null && !String.IsNullOrWhiteSpace(row.name) && row.name.Length<=96 &&
            row.pool!=null && row.pool.Length<=96 && row.time!=null && row.time.Length==19 &&
            row.stars>=0 && row.stars<=6 &&
            (row.charId==null || row.charId.Length<=128) &&
            (row.poolId==null || row.poolId.Length<=128) &&
            (row.type==null || row.type.Length<=96));
    }
 }

 internal sealed partial class Desktop {
    ComboBox GachaPools {get{return Part<ComboBox>("GachaPools");}}
    UniformGrid GachaRows {get{return Part<UniformGrid>("GachaRows");}}
    StackPanel GachaNumbers {get{return Part<StackPanel>("GachaNumbers");}}
    RadioButton GachaChinese {get{return Part<RadioButton>("GachaChinese");}}
    RadioButton GachaJapanese {get{return Part<RadioButton>("GachaJapanese");}}
    Dictionary<string,string> operatorNames;
    static readonly string OperatorFile=Path.Combine(Store.Root,"dicts","arknights-i18n.json");
    OperatorUpdate nameUpdate;
    GachaDraw[] gachaDraws;
    bool settingPools;
    string gachaType;
    int gachaIndex=1;
    ArkArchive arkArchive;
    string arkArchivePath,arkArchiveUid,arkArchiveStamp;
    string[] arkServerPools;
    readonly HashSet<string> arkSyncedPools=new HashSet<string>(StringComparer.Ordinal);
    int arkSyncToken;

    void InitGacha(){
        On("Gacha",()=>{if(IsOcrGachaGame(active.accountKey))OpenStellaGacha(false);else LoadGacha(null,1,true);});
        On("GachaPrev",()=>{if(stellaGachaMode){if(stellaPage>1){stellaPage--;RenderStellaView();}}else LoadGacha(gachaType,gachaIndex-1);});
        On("GachaNext",()=>{if(stellaGachaMode){stellaPage++;RenderStellaView();}else LoadGacha(gachaType,gachaIndex+1);});
        On("GachaRetry",()=>{if(stellaGachaMode)RefreshStellaGacha();else RefreshGacha();});
        if(!check)nameUpdate=new OperatorUpdate(OperatorFile);
        On("UpdateOperatorNames",()=>{if(stellaGachaMode)UpdateStellaCatalog();else UpdateOperatorNames();});
        GachaJapanese.Checked+=(s,e)=>ChangeNameLanguage(false);
        GachaChinese.Checked+=(s,e)=>ChangeNameLanguage(true);
        GachaPools.SelectionChanged+=(s,e)=>{
            if(settingPools)return;
            if(stellaGachaMode){OnStellaPoolSelected(GachaPools.SelectedIndex);return;}
            var choice=GachaPools.SelectedItem as string;
            if(choice!=null && choice!=gachaType)LoadGacha(choice,1);
        };
        InitArkAnalysis();
    }

    void RefreshGacha(){LoadGacha(gachaType,gachaIndex,true);}

    async void UpdateOperatorNames(){
        var button=Command("UpdateOperatorNames");
        if(nameUpdate==null || !button.IsEnabled || !IsOpen("GachaLanguage"))return;
        button.IsEnabled=false;
        button.Content=L.UpdatingBtn;
        Feedback("");
        string status;
        try{
            status=await Task.Run(()=>nameUpdate.Run());
            // The user may have changed pools, signed out, or left Arknights while downloading.
            if(IsOpen("GachaLanguage")){
                LoadOperatorNames(nameUpdate.FilePath);
                if(arkAnalysisOpen)RenderArkAnalysis();
                else SetGachaDraws(gachaDraws);
            }
        }catch(HttpRequestException){status=L.T("无法从 GitHub 获取对照表，请检查网络后重试。","GitHub から対応表を取得できません。ネットワークを確認して再試行してください。","Could not fetch table from GitHub. Check your network and retry.");}
        catch(TaskCanceledException){status=L.T("下载超时，已保留当前对照表。","タイムアウトしました。現在の対応表を保持しています。","Download timed out. Kept existing table.");}
        catch(UnauthorizedAccessException){status=L.T("无法写入对照表，请检查启动器目录权限。","対応表を書き込めません。ランチャーのフォルダ権限を確認してください。","Cannot write table. Check launcher folder permissions.");}
        catch(IOException){status=L.T("对照表文件被占用或已更改，请检查后重试。","対応表ファイルが使用中または変更されました。確認して再試行してください。","Table file is in use or changed. Check and retry.");}
        catch(Exception){status=L.T("对照表校验失败，已保留当前版本。","対応表の検証に失敗しました。現在のバージョンを保持しています。","Table verification failed. Kept current version.");}
        finally{
            button.Content=L.UpdateTableBtn;
            button.IsEnabled=true;
        }
        if(IsOpen("GachaLanguage"))Feedback(status);
    }

    void LoadOperatorNames(string path){
        operatorNames=OperatorName.Load(path,L.IsEn);
        if(!L.ShowGachaNameControls){
            GachaJapanese.IsChecked=true;
            Visible("GachaLanguage",false);
            return;
        }
        GachaChinese.IsEnabled=operatorNames.Count>0;
        GachaChinese.ToolTip=GachaChinese.IsEnabled
            ? L.T("未收录的干员保留日文原名","未登録のオペレーターは日本語名のまま表示します","Unmapped operators keep their Japanese name")
            : L.T("未能读取 dicts/arknights-i18n.json，请检查文件后刷新。","dicts/arknights-i18n.json を読み込めませんでした。ファイルを確認して更新してください。","Could not load dicts/arknights-i18n.json. Check file and refresh.");
        var choice=Store.Config.gachaChineseNames && GachaChinese.IsEnabled?GachaChinese:GachaJapanese;
        choice.IsChecked=true;
        Visible("GachaLanguage",true);
    }

    void ChangeNameLanguage(bool chinese){
        if(!L.ShowGachaNameControls || !GachaChinese.IsEnabled || Store.Config.gachaChineseNames==chinese)return;
        Store.Config.gachaChineseNames=chinese;
        if(stellaGachaMode){PopulateStellaPools();if(ocrAnalysisOpen)RenderOcrAnalysis();else RenderStellaView();}
        else if(arkAnalysisOpen)RenderArkAnalysis();
        else SetGachaDraws(gachaDraws);
        if(check)return;
        try{Save();}
        catch(IOException){Feedback(L.T("干员名语言已切换，但当前设置无法保存。","表示言語を切り替えましたが、設定を保存できませんでした。","Name language switched, but settings could not be saved."));}
        catch(UnauthorizedAccessException){Feedback(L.T("干员名语言已切换，但没有权限保存设置。","表示言語を切り替えましたが、設定の保存権限がありません。","Name language switched, but permission to save settings was denied."));}
    }

    string DisplayName(string original){
        string translated;
        return L.ShowGachaNameControls && GachaChinese.IsChecked==true &&
            operatorNames.TryGetValue(original.Normalize(NormalizationForm.FormKC),out translated) &&
            translated!=null?translated:original;
    }

    void SetGachaDraws(GachaDraw[] rows){
        gachaDraws=rows;
        GachaRows.Children.Clear();
        if(rows!=null)foreach(var row in rows)GachaRows.Children.Add(DrawRow(row));
    }

    void SetGachaPools(GachaMenu menu,bool showFallback=false){
        // Keep the current menu on a failed refresh, or show known choices on a cold start.
        bool usePrevious=menu==null && GachaPools.Items.Count>0;
        Visible("GachaFallback",showFallback || menu==null);
        if(usePrevious)return;
        menu=menu??GachaMenu.Fallback;
        if(!menu.types.Contains(gachaType)){
            int index=menu.defaultIndex;
            gachaType=menu.types[index>=0 && index<menu.types.Length?index:0];
            gachaIndex=1;
        }
        settingPools=true;
        try{
            GachaPools.ItemsSource=menu.types;
            GachaPools.SelectedItem=gachaType;
            Visible("GachaPools",true);
        }finally{settingPools=false;}
    }

    static string FormatGachaCount(int first,int shown,int total){
        if(total==0)return L.T("0 条","0 件","0 records");
        return L.F("{0}–{1}  /  {2} 条","{0}–{1}  /  {2} 件","{0}–{1}  /  {2}",first+1,first+shown,total);
    }

    void ResetArkSession(){
        arkSyncToken++;
        arkArchive=null;
        arkArchivePath=null;
        arkArchiveUid=null;
        arkArchiveStamp=null;
        arkServerPools=null;
        arkSyncedPools.Clear();
    }

    void ClearGacha(){
        StopStellaMonitor(false);
        stellaGachaMode=false;
        stellaFromDirect=false;
        gachaType=null;
        gachaIndex=1;
        GachaPools.IsDropDownOpen=false;
        GachaPools.ItemsSource=null;
        GachaPools.ToolTip=null;
        SetGachaDraws(null);
        GachaNumbers.Children.Clear();
        AccountText("GachaCount").Text="";
        AccountText("GachaLangLabel").Text=L.T("干员名","オペレーター名","Operator");
        AccountText("GachaColName").Text=L.T("干员","オペレーター","Operator");
        AccountText("GachaColPool").Text=L.T("卡池名","スカウト名","Banner");
        AccountText("GachaColTime").Text=L.T("获得时间（JST）","獲得日時（JST）","Time (JST)");
        Part<ColumnDefinition>("GachaColW0").Width=new GridLength(226);
        Part<ColumnDefinition>("GachaColW2").Width=new GridLength(164);
        var updateBtn=Command("UpdateOperatorNames");
        updateBtn.Content=L.UpdateTableBtn;
        string updateTip=L.T("从 GitHub 获取最新干员名，更新后保留一份旧表备份","GitHub から最新のオペレーター名を取得して更新します（旧版バックアップあり）","Update operator name table from GitHub (keeps backup)");
        updateBtn.ToolTip=updateTip;
        System.Windows.Automation.AutomationProperties.SetName(updateBtn,updateTip);
        Part<Grid>("GachaPanel").AllowDrop=false;
        Visible("StellaToolbar",false);
        Visible("StellaStatsBar",false);
        Visible("Gacha",false);
        Visible("GachaLanguage",false);
        Command("Refresh").ToolTip=L.T("刷新资料","更新","Refresh");
        Visible("GachaPools",false);
        Visible("GachaFallback",false);
        Visible("GachaPanel",false);
        Visible("GachaCount",false);
        arkAnalysisOpen=false;
        arkAnalysisRenderSeq++;
        ocrAnalysisOpen=false;
        ocrAnalysisRenderSeq++;
        Visible("GachaAnalysisBtn",false);
        Visible("GachaAnalysisScroll",false);
        Part<StackPanel>("GachaAnalysisRoot").Children.Clear();
        Visible("ListScroll",true);
        Part<Border>("Drawer").Width=488;
    }

    static string FileStamp(string path){
        try{
            var info=new FileInfo(path);
            return info.Exists?info.LastWriteTimeUtc.Ticks+":"+info.Length:null;
        }catch(Exception){return null;}
    }

    // Another process (or a manual import) changed the archive since we last read/wrote it: fold it in.
    void AbsorbExternalArkChanges(){
        if(check || arkArchive==null || arkArchive.Corrupted || String.IsNullOrEmpty(arkArchivePath))return;
        string stamp=FileStamp(arkArchivePath);
        if(stamp==null || stamp==arkArchiveStamp)return;
        var disk=ArkGachaStore.Load(arkArchivePath,arkArchiveUid);
        if(disk.Corrupted || disk.RecoveredFromBackup)return;
        ArkGachaStore.MergeArchiveInto(arkArchive,disk);
        arkArchiveStamp=stamp;
    }

    void EnsureArkArchive(string uid){
        if(check || String.IsNullOrWhiteSpace(uid))return;
        if(arkArchive!=null && String.Equals(arkArchiveUid,uid,StringComparison.Ordinal)){
            AbsorbExternalArkChanges();
            return;
        }
        arkArchiveUid=uid;
        arkArchivePath=ArkGachaStore.ArchivePath(uid);
        arkArchive=ArkGachaStore.Load(arkArchivePath,uid);
        arkArchiveStamp=arkArchive.RecoveredFromBackup?null:FileStamp(arkArchivePath);
        if(arkArchive.RecoveredFromBackup){
            string ignored;
            if(SaveArkArchiveSafe(out ignored))arkArchive.RecoveredFromBackup=false;
        }
    }

    bool SaveArkArchiveSafe(out string error){
        error=null;
        if(check || arkArchive==null || String.IsNullOrEmpty(arkArchivePath))return true;
        if(arkArchive.Corrupted){
            error=L.T("抽卡存档及备份均损坏，已禁止自动写入以保护现有文件。","ガチャ履歴とバックアップが破損しているため、保護のため書き込みを停止しました。","Archive and backup are both corrupted; saving is disabled to protect existing files.");
            return false;
        }
        try{
            AbsorbExternalArkChanges();
            ArkGachaStore.Save(arkArchivePath,arkArchive);
            arkArchiveStamp=FileStamp(arkArchivePath);
            return true;
        }catch(UnauthorizedAccessException){
            error=L.T("抽卡记录保存失败：缺少目录写入权限。","ガチャ履歴の保存に失敗しました：フォルダへの書き込み権限がありません。","Failed to save gacha archive: folder write permission denied.");
        }catch(IOException){
            error=L.T("抽卡记录保存失败：磁盘空间不足或文件被占用。","ガチャ履歴の保存に失敗しました：ディスク容量不足またはファイルが使用中です。","Failed to save gacha archive: disk full or file is in use.");
        }catch(Exception){
            error=L.T("抽卡记录保存失败，请检查启动器目录权限。","ガチャ履歴の保存に失敗しました。フォルダの権限を確認してください。","Failed to save gacha archive. Check launcher folder permissions.");
        }
        return false;
    }

    void ShowArkArchiveNotice(string message){
        if(String.IsNullOrEmpty(message))return;
        if(accountRail && section==AccountSection.Gacha && active!=null && active.accountKey=="ark")
            Feedback(message);
    }

    async void LoadGacha(string type,int index,bool refresh=false){
        if(!accountRail || active.accountKey!="ark" || selectedGame==null || selectedGame.key!="ark" ||
           (section!=AccountSection.Player && section!=AccountSection.Gacha) || index<1)return;
        var player=selectedGame;
        if(!check){
            EnsureArkArchive(player.uid);
            if(refresh){
                arkSyncToken++;
                arkSyncedPools.Clear();
            }
            if(!busy && !refresh && type!=null && GachaPools.Items.Count>0 && arkArchive!=null && !arkArchive.Corrupted){
                bool archivedOnly=arkServerPools!=null && !arkServerPools.Contains(type);
                var localRows=arkArchive.GetPool(type);
                if(archivedOnly || arkSyncedPools.Contains(type)){
                    section=AccountSection.Gacha;
                    gachaType=type;
                    gachaIndex=index;
                    GachaPools.ToolTip=gachaType;
                    if(arkAnalysisOpen){
                        Visible("GachaTable",false);
                        Visible("GachaPages",false);
                        Visible("GachaBlank",false);
                        Visible("GachaAnalysisScroll",true);
                        Part<ScrollViewer>("GachaAnalysisScroll").ScrollToTop();
                        RenderArkAnalysis();
                    }else{
                        RenderGacha(ArkGachaStore.BuildPage(type,localRows,index));
                    }
                    UpdateArkAnalysisButton();
                    return;
                }
            }
            if(type!=null && !arkSyncedPools.Contains(type))arkSyncToken++;
        }
        int request=++revision;
        if(busy && yostar!=null)yostar.CancelRead();
        busy=true;
        section=AccountSection.Gacha;
        gachaType=type;
        gachaIndex=index;
        Part<Border>("Drawer").Width=680;
        Command("Refresh").ToolTip=L.T("刷新抽卡记录，重新读取对照表","ガチャ履歴と対応表を再読み込み","Refresh gacha history and name table");
        Feedback("");
        AccountText("Title").Text=L.GachaTitle;
        AccountText("Summary").Text="UID  "+player.uid;
        Visible("Manage",false);
        Visible("ListScroll",false);
        Visible("Back",true);
        Visible("GachaPanel",true);
        Visible("GachaCount",false);
        Visible("GachaPages",false);
        Visible("GachaTable",false);
        Visible("GachaBlank",false);
        Visible("GachaAnalysisScroll",false);
        Visible("GachaAnalysisBtn",false);
        Visible("Loading",true);
        Command("Refresh").IsEnabled=false;
        GachaNumbers.Children.Clear();
        SetGachaDraws(null);
        if(type==null)Command("Back").Focus();

        // Share the login tab with the profile reader. A later pool, game or close wins.
        bool launchBgSync=false;
        string bgActivePool=null;
        List<GachaDraw> bgBaseline=null;
        GachaPage bgPage1=null;
        int bgToken=arkSyncToken;
        string pendingNotice=null;
        await accountRequests.WaitAsync();
        try {
            if(request!=revision || player!=selectedGame)return;
            if(refresh || operatorNames==null)LoadOperatorNames(OperatorFile);
            if(refresh || GachaPools.Items.Count==0){
                var catalog=check?new AccountData{menu=testGachaMenu}:await yostar.Read(AccountSection.GachaTypes,"ark");
                if(request!=revision || player!=selectedGame || section!=AccountSection.Gacha)return;
                if(catalog.error=="guest"){GachaExpired();return;}
                if(check){
                    SetGachaPools(catalog.menu,catalog.menu==null);
                }else{
                    arkServerPools=catalog.menu!=null?catalog.menu.types:null;
                    SetGachaPools(ArkGachaStore.MergePoolTypes(catalog.menu,arkArchive),catalog.menu==null);
                }
            }
            GachaPools.ToolTip=gachaType;
            if(check){
                var query=new GachaQuery{type=gachaType,index=gachaIndex};
                var data=TestGacha(query);
                if(request!=revision || player!=selectedGame || section!=AccountSection.Gacha)return;
                if(data.error=="guest")GachaExpired();
                else if(data.error!=null || data.gacha==null)GachaNotice(L.T("无法加载抽卡记录。","ガチャ履歴を読み込めませんでした。","Failed to load gacha history."),true);
                else RenderGacha(data.gacha);
                return;
            }

            if(arkArchive!=null && arkArchive.Corrupted){
                var liveData=await yostar.Read(AccountSection.Gacha,"ark",new GachaQuery{type=gachaType,index=gachaIndex});
                if(request!=revision || player!=selectedGame || section!=AccountSection.Gacha)return;
                if(liveData.error=="guest"){GachaExpired();return;}
                if(liveData.error!=null || liveData.gacha==null)
                    GachaNotice(L.T("无法加载抽卡记录。","ガチャ履歴を読み込めませんでした。","Failed to load gacha history."),true);
                else RenderGacha(liveData.gacha);
                pendingNotice=L.T("抽卡存档及备份均损坏，已禁止自动写入以保护现有文件。","ガチャ履歴とバックアップが破損しているため、保護のため書き込みを停止しました。","Archive and backup are both corrupted; saving is disabled to protect existing files.");
                return;
            }

            if(arkServerPools!=null && !arkServerPools.Contains(gachaType)){
                arkSyncedPools.Add(gachaType);
                RenderGacha(ArkGachaStore.BuildPage(gachaType,arkArchive.GetPool(gachaType),gachaIndex));
                launchBgSync=true;
                bgToken=arkSyncToken;
                return;
            }

            var page1Data=await yostar.Read(AccountSection.Gacha,"ark",new GachaQuery{type=gachaType,index=1});
            if(request!=revision || player!=selectedGame || section!=AccountSection.Gacha)return;
            if(page1Data.error=="guest"){GachaExpired();return;}
            if(page1Data.error!=null || page1Data.gacha==null){
                var cached=arkArchive.GetPool(gachaType);
                if(cached.Count>0)RenderGacha(ArkGachaStore.BuildPage(gachaType,cached,gachaIndex));
                else GachaNotice(L.T("无法加载抽卡记录。","ガチャ履歴を読み込めませんでした。","Failed to load gacha history."),true);
                return;
            }

            var baseline=arkArchive.GetPool(gachaType);
            bool wasComplete=arkArchive.IsComplete(gachaType);
            var page1Rows=(page1Data.gacha.rows??new GachaDraw[0]).ToList();
            int added,overlapLen;
            var merged=ArkGachaStore.MergePool(baseline,page1Rows,out added,out overlapLen);
            bool finishedPool=page1Data.gacha.Pages<=1 ||
                (ArkGachaStore.ReachedAnchor(baseline,overlapLen,wasComplete,page1Data.gacha.count,merged.Count) &&
                 !ArkGachaStore.NeedsBackfill(merged,page1Data.gacha.count));
            if(finishedPool){
                var prevCompleted=arkArchive.completedPools;
                arkArchive.pools[gachaType]=merged;
                if(page1Data.gacha.Pages<=1)arkArchive.MarkComplete(gachaType);
                string saveErr;
                if(SaveArkArchiveSafe(out saveErr)){
                    arkSyncedPools.Add(gachaType);
                }else{
                    arkArchive.completedPools=prevCompleted;
                    pendingNotice=saveErr;
                }
                RenderGacha(ArkGachaStore.BuildPage(gachaType,arkArchive.GetPool(gachaType),gachaIndex));
                launchBgSync=pendingNotice==null;
                bgToken=arkSyncToken;
            }else{
                // Keep existing baseline intact on disk until multi-page sync anchors or finishes to prevent middle gaps.
                if(gachaIndex==1){
                    RenderGacha(page1Data.gacha);
                }else{
                    var targetData=await yostar.Read(AccountSection.Gacha,"ark",new GachaQuery{type=gachaType,index=gachaIndex});
                    if(request!=revision || player!=selectedGame || section!=AccountSection.Gacha)return;
                    if(targetData.error=="guest"){GachaExpired();return;}
                    if(targetData.error==null && targetData.gacha!=null)RenderGacha(targetData.gacha);
                    else RenderGacha(page1Data.gacha);
                }
                launchBgSync=true;
                bgActivePool=gachaType;
                bgBaseline=baseline;
                bgPage1=page1Data.gacha;
                bgToken=arkSyncToken;
            }
        }catch(Exception){
            if(request==revision){
                var cached=!check && arkArchive!=null?arkArchive.GetPool(gachaType):null;
                if(cached!=null && cached.Count>0)RenderGacha(ArkGachaStore.BuildPage(gachaType,cached,gachaIndex));
                else GachaNotice(L.T("无法加载抽卡记录。","ガチャ履歴を読み込めませんでした。","Failed to load gacha history."),true);
            }
        }finally{
            accountRequests.Release();
            if(request==revision){
                busy=false;
                Visible("Loading",false);
                Command("Refresh").IsEnabled=true;
                UpdateArkAnalysisButton();
                ShowArkArchiveNotice(pendingNotice);
            }
        }
        if(launchBgSync && CanContinueArkSync(player.uid,bgToken))
            StartArkBackgroundSync(player.uid,bgActivePool,bgBaseline,bgPage1,bgToken);
    }

    bool CanContinueArkSync(string uid,int token){
        return !check && !closing && token==arkSyncToken && nickname!=null && yostar!=null &&
               arkArchive!=null && !arkArchive.Corrupted &&
               String.Equals(arkArchiveUid,uid,StringComparison.Ordinal);
    }

    void UpdateArkActiveView(string pool,List<GachaDraw> merged){
        if(!accountRail || section!=AccountSection.Gacha || active==null || active.accountKey!="ark" ||
           pool!=gachaType || busy || merged==null || merged.Count==0)return;
        if(arkAnalysisOpen){RenderArkAnalysis();return;}
        int totalPages=merged.Count<=0?1:1+(merged.Count-1)/GachaPage.Size;
        int expectedSlice=Math.Max(0,Math.Min(GachaPage.Size,merged.Count-(gachaIndex-1)*GachaPage.Size));
        if(GachaRows.Children.Count<expectedSlice){
            RenderGacha(ArkGachaStore.BuildPage(pool,merged,gachaIndex));
        }else{
            int first=(gachaIndex-1)*GachaPage.Size;
            AccountText("GachaCount").Text=FormatGachaCount(first,GachaRows.Children.Count,merged.Count);
            RenderGachaPages(totalPages);
        }
    }

    async void StartArkBackgroundSync(string uid,string activePool,List<GachaDraw> activeBaseline,GachaPage activePage1,int token){
        try{
            var queue=new List<string>();
            if(!String.IsNullOrEmpty(activePool) && activePage1!=null && !arkSyncedPools.Contains(activePool))
                queue.Add(activePool);
            if(arkServerPools!=null){
                foreach(string t in arkServerPools){
                    if(!String.IsNullOrEmpty(t) && !arkSyncedPools.Contains(t) && t!=activePool)queue.Add(t);
                }
            }
            foreach(string pool in queue){
                if(!CanContinueArkSync(uid,token))return;
                var originalBaseline=pool==activePool && activeBaseline!=null?activeBaseline:arkArchive.GetPool(pool);
                bool wasComplete=arkArchive.IsComplete(pool);
                for(int attempt=0;attempt<3;attempt++){
                    if(!CanContinueArkSync(uid,token))return;
                    List<GachaDraw> accumulated;
                    int startPage,lastPage,expectedCount;
                    if(attempt==0 && pool==activePool && activePage1!=null){
                        accumulated=(activePage1.rows??new GachaDraw[0]).Select(ArkGachaStore.Clone).ToList();
                        startPage=2;
                        lastPage=activePage1.Pages;
                        expectedCount=activePage1.count;
                    }else{
                        accumulated=new List<GachaDraw>();
                        startPage=1;
                        lastPage=1;
                        expectedCount=0;
                    }
                    bool drifted=false,poolDone=false;
                    int unsavedPages=0;
                    for(int p=startPage;p<=lastPage;p++){
                        await Task.Delay(320);
                        while((busy || mutating || (yostar!=null && yostar.IsOpen)) && CanContinueArkSync(uid,token))
                            await Task.Delay(300);
                        if(!CanContinueArkSync(uid,token))return;
                        AccountData pageRes=null;
                        await accountRequests.WaitAsync();
                        try{
                            if(!CanContinueArkSync(uid,token))return;
                            pageRes=await yostar.Read(AccountSection.Gacha,"ark",new GachaQuery{type=pool,index=p});
                        }finally{accountRequests.Release();}
                        if(!CanContinueArkSync(uid,token))return;
                        if(pageRes==null || pageRes.error=="guest")return;
                        if(pageRes.error!=null || pageRes.gacha==null){poolDone=true;break;}
                        if(p==1){
                            lastPage=pageRes.gacha.Pages;
                            expectedCount=pageRes.gacha.count;
                        }else if(pageRes.gacha.count!=expectedCount){
                            drifted=true;
                            break;
                        }
                        if(pageRes.gacha.rows!=null){
                            foreach(var row in pageRes.gacha.rows)accumulated.Add(ArkGachaStore.Clone(row));
                        }
                        int added,overlapLen;
                        var merged=ArkGachaStore.MergePool(originalBaseline,accumulated,out added,out overlapLen);
                        bool anchored=ArkGachaStore.ReachedAnchor(originalBaseline,overlapLen,wasComplete,expectedCount,merged.Count) &&
                                      !ArkGachaStore.NeedsBackfill(merged,expectedCount);
                        bool reachedEnd=p>=lastPage;
                        unsavedPages++;
                        if(anchored || reachedEnd){
                            var prevCompleted=arkArchive.completedPools;
                            arkArchive.pools[pool]=merged;
                            if(reachedEnd)arkArchive.MarkComplete(pool);
                            string saveErr;
                            if(SaveArkArchiveSafe(out saveErr)){
                                arkSyncedPools.Add(pool);
                                UpdateArkActiveView(pool,arkArchive.GetPool(pool));
                            }else{
                                arkArchive.completedPools=prevCompleted;
                                ShowArkArchiveNotice(saveErr);
                                return;
                            }
                            poolDone=true;
                            break;
                        }else if(originalBaseline.Count==0 && unsavedPages>=5){
                            arkArchive.pools[pool]=merged;
                            string saveErr;
                            if(!SaveArkArchiveSafe(out saveErr)){
                                ShowArkArchiveNotice(saveErr);
                                return;
                            }
                            unsavedPages=0;
                            UpdateArkActiveView(pool,arkArchive.GetPool(pool));
                        }
                    }
                    if(!drifted || poolDone)break;
                }
            }
        }catch(Exception){}
    }

    void GachaExpired(){
        ClearRows();
        SetNickname(null);
        Welcome(L.AccountGuest);
    }

    void GachaNotice(string message,bool retry){
        Visible("GachaTable",false);
        Visible("GachaPages",false);
        Visible("GachaBlank",true);
        Visible("GachaRetry",retry);
        AccountText("GachaNotice").Text=message;
    }

    void RenderGacha(GachaPage result){
        gachaIndex=result.index;
        if(arkAnalysisOpen){
            Visible("GachaTable",false);
            Visible("GachaPages",false);
            Visible("GachaBlank",false);
            Visible("GachaAnalysisScroll",true);
            RenderArkAnalysis();
            return;
        }
        int first=(gachaIndex-1)*GachaPage.Size;
        AccountText("GachaCount").Text=FormatGachaCount(first,result.rows.Length,result.count);
        Visible("GachaCount",true);
        if(result.count==0){GachaNotice(L.T("该卡池暂无抽卡记录。","このスカウトの履歴はありません。","No records in this banner."),false);return;}
        Visible("GachaBlank",false);
        SetGachaDraws(result.rows);
        Visible("GachaTable",true);
        Visible("GachaPages",true);
        RenderGachaPages(result.Pages);
    }

    void RenderGachaPages(int totalPages){
        GachaNumbers.Children.Clear();
        Command("GachaPrev").IsEnabled=gachaIndex>1;
        Command("GachaNext").IsEnabled=gachaIndex<totalPages;
        int lastPage=0;
        int start=Math.Max(1,Math.Min(gachaIndex-2,totalPages-4));
        foreach(int number in Enumerable.Range(start,Math.Min(5,totalPages)).Concat(new[]{1,totalPages}).Distinct().OrderBy(i=>i)){
            if(number>lastPage+1)GachaNumbers.Children.Add(RowText(" … ",12,"#ACACAC"));
            int destination=number;
            var chip=ButtonFor(number.ToString(),L.F("第 {0} 页","{0} ページ","Page {0}",number),()=>LoadGacha(gachaType,destination));
            chip.Padding=new Thickness(6,0,6,0);
            chip.MinWidth=chip.Height=32;
            chip.Margin=new Thickness(2,0,2,0);
            if(number==gachaIndex){
                chip.Foreground=Brushes.Black;
                chip.Background=BrushOf("#EEEEEE");
                chip.FontWeight=FontWeights.SemiBold;
                chip.Focusable=chip.IsHitTestVisible=false;
            }
            GachaNumbers.Children.Add(chip);
            lastPage=number;
        }
    }

    Border DrawRow(GachaDraw row){
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(226)});
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(164)});
        string tone=row.stars==6?"#FFDC38":row.stars==5?"#FFB45E":row.stars==4?"#CCABF6":"#C8C8CB";
        var line=new DockPanel{Margin=new Thickness(0,0,10,0)};
        var badge=RowText(row.stars>0?"★ "+row.stars:"—",12,tone);
        badge.TextAlignment=TextAlignment.Center;
        badge.FontWeight=FontWeights.SemiBold;
        line.Children.Add(new Border{Child=badge,Width=42,Height=24,CornerRadius=new CornerRadius(6),
            Background=BrushOf("#21"+tone.Substring(1)),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)});
        var name=RowText(DisplayName(row.name),14,row.stars>=5?tone:"#F3F3F3");
        name.ToolTip=row.name;
        name.FontWeight=FontWeights.SemiBold;
        line.Children.Add(name);
        grid.Children.Add(line);
        var pool=RowText(String.IsNullOrEmpty(row.pool)?"—":row.pool,13,"#D6D6DB");
        Grid.SetColumn(pool,1);
        grid.Children.Add(pool);
        var time=RowText(row.time,13,"#C6C6CC");
        time.FontFamily=new FontFamily("Segoe UI");
        time.TextAlignment=TextAlignment.Right;
        Grid.SetColumn(time,2);
        grid.Children.Add(time);
        return new Border{Child=grid,Padding=new Thickness(16,0,16,0),BorderThickness=new Thickness(0,1,0,0),
            BorderBrush=BrushOf("#373739")};
    }

    // Synthetic data for the launcher's offline --self-test only.
    GachaMenu testGachaMenu;
    static AccountData TestGacha(GachaQuery query){
        int slot=Array.IndexOf(GachaMenu.Fallback.types,query.type);
        if(slot<0)return AccountData.Failure();
        int count=new[]{5,0,94,30,0,0,0}[slot];
        int first=(query.index-1)*GachaPage.Size;
        var names=new[]{"フェン","クオーラ","アーミヤ","メランサ","エクシア","カーディ","ジェシカ","クルース","アズリウス","ビーグル"};
        var stars=new[]{3,4,5,3,6,3,4,3,5,3};
        var page=new GachaPage{type=query.type, index=query.index, count=count,
            rows=Enumerable.Range(first,Math.Min(GachaPage.Size,count-first)).Select(i=>new GachaDraw{
                name=names[i%10],stars=stars[i%10],pool=i%10<6?"テストスカウト A":"テストスカウト B",
                time=new DateTime(2026,12,1,18,30,0).AddMinutes(-i*3).ToString("yyyy-MM-dd HH:mm:ss")
            }).ToArray()};
        return page.Valid(query)?new AccountData{gacha=page}:AccountData.Failure();
    }

    TextBlock CheckDrawName(int index){
        var grid=(Grid)((Border)GachaRows.Children[index]).Child;
        return (TextBlock)((DockPanel)grid.Children[0]).Children[1];
    }

    void CheckGacha(){
        Store.Config.gachaChineseNames=new Settings().gachaChineseNames;
        testGachaMenu=new GachaMenu{defaultIndex=1,types=GachaMenu.Fallback.types.Take(4).ToArray()};
        AccountClick("Gacha");
        Snapshot("yostar-gacha-empty.png",1000,620);
        if(section!=AccountSection.Gacha || GachaPools.SelectedIndex!=1 || !IsOpen("GachaBlank") ||
           !IsOpen("GachaPools") || GachaPools.Items.Count!=4 || IsOpen("GachaFallback") ||
           IsOpen("GachaPages") || IsOpen("GachaRetry"))throw new Exception("Empty default pool");
        GachaPools.SelectedIndex=2;
        Snapshot("yostar-gacha.png",1392,758);
        CheckRail();
        if(GachaRows.Children.Count!=10 || !IsOpen("GachaTable") || Command("GachaPrev").IsEnabled ||
           !Command("GachaNext").IsEnabled || AccountText("GachaCount").Text!=FormatGachaCount(0,10,94))
            throw new Exception("First gacha page");
        if(!IsOpen("GachaAnalysisBtn"))throw new Exception("Missing gacha analysis button");
        arkAnalysisCompact=false;
        arkAnalysisShowFive=true;
        AccountClick("GachaAnalysisBtn");
        if(!arkAnalysisOpen || !IsOpen("GachaAnalysisScroll") || IsOpen("GachaTable") ||
           Part<StackPanel>("GachaAnalysisRoot").Children.Count<3)
            throw new Exception("Gacha analysis view failed to open");
        Snapshot("yostar-gacha-analysis.png",1392,758);
        arkAnalysisCompact=true;
        arkAnalysisShowFive=false;
        RenderArkAnalysis();
        Snapshot("yostar-gacha-analysis-compact.png",1392,758);
        arkAnalysisCompact=false;
        arkAnalysisShowFive=true;
        AccountClick("GachaAnalysisBtn");
        if(arkAnalysisOpen || IsOpen("GachaAnalysisScroll") || !IsOpen("GachaTable"))
            throw new Exception("Gacha analysis view failed to close");
        if(L.ShowGachaNameControls){
            string expectedLocalLabel=L.IsEn?"English":"中文";
            string expectedAmiya=L.IsEn?"Amiya":"阿米娅";
            string expectedExusiai=L.IsEn?"Exusiai":"能天使";
            string expectedFang=L.IsEn?"Fang":"芬";
            if(!IsOpen("GachaLanguage") || GachaJapanese.IsChecked!=true || CheckDrawName(2).Text!="アーミヤ" ||
               GachaChinese.Content as string!=expectedLocalLabel)
                throw new Exception("Default operator names must be Japanese");
            int previousRequest=revision;
            GachaChinese.IsChecked=true;
            Snapshot("yostar-gacha-cn.png",1000,620);
            if(!Store.Config.gachaChineseNames || CheckDrawName(2).Text!=expectedAmiya || CheckDrawName(4).Text!=expectedExusiai ||
               (string)CheckDrawName(2).ToolTip!="アーミヤ" || gachaDraws[2].name!="アーミヤ" ||
               DisplayName("未登録テスト")!="未登録テスト" || DisplayName("ﾌｪﾝ")!=expectedFang || revision!=previousRequest)
                throw new Exception("Local operator translation or fallback");
            AccountClick("GachaNext");
            AccountClick("Refresh");
            if(gachaIndex!=2 || GachaPools.SelectedIndex!=2 || CheckDrawName(0).Text!=expectedFang)
                throw new Exception("Gacha refresh changed selection");
            previousRequest=revision;
            GachaJapanese.IsChecked=true;
            if(revision!=previousRequest || gachaIndex!=2 || GachaPools.SelectedIndex!=2 ||
               CheckDrawName(0).Text!="フェン" || Store.Config.gachaChineseNames)
                throw new Exception("Language switch changed the page or pool");
        }else{
            if(IsOpen("GachaLanguage") || CheckDrawName(2).Text!="アーミヤ" || DisplayName("アーミヤ")!="アーミヤ")
                throw new Exception("Japanese mode must hide name switcher and keep Japanese names");
            AccountClick("GachaNext");
            AccountClick("Refresh");
            if(gachaIndex!=2 || GachaPools.SelectedIndex!=2 || CheckDrawName(0).Text!="フェン")
                throw new Exception("Gacha refresh changed selection");
        }
        GachaNumbers.Children.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Snapshot("yostar-gacha-last.png",1000,620);
        if(gachaIndex!=10 || GachaRows.Children.Count!=4 || Command("GachaNext").IsEnabled ||
           AccountText("GachaCount").Text!=FormatGachaCount(90,4,94))throw new Exception("Last gacha page");
        AccountClick("GachaPrev");
        if(gachaIndex!=9)throw new Exception("Previous gacha page");
        if(L.ShowGachaNameControls)GachaChinese.IsChecked=true;
        GachaPools.SelectedIndex=3;
        if(gachaIndex!=1 || GachaRows.Children.Count!=10 ||
           CheckDrawName(4).Text!=(L.ShowGachaNameControls?(L.IsEn?"Exusiai":"能天使"):"エクシア"))
            throw new Exception("Gacha pool change");
        GachaJapanese.IsChecked=true;
        AccountBack();
        if(section!=AccountSection.Player || !IsOpen("Gacha") || IsOpen("GachaPanel") ||
           IsOpen("GachaLanguage") || gachaDraws!=null)throw new Exception("Gacha back");
        testGachaMenu=null;
        AccountClick("Gacha");
        if(!IsOpen("GachaPools") || !IsOpen("GachaFallback") || GachaPools.Items.Count!=7 ||
           !GachaPools.IsEnabled || !GachaPools.IsHitTestVisible)throw new Exception("No picker after missing catalog");
        GachaPools.SelectedIndex=0;
        Snapshot("yostar-gacha-fallback.png",1000,620);
        if(GachaRows.Children.Count!=5 || !IsOpen("GachaTable"))throw new Exception("Cannot change fallback pool");
        testGachaMenu=new GachaMenu{defaultIndex=0,types=new[]{"新規スカウト","中堅スカウト"}};
        AccountClick("Refresh");
        if(!IsOpen("GachaRetry") || !IsOpen("GachaPools") || IsOpen("GachaFallback") ||
           GachaPools.Items.Count!=2 || gachaType!="新規スカウト")throw new Exception("Record failure hid current menu");
        GachaPools.SelectedIndex=1;
        if(IsOpen("GachaRetry") || gachaType!="中堅スカウト")throw new Exception("Cannot change pool after record error");
        testGachaMenu=null;
        AccountClick("Refresh");
        if(GachaPools.Items.Count!=2 || !IsOpen("GachaFallback") || GachaPools.SelectedIndex!=1)
            throw new Exception("Lost existing pool list during refresh");
        CheckAccountSwitch("MajSoul_JP","mj","DEMO-1002");
        if(section!=AccountSection.Player || IsOpen("Gacha") || IsOpen("GachaFallback") ||
           GachaPools.Items.Count!=0 || GachaRows.Children.Count!=0)
            throw new Exception("Gacha data visible in another game");
        CheckAccountSwitch("Arknights_JP","ark","DEMO-1003");
    }
 }
}
