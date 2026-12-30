using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Web.Script.Serialization;
namespace YostarDesktop {
 internal sealed class FontAsset {public string file,name;}
 internal sealed class NewsFace {
    public string css,system;
    public int weight;
    public bool italic,fallback,matched;
    public FontAsset[] sources;
    public FontFamily family;
    internal string labelBase;
    public string label {
        get {
            return labelBase+(fallback?L.T("（替代）","（代替）"," (fallback)"):!matched?L.T("（沿用标题）","（見出し流用）"," (same as title)"):"");
        }
    }
    static readonly Assembly assembly=Assembly.GetExecutingAssembly();
    public void Prepare(){
        var names=new List<string>();
        var labels=new List<string>();
        foreach(var a in sources){
            try{
                string dir=Path.Combine(Store.Root,"work","font-trial","installed",Path.GetFileNameWithoutExtension(a.file));
                Directory.CreateDirectory(dir);
                string file=Path.Combine(dir,"face"+Path.GetExtension(a.file));
                using(var input=assembly.GetManifestResourceStream(a.file)){
                    if(!File.Exists(file)||new FileInfo(file).Length!=input.Length){
                        using(var output=File.Create(file+".tmp"))input.CopyTo(output);
                        if(File.Exists(file))File.Replace(file+".tmp",file,null);else File.Move(file+".tmp",file);
                    }
                }
                var found=Fonts.GetFontFamilies(new Uri(dir+Path.DirectorySeparatorChar)).FirstOrDefault();
                if(found==null)throw new IOException("No local font");
                string name=found.FamilyNames.Values.First();
                names.Add(new Uri(dir+Path.DirectorySeparatorChar).AbsoluteUri+"#"+name);
                labels.Add(name);
            }catch(Exception){fallback=true;}
        }
        if(!String.IsNullOrEmpty(system)){names.Add(system);labels.Add(system);}
        if(names.Count==0){fallback=true;labels.Add("Noto Sans JP");}
        names.Add("Noto Sans JP, Meiryo, Yu Gothic");
        family=new FontFamily(String.Join(", ",names));
        labelBase=String.Join(", ",labels.Distinct().Take(2));
    }
 }
 internal sealed partial class Desktop {
    bool originalMode;
    bool siteFonts {get{return faces!=null&&!originalMode;}set{originalMode=!value;}}
    bool Original(string role){
        return !faces[active.id].ContainsKey(role);
    }
    string Label(string role){return Original(role)?L.T("原版启动器","公式ランチャー","Original launcher"):Face(role).label;}
    readonly Dictionary<string,Dictionary<string,NewsFace>> faces=LoadFaces();
    static Dictionary<string,Dictionary<string,NewsFace>> LoadFaces(){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("map.json")){
            if(s==null)return null;
            using(var r=new StreamReader(s))return new JavaScriptSerializer().Deserialize<Dictionary<string,Dictionary<string,NewsFace>>>(r.ReadToEnd());
        }
    }
    NewsFace Face(string role){
        var f=faces[active.id][role];if(f.family==null)f.Prepare();return f;
    }
    sealed class ActionFont {
        public readonly double Size;
        public readonly FontWeight Weight;
        public readonly string[] Families;
        public FontWeight? BundledWeight;
        public bool Uppercase,WrapOnSpace;
        public double OffsetY,WrapSize,WrapLineHeight,WrapOffsetY,ExtraStroke,StrokeOffsetY;
        public ActionFont(double size,FontWeight weight,params string[] families){Size=size;Weight=weight;Families=families;}
    }
    ActionFont currentActionFont;
    GlyphTypeface actionGlyphs;
    string actionRawText,actionStyledText;
    static bool CoversLabel(GlyphTypeface glyphs,string text){
        if(glyphs==null)return false;
        foreach(char c in text){
            if(c=='\n')continue;
            ushort index;
            if(!glyphs.CharacterToGlyphMap.TryGetValue(c,out index) || index==0)return false;
        }
        return true;
    }
    IEnumerable<Typeface> ActionTypefaces(ActionFont font){
        foreach(string entry in font.Families){
            if(entry.StartsWith("@",StringComparison.Ordinal)){
                string role=entry.Substring(1);
                if(faces!=null && faces.ContainsKey(active.id) && !Original(role)){
                    var local=Face(role).family.Source.Split(',')[0];
                    yield return new Typeface(new FontFamily(local),FontStyles.Normal,font.BundledWeight??font.Weight,FontStretches.Normal);
                }
            }else{
                yield return new Typeface(new FontFamily(entry),FontStyles.Normal,font.Weight,FontStretches.Normal);
            }
        }
    }
    void ResetActionLabel(TextBlock label){
        currentActionFont=null;
        actionGlyphs=null;
        if(actionRawText!=null && label.Text==actionStyledText)label.Text=actionRawText;
        actionStyledText=null;
        label.ClearValue(TextBlock.FontFamilyProperty);
        label.FontWeight=FontWeights.Bold;
        label.ClearValue(UIElement.RenderTransformProperty);
        label.ClearValue(Typography.NumeralAlignmentProperty);
        label.ClearValue(TextBlock.LineStackingStrategyProperty);
        label.ClearValue(TextBlock.LineHeightProperty);
        Get<Viewbox>("PlayLabelBox").HorizontalAlignment=HorizontalAlignment.Center;
        label.HorizontalAlignment=HorizontalAlignment.Center;
        label.TextAlignment=TextAlignment.Center;
        label.Visibility=Visibility.Visible;
        var stroke=Get<System.Windows.Shapes.Path>("PlayLabelStroke");
        stroke.Visibility=Visibility.Collapsed;
        stroke.Data=null;
        stroke.Effect=null;
        stroke.Width=Double.NaN;
        stroke.Height=Double.NaN;
        stroke.ClearValue(UIElement.RenderTransformProperty);
    }
    void StyleActionLabel(TextBlock label,ActionButtonStyle style){
        var font=L.IsJa?style.Ja:L.IsZh?style.Zh:style.En;
        if(label.Text!=actionStyledText)actionRawText=label.Text??"";
        string display=(font!=null && font.Uppercase)?actionRawText.ToUpperInvariant():actionRawText;
        if(font!=null && font.WrapOnSpace){
            int sp=display.LastIndexOf(' ');
            if(sp>0 && sp<display.Length-1)display=display.Substring(0,sp)+"\n"+display.Substring(sp+1);
        }
        if(label.Text!=display)label.Text=display;
        actionStyledText=display;
        // Resolve one face for the entire status, including punctuation and progress digits.
        if(font!=currentActionFont || !CoversLabel(actionGlyphs,display)){
            currentActionFont=font;
            actionGlyphs=null;
            label.ClearValue(TextBlock.FontFamilyProperty);
            label.FontWeight=font!=null?font.Weight:FontWeights.Bold;
            label.ClearValue(UIElement.RenderTransformProperty);
            if(font!=null)foreach(var face in ActionTypefaces(font)){
                GlyphTypeface glyphs;
                if(!face.TryGetGlyphTypeface(out glyphs) || !CoversLabel(glyphs,display) ||
                   !CoversLabel(glyphs,"0123456789%"))continue;
                actionGlyphs=glyphs;
                label.FontFamily=face.FontFamily;
                label.FontWeight=face.Weight;
                break;
            }
            Typography.SetNumeralAlignment(label,FontNumeralAlignment.Tabular);
        }
        Get<Viewbox>("PlayLabelBox").HorizontalAlignment=style.Align;
        label.HorizontalAlignment=style.Align;
        label.TextAlignment=style.Align==HorizontalAlignment.Left?TextAlignment.Left:TextAlignment.Center;
        bool wrapped=display.IndexOf('\n')>=0;
        double offsetY=font==null?0:(wrapped && font.WrapSize>0?font.WrapOffsetY:font.OffsetY);
        label.RenderTransform=offsetY!=0?(Transform)new TranslateTransform(0,offsetY):Transform.Identity;
        bool progress=display.EndsWith("%",StringComparison.Ordinal);
        double baseSize=font==null?20:(wrapped && font.WrapSize>0?font.WrapSize:font.Size);
        double size=baseSize;
        // Keep the type size steady as progress moves from 9% to 10% to 100%.
        if(actionGlyphs!=null && progress){
            var glyphs=actionGlyphs.CharacterToGlyphMap;
            var widths=actionGlyphs.AdvanceWidths;
            double digitW="0123456789".Max(c=>widths[glyphs[c]]);
            double maxEm=display.Split('\n').Max(line=>{
                bool hasDigit=line.Any(Char.IsDigit);
                return line.Where(c=>!Char.IsDigit(c)).Sum(c=>widths[glyphs[c]])+(hasDigit?3*digitW:0);
            });
            double width=Btn("Play").Width-style.Margin.Left-style.Margin.Right;
            if(maxEm>0)size=Math.Min(size,(width-2)/maxEm);
        }
        label.FontSize=size;
        if(wrapped && font!=null && font.WrapLineHeight>0){
            label.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            label.LineHeight=(baseSize>0 && size<baseSize)?font.WrapLineHeight*(size/baseSize):font.WrapLineHeight;
        }else{
            label.ClearValue(TextBlock.LineStackingStrategyProperty);
            label.ClearValue(TextBlock.LineHeightProperty);
        }
        bool useStroke=font!=null && font.ExtraStroke>0 && actionGlyphs!=null &&
            actionGlyphs.StyleSimulations!=StyleSimulations.None && !String.IsNullOrEmpty(display);
        var stroke=Get<System.Windows.Shapes.Path>("PlayLabelStroke");
        if(useStroke){
            var tf=new Typeface(label.FontFamily,FontStyles.Normal,label.FontWeight,FontStretches.Normal);
            var ft=new FormattedText(display,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,tf,size,Brushes.White,1.0);
            ft.TextAlignment=label.TextAlignment;
            if(wrapped && font.WrapLineHeight>0)ft.LineHeight=label.LineHeight;
            var geo=ft.BuildGeometry(new Point(0,0));
            var b=geo.Bounds;
            if(!b.IsEmpty){
                double pad=font.ExtraStroke*0.5;
                geo.Transform=new TranslateTransform(pad-b.Left,pad-b.Top);
                stroke.Width=b.Width+font.ExtraStroke;
                stroke.Height=b.Height+font.ExtraStroke;
            }else{
                stroke.Width=0;
                stroke.Height=0;
            }
            stroke.Data=geo;
            stroke.StrokeThickness=font.ExtraStroke;
            stroke.HorizontalAlignment=style.Align;
            stroke.RenderTransform=font.StrokeOffsetY!=0?(Transform)new TranslateTransform(0,font.StrokeOffsetY):Transform.Identity;
            stroke.Visibility=Visibility.Visible;
            label.Visibility=Visibility.Collapsed;
        }else{
            stroke.Visibility=Visibility.Collapsed;
            stroke.Data=null;
            stroke.Effect=null;
            stroke.Width=Double.NaN;
            stroke.Height=Double.NaN;
            label.Visibility=Visibility.Visible;
        }
    }
    TextBlock StyleNews(TextBlock t,string role){
        if(!siteFonts||Original(role))return t;
        var f=Face(role);
        t.FontFamily=f.family;t.FontWeight=FontWeight.FromOpenTypeWeight(f.weight);
        t.FontStyle=f.italic?FontStyles.Italic:FontStyles.Normal;t.Language=japan;
        return t;
    }
    string FontSummary(){
        return siteFonts
            ? L.F("本地字体\n栏目  {0}\n标题  {1}\n日期  {2}","ローカルフォント\nタブ  {0}\n見出し  {1}\n日付  {2}","Bundled Fonts\nTab  {0}\nTitle  {1}\nDate  {2}",Label("tab"),Label("title"),Label("date"))
            : L.T("原版字体","元のフォント","Default fonts");
    }
    void ToggleFonts(){
        siteFonts=!siteFonts;Paint();
        var tip=new ToolTip{Content=FontSummary(),PlacementTarget=Btn("More"),StaysOpen=true,IsOpen=true};
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        timer.Tick+=(s,e)=>{timer.Stop();tip.IsOpen=false;};timer.Start();
    }
    void VerifyFonts(Game g){
        foreach(var role in new[]{"tab","title","date"}){
            if(Original(role))continue;
            var f=Face(role);
            var type=new Typeface(f.family,f.italic?FontStyles.Italic:FontStyles.Normal,FontWeight.FromOpenTypeWeight(f.weight),FontStretches.Normal);
            GlyphTypeface glyph;
            var first=new FontFamily(f.family.Source.Split(',')[0]);
            type=new Typeface(first,type.Style,type.Weight,type.Stretch);
            if(!type.TryGetGlyphTypeface(out glyph))throw new Exception("Missing typeface "+g.id+" "+role);
            if(f.sources.Length>0&&!glyph.FontUri.LocalPath.ToLowerInvariant().Contains("font-trial"))throw new Exception("Embedded font not selected "+g.id+" "+role+" "+glyph.FontUri);
            if(g.id=="StellaSora_JP"&&role=="date"&&(!glyph.FamilyNames.Values.Any(n=>n.Contains("Outfit"))||!"0123456789/".All(c=>glyph.CharacterToGlyphMap.ContainsKey(c))))throw new Exception("Incorrect date font");
            File.AppendAllText(Path.Combine(Store.Profile,"fonts.txt"),g.id+" "+role+" "+f.label+" "+glyph.FontUri+Environment.NewLine);
        }
        if(Original("tab")&&((TextBlock)((Border)((Button)Stack("Tabs").Children[0]).Content).Child).FontFamily!=japanese)
            throw new Exception("Original tab font missing: "+g.id);
        if(Original("title")){
            var article=(DockPanel)((Button)Stack("Articles").Children[0]).Content;
            if(((TextBlock)article.Children[1]).FontFamily!=japanese)throw new Exception("Original title font missing: "+g.id);
        }
        siteFonts=false;Paint();siteFonts=true;Paint();
    }
 }
}
