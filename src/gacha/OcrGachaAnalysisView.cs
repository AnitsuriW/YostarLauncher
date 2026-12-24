using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace YostarDesktop {
 internal sealed partial class Desktop {
    bool ocrAnalysisOpen;
    bool ocrAnalysisCompact;
    bool ocrAnalysisShowFour=true;
    int ocrAnalysisRenderSeq;

    void UpdateOcrAnalysisButton(){
        bool show=stellaGachaMode && section==AccountSection.Gacha && active!=null && IsOcrGachaGame(active.accountKey) && !busy;
        Visible("GachaAnalysisBtn",show);
        if(!show)return;
        var btn=Command("GachaAnalysisBtn");
        string glyph=ocrAnalysisOpen?"\uE8FD":"\uE9D2";
        string label=ocrAnalysisOpen
            ? L.T("抽卡记录","ガチャ履歴","History")
            : L.T("抽卡分析","ガチャ分析","Analysis");
        var stack=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        stack.Children.Add(new TextBlock{
            Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=13,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)
        });
        stack.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});
        btn.Content=stack;
        btn.Background=BrushOf(ocrAnalysisOpen?"#363640":"#2D2A1F");
        btn.BorderBrush=BrushOf(ocrAnalysisOpen?"#525260":"#6E5D20");
        btn.Foreground=BrushOf(ocrAnalysisOpen?"#F2F2F5":"#FFDE22");
        btn.ToolTip=ocrAnalysisOpen
            ? L.T("返回抽卡记录分页列表","ガチャ履歴の一覧に戻る","Return to paginated gacha history")
            : L.T("分析当前选中卡池类别的出货与水位统计","選択中のガチャ種別の排出率・天井カウントを表示","Analyze pull rates and pity for the selected banner category");
        System.Windows.Automation.AutomationProperties.SetName(btn,label);
    }

    void SetOcrAnalysisMode(bool open){
        if(!stellaGachaMode)return;
        if(ocrAnalysisOpen==open && (!open || IsOpen("GachaAnalysisScroll")))return;
        if(open && stellaMonitoring)StopStellaMonitor(false);
        ocrAnalysisOpen=open;
        if(open){
            AccountText("Title").Text=L.T("抽卡分析","ガチャ分析","Gacha Analysis");
            Visible("StellaToolbar",false);
            Visible("StellaStatsBar",false);
            Visible("GachaTable",false);
            Visible("GachaPages",false);
            Visible("GachaBlank",false);
            Visible("GachaAnalysisScroll",true);
            Part<ScrollViewer>("GachaAnalysisScroll").ScrollToTop();
            RenderOcrAnalysis();
        }else{
            AccountText("Title").Text=L.GachaTitle;
            ocrAnalysisRenderSeq++;
            Visible("GachaAnalysisScroll",false);
            Part<StackPanel>("GachaAnalysisRoot").Children.Clear();
            Visible("StellaToolbar",true);
            RenderStellaView();
        }
        UpdateOcrAnalysisButton();
    }

    void RenderOcrAnalysis(){
        if(!ocrAnalysisOpen || !stellaGachaMode || stellaArchive==null)return;
        int seq=++ocrAnalysisRenderSeq;
        var root=Part<StackPanel>("GachaAnalysisRoot");
        root.Children.Clear();

        bool cn=L.ShowGachaNameControls && GachaChinese.IsChecked==true;
        List<StellaDraw> all;
        if(!stellaArchive.pools.TryGetValue(stellaStorageId,out all) || all==null)all=new List<StellaDraw>();
        var storage=stellaCatalog.FindStorage(stellaStorageId);
        int pityLimit=storage!=null?storage.pity:OcrGachaAnalyzer.DefaultPityLimit(IsAzupro,stellaStorageId);
        var analysis=OcrGachaAnalyzer.Analyze(
            IsAzupro,stellaStorageId,pityLimit,all,
            (id,jp)=>stellaCatalog!=null?stellaCatalog.ResolveIcon(id,jp):null,
            (id,jp)=>stellaCatalog!=null?stellaCatalog.ResolveId(id,jp):id);

        AccountText("GachaCount").Text=analysis.totalPulls==0
            ? L.T("0 条","0 件","0 records")
            : L.F("共 {0} 抽","合計 {0} 連","{0} pulls",analysis.totalPulls);
        Visible("GachaCount",true);

        if(analysis.totalPulls==0){
            root.Children.Add(BuildOcrAnalysisEmpty());
            return;
        }

        var avatarTargets=new List<KeyValuePair<string,Border>>();
        root.Children.Add(BuildOcrSummaryCard(analysis));
        root.Children.Add(BuildOcrAnalysisControls(analysis));

        for(int i=0;i<analysis.banners.Count;i++){
            root.Children.Add(BuildOcrBannerCard(analysis.banners[i],analysis,cn,avatarTargets));
        }

        var footer=RowText(L.T("— 没有更多了 —","— 以上です —","— End of records —"),12,"#7A7C88");
        footer.HorizontalAlignment=HorizontalAlignment.Center;
        footer.Margin=new Thickness(0,8,0,10);
        root.Children.Add(footer);

        if(!check && Store.Config.online && avatarTargets.Count>0)
            LoadOcrAvatarsAsync(avatarTargets,seq);
    }

    Border BuildOcrAnalysisEmpty(){
        var box=new Border{
            CornerRadius=new CornerRadius(12),Background=BrushOf("#222227"),
            BorderBrush=BrushOf("#34343D"),BorderThickness=new Thickness(1),
            Padding=new Thickness(24,52,24,52),Margin=new Thickness(0,6,0,0)
        };
        var msg=RowText(L.T("当前卡池类别暂无可供分析的抽卡记录。","選択中のガチャ種別には分析できる履歴がありません。","No gacha records available to analyze for this category."),14,"#B8BAC4");
        msg.HorizontalAlignment=HorizontalAlignment.Center;
        msg.TextAlignment=TextAlignment.Center;
        box.Child=msg;
        return box;
    }

    Border BuildOcrSummaryCard(OcrPoolAnalysis a){
        var card=new Border{
            CornerRadius=new CornerRadius(12),Background=BrushOf("#222227"),
            BorderBrush=BrushOf("#35353E"),BorderThickness=new Thickness(1),
            Padding=new Thickness(16,14,16,14)
        };
        var stack=new StackPanel();

        // Top row: Luck rank banner
        var top=new DockPanel();
        var rank=LuckRankStyle(a.luckTier,"5");
        var rankPill=new Border{
            CornerRadius=new CornerRadius(8),Background=BrushOf(rank.Item2),
            Padding=new Thickness(12,5,14,5),HorizontalAlignment=HorizontalAlignment.Left
        };
        var rankRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var rankPrefix=RowText(L.T("当前评价","評価","Rank"),14,rank.Item3);
        rankPrefix.FontWeight=FontWeights.SemiBold;
        rankPrefix.Opacity=0.85;
        rankPrefix.VerticalAlignment=VerticalAlignment.Center;
        rankPrefix.Margin=new Thickness(0,0,8,0);
        rankRow.Children.Add(rankPrefix);
        var rankValue=RowText(rank.Item1,14,rank.Item3);
        rankValue.FontWeight=FontWeights.Bold;
        rankValue.VerticalAlignment=VerticalAlignment.Center;
        rankRow.Children.Add(rankValue);
        rankPill.Child=rankRow;
        top.Children.Add(rankPill);
        stack.Children.Add(top);

        // Middle 3-column metrics
        var metrics=new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Margin=new Thickness(0,12,0,0)};
        double fiveRate=a.totalPulls>0?(a.fiveStarCount*100.0/a.totalPulls):0.0;
        metrics.Children.Add(MetricBox(
            L.T("总抽数","総回数","Total Pulls"),
            a.totalPulls.ToString(CultureInfo.InvariantCulture),
            L.T("抽","連",""),
            "#FFFFFF",
            L.F("5★ {0}  ·  {1:0.00}%","★5 {0}  ·  {1:0.00}%","5★ {0}  ·  {1:0.00}%",a.fiveStarCount,fiveRate),
            "#FFDC38",
            new Thickness(0,0,6,0)));

        string avgNum=a.fiveStarCount>0?a.avgFiveStarPulls.ToString("0.0",CultureInfo.InvariantCulture):"—";
        string avgTone="#C8C8D2";
        if(a.fiveStarCount>0){
            if(a.luckTier<=3)avgTone="#45D496";
            else if(a.luckTier==4)avgTone="#F0C65B";
            else avgTone="#F06C64";
        }
        string avgSub=a.fiveStarCount>0
            ? L.F("最欧 {0}  ·  最非 {1}","最短 {0}  ·  最長 {1}","Min {0}  ·  Max {1}",a.minFiveStarPulls,a.maxFiveStarPulls)
            : L.T("暂无五星出货","★5履歴なし","No 5★ pulls yet");
        metrics.Children.Add(MetricBox(
            L.T("五星平均","★5平均","Avg 5★"),
            avgNum,
            a.fiveStarCount>0?L.T("抽","連",""):"",
            avgTone,
            avgSub,
            "#B6B8C4",
            new Thickness(3,0,3,0)));

        string pityTitle,pityNum,pitySub,pityTone,pitySubTone;
        if(a.isAzupro){
            bool beginner=a.storageId=="8";
            pityTitle=beginner
                ? L.T("新手保底","初心者天井","Beginner Pity")
                : L.T("当前水位","仮天井カウント","Current Pity");
            pityNum=a.sinceAnyFive.ToString(CultureInfo.InvariantCulture);
            bool inSoft=a.softPityStart>0 && a.sinceAnyFive+1>=a.softPityStart;
            pityTone=inSoft?"#F06C64":(a.sinceAnyFive*2>=a.pityLimit?"#F0C65B":"#FFFFFF");
            if(beginner && a.totalPulls>=a.pityLimit){
                pitySub=L.T("始源观测已完成","始源の観測は終了済み","Beginner banner completed");
                pitySubTone="#9FA1AE";
            }else{
                pitySub=L.F("下抽 5★ 概率 {0:0.#}%","次回の★5確率 {0:0.#}%","Next 5★ rate {0:0.#}%",a.nextFiveStarRate);
                pitySubTone=inSoft?"#FF9A92":"#B6B8C4";
            }
        }else if(a.isPickupPool){
            pityTitle=L.T("UP 保底","PU天井カウント","Featured Pity");
            pityNum=a.sinceUpFive.ToString(CultureInfo.InvariantCulture);
            bool high=a.sinceUpFive>=a.pityLimit-30;
            pityTone=high?"#F06C64":(a.sinceUpFive*2>=a.pityLimit?"#F0C65B":"#FFFFFF");
            if(a.hasSpecialRecruit){
                pitySub=L.F("当期 {0} / 120","スペシャル採用 {0} / 120","Banner {0} / 120",a.latestBannerPulls);
                pitySubTone=a.latestBannerPulls>=100?"#FFDC7F":"#B6B8C4";
            }else if(a.sinceAnyFive!=a.sinceUpFive){
                pitySub=L.F("距上金 {0} 抽","★5後 {0} 連","Since 5★: {0}",a.sinceAnyFive);
                pitySubTone="#B6B8C4";
            }else{
                pitySub=L.T("5★ 基础概率 2%","★5基本確率 2%","Base 5★ rate 2%");
                pitySubTone="#B6B8C4";
            }
        }else{
            pityTitle=L.T("当前水位","天井カウント","Current Pity");
            pityNum=a.sinceAnyFive.ToString(CultureInfo.InvariantCulture);
            bool high=a.sinceAnyFive>=Math.Max(1,a.pityLimit-20);
            pityTone=high?"#F06C64":(a.sinceAnyFive*2>=a.pityLimit?"#F0C65B":"#FFFFFF");
            pitySub=L.T("5★ 基础概率 2%","★5基本確率 2%","Base 5★ rate 2%");
            pitySubTone="#B6B8C4";
        }
        metrics.Children.Add(MetricBox(
            pityTitle,
            pityNum,
            "/ "+a.pityLimit.ToString(CultureInfo.InvariantCulture),
            pityTone,
            pitySub,
            pitySubTone,
            new Thickness(6,0,0,0)));
        stack.Children.Add(metrics);

        // Bottom highlight & rarity distribution pills
        var pills=new WrapPanel{Margin=new Thickness(0,11,0,0)};
        if(a.multiGoldBatches>0)
            pills.Children.Add(StatTag(L.F("十连多金 ×{0}","10連複数抜き ×{0}","Multi 5★ ×{0}",a.multiGoldBatches),"#173A2C","#2D6E52","#50E3A4"));
        if(a.onePullCount>0)
            pills.Children.Add(StatTag(L.F("一发入魂 ×{0}","一発引き ×{0}","1-Pull ×{0}",a.onePullCount),"#183542","#2A647D","#67D7F5"));
        if(!a.isAzupro && a.isPickupPool && a.fiveStarCount>0){
            double upPct=a.upFiveStarCount*100.0/a.fiveStarCount;
            pills.Children.Add(StatTag(L.F("不歪 {0}/{1} ({2:0}%)","PU率 {0}/{1} ({2:0}%)","UP {0}/{1} ({2:0}%)",a.upFiveStarCount,a.fiveStarCount,upPct),"#183542","#2A647D","#7AD8F5"));
        }else if(a.hasGuaranteedUp){
            pills.Children.Add(StatTag(L.T("限定不歪","すり抜けなし","100% Featured"),"#183542","#2A647D","#7AD8F5"));
        }
        double fourRate=a.totalPulls>0?(a.fourStarCount*100.0/a.totalPulls):0.0;
        pills.Children.Add(StatTag(L.F("5★ {0} ({1:0.0}%)","★5 {0} ({1:0.0}%)","5★ {0} ({1:0.0}%)",a.fiveStarCount,fiveRate),"#332B14","#5B4B1E","#FFDC38"));
        pills.Children.Add(StatTag(L.F("4★ {0} ({1:0.0}%)","★4 {0} ({1:0.0}%)","4★ {0} ({1:0.0}%)",a.fourStarCount,fourRate),"#292235","#46385E","#CCABF6"));
        pills.Children.Add(StatTag(L.F("3★ {0}","★3 {0}","3★ {0}",a.threeStarCount),"#2A2A32","#3E3F4A","#B8B8C4"));
        stack.Children.Add(pills);

        card.Child=stack;
        return card;
    }

    DockPanel BuildOcrAnalysisControls(OcrPoolAnalysis a){
        var bar=new DockPanel{Margin=new Thickness(2,14,2,10)};
        var right=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(right,Dock.Right);

        // Show 4-star toggle button
        var fourBtn=new Button{
            Height=28,Padding=new Thickness(10,0,10,0),FontSize=12,Margin=new Thickness(0,0,8,0),
            Background=BrushOf(ocrAnalysisShowFour?"#2B233A":"#282830"),
            BorderBrush=BrushOf(ocrAnalysisShowFour?"#7A5CB3":"#3D3E48"),
            BorderThickness=new Thickness(1),
            Foreground=BrushOf(ocrAnalysisShowFour?"#CCABF6":"#B8BAC4"),
            Content=(ocrAnalysisShowFour?"✓ ":"")+L.T("显示四星","★4表示","Show 4★")
        };
        fourBtn.Click+=(s,e)=>{ocrAnalysisShowFour=!ocrAnalysisShowFour;RenderOcrAnalysis();};
        right.Children.Add(fourBtn);

        // Detailed / Compact segmented toggle
        var segWrap=new Border{
            CornerRadius=new CornerRadius(7),Background=BrushOf("#282830"),
            BorderBrush=BrushOf("#3B3C46"),BorderThickness=new Thickness(1),Padding=new Thickness(2)
        };
        var seg=new StackPanel{Orientation=Orientation.Horizontal};
        var detBtn=ModeChip(L.T("详细","詳細","Detailed"),!ocrAnalysisCompact,()=>{
            if(ocrAnalysisCompact){ocrAnalysisCompact=false;RenderOcrAnalysis();}
        });
        var cmpBtn=ModeChip(L.T("紧凑","簡潔","Compact"),ocrAnalysisCompact,()=>{
            if(!ocrAnalysisCompact){ocrAnalysisCompact=true;RenderOcrAnalysis();}
        });
        seg.Children.Add(detBtn);
        seg.Children.Add(cmpBtn);
        segWrap.Child=seg;
        right.Children.Add(segWrap);
        bar.Children.Add(right);

        var left=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var heading=RowText(L.T("各卡池详情","ガチャ別履歴","By Banner"),15,"#F2F2F5");
        heading.FontWeight=FontWeights.SemiBold;
        left.Children.Add(heading);
        var sub=RowText(L.F("  ·  {0} 个卡池","  ·  {0} ガチャ","  ·  {0} banners",a.banners.Count),12,"#8F92A0");
        sub.VerticalAlignment=VerticalAlignment.Center;
        left.Children.Add(sub);
        bar.Children.Add(left);
        return bar;
    }

    Border BuildOcrBannerCard(OcrBannerSummary b,OcrPoolAnalysis a,bool cn,List<KeyValuePair<string,Border>> avatarTargets){
        var card=new Border{
            CornerRadius=new CornerRadius(12),Background=BrushOf("#222227"),
            BorderBrush=BrushOf("#34343D"),BorderThickness=new Thickness(1),
            Padding=new Thickness(14,12,14,12),Margin=new Thickness(0,0,0,10)
        };
        var stack=new StackPanel();

        // Header
        var header=new DockPanel{Margin=new Thickness(0,0,0,8)};
        var badge=new Border{
            CornerRadius=new CornerRadius(7),Background=BrushOf("#2174D4"),
            Padding=new Thickness(11,4,11,4),VerticalAlignment=VerticalAlignment.Top
        };
        DockPanel.SetDock(badge,Dock.Right);
        var badgeText=RowText(L.F("{0} 抽","{0} 連","{0} pulls",b.totalPulls),13,"#FFFFFF");
        badgeText.FontWeight=FontWeights.Bold;
        badge.Child=badgeText;
        header.Children.Add(badge);

        var titleStack=new StackPanel{Margin=new Thickness(0,0,10,0)};
        var line1=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        string shownBanner=b.bannerName=="—"?b.bannerName:stellaCatalog.DisplayBanner(b.bannerName,cn);
        var bName=RowText(shownBanner,15,"#FFFFFF");
        bName.FontWeight=FontWeights.SemiBold;
        bName.ToolTip=b.bannerName;
        line1.Children.Add(bName);
        string range=b.DateRange;
        if(!String.IsNullOrEmpty(range)){
            var dRange=RowText(range,12,"#8F92A0");
            dRange.FontFamily=new FontFamily("Segoe UI");
            dRange.VerticalAlignment=VerticalAlignment.Center;
            dRange.Margin=new Thickness(8,0,0,0);
            line1.Children.Add(dRange);
        }
        titleStack.Children.Add(line1);
        string subInfo=b.fiveStarCount>0
            ? L.F("5★ {0}  ·  均 {1:0.0} 抽  ·  4★ {2}","★5 {0}  ·  平均 {1:0.0} 連  ·  ★4 {2}","5★ {0}  ·  Avg {1:0.0}  ·  4★ {2}",b.fiveStarCount,b.avgFiveStarPulls,b.fourStarCount)
            : L.F("4★ {0}  ·  3★ {1}","★4 {0}  ·  ★3 {1}","4★ {0}  ·  3★ {1}",b.fourStarCount,b.threeStarCount);
        var subLine=RowText(subInfo,12,"#9FA1AE");
        subLine.Margin=new Thickness(0,3,0,0);
        titleStack.Children.Add(subLine);
        header.Children.Add(titleStack);
        stack.Children.Add(header);

        if(ocrAnalysisShowFour && b.unhitFourStars.Count>0){
            var trailing=BuildOcrFourStarStrip(b.unhitFourStars,cn,avatarTargets);
            trailing.Margin=new Thickness(0,0,0,6);
            stack.Children.Add(trailing);
        }

        if(b.fiveStars.Count==0){
            var empty=RowText(L.T("本卡池未出五星","このガチャでは★5未排出です","No 5★ pulls in this banner"),13,"#848794");
            empty.HorizontalAlignment=HorizontalAlignment.Center;
            empty.Margin=new Thickness(0,10,0,6);
            stack.Children.Add(empty);
        }else{
            int idx=0;
            while(idx<b.fiveStars.Count){
                var hit=b.fiveStars[idx];
                if(hit.multiGoldCount>=2 && !String.IsNullOrEmpty(hit.batchKey)){
                    var group=new List<OcrFiveStarHit>();
                    while(idx<b.fiveStars.Count && String.Equals(b.fiveStars[idx].batchKey,hit.batchKey,StringComparison.Ordinal)){
                        group.Add(b.fiveStars[idx]);
                        idx++;
                    }
                    if(group.Count>=2){
                        stack.Children.Add(BuildOcrMultiGoldGroup(group,a,cn,avatarTargets));
                    }else{
                        stack.Children.Add(BuildOcrFiveStarRow(group[0],a,cn,false,avatarTargets));
                    }
                }else{
                    stack.Children.Add(BuildOcrFiveStarRow(hit,a,cn,false,avatarTargets));
                    idx++;
                }
            }
        }

        card.Child=stack;
        return card;
    }

    Border BuildOcrMultiGoldGroup(List<OcrFiveStarHit> group,OcrPoolAnalysis a,bool cn,List<KeyValuePair<string,Border>> avatarTargets){
        var container=new Border{
            CornerRadius=new CornerRadius(9),Background=BrushOf("#173127"),
            BorderBrush=BrushOf("#2A5E49"),BorderThickness=new Thickness(1),
            Padding=new Thickness(10,7,10,6),Margin=new Thickness(0,4,0,6)
        };
        var stack=new StackPanel();
        string tagText=group.Count==2
            ? L.T("十连二金","10連2枚抜き","Double 5★")
            : (group.Count==3
                ? L.T("十连三金","10連3枚抜き","Triple 5★")
                : L.F("十连 {0} 金","10連{0}枚抜き","{0}× 5★ in 10-Pull",group.Count));
        var tag=new Border{
            CornerRadius=new CornerRadius(5),Background=BrushOf("#245943"),
            Padding=new Thickness(7,2,7,2),HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(0,0,0,6)
        };
        var tagLabel=RowText(tagText,11,"#6CF0B5");
        tagLabel.FontWeight=FontWeights.SemiBold;
        tag.Child=tagLabel;
        stack.Children.Add(tag);

        for(int i=0;i<group.Count;i++){
            stack.Children.Add(BuildOcrFiveStarRow(group[i],a,cn,true,avatarTargets));
        }
        container.Child=stack;
        return container;
    }

    Grid BuildOcrFiveStarRow(OcrFiveStarHit hit,OcrPoolAnalysis a,bool cn,bool inMultiGold,List<KeyValuePair<string,Border>> avatarTargets){
        var grid=new Grid{Margin=new Thickness(0,ocrAnalysisCompact?3:5,0,ocrAnalysisCompact?3:5)};
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(48)});
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        string display=stellaCatalog.DisplayItem(hit.draw.name,hit.draw.id,cn);
        string shortDay=(hit.draw.time!=null && hit.draw.time.Length>=10)?hit.draw.time.Substring(5,5).Replace('/','-'):"";
        var leftStack=new StackPanel{VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left};
        var avatar=BuildOcrAvatarTile(display,hit.avatarKey,38,5,hit.draw.time,avatarTargets);
        leftStack.Children.Add(avatar);
        if(!ocrAnalysisCompact && !String.IsNullOrEmpty(shortDay)){
            var dayLabel=RowText(shortDay,10,"#8E909D");
            dayLabel.FontFamily=new FontFamily("Segoe UI");
            dayLabel.HorizontalAlignment=HorizontalAlignment.Center;
            dayLabel.Margin=new Thickness(0,2,0,0);
            leftStack.Children.Add(dayLabel);
        }
        grid.Children.Add(leftStack);

        var rightStack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(rightStack,1);

        if(!ocrAnalysisCompact){
            var nameRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,4)};
            bool isChar=hit.draw.type=="character";
            string kindLabel=a.isAzupro?(isChar?L.T("角","キ","Chr"):L.T("灵","ア","Anm")):(isChar?L.T("旅","巡","Trv"):L.T("秘","ロ","Dsc"));
            var kindText=RowText(kindLabel,10,isChar?"#7DE4E8":"#B5BFD4");
            kindText.TextAlignment=TextAlignment.Center;
            var kindBadge=new Border{
                Child=kindText,MinWidth=18,Height=18,Padding=new Thickness(4,0,4,0),
                CornerRadius=new CornerRadius(4),
                Background=BrushOf(isChar?"#223AC8D0":"#246E7D9B"),
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)
            };
            nameRow.Children.Add(kindBadge);
            var itemName=RowText(display,13,"#F4F4F8");
            itemName.FontWeight=FontWeights.SemiBold;
            itemName.ToolTip=hit.draw.name;
            nameRow.Children.Add(itemName);
            if(hit.draw.time!=null && hit.draw.time.Length>=16){
                var hm=RowText(hit.draw.time.Substring(11,5),11,"#8A8C98");
                hm.FontFamily=new FontFamily("Segoe UI");
                hm.VerticalAlignment=VerticalAlignment.Center;
                hm.Margin=new Thickness(8,0,0,0);
                nameRow.Children.Add(hm);
            }
            rightStack.Children.Add(nameRow);
        }

        // Colored pull-cost progress bar
        bool showUpBadge=!a.isAzupro && a.isPickupPool;
        double maxBar=inMultiGold?(showUpBadge?388.0:450.0):(showUpBadge?414.0:476.0);
        double baseline=OcrGachaAnalyzer.PullBarBaseline(a.isAzupro,a.storageId,a.pityLimit);
        double barW=Math.Max(54.0,Math.Round(Math.Min(hit.pullsCost/baseline,1.0)*maxBar));
        string tone=OcrGachaAnalyzer.PullBarTone(a.isAzupro,a.storageId,a.pityLimit,hit.pullsCost);
        string fill=tone=="green"?"#3BC489":(tone=="gold"?"#E8BE54":"#E05B52");
        string fg=tone=="red"?"#FFFFFF":(tone=="gold"?"#241A05":"#0A1F15");

        var barRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var bar=new Border{
            CornerRadius=new CornerRadius(6),Background=BrushOf(fill),
            Height=24,Width=barW,Padding=new Thickness(9,0,8,0),
            HorizontalAlignment=HorizontalAlignment.Left
        };
        var barText=RowText(L.F("{0} 抽","{0} 連","{0}",hit.pullsCost),13,fg);
        barText.FontWeight=FontWeights.Bold;
        barText.VerticalAlignment=VerticalAlignment.Center;
        bar.Child=barText;
        barRow.Children.Add(bar);

        if(showUpBadge){
            var upPill=new Border{
                CornerRadius=new CornerRadius(5),
                Background=BrushOf(hit.draw.up?"#1A4235":"#3D2429"),
                BorderBrush=BrushOf(hit.draw.up?"#2E785D":"#7A3E48"),
                BorderThickness=new Thickness(1),
                Padding=new Thickness(6,2,6,2),Margin=new Thickness(7,0,0,0),
                VerticalAlignment=VerticalAlignment.Center
            };
            var upText=RowText(hit.draw.up?"UP":L.T("歪","すり抜け","Off"),11,hit.draw.up?"#69F0B8":"#FF9A9E");
            upText.FontWeight=FontWeights.SemiBold;
            upPill.Child=upText;
            barRow.Children.Add(upPill);
        }

        if(hit.pullsCost==1){
            var luckyPill=new Border{
                CornerRadius=new CornerRadius(5),Background=BrushOf("#1A4235"),
                BorderBrush=BrushOf("#2E785D"),BorderThickness=new Thickness(1),
                Padding=new Thickness(6,2,6,2),Margin=new Thickness(7,0,0,0),
                VerticalAlignment=VerticalAlignment.Center
            };
            var luckyText=RowText(L.T("一发入魂","一発引き","1-Pull"),11,"#69F0B8");
            luckyText.FontWeight=FontWeights.SemiBold;
            luckyPill.Child=luckyText;
            barRow.Children.Add(luckyPill);
        }
        rightStack.Children.Add(barRow);

        if(ocrAnalysisShowFour && hit.fourStarsBefore.Count>0){
            rightStack.Children.Add(BuildOcrFourStarStrip(hit.fourStarsBefore,cn,avatarTargets));
        }

        grid.Children.Add(rightStack);
        return grid;
    }

    WrapPanel BuildOcrFourStarStrip(List<OcrFourStarRef> fours,bool cn,List<KeyValuePair<string,Border>> avatarTargets){
        var wrap=new WrapPanel{Margin=new Thickness(0,5,0,0)};
        for(int i=0;i<fours.Count;i++){
            var f=fours[i];
            string disp=stellaCatalog.DisplayItem(f.draw.name,f.draw.id,cn);
            var tile=BuildOcrAvatarTile(disp,f.avatarKey,24,4,f.draw.time,avatarTargets);
            tile.Margin=new Thickness(0,0,4,4);
            wrap.Children.Add(tile);
        }
        return wrap;
    }

    Border BuildOcrAvatarTile(string displayName,string avatarKey,int size,int stars,string time,List<KeyValuePair<string,Border>> avatarTargets){
        string borderHex=stars==5?"#D6B248":"#8B67C4";
        string bgHex=stars==5?"#352C18":"#2A2338";
        var tile=new Border{
            Width=size,Height=size,CornerRadius=new CornerRadius(size>=36?8:5),
            Background=BrushOf(bgHex),BorderBrush=BrushOf(borderHex),BorderThickness=new Thickness(1),
            ToolTip=String.IsNullOrEmpty(time)?displayName:(displayName+" · "+time)
        };
        var cached=OcrAvatarCache.TryGetCached(avatarKey);
        if(cached!=null){
            ApplyOcrAvatarImage(tile,cached,avatarKey);
        }else{
            string initial=String.IsNullOrEmpty(displayName)?"?":displayName.Substring(0,1);
            var mono=new TextBlock{
                Text=initial,FontSize=size>=36?15:11,FontWeight=FontWeights.Bold,
                Foreground=BrushOf(stars==5?"#FFDC38":"#CCABF6"),
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center
            };
            tile.Child=mono;
            string _u,_p;
            if(OcrAvatarCache.TryResolveRemote(avatarKey,out _u,out _p))
                avatarTargets.Add(new KeyValuePair<string,Border>(avatarKey,tile));
        }
        return tile;
    }

    static void ApplyOcrAvatarImage(Border tile,System.Windows.Media.Imaging.BitmapImage image,string avatarKey){
        if(tile==null || image==null)return;
        tile.Child=null;
        var brush=new ImageBrush(image){Stretch=Stretch.UniformToFill};
        if(OcrAvatarCache.IsStellaCharFace(avatarKey)){
            // _S.webp is a 256x256 circular close-up with ~10% transparent margin (non-transparent bounds 0.10..0.89);
            // cropping 0.18..0.82 sits inside the opaque circle even at rounded tile corners so the face fills edge-to-edge.
            brush.Viewbox=new Rect(0.18,0.18,0.64,0.64);
            brush.ViewboxUnits=BrushMappingMode.RelativeToBoundingBox;
        }
        tile.Background=brush;
        RenderOptions.SetBitmapScalingMode(tile,BitmapScalingMode.HighQuality);
    }

    async void LoadOcrAvatarsAsync(List<KeyValuePair<string,Border>> targets,int seq){
        var byKey=new Dictionary<string,List<Border>>(StringComparer.Ordinal);
        for(int i=0;i<targets.Count;i++){
            var kv=targets[i];
            List<Border> list;
            if(!byKey.TryGetValue(kv.Key,out list)){
                list=new List<Border>();
                byKey[kv.Key]=list;
            }
            list.Add(kv.Value);
        }
        var tasks=new List<Task>(byKey.Count);
        foreach(var kv in byKey){
            string key=kv.Key;
            var borders=kv.Value;
            tasks.Add(Task.Run(async()=>{
                var img=await OcrAvatarCache.GetOrFetchAsync(key,true).ConfigureAwait(false);
                if(img==null)return;
                await window.Dispatcher.InvokeAsync(()=>{
                    if(seq!=ocrAnalysisRenderSeq || !ocrAnalysisOpen || !stellaGachaMode)return;
                    for(int i=0;i<borders.Count;i++)ApplyOcrAvatarImage(borders[i],img,key);
                });
            }));
        }
        try{await Task.WhenAll(tasks).ConfigureAwait(false);}catch(Exception){}
    }
 }
}
