using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace YostarDesktop {
 internal sealed class StellaDraw {
    public string id,type,name,banner,time,storage;
    public int stars;
    public bool up;
 }

 internal sealed class StellaPageResult {
    public string storage,storageJp,error;
    public int page,totalPages;
    public List<StellaDraw> rows=new List<StellaDraw>();
    public bool Valid {get{return error==null && !String.IsNullOrEmpty(storage) && rows.Count>0;}}
 }

 internal static class StellaOcr {
    static readonly object EngineLock=new object();
    static OcrEngine cachedEngine,cachedDigitEngine;
    static bool checkedEngine;

    public static bool IsJapaneseOcrAvailable(){
        return GetEngine()!=null;
    }

    static void InitEngines(){
        if(checkedEngine)return;
        checkedEngine=true;
        try{cachedEngine=OcrEngine.TryCreateFromLanguage(new Language("ja"));}
        catch(Exception){cachedEngine=null;}
        try{
            var langs=OcrEngine.AvailableRecognizerLanguages;
            Language best=null;
            foreach(var l in langs){
                if(l.LanguageTag.StartsWith("en",StringComparison.OrdinalIgnoreCase)){best=l;break;}
            }
            if(best==null){
                foreach(var l in langs){
                    if(l.LanguageTag.StartsWith("zh",StringComparison.OrdinalIgnoreCase)){best=l;break;}
                }
            }
            if(best!=null)cachedDigitEngine=OcrEngine.TryCreateFromLanguage(best);
        }catch(Exception){cachedDigitEngine=null;}
    }

    internal static OcrEngine GetEngine(){
        lock(EngineLock){InitEngines();return cachedEngine;}
    }

    internal static OcrEngine GetDigitEngine(){
        lock(EngineLock){InitEngines();return cachedDigitEngine;}
    }

    internal static Task<T> AwaitWinRt<T>(IAsyncOperation<T> op){
        var tcs=new TaskCompletionSource<T>();
        op.Completed=(info,status)=>{
            if(status==AsyncStatus.Completed)tcs.TrySetResult(info.GetResults());
            else if(status==AsyncStatus.Canceled)tcs.TrySetCanceled();
            else tcs.TrySetException(info.ErrorCode??new Exception("WinRT OCR failed"));
        };
        return tcs.Task;
    }

    internal static SoftwareBitmap ToSoftwareBitmap(Bitmap bmp){
        var rect=new Rectangle(0,0,bmp.Width,bmp.Height);
        var data=bmp.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
        try{
            int len=Math.Abs(data.Stride)*bmp.Height;
            var bytes=new byte[len];
            Marshal.Copy(data.Scan0,bytes,0,len);
            using(var writer=new DataWriter()){
                writer.WriteBytes(bytes);
                var buf=writer.DetachBuffer();
                return SoftwareBitmap.CreateCopyFromBuffer(buf,BitmapPixelFormat.Bgra8,bmp.Width,bmp.Height,BitmapAlphaMode.Premultiplied);
            }
        }finally{bmp.UnlockBits(data);}
    }

    internal static Color SampleBackground(Bitmap src,Rectangle crop){
        Color best=Color.White;
        int bestLum=-1;
        int x1=crop.X+1,y1=crop.Y+1,x2=Math.Max(x1,crop.Right-2),y2=Math.Max(y1,crop.Bottom-2);
        int[] xs={x1,x2,x1,x2},ys={y1,y1,y2,y2};
        for(int i=0;i<4;i++){
            var c=src.GetPixel(xs[i],ys[i]);
            int lum=c.R+c.G+c.B;
            if(lum>bestLum){bestLum=lum;best=c;}
        }
        return best;
    }

    internal static Bitmap CropScale(Bitmap src,Rectangle crop,int scale,double stretchX=1.0){
        crop.Intersect(new Rectangle(0,0,src.Width,src.Height));
        if(crop.Width<2 || crop.Height<2)return null;
        int pad=Math.Max(6,scale*4);
        int sw=Math.Max(2,(int)Math.Round(crop.Width*scale*stretchX)),sh=Math.Max(2,crop.Height*scale);
        var dst=new Bitmap(sw+pad*2,sh+pad*2,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(dst)){
            g.Clear(SampleBackground(src,crop));
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(src,new Rectangle(pad,pad,sw,sh),crop,GraphicsUnit.Pixel);
        }
        return dst;
    }

    // Tightly bound ink pixels inside a cell (padDiv=0 returns exact glyph ink bounds).
    internal static Rectangle TightInkRect(Bitmap src,Rectangle crop,int padDiv=3){
        crop.Intersect(new Rectangle(0,0,src.Width,src.Height));
        if(crop.Width<4 || crop.Height<4)return crop;
        var bg=SampleBackground(src,crop);
        int bgLum=bg.R+bg.G+bg.B;
        var data=src.LockBits(crop,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride,w=crop.Width,h=crop.Height;
            var px=new byte[stride*h];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            int minX=w,maxX=-1,minY=h,maxY=-1;
            for(int y=0;y<h;y++){
                int off=y*stride;
                for(int x=0;x<w;x++){
                    byte B=px[off+x*4],G=px[off+x*4+1],R=px[off+x*4+2];
                    int lum=R+G+B;
                    int colorDiff=Math.Abs(R-bg.R)+Math.Abs(G-bg.G)+Math.Abs(B-bg.B);
                    if(bgLum-lum>75 || colorDiff>95){
                        if(x<minX)minX=x;
                        if(x>maxX)maxX=x;
                        if(y<minY)minY=y;
                        if(y>maxY)maxY=y;
                    }
                }
            }
            if(maxX<=minX || maxY<=minY)return crop;
            int pad=padDiv>0?Math.Max(4,(maxY-minY)/padDiv):0;
            var tight=Rectangle.FromLTRB(crop.X+minX-pad,crop.Y+minY-pad,crop.X+maxX+pad+1,crop.Y+maxY+pad+1);
            tight.Intersect(crop);
            return tight.Width>=2 && tight.Height>=2?tight:crop;
        }finally{src.UnlockBits(data);}
    }

    internal static async Task<string> ReadTextFromBitmap(OcrEngine engine,Bitmap scaled){
        if(scaled==null)return "";
        using(var sb=ToSoftwareBitmap(scaled)){
            var result=await AwaitWinRt(engine.RecognizeAsync(sb)).ConfigureAwait(false);
            if(result==null || result.Lines==null || result.Lines.Count==0)return "";
            return String.Join("",result.Lines.Select(l=>l.Text)).Replace(" ","").Replace("\u3000","");
        }
    }

    internal static async Task<string> ReadText(OcrEngine engine,Bitmap src,Rectangle crop,int scale,double stretchX=1.0){
        using(var scaled=CropScale(src,crop,scale,stretchX)){
            return await ReadTextFromBitmap(engine,scaled).ConfigureAwait(false);
        }
    }

    // Stitch name ink tightly next to banner ink (eliminating the wide column gap) so Windows ja OCR locks onto
    // one contiguous baseline and never discards short 2-char katakana names like "シア".
    internal static async Task<string> ReadStitchedName(OcrEngine engine,Bitmap src,Rectangle nameRect,Rectangle bannerRect,int scale,bool nameFirst=true){
        var a=TightInkRect(src,nameRect,0);
        var b=TightInkRect(src,bannerRect,0);
        if(a.Width<2 || a.Height<2 || b.Width<2 || b.Height<2)return "";
        int h=Math.Max(a.Height,b.Height);
        int gap=Math.Max(6,h/2);
        int pad=Math.Max(12,h*2/3);
        int baseW=a.Width+gap+b.Width+pad*2;
        int baseH=h+pad*2;
        double splitX=nameFirst?(pad+a.Width+gap*0.5)*scale:(pad+b.Width+gap*0.5)*scale;
        using(var strip=new Bitmap(baseW,baseH,PixelFormat.Format32bppPArgb)){
            using(var g=Graphics.FromImage(strip)){
                g.Clear(SampleBackground(src,nameRect));
                if(nameFirst){
                    g.DrawImage(src,new Rectangle(pad,pad+(h-a.Height)/2,a.Width,a.Height),a,GraphicsUnit.Pixel);
                    g.DrawImage(src,new Rectangle(pad+a.Width+gap,pad+(h-b.Height)/2,b.Width,b.Height),b,GraphicsUnit.Pixel);
                }else{
                    g.DrawImage(src,new Rectangle(pad,pad+(h-b.Height)/2,b.Width,b.Height),b,GraphicsUnit.Pixel);
                    g.DrawImage(src,new Rectangle(pad+b.Width+gap,pad+(h-a.Height)/2,a.Width,a.Height),a,GraphicsUnit.Pixel);
                }
            }
            using(var dst=scale==1?(Bitmap)strip.Clone():new Bitmap(baseW*scale,baseH*scale,PixelFormat.Format32bppPArgb)){
                if(scale!=1){
                    using(var g=Graphics.FromImage(dst)){
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.DrawImage(strip,0,0,dst.Width,dst.Height);
                    }
                }
                using(var sb=ToSoftwareBitmap(dst)){
                    var result=await AwaitWinRt(engine.RecognizeAsync(sb)).ConfigureAwait(false);
                    if(result==null || result.Lines==null || result.Lines.Count==0)return "";
                    var words=result.Lines
                        .SelectMany(l=>l.Words)
                        .Where(w=>{
                            double cx=w.BoundingRect.X+w.BoundingRect.Width*0.5;
                            return nameFirst?(cx<splitX):(cx>splitX);
                        })
                        .OrderBy(w=>w.BoundingRect.X)
                        .Select(w=>w.Text);
                    return String.Join("",words).Replace(" ","").Replace("\u3000","");
                }
            }
        }
    }

    internal struct HeaderInfo {
        public Rectangle Rect;
        public double Coverage;
        public double LeftCoverage;
        public bool HasTitleBar;
    }

    static bool IsHeaderNavy(byte R,byte G,byte B){
        return B>=90 && B<=160 && R>=15 && R<=72 && G>=30 && G<=95 && (B-R)>=52 && (B-G)>=30;
    }

    // Locate the dark-navy table header (#264278) using contiguous horizontal run (ignoring background blur).
    internal static HeaderInfo LocateHeader(Bitmap bmp){
        var info=new HeaderInfo();
        int w=bmp.Width,h=bmp.Height;
        if(w<320 || h<200)return info;
        var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride;
            var px=new byte[stride*h];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            int yStart=h/8,yEnd=h*2/3;
            int xStart=w/24,xEnd=w-w/24;
            var counts=new int[h];
            for(int y=yStart;y<yEnd;y++){
                int off=y*stride,cnt=0;
                for(int x=xStart;x<xEnd;x++){
                    if(IsHeaderNavy(px[off+x*4+2],px[off+x*4+1],px[off+x*4]))cnt++;
                }
                counts[y]=cnt;
            }
            int bestTop=-1,bestBot=-1,curTop=-1;
            int minRowPx=(int)(w*0.28);
            for(int y=yStart;y<yEnd;y++){
                if(counts[y]>=minRowPx){
                    if(curTop<0)curTop=y;
                    if(bestTop<0 || (y-curTop)>(bestBot-bestTop)){bestTop=curTop;bestBot=y;}
                }else curTop=-1;
            }
            if(bestTop<0)return info;
            int bh=bestBot-bestTop+1;
            if(bh<10)return info;

            // Project vertically across the header band and extract the longest contiguous horizontal run.
            // White header letters only create tiny horizontal gaps (< 2.5% of width), whereas wallpaper outside
            // the white dialog is separated by a wide white gap.
            var colNavy=new bool[w];
            int minColHits=Math.Max(2,bh/3);
            for(int x=xStart;x<xEnd;x++){
                int hits=0;
                for(int y=bestTop;y<=bestBot;y++){
                    int off=y*stride+x*4;
                    if(IsHeaderNavy(px[off+2],px[off+1],px[off]))hits++;
                }
                colNavy[x]=hits>=minColHits;
            }
            int maxGap=Math.Max(6,(int)(w*0.022));
            int runL=-1,runR=-1,bestL=-1,bestR=-1,gap=0;
            for(int x=xStart;x<xEnd;x++){
                if(colNavy[x]){
                    if(runL<0)runL=x;
                    runR=x;gap=0;
                }else if(runL>=0){
                    gap++;
                    if(gap>maxGap){
                        if(bestL<0 || (runR-runL)>(bestR-bestL)){bestL=runL;bestR=runR;}
                        runL=-1;runR=-1;gap=0;
                    }
                }
            }
            if(runL>=0 && (bestL<0 || (runR-runL)>(bestR-bestL))){bestL=runL;bestR=runR;}
            if(bestL<0)return info;

            int minL=bestL,maxR=bestR,bw=maxR-minL+1;
            if(bw<w*0.42)return info;
            double ratio=(double)bw/bh;
            if(ratio<15.0 || ratio>40.0)return info;

            int leftLimit=minL+(int)(bw*0.35);
            int totalNavy=0,leftNavy=0,leftTotal=0;
            for(int y=bestTop;y<=bestBot;y++){
                int off=y*stride;
                for(int x=minL;x<=maxR;x++){
                    bool navy=IsHeaderNavy(px[off+x*4+2],px[off+x*4+1],px[off+x*4]);
                    if(navy)totalNavy++;
                    if(x<leftLimit){leftTotal++;if(navy)leftNavy++;}
                }
            }
            info.Rect=new Rectangle(minL,bestTop,bw,bh);
            info.Coverage=(double)totalNavy/(bw*bh);
            info.LeftCoverage=leftTotal>0?(double)leftNavy/leftTotal:0;

            // Verify bright teal modal title bar ("履歴") above the table header, and ensure the
            // navy header spans nearly the full width of the title bar (rejects open dropdowns).
            int ty1=Math.Max(0,bestTop-(int)(bw*0.24));
            int ty2=Math.Max(0,bestTop-(int)(bw*0.06));
            int bestTealRow=0,tealL=w,tealR=0;
            for(int y=ty1;y<ty2;y++){
                int off=y*stride,teal=0,rl=w,rr=0;
                for(int x=xStart;x<xEnd;x++){
                    byte B=px[off+x*4],G=px[off+x*4+1],R=px[off+x*4+2];
                    if(G>=140 && B>=140 && R<=85 && (G-R)>=65 && (B-R)>=65){
                        teal++;
                        if(x<rl)rl=x;
                        if(x>rr)rr=x;
                    }
                }
                if(teal>bestTealRow){bestTealRow=teal;tealL=rl;tealR=rr;}
            }
            int tealSpan=tealR>tealL?(tealR-tealL+1):0;
            info.HasTitleBar=bestTealRow>=w*0.40 && tealSpan>=w*0.45;
            if(info.HasTitleBar && bw<tealSpan*0.85){
                // Dropdown menu occludes the left side of the navy header bar.
                info.LeftCoverage=0;
            }
            return info;
        }finally{bmp.UnlockBits(data);}
    }

    // Fast perceptual fingerprint of the gacha table area for change/stability detection during live monitoring.
    public static ulong ComputeTableHash(Bitmap bmp,out bool hasValidHeader){
        hasValidHeader=false;
        var hdr=LocateHeader(bmp);
        if(hdr.Rect.IsEmpty || !hdr.HasTitleBar || hdr.Coverage<0.80 || hdr.LeftCoverage<0.72)return 0;
        hasValidHeader=true;
        var r=hdr.Rect;
        double pitch=r.Width*0.0595;
        int y1=Math.Max(0,r.Y-(int)(r.Width*0.105));
        int y2=Math.Min(bmp.Height,r.Bottom+(int)(pitch*6.4));
        int x1=Math.Max(0,r.X);
        int x2=Math.Min(bmp.Width,r.Right);
        int sampleW=x2-x1,sampleH=y2-y1;
        if(sampleW<20 || sampleH<20)return 0;
        var data=bmp.LockBits(new Rectangle(x1,y1,sampleW,sampleH),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride;
            var px=new byte[stride*sampleH];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            ulong hash=14695981039346656037UL;
            int stepX=Math.Max(1,sampleW/48);
            int stepY=Math.Max(1,sampleH/32);
            for(int y=0;y<sampleH;y+=stepY){
                int off=y*stride;
                for(int x=0;x<sampleW;x+=stepX){
                    int lum=(px[off+x*4]+px[off+x*4+1]*2+px[off+x*4+2])>>5; // quantize to 0..31 to tolerate minor compression jitter
                    hash^=(byte)lum;
                    hash*=1099511628211UL;
                }
            }
            return hash;
        }finally{bmp.UnlockBits(data);}
    }

    struct RowVisual {
        public bool HasRow;
        public int Stars;
        public bool IsUp;
    }

    static RowVisual[] MeasureRows(Bitmap bmp,Rectangle hdr){
        var rows=new RowVisual[5];
        int w=bmp.Width,h=bmp.Height;
        double W=hdr.Width;
        double pitch=W*0.0595;
        var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride;
            var px=new byte[stride*h];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            int sx1=Math.Max(0,hdr.X+(int)(W*0.13));
            int sx2=Math.Min(w,hdr.X+(int)(W*0.275));
            int ux1=Math.Max(0,hdr.X);
            int ux2=Math.Min(w,hdr.X+(int)(W*0.065));
            int gx1=Math.Max(0,hdr.X+(int)(W*0.275));
            int gx2=Math.Min(w,hdr.X+(int)(W*0.330));
            for(int i=0;i<5;i++){
                int ry1=Math.Max(0,hdr.Bottom+(int)Math.Round(i*pitch)+2);
                int ry2=Math.Min(h,hdr.Bottom+(int)Math.Round((i+1)*pitch)-2);
                if(ry2<=ry1+4)continue;
                int starPx=0,starMinX=sx2,starMaxX=sx1,redPx=0;
                long sumR=0,sumB=0,bgCnt=0;
                for(int y=ry1;y<ry2;y++){
                    int off=y*stride;
                    for(int x=sx1;x<sx2;x++){
                        byte B=px[off+x*4],G=px[off+x*4+1],R=px[off+x*4+2];
                        if(R>205 && G>165 && B<135 && (R-B)>85){
                            starPx++;
                            if(x<starMinX)starMinX=x;
                            if(x>starMaxX)starMaxX=x;
                        }
                    }
                    for(int x=ux1;x<ux2;x++){
                        byte B=px[off+x*4],G=px[off+x*4+1],R=px[off+x*4+2];
                        if(R>185 && G<105 && B<115 && (R-G)>90)redPx++;
                    }
                    for(int x=gx1;x<gx2;x++){
                        sumB+=px[off+x*4];sumR+=px[off+x*4+2];bgCnt++;
                    }
                }
                int minStarPx=Math.Max(20,(int)(W*0.10));
                if(starPx<minStarPx || starMaxX<=starMinX)continue;
                double span=(starMaxX-starMinX)/W;
                bool warmBg=bgCnt>0 && ((sumR-sumB)/bgCnt)>=10;
                int stars=span>=0.081 || (span>=0.076 && warmBg)?5:span>=0.064?4:3;
                int minRedPx=Math.Max(15,(int)(W*0.04));
                rows[i]=new RowVisual{HasRow=true,Stars=stars,IsUp=redPx>=minRedPx};
            }
        }finally{bmp.UnlockBits(data);}
        return rows;
    }

    static string ParseTypeHint(string raw){
        if(String.IsNullOrEmpty(raw))return "";
        if(raw.IndexOf('巡')>=0 || raw.IndexOf('遊')>=0 || raw.IndexOf('者')>=0)return "character";
        if(raw.IndexOf('ロ')>=0 || raw.IndexOf('ス')>=0 || raw.IndexOf('レ')>=0 || raw.IndexOf('コ')>=0)return "disc";
        return "";
    }

    internal static string ParseTime(string raw){
        if(String.IsNullOrEmpty(raw))return null;
        string s=raw.Normalize(System.Text.NormalizationForm.FormKC)
            .Replace('O','0').Replace('o','0').Replace('I','1').Replace('l','1').Replace('|','1');
        // Extract digits cleanly when OCR misreads separators like '/' or ':'.
        var m=Regex.Match(s,@"(20\d{2})\D{0,2}(\d{2})\D{0,2}(\d{2})\D{0,2}(\d{2})\D{0,2}(\d{2})");
        if(!m.Success)return null;
        int yr,mo,dy,hr,mi;
        if(!Int32.TryParse(m.Groups[1].Value,out yr) || !Int32.TryParse(m.Groups[2].Value,out mo) ||
           !Int32.TryParse(m.Groups[3].Value,out dy) || !Int32.TryParse(m.Groups[4].Value,out hr) ||
           !Int32.TryParse(m.Groups[5].Value,out mi))return null;
        if(mo<1 || mo>12 || dy<1 || dy>31 || hr<0 || hr>23 || mi<0 || mi>59)return null;
        return String.Format("{0:0000}/{1:00}/{2:00} {3:00}:{4:00}",yr,mo,dy,hr,mi);
    }

    internal static bool ParsePageStrict(string raw,out int page,out int total){
        page=total=0;
        if(String.IsNullOrEmpty(raw))return false;
        string s=raw.Normalize(System.Text.NormalizationForm.FormKC);
        var m=Regex.Match(s,@"(\d+)\s*[/／|\\ー\-ノ′']\s*(\d+)");
        if(m.Success && Int32.TryParse(m.Groups[1].Value,out page) && Int32.TryParse(m.Groups[2].Value,out total) &&
           page>=1 && total>=page && total<=9999)return true;
        page=total=0;
        return false;
    }

    internal static bool ParsePage(string raw,out int page,out int total,int expectedTotal=0){
        if(ParsePageStrict(raw,out page,out total))return true;
        page=total=0;
        if(String.IsNullOrEmpty(raw))return false;
        string s=raw.Normalize(System.Text.NormalizationForm.FormKC);
        // Loose fallback only when all strict stretched attempts failed.
        var fused=Regex.Match(s,@"(\d+)\s*卩\s*(\d*)");
        if(fused.Success && Int32.TryParse(fused.Groups[1].Value,out page) &&
           Int32.TryParse("7"+fused.Groups[2].Value,out total) && page>=1 && total>=page && total<=9999)return true;
        if(expectedTotal>0){
            string digits=Regex.Replace(s,@"\D","");
            string totStr=expectedTotal.ToString();
            if(digits.Length>totStr.Length && digits.EndsWith(totStr,StringComparison.Ordinal)){
                string prefix=digits.Substring(0,digits.Length-totStr.Length);
                if(prefix.Length>1 && prefix.EndsWith("1",StringComparison.Ordinal)){
                    int p1;
                    if(Int32.TryParse(prefix.Substring(0,prefix.Length-1),out p1) && p1>=1 && p1<=expectedTotal){
                        page=p1;total=expectedTotal;return true;
                    }
                }
                int p2;
                if(Int32.TryParse(prefix,out p2) && p2>=1 && p2<=expectedTotal){
                    page=p2;total=expectedTotal;return true;
                }
            }
        }
        page=total=0;
        return false;
    }

    static async Task<Tuple<int,int>> ReadPageNumber(OcrEngine jaEngine,OcrEngine digitEngine,Bitmap bmp,Rectangle pageRect,int scale,int expectedTotal){
        var primary=digitEngine??jaEngine;
        // Horizontal stretch (1.45x / 1.60x) prevents condensed '7' from turning into '1' and '/7' from fusing into '卩'.
        string r1=await ReadText(primary,bmp,pageRect,scale,1.45).ConfigureAwait(false);
        string r2=await ReadText(primary,bmp,pageRect,scale,1.60).ConfigureAwait(false);
        int p1,t1,p2,t2;
        bool ok1=ParsePageStrict(r1,out p1,out t1);
        bool ok2=ParsePageStrict(r2,out p2,out t2);
        if(ok1 && ok2 && p1==p2 && t1==t2)return Tuple.Create(p1,t1);

        var votes=new Dictionary<long,int>();
        var raws=new List<string>{r1,r2};
        Action<bool,int,int,int> addVote=(ok,p,t,weight)=>{
            if(!ok)return;
            long key=((long)p<<20)|(uint)t;
            int bonus=(expectedTotal>0 && t==expectedTotal)?1:0;
            int cur;votes[key]=(votes.TryGetValue(key,out cur)?cur:0)+weight+bonus;
        };
        int pw=digitEngine!=null?2:1;
        addVote(ok1,p1,t1,pw);
        addVote(ok2,p2,t2,pw);

        var extras=new List<Tuple<OcrEngine,int,double,int>>{
            Tuple.Create(primary,scale,1.35,pw),
            Tuple.Create(primary,Math.Min(4,scale+1),1.55,pw)
        };
        if(digitEngine!=null)extras.Add(Tuple.Create(jaEngine,scale,1.50,1));
        else extras.Add(Tuple.Create(jaEngine,Math.Min(4,scale+1),1.40,1));

        foreach(var ex in extras){
            string raw=await ReadText(ex.Item1,bmp,pageRect,ex.Item2,ex.Item3).ConfigureAwait(false);
            raws.Add(raw);
            int ep,et;
            addVote(ParsePageStrict(raw,out ep,out et),ep,et,ex.Item4);
        }
        if(votes.Count>0){
            long bestKey=votes.OrderByDescending(kv=>kv.Value).First().Key;
            return Tuple.Create((int)(bestKey>>20),(int)(bestKey&0xFFFFF));
        }
        // Fallback: loose parse on stretched reads only after strict attempts all failed.
        foreach(string raw in raws){
            int lp,lt;
            if(ParsePage(raw,out lp,out lt,expectedTotal))return Tuple.Create(lp,lt);
        }
        string plain=await ReadText(primary,bmp,pageRect,scale,1.0).ConfigureAwait(false);
        int fp,ft;
        if(ParsePage(plain,out fp,out ft,expectedTotal))return Tuple.Create(fp,ft);
        return Tuple.Create(0,0);
    }

    public static async Task<StellaPageResult> RecognizeAsync(Bitmap bmp,StellaCatalog catalog,int expectedTotal=0){
        var result=new StellaPageResult();
        var engine=GetEngine();
        if(engine==null){result.error="no_ocr";return result;}
        var digitEngine=GetDigitEngine();
        var numEngine=digitEngine??engine;
        var hdr=LocateHeader(bmp);
        if(hdr.Rect.IsEmpty || !hdr.HasTitleBar){result.error="no_table";return result;}
        if(hdr.Coverage<0.80 || hdr.LeftCoverage<0.72){result.error="occluded";return result;}

        var r=hdr.Rect;
        double W=r.Width;
        double pitch=W*0.0595;
        int scale=W>=1150?1:Math.Max(2,Math.Min(4,(int)Math.Ceiling(1800.0/W)));

        var poolRect=new Rectangle(r.X+(int)(W*0.038),r.Y-(int)(W*0.105),(int)(W*0.35),(int)(W*0.050));
        string poolRaw=await ReadText(engine,bmp,poolRect,scale).ConfigureAwait(false);
        var storage=catalog.MatchStorage(poolRaw);
        if(storage==null && scale<4){
            poolRaw=await ReadText(engine,bmp,poolRect,scale+1).ConfigureAwait(false);
            storage=catalog.MatchStorage(poolRaw);
        }
        if(storage==null){result.error="unknown_pool";return result;}
        result.storage=storage.id;
        result.storageJp=storage.jp;

        // Pill sits cleanly between '<' (ends ~0.438W) and '>' (starts ~0.556W).
        var pageRect=new Rectangle(r.X+(int)(W*0.448),r.Bottom+(int)(pitch*5.22),(int)(W*0.104),(int)(W*0.064));
        var pageNum=await ReadPageNumber(engine,digitEngine,bmp,pageRect,scale,expectedTotal).ConfigureAwait(false);
        if(pageNum.Item1>0 && pageNum.Item2>=pageNum.Item1){result.page=pageNum.Item1;result.totalPages=pageNum.Item2;}

        var visuals=MeasureRows(bmp,r);
        int visualCount=0;
        for(int i=0;i<5;i++){if(visuals[i].HasRow)visualCount++;else break;}
        for(int i=0;i<visualCount;i++){
            int y=r.Bottom+(int)Math.Round(i*pitch)+2;
            int rh=Math.Max(8,(int)Math.Round(pitch)-4);
            var typeRect=new Rectangle(r.X+(int)(W*0.025),y,(int)(W*0.115),rh);
            var nameRect=new Rectangle(r.X+(int)(W*0.270),y,(int)(W*0.190),rh);
            var bannerRect=new Rectangle(r.X+(int)(W*0.460),y,(int)(W*0.295),rh);
            var timeRect=new Rectangle(r.X+(int)(W*0.750),y,(int)(W*0.250),rh);

            string nameRaw=await ReadText(engine,bmp,nameRect,scale).ConfigureAwait(false);
            string bannerRaw=await ReadText(engine,bmp,bannerRect,scale).ConfigureAwait(false);
            string timeRaw=await ReadText(numEngine,bmp,timeRect,scale).ConfigureAwait(false);
            string time=ParseTime(timeRaw);
            if(time==null){
                timeRaw=await ReadText(numEngine,bmp,timeRect,scale,1.35).ConfigureAwait(false);
                time=ParseTime(timeRaw);
            }
            if(time==null){
                timeRaw=await ReadText(numEngine,bmp,timeRect,Math.Min(4,scale+1),1.35).ConfigureAwait(false);
                time=ParseTime(timeRaw);
            }
            if(time==null && digitEngine!=null){
                timeRaw=await ReadText(engine,bmp,timeRect,Math.Min(4,scale+1),1.35).ConfigureAwait(false);
                time=ParseTime(timeRaw);
            }
            if(time==null)continue;

            // Catalog has zero duplicate JP names; only OCR the type column or fallback name crops if needed.
            string typeHint=visuals[i].Stars==3?"disc":"";
            var matched=catalog.MatchItem(nameRaw,typeHint,visuals[i].Stars);
            if(matched==null){
                string typeRaw=await ReadText(engine,bmp,typeRect,scale).ConfigureAwait(false);
                typeHint=ParseTypeHint(typeRaw);
                matched=catalog.MatchItem(nameRaw,typeHint,visuals[i].Stars);
                if(matched==null){
                    // Stage 2: stitch name ink tightly next to banner ink so ja OCR never drops short 2-char katakana ("シア").
                    var tight=TightInkRect(bmp,nameRect);
                    var candidates=new Func<Task<string>>[]{
                        ()=>ReadStitchedName(engine,bmp,nameRect,bannerRect,scale,true),
                        ()=>ReadStitchedName(engine,bmp,nameRect,bannerRect,Math.Min(4,scale+1),true),
                        ()=>ReadStitchedName(engine,bmp,nameRect,bannerRect,scale,false),
                        ()=>ReadText(engine,bmp,tight,scale,1.0),
                        ()=>ReadText(engine,bmp,nameRect,Math.Min(4,scale+1),1.0)
                    };
                    foreach(var fn in candidates){
                        string retryName=await fn().ConfigureAwait(false);
                        if(String.IsNullOrEmpty(retryName))continue;
                        if(String.IsNullOrEmpty(nameRaw))nameRaw=retryName;
                        var retryMatch=catalog.MatchItem(retryName,typeHint,visuals[i].Stars);
                        if(retryMatch!=null){matched=retryMatch;nameRaw=retryName;break;}
                    }
                }
            }
            string finalId=matched!=null?matched.id:"";
            string finalName=matched!=null?matched.jp:StellaCatalog.Compact(nameRaw);
            if(String.IsNullOrEmpty(finalName))continue;
            string finalType=matched!=null?matched.type:(String.IsNullOrEmpty(typeHint)?"disc":typeHint);
            int finalStars=matched!=null?matched.stars:visuals[i].Stars;
            string banner=catalog.MatchBanner(bannerRaw,result.storage);

            result.rows.Add(new StellaDraw{
                id=finalId,
                type=finalType,
                name=finalName,
                banner=banner,
                time=time,
                storage=result.storage,
                stars=finalStars,
                up=visuals[i].IsUp
            });
        }
        if(result.rows.Count==0)result.error="empty_rows";
        else if(result.rows.Count<visualCount ||
                (result.page>0 && result.totalPages>0 && result.page<result.totalPages && result.rows.Count<5))
            result.error="incomplete_rows";
        return result;
    }

    // Zero-intrusion window capture for StellaSora.exe (no memory reading, no DLL injection).
    [StructLayout(LayoutKind.Sequential)] struct WinRect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct WinPoint { public int X,Y; }
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd,out WinRect rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hWnd,ref WinPoint pt);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd,IntPtr hdcBlt,uint nFlags);
    delegate bool EnumWindowsProc(IntPtr hWnd,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc,IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd,out uint pid);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd,out WinRect rect);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attr,out WinRect rect,int size);

    static void PhysicalClientSize(IntPtr hwnd,out int w,out int h){
        WinRect cr;
        w=h=0;
        if(!GetClientRect(hwnd,out cr))return;
        w=cr.Right-cr.Left;h=cr.Bottom-cr.Top;
        if(w<=0 || h<=0)return;
        // If GetWindowRect is DPI-virtualized (smaller than DWM's physical frame bounds), scale to exact physical pixels.
        try{
            WinRect wr,dwm;
            if(GetWindowRect(hwnd,out wr) && DwmGetWindowAttribute(hwnd,9,out dwm,Marshal.SizeOf(typeof(WinRect)))==0){
                int wrW=wr.Right-wr.Left,dwmW=dwm.Right-dwm.Left;
                if(wrW>0 && dwmW>wrW*1.05){
                    uint winDpi=GetDpiForWindow(hwnd);
                    double factor=winDpi>96?(winDpi/96.0):((double)dwmW/wrW);
                    w=(int)Math.Round(w*factor);
                    h=(int)Math.Round(h*factor);
                }
            }
        }catch(Exception){}
    }

    public static IntPtr FindGameWindow(){
        return FindProcessWindow("StellaSora");
    }

    internal static IntPtr FindProcessWindow(string processName){
        var pids=new HashSet<uint>();
        try{
            foreach(var p in Process.GetProcessesByName(processName))pids.Add((uint)p.Id);
        }catch(Exception){return IntPtr.Zero;}
        if(pids.Count==0)return IntPtr.Zero;
        IntPtr found=IntPtr.Zero;
        int bestArea=0;
        EnumWindows((hWnd,lp)=>{
            if(!IsWindowVisible(hWnd) || IsIconic(hWnd))return true;
            uint pid;GetWindowThreadProcessId(hWnd,out pid);
            if(!pids.Contains(pid))return true;
            WinRect cr;
            if(!GetClientRect(hWnd,out cr))return true;
            int area=(cr.Right-cr.Left)*(cr.Bottom-cr.Top);
            if(area>bestArea && cr.Right-cr.Left>=320 && cr.Bottom-cr.Top>=200){
                bestArea=area;found=hWnd;
            }
            return true;
        },IntPtr.Zero);
        return found;
    }

    static bool IsMostlyBlack(Bitmap bmp){
        int w=bmp.Width,h=bmp.Height;
        int stepX=Math.Max(1,w/16),stepY=Math.Max(1,h/12);
        int nonBlack=0;
        for(int y=stepY;y<h-stepY;y+=stepY)for(int x=stepX;x<w-stepX;x+=stepX){
            var c=bmp.GetPixel(x,y);
            if(c.R>8 || c.G>8 || c.B>8)nonBlack++;
        }
        return nonBlack<4;
    }

    public static Bitmap CaptureGameWindow(out string error){
        return CaptureProcessWindow("StellaSora",out error);
    }

    internal static Bitmap CaptureProcessWindow(string processName,out string error){
        error=null;
        IntPtr hwnd=FindProcessWindow(processName);
        if(hwnd==IntPtr.Zero){error=L.F("未检测到正在运行的 {0} 游戏窗口（请勿最小化）。","起動中の {0} ウィンドウが見つかりません（最小化しないでください）。","Running {0} window not found (do not minimize it).",processName);return null;}
        int w,h;
        PhysicalClientSize(hwnd,out w,out h);
        if(w<320 || h<200){error=L.T("游戏窗口尺寸过小，请展开后再试。","ゲームウィンドウが小さすぎます。拡大してから再試行してください。","Game window is too small. Please restore or enlarge it.");return null;}

        var bmp=new Bitmap(w,h,PixelFormat.Format32bppArgb);
        try{
            bool ok=false;
            using(var g=Graphics.FromImage(bmp)){
                IntPtr hdc=g.GetHdc();
                try{ok=PrintWindow(hwnd,hdc,3);} // PW_CLIENTONLY | PW_RENDERFULLCONTENT
                finally{g.ReleaseHdc(hdc);}
            }
            if(ok && !IsMostlyBlack(bmp))return bmp;
            // Fallback for swapchains that do not render via PrintWindow.
            var pt=new WinPoint{X=0,Y=0};
            if(ClientToScreen(hwnd,ref pt)){
                using(var g=Graphics.FromImage(bmp))
                    g.CopyFromScreen(pt.X,pt.Y,0,0,new System.Drawing.Size(w,h),CopyPixelOperation.SourceCopy);
                if(!IsMostlyBlack(bmp))return bmp;
            }
            bmp.Dispose();
            error=L.T("未能捕获游戏画面，请确保游戏窗口处于可见状态。","ゲーム画面を取得できませんでした。ウィンドウが隠れていないか確認してください。","Failed to capture game window. Ensure the window is visible.");
            return null;
        }catch(Exception){
            bmp.Dispose();
            error=L.T("捕获游戏画面失败，请重试。","ゲーム画面の取得に失敗しました。再試行してください。","Failed to capture game window. Please retry.");
            return null;
        }
    }
 }
}
