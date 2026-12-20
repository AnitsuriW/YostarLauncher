using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace YostarDesktop {
 internal sealed partial class Desktop {
    bool arkAnalysisOpen;
    bool arkAnalysisCompact;
    bool arkAnalysisShowFive=true;
    int arkAnalysisRenderSeq;

    void InitArkAnalysis(){
        On("GachaAnalysisBtn",()=>{
            if(stellaGachaMode || active==null || active.accountKey!="ark")return;
            SetArkAnalysisMode(!arkAnalysisOpen);
        });
    }

    void UpdateArkAnalysisButton(){
        bool show=!stellaGachaMode && section==AccountSection.Gacha && active!=null && active.accountKey=="ark" && !busy;
        Visible("GachaAnalysisBtn",show);
        if(!show)return;
        var btn=Command("GachaAnalysisBtn");
        string glyph=arkAnalysisOpen?"\uE8FD":"\uE9D2";
        string label=arkAnalysisOpen
            ? L.T("抽卡记录","ガチャ履歴","History")
            : L.T("抽卡分析","ガチャ分析","Analysis");
        var stack=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        stack.Children.Add(new TextBlock{
            Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=12.5,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)
        });
        stack.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});
        btn.Content=stack;
        btn.Background=BrushOf(arkAnalysisOpen?"#363640":"#2D2A1F");
        btn.BorderBrush=BrushOf(arkAnalysisOpen?"#525260":"#6E5D20");
        btn.Foreground=BrushOf(arkAnalysisOpen?"#F2F2F5":"#FFDE22");
        btn.ToolTip=arkAnalysisOpen
            ? L.T("返回抽卡记录分页列表","ガチャ履歴の一覧に戻る","Return to paginated gacha history")
            : L.T("分析当前选中卡池类别的出货与水位统计","選択中のスカウト種別の排出・天井統計を表示","Analyze pull rates and pity for the selected banner category");
        System.Windows.Automation.AutomationProperties.SetName(btn,label);
    }

    void SetArkAnalysisMode(bool open){
        if(arkAnalysisOpen==open && (!open || IsOpen("GachaAnalysisScroll")))return;
        arkAnalysisOpen=open;
        if(open){
            AccountText("Title").Text=L.T("抽卡分析","ガチャ分析","Gacha Analysis");
            Visible("GachaTable",false);
            Visible("GachaPages",false);
            Visible("GachaBlank",false);
            Visible("GachaAnalysisScroll",true);
            Part<ScrollViewer>("GachaAnalysisScroll").ScrollToTop();
            RenderArkAnalysis();
        }else{
            AccountText("Title").Text=L.GachaTitle;
            arkAnalysisRenderSeq++;
            Visible("GachaAnalysisScroll",false);
            Part<StackPanel>("GachaAnalysisRoot").Children.Clear();
            if(!check && arkArchive!=null && !arkArchive.Corrupted){
                var local=arkArchive.GetPool(gachaType);
                RenderGacha(ArkGachaStore.BuildPage(gachaType,local,gachaIndex));
            }else if(check && gachaDraws!=null){
                var testRes=TestGacha(new GachaQuery{type=gachaType,index=gachaIndex});
                if(testRes.gacha!=null)RenderGacha(testRes.gacha);
            }
        }
        UpdateArkAnalysisButton();
    }

    IList<GachaDraw> CurrentArkAnalysisRows(){
        if(check){
            return SyntheticAnalysisRows(gachaType);
        }
        if(arkArchive!=null && !arkArchive.Corrupted)return arkArchive.GetPool(gachaType);
        return gachaDraws!=null?gachaDraws.ToList():new List<GachaDraw>();
    }

    static List<GachaDraw> SyntheticAnalysisRows(string poolType){
        int slot=Array.IndexOf(GachaMenu.Fallback.types,poolType);
        int count=slot>=0 && slot<7?new[]{5,0,94,30,0,0,0}[slot]:0;
        if(count<=0)return new List<GachaDraw>();
        var list=new List<GachaDraw>(count);
        var baseTime=new DateTime(2026,10,27,18,30,0);
        // Deterministic realistic mix including a double 6-star 10-pull, 1-pull, green/gold/red costs, and 5-stars.
        for(int i=0;i<count;i++){
            string banner=i<46?"約諾":(i<80?"劫尽古今":"風雪に誓って");
            string name="フェン";
            int stars=3;
            string cid="char_123_fang";
            DateTime dt=baseTime.AddHours(-i*4);
            long atMs=(long)(dt-new DateTime(1970,1,1)).TotalMilliseconds;
            if(i==8){name="エクシア";stars=6;cid="char_103_angel";}
            else if(i==22){name="ウィシャデル";stars=6;cid="char_1035_wisdel";dt=baseTime.AddHours(-22*4);atMs=(long)(dt-new DateTime(1970,1,1)).TotalMilliseconds;}
            else if(i==23){name="血掟テキサス";stars=6;cid="char_1028_texas2";dt=baseTime.AddHours(-22*4);atMs=(long)(dt-new DateTime(1970,1,1)).TotalMilliseconds;}
            else if(i==78){name="ロゴス";stars=6;cid="char_4133_logos";}
            else if(i%9==2){name="アーミヤ";stars=5;cid="char_002_amiya";}
            else if(i%9==5){name="テキサス";stars=5;cid="char_102_texas";}
            else if(i%3==1){name="クオーラ";stars=4;cid="char_150_snakek";}
            list.Add(new GachaDraw{
                name=name,pool=banner,stars=stars,charId=cid,type=poolType,at=atMs,
                time=dt.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)
            });
        }
        return list;
    }

    void RenderArkAnalysis(){
        if(!arkAnalysisOpen)return;
        int seq=++arkAnalysisRenderSeq;
        var root=Part<StackPanel>("GachaAnalysisRoot");
        root.Children.Clear();

        var rows=CurrentArkAnalysisRows();
        var analysis=ArkGachaAnalyzer.Analyze(gachaType,rows,(jp,cid)=>ArkAvatarCache.ResolveCharId(jp,cid,OperatorFile));

        AccountText("GachaCount").Text=analysis.totalPulls==0
            ? L.T("0 条","0 件","0 records")
            : L.F("共 {0} 抽","合計 {0} 連","{0} pulls",analysis.totalPulls);
        Visible("GachaCount",true);

        if(analysis.totalPulls==0){
            root.Children.Add(BuildAnalysisEmpty());
            return;
        }

        var avatarTargets=new List<KeyValuePair<string,Border>>();
        root.Children.Add(BuildSummaryCard(analysis));
        root.Children.Add(BuildAnalysisControls(analysis));

        for(int i=0;i<analysis.banners.Count;i++){
            bool showUnhit=analysis.banners[i].unhitPity>0 && (i==0 || analysis.independentBannerPity);
            root.Children.Add(BuildBannerCard(analysis.banners[i],showUnhit,avatarTargets));
        }

        var footer=RowText(L.T("— 没有更多了 —","— 以上です —","— End of records —"),12,"#7A7C88");
        footer.HorizontalAlignment=HorizontalAlignment.Center;
        footer.Margin=new Thickness(0,8,0,10);
        root.Children.Add(footer);

        if(!check && Store.Config.online && avatarTargets.Count>0)
            LoadAnalysisAvatarsAsync(avatarTargets,seq);
    }

    Border BuildAnalysisEmpty(){
        var box=new Border{
            CornerRadius=new CornerRadius(12),Background=BrushOf("#222227"),
            BorderBrush=BrushOf("#34343D"),BorderThickness=new Thickness(1),
            Padding=new Thickness(24,52,24,52),Margin=new Thickness(0,6,0,0)
        };
        var msg=RowText(L.T("当前卡池类别暂无可供分析的抽卡记录。","選択中のスカウト種別には分析できる履歴がありません。","No gacha records available to analyze for this category."),14,"#B8BAC4");
        msg.HorizontalAlignment=HorizontalAlignment.Center;
        msg.TextAlignment=TextAlignment.Center;
        box.Child=msg;
        return box;
    }

    static Tuple<string,string,string> LuckRankStyle(int tier){
        switch(tier){
            case 1:return Tuple.Create(L.T("天选欧皇","神引き","Legendary"),"#26C485","#0A1E15");
            case 2:return Tuple.Create(L.T("大欧皇","大当たり","Very Lucky"),"#3BC489","#0B2016");
            case 3:return Tuple.Create(L.T("小欧","やや幸運","Lucky"),"#53C49E","#0B2019");
            case 4:return Tuple.Create(L.T("平平无奇","標準","Average"),"#E8BE54","#241A05");
            case 5:return Tuple.Create(L.T("有点非","やや不運","Unlucky"),"#EB8B46","#261306");
            case 6:return Tuple.Create(L.T("非酋附体","爆死気味","Rough Luck"),"#E05B52","#FFFFFF");
            default:return Tuple.Create(L.T("待出货","★6 未排出","No 6★ Yet"),"#3D3E48","#E6E6EE");
        }
    }

    Border BuildSummaryCard(ArkPoolAnalysis a){
        var card=new Border{
            CornerRadius=new CornerRadius(12),Background=BrushOf("#222227"),
            BorderBrush=BrushOf("#35353E"),BorderThickness=new Thickness(1),
            Padding=new Thickness(16,14,16,14)
        };
        var stack=new StackPanel();

        // Top row: Luck rank banner + pity rule badge
        var top=new DockPanel();
        string pityRuleText=a.independentBannerPity
            ? L.T("分卡池独立保底","スカウト別天井","Independent Banner Pity")
            : L.T("同类别跨池继承保底","同カテゴリ天井引継ぎ","Shared Category Pity");
        var rulePill=new Border{
            CornerRadius=new CornerRadius(6),Background=BrushOf("#2C2C34"),
            BorderBrush=BrushOf("#3D3E48"),BorderThickness=new Thickness(1),
            Padding=new Thickness(9,4,9,4),VerticalAlignment=VerticalAlignment.Center
        };
        DockPanel.SetDock(rulePill,Dock.Right);
        rulePill.Child=RowText(pityRuleText,11.5,"#B6B8C4");
        top.Children.Add(rulePill);

        var rank=LuckRankStyle(a.luckTier);
        var rankPill=new Border{
            CornerRadius=new CornerRadius(8),Background=BrushOf(rank.Item2),
            Padding=new Thickness(12,5,14,5),HorizontalAlignment=HorizontalAlignment.Left
        };
        var rankRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var rankPrefix=RowText(L.T("当前评价","評価","Rank"),11.5,rank.Item3);
        rankPrefix.Opacity=0.82;
        rankPrefix.VerticalAlignment=VerticalAlignment.Center;
        rankPrefix.Margin=new Thickness(0,0,8,0);
        rankRow.Children.Add(rankPrefix);
        var rankValue=RowText(rank.Item1,14.5,rank.Item3);
        rankValue.FontWeight=FontWeights.Bold;
        rankValue.VerticalAlignment=VerticalAlignment.Center;
        rankRow.Children.Add(rankValue);
        rankPill.Child=rankRow;
        top.Children.Add(rankPill);
        stack.Children.Add(top);

        // Middle 3-column metrics
        var metrics=new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Margin=new Thickness(0,12,0,0)};
        double sixRate=a.totalPulls>0?(a.sixStarCount*100.0/a.totalPulls):0.0;
        metrics.Children.Add(MetricBox(
            L.T("总抽数","総回数","Total Pulls"),
            a.totalPulls.ToString(CultureInfo.InvariantCulture),
            L.T("抽","連",""),
            "#FFFFFF",
            L.F("6★ {0}  ·  {1:0.00}%","★6 {0}  ·  {1:0.00}%","6★ {0}  ·  {1:0.00}%",a.sixStarCount,sixRate),
            "#FFDC38",
            new Thickness(0,0,6,0)));

        string avgNum=a.sixStarCount>0?a.avgSixStarPulls.ToString("0.0",CultureInfo.InvariantCulture):"—";
        string avgTone=a.sixStarCount==0?"#C8C8D2":(a.avgSixStarPulls<=30.0?"#45D496":(a.avgSixStarPulls<=50.0?"#F0C65B":"#F06C64"));
        string avgSub=a.sixStarCount>0
            ? L.F("最欧 {0}  ·  最非 {1}","最短 {0}  ·  最長 {1}","Min {0}  ·  Max {1}",a.minSixStarPulls,a.maxSixStarPulls)
            : L.T("暂无六星出货","★6 履歴なし","No 6★ pulls yet");
        metrics.Children.Add(MetricBox(
            L.T("六星平均","★6 平均","Avg 6★"),
            avgNum,
            a.sixStarCount>0?L.T("抽","連",""):"",
            avgTone,
            avgSub,
            "#B6B8C4",
            new Thickness(3,0,3,0)));

        string pityTitle=a.independentBannerPity
            ? L.T("最新池水位","最新天井","Latest Pity")
            : L.T("当前水位","現在天井","Current Pity");
        string pityTone=a.currentPity>=50?"#F06C64":(a.currentPity>=35?"#F0C65B":"#FFFFFF");
        string rateSub=L.F("下抽 6★ 概率 {0}%","次回の★6確率 {0}%","Next 6★ rate {0}%",a.nextSixStarRate);
        metrics.Children.Add(MetricBox(
            pityTitle,
            a.currentPity.ToString(CultureInfo.InvariantCulture),
            "/ 99",
            pityTone,
            rateSub,
            a.currentPity>=50?"#FF9A92":"#B6B8C4",
            new Thickness(6,0,0,0)));
        stack.Children.Add(metrics);

        // Bottom highlight & rarity distribution pills
        var pills=new WrapPanel{Margin=new Thickness(0,11,0,0)};
        if(a.multiGoldBatches>0)
            pills.Children.Add(StatTag(L.F("十连多金 ×{0}","10連複数★6 ×{0}","Multi 6★ ×{0}",a.multiGoldBatches),"#173A2C","#2D6E52","#50E3A4"));
        if(a.onePullCount>0)
            pills.Children.Add(StatTag(L.F("一发入魂 ×{0}","1連引き ×{0}","1-Pull ×{0}",a.onePullCount),"#183542","#2A647D","#67D7F5"));
        double fiveRate=a.totalPulls>0?(a.fiveStarCount*100.0/a.totalPulls):0.0;
        pills.Children.Add(StatTag(L.F("6★ {0} ({1:0.0}%)","★6 {0} ({1:0.0}%)","6★ {0} ({1:0.0}%)",a.sixStarCount,sixRate),"#332B14","#5B4B1E","#FFDC38"));
        pills.Children.Add(StatTag(L.F("5★ {0} ({1:0.0}%)","★5 {0} ({1:0.0}%)","5★ {0} ({1:0.0}%)",a.fiveStarCount,fiveRate),"#332519","#593E27","#FFB45E"));
        pills.Children.Add(StatTag(L.F("4★ {0}","★4 {0}","4★ {0}",a.fourStarCount),"#292235","#46385E","#CCABF6"));
        pills.Children.Add(StatTag(L.F("3★ {0}","★3 {0}","3★ {0}",a.threeStarCount),"#2A2A32","#3E3F4A","#B8B8C4"));
        stack.Children.Add(pills);

        card.Child=stack;
        return card;
    }

    Border MetricBox(string title,string big,string unit,string bigColor,string sub,string subColor,Thickness margin){
        var box=new Border{
            CornerRadius=new CornerRadius(9),Background=BrushOf("#2A2A32"),
            BorderBrush=BrushOf("#363742"),BorderThickness=new Thickness(1),
            Padding=new Thickness(12,10,12,10),Margin=margin
        };
        var s=new StackPanel();
        var t=RowText(title,11.5,"#9FA1AE");
        s.Children.Add(t);
        var valRow=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,4,0,0)};
        var b=RowText(big,22,bigColor);
        b.FontFamily=new FontFamily("Segoe UI");
        b.FontWeight=FontWeights.Bold;
        b.VerticalAlignment=VerticalAlignment.Bottom;
        valRow.Children.Add(b);
        if(!String.IsNullOrEmpty(unit)){
            var u=RowText(" "+unit,12,"#9FA1AE");
            u.VerticalAlignment=VerticalAlignment.Bottom;
            u.Margin=new Thickness(2,0,0,3);
            valRow.Children.Add(u);
        }
        s.Children.Add(valRow);
        var sb=RowText(sub,11.5,subColor);
        sb.Margin=new Thickness(0,4,0,0);
        s.Children.Add(sb);
        box.Child=s;
        return box;
    }

    static Border StatTag(string text,string bg,string border,string fg){
        var tb=new TextBlock{Text=text,FontSize=11.5,FontWeight=FontWeights.SemiBold,Foreground=BrushOf(fg)};
        return new Border{
            CornerRadius=new CornerRadius(6),Background=BrushOf(bg),
            BorderBrush=BrushOf(border),BorderThickness=new Thickness(1),
            Padding=new Thickness(8,3,8,3),Margin=new Thickness(0,0,6,5),
            Child=tb
        };
    }

    DockPanel BuildAnalysisControls(ArkPoolAnalysis a){
        var bar=new DockPanel{Margin=new Thickness(2,14,2,10)};
        var right=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(right,Dock.Right);

        // Show 5-star toggle button
        var fiveBtn=new Button{
            Height=28,Padding=new Thickness(10,0,10,0),FontSize=12,Margin=new Thickness(0,0,8,0),
            Background=BrushOf(arkAnalysisShowFive?"#382B1D":"#282830"),
            BorderBrush=BrushOf(arkAnalysisShowFive?"#8A6238":"#3D3E48"),
            BorderThickness=new Thickness(1),
            Foreground=BrushOf(arkAnalysisShowFive?"#FFB45E":"#B8BAC4"),
            Content=(arkAnalysisShowFive?"✓ ":"")+L.T("显示五星","★5 表示","Show 5★")
        };
        fiveBtn.Click+=(s,e)=>{arkAnalysisShowFive=!arkAnalysisShowFive;RenderArkAnalysis();};
        right.Children.Add(fiveBtn);

        // Detailed / Compact segmented toggle
        var segWrap=new Border{
            CornerRadius=new CornerRadius(7),Background=BrushOf("#282830"),
            BorderBrush=BrushOf("#3B3C46"),BorderThickness=new Thickness(1),Padding=new Thickness(2)
        };
        var seg=new StackPanel{Orientation=Orientation.Horizontal};
        var detBtn=ModeChip(L.T("详细","詳細","Detailed"),!arkAnalysisCompact,()=>{
            if(arkAnalysisCompact){arkAnalysisCompact=false;RenderArkAnalysis();}
        });
        var cmpBtn=ModeChip(L.T("紧凑","簡潔","Compact"),arkAnalysisCompact,()=>{
            if(!arkAnalysisCompact){arkAnalysisCompact=true;RenderArkAnalysis();}
        });
        seg.Children.Add(detBtn);
        seg.Children.Add(cmpBtn);
        segWrap.Child=seg;
        right.Children.Add(segWrap);
        bar.Children.Add(right);

        var left=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var heading=RowText(L.T("分卡池记录","スカウト別履歴","By Banner"),14.5,"#F2F2F5");
        heading.FontWeight=FontWeights.SemiBold;
        left.Children.Add(heading);
        var sub=RowText(L.F("  ·  {0} 个卡池","  ·  {0} スカウト","  ·  {0} banners",a.banners.Count),12,"#8F92A0");
        sub.VerticalAlignment=VerticalAlignment.Center;
        left.Children.Add(sub);
        bar.Children.Add(left);
        return bar;
    }

    Button ModeChip(string label,bool active,Action onClick){
        var b=new Button{
            Content=label,Height=24,Padding=new Thickness(10,0,10,0),FontSize=11.5,
            Background=active?BrushOf("#EAEAEF"):Brushes.Transparent,
            Foreground=active?BrushOf("#17171B"):BrushOf("#B8BAC4"),
            FontWeight=active?FontWeights.SemiBold:FontWeights.Normal
        };
        b.Click+=(s,e)=>onClick();
        return b;
    }

    Border BuildBannerCard(ArkBannerSummary b,bool showUnhit,List<KeyValuePair<string,Border>> avatarTargets){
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
        var badgeText=RowText(L.F("{0} 抽","{0} 連","{0} pulls",b.totalPulls),12.5,"#FFFFFF");
        badgeText.FontWeight=FontWeights.Bold;
        badge.Child=badgeText;
        header.Children.Add(badge);

        var titleStack=new StackPanel{Margin=new Thickness(0,0,10,0)};
        var line1=new StackPanel{Orientation=Orientation.Horizontal};
        var bName=RowText(b.poolName,14.5,"#FFFFFF");
        bName.FontWeight=FontWeights.SemiBold;
        line1.Children.Add(bName);
        string range=b.DateRange;
        if(!String.IsNullOrEmpty(range)){
            var dRange=RowText("  "+range,11.5,"#8F92A0");
            dRange.FontFamily=new FontFamily("Segoe UI");
            dRange.VerticalAlignment=VerticalAlignment.Bottom;
            dRange.Margin=new Thickness(2,0,0,1);
            line1.Children.Add(dRange);
        }
        titleStack.Children.Add(line1);
        string subInfo=b.sixStarCount>0
            ? L.F("6★ {0}  ·  均 {1:0.0} 抽  ·  5★ {2}","★6 {0}  ·  平均 {1:0.0} 連  ·  ★5 {2}","6★ {0}  ·  Avg {1:0.0}  ·  5★ {2}",b.sixStarCount,b.avgSixStarPulls,b.fiveStarCount)
            : L.F("5★ {0}  ·  4★ {1}  ·  3★ {2}","★5 {0}  ·  ★4 {1}  ·  ★3 {2}","5★ {0}  ·  4★ {1}  ·  3★ {2}",b.fiveStarCount,b.fourStarCount,b.threeStarCount);
        var subLine=RowText(subInfo,11.5,"#9FA1AE");
        subLine.Margin=new Thickness(0,3,0,0);
        titleStack.Children.Add(subLine);
        header.Children.Add(titleStack);
        stack.Children.Add(header);

        // Optional unhit pity row at top of banner
        if(showUnhit && b.unhitPity>0){
            stack.Children.Add(BuildUnhitPityRow(b,avatarTargets));
        }

        if(b.sixStars.Count==0){
            var empty=RowText(L.T("本卡池未出六星","このスカウトの ★6 履歴はありません","No 6★ pulls in this banner"),12.5,"#848794");
            empty.HorizontalAlignment=HorizontalAlignment.Center;
            empty.Margin=new Thickness(0,10,0,6);
            stack.Children.Add(empty);
        }else{
            int idx=0;
            while(idx<b.sixStars.Count){
                var hit=b.sixStars[idx];
                if(hit.multiGoldCount>=2 && !String.IsNullOrEmpty(hit.batchKey)){
                    var group=new List<ArkSixStarHit>();
                    while(idx<b.sixStars.Count && String.Equals(b.sixStars[idx].batchKey,hit.batchKey,StringComparison.Ordinal)){
                        group.Add(b.sixStars[idx]);
                        idx++;
                    }
                    if(group.Count>=2){
                        stack.Children.Add(BuildMultiGoldGroup(group,avatarTargets));
                    }else{
                        stack.Children.Add(BuildSixStarRow(group[0],false,avatarTargets));
                    }
                }else{
                    stack.Children.Add(BuildSixStarRow(hit,false,avatarTargets));
                    idx++;
                }
            }
        }

        card.Child=stack;
        return card;
    }

    UIElement BuildUnhitPityRow(ArkBannerSummary b,List<KeyValuePair<string,Border>> avatarTargets){
        var wrap=new StackPanel{Margin=new Thickness(0,2,0,8)};
        double barW=Math.Max(86.0,Math.Round(Math.Min(b.unhitPity/75.0,1.0)*450.0));
        var pill=new Border{
            CornerRadius=new CornerRadius(6),Background=BrushOf("#2D2E38"),
            BorderBrush=BrushOf("#3E404E"),BorderThickness=new Thickness(1),
            Height=22,MinWidth=barW,HorizontalAlignment=HorizontalAlignment.Left,Padding=new Thickness(9,0,9,0)
        };
        var txt=RowText(L.F("已垫 {0} 抽","現在 {0} 連","Pity {0}",b.unhitPity),11.5,"#C6C8D4");
        txt.VerticalAlignment=VerticalAlignment.Center;
        pill.Child=txt;
        wrap.Children.Add(pill);
        if(arkAnalysisShowFive && b.unhitFiveStars.Count>0){
            wrap.Children.Add(BuildFiveStarStrip(b.unhitFiveStars,avatarTargets));
        }
        return wrap;
    }

    Border BuildMultiGoldGroup(List<ArkSixStarHit> group,List<KeyValuePair<string,Border>> avatarTargets){
        var container=new Border{
            CornerRadius=new CornerRadius(9),Background=BrushOf("#173127"),
            BorderBrush=BrushOf("#2A5E49"),BorderThickness=new Thickness(1),
            Padding=new Thickness(10,7,10,6),Margin=new Thickness(0,4,0,6)
        };
        var stack=new StackPanel();
        string tagText=group.Count==2
            ? L.T("十连二金","10連2枚抜き","Double 6★")
            : (group.Count==3
                ? L.T("十连三金","10連3枚抜き","Triple 6★")
                : L.F("十连 {0} 金","10連{0}枚抜き","{0}× 6★ in 10-Pull",group.Count));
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
            stack.Children.Add(BuildSixStarRow(group[i],true,avatarTargets));
        }
        container.Child=stack;
        return container;
    }

    Grid BuildSixStarRow(ArkSixStarHit hit,bool inMultiGold,List<KeyValuePair<string,Border>> avatarTargets){
        var grid=new Grid{Margin=new Thickness(0,arkAnalysisCompact?3:5,0,arkAnalysisCompact?3:5)};
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(48)});
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        string opDisplay=DisplayName(hit.draw.name);
        string shortDay=(hit.draw.time!=null && hit.draw.time.Length>=10)?hit.draw.time.Substring(5,5):"";
        var leftStack=new StackPanel{VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left};
        var avatar=BuildAvatarTile(opDisplay,hit.draw.name,hit.charId,38,6,hit.draw.time,avatarTargets);
        leftStack.Children.Add(avatar);
        if(!arkAnalysisCompact && !String.IsNullOrEmpty(shortDay)){
            var dayLabel=RowText(shortDay,10,"#8E909D");
            dayLabel.FontFamily=new FontFamily("Segoe UI");
            dayLabel.HorizontalAlignment=HorizontalAlignment.Center;
            dayLabel.Margin=new Thickness(0,2,0,0);
            leftStack.Children.Add(dayLabel);
        }
        grid.Children.Add(leftStack);

        var rightStack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(rightStack,1);

        if(!arkAnalysisCompact){
            var nameRow=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,4)};
            var opName=RowText(opDisplay,13,"#F4F4F8");
            opName.FontWeight=FontWeights.SemiBold;
            opName.ToolTip=hit.draw.name;
            nameRow.Children.Add(opName);
            if(hit.draw.time!=null && hit.draw.time.Length>=16){
                var hm=RowText("  "+hit.draw.time.Substring(11,5),11,"#8A8C98");
                hm.FontFamily=new FontFamily("Segoe UI");
                hm.VerticalAlignment=VerticalAlignment.Bottom;
                hm.Margin=new Thickness(2,0,0,1);
                nameRow.Children.Add(hm);
            }
            rightStack.Children.Add(nameRow);
        }

        // Colored pull-cost progress bar
        double maxBar=inMultiGold?430.0:456.0;
        double barW=Math.Max(54.0,Math.Round(Math.Min(hit.pullsCost/75.0,1.0)*maxBar));
        string tone=ArkGachaAnalyzer.PullBarTone(hit.pullsCost);
        string fill=tone=="green"?"#3BC489":(tone=="gold"?"#E8BE54":"#E05B52");
        string fg=tone=="red"?"#FFFFFF":(tone=="gold"?"#241A05":"#0A1F15");

        var barRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var bar=new Border{
            CornerRadius=new CornerRadius(6),Background=BrushOf(fill),
            Height=24,Width=barW,Padding=new Thickness(9,0,8,0),
            HorizontalAlignment=HorizontalAlignment.Left
        };
        var barText=RowText(L.F("{0} 抽","{0} 連","{0}",hit.pullsCost),12.5,fg);
        barText.FontWeight=FontWeights.Bold;
        barText.VerticalAlignment=VerticalAlignment.Center;
        bar.Child=barText;
        barRow.Children.Add(bar);

        if(hit.pullsCost==1){
            var luckyPill=new Border{
                CornerRadius=new CornerRadius(5),Background=BrushOf("#1A4235"),
                BorderBrush=BrushOf("#2E785D"),BorderThickness=new Thickness(1),
                Padding=new Thickness(6,2,6,2),Margin=new Thickness(7,0,0,0),
                VerticalAlignment=VerticalAlignment.Center
            };
            var luckyText=RowText(L.T("一发入魂","1連引き","1-Pull"),10.5,"#69F0B8");
            luckyText.FontWeight=FontWeights.SemiBold;
            luckyPill.Child=luckyText;
            barRow.Children.Add(luckyPill);
        }
        rightStack.Children.Add(barRow);

        if(arkAnalysisShowFive && hit.fiveStarsBefore.Count>0){
            rightStack.Children.Add(BuildFiveStarStrip(hit.fiveStarsBefore,avatarTargets));
        }

        grid.Children.Add(rightStack);
        return grid;
    }

    WrapPanel BuildFiveStarStrip(List<ArkFiveStarRef> fives,List<KeyValuePair<string,Border>> avatarTargets){
        var wrap=new WrapPanel{Margin=new Thickness(0,5,0,0)};
        for(int i=0;i<fives.Count;i++){
            var f=fives[i];
            string disp=DisplayName(f.draw.name);
            var tile=BuildAvatarTile(disp,f.draw.name,f.charId,24,5,f.draw.time,avatarTargets);
            tile.Margin=new Thickness(0,0,4,4);
            wrap.Children.Add(tile);
        }
        return wrap;
    }

    Border BuildAvatarTile(string displayName,string jpName,string charId,int size,int stars,string time,List<KeyValuePair<string,Border>> avatarTargets){
        string borderHex=stars==6?"#D6B248":"#AD783B";
        string bgHex=stars==6?"#352C18":"#2D241C";
        var tile=new Border{
            Width=size,Height=size,CornerRadius=new CornerRadius(size>=36?8:5),
            Background=BrushOf(bgHex),BorderBrush=BrushOf(borderHex),BorderThickness=new Thickness(1),
            ToolTip=String.IsNullOrEmpty(time)?displayName:(displayName+" · "+time)
        };
        var cached=ArkAvatarCache.TryGetCached(charId);
        if(cached!=null){
            ApplyAvatarImage(tile,cached);
        }else{
            string initial=String.IsNullOrEmpty(displayName)?"?":displayName.Substring(0,1);
            var mono=new TextBlock{
                Text=initial,FontSize=size>=36?15:11,FontWeight=FontWeights.Bold,
                Foreground=BrushOf(stars==6?"#FFDC38":"#FFB45E"),
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center
            };
            tile.Child=mono;
            if(ArkAvatarCache.ValidCharId(charId))
                avatarTargets.Add(new KeyValuePair<string,Border>(charId,tile));
        }
        return tile;
    }

    static void ApplyAvatarImage(Border tile,BitmapImage image){
        if(tile==null || image==null)return;
        tile.Child=null;
        tile.Background=new ImageBrush(image){Stretch=Stretch.UniformToFill};
        RenderOptions.SetBitmapScalingMode(tile,BitmapScalingMode.HighQuality);
    }

    async void LoadAnalysisAvatarsAsync(List<KeyValuePair<string,Border>> targets,int seq){
        var byId=new Dictionary<string,List<Border>>(StringComparer.Ordinal);
        for(int i=0;i<targets.Count;i++){
            var kv=targets[i];
            List<Border> list;
            if(!byId.TryGetValue(kv.Key,out list)){
                list=new List<Border>();
                byId[kv.Key]=list;
            }
            list.Add(kv.Value);
        }
        var tasks=new List<Task>(byId.Count);
        foreach(var kv in byId){
            string cid=kv.Key;
            var borders=kv.Value;
            tasks.Add(Task.Run(async()=>{
                var img=await ArkAvatarCache.GetOrFetchAsync(cid,true).ConfigureAwait(false);
                if(img==null)return;
                await window.Dispatcher.InvokeAsync(()=>{
                    if(seq!=arkAnalysisRenderSeq || !arkAnalysisOpen)return;
                    for(int i=0;i<borders.Count;i++)ApplyAvatarImage(borders[i],img);
                });
            }));
        }
        try{await Task.WhenAll(tasks).ConfigureAwait(false);}catch(Exception){}
    }
 }
}
