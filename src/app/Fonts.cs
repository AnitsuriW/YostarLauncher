using System;
using System.IO;
using System.Linq;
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
        public readonly string[] Families;
        public ActionFont Progress;
        public string BundledRole;
        public FontWeight BundledWeight=FontWeights.Bold;
        public ActionFont(double size,params string[] families){Size=size;Families=families;}
    }
    ActionFont currentActionFont;
    GlyphTypeface actionGlyphs;
    static bool CoversLabel(GlyphTypeface glyphs,string text){
        if(glyphs==null)return false;
        foreach(char c in text){
            ushort index;
            if(!glyphs.CharacterToGlyphMap.TryGetValue(c,out index) || index==0)return false;
        }
        return true;
    }
    IEnumerable<Typeface> ActionTypefaces(ActionFont font){
        if(font.BundledRole!=null && faces!=null && faces.ContainsKey(active.id) && !Original(font.BundledRole)){
            var local=Face(font.BundledRole).family.Source.Split(',')[0];
            yield return new Typeface(new FontFamily(local),FontStyles.Normal,font.BundledWeight,FontStretches.Normal);
        }
        foreach(string name in font.Families)
            yield return new Typeface(new FontFamily(name),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
    }
    void ResetActionLabel(TextBlock label){
        currentActionFont=null;
        actionGlyphs=null;
        label.ClearValue(TextBlock.FontFamilyProperty);
        label.FontWeight=FontWeights.Bold;
        label.ClearValue(UIElement.RenderTransformProperty);
        label.ClearValue(Typography.NumeralAlignmentProperty);
    }
    void StyleActionLabel(TextBlock label,ActionButtonStyle style){
        var font=L.IsJa?style.Ja:L.IsZh?style.Zh:style.En;
        bool progress=label.Text.EndsWith("%",StringComparison.Ordinal);
        if(progress && font!=null && font.Progress!=null)font=font.Progress;
        // Resolve one face for the entire status, including punctuation and progress digits.
        if(font!=currentActionFont || !CoversLabel(actionGlyphs,label.Text)){
            ResetActionLabel(label);
            currentActionFont=font;
            if(font!=null)foreach(var face in ActionTypefaces(font)){
                GlyphTypeface glyphs;
                if(!face.TryGetGlyphTypeface(out glyphs) || !CoversLabel(glyphs,label.Text) ||
                   !CoversLabel(glyphs,"0123456789%"))continue;
                actionGlyphs=glyphs;
                label.FontFamily=face.FontFamily;
                label.FontWeight=face.Weight;
                break;
            }
            label.RenderTransformOrigin=new Point(0.5,0.5);
            label.RenderTransform=active.id=="BlueArchive_JP"?(Transform)new SkewTransform(-6,0):Transform.Identity;
            Typography.SetNumeralAlignment(label,FontNumeralAlignment.Tabular);
        }
        double size=font==null?20:font.Size;
        // Keep the type size steady as progress moves from 9% to 10% to 100%.
        if(actionGlyphs!=null && progress){
            var glyphs=actionGlyphs.CharacterToGlyphMap;
            var widths=actionGlyphs.AdvanceWidths;
            double em=label.Text.Where(c=>!Char.IsDigit(c)).Sum(c=>widths[glyphs[c]])+
                      3*"0123456789".Max(c=>widths[glyphs[c]]);
            double width=Btn("Play").Width-style.Margin.Left-style.Margin.Right;
            size=Math.Min(size,(width-2)/em);
        }
        label.FontSize=size;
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
