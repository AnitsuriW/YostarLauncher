// Compile with -TestYostarId. Only synthetic pages in a fresh, isolated WebView2 profile.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

namespace YostarDesktop {
 internal sealed partial class Desktop {
    // Exercise the loaded template and actual items off screen, without moving the user's cursor.
    public async Task CheckGachaPicker(){
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.ShowActivated=window.ShowInTaskbar=false;
        window.Left=window.Top=-5000;
        window.Width=1000;
        window.Height=620;
        try{
            window.Show();
            await window.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Loaded);
            Select(Array.Find(games,g=>g.accountKey=="ark"));
            SetNickname("テスト");
            OpenAccount();
            AccountClick("Personal");
            AccountClick("Gacha");
            window.UpdateLayout();
            var box=GachaPools;
            var toggle=(ToggleButton)box.Template.FindName("Selector",box);
            var popup=(Popup)box.Template.FindName("PART_Popup",box);
            popup.Child.Opacity=0;
            var center=box.TranslatePoint(new Point(box.ActualWidth/2,box.ActualHeight/2),window);
            var hit=window.InputHitTest(center) as DependencyObject;
            if(!box.IsVisible || hit==null || (hit!=toggle && !toggle.IsAncestorOf(hit)))
                throw new Exception("Gacha selector cannot be reached");
            ((IToggleProvider)new ToggleButtonAutomationPeer(toggle).GetPattern(PatternInterface.Toggle)).Toggle();
            await window.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
            if(!box.IsDropDownOpen || !popup.IsOpen)throw new Exception("Gacha selector did not open");
            var item=(ComboBoxItem)box.ItemContainerGenerator.ContainerFromIndex(2);
            var point=item.TranslatePoint(new Point(item.ActualWidth/2,item.ActualHeight/2),popup.Child);
            hit=popup.Child.InputHitTest(point) as DependencyObject;
            if(hit==null || (hit!=item && !item.IsAncestorOf(hit)))throw new Exception("Gacha choice is covered");
            foreach(var action in new[]{Mouse.MouseDownEvent,Mouse.MouseUpEvent}){
                item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){
                    RoutedEvent=action});
            }
            if(box.SelectedIndex!=2 || box.IsDropDownOpen || gachaType!=GachaMenu.Fallback.types[2] ||
               GachaRows.Children.Count!=10)throw new Exception("Gacha item click did not load the chosen pool");
            int before=revision;
            foreach(var choice in new[]{GachaChinese,GachaJapanese}){
                window.UpdateLayout();
                var p=choice.TranslatePoint(new Point(choice.ActualWidth/2,choice.ActualHeight/2),window);
                hit=window.InputHitTest(p) as DependencyObject;
                if(!choice.IsVisible || !choice.IsEnabled || hit==null || (hit!=choice && !choice.IsAncestorOf(hit)))
                    throw new Exception("Name language switch is covered");
                var peer=new RadioButtonAutomationPeer(choice);
                ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)).Select();
                if(CheckDrawName(2).Text!=(choice==GachaChinese?"阿米娅":"アーミヤ") || revision!=before ||
                   box.SelectedIndex!=2)throw new Exception("Name language switch reloaded or changed the pool");
            }
            var sample=Path.Combine(Store.Profile,Guid.NewGuid().ToString("N")+".json");
            GachaChinese.IsChecked=true;
            try{
                LoadOperatorNames(sample);
                SetGachaDraws(gachaDraws);
                if(GachaChinese.IsEnabled || GachaJapanese.IsChecked!=true || CheckDrawName(0).Text!="フェン" ||
                   !Store.Config.gachaChineseNames)throw new Exception("Missing dictionary must retain Japanese names");
                File.WriteAllText(sample,@"{""a"":{""jp"":""フェン"",""cn"":""芬""},
                    ""b"":{""jp"":""フェン"",""cn"":""同名""},""c"":{""jp"":null,""cn"":""新干员""}}");
                LoadOperatorNames(sample);
                if(DisplayName("フェン")!="フェン")throw new Exception("Ambiguous operator name");
                Store.Save(sample,Store.Config);
                Store.Config=Store.Read<Settings>(sample);
                AccountClick("Refresh");
                if(GachaChinese.IsChecked!=true || CheckDrawName(0).Text!="芬")
                    throw new Exception("Saved name preference not restored");
                await CheckOperatorUpdate(sample);
            }finally{File.Delete(sample);}
        }finally{window.Close();}
    }

    static void CheckLocalization(){
        if(L.AppName!="Yostar Launcher" ||
           L.DetectFromName("zh-CN")!=UiLang.Zh || L.DetectFromName("zh-Hant-TW")!=UiLang.Zh ||
           L.DetectFromName("ja-JP")!=UiLang.Ja || L.DetectFromName("ja")!=UiLang.Ja ||
           L.DetectFromName("en-US")!=UiLang.En || L.DetectFromName("de-DE")!=UiLang.En ||
           L.DetectFromName("")!=UiLang.En)
            throw new Exception("Localization language detection mismatch");
        var previous=L.Current;
        try{
            L.Set(UiLang.Zh);
            if(!L.ShowGachaNameControls || !L.ShowGachaAnalysis || L.UpdateTableBtn!="更新对照表" || L.UpdateDictBtn!="更新词典")
                throw new Exception("Zh localization flags mismatch");
            L.Set(UiLang.En);
            string enFont=L.UiFont.Source;
            if(!L.ShowGachaNameControls || L.ShowGachaAnalysis || L.UpdateTableBtn!="Update Table" || L.UpdateDictBtn!="Update Dict" ||
               enFont.IndexOf("Meiryo",StringComparison.Ordinal)<0 ||
               enFont.IndexOf("Noto Sans JP",StringComparison.Ordinal)<0 ||
               enFont.IndexOf("Meiryo",StringComparison.Ordinal)>enFont.IndexOf("Yu Gothic UI",StringComparison.Ordinal) ||
               enFont.IndexOf("Microsoft YaHei",StringComparison.Ordinal)>=0)
                throw new Exception("En localization flags or font fallback mismatch: "+enFont);
            L.Set(UiLang.Ja);
            if(L.ShowGachaNameControls || L.ShowGachaAnalysis)
                throw new Exception("Ja localization flags mismatch");
        }finally{L.Set(previous);}
    }

    async Task CheckOperatorUpdate(string file){
        var keys=Store.Read<Dictionary<string,string>>(Path.Combine(Store.Root,"config","operator-keys.json"));
        var original=Store.Read<Dictionary<string,OperatorName>>(OperatorFile);
        var json=new JavaScriptSerializer();
        var release=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int version=1;
        nameUpdate=new OperatorUpdate(file,async url=>{
            await release.Task;
            string sha=version.ToString("x40");
            if(url.EndsWith("/data/.game-data-sha"))return Encoding.UTF8.GetBytes(sha+"\n");
            if(!url.Contains("/"+sha+"/"))throw new Exception("mixed versions");
            bool jp=url.Contains("/jp/");
            bool en=url.Contains("/en/");
            bool patch=url.EndsWith("/char_patch_table.json");
            var table=new Dictionary<string,object>();
            foreach(var pair in keys){
                if(patch!=(pair.Value=="amiya-guard" || pair.Value=="amiya-medic"))continue;
                var row=original[pair.Value];
                var name=jp?row.jp:(en?row.en:row.cn);
                if(name==null)continue;
                if(version==3 && jp && pair.Value=="fang")continue;
                if(!jp && !en && pair.Value=="fang")name="测试名字";
                table.Add(pair.Key,new{name=name,profession="PIONEER"});
            }
            if(!patch){
                table.Add("char_9998_unused",new{name="Trap",profession="TRAP"});
                if((!jp && !en) || version>=2)table.Add("char_9999_test",new{name=jp?"テスト":(en?"TestOp":"测试"),profession="CASTER"});
            }
            return Encoding.UTF8.GetBytes(patch?json.Serialize(new{patchChars=table}):json.Serialize(table));
        });
        if((System.Net.ServicePointManager.SecurityProtocol & System.Net.SecurityProtocolType.Tls12)==0)
            throw new Exception("OperatorUpdate must enable TLS 1.2");
        Store.Save(file,original);
        var saved=File.ReadAllText(file);
        int startRequest=revision,page=gachaIndex;
        string pool=gachaType;
        var button=Command("UpdateOperatorNames");
        try{
            AccountClick("UpdateOperatorNames");
            if(button.IsEnabled)throw new Exception("Update button must prevent duplicate requests");
            release.SetResult(true);
            await YostarId.Until(()=>button.IsEnabled,"operator update completion");
            var cnOnly=Store.Read<Dictionary<string,OperatorName>>(file);
            if(cnOnly.Count!=keys.Count+1 || cnOnly["9999-test"].jp!=null || cnOnly["9999-test"].en!=null || File.ReadAllText(file+".bak")!=saved ||
               revision!=startRequest || gachaIndex!=page || gachaType!=pool || CheckDrawName(0).Text!="测试名字")
                throw new Exception("Local table update did not preserve the record page");
            version=2;
            AccountClick("UpdateOperatorNames");
            await YostarId.Until(()=>button.IsEnabled,"operator release in JP");
            var v2=Store.Read<Dictionary<string,OperatorName>>(file);
            if(v2["9999-test"].jp!="テスト" || v2["9999-test"].en!="TestOp")
                throw new Exception("Missing newly released Japanese or English name");
            string good=File.ReadAllText(file);
            version=3;
            AccountClick("UpdateOperatorNames");
            await YostarId.Until(()=>button.IsEnabled,"reject incomplete operator table");
            if(File.ReadAllText(file)!=good || !AccountText("Feedback").Text.Contains("校验失败"))
                throw new Exception("Incomplete update replaced the working table");
        }finally{File.Delete(file+".bak");}
        CheckLocalization();
        CheckStellaOcrAndStore();
        CheckAzuproOcrAndCatalog();
        CheckTransferProgress();
        CheckArkGachaStore();
        CheckArkGachaAnalysis();
        CheckOcrGachaAnalysis();
        await CheckGameSunset();
        await CheckSelfUpdater();
        await CheckOfficialLauncherDownload();
        await CheckLauncherSetup();
        CheckInstallDialogAndButtons();
        await CheckUninstallSafetyAndFlow();
        CheckProviderFreshness();
        CheckPredownloadStateAndCache();
    }

    internal static void CheckDownloads(){
        CheckTransferProgress();
        CheckProviderFreshness();
        CheckPredownloadStateAndCache();
        string a=Guid.NewGuid().ToString("N"),b=Guid.NewGuid().ToString("N");
        using(var formal=new DownloadCoordinator(a,false,Environment.CurrentDirectory))
        using(var preload=new DownloadCoordinator(b,true,Environment.CurrentDirectory)){
            var start=new ProcessStartInfo("node","tests/test_download_coordinator.js "+a+" "+b){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            using(var proc=Process.Start(start)){
                if(!proc.WaitForExit(20000)){proc.Kill();throw new Exception("Coordinator timed out");}
                if(proc.ExitCode!=0)throw new Exception(proc.StandardError.ReadToEnd());
            }
        }
    }

    static void CheckPredownloadStateAndCache(){
        var schedule=new VersionSchedule();
        schedule.Complete(0,true,true,0);
        if(schedule.Due(119,true) || !schedule.Due(120,true) || schedule.Due(599,false) || !schedule.Due(600,false))
            throw new Exception("Version detection deadline mismatch");
        schedule.Complete(600,true,false,0);
        if(schedule.Next(false)!=660 || schedule.Due(659,true))throw new Exception("Single route retry deadline");
        schedule.Complete(660,true,false,200);
        if(schedule.Due(859,true) || !schedule.Due(860,false) || schedule.FormalFailures!=0)
            throw new Exception("Version backoff mismatch");
        schedule=new VersionSchedule();
        schedule.BeginRefresh(false,true);
        schedule.RequestFull();
        if(!schedule.Full)throw new Exception("F5 lost during news-only refresh");
        schedule.BeginRefresh(false,false);
        schedule.RequestFull();
        if(schedule.Full)throw new Exception("Duplicate full refresh");
        schedule.Complete(10,true,false,240);
        if(schedule.CanRestore(300))throw new Exception("Restored using stale preload");
        schedule.Complete(20,true,true,0);
        if(schedule.CanRestore(249) || !schedule.CanRestore(250))throw new Exception("Restore ignored server deadline");
        foreach(bool complete in new[]{true,false}){
            var runtime=new PredownloadRuntime{Status="failed",ErrorReason="plan_changed"};
            var record=new PredownloadGameRecord{paused=true};
            var target=new PreloadData{version="2.0",basis="p"};
            var ready=new PredownloadPlan{state="plan",version="2.0",basis="p",complete=complete,noDownloadRequired=!complete};
            if(!runtime.ApplyReadyPlan(ready,target,"folder",record) || runtime.Status!="completed" ||
               runtime.ErrorReason!=null || record.paused || !record.completionNotified || record.completedBasis!="p")
                throw new Exception("Ready plan left stale failure or pause state");
            ready.basis="changed";
            if(runtime.ApplyReadyPlan(ready,target,"folder",record))throw new Exception("Wrong plan identity");
        }
        schedule=new VersionSchedule();
        schedule.Complete(0,true,true,0);
        int polls=0;
        for(int now=15;now<=8*3600;now+=15)
            if(schedule.Due(now,false)){polls++;schedule.Complete(now,true,true,0);}
        if(polls!=48)throw new Exception("Unexpected eight-hour polling budget");
        var release=new VersionData{game_latest_version="1.10",game_lowest_version="1.9"};
        var busyGame=new Game();
        busyGame.Predownload.DialogPlans=1;
        if(!busyGame.MaintenanceBusy)throw new Exception("Pending plan must block maintenance");
        busyGame.Predownload.DialogPlans=0;
        busyGame.Predownload.PlanCalculating=true;
        if(!busyGame.MaintenanceBusy)throw new Exception("Restore plan not guarded");
        busyGame.Predownload.PlanCalculating=false;
        if(busyGame.MaintenanceBusy || release.Accepts(release,"3-beta.0") || !release.Required("invalid"))
            throw new Exception("Invalid installation accepted");
        var stale=new VersionData{game_latest_version="9.0"};
        if(schedule.Accept(stale,release,"1.9") || !schedule.Accept(stale,release,"1.9") ||
           schedule.Accept(stale,release,"2.0") || schedule.Accept(stale,release,"2.0"))
            throw new Exception("Rollback must be confirmed and respect local version");
        if(!Store.Newer("1.10","1.9") || Store.Newer("1.1.0","1.1") ||
           release.Accepts(new VersionData{game_latest_version="1.9"},"1.9") ||
           release.Accepts(new VersionData{game_latest_version="1.11",game_lowest_version="1.12"},"1.9") ||
           release.Required("1.9") || !release.Required("1.8") ||
           release.Offers(new PreloadData{version="1.10.0"},"1.9") ||
           !release.Offers(new PreloadData{version="1.11"},"1.9") ||
           release.Offers(new PreloadData{version="1.11"},"1.8"))
            throw new Exception("Formal release and preload state mismatch");
        string dirName=PredownloadStore.CacheDirName("1.1.0","prod/AZUPRO_JP/1.1.0");
        string expectedHex;
        using(var sha=System.Security.Cryptography.SHA256.Create()){
            var bytes=sha.ComputeHash(Encoding.UTF8.GetBytes("1.1.0\0prod/AZUPRO_JP/1.1.0"));
            expectedHex=BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant().Substring(0,16);
        }
        if(dirName!="v-1.1.0-"+expectedHex)
            throw new Exception("Unexpected Predownload CacheDirName: "+dirName);
        if(PredownloadStore.ClampSpeedLimit(0)!=1 || PredownloadStore.ClampSpeedLimit(500000)!=99999 || PredownloadStore.ClampSpeedLimit(2048)!=2048)
            throw new Exception("ClampSpeedLimit bounds check failed");

        string tmpRoot=Path.Combine(Path.GetTempPath(),Path.GetRandomFileName());
        try{
            string gameDir=Path.Combine(tmpRoot,"AZUPRO_JP");
            Directory.CreateDirectory(gameDir);
            var rec=new PredownloadGameRecord();
            if(!PredownloadStore.ShouldAutoPrompt(rec,gameDir,"1.1.0","prod/1.1.0","1.0.2","1.0.0",null))
                throw new Exception("Fresh target should auto-prompt");
            if(PredownloadStore.ShouldAutoPrompt(rec,gameDir,"1.1.0","prod/1.1.0","1.0.2","1.0.0","1.1.0"))
                throw new Exception("Already prompted in session must not re-prompt");
            if(PredownloadStore.ShouldAutoPrompt(rec,gameDir,"1.1.0","prod/1.1.0","1.0.2","1.0.5",null))
                throw new Exception("Force update must suppress predownload prompt");
            if(PredownloadStore.ShouldAutoPrompt(rec,gameDir,"1.0.2","prod/1.0.2","1.0.2","1.0.0",null))
                throw new Exception("Target <= local must not prompt");

            rec.SetIgnored("1.1.0",true);
            if(PredownloadStore.ShouldAutoPrompt(rec,gameDir,"1.1.0","prod/1.1.0","1.0.2","1.0.0",null))
                throw new Exception("Ignored version must not prompt");
            rec.SetIgnored("1.1.0",false);

            rec.MarkStarted("1.1.0");
            string cacheDir=PredownloadStore.CacheVersionDir(gameDir,"1.1.0","prod/1.1.0");
            Directory.CreateDirectory(cacheDir);
            if(PredownloadStore.ShouldAutoPrompt(rec,gameDir,"1.1.0","prod/1.1.0","1.0.2","1.0.0",null))
                throw new Exception("Started version with existing cache must not auto-prompt");

            if(PredownloadStore.DeleteCacheVersionSafe(gameDir,"1.1.0","prod/1.1.0") || !Directory.Exists(cacheDir))
                throw new Exception("Unowned cache without game ID must be preserved");
            Directory.Delete(cacheDir,false);
            if(!PredownloadStore.ShouldAutoPrompt(rec,gameDir,"1.1.0","prod/1.1.0","1.0.2","1.0.0",null))
                throw new Exception("Started version with missing cache dir should recover prompt");

            rec.completedVersion="1.1.0";
            rec.completedBasis="prod/1.1.0";
            if(PredownloadStore.ShouldAutoPrompt(rec,gameDir,"1.1.0","prod/1.1.0","1.0.2","1.0.0",null))
                throw new Exception("Completed version must not auto-prompt");

            rec.UnmarkStarted("1.1.0");
            rec.completedVersion=null;
            if(!PredownloadStore.ShouldAutoPrompt(rec,gameDir,"1.1.0","prod/1.1.0","1.0.2","1.0.0",null))
                throw new Exception("Cancelled version should re-prompt");

            string cfgFile=Path.Combine(tmpRoot,"predownload.json");
            var cfg=new PredownloadConfig{speedLimitEnabled=true,speedLimitKb=4096};
            cfg.games["AZUPRO_JP"]=rec;
            PredownloadStore.Save(cfg,cfgFile);
            var reloaded=PredownloadStore.Load(cfgFile);
            if(!reloaded.speedLimitEnabled || reloaded.speedLimitKb!=4096 || !reloaded.games.ContainsKey("AZUPRO_JP"))
                throw new Exception("PredownloadConfig round-trip failed");
            // Unowned cache without meta.json must be preserved.
            string oldBasisDir=PredownloadStore.CacheVersionDir(gameDir,"1.1.0","basis-a");
            Directory.CreateDirectory(oldBasisDir);
            rec.gameFolder=gameDir;
            rec.completedVersion="1.6.2";
            rec.paused=true;
            rec.pausedVersion="1.7.0";
            if(rec.ConsumeInstalled(gameDir,"1.5.12") || rec.ConsumeInstalled(tmpRoot,"1.6.4") ||
               !rec.ConsumeInstalled(gameDir,"1.6.4") || !rec.paused || rec.completedVersion!=null ||
               !Directory.Exists(oldBasisDir))
                throw new Exception("Release handoff lost future state or cache");
            // Ownership mismatch in meta.json must block deletion.
            string foreignDir=PredownloadStore.CacheVersionDir(gameDir,"1.2.0","basis-x");
            Directory.CreateDirectory(foreignDir);
            File.WriteAllText(Path.Combine(foreignDir,"meta.json"),"{\"id\":\"OTHER_GAME\",\"version\":\"1.2.0\",\"basis\":\"basis-x\"}");
            if(PredownloadStore.DeleteCacheVersionSafe(gameDir,"1.2.0","basis-x","AZUPRO_JP") || !Directory.Exists(foreignDir))
                throw new Exception("DeleteCacheVersionSafe deleted cache owned by another game");
            File.WriteAllText(Path.Combine(foreignDir,"meta.json"),"{\"id\":\"AZUPRO_JP\",\"version\":\"1.2.0\",\"basis\":\"basis-x\"}");
            if(!PredownloadStore.DeleteCacheVersionSafe(gameDir,"1.2.0","basis-x","AZUPRO_JP") || Directory.Exists(foreignDir))
                throw new Exception("DeleteCacheVersionSafe failed to delete owned cache");
            Directory.CreateDirectory(Path.Combine(cacheDir,"data"));
            Store.Save(Path.Combine(cacheDir,"meta.json"),new{id="AZUPRO_JP",version="1.1.0",basis="prod/1.1.0",
                manifestHash="abc",trustedPartials=new Dictionary<string,string>{{"owned.bin","abc"}}});
            var measured=new CleanupResult();
            string owned=Path.Combine(cacheDir,"data","owned.bin.tmp"), unknown=Path.Combine(cacheDir,"data","notes.tmp");
            File.WriteAllText(owned,"owned");
            File.WriteAllText(unknown,"keep");
            if(!PredownloadStore.DeleteCacheVersionSafe(gameDir,"1.1.0","prod/1.1.0","AZUPRO_JP",measured,true) ||
               measured.Bytes!=5 || !File.Exists(owned))throw new Exception("Cache preview changed files");
            if(PredownloadStore.DeleteCacheVersionSafe(gameDir,"1.1.0","prod/1.1.0","AZUPRO_JP") ||
               File.Exists(owned) || File.ReadAllText(unknown)!="keep")
                throw new Exception("Mixed cache cleanup must preserve unregistered files");
            // A changed config alone is insufficient evidence of an external install.
            var external=new Game{id="AZUPRO_JP",exe="FakeHandoffTester.exe",args=new string[0]};
            File.WriteAllText(Path.Combine(gameDir,external.exe),"test");
            Store.Save(Path.Combine(gameDir,"game-launcher-config.json"),new{tag=external.id,name=external.exe,version="1.2.0"});
            Store.Save(Path.Combine(gameDir,"manifest.json"),new{name=external.id,version="1.0.0",files=new[]{new{path=external.exe}}});
            File.WriteAllText(owned,"again");
            var early=PredownloadStore.Sweep(external,gameDir,"1.2.0");
            if(!early.Retry || !File.Exists(owned))throw new Exception("Changed config alone authorized cache removal");
            Store.Save(Path.Combine(gameDir,"manifest.json"),new{name=external.id,version="1.2.0",basis="prod",files=new[]{new{path=external.exe}}});
            string stage=Path.Combine(gameDir,".yostar-install");
            Directory.CreateDirectory(stage);
            var proof=new{id=external.id,root=gameDir,version="1.2.0",basis="prod",runId="commit",manifestHash=new string('a',64),state="done"};
            Store.Save(Path.Combine(stage,"imports.json"),proof);
            if(!Store.InstallPending(external,gameDir))throw new Exception("Uncommitted import ignored");
            Store.Save(Path.Combine(stage,"last-receipt.json"),proof);
            if(Store.InstallPending(external,gameDir))throw new Exception("Cleanup must not block play");
            File.Delete(Path.Combine(stage,"imports.json"));
            Store.Save(Path.Combine(stage,"owner.json"),external.id);
            if(Store.InstallPending(external,gameDir))throw new Exception("Committed owner stranded");
            Store.Save(Path.Combine(stage,"target.json"),new{id=external.id,runId="new",version="1.2.0",basis="prod",manifestHash=proof.manifestHash});
            if(!Store.InstallPending(external,gameDir))throw new Exception("Old receipt unlocked a new run");
            File.Delete(Path.Combine(stage,"target.json"));
            string manifestPath=Path.Combine(gameDir,"manifest.json"),originalManifest=File.ReadAllText(manifestPath);
            Store.Save(manifestPath,new{name="OTHER",version="1.2.0",files=new[]{new{path=external.exe}}});
            if(!Store.InstallPending(external,gameDir))throw new Exception("Accepted wrong manifest owner");
            File.WriteAllText(manifestPath,originalManifest);
            File.Delete(Path.Combine(stage,"owner.json"));
            Store.Save(Path.Combine(stage,"journal.json"),new{});
            if(!Store.InstallPending(external,gameDir))throw new Exception("Journal must block play");
            foreach(string name in new[]{"journal.json","last-receipt.json","imports.json"})File.Delete(Path.Combine(stage,name));
            var choices=PredownloadStore.ReviewCaches(gameDir,external.id);
            if(choices.Count!=1 || choices[0].Bytes!=5 || choices[0].Basis!="prod/1.1.0" || !File.Exists(unknown))
                throw new Exception("Manual preview included unowned bytes");
            using(var locked=File.Open(Path.Combine(cacheDir,"meta.json"),FileMode.Open,FileAccess.Read,FileShare.None)){
                if(!PredownloadStore.Sweep(external,gameDir,"1.2.0").Retry || !File.Exists(owned))
                    throw new Exception("Busy cache metadata not deferred");
            }
            using(var locked=File.Open(owned,FileMode.Open,FileAccess.Read,FileShare.None)){
                if(!PredownloadStore.Sweep(external,gameDir,"1.2.0").Retry)throw new Exception("Locked file not deferred");
            }
            var sweep=PredownloadStore.Sweep(external,gameDir,"1.2.0");
            if(sweep.Bytes!=5 || File.Exists(owned) || !File.Exists(unknown) ||
               PredownloadStore.Sweep(external,gameDir,"1.2.0").Bytes!=0)
                throw new Exception("External update cleanup not idempotent");
            // Diagnostic sanitization redacts user profile path and query strings.
            string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string sanitized=DownloadDiagnostics.Sanitize("err at "+home+"\\secret https://cdn.example.com/a.bin?token=xyz123&sig=abc");
            if(sanitized.IndexOf("token=xyz123",StringComparison.OrdinalIgnoreCase)>=0 ||
               (!String.IsNullOrEmpty(home) && sanitized.IndexOf(home,StringComparison.OrdinalIgnoreCase)>=0))
                throw new Exception("DownloadDiagnostics.Sanitize leaked sensitive data: "+sanitized);
            sanitized=DownloadDiagnostics.Sanitize(@"token=secret1 account=secret2 Bearer secret3 D:\games\private");
            if(sanitized.Contains("secret") || sanitized.Contains("private"))
                throw new Exception("Download diagnostic contains credentials or a full path");
            // Directory lock prevents concurrent acquisition on normalized path.
            string oldProfile=Store.Profile;
            Store.Profile=tmpRoot;
            try{
                using(var lk1=Store.AcquireDirectoryLock(gameDir)){
                    if(lk1==null)throw new Exception("First AcquireDirectoryLock failed");
                    var lk2=Store.AcquireDirectoryLock(gameDir+"\\");
                    if(lk2!=null){lk2.Dispose();throw new Exception("Second AcquireDirectoryLock should have failed");}
                }
                using(var lk3=Store.AcquireDirectoryLock(gameDir)){
                    if(lk3==null)throw new Exception("AcquireDirectoryLock after dispose failed");
                }
            }finally{Store.Profile=oldProfile;}
            PredownloadStore.Load();
        }finally{
            try{if(Directory.Exists(tmpRoot))Directory.Delete(tmpRoot,true);}catch{}
        }
    }

    static void CheckProviderFreshness(){
        string expectedHash=Store.ComputeProviderScriptHash(Store.Root);
        if(String.IsNullOrEmpty(expectedHash) || expectedHash.Length!=64 ||
           !expectedHash.All(c=>(c>='0' && c<='9') || (c>='a' && c<='f')))
            throw new Exception("ComputeProviderScriptHash returned invalid SHA-256 hex: "+expectedHash);
        string tmpDir=Path.Combine(Path.GetTempPath(),"yostar-provider-test-"+Guid.NewGuid().ToString("N"));
        try{
            Directory.CreateDirectory(tmpDir);
            string asarPath=Path.Combine(tmpDir,"app.asar");
            string displayPath=Path.Combine(tmpDir,"display.js");
            string pkgPath=Path.Combine(tmpDir,"package.json");
            File.WriteAllBytes(asarPath,new byte[]{1,2,3,4,5,6,7,8});
            File.WriteAllText(displayPath,"// display");
            foreach(string req in new[]{"index.js","download-core.js","install.js","predownload.js"})
                File.WriteAllText(Path.Combine(tmpDir,req),"// "+req);
            var asarInfo=new FileInfo(asarPath);
            long mtime=(long)Math.Floor((asarInfo.LastWriteTimeUtc-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds);

            Store.Save(pkgPath,new{name="test",version="1.9.2",main="out/main/index.js"});
            if(Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                throw new Exception("Legacy package.json without yostarProvider must be stale");

            Store.Save(pkgPath,new ProviderPackage{version="1.9.2",yostarProvider=new ProviderMeta{
                schema=Store.ProviderSchemaVersion-1,sourceSize=asarInfo.Length,sourceMtime=mtime,scriptHash=expectedHash}});
            if(Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                throw new Exception("Mismatched provider schema must be stale");

            Store.Save(pkgPath,new ProviderPackage{version="1.9.2",yostarProvider=new ProviderMeta{
                schema=Store.ProviderSchemaVersion,sourceSize=asarInfo.Length+1,sourceMtime=mtime,scriptHash=expectedHash}});
            if(Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                throw new Exception("Mismatched sourceSize must be stale");

            Store.Save(pkgPath,new ProviderPackage{version="1.9.2",yostarProvider=new ProviderMeta{
                schema=Store.ProviderSchemaVersion,sourceSize=asarInfo.Length,sourceMtime=mtime-1,scriptHash=expectedHash}});
            if(Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                throw new Exception("Mismatched sourceMtime must be stale");

            Store.Save(pkgPath,new ProviderPackage{version="1.9.2",yostarProvider=new ProviderMeta{
                schema=Store.ProviderSchemaVersion,sourceSize=asarInfo.Length,sourceMtime=mtime,scriptHash=new string('0',64)}});
            if(Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                throw new Exception("Mismatched scriptHash must be stale");

            Store.Save(pkgPath,new ProviderPackage{version="1.9.2",yostarProvider=new ProviderMeta{
                schema=Store.ProviderSchemaVersion,sourceSize=asarInfo.Length,sourceMtime=mtime,scriptHash=expectedHash,
                chunks=new[]{"chunk.js"}}});
            if(Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                throw new Exception("Missing provider chunk must prevent use");
            File.WriteAllText(Path.Combine(tmpDir,"chunk.js"),"// chunk");
            if(!Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                throw new Exception("Fresh matching provider metadata should be up to date");
            File.WriteAllText(pkgPath+".new","pending");
            if(Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                throw new Exception("Pending provider switch must prevent use");
            File.Delete(pkgPath+".new");

            foreach(string req in new[]{"index.js","download-core.js","install.js","predownload.js"}){
                string reqPath=Path.Combine(tmpDir,req);
                File.Delete(reqPath);
                if(Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                    throw new Exception("Provider missing "+req+" must be stale");
                File.WriteAllText(reqPath,"// "+req);
                if(!Store.IsProviderUpToDate(pkgPath,displayPath,asarPath,Store.Root))
                    throw new Exception("Restored provider after "+req+" should be up to date");
            }
        }finally{
            try{if(Directory.Exists(tmpDir))Directory.Delete(tmpDir,true);}catch{}
        }
    }

    static void CheckStellaOcrAndStore(){
        var catalog=StellaCatalog.Load(Path.Combine(Store.Root,"dicts","stella-i18n.json"));
        if(catalog.Items.Count<150 || catalog.Storages.Count<6 || catalog.Banners.Count<40)
            throw new Exception("Bundled stella-i18n.json incomplete");
        if(catalog.MatchItem("長開","disc",3).jp!="長閑" ||
           catalog.MatchItem("死出の第踏会","disc",3).jp!="死出の舞踏会" ||
           catalog.MatchItem("間に消える","disc",3).jp!="闇に消える" ||
           catalog.MatchItem("窘煙","disc",3).jp!="寒煙" ||
           catalog.MatchItem("カエデ","character",5).cn!="枫")
            throw new Exception("Stella fuzzy item matching failed");
        if(catalog.MatchStorage("巡遊者ビックアッブガチャ").id!="1" ||
           catalog.MatchStorage("ロスレコビックアッブガチャ").id!="3" ||
           catalog.MatchBanner("杯に浮かぶ笑顔は西色","1")!="杯に浮かぶ笑顔は茜色" ||
           catalog.MatchBanner("アイウイルロックユー","3")!="アイウィルロックユー")
            throw new Exception("Stella storage/banner matching failed");
        if(catalog.DisplayItem("ナズナ(聖夜)","",true,false)!="小禾（圣夜）" ||
           catalog.DisplayItem("ナズナ(聖夜)","",true,true)!="Snowish Nazuna" ||
           catalog.DisplayItem("ナズナ(聖夜)","",false)!="ナズナ（聖夜）" ||
           catalog.ResolveId("","ナズナ(聖夜)")!="c166" ||
           catalog.DisplayStorage("1",true,true)!="Limited Trekker Banner" ||
           catalog.DisplayBanner("巡遊者求ム!",true,false)!="星塔漫途" ||
           catalog.DisplayBanner("巡遊者求ム!",true,true)!="Boss's Regulars")
            throw new Exception("Stella normalized width/punctuation lookup failed");
        var arkEn=OperatorName.Load(Path.Combine(Store.Root,"dicts","arknights-i18n.json"),true);
        if(arkEn["アーミヤ"]!="Amiya" || arkEn["エクシア"]!="Exusiai" || arkEn["フェン"]!="Fang")
            throw new Exception("Arknights English operator dictionary lookup failed");
        foreach(string btnFile in new[]{"start-zh.png","start-hover-zh.png","start-en.png","start-hover-en.png"}){
            string full=Path.Combine(Store.Root,"assets","StellaSora_JP",btnFile);
            if(!File.Exists(full))throw new Exception("Missing localized Stella button: "+btnFile);
            var bmp=Store.Image(full);
            if(bmp.PixelWidth!=264 || bmp.PixelHeight!=72)
                throw new Exception("Unexpected dimensions for "+btnFile+": "+bmp.PixelWidth+"x"+bmp.PixelHeight);
        }
        string msEnBtn=Path.Combine(Store.Root,"assets","MajSoul_JP","start-en.png");
        if(!File.Exists(msEnBtn))throw new Exception("Missing localized MajSoul EN button");
        var msEnBmp=Store.Image(msEnBtn);
        if(msEnBmp.PixelWidth!=516 || msEnBmp.PixelHeight!=184)
            throw new Exception("Unexpected dimensions for MajSoul start-en.png: "+msEnBmp.PixelWidth+"x"+msEnBmp.PixelHeight);
        foreach(string btnFile in new[]{"start-en.png","start-hover-en.png"}){
            string full=Path.Combine(Store.Root,"assets","Arknights_JP",btnFile);
            if(!File.Exists(full))throw new Exception("Missing localized Arknights EN button: "+btnFile);
            var bmp=Store.Image(full);
            if(bmp.PixelWidth!=264 || bmp.PixelHeight!=72)
                throw new Exception("Unexpected dimensions for Arknights "+btnFile+": "+bmp.PixelWidth+"x"+bmp.PixelHeight);
        }
        var missingIdSample=new[]{new StellaDraw{id="",type="character",name="ナズナ(聖夜)",stars=5,up=true,banner="聖夜を照らす甘い灯火",time="2026/12/22 17:37"}};
        var missingIdAnalysis=OcrGachaAnalyzer.Analyze(false,"1",160,missingIdSample,
            (id,jp)=>catalog.ResolveIcon(id,jp),
            (id,jp)=>catalog.ResolveId(id,jp));
        if(missingIdAnalysis.banners.Count!=1 || missingIdAnalysis.banners[0].fiveStars.Count!=1 ||
           missingIdAnalysis.banners[0].fiveStars[0].avatarKey!="nova:c166")
            throw new Exception("OcrGachaAnalyzer failed to resolve avatarKey from normalized name when id is empty");
        int pg,tot;
        if(StellaOcr.ParseTime("2026/12/1104:54")!="2026/12/11 04:54" ||
           StellaOcr.ParseTime("2026′12ー08 05:08")!="2026/12/08 05:08" ||
           StellaOcr.ParseTime("2O26/10/20 17:34")!="2026/10/20 17:34" ||
           !StellaOcr.ParsePageStrict("1/74",out pg,out tot) || pg!=1 || tot!=74 ||
           !StellaOcr.ParsePageStrict("47ー74",out pg,out tot) || pg!=47 || tot!=74 ||
           StellaOcr.ParsePageStrict("31卩4",out pg,out tot) ||
           !StellaOcr.ParsePage("2ノ74",out pg,out tot) || pg!=2 || tot!=74 ||
           !StellaOcr.ParsePage("63卩4",out pg,out tot) || pg!=63 || tot!=74 ||
           !StellaOcr.ParsePage("63174",out pg,out tot,74) || pg!=63 || tot!=74 ||
           StellaOcr.ParsePage("99/10",out pg,out tot))
            throw new Exception("Stella time/page parsing failed");

        Func<string,string,int,bool,StellaDraw> mk=(name,time,stars,up)=>new StellaDraw{
            name=name,type=stars>=4?"character":"disc",banner="杯に浮かぶ笑顔は茜色",time=time,storage="1",stars=stars,up=up
        };
        var baseArchive=new StellaArchive{uid="TEST"};
        baseArchive.pools["1"]=new List<StellaDraw>{
            mk("薄暮","2026/12/11 04:54",3,false),
            mk("カエデ","2026/12/11 04:54",5,false),
            mk("幸運の光","2026/12/11 04:54",3,false),
            mk("カエデ","2026/12/10 04:00",5,true)
        };
        var session=new StellaCaptureSession(baseArchive);
        session.RecordPage(new StellaPageResult{storage="1",page=1,totalPages=3,rows=new List<StellaDraw>{
            mk("死出の舞踏会","2026/12/12 10:00",3,false),
            mk("風に乗って","2026/12/12 10:00",3,false)
        }});
        session.RecordPage(new StellaPageResult{storage="1",page=3,totalPages=3,rows=new List<StellaDraw>{
            mk("カエデ","2026/12/11 04:54",5,false)
        }});
        // Monotonicity guard must reject an older page misread as an earlier page number or overwriting page 1.
        string rejectReason;
        if(session.CanAcceptPage(new StellaPageResult{storage="1",page=2,totalPages=3,rows=new List<StellaDraw>{
            mk("甘露","2026/08/02 06:00",3,false)
        }},out rejectReason))throw new Exception("Monotonicity guard failed to reject out-of-order page");
        if(session.CanAcceptPage(new StellaPageResult{storage="1",page=1,totalPages=3,rows=new List<StellaDraw>{
            mk("甘露","2026/12/12 10:00",3,false),
            mk("薄暮","2026/12/12 10:00",3,false)
        }},out rejectReason))throw new Exception("No-overwrite guard failed to reject conflicting page 1");
        var missing=session.MissingPages("1");
        if(missing.Count!=1 || missing[0]!=2)throw new Exception("Missing page tracker failed");
        session.RecordPage(new StellaPageResult{storage="1",page=2,totalPages=3,rows=new List<StellaDraw>{
            mk("薄暮","2026/12/11 04:54",3,false)
        }});
        if(session.MissingPages("1").Count!=0)throw new Exception("Missing page did not clear");
        int added;
        var merged=StellaGachaStore.MergePool(session.Baseline("1"),session.OrderedRows("1"),out added);
        if(added!=2 || merged.Count!=6 || merged[0].name!="死出の舞踏会" || merged[5].up!=true)
            throw new Exception("Overlap merge failed: count="+merged.Count+" added="+added);
        int dupAdded;
        var again=StellaGachaStore.MergePool(merged,new List<StellaDraw>{merged[2],merged[3]},out dupAdded);
        if(dupAdded!=0 || again.Count!=6)throw new Exception("Sub-slice re-scan duplicated records");
        // Verify local middle-gap splice (e.g. scanning pages 54 -> 55 -> 56 inserts missing page 55 cleanly).
        var p54=Enumerable.Range(0,5).Select(i=>mk("強靭","2026/10/20 17:35",3,false)).ToList();
        p54[1]=mk("アンズ","2026/10/20 17:35",4,false);
        var p55=new List<StellaDraw>{mk("儚雲","2026/10/20 17:34",3,false),mk("朝靄","2026/10/20 17:34",3,false),
            mk("シア","2026/10/20 17:34",5,false),mk("ラール","2026/10/20 17:34",4,false),mk("希望","2026/10/20 17:34",3,false)};
        var p56=Enumerable.Range(0,5).Select(i=>mk("薄暮","2026/10/20 17:34",3,false)).ToList();
        p56[4]=mk("敵役たちの日常","2026/10/20 17:34",3,false);
        var withGap=p54.Concat(p56).ToList();
        var patch=p54.Concat(p55).Concat(p56).ToList();
        int patchAdded;
        var spliced=StellaGachaStore.MergePool(withGap,patch,out patchAdded);
        if(patchAdded!=5 || spliced.Count!=15 || spliced[7].name!="シア")
            throw new Exception("Local middle-gap splice failed: count="+spliced.Count+" added="+patchAdded);
        var stats=StellaGachaStore.ComputeStats(merged,160);
        if(stats.total!=6 || stats.fiveStars!=2 || stats.sinceAnyFive!=3 || stats.sinceUpFive!=5)
            throw new Exception("Dual-track pity calculation failed");

        string tmpJson=Path.Combine(Store.Profile,"stella-test-"+Guid.NewGuid().ToString("N")+".json");
        string tmpImport=Path.Combine(Store.Profile,"stella-ssgacha-"+Guid.NewGuid().ToString("N")+".json");
        try{
            baseArchive.pools["1"]=merged;
            StellaGachaStore.Save(tmpJson,baseArchive);
            var loaded=StellaGachaStore.Load(tmpJson,"TEST");
            if(loaded.pools["1"].Count!=6)throw new Exception("Archive save/load mismatch");
            File.WriteAllText(tmpImport,@"{""regions"":{""jp"":{""history"":[{""storageId"":3,""time"":1797000000,""ids"":[212005]}]}}}");
            int impAdded=StellaGachaStore.ImportJson(tmpImport,loaded,catalog);
            if(impAdded!=1 || loaded.pools["3"][0].name!="情熱ステップ")
                throw new Exception("ssgacha JSON import failed");
        }finally{File.Delete(tmpJson);File.Delete(tmpImport);}
    }

    static void CheckAzuproOcrAndCatalog(){
        var catalog=StellaCatalog.Load(Path.Combine(Store.Root,"dicts","azupro-i18n.json"),StellaCatalog.AzuproDefaultStorages);
        if(catalog.Items.Count<90 || catalog.Storages.Count!=5 || catalog.Banners.Count<5)
            throw new Exception("Bundled azupro-i18n.json incomplete");
        if(catalog.MatchItem("塗山小玉","character",5).id!="h101010" ||
           catalog.MatchItem("メイドの羽休め","anima",4).id!="a10130" ||
           catalog.MatchItem("リリィ","character",4).id!="h102001")
            throw new Exception("Azupro catalog item matching failed");
        if(catalog.HasLocalizedNames(true) || !catalog.HasLocalizedNames(false) ||
           catalog.DisplayStorage("1",true,true)!="星弦の観測" ||
           catalog.DisplayItem("塗山小玉","h101010",true,true)!="塗山小玉" ||
           catalog.DisplayItem("花ノ舞","a10122",true,true)!="花ノ舞")
            throw new Exception("Azupro must not ship unofficial English names and must fall back to Japanese");
        if(catalog.MatchStorage("星弦の観測").id!="1" ||
           catalog.MatchStorage("絆心の観測").id!="2" ||
           catalog.MatchStorage("始源の観測").id!="8" ||
           catalog.MatchStorage("恒常観測").id!="9" ||
           catalog.MatchStorage("恒序観測").id!="10" ||
           catalog.MatchStorage("恒常").id!="9" ||
           catalog.MatchStorage("恒序").id!="10")
            throw new Exception("Azupro storage disambiguation failed");
        if(catalog.MatchBanner("桃花の契り","1")!="桃花の契り" ||
           catalog.MatchBanner("花霞を胸に","2")!="花霞を胸に")
            throw new Exception("Azupro banner match failed");
        int stars;
        string parsedName=AzuproOcr.ParseNameAndStars("塗山小玉(★5)",out stars);
        if(parsedName!="塗山小玉" || stars!=5)
            throw new Exception("Azupro ParseNameAndStars failed: "+parsedName+"/"+stars);
        if(AzuproOcr.ParseNameAndStars("花ノ舞（★5）",out stars)!="花ノ舞" || stars!=5)
            throw new Exception("Azupro full-width ParseNameAndStars failed");
        if(AzuproOcr.ParseTime("2O26-12-01 O9:02")!="2026-12-01 09:02" ||
           AzuproOcr.ParseTime("2026-11-26 19:19")!="2026-11-26 19:19")
            throw new Exception("Azupro ParseTime normalization failed");
        string azPath=StellaGachaStore.ArchivePath("AZUPRO_JP","DEMO-1005");
        string stPath=StellaGachaStore.ArchivePath("StellaSora_JP","DEMO-1000");
        if(!azPath.Contains("AZUPRO_JP") || !stPath.Contains("StellaSora_JP"))
            throw new Exception("Game archive path routing mismatch");
        int pg,tot;
        if(!AzuproOcr.ParseLeveledPair("Page1（）/14",false,true,true,out pg,out tot) || pg!=10 || tot!=14 ||
           !AzuproOcr.ParseLeveledPair("Page1]/14",false,true,true,out pg,out tot) || pg!=11 || tot!=14 ||
           !AzuproOcr.ParseLeveledPair("Page1ー/14",false,true,true,out pg,out tot) || pg!=11 || tot!=14 ||
           !AzuproOcr.ParseLeveledPair("Page8/J4",false,false,true,out pg,out tot) || pg!=8 || tot!=14 ||
           !AzuproOcr.ParseLeveledPair("Page]/12",true,false,true,out pg,out tot) || pg!=1 || tot!=12 ||
           !AzuproOcr.ParseLeveledPair("Page3/i2",false,false,true,out pg,out tot) || pg!=3 || tot!=12 ||
           !AzuproOcr.ParseLeveledPair("Page5／i2",false,false,true,out pg,out tot) || pg!=5 || tot!=12 ||
           AzuproOcr.ParseLeveledPair("Page23/3",false,true,true,out pg,out tot) ||
           AzuproOcr.ParseLeveledPair("Page1/14",false,true,true,out pg,out tot) ||
           AzuproOcr.ParseLeveledPair("Page1/1",false,false,true,out pg,out tot))
            throw new Exception("Azupro ParseLeveledPair normalization or width guard failed");
        if(catalog.MatchBanner("焔心を秘めし刀","1")!="焔心を秘めし刀" ||
           catalog.MatchBanner("月下の契り","1")!="月下の契り")
            throw new Exception("Azupro new banner name was overwritten by fuzzy matching");
        using(var pillBmp=new System.Drawing.Bitmap(1024,599)){
            using(var g=System.Drawing.Graphics.FromImage(pillBmp)){
                g.Clear(System.Drawing.Color.FromArgb(240,240,240));
                using(var dark=new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(48,50,54)))
                using(var ink=new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(55,55,58))){
                    // Selected dark pill with white text strokes running horizontally across its middle rows.
                    g.FillRectangle(dark,145,227,92,23);
                    g.FillRectangle(System.Drawing.Brushes.White,156,234,70,9);
                    // Unselected thin dark text elsewhere in sidebar.
                    g.FillRectangle(ink,165,268,52,5);
                }
            }
            var pill=AzuproOcr.FindActiveSidebarPill(pillBmp,new System.Drawing.Rectangle(262,245,597,17));
            if(pill.IsEmpty || pill.Y>227 || pill.Bottom<250)
                throw new Exception("Azupro FindActiveSidebarPill failed across white text rows: "+pill);
        }
    }

    static void CheckTransferProgress(){
        if(Transfer.FormatBytes(0)!="0 B" || Transfer.FormatBytes(512)!="512 B" ||
           Transfer.FormatBytes(1536)!="1.5 KB" || Transfer.FormatBytes(56623104L)!="54 MB" ||
           Transfer.FormatBytes(22655952486L)!="21.1 GB" || Transfer.FormatBytes(1556925645L)!="1.45 GB")
            throw new Exception("Transfer.FormatBytes mismatch");
        if(Transfer.FormatSpeed(0)!="-- MB/s" || Transfer.FormatSpeed(10485760.0)!="10 MB/s" ||
           Transfer.FormatSpeed(524288.0)!="512 KB/s")
            throw new Exception("Transfer.FormatSpeed mismatch");
        if(Transfer.FormatEta(null)!="--:--:--" || Transfer.FormatEta(2161.0)!="00:36:01")
            throw new Exception("Transfer.FormatEta mismatch");
        var tracker=new TransferSpeedTracker();
        var t1=new Transfer{state="downloading",percent=5,received=52428800L,total=1073741824L};
        tracker.Update(t1,0.0);
        if(t1.BytesPerSec!=0.0)throw new Exception("First resumed sample must not produce speed spike");
        var t2=new Transfer{state="downloading",percent=7,received=73400320L,total=1073741824L};
        tracker.Update(t2,2.0);
        if(Math.Abs(t2.BytesPerSec-10485760.0)>1024.0 || !t2.RemainingSeconds.HasValue || t2.RemainingSeconds.Value<=0.0)
            throw new Exception("TransferSpeedTracker speed/ETA calculation failed");
        var t3=new Transfer{state="installing",percent=0};
        tracker.Update(t3,3.0);
        if(t3.total!=1073741824L || t3.received!=1073741824L || t3.percent!=100 || t3.Ratio!=1.0 || t3.BytesPerSec!=0.0)
            throw new Exception("Installing state transition failed");
        var partial=new Transfer{state="downloading",received=60,total=100,networkBytes=0};
        tracker.Update(partial,4);
        partial.received=90;
        partial.networkBytes=10;
        tracker.Update(partial,5);
        if(partial.BytesPerSec!=10)throw new Exception("Cached bytes counted as network input");
        partial.received=80;
        partial.networkBytes=20;
        tracker.Update(partial,6);
        if(partial.BytesPerSec!=0)throw new Exception("Rollback kept stale speed");
        partial.appliedLimitSeq=1;
        partial.networkBytes=30;
        tracker.Update(partial,7);
        if(partial.BytesPerSec!=0)throw new Exception("Limit change kept stale speed");
    }

    sealed class SlowCancelStream : Stream {
        readonly byte[] data;
        readonly int pauseAfter;
        readonly Action onPause;
        int pos;
        bool triggered;
        public SlowCancelStream(byte[] data,int pauseAfter,Action onPause){
            this.data=data;this.pauseAfter=pauseAfter;this.onPause=onPause;
        }
        public override bool CanRead{get{return true;}}
        public override bool CanSeek{get{return false;}}
        public override bool CanWrite{get{return false;}}
        public override long Length{get{return data.Length;}}
        public override long Position{get{return pos;}set{throw new NotSupportedException();}}
        public override void Flush(){}
        public override long Seek(long o,SeekOrigin origin){throw new NotSupportedException();}
        public override void SetLength(long value){throw new NotSupportedException();}
        public override void Write(byte[] buffer,int offset,int count){throw new NotSupportedException();}
        public override int Read(byte[] buffer,int offset,int count){
            if(!triggered && pos>=pauseAfter){triggered=true;onPause();return 0;}
            int remaining=Math.Min(count,data.Length-pos);
            if(!triggered && pos+remaining>pauseAfter)remaining=pauseAfter-pos;
            if(remaining<=0)return 0;
            Buffer.BlockCopy(data,pos,buffer,offset,remaining);
            pos+=remaining;
            return remaining;
        }
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,System.Threading.CancellationToken ct){
            if(ct.IsCancellationRequested){
                var tcs=new TaskCompletionSource<int>();tcs.SetCanceled();return tcs.Task;
            }
            if(!triggered && pos>=pauseAfter){
                triggered=true;
                onPause();
                var tcs=new TaskCompletionSource<int>();tcs.SetCanceled();return tcs.Task;
            }
            return Task.FromResult(Read(buffer,offset,count));
        }
    }

    static async Task CheckOfficialLauncherDownload(){
        var gamesList=Store.Read<Game[]>(Path.Combine(Store.Root,"config","games.json"));
        if(gamesList==null || gamesList.Length<5)throw new Exception("games.json missing entries");
        foreach(var item in gamesList){
            if(!Store.IsTrustedYostarUrl(item.launcherFeed))
                throw new Exception("Invalid or missing launcherFeed for "+item.id+": "+item.launcherFeed);
        }

        byte[] payload=new byte[180000];
        for(int i=0;i<payload.Length;i++)payload[i]=(byte)((i*31+7)%251);
        string validSha;
        using(var sha=System.Security.Cryptography.SHA512.Create())
            validSha=Convert.ToBase64String(sha.ComputeHash(payload));
        string akFeed="https://launcher-pkg-ark-jp.yo-star.com/install_pkg/game_launcher/Arknights_JP/";
        string akYaml="version: 1.8.1\nfiles:\n  - url: Arknights_JP_Gamelauncher-1.8.1-setup.exe\n    sha512: "+validSha+"\n    size: "+payload.Length+"\npath: Arknights_JP_Gamelauncher-1.8.1-setup.exe\nsha512: "+validSha+"\nreleaseDate: '2026-08-04T03:31:00.991Z'\n";
        var akPkg=Store.ParseLauncherLatestYaml(akYaml,akFeed);
        if(akPkg==null || akPkg.version!="1.8.1" || akPkg.fileName!="Arknights_JP_Gamelauncher-1.8.1-setup.exe" ||
           akPkg.downloadUrl!=akFeed+"Arknights_JP_Gamelauncher-1.8.1-setup.exe" || akPkg.sha512!=validSha || akPkg.size!=payload.Length)
            throw new Exception("ParseLauncherLatestYaml failed for Arknights_JP");

        string mjFeed="https://launcher-pkg-jp.yo-star.com/pubplat/game_launcher/install_pkg/launcher/MajSoul_JP/";
        string mjYaml="version: 1.5.3\nfiles:\n  - url: MajSoul_JP_Gamelauncher-1.5.3-setup.exe\n    sha512: "+validSha+"\n    size: 168467936\n";
        var mjPkg=Store.ParseLauncherLatestYaml(mjYaml,mjFeed);
        if(mjPkg==null || mjPkg.version!="1.5.3" || mjPkg.fileName!="MajSoul_JP_Gamelauncher-1.5.3-setup.exe" ||
           mjPkg.downloadUrl!=mjFeed+"MajSoul_JP_Gamelauncher-1.5.3-setup.exe" || mjPkg.size!=168467936L)
            throw new Exception("ParseLauncherLatestYaml fallback files[0].url failed for MajSoul_JP");

        if(Store.ParseLauncherLatestYaml(akYaml,"http://launcher-pkg-ark-jp.yo-star.com/x/")!=null ||
           Store.ParseLauncherLatestYaml(akYaml,"https://evil.example.com/x/")!=null ||
           Store.ParseLauncherLatestYaml("version: 1.0.0\npath: ../evil.exe\nsha512: "+validSha,akFeed)!=null ||
           Store.ParseLauncherLatestYaml("version: 1.0.0\npath: https://evil.com/a.exe\nsha512: "+validSha,akFeed)!=null ||
           Store.ParseLauncherLatestYaml("version: 1.0.0\npath: setup.bat\nsha512: "+validSha,akFeed)!=null ||
           Store.ParseLauncherLatestYaml("version: 1.0.0\npath: setup.exe\nsha512: badbase64",akFeed)!=null ||
           Store.ParseLauncherLatestYaml("version: not-a-version\npath: setup.exe\nsha512: "+validSha,akFeed)!=null)
            throw new Exception("ParseLauncherLatestYaml security validation failed");

        var prevLang=L.Current;
        try{
            L.Set(UiLang.Zh);
            var tr=new Transfer{state="connecting",IsLauncherInstaller=true};
            if(tr.CardTitle!="正在获取启动器链接" || !tr.CanPause)throw new Exception("Launcher connecting state mismatch");
            tr.state="downloading";
            if(tr.CardTitle!="正在下载官方启动器" || !tr.CanPause)throw new Exception("Launcher downloading state mismatch");
            tr.state="verifying";
            if(tr.CardTitle!="正在校验安装程序" || tr.Label!="校验文件中" || !tr.SizeText.Contains("SHA-512") || tr.CanPause || tr.Ratio!=1.0)
                throw new Exception("Launcher verifying state mismatch");
            tr.state="paused";
            if(tr.CardTitle!="下载已暂停" || !tr.CanPause)throw new Exception("Launcher paused state mismatch");
        }finally{L.Set(prevLang);}

        string tmpDir=Path.Combine(Store.Root,"work","yostar-id-tests","launcher-dl-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try{
            var g=new Game{id="Arknights_JP",launcherFeed=akFeed};
            int httpCalls=0,progressCalls=0;
            var res=await Store.DownloadOfficialLauncher(g,()=>progressCalls++,tmpDir,
                (url,ct)=>Task.FromResult(akYaml),
                (url,from,ct)=>{
                    httpCalls++;
                    var resp=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){
                        Content=new System.Net.Http.ByteArrayContent(payload)
                    };
                    resp.Content.Headers.ContentLength=payload.Length;
                    return Task.FromResult(resp);
                });
            if(res.state!="done" || res.version!="1.8.1" || httpCalls!=1 || progressCalls==0 ||
               !File.Exists(res.filePath) || File.Exists(res.filePath+".part") || !Store.VerifySha512Base64(res.filePath,validSha))
                throw new Exception("Full launcher download failed: "+res.state+"/"+res.reason);

            if(Store.VerifySha512Base64(res.filePath,Convert.ToBase64String(new byte[64])))
                throw new Exception("VerifySha512Base64 accepted mismatched digest");

            httpCalls=0;
            var cached=await Store.DownloadOfficialLauncher(g,null,tmpDir,
                (url,ct)=>Task.FromResult(akYaml),
                (url,from,ct)=>{httpCalls++;throw new Exception("Should not re-download verified installer");});
            if(cached.state!="done" || httpCalls!=0)
                throw new Exception("Already-downloaded fast path failed");

            File.Delete(res.filePath);
            var paused=await Store.DownloadOfficialLauncher(g,null,tmpDir,
                (url,ct)=>Task.FromResult(akYaml),
                (url,from,ct)=>{
                    var resp=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){
                        Content=new System.Net.Http.StreamContent(new SlowCancelStream(payload,70000,()=>g.Transfer.Pause()))
                    };
                    resp.Content.Headers.ContentLength=payload.Length;
                    return Task.FromResult(resp);
                });
            string partFile=res.filePath+".part";
            if(paused.state!="paused" || g.LastTransfer==null || !g.LastTransfer.IsLauncherInstaller || !File.Exists(partFile))
                throw new Exception("Launcher pause failed: "+paused.state);
            long partLen=new FileInfo(partFile).Length;
            if(partLen<=0 || partLen>=payload.Length)
                throw new Exception("Unexpected partial length: "+partLen);

            long requestedFrom=-1;
            var resumed=await Store.DownloadOfficialLauncher(g,null,tmpDir,
                (url,ct)=>Task.FromResult(akYaml),
                (url,from,ct)=>{
                    requestedFrom=from;
                    var tail=new byte[payload.Length-from];
                    Buffer.BlockCopy(payload,(int)from,tail,0,tail.Length);
                    var resp=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.PartialContent){
                        Content=new System.Net.Http.ByteArrayContent(tail)
                    };
                    resp.Content.Headers.ContentRange=new System.Net.Http.Headers.ContentRangeHeaderValue(from,payload.Length-1,payload.Length);
                    resp.Content.Headers.ContentLength=tail.Length;
                    return Task.FromResult(resp);
                });
            if(requestedFrom!=partLen || resumed.state!="done" || g.LastTransfer!=null ||
               File.Exists(partFile) || !Store.VerifySha512Base64(res.filePath,validSha))
                throw new Exception("Launcher resume failed: from="+requestedFrom+" part="+partLen+" state="+resumed.state);

            File.Delete(res.filePath);
            var badBytes=new byte[payload.Length];
            Buffer.BlockCopy(payload,0,badBytes,0,payload.Length);
            badBytes[0]^=0xFF;
            var corrupt=await Store.DownloadOfficialLauncher(g,null,tmpDir,
                (url,ct)=>Task.FromResult(akYaml),
                (url,from,ct)=>{
                    var resp=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){
                        Content=new System.Net.Http.ByteArrayContent(badBytes)
                    };
                    resp.Content.Headers.ContentLength=badBytes.Length;
                    return Task.FromResult(resp);
                });
            if(corrupt.state!="error" || corrupt.reason!="checksum" || File.Exists(partFile) || File.Exists(res.filePath))
                throw new Exception("Corrupt launcher payload was not rejected cleanly");
        }finally{
            try{Directory.Delete(tmpDir,true);}catch{}
        }
    }

    static async Task CheckLauncherSetup(){
        var setup=new LauncherSetup();
        var pending=new TaskCompletionSource<bool>();
        int starts=0;
        Func<Task<bool>> start=()=>{starts++;return pending.Task;};
        var first=setup.EnsureAsync(false,start);
        if(!setup.Busy || first!=setup.EnsureAsync(true,start) || starts!=1)
            throw new Exception("Concurrent setup was not coalesced");
        pending.SetResult(false);
        if(await setup.EnsureAsync(false,start) || setup.Busy || starts!=1)
            throw new Exception("A cancelled setup was retried automatically");
        if(!await setup.EnsureAsync(true,()=>Task.FromResult(true)))
            throw new Exception("Explicit setup retry was blocked");

        string root=Path.Combine(Store.Root,"work","yostar-id-tests","setup-"+Guid.NewGuid().ToString("N"));
        string script=Path.Combine(root,"scripts","setup.ps1");
        string url=LauncherSetup.DownloadUrl("setup.ps1");
        if(!url.StartsWith("https://raw.githubusercontent.com/AnitsuriW/YostarLauncher/") ||
           !url.EndsWith("/scripts/setup.ps1"))throw new Exception("Unexpected setup URL");
        Func<string,Task<bool>> consent=link=>Task.FromResult(link==url);
        Func<string,Task<byte[]>> fetch=link=>{
            var file=link.Substring(link.IndexOf("/scripts/",StringComparison.Ordinal)+1);
            return Task.FromResult(Encoding.UTF8.GetBytes(File.ReadAllText(Path.Combine(Store.Root,file)).Replace("\r\n","\n")));
        };
        try{
            if(await LauncherSetup.EnsureScriptsAsync(root,l=>Task.FromResult(false),l=>{throw new Exception("Unapproved download");}) ||
               Directory.Exists(root))throw new Exception("Cancellation changed files");
            try{
                await LauncherSetup.EnsureScriptsAsync(root,consent,l=>Task.FromResult(Encoding.UTF8.GetBytes("wrong")));
                throw new Exception("Accepted a mismatched download");
            }catch(InvalidDataException){}
            if(File.Exists(script))throw new Exception("Invalid script was saved");
            if(!await LauncherSetup.EnsureScriptsAsync(root,consent,fetch) || !File.Exists(script))
                throw new Exception("Could not restore missing setup files");
            Func<string,Task<bool>> noPrompt=l=>{throw new Exception("Unnecessary download prompt");};
            if(!await LauncherSetup.EnsureScriptsAsync(root,noPrompt,fetch))
                throw new Exception("Bundled setup files not recognized");
            File.WriteAllText(script,"edited");
            try{
                await LauncherSetup.EnsureScriptsAsync(root,noPrompt,fetch);
                throw new Exception("Accepted an altered local script");
            }catch(InvalidDataException){}
            if(File.ReadAllText(script)!="edited")throw new Exception("Overwrote a local change");

            // Portable Python detection & fallback tests
            string pyRoot=Path.Combine(root,"py-test");
            string fakeSysPy=Path.Combine(pyRoot,"sys","python.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(fakeSysPy));
            File.WriteAllText(fakeSysPy,"fake");
            string foundSys=await LauncherSetup.EnsurePythonAsync(
                pyRoot,
                u=>{throw new Exception("Should not download when system Python exists");},
                ()=>fakeSysPy,
                null,
                p=>String.Equals(p,fakeSysPy,StringComparison.OrdinalIgnoreCase));
            if(foundSys!=fakeSysPy)throw new Exception("Did not prefer system Python");

            // Build synthetic zip with python.exe and zip-slip zip
            byte[] validZip;
            using(var ms=new MemoryStream()){
                using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true)){
                    var entry=zip.CreateEntry("python.exe");
                    using(var s=entry.Open()){
                        var data=Encoding.UTF8.GetBytes("portable");
                        s.Write(data,0,data.Length);
                    }
                }
                validZip=ms.ToArray();
            }
            string validSha;
            using(var sha=System.Security.Cryptography.SHA256.Create())
                validSha=BitConverter.ToString(sha.ComputeHash(validZip)).Replace("-","").ToLowerInvariant();

            byte[] slipZip;
            using(var ms=new MemoryStream()){
                using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true)){
                    var entry=zip.CreateEntry("../escape.txt");
                    using(var s=entry.Open()){
                        var data=Encoding.UTF8.GetBytes("bad");
                        s.Write(data,0,data.Length);
                    }
                }
                slipZip=ms.ToArray();
            }
            string slipSha;
            using(var sha=System.Security.Cryptography.SHA256.Create())
                slipSha=BitConverter.ToString(sha.ComputeHash(slipZip)).Replace("-","").ToLowerInvariant();

            Func<string,bool> portableCheck=p=>File.Exists(p) && File.ReadAllText(p)=="portable";
            try{
                await LauncherSetup.EnsurePythonAsync(pyRoot,u=>Task.FromResult(Encoding.UTF8.GetBytes("bad")),()=>null,validSha,portableCheck);
                throw new Exception("Accepted mismatched Python SHA-256");
            }catch(InvalidDataException){}
            if(Directory.Exists(LauncherSetup.PortablePythonDir(pyRoot)))
                throw new Exception("Created portable Python dir on bad checksum");

            try{
                await LauncherSetup.EnsurePythonAsync(pyRoot,u=>Task.FromResult(slipZip),()=>null,slipSha,portableCheck);
                throw new Exception("Accepted zip-slip archive");
            }catch(InvalidDataException){}
            if(File.Exists(Path.Combine(pyRoot,"runtime","escape.txt")))
                throw new Exception("Zip-slip wrote outside target directory");

            int downloads=0;
            string installed=await LauncherSetup.EnsurePythonAsync(
                pyRoot,
                u=>{downloads++;return Task.FromResult(validZip);},
                ()=>null,
                validSha,
                portableCheck);
            string expectedExe=LauncherSetup.PortablePythonExe(pyRoot);
            if(downloads!=1 || !String.Equals(installed,expectedExe,StringComparison.OrdinalIgnoreCase) || !File.Exists(expectedExe))
                throw new Exception("Did not extract portable Python cleanly");

            string reused=await LauncherSetup.EnsurePythonAsync(
                pyRoot,
                u=>{downloads++;return Task.FromResult(validZip);},
                ()=>null,
                validSha,
                portableCheck);
            if(downloads!=1 || !String.Equals(reused,expectedExe,StringComparison.OrdinalIgnoreCase))
                throw new Exception("Did not reuse existing portable Python");

            // Minimal portable OpenCV + NumPy wheel tests
            string cvRoot=Path.Combine(root,"cv-test");
            string existingCv=await LauncherSetup.EnsureOpenCvPythonAsync(
                cvRoot,
                u=>{throw new Exception("Should not download when OpenCV Python exists");},
                ()=>fakeSysPy,
                portableCheck,
                p=>String.Equals(p,fakeSysPy,StringComparison.OrdinalIgnoreCase));
            if(existingCv!=fakeSysPy)throw new Exception("Did not reuse existing OpenCV Python");

            Func<Dictionary<string,string>,byte[]> makeZip=entries=>{
                using(var ms=new MemoryStream()){
                    using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true)){
                        foreach(var kv in entries){
                            var e=zip.CreateEntry(kv.Key);
                            using(var s=e.Open()){
                                var data=Encoding.UTF8.GetBytes(kv.Value);
                                s.Write(data,0,data.Length);
                            }
                        }
                    }
                    return ms.ToArray();
                }
            };
            Func<byte[],string> shaHex=bytes=>{
                using(var sha=System.Security.Cryptography.SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            };
            var cvPyZip=makeZip(new Dictionary<string,string>{{"python.exe","portable"},{"python312._pth","python312.zip\n.\n"}});
            var numpyWhl=makeZip(new Dictionary<string,string>{{"numpy/__init__.py",""},{"numpy-2.2.6.dist-info/METADATA","x"}});
            var openCvWhl=makeZip(new Dictionary<string,string>{{"cv2/__init__.py",""},{"opencv_python_headless-4.12.0.88.dist-info/METADATA","y"}});
            string cvPySha=shaHex(cvPyZip),npSha=shaHex(numpyWhl),cvSha=shaHex(openCvWhl);
            string cvPyDir=LauncherSetup.PortablePythonDir(cvRoot);
            string cvSite=Path.Combine(cvPyDir,"site-packages");
            Func<string,bool> cvCheck=p=>File.Exists(p) && File.Exists(Path.Combine(cvSite,"numpy","__init__.py")) && File.Exists(Path.Combine(cvSite,"cv2","__init__.py"));
            try{
                await LauncherSetup.EnsureOpenCvPythonAsync(
                    cvRoot,
                    u=>Task.FromResult(u==LauncherSetup.PortablePythonUrl?cvPyZip:Encoding.UTF8.GetBytes("bad")),
                    ()=>null,portableCheck,cvCheck,cvPySha,npSha,cvSha);
                throw new Exception("Accepted mismatched wheel SHA-256");
            }catch(InvalidDataException){}
            if(Directory.Exists(cvSite))throw new Exception("Created site-packages on bad wheel checksum");

            int cvDownloads=0;
            Func<string,Task<byte[]>> cvFetch=u=>{
                cvDownloads++;
                if(u==LauncherSetup.PortablePythonUrl)return Task.FromResult(cvPyZip);
                if(u==LauncherSetup.NumpyWheelUrl)return Task.FromResult(numpyWhl);
                return Task.FromResult(openCvWhl);
            };
            string cvExe=await LauncherSetup.EnsureOpenCvPythonAsync(cvRoot,cvFetch,()=>null,portableCheck,cvCheck,cvPySha,npSha,cvSha);
            string expectedCvExe=LauncherSetup.PortablePythonExe(cvRoot);
            if(!String.Equals(cvExe,expectedCvExe,StringComparison.OrdinalIgnoreCase) || cvDownloads!=2)
                throw new Exception("Did not install portable OpenCV wheels cleanly");
            if(Directory.GetDirectories(cvSite,"*.dist-info").Length!=0)
                throw new Exception("Did not strip .dist-info metadata from minimal site-packages");
            if(!File.ReadAllText(Path.Combine(cvPyDir,"python312._pth")).Contains("site-packages"))
                throw new Exception("Did not enable site-packages in python312._pth");
            string cvReused=await LauncherSetup.EnsureOpenCvPythonAsync(cvRoot,cvFetch,()=>null,portableCheck,cvCheck,cvPySha,npSha,cvSha);
            if(cvReused!=expectedCvExe || cvDownloads!=2)
                throw new Exception("Did not reuse installed portable OpenCV");
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    static void CheckInstallDialogAndButtons(){
        string arkDict=Path.Combine(Store.Root,"dicts","arknights-i18n.json");
        if(!File.Exists(arkDict) || OperatorName.Load(arkDict).Count<400)
            throw new Exception("Bundled arknights-i18n.json missing or incomplete");
        var gamesList=Store.Read<Game[]>(Path.Combine(Store.Root,"config","games.json"));
        foreach(var g in gamesList){
            string startPath=Path.Combine(Store.Root,"assets",g.id,"start.png");
            string actionPath=Path.Combine(Store.Root,"assets",g.id,"action.png");
            if(!File.Exists(actionPath))throw new Exception("Missing action.png for "+g.id);
            using(var s=new System.Drawing.Bitmap(startPath))
            using(var a=new System.Drawing.Bitmap(actionPath)){
                if(s.Width!=a.Width || s.Height!=a.Height)
                    throw new Exception("action.png dimensions mismatch for "+g.id);
            }
            string startHover=Path.Combine(Store.Root,"assets",g.id,"start-hover.png");
            if(File.Exists(startHover)){
                string actionHover=Path.Combine(Store.Root,"assets",g.id,"action-hover.png");
                if(!File.Exists(actionHover))throw new Exception("Missing action-hover.png for "+g.id);
                using(var s=new System.Drawing.Bitmap(startHover))
                using(var a=new System.Drawing.Bitmap(actionHover)){
                    if(s.Width!=a.Width || s.Height!=a.Height)
                        throw new Exception("action-hover.png dimensions mismatch for "+g.id);
                }
            }
        }
        if(Store.NormalizeInstallFolder(@"D:\YostarGames","AZUPRO_JP")!=@"D:\YostarGames\AZUPRO_JP" ||
           Store.NormalizeInstallFolder(@"D:\YostarGames\AZUPRO_JP","AZUPRO_JP")!=@"D:\YostarGames\AZUPRO_JP" ||
           Store.NormalizeInstallFolder(@"D:\YostarGames\AZUPRO_JP\","AZUPRO_JP")!=@"D:\YostarGames\AZUPRO_JP" ||
           Store.NormalizeInstallFolder("","AZUPRO_JP")!=null)
            throw new Exception("NormalizeInstallFolder verification failed");
        var byId=gamesList.ToDictionary(g=>g.id,StringComparer.Ordinal);
        if(byId["BlueArchive_JP"].PaymentUrl!="https://payment.yostar.co.jp/product?id=cq3p6brhl8o5o06udbk0" ||
           byId["StellaSora_JP"].PaymentUrl!="https://payment.yostar.co.jp/product?id=csq6jvttmqrbegpjlhqg" ||
           byId["AZUPRO_JP"].PaymentUrl!="https://payment.yostar.co.jp/product?id=d4vtdlelu9h9n9trcvng" ||
           byId["Arknights_JP"].PaymentUrl!=Store.Payment ||
           byId["MajSoul_JP"].PaymentUrl!=Store.Payment ||
           new Game{payment="https://evil.example.com/pay"}.PaymentUrl!=Store.Payment)
            throw new Exception("PaymentUrl mapping or host validation failed");
        long? gb78=Store.TryParseStorageSizeBytes("78.3GB");
        long? gb21=Store.TryParseStorageSizeBytes("21.1 GB");
        long? mb512=Store.TryParseStorageSizeBytes("512 MB");
        if(!gb78.HasValue || Math.Abs(gb78.Value-(long)Math.Round(78.3*1024*1024*1024))>1024L ||
           !gb21.HasValue || mb512!=512L*1024L*1024L ||
           Store.TryParseStorageSizeBytes("bad").HasValue)
            throw new Exception("TryParseStorageSizeBytes verification failed");
    }

    static async Task CheckUninstallSafetyAndFlow(){
        string tmpRoot=Path.Combine(Path.GetTempPath(),"yostar-uninstall-test-"+Guid.NewGuid().ToString("N"));
        string fakeGameDir=Path.Combine(tmpRoot,"FakeGame_JP");
        string fakeWrongTagDir=Path.Combine(tmpRoot,"WrongTag_JP");
        string fakeEmptyDir=Path.Combine(tmpRoot,"NoConfig_JP");
        string fakeLauncherDir=Path.Combine(tmpRoot,"FakeGame_JP_Gamelauncher");
        string fakeProviderDir=Path.Combine(Store.Root,"providers","FakeGame_JP_Test_"+Guid.NewGuid().ToString("N"));
        string prevFolder;
        bool hadPrev=Store.Config.folders.TryGetValue("FakeGame_JP",out prevFolder);
        try{
            Directory.CreateDirectory(fakeGameDir);
            Directory.CreateDirectory(Path.Combine(fakeGameDir,"sub"));
            Directory.CreateDirectory(fakeWrongTagDir);
            Directory.CreateDirectory(fakeEmptyDir);
            Directory.CreateDirectory(fakeLauncherDir);
            Directory.CreateDirectory(fakeProviderDir);

            var fakeGame=new Game{id="FakeGame_JP",exe="FakeGame.exe",args=new string[0]};
            Store.Config.folders["FakeGame_JP"]=fakeGameDir;

            File.WriteAllText(Path.Combine(fakeGameDir,"FakeGame.exe"),"stub");
            string roFile=Path.Combine(fakeGameDir,"sub","readonly.dat");
            File.WriteAllText(roFile,"ro");
            File.SetAttributes(roFile,FileAttributes.ReadOnly);
            File.WriteAllText(Path.Combine(fakeGameDir,"game-launcher-config.json"),
                "{\"tag\":\"FakeGame_JP\",\"name\":\"FakeGame.exe\",\"params\":[],\"version\":\"1.0.0\",\"gameUninstallScript\":\"\"}");
            File.WriteAllText(Path.Combine(fakeWrongTagDir,"FakeGame.exe"),"stub");
            File.WriteAllText(Path.Combine(fakeWrongTagDir,"game-launcher-config.json"),
                "{\"tag\":\"OtherGame_JP\",\"name\":\"FakeGame.exe\",\"params\":[],\"version\":\"1.0.0\"}");

            if(Store.IsSafeGameUninstallFolder(@"C:\",fakeGame) ||
               Store.IsSafeGameUninstallFolder(@"D:\",fakeGame) ||
               Store.IsSafeGameUninstallFolder(Store.Root,fakeGame) ||
               Store.IsSafeGameUninstallFolder(Directory.GetParent(Store.Root).FullName,fakeGame) ||
               Store.IsSafeGameUninstallFolder(Environment.GetFolderPath(Environment.SpecialFolder.Windows),fakeGame) ||
               Store.IsSafeGameUninstallFolder(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),fakeGame) ||
               Store.IsSafeGameUninstallFolder(fakeGame.LauncherFolder,fakeGame) ||
               Store.IsSafeGameUninstallFolder(fakeEmptyDir,fakeGame) ||
               Store.IsSafeGameUninstallFolder(fakeWrongTagDir,fakeGame))
                throw new Exception("IsSafeGameUninstallFolder failed to reject an unsafe folder");

            string scriptFile=Path.Combine(fakeGameDir,"cleanup.bat");
            File.WriteAllText(scriptFile,"@echo off\r\nexit /b 0\r\n");
            if(!Store.IsSafeUninstallScript(fakeGameDir,"cleanup.bat") ||
               Store.IsSafeUninstallScript(fakeGameDir,@"..\evil.bat") ||
               Store.IsSafeUninstallScript(fakeGameDir,@"C:\evil.exe") ||
               Store.IsSafeUninstallScript(fakeGameDir,"script.ps1") ||
               Store.IsSafeUninstallScript(fakeGameDir,"missing.bat"))
                throw new Exception("IsSafeUninstallScript validation failed");

            if(!Store.IsSafeGameUninstallFolder(fakeGameDir,fakeGame))
                throw new Exception("IsSafeGameUninstallFolder rejected valid fake game folder");

            File.SetAttributes(fakeGameDir,FileAttributes.ReadOnly|FileAttributes.Directory);
            await Store.UninstallGameAsync(fakeGame);
            if(Directory.Exists(fakeGameDir))
                throw new Exception("UninstallGameAsync failed to delete read-only fake game directory");

            var gamesCfg=Store.Read<Game[]>(Path.Combine(Store.Root,"config","games.json"));
            foreach(var g in gamesCfg){
                if(!g.HasOfficialLauncher)continue;
                var psi=Store.ResolveOfficialUninstaller(g);
                if(psi!=null && String.Equals(psi.WorkingDirectory.TrimEnd('\\','/'),g.LauncherFolder.TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Official uninstaller WorkingDirectory still points at LauncherFolder: "+g.id);
            }

            string fakeUninst=Path.Combine(fakeLauncherDir,"Uninstall FakeGame_JP_Gamelauncher.exe");
            File.WriteAllText(fakeUninst,"stub");
            if(Store.TryDeleteEmptyLauncherFolder(fakeLauncherDir) || !File.Exists(fakeUninst))
                throw new Exception("TryDeleteEmptyLauncherFolder deleted a non-empty folder");
            File.Delete(fakeUninst);
            Directory.CreateDirectory(Path.Combine(fakeLauncherDir,"resources"));
            if(!Store.TryDeleteEmptyLauncherFolder(fakeLauncherDir) || Directory.Exists(fakeLauncherDir))
                throw new Exception("TryDeleteEmptyLauncherFolder failed to remove empty launcher shell");
            string providerId=Path.GetFileName(fakeProviderDir);
            Store.CleanupProvider(new Game{id=providerId});
            if(Directory.Exists(fakeProviderDir))
                throw new Exception("CleanupProvider failed to delete temporary provider directory");
        }finally{
            if(hadPrev)Store.Config.folders["FakeGame_JP"]=prevFolder;
            else Store.Config.folders.Remove("FakeGame_JP");
            try{if(Directory.Exists(tmpRoot))Directory.Delete(tmpRoot,true);}catch{}
            try{if(Directory.Exists(fakeProviderDir))Directory.Delete(fakeProviderDir,true);}catch{}
        }
    }

    static void CheckArkGachaStore(){
        Func<string,string,string,int,GachaDraw> make=(nm,pl,tm,st)=>new GachaDraw{name=nm,pool=pl,time=tm,stars=st};
        var existingSameSec=new List<GachaDraw>{
            make("フェン","テスト","2026-12-01 18:30:00",3),
            make("フェン","テスト","2026-12-01 18:30:00",3),
            make("フェン","テスト","2026-12-01 18:30:00",3),
            make("クオーラ","テスト","2026-12-01 18:30:00",4)
        };
        var fetchedNewOnTop=new List<GachaDraw>{
            make("アーミヤ","テスト","2026-12-02 10:00:00",5),
            make("フェン","テスト","2026-12-01 18:30:00",3),
            make("フェン","テスト","2026-12-01 18:30:00",3),
            make("フェン","テスト","2026-12-01 18:30:00",3)
        };
        int added,overlap;
        var merged1=ArkGachaStore.MergePool(existingSameSec,fetchedNewOnTop,out added,out overlap);
        if(added!=1 || overlap!=3 || merged1.Count!=5 || merged1[0].name!="アーミヤ" || merged1[4].name!="クオーラ")
            throw new Exception("Same-second duplicate operator preservation failed");
        if(!ArkGachaStore.ReachedAnchor(existingSameSec,overlap,true,5,merged1.Count) ||
           ArkGachaStore.ReachedAnchor(existingSameSec,overlap,false,5,merged1.Count))
            throw new Exception("ReachedAnchor complete-flag check failed");

        var initialPartial=Enumerable.Range(0,10).Select(i=>make("op"+i,"テスト",new DateTime(2026,12,1,12,0,0).AddMinutes(-i).ToString("yyyy-MM-dd HH:mm:ss"),3)).ToList();
        var full25=Enumerable.Range(-5,25).Select(i=>make("op"+i,"テスト",new DateTime(2026,12,1,12,0,0).AddMinutes(-i).ToString("yyyy-MM-dd HH:mm:ss"),3)).ToList();
        var mergedFull=ArkGachaStore.MergePool(initialPartial,full25,out added,out overlap);
        if(overlap!=10 || added!=15 || mergedFull.Count!=25 || mergedFull[0].name!="op-5" || mergedFull[24].name!="op19")
            throw new Exception("Interrupted initial scan replacement failed");

        var oldArchive=new List<GachaDraw>{make("古参","旧池","2026-01-01 10:00:00",6)};
        var postHiatus=new List<GachaDraw>{make("新参","新池","2026-12-18 10:00:00",5)};
        var mergedHiatus=ArkGachaStore.MergePool(oldArchive,postHiatus,out added,out overlap);
        if(overlap!=0 || added!=1 || mergedHiatus.Count!=2 || mergedHiatus[0].name!="新参" || mergedHiatus[1].name!="古参")
            throw new Exception("Long hiatus disjoint prepend failed");

        var archive20=Enumerable.Range(0,20).Select(i=>make("keep"+i,"恒常",new DateTime(2026,10,1,12,0,0).AddMinutes(-i).ToString("yyyy-MM-dd HH:mm:ss"),4)).ToList();
        var serverTrimmed10=archive20.Take(10).Select(ArkGachaStore.Clone).ToList();
        var mergedTrimmed=ArkGachaStore.MergePool(archive20,serverTrimmed10,out added,out overlap);
        if(added!=0 || overlap!=10 || mergedTrimmed.Count!=20)
            throw new Exception("Expired tail trim lost local history");

        // Review #1: Middle-gap healing (30 old + 10 new saved with 10-draw hole -> healed to 50, and 70 with expired tail).
        var server50=Enumerable.Range(0,50).Select(i=>make("g"+i,"限定",new DateTime(2026,12,15,20,0,0).AddMinutes(-i).ToString("yyyy-MM-dd HH:mm:ss"),i%10==0?5:3)).ToList();
        var holed40=server50.Take(10).Concat(server50.Skip(20)).ToList();
        var healed50=ArkGachaStore.MergePool(holed40,server50,out added,out overlap);
        if(healed50.Count!=50 || added!=10 || overlap!=40 || !Enumerable.Range(0,50).All(i=>ArkGachaStore.SameDraw(healed50[i],server50[i])))
            throw new Exception("Middle-gap repair (40->50) failed: count="+healed50.Count+" added="+added);
        var expiredTail20=Enumerable.Range(50,20).Select(i=>make("g"+i,"限定",new DateTime(2026,12,15,20,0,0).AddMinutes(-i).ToString("yyyy-MM-dd HH:mm:ss"),4)).ToList();
        var holed60WithTail=holed40.Concat(expiredTail20).ToList();
        var healed70=ArkGachaStore.MergePool(holed60WithTail,server50,out added,out overlap);
        if(healed70.Count!=70 || added!=10 || healed70[15].name!="g15" || healed70[69].name!="g69")
            throw new Exception("Middle-gap repair with expired tail (60->70) failed");

        string tmpDir=Path.Combine(Store.Root,"work","yostar-id-tests","ark-store-test-"+Guid.NewGuid().ToString("N"));
        string file=Path.Combine(tmpDir,"12345.json");
        try{
            var arch=new ArkArchive{uid="12345"};
            arch.pools["リミテッドスカウト"]=mergedFull;
            arch.pools["限定コラボ"]=new List<GachaDraw>{make("コラボ限定","コラボ","2025-11-01 12:00:00",6)};
            arch.MarkComplete("リミテッドスカウト");
            ArkGachaStore.Save(file,arch);
            arch.pools["リミテッドスカウト"]=mergedHiatus;
            ArkGachaStore.Save(file,arch);
            var reloaded=ArkGachaStore.Load(file,"12345");
            if(!File.Exists(file+".bak") || !reloaded.IsComplete("リミテッドスカウト") ||
               reloaded.GetPool("リミテッドスカウト").Count!=2 || reloaded.GetPool("限定コラボ").Count!=1)
                throw new Exception("ArkArchive Save/Load/.bak verification failed");

            // Review #2: Corrupt main file must auto-recover from valid .bak and NEVER overwrite good .bak with corruption.
            ArkGachaStore.Save(file,new ArkArchive{uid="12345",pools=new Dictionary<string,List<GachaDraw>>{{"リミテッドスカウト",server50.Take(30).ToList()}}});
            ArkGachaStore.Save(file,new ArkArchive{uid="12345",pools=new Dictionary<string,List<GachaDraw>>{{"リミテッドスカウト",server50.Take(30).ToList()}}});
            File.WriteAllText(file,"{CORRUPT JSON");
            var recovered=ArkGachaStore.Load(file,"12345");
            if(recovered.Corrupted || !recovered.RecoveredFromBackup || recovered.GetPool("リミテッドスカウト").Count!=30)
                throw new Exception("Failed to auto-recover from valid .bak");
            ArkGachaStore.Save(file,recovered);
            var bakAfter=ArkGachaStore.Load(file+".bak","12345");
            if(bakAfter.GetPool("リミテッドスカウト").Count!=30)
                throw new Exception("Backup .bak was overwritten after recovering from corrupt main file");

            File.WriteAllText(file,"{BOTH CORRUPT");
            File.WriteAllText(file+".bak","{ALSO CORRUPT");
            var bothBad=ArkGachaStore.Load(file,"12345");
            if(!bothBad.Corrupted)throw new Exception("Expected Corrupted flag when both main and .bak are corrupt");
            bool blockedSave=false;
            try{ArkGachaStore.Save(file,bothBad);}catch(InvalidOperationException){blockedSave=true;}
            if(!blockedSave || File.ReadAllText(file+".bak")!="{ALSO CORRUPT")
                throw new Exception("Save must block overwriting disk when archive is corrupted");

            var menu=ArkGachaStore.MergePoolTypes(new GachaMenu{defaultIndex=1,types=new[]{"スタンダードスカウト","リミテッドスカウト"}},reloaded);
            if(menu.defaultIndex!=1 || menu.types.Length!=3 || menu.types[2]!="限定コラボ")
                throw new Exception("MergePoolTypes did not preserve expired pool");
            var pg2=ArkGachaStore.BuildPage("リミテッドスカウト",mergedFull,2);
            if(pg2.index!=2 || pg2.count!=25 || pg2.rows.Length!=10 || pg2.rows[0].name!="op5")
                throw new Exception("ArkGachaStore.BuildPage slicing mismatch");

            // Review #6: Raw metadata round-trip + backward-compatible enrichment from legacy rows.
            var legacyMeta=new List<GachaDraw>{make("エクシア","リミテッド","2026-12-01 18:30:00",6)};
            var richMeta=new List<GachaDraw>{
                new GachaDraw{name="フェン",pool="リミテッド",time="2026-12-02 09:00:00",stars=3,charId="char_131_flameb",poolId="POOL_02",type="LIMITED",at=1796169600000L},
                new GachaDraw{name="エクシア",pool="リミテッド",time="2026-12-01 18:30:00",stars=6,charId="char_103_angel",poolId="POOL_01",type="LIMITED",at=1796117400000L}
            };
            var mergedMeta=ArkGachaStore.MergePool(legacyMeta,richMeta,out added,out overlap);
            if(added!=1 || overlap!=1 || mergedMeta.Count!=2 ||
               mergedMeta[1].charId!="char_103_angel" || mergedMeta[1].at!=1796117400000L)
                throw new Exception("Legacy draw enrichment failed");
            string metaFile=Path.Combine(tmpDir,"meta.json");
            ArkGachaStore.Save(metaFile,new ArkArchive{uid="12345",pools=new Dictionary<string,List<GachaDraw>>{{"リミテッド",mergedMeta}}});
            var metaReloaded=ArkGachaStore.Load(metaFile,"12345").GetPool("リミテッド");
            if(metaReloaded.Count!=2 || metaReloaded[0].charId!="char_131_flameb" ||
               metaReloaded[1].poolId!="POOL_01" || metaReloaded[1].type!="LIMITED" || metaReloaded[1].at!=1796117400000L)
                throw new Exception("Raw metadata persistence round-trip failed");

            // Review #1 & #4: Un-anchored Page 1 must NOT reach anchor prematurely (20 new + 30 old = 50 total).
            int uAdd,uOverlap;
            var baseline30=server50.Skip(20).Select(ArkGachaStore.Clone).ToList();
            var page1Only10=server50.Take(10).Select(ArkGachaStore.Clone).ToList();
            var partialMerge=ArkGachaStore.MergePool(baseline30,page1Only10,out uAdd,out uOverlap);
            if(ArkGachaStore.ReachedAnchor(baseline30,uOverlap,true,50,partialMerge.Count))
                throw new Exception("Un-anchored Page 1 must not be marked anchored");
            if(!ArkGachaStore.ReachedAnchor(baseline30,25,true,50,server50.Count))
                throw new Exception("Full anchored merge must satisfy ReachedAnchor");

            // Metadata backfill: only rows still retained by the server (newest serverCount) count.
            var legacyTail=new List<GachaDraw>{
                new GachaDraw{name="A",pool="P",time="2026-12-03 10:00:00",stars=3,charId="c_a",at=1L},
                new GachaDraw{name="B",pool="P",time="2026-12-02 10:00:00",stars=4},
                new GachaDraw{name="C",pool="P",time="2026-12-01 10:00:00",stars=5}
            };
            if(ArkGachaStore.NeedsBackfill(legacyTail,1) || !ArkGachaStore.NeedsBackfill(legacyTail,2) ||
               ArkGachaStore.NeedsBackfill(null,5))
                throw new Exception("NeedsBackfill window check failed");

            // External import must survive a stale in-memory save: union keeps both blocks, enriches, no dupes.
            var memoryCopy=new List<GachaDraw>{
                new GachaDraw{name="新",pool="P",time="2026-10-27 05:59:13",stars=6,charId="c_new",at=9L},
                new GachaDraw{name="旧",pool="P",time="2026-10-14 16:02:04",stars=3}
            };
            var diskCopy=new List<GachaDraw>{
                new GachaDraw{name="旧",pool="P",time="2026-10-14 16:02:04",stars=3,charId="c_old",at=5L},
                new GachaDraw{name="X",pool="Q",time="2026-07-16 18:26:52",stars=3,charId="c_x",at=3L},
                new GachaDraw{name="X",pool="Q",time="2026-07-16 18:26:52",stars=3,charId="c_x",at=3L},
                new GachaDraw{name="Y",pool="R",time="2026-04-27 06:16:47",stars=4,charId="c_y",at=2L}
            };
            var unioned=ArkGachaStore.UnionPool(memoryCopy,diskCopy);
            if(unioned.Count!=5 || unioned[0].name!="新" || unioned[1].charId!="c_old" || unioned[1].at!=5L ||
               unioned[2].name!="X" || unioned[3].name!="X" || unioned[4].name!="Y")
                throw new Exception("UnionPool failed to combine external import");
            if(ArkGachaStore.UnionPool(unioned,diskCopy).Count!=5)
                throw new Exception("UnionPool must be idempotent");

            var memArch=new ArkArchive{uid="12345",pools=new Dictionary<string,List<GachaDraw>>{{"リミテッドスカウト",memoryCopy}}};
            var diskArch=new ArkArchive{uid="12345",completedPools=new[]{"仮面舞踏会スカウト"},pools=new Dictionary<string,List<GachaDraw>>{
                {"リミテッドスカウト",diskCopy},
                {"仮面舞踏会スカウト",new List<GachaDraw>{new GachaDraw{name="若葉睦",pool="道化たちの歌",time="2026-02-17 07:31:45",stars=5}}}
            }};
            ArkGachaStore.MergeArchiveInto(memArch,diskArch);
            if(memArch.GetPool("リミテッドスカウト").Count!=5 || memArch.GetPool("仮面舞踏会スカウト").Count!=1 ||
               !memArch.IsComplete("仮面舞踏会スカウト"))
                throw new Exception("MergeArchiveInto lost externally imported pools");
        }finally{try{if(Directory.Exists(tmpDir))Directory.Delete(tmpDir,true);}catch(Exception){}}
    }

    static void CheckArkGachaAnalysis(){
        // Empty pool
        var empty=ArkGachaAnalyzer.Analyze("リミテッドスカウト",new List<GachaDraw>());
        if(empty.totalPulls!=0 || empty.sixStarCount!=0 || empty.currentPity!=0 || empty.nextSixStarRate!=2 ||
           empty.luckTier!=0 || empty.banners.Count!=0)
            throw new Exception("Empty ArkPoolAnalysis failed");

        // Soft pity curve: 0..49 -> 2%, 50 -> 4%, 60 -> 24%, 98 -> 100%
        if(ArkGachaAnalyzer.NextSixStarRatePercent(0)!=2 ||
           ArkGachaAnalyzer.NextSixStarRatePercent(49)!=2 ||
           ArkGachaAnalyzer.NextSixStarRatePercent(50)!=4 ||
           ArkGachaAnalyzer.NextSixStarRatePercent(60)!=24 ||
           ArkGachaAnalyzer.NextSixStarRatePercent(98)!=100)
            throw new Exception("NextSixStarRatePercent formula mismatch");

        if(ArkGachaAnalyzer.PullBarTone(1)!="green" || ArkGachaAnalyzer.PullBarTone(30)!="green" ||
           ArkGachaAnalyzer.PullBarTone(31)!="gold" || ArkGachaAnalyzer.PullBarTone(50)!="gold" ||
           ArkGachaAnalyzer.PullBarTone(51)!="red")
            throw new Exception("PullBarTone thresholds mismatch");

        Func<string,string,int,long,string,string,GachaDraw> mk=(n,p,s,at,t,cid)=>new GachaDraw{
            name=n,pool=p,stars=s,at=at,time=t,charId=cid
        };

        // Limited pool (independent pity per banner):
        // Old banner B1 (oldest->newest): 3*, 5*, 6*(cost 3), 3*, 3* (unhitPity=2)
        // New banner B2 (oldest->newest): 5*, 6*(cost 2, at=200), 6*(cost 1, at=200 -> double 6* + 1-pull!), 4* (unhitPity=1)
        var limitedChrono=new List<GachaDraw>{
            mk("フェン","風雪に誓って",3,100,"2026-04-14 16:00:00","char_123_fang"),
            mk("アーミヤ","風雪に誓って",5,101,"2026-04-14 16:01:00","char_002_amiya"),
            mk("エクシア","風雪に誓って",6,102,"2026-04-14 16:02:00","char_103_angel"),
            mk("メランサ","風雪に誓って",3,103,"2026-04-14 16:03:00","char_208_melan"),
            mk("メランサ","風雪に誓って",3,104,"2026-04-14 16:04:00","char_208_melan"),
            mk("テキサス","約諾",5,200,"2026-10-14 16:05:06","char_102_texas"),
            mk("ケルシー","約諾",6,200,"2026-10-14 16:05:06","char_1052_kalts2"),
            mk("ソーンズ","約諾",6,200,"2026-10-14 16:05:06","char_1039_thorn2"),
            mk("クオーラ","約諾",4,205,"2026-10-15 10:00:00","char_150_snakek")
        };
        limitedChrono.Reverse(); // newest -> oldest
        var lim=ArkGachaAnalyzer.Analyze("リミテッドスカウト",limitedChrono,(jp,cid)=>ArkAvatarCache.ResolveCharId(jp,cid));
        if(!lim.independentBannerPity || lim.totalPulls!=9 || lim.sixStarCount!=3 || lim.fiveStarCount!=2 ||
           lim.fourStarCount!=1 || lim.threeStarCount!=3 || lim.currentPity!=1 || lim.multiGoldBatches!=1 ||
           lim.onePullCount!=1 || Math.Abs(lim.avgSixStarPulls-2.0)>0.001 || lim.minSixStarPulls!=1 || lim.maxSixStarPulls!=3 ||
           lim.banners.Count!=2 || lim.banners[0].poolName!="約諾" || lim.banners[1].poolName!="風雪に誓って")
            throw new Exception("Limited independent pity analysis mismatch");
        // Verify newest banner B2's 6-stars (newest->oldest) are both marked multiGoldCount==2 and cost 1 & 2 (NOT carrying B1's 2 unhit pity!)
        var b2=lim.banners[0];
        if(b2.sixStars.Count!=2 || b2.sixStars[0].pullsCost!=1 || b2.sixStars[0].multiGoldCount!=2 ||
           b2.sixStars[1].pullsCost!=2 || b2.sixStars[1].multiGoldCount!=2 || b2.sixStars[1].fiveStarsBefore.Count!=1 ||
           b2.unhitPity!=1 || lim.banners[1].unhitPity!=2)
            throw new Exception("Limited banner multi-gold or pity reset mismatch");

        // Shared pity pool (スタンダードスカウト): B1's 2 unhit pulls MUST carry into B2's first 6-star -> cost = 2 + 2 = 4!
        var std=ArkGachaAnalyzer.Analyze("スタンダードスカウト",limitedChrono,(jp,cid)=>ArkAvatarCache.ResolveCharId(jp,cid));
        if(std.independentBannerPity || std.banners[0].sixStars[1].pullsCost!=4 || Math.Abs(std.avgSixStarPulls-(8.0/3.0))>0.001)
            throw new Exception("Standard shared pity carry-over mismatch");

        // Avatar charId resolution from JP display name when explicit charId is null
        if(ArkAvatarCache.ResolveCharId("エクシア",null)!="char_103_angel" ||
           ArkAvatarCache.ResolveCharId("アーミヤ",null)!="char_002_amiya" ||
           ArkAvatarCache.ValidCharId("../evil") || !ArkAvatarCache.ValidCharId("char_4222_taraxa"))
            throw new Exception("ArkAvatarCache charId resolution or validation failed");
    }

    static void CheckOcrGachaAnalysis(){
        // Stella Sora Pickup Character (storage 1): dual-track pity, UP/off-banner, 10-pull multi-5* chunking
        var emptyStella=OcrGachaAnalyzer.Analyze(false,"1",160,new List<StellaDraw>());
        if(emptyStella.totalPulls!=0 || emptyStella.fiveStarCount!=0 || emptyStella.pityLimit!=160 ||
           !emptyStella.isPickupPool || !emptyStella.hasSpecialRecruit || emptyStella.hasGuaranteedUp ||
           Math.Abs(emptyStella.nextFiveStarRate-2.0)>0.01)
            throw new Exception("Empty Stella OcrPoolAnalysis failed");

        Func<string,string,string,string,int,bool,StellaDraw> mkS=(id,type,name,banner,stars,up)=>new StellaDraw{
            id=id,type=type,name=name,banner=banner,time="2026/11/17 12:32",storage="1",stars=stars,up=up
        };
        // Chronological:
        // First 10-pull at 12:32 (no 5*), then second 10-pull at 12:32 with BOTH チーシア(5*, off) at idx 13 and レイス(5*, up) at idx 14!
        // Then newer banner 3 pulls (no 5*) -> sinceAnyFive=8, sinceUpFive=8 (wait: 5 after idx 14 in batch + 3 in new banner = 8).
        var sChrono=new List<StellaDraw>();
        for(int i=0;i<10;i++)sChrono.Add(mkS("d211005","disc","寒煙","白銀の武器乙女",3,false));
        for(int i=0;i<3;i++)sChrono.Add(mkS("d211007","disc","希望","白銀の武器乙女",3,false));
        sChrono.Add(mkS("c141","character","チーシア","白銀の武器乙女",5,false)); // pull 14 (cost 14)
        sChrono.Add(mkS("c143","character","レイス","白銀の武器乙女",5,true));    // pull 15 (cost 1 -> 1-pull + double 5*)
        for(int i=0;i<5;i++)sChrono.Add(mkS("c107","character","ティリア","白銀の武器乙女",i==0?4:3,false));
        sChrono.Add(new StellaDraw{id="c125",type="character",name="フリージア",banner="杯に浮かぶ笑顔は茜色",time="2026/12/08 16:43",storage="1",stars=5,up=false}); // pull 6 (cost 6, off-banner!)
        sChrono.Add(new StellaDraw{id="c127",type="character",name="テレサ",banner="杯に浮かぶ笑顔は茜色",time="2026/12/11 04:54",storage="1",stars=4,up=false});
        sChrono.Add(new StellaDraw{id="d212003",type="disc",name="死出の舞踏会",banner="杯に浮かぶ笑顔は茜色",time="2026/12/11 04:54",storage="1",stars=3,up=false});
        sChrono.Reverse(); // newest -> oldest

        var stRes=OcrGachaAnalyzer.Analyze(false,"1",160,sChrono);
        if(stRes.totalPulls!=23 || stRes.fiveStarCount!=3 || stRes.upFiveStarCount!=1 ||
           stRes.sinceAnyFive!=2 || stRes.sinceUpFive!=8 || stRes.latestBannerPulls!=3 ||
           stRes.multiGoldBatches!=1 || stRes.onePullCount!=1 || stRes.banners.Count!=2 ||
           stRes.banners[0].bannerName!="杯に浮かぶ笑顔は茜色" || stRes.banners[1].bannerName!="白銀の武器乙女" ||
           stRes.banners[1].fiveStars.Count!=2 || stRes.banners[1].fiveStars[0].multiGoldCount!=2 ||
           stRes.banners[1].fiveStars[0].pullsCost!=1 || stRes.banners[1].fiveStars[1].pullsCost!=14 ||
           stRes.banners[0].fiveStars[0].pullsCost!=6 || stRes.banners[0].unhitFourStars.Count!=1)
            throw new Exception("Stella Sora OcrGachaAnalyzer calculation mismatch");

        // Concurrent rerun interleaving (A -> B -> A) accumulates current run while excluding an older rerun (>30 days ago).
        var interChrono=new List<StellaDraw>();
        for(int i=0;i<5;i++)interChrono.Add(new StellaDraw{id="d211005",type="disc",name="寒煙",banner="これが私のタカラモノ",time="2026/07/01 12:00",storage="1",stars=3});
        for(int i=0;i<10;i++)interChrono.Add(new StellaDraw{id="d211005",type="disc",name="寒煙",banner="これが私のタカラモノ",time="2026/12/05 12:00",storage="1",stars=3});
        for(int i=0;i<4;i++)interChrono.Add(new StellaDraw{id="d211007",type="disc",name="希望",banner="アイウィルロックユー",time="2026/12/08 05:08",storage="1",stars=i==3?5:3,up=i==3});
        interChrono.Add(new StellaDraw{id="d211005",type="disc",name="寒煙",banner="これが私のタカラモノ",time="2026/12/09 18:00",storage="1",stars=3});
        interChrono.Add(new StellaDraw{id="d211005",type="disc",name="寒煙",banner="これが私のタカラモノ",time="2026/12/10 10:00",storage="1",stars=3});
        interChrono.Reverse(); // newest -> oldest
        var interRes=OcrGachaAnalyzer.Analyze(false,"1",160,interChrono);
        var interStats=StellaGachaStore.ComputeStats(interChrono,160);
        if(interRes.banners.Count!=3 || interRes.latestBannerPulls!=12 || interStats.latestBannerPulls!=12 ||
           interRes.sinceAnyFive!=2 || interRes.sinceUpFive!=2 ||
           interRes.banners[1].fiveStars.Count!=1 || interRes.banners[1].fiveStars[0].pullsCost!=19)
            throw new Exception("Interleaved banner run calculation mismatch: analysis="+interRes.latestBannerPulls+" stats="+interStats.latestBannerPulls+" banners="+interRes.banners.Count);

        // Azur Promilia exact soft/high/hard pity probability curves
        if(Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"1",69,69,0)-0.8)>0.01 || // pull 70 = 0.8%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"1",70,70,0)-2.8)>0.01 || // pull 71 = 2.8%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"1",79,79,0)-20.8)>0.01 || // pull 80 = 20.8%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"1",80,80,0)-28.8)>0.01 || // pull 81 = 28.8%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"1",89,89,0)-100.0)>0.01 || // pull 90 = 100%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"2",59,59,0)-1.2)>0.01 || // anima pull 60 = 1.2%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"2",60,60,0)-3.2)>0.01 || // anima pull 61 = 3.2%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"2",70,70,0)-29.2)>0.01 || // anima pull 71 = 29.2%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"2",79,79,0)-100.0)>0.01 || // anima pull 80 = 100%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"8",29,29,0)-100.0)>0.01 || // beginner pull 30 = 100%
           Math.Abs(OcrGachaAnalyzer.NextFiveStarRatePercent(true,"8",29,29,1)-0.8)>0.01)      // beginner pull 30 with 5* = 0.8%
            throw new Exception("Azur Promilia probability curve mismatch");

        // Azur Promilia guaranteed-UP limited pool (storage 1) + cross-banner pity carry-over
        var apChrono=new List<StellaDraw>();
        for(int i=0;i<29;i++)apChrono.Add(new StellaDraw{id="a10014",type="anima",name="疑心",banner="桃花の契り",time="2026-11-26 14:08",storage="1",stars=3});
        apChrono.Add(new StellaDraw{id="h101010",type="character",name="塗山小玉",banner="桃花の契り",time="2026-11-26 19:19",storage="1",stars=5,up=false});
        for(int i=0;i<70;i++)apChrono.Add(new StellaDraw{id="a10062",type="anima",name="道を分かつとも",banner="焔心を秘めし刀",time="2026-12-17 12:18",storage="1",stars=i%10==0?4:3});
        apChrono.Reverse(); // newest -> oldest
        var apRes=OcrGachaAnalyzer.Analyze(true,"1",90,apChrono);
        if(!apRes.isAzupro || !apRes.hasGuaranteedUp || apRes.totalPulls!=100 || apRes.fiveStarCount!=1 ||
           apRes.upFiveStarCount!=1 || apRes.sinceAnyFive!=70 || apRes.sinceUpFive!=70 ||
           Math.Abs(apRes.nextFiveStarRate-2.8)>0.01 || apRes.banners.Count!=2 ||
           apRes.banners[1].fiveStars[0].pullsCost!=30 || apRes.banners[0].fiveStars.Count!=0)
            throw new Exception("Azur Promilia OcrGachaAnalyzer calculation mismatch");

        // Data-driven Azur Promilia portrait index parsing from upstream catalog.js / names.js
        string sampleCatalog="character('xiaoyu', 5),\ncharacter('lan-xiangzi', 5, 'png'),\n{ id: 'flower', rarity: 5, image: '/assets/portraits/flower.jpg' },\n{ id: 'bad', rarity: 5, image: '/assets/portraits/../evil.png' },";
        string sampleNames="export const characterNames = {\n  xiaoyu: { en: 'Xiaoyu', ja: '塗山小玉', 'zh-Hans': '涂山小玉' },\n  'lan-xiangzi': { en: 'Lan', ja: '蘭香子', 'zh-Hans': '兰香子' },\n};\nexport const limitedItemNames = {\n  flower: { en: 'Flower', ja: '花ノ舞', 'zh-Hans': '花之舞' },\n  bad: { en: 'Bad', ja: '不正', 'zh-Hans': '不正' },\n};";
        var parsedPortraits=AzuproCatalogUpdate.ParsePortraitIndex(sampleCatalog,sampleNames);
        if(!parsedPortraits.ContainsKey("jp:塗山小玉") || parsedPortraits["jp:塗山小玉"]!="xiaoyu.webp" ||
           !parsedPortraits.ContainsKey("cn:兰香子") || parsedPortraits["cn:兰香子"]!="lan-xiangzi.png" ||
           !parsedPortraits.ContainsKey("jp:花ノ舞") || parsedPortraits["jp:花ノ舞"]!="flower.jpg" ||
           parsedPortraits.ContainsKey("jp:不正"))
            throw new Exception("AzuproCatalogUpdate.ParsePortraitIndex failed");

        var azuCat=StellaCatalog.Load(Path.Combine(Store.Root,"dicts","azupro-i18n.json"),StellaCatalog.AzuproDefaultStorages);
        if(azuCat.ResolveIcon("h101010","塗山小玉")!="xiaoyu.webp" ||
           azuCat.ResolveIcon("","蘭香子")!="lan-xiangzi.png" ||
           azuCat.ResolveIcon("a10122","花ノ舞")!="flower.jpg" ||
           azuCat.ResolveIcon("a10014","疑心")!=null)
            throw new Exception("Azupro catalog ResolveIcon mismatch");

        // Avatar key resolution & URL safety
        string url,cachePath;
        if(OcrAvatarCache.ResolveKey(false,"c121","character","カエデ")!="nova:c121" ||
           !OcrAvatarCache.TryResolveRemote("nova:c121",out url,out cachePath) ||
           !url.EndsWith("/head_12101_S.webp") || !cachePath.EndsWith("c121_s.webp") ||
           OcrAvatarCache.ResolveKey(false,"d214001","disc","在りし日の記憶")!="nova:d214001" ||
           !OcrAvatarCache.TryResolveRemote("nova:d214001",out url,out cachePath) || !url.EndsWith("/outfit_4001.webp") ||
           OcrAvatarCache.ResolveKey(true,"h101010","character","塗山小玉",azuCat.ResolveIcon("h101010","塗山小玉"))!="azupro:xiaoyu.webp" ||
           !OcrAvatarCache.TryResolveRemote("azupro:xiaoyu.webp",out url,out cachePath) || !url.EndsWith("/xiaoyu.webp") ||
           OcrAvatarCache.ResolveKey(true,"","character","蘭香子",azuCat.ResolveIcon("","蘭香子"))!="azupro:lan-xiangzi.png" ||
           OcrAvatarCache.ResolveKey(true,"a10122","anima","花ノ舞",azuCat.ResolveIcon("a10122","花ノ舞"))!="azupro:flower.jpg" ||
           OcrAvatarCache.ResolveKey(true,"a10014","anima","疑心",azuCat.ResolveIcon("a10014","疑心"))!=null ||
           OcrAvatarCache.ResolveKey(true,"h101010","character","塗山小玉","../evil.png")!=null ||
           OcrAvatarCache.TryResolveRemote("azupro:../evil.png",out url,out cachePath))
            throw new Exception("OcrAvatarCache resolution or validation failed");
    }

    static async Task CheckGameSunset(){
        var bundled=GameSunset.ParseRules(File.ReadAllText(GameSunset.BundledFile));
        if(bundled==null || !bundled.ContainsKey("BlueArchive_JP") ||
           bundled["BlueArchive_JP"].retireAt!="2027-01-20T11:00:00+09:00")
            throw new Exception("Bundled config/sunset.json should schedule BlueArchive_JP retireAt for 2027-01-20 11:00 JST");
        if(GameSunset.ParseRules("{bad")!=null || GameSunset.ParseRules(@"{""BlueArchive_JP"":{""retireAt"":""not-a-date""}}")!=null)
            throw new Exception("Invalid sunset rules must be rejected");

        var cfg=new Settings();
        var activeGames=new[]{
            new Game{id="Arknights_JP"},new Game{id="BlueArchive_JP"},
            new Game{id="StellaSora_JP"},new Game{id="MajSoul_JP"},new Game{id="AZUPRO_JP"}
        };
        var schedule=GameSunset.ParseRules(@"{""BlueArchive_JP"":{""retireAt"":""2027-01-14T11:00:00+09:00""}}");
        var beforeCutoff=new DateTimeOffset(2027,1,14,1,59,0,TimeSpan.Zero); // 10:59 JST
        if(GameSunset.ApplySchedule(cfg,schedule,beforeCutoff) || GameSunset.FilterActiveGames(activeGames,cfg).Length!=5)
            throw new Exception("Game must stay active before retireAt cutoff");

        var atCutoff=new DateTimeOffset(2027,1,14,2,0,0,TimeSpan.Zero); // 11:00 JST
        if(!GameSunset.ApplySchedule(cfg,schedule,atCutoff) || !GameSunset.IsRetired(cfg,"BlueArchive_JP"))
            throw new Exception("Game must retire once UTC clock passes retireAt");
        var remaining=GameSunset.FilterActiveGames(activeGames,cfg);
        if(remaining.Length!=4 || remaining.Any(g=>g.id=="BlueArchive_JP"))
            throw new Exception("FilterActiveGames did not hide retired BlueArchive_JP");

        // Permanent lock: clearing remote rules afterward never un-retires a locked game.
        if(GameSunset.ApplySchedule(cfg,new Dictionary<string,SunsetRule>(),atCutoff) ||
           GameSunset.FilterActiveGames(activeGames,cfg).Length!=4)
            throw new Exception("Retired lock must remain permanent");

        string tmpDir=Path.Combine(Store.Root,"work","yostar-id-tests","sunset-test-"+Guid.NewGuid().ToString("N"));
        string cached=Path.Combine(tmpDir,"sunset.json");
        string tmpBundled=Path.Combine(tmpDir,"bundled-sunset.json");
        try{
            Directory.CreateDirectory(tmpDir);
            File.WriteAllText(tmpBundled,@"{""BlueArchive_JP"":{""retireAt"":null}}");
            var cfg2=new Settings();
            bool retired=await GameSunset.SyncRemoteAsync(cfg2,tmpBundled,cached,url=>Task.FromResult(Tuple.Create(
                @"{""BlueArchive_JP"":{""retireAt"":""2027-01-14T11:00:00+09:00""}}",
                (DateTimeOffset?)new DateTimeOffset(2027,1,14,2,5,0,TimeSpan.Zero))));
            if(!retired || !GameSunset.IsRetired(cfg2,"BlueArchive_JP") || !File.Exists(cached))
                throw new Exception("SyncRemoteAsync failed to cache and apply remote cutoff");
            string snapshot=File.ReadAllText(cached);
            bool badReply=await GameSunset.SyncRemoteAsync(cfg2,tmpBundled,cached,url=>Task.FromResult(Tuple.Create(
                @"corrupt", (DateTimeOffset?)DateTimeOffset.UtcNow)));
            if(badReply || File.ReadAllText(cached)!=snapshot)
                throw new Exception("Corrupt remote reply overwrote valid sunset cache");
        }finally{try{if(Directory.Exists(tmpDir))Directory.Delete(tmpDir,true);}catch(Exception){}}
    }

    static async Task CheckSelfUpdater(){
        if(!SelfUpdater.AllowedDownloadHost(new Uri("https://github.com/AnitsuriW/YostarLauncher/releases/download/v1.3.0/YostarLauncher-v1.3.0.zip")) ||
           !SelfUpdater.AllowedDownloadHost(new Uri("https://objects.githubusercontent.com/github-production-release-asset/test.zip")) ||
           !SelfUpdater.AllowedDownloadHost(new Uri("https://release-assets.githubusercontent.com/test.zip")) ||
           SelfUpdater.AllowedDownloadHost(new Uri("http://github.com/test.zip")) ||
           SelfUpdater.AllowedDownloadHost(new Uri("https://github.com:8443/test.zip")) ||
           SelfUpdater.AllowedDownloadHost(new Uri("https://user:pass@github.com/test.zip")) ||
           SelfUpdater.AllowedDownloadHost(new Uri("https://evil.example.com/test.zip")))
            throw new Exception("AllowedDownloadHost validation failed");

        var now=new DateTimeOffset(2026,12,20,12,0,0,TimeSpan.Zero);
        if(!SelfUpdater.ShouldAutoCheck(new Settings(),now) ||
           SelfUpdater.ShouldAutoCheck(new Settings{lastUpdateCheckUtc=now.AddHours(-1).ToString("o")},now) ||
           !SelfUpdater.ShouldAutoCheck(new Settings{lastUpdateCheckUtc=now.AddHours(-6).ToString("o")},now))
            throw new Exception("ShouldAutoCheck interval logic failed");

        string notes=SelfUpdater.FormatReleaseNotes("### 新特性\r\n- 支持 **自动更新**\r\n- 修复 [链接](https://github.com/AnitsuriW/YostarLauncher) 问题\r\n\r\n\r\n`test`");
        if(!notes.Contains("新特性") || !notes.Contains("• 支持 自动更新") || !notes.Contains("• 修复 链接 问题") ||
           notes.Contains("###") || notes.Contains("**") || notes.Contains("`") || notes.Contains("\n\n\n"))
            throw new Exception("FormatReleaseNotes cleanup failed: "+notes);
        if(String.IsNullOrWhiteSpace(SelfUpdater.FormatReleaseNotes("")))
            throw new Exception("Blank release notes should return localized fallback");

        string validJson=@"{
            ""tag_name"":""v1.3.0"",
            ""name"":""v1.3.0 更新"",
            ""body"":""### 更新内容\n- 新增启动器自动更新"",
            ""html_url"":""https://github.com/AnitsuriW/YostarLauncher/releases/tag/v1.3.0"",
            ""draft"":false,
            ""prerelease"":false,
            ""assets"":[
                {""name"":""YostarLauncher-v1.3.0.zip"",""browser_download_url"":""https://github.com/AnitsuriW/YostarLauncher/releases/download/v1.3.0/YostarLauncher-v1.3.0.zip"",""size"":12345},
                {""name"":""SHA256SUMS.txt"",""browser_download_url"":""https://github.com/AnitsuriW/YostarLauncher/releases/download/v1.3.0/SHA256SUMS.txt"",""size"":120}
            ]
        }";
        var cur=new Version(1,2,5,0);
        var rel=SelfUpdater.ParseRelease(validJson,cur);
        if(rel==null || rel.version!="1.3.0" || rel.zipName!="YostarLauncher-v1.3.0.zip" || rel.zipSize!=12345 || !rel.notes.Contains("• 新增启动器自动更新"))
            throw new Exception("ParseRelease valid release failed");
        if(SelfUpdater.ParseRelease(validJson,new Version(1,3,0,0))!=null ||
           SelfUpdater.ParseRelease(validJson,new Version(1,4,0,0))!=null)
            throw new Exception("ParseRelease must return null when current >= remote");
        if(SelfUpdater.ParseRelease(validJson.Replace(@"""prerelease"":false",@"""prerelease"":true"),cur)!=null ||
           SelfUpdater.ParseRelease(validJson.Replace(@"""draft"":false",@"""draft"":true"),cur)!=null ||
           SelfUpdater.ParseRelease(validJson.Replace("SHA256SUMS.txt","OTHER.txt"),cur)!=null ||
           SelfUpdater.ParseRelease(validJson.Replace("https://github.com/AnitsuriW/YostarLauncher/releases/download","https://evil.example.com/download"),cur)!=null)
            throw new Exception("ParseRelease safety filters failed");

        var mockCheck=await SelfUpdater.CheckLatestAsync(cur,url=>Task.FromResult(validJson));
        if(!mockCheck.checkedOk || mockCheck.release==null || mockCheck.release.version!="1.3.0")
            throw new Exception("CheckLatestAsync mock failed");

        string sampleHash="0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        string sumsBody=sampleHash+"  *./YostarLauncher-v1.3.0.zip\r\n";
        if(SelfUpdater.ParseSha256Sums(sumsBody,"YostarLauncher-v1.3.0.zip")!=sampleHash ||
           SelfUpdater.ParseSha256Sums(sumsBody,"other.zip")!=null ||
           SelfUpdater.ParseSha256Sums("short  YostarLauncher-v1.3.0.zip","YostarLauncher-v1.3.0.zip")!=null)
            throw new Exception("ParseSha256Sums failed");

        string tmpDir=Path.Combine(Store.Root,"work","yostar-id-tests","update-test-"+Guid.NewGuid().ToString("N"));
        try{
            Directory.CreateDirectory(tmpDir);
            string goodZip=Path.Combine(tmpDir,"good.zip");
            using(var archive=ZipFile.Open(goodZip,ZipArchiveMode.Create)){
                var exeEntry=archive.CreateEntry("Yostar Launcher.exe");
                using(var w=new StreamWriter(exeEntry.Open()))w.Write("MZ");
                var cfgEntry=archive.CreateEntry("config/sunset.json");
                using(var w=new StreamWriter(cfgEntry.Open()))w.Write("{}");
            }
            string actualHash=SelfUpdater.ComputeSha256(goodZip);
            if(!SelfUpdater.VerifySha256(goodZip,actualHash) ||
               SelfUpdater.VerifySha256(goodZip,new string('0',64)))
                throw new Exception("VerifySha256 check failed");

            string staging=Path.Combine(tmpDir,"staging");
            SelfUpdater.ExtractSafely(goodZip,staging);
            if(!File.Exists(Path.Combine(staging,"Yostar Launcher.exe")) ||
               !File.Exists(Path.Combine(staging,"config","sunset.json")))
                throw new Exception("ExtractSafely did not extract expected files");

            string slipZip=Path.Combine(tmpDir,"slip.zip");
            using(var archive=ZipFile.Open(slipZip,ZipArchiveMode.Create)){
                var badEntry=archive.CreateEntry("../evil.txt");
                using(var w=new StreamWriter(badEntry.Open()))w.Write("bad");
            }
            bool slipBlocked=false;
            try{SelfUpdater.ExtractSafely(slipZip,staging);}catch(InvalidDataException){slipBlocked=true;}
            if(!slipBlocked)throw new Exception("ExtractSafely failed to reject zip slip path traversal");

            string dataZip=Path.Combine(tmpDir,"protected.zip");
            using(var archive=ZipFile.Open(dataZip,ZipArchiveMode.Create)){
                var exeEntry=archive.CreateEntry("Yostar Launcher.exe");
                using(var w=new StreamWriter(exeEntry.Open()))w.Write("MZ");
                var dataEntry=archive.CreateEntry("data/settings.json");
                using(var w=new StreamWriter(dataEntry.Open()))w.Write("{}");
            }
            bool protectedBlocked=false;
            try{SelfUpdater.ExtractSafely(dataZip,staging);}catch(InvalidDataException){protectedBlocked=true;}
            if(!protectedBlocked)throw new Exception("ExtractSafely failed to reject protected directory overwrite");

            string scriptPath=Path.Combine(tmpDir,"apply-update.ps1");
            SelfUpdater.WriteApplyScript(scriptPath,staging,tmpDir,0);
            string scriptText=File.ReadAllText(scriptPath,Encoding.UTF8);
            if(!scriptText.Contains("Yostar Launcher.exe") || !scriptText.Contains("$distDirs = @('assets', 'config', 'dicts', 'docs', 'scripts', 'src')"))
                throw new Exception("WriteApplyScript content mismatch");
        }finally{try{if(Directory.Exists(tmpDir))Directory.Delete(tmpDir,true);}catch(Exception){}}
    }
 }

 internal sealed partial class YostarId {
    [StructLayout(LayoutKind.Sequential)]
    struct ScreenBounds {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd,out ScreenBounds bounds);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    bool FitsPageSlot(){
        var slot=Find<Grid>("PageHost");
        ScreenBounds bounds;
        if(surface==null || !IsWindowVisible(surface.Handle) ||
           GetWindow(surface.Handle,4)!=new WindowInteropHelper(owner).Handle ||
           !GetWindowRect(surface.Handle,out bounds) || slot.ActualHeight<150 || slot.ActualWidth<350)return false;
        var top=slot.PointToScreen(new Point());
        var bottom=slot.PointToScreen(new Point(slot.ActualWidth,slot.ActualHeight));
        return Math.Abs(top.X-bounds.Left)<=1 && Math.Abs(top.Y-bounds.Top)<=1 &&
               Math.Abs(bottom.X-bounds.Right)<=1 && Math.Abs(bottom.Y-bounds.Bottom)<=1;
    }
    static void Require(bool value,string failure){
        if(!value)throw new Exception(failure);
    }
    internal static async Task Until(Func<bool> condition,string message){
        var watch=Stopwatch.StartNew();
        while(!condition()){
            if(watch.Elapsed.TotalSeconds>8)throw new TimeoutException(message);
            await Task.Delay(60);
        }
    }

    bool signed,unavailable,redirect,unexpected,leaked,missingDeviceList,emptyGachaMenu,detailUnavailable,sessionTimeout;
    bool arkSecondDeviceDeleted;
    string arkTransCode="",novaTransCode="NOVA-INIT-CODE";
    int reissueCount;
    readonly List<string> paths=new List<string>();
    static string ReadRequestBody(CoreWebView2WebResourceRequest request){
        if(request.Content==null)return "";
        using(var reader=new StreamReader(request.Content,Encoding.UTF8))return reader.ReadToEnd();
    }
    void ServeFixtures(CoreWebView2 core){
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        core.WebMessageReceived+=(s,e)=>{
            string raw=e.WebMessageAsJson;
            if(raw.Contains("SENSITIVE"))leaked=true;
        };
        core.WebResourceRequested+=(s,e)=>{
            string url=e.Request.Uri;
            bool official=Official(url);
            string path=new Uri(url).AbsolutePath;
            string method=e.Request.Method;
            int status=200;
            string headers="Cache-Control: no-store\r\n";
            string body="<title>test</title>";
            if(path=="/api/user/third/auth"){
                if(!official || method!="GET" || new Uri(url).Query.Contains("authId="))unexpected=true;
                e.Response=core.Environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes("<title>in-app-google</title>")),
                    200,"OK",headers+"Content-Type: text/html; charset=utf-8\r\n");
                return;
            }
            bool writeApi=path=="/api/device/delete" || path=="/api/transcode/gen";
            if(!official || (writeApi?method!="POST":method!="GET"))unexpected=true;
            if(path.StartsWith("/api/")){
                paths.Add(method+" "+path);
                var h=e.Request.Headers;
                if(!h.Contains("lang") || h.GetHeader("lang")!="ja" ||
                   !h.Contains("Accept") || h.GetHeader("Accept")!="application/json, text/plain, */*")unexpected=true;
                if(writeApi && (!h.Contains("Content-Type") || !h.GetHeader("Content-Type").StartsWith("application/json")))
                    unexpected=true;
                string data="null";
                bool rawResponse=false;
                switch(path){
                    case "/api/user/detail":
                        data=@"{""yostar"":{""nickname"":""テスト名"",""email"":""SENSITIVE""}}";
                        break;
                    case "/api/user/game-list":
                        data=@"[{""key"":""azur"",""playerInfo"":{""uid"":""SENSITIVE""}},
                                {""key"":""ark"",""playerInfo"":{""uid"":""00042"",""level"":72,""serverName"":""A"",""nickname"":""Player""},""userInfo"":{""transCode"":""SENSITIVE""}},
                                {""key"":""nova"",""playerInfo"":{""uid"":""00099"",""level"":53,""nickname"":""Hikari""},""userInfo"":{""transCode"":""SENSITIVE""}},
                                {""key"":""mj"",""playerInfo"":{""uid"":""0400"",""level3"":""three"",""level4"":""four""}},
                                {""key"":""unknown"",""playerInfo"":null}]";
                        break;
                    case "/api/device":
                        if(missingDeviceList){
                            data=@"[{""key"":""ark"",""pid"":""JP-AK"",""isActive"":true}]";
                            break;
                        }
                        string arkDevices=arkSecondDeviceDeleted
                            ? @"[{""id"":""1000000002"",""deviceId"":""uuid-pc-2"",""deviceType"":""Windows"",""deviceModel"":""PC"",""lastLoginAt"":1700000000}]"
                            : @"[{""id"":""1000000001"",""deviceId"":""uuid-ios-1"",""deviceType"":""iOS"",""deviceModel"":""Phone"",""lastLoginAt"":1},
                                 {""id"":""1000000002"",""deviceId"":""uuid-pc-2"",""deviceType"":""Windows"",""deviceModel"":""PC"",""lastLoginAt"":1700000000}]";
                        data=@"[{""key"":""mj"",""pid"":""JP-MJ"",""isActive"":false,""deviceList"":[{""id"":""SENSITIVE"",""deviceId"":""SENSITIVE"",""deviceModel"":""SENSITIVE""}]},
                                {""key"":""azur"",""pid"":""JP-AZURLANE"",""isActive"":true,""deviceList"":[{""id"":""SENSITIVE"",""deviceId"":""SENSITIVE"",""deviceModel"":""SENSITIVE""}]},
                                {""key"":""ark"",""pid"":""JP-AK"",""isActive"":true,""deviceList"":"+arkDevices+@"}]";
                        break;
                    case "/api/device/delete": {
                        var payload=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(ReadRequestBody(e.Request));
                        if(payload==null || payload.Count!=2 || !payload.ContainsKey("id") || !payload.ContainsKey("deviceId"))
                            unexpected=true;
                        else if(signed && !unavailable && !redirect && !sessionTimeout &&
                                (string)payload["id"]=="1000000001" && (string)payload["deviceId"]=="uuid-ios-1"){
                            arkSecondDeviceDeleted=true;
                            status=201;
                            data="null";
                        }else if(signed && !unavailable && !redirect && !sessionTimeout){
                            rawResponse=true;
                            body=@"{""code"":500001,""message"":""not found"",""data"":null}";
                        }
                        break;
                    }
                    case "/api/game/gacha-types":
                        if(new Uri(url).Query!="?key=ark")unexpected=true;
                        data=emptyGachaMenu?@"{""types"":[],""default"":0}":
                            @"{""types"":[""テスト + & 限定"",""空のスカウト""],""default"":1}";
                        break;
                    case "/api/game/gachas":
                        string query=Uri.UnescapeDataString(new Uri(url).Query.Replace("+"," "));
                        if(query=="?key=ark&index=1&size=10&type=空のスカウト")data=@"{""count"":0,""rows"":[]}";
                        else if(query=="?key=ark&index=2&size=10&type=テスト + & 限定")
                            data=@"{""count"":11,""rows"":[{""charName"":""テスト"",""star"":""6星"",""poolName"":""池"",
                                 ""typeName"":""テスト + & 限定"",""atStr"":""2026-12-01 18:30:00"",""charId"":""char_103_angel"",
                                 ""poolId"":""POOL_01"",""type"":""LIMITED"",""at"":1796117400000,""extraSecret"":""SENSITIVE""}]}";
                        else if(query=="?key=ark&index=3&size=10&type=テスト + & 限定" ||
                                query=="?key=ark&index=1&size=10&type=テスト + & 限定")data=@"{""count"":11,""rows"":[]}";
                        else unexpected=true;
                        break;
                    case "/api/transcode":
                        data=@"[{""key"":""azur"",""pid"":""JP-AZURLANE"",""isActive"":true,""ver"":""2"",""userInfo"":{""uid2"":1,""uid4"":""SENSITIVE"",""transCode"":""SENSITIVE""}},
                                {""key"":""mj"",""pid"":""JP-MJ"",""isActive"":false,""ver"":""2"",""userInfo"":{""uid2"":2,""uid4"":""SENSITIVE"",""transCode"":""SENSITIVE""}},
                                {""key"":""ark"",""pid"":""JP-AK"",""isActive"":true,""ver"":""2"",""userInfo"":{""uid2"":10000001,""uid4"":""90000000003"",""transCode"":""""}},
                                {""key"":""nova"",""pid"":""JP-NOVA"",""isActive"":true,""ver"":""4"",""userInfo"":{""uid2"":0,""uid4"":""90000000001"",""transCode"":"""+novaTransCode+@"""}}]";
                        break;
                    case "/api/transcode/detail": {
                        if(detailUnavailable){status=503;break;}
                        string q=new Uri(url).Query;
                        if(q=="?pid=JP-AK")
                            data=@"{""key"":""ark"",""pid"":""JP-AK"",""isActive"":true,""ver"":""2"",""userInfo"":{""uid2"":10000001,""uid4"":""90000000003"",""transCode"":"""+arkTransCode+@"""}}";
                        else if(q=="?pid=JP-NOVA")
                            data=@"{""key"":""nova"",""pid"":""JP-NOVA"",""isActive"":true,""ver"":""4"",""userInfo"":{""uid2"":0,""uid4"":""90000000001"",""transCode"":"""+novaTransCode+@"""}}";
                        else unexpected=true;
                        break;
                    }
                    case "/api/transcode/gen": {
                        var payload=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(ReadRequestBody(e.Request));
                        if(payload==null || payload.Count!=2 || !payload.ContainsKey("uid") || !payload.ContainsKey("pid"))
                            unexpected=true;
                        else if(signed && !unavailable && !redirect && !sessionTimeout){
                            string pid=(string)payload["pid"];
                            string uid=(string)payload["uid"];
                            if(pid=="JP-AK" && uid=="90000000003"){
                                arkTransCode="ARK-FRESH-"+(++reissueCount);
                                status=201;
                                data=@"{""transCode"":"""+arkTransCode+@"""}";
                            }else if(pid=="JP-NOVA" && uid=="90000000001"){
                                novaTransCode="NOVA-FRESH-"+(++reissueCount);
                                status=201;
                                data=@"{""transCode"":"""+novaTransCode+@"""}";
                            }else{
                                rawResponse=true;
                                body=@"{""code"":100150,""message"":""invalid uid"",""data"":null}";
                            }
                        }
                        break;
                    }
                    default: unexpected=true;break;
                }
                headers+="Content-Type: application/json; charset=utf-8\r\n";
                if(!rawResponse){
                    if(!signed)body="{\"code\":401}";
                    else if(sessionTimeout)body="{\"code\":100403}";
                    else body="{\"code\":0,\"message\":\"ok\",\"data\":"+data+"}";
                }
                if(unavailable)status=503;
                if(redirect){status=302;headers+="Location: https://example.invalid/blocked\r\n";}
            }else{
                headers+="Content-Type: text/html; charset=utf-8\r\n";
                if(path=="/")body+="<button>登録&amp;ログイン</button>";
                if(path=="/login" && new Uri(url).Query.Contains("oauthToken=MOCK-GOOGLE-TOKEN")){
                    signed=true;
                    body+="<script>location.replace('/user');</script>";
                }
                if(path=="/user")body+="<button>ログアウト</button>";
            }
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)),
                status,status==200?"OK":status==201?"Created":"Other",headers);
        };
    }

    async Task CheckSession(){
        Require(!Official("file:///C:/test") && !Official("http://account.yostar.co.jp/") &&
                !Official("https://example.test@account.yostar.co.jp/") && !Official("javascript:void(0)") &&
                !Official(Store.Payment) && !Official("https://account.yostar.co.jp.example.test/") &&
                !Official("https://account.yostar.co.jp:444/"),"origin filtering");
        await Initialize();
        var core=view.CoreWebView2;
        Require(!core.Settings.AreHostObjectsAllowed && !core.Settings.IsPasswordAutosaveEnabled &&
                !core.Settings.IsGeneralAutofillEnabled,"browser settings");
        ServeFixtures(core);
        var login=OpenLoginAsync();
        await Until(()=>loaded,"account page");
        await Until(FitsPageSlot,"verification panel placement");
        owner.Left+=30;
        owner.Height+=42;
        await Until(FitsPageSlot,"follow launcher position and size");
        Require(Window.GetWindow(panel)==owner && panel.IsVisible && panel.Width==488,
                "verification must be hosted in the launcher");
        Require(paths.Count==0 && !login.IsCompleted,"no requests while entering verification");
        CheckIdentity(true);
        await Until(()=>!checking,"guest response");
        Require(panel.IsVisible && !login.IsCompleted,"guest is not signed in");

        string extUrl,extId;
        Require(TryBuildExternalGoogleAuthUrl("https://account.yostar.co.jp/api/user/third/auth?channel=google&action=third_login&path=/login",out extUrl,out extId) &&
                !String.IsNullOrEmpty(extId) && extUrl.Contains("path=/google&authId="+extId),
                "external google oauth URL builder");
        string sampleAuthId=extId;
        Require(!TryBuildExternalGoogleAuthUrl("https://account.yostar.co.jp/api/user/third/auth?channel=apple&action=third_login&path=/login",out extUrl,out extId) &&
                !TryBuildExternalGoogleAuthUrl("https://account.yostar.co.jp/api/user/third/auth?channel=google&action=third_account_link&path=/login",out extUrl,out extId) &&
                !TryBuildExternalGoogleAuthUrl("https://example.invalid/api/user/third/auth?channel=google&action=third_login",out extUrl,out extId),
                "external google oauth URL filters");

        string parsedCb,cbErr;
        Require(TryParseExternalGoogleCallback("https://account.yostar.co.jp/google?action=third_login&channel=google&oauthToken=TOK%2B1%2F2%3D&authId="+sampleAuthId,sampleAuthId,out parsedCb,out cbErr) &&
                parsedCb==Store.Account.TrimEnd('/')+"/login?action=third_login&channel=google&oauthToken=TOK%2B1%2F2%3D",
                "parse encoded external google callback URL");
        Require(TryParseExternalGoogleCallback("https://account.yostar.co.jp/google?action%3Dthird_login%26channel%3Dgoogle%26oauthToken%3DDOUBLE_TOK%26authId%3D"+sampleAuthId,sampleAuthId,out parsedCb,out cbErr) &&
                parsedCb==Store.Account.TrimEnd('/')+"/login?action=third_login&channel=google&oauthToken=DOUBLE_TOK",
                "parse double-encoded external google callback URL");
        Require(!TryParseExternalGoogleCallback("https://account.yostar.co.jp/google?action=third_login&channel=google&oauthToken=TOK&authId=other",sampleAuthId,out parsedCb,out cbErr) && cbErr=="mismatch",
                "reject mismatched authId");
        Require(!TryParseExternalGoogleCallback("https://account.yostar.co.jp/google?action=third_login&channel=google&authId="+sampleAuthId,sampleAuthId,out parsedCb,out cbErr) && cbErr=="missing_token",
                "reject missing oauthToken");
        Require(!TryParseExternalGoogleCallback("https://account.yostar.co.jp/login?action=third_login&channel=google&oauthToken=TOK&authId="+sampleAuthId,sampleAuthId,out parsedCb,out cbErr) && cbErr=="invalid_url",
                "reject non-/google path");
        Require(!TryParseExternalGoogleCallback("https://example.invalid/google?action=third_login&channel=google&oauthToken=TOK&authId="+sampleAuthId,sampleAuthId,out parsedCb,out cbErr) && cbErr=="invalid_url",
                "reject untrusted origin");

        string launchedGoogle=null;
        OpenExternalBrowser=u=>{ launchedGoogle=u; };
        core.Navigate(Store.Account+"api/user/third/auth?channel=google&action=third_login&path=/login");
        await Until(()=>launchedGoogle!=null && Find<StackPanel>("GoogleAuthBox").Visibility==Visibility.Visible && !IsWindowVisible(surface.Handle),
                    "external google auth UI and browser launch");
        Require(launchedGoogle.StartsWith(Store.Account+"api/user/third/auth?channel=google&action=third_login&path=/google&authId="),
                "unexpected external google auth URL: "+launchedGoogle);

        loaded=false;
        ((IInvokeProvider)new ButtonAutomationPeer(Button("UseInAppGoogle")).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(()=>Find<StackPanel>("GoogleAuthBox").Visibility!=Visibility.Visible && loaded && IsWindowVisible(surface.Handle),
                    "in-app google fallback navigation");

        launchedGoogle=null;
        core.Navigate(Store.Account+"api/user/third/auth?channel=google&action=third_login&path=/login");
        await Until(()=>launchedGoogle!=null && Find<StackPanel>("GoogleAuthBox").Visibility==Visibility.Visible && !IsWindowVisible(surface.Handle),
                    "re-intercept google oauth after one-shot fallback");
        var authMatch=System.Text.RegularExpressions.Regex.Match(launchedGoogle,@"authId=([^&]+)");
        Require(authMatch.Success,"missing authId in launched external google URL");
        string activeAuthId=Uri.UnescapeDataString(authMatch.Groups[1].Value);

        ReadClipboardText=()=>"https://account.yostar.co.jp/google?action=third_login&channel=google&oauthToken=BAD&authId=wrong-id";
        ((IInvokeProvider)new ButtonAutomationPeer(Button("PasteGoogleUrl")).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(()=>Find<TextBlock>("GoogleAuthError").Visibility==Visibility.Visible,
                    "invalid clipboard callback must display inline error");
        Require(Find<StackPanel>("GoogleAuthBox").Visibility==Visibility.Visible,
                "google auth box should stay open after invalid callback error");

        ReadClipboardText=()=>Store.Account.TrimEnd('/')+"/google?action=third_login&channel=google&oauthToken=MOCK-GOOGLE-TOKEN&authId="+Uri.EscapeDataString(activeAuthId);
        ((IInvokeProvider)new ButtonAutomationPeer(Button("PasteGoogleUrl")).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(()=>login.IsCompleted && !panel.IsVisible,"external google auth paste completion");
        var verified=await login;
        Require(!IsWindowVisible(surface.Handle) && Find<StackPanel>("GoogleAuthBox").Visibility!=Visibility.Visible &&
                Find<TextBox>("GoogleCallbackInput").Text=="",
                "verification or google surface still visible");
        Require(verified.nickname=="テスト名" && verified.game==null && !unexpected,"google oauth paste login");
        ulong verifiedPage=navigation;

        paths.Clear();
        var player=await Read(AccountSection.Player,"ark");
        Require(player.error==null && player.game.key=="ark" && player.game.uid=="00042" &&
                player.game.server=="A" && player.game.level=="72" && player.game.transCode==null,"only selected player");
        Require(paths.Count==2 && paths[1]=="GET /api/user/game-list","on-demand read");
        var mahjong=await Read(AccountSection.Player,"mj");
        Require(mahjong.game.uid=="0400" && mahjong.game.level3=="three" && mahjong.game.level4=="four","mahjong ranks");
        var devices=await Read(AccountSection.Devices,"ark");
        Require(devices.error==null && devices.game.active && devices.game.uid=="00042" &&
                devices.game.deviceCount==2 && devices.game.devices.Length==2 &&
                devices.game.devices[0].id=="1000000002" && devices.game.devices[0].deviceId=="uuid-pc-2" &&
                devices.game.devices[0].model=="PC" && devices.game.devices[1].id=="1000000001" &&
                devices.game.devices[1].deviceId=="uuid-ios-1" && devices.game.devices[1].last==1,
                "join devices by key, not list position");
        paths.Clear();
        Require((await DeleteDevice("ark","","uuid-ios-1")).error=="unavailable" &&
                (await DeleteDevice("","1000000001","uuid-ios-1")).error=="unavailable" && paths.Count==0,
                "device delete guards");
        Require((await DeleteDevice("ark","9999999999","missing")).error=="unavailable" && paths.Count==1 &&
                paths[0]=="POST /api/device/delete","reject missing device delete");
        var deleted=await DeleteDevice("ark","1000000001","uuid-ios-1");
        Require(deleted.error==null && deleted.ok && arkSecondDeviceDeleted,"delete device via API");
        var afterDelete=await Read(AccountSection.Devices,"ark");
        Require(afterDelete.error==null && afterDelete.game.deviceCount==1 &&
                afterDelete.game.devices.Length==1 && afterDelete.game.devices[0].id=="1000000002",
                "device list refreshed after delete");
        missingDeviceList=true;
        Require((await Read(AccountSection.Devices,"ark")).error=="unavailable","missing list is not evidence of deletion");
        missingDeviceList=false;
        var inactive=await Read(AccountSection.Devices,"mj");
        Require(!inactive.game.active && inactive.game.devices==null,"inactive page leaked devices");

        paths.Clear();
        var codes=await Read(AccountSection.Transfers,"ark");
        Require(codes.error==null && codes.game.active && codes.game.uid=="00042" && codes.game.pid=="JP-AK" &&
                codes.game.sdkUid=="90000000003" && codes.game.transCode=="" && codes.game.devices==null &&
                paths.Count==4 && paths[2]=="GET /api/transcode" && paths[3]=="GET /api/transcode/detail" && !leaked,
                "read unissued transfer detail");
        var novaCodes=await Read(AccountSection.Transfers,"nova");
        Require(novaCodes.error==null && novaCodes.game.active && novaCodes.game.pid=="JP-NOVA" &&
                novaCodes.game.sdkUid=="90000000001" && novaCodes.game.transCode=="NOVA-INIT-CODE","read issued transfer detail");
        paths.Clear();
        Require((await ReissueTransfer("ark","","90000000003")).error=="unavailable" &&
                (await ReissueTransfer("ark","JP-AK","")).error=="unavailable" && paths.Count==0,
                "reissue guards");
        var arkReissued=await ReissueTransfer("ark","JP-AK","90000000003");
        Require(arkReissued.error==null && arkReissued.ok && arkReissued.game.key=="ark" &&
                arkReissued.game.pid=="JP-AK" && arkReissued.game.sdkUid=="90000000003" &&
                arkReissued.game.transCode=="ARK-FRESH-1" && paths.Count==2 &&
                paths[0]=="POST /api/transcode/gen" && paths[1]=="GET /api/transcode/detail",
                "reissue transfer code and refresh detail");
        detailUnavailable=true;
        var novaReissued=await ReissueTransfer("nova","JP-NOVA","90000000001");
        Require(novaReissued.error==null && novaReissued.ok && novaReissued.game.transCode=="NOVA-FRESH-2",
                "preserve freshly generated code when follow-up detail fails");
        detailUnavailable=false;
        Require((await ReissueTransfer("nova","JP-NOVA","00000")).error=="unavailable","reject invalid reissue uid");
        paths.Clear();
        var absent=await Read(AccountSection.Transfers,"mj");
        Require(!absent.game.active && absent.game.uid=="0400" && absent.game.transCode==null &&
                paths.Count==3 && paths[2]=="GET /api/transcode","inactive transfer should not query detail");
        paths.Clear();
        var unlinked=await Read(AccountSection.Devices,"ba");
        Require(unlinked.error==null && unlinked.game==null && paths.Count==2,"unlinked game should not request devices");
        var empty=await Read(AccountSection.Transfers,"unknown");
        Require(empty.game.uid=="" && !empty.game.active && paths.Count==4,"no player, no management");
        Require((await Read(AccountSection.Player,"")).error=="unavailable" && paths.Count==4,"empty game key");
        paths.Clear();
        var drawQuery=new GachaQuery{type="空のスカウト",index=1};
        Require((await Read(AccountSection.GachaTypes,"mj")).error!=null &&
                (await Read(AccountSection.Gacha,"mj",drawQuery)).error!=null &&
                (await Read(AccountSection.Gacha,"ark",new GachaQuery())).error!=null && paths.Count==0,"gacha guards");
        var menu=(await Read(AccountSection.GachaTypes,"ark")).menu;
        Require(menu!=null && menu.types.Length==2 && menu.types[menu.defaultIndex]==drawQuery.type &&
                paths.Count==1 && !unexpected,"Japanese gacha menu, no implicit records query");
        var initial=(await Read(AccountSection.Gacha,"ark",drawQuery)).gacha;
        Require(initial!=null && initial.type=="空のスカウト" && initial.count==0 &&
                initial.rows.Length==0 && paths.Count==2 && paths[0]=="GET /api/game/gacha-types" &&
                paths[1]=="GET /api/game/gachas","gacha default, empty records");
        drawQuery=new GachaQuery{type=menu.types[0],index=2};
        var page=(await Read(AccountSection.Gacha,"ark",drawQuery)).gacha;
        Require(page!=null && page.index==2 && page.count==11 && page.rows.Length==1 && page.rows[0].name=="テスト" &&
                page.rows[0].stars==6 && page.rows[0].pool=="池" && page.rows[0].time=="2026-12-01 18:30:00" &&
                page.rows[0].charId=="char_103_angel" && page.rows[0].poolId=="POOL_01" &&
                page.rows[0].type=="LIMITED" && page.rows[0].at==1796117400000L &&
                paths.Count==3 && !leaked && !unexpected,"gacha query and fields");
        drawQuery.index=3;
        Require((await Read(AccountSection.Gacha,"ark",drawQuery)).gacha.index==2 && paths.Count==5,"shrinking gacha history");
        drawQuery.index=1;
        Require((await Read(AccountSection.Gacha,"ark",drawQuery)).error=="unavailable","incomplete gacha page");
        emptyGachaMenu=true;
        Require((await Read(AccountSection.GachaTypes,"ark")).error=="unavailable","empty catalog needs fallback");
        drawQuery.index=2;
        Require((await Read(AccountSection.Gacha,"ark",drawQuery)).gacha.count==11,"can still read a pool without menu");
        emptyGachaMenu=false;
        Require(!panel.IsVisible && !IsWindowVisible(surface.Handle) && navigation==verifiedPage,"gacha opened a browser");
        var superseded=Read(AccountSection.Gacha,"ark",drawQuery);
        CancelRead();
        Require((await superseded).error!=null,"cancel previous game read");
        var switched=await Read(AccountSection.Devices,"mj");
        Require(switched.game.key=="mj" && switched.game.devices==null,"late result after a switch");
        redirect=true;
        Require((await Read(AccountSection.Player,"ark")).error=="unavailable" && !unexpected,"no redirect");
        redirect=false;
        unavailable=true;
        Require((await DeleteDevice("ark","1000000002","uuid-pc-2")).error=="unavailable","delete network failure");
        Require((await ReissueTransfer("ark","JP-AK","90000000003")).error=="unavailable","reissue network failure");
        Require((await Read(AccountSection.Gacha,"ark",drawQuery)).error=="unavailable","gacha fetch failed");
        Require((await Read(AccountSection.Player,"ark")).error=="unavailable","network failure");
        unavailable=false;
        foreach(var section in new[]{AccountSection.Devices,AccountSection.Transfers}){
            var refreshed=await Read(section,"ark");
            Require(refreshed.error==null && refreshed.game.key=="ark","refresh "+section);
            Require(!panel.IsVisible && !IsWindowVisible(surface.Handle) && !IsOpen &&
                    navigation==verifiedPage && core.Source==Store.Account+"user" && Application.Current.Windows.Count==1,
                    "management must not open or navigate the verification panel");
        }
        sessionTimeout=true;
        Require((await DeleteDevice("ark","1000000002","uuid-pc-2")).error=="guest","delete timeout session");
        Require((await ReissueTransfer("ark","JP-AK","90000000003")).error=="guest","reissue timeout session");
        sessionTimeout=false;
        signed=false;
        Require((await Read(AccountSection.GachaTypes,"ark")).error=="guest" &&
                (await Read(AccountSection.Gacha,"ark",drawQuery)).error=="guest","gacha expired session");
        Require((await Read(AccountSection.Player,"ark")).error=="guest","expired session");
        Require(!leaked && !unexpected,"unexpected data or requests");
        await ClearSession();
        Require(view==null && surface==null && !panel.IsVisible,"clear session");
    }
    [STAThread]
    static int Main(){
        string work=Path.Combine(Store.Root,"work","yostar-id-tests");
        Directory.CreateDirectory(work);
        string log=Path.Combine(work,"result.txt");
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--download-only")>=0){
            try{
                Store.Profile=Path.Combine(work,"download-profile");
                Desktop.CheckDownloads();
                File.WriteAllText(log,"OK");
                return 0;
            }catch(Exception ex){File.WriteAllText(log,ex.ToString());return 1;}
        }
        File.WriteAllText(log,"Starting");
        var app=new Application();
        var owner=new Window{Width=1000,Height=620,WindowStyle=WindowStyle.None,AllowsTransparency=true,
            ShowInTaskbar=false,ShowActivated=false,Left=-5000,Top=-5000};
        app.DispatcherUnhandledException+=(s,e)=>{File.WriteAllText(log,e.Exception.ToString());e.Handled=true;app.Shutdown(2);};
        var host=new Grid();
        owner.Content=host;
        owner.Loaded+=async(s,e)=>{
            try {
                File.WriteAllText(log,"Loaded");
                L.Set(UiLang.Zh);
                using(var test=new YostarId(owner,host,Path.Combine(Store.Root,"src","ui","YostarId.xaml"),
                      Path.Combine(work,Guid.NewGuid().ToString("N")))){
                    await test.CheckSession();
                }
                Store.Profile=Path.Combine(work,"preview");
                await new Desktop(true).CheckGachaPicker();
                File.WriteAllText(log,"OK");
                app.Shutdown(0);
            }catch(Exception ex){File.WriteAllText(log,ex.ToString());app.Shutdown(1);}
        };
        return app.Run(owner);
    }
 }
}
