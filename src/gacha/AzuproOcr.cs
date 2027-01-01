using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Media.Ocr;

namespace YostarDesktop {
 internal static class AzuproOcr {
    public static IntPtr FindGameWindow(){
        return StellaOcr.FindProcessWindow("AzurPromiliaJP");
    }

    public static Bitmap CaptureGameWindow(out string error){
        return StellaOcr.CaptureProcessWindow("AzurPromiliaJP",out error);
    }

    static bool IsHeaderGray(byte R,byte G,byte B){
        return R>=55 && R<=125 && G>=55 && G<=125 && B>=55 && B<=130 &&
               Math.Abs(R-B)<=18 && Math.Abs(R-G)<=14;
    }

    // Locate the neutral-gray table header ("種類 / 名称 / ガチャ名 / ガチャ日時") and confirm the active "履歴" tab.
    internal static StellaOcr.HeaderInfo LocateHeader(Bitmap bmp){
        var info=new StellaOcr.HeaderInfo();
        int w=bmp.Width,h=bmp.Height;
        if(w<320 || h<200)return info;
        var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride;
            var px=new byte[stride*h];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            int yStart=h*22/100,yEnd=h*58/100;
            int xStart=w/8,xEnd=w-w/16;
            var counts=new int[h];
            for(int y=yStart;y<yEnd;y++){
                int off=y*stride,cnt=0;
                for(int x=xStart;x<xEnd;x++){
                    if(IsHeaderGray(px[off+x*4+2],px[off+x*4+1],px[off+x*4]))cnt++;
                }
                counts[y]=cnt;
            }
            int bestTop=-1,bestBot=-1,curTop=-1;
            int minRowPx=(int)(w*0.38);
            for(int y=yStart;y<yEnd;y++){
                if(counts[y]>=minRowPx){
                    if(curTop<0)curTop=y;
                    if(bestTop<0 || (y-curTop)>(bestBot-bestTop)){bestTop=curTop;bestBot=y;}
                }else curTop=-1;
            }
            if(bestTop<0)return info;
            int bh=bestBot-bestTop+1;
            if(bh<8)return info;

            var colHit=new bool[w];
            int minColHits=Math.Max(2,bh/3);
            for(int x=xStart;x<xEnd;x++){
                int hits=0;
                for(int y=bestTop;y<=bestBot;y++){
                    int off=y*stride+x*4;
                    if(IsHeaderGray(px[off+2],px[off+1],px[off]))hits++;
                }
                colHit[x]=hits>=minColHits;
            }
            int maxGap=Math.Max(6,(int)(w*0.02));
            int runL=-1,runR=-1,bestL=-1,bestR=-1,gap=0;
            for(int x=xStart;x<xEnd;x++){
                if(colHit[x]){
                    if(runL<0)runL=x;
                    runR=x;gap=0;
                    if(bestL<0 || (runR-runL)>(bestR-bestL)){bestL=runL;bestR=runR;}
                }else{
                    gap++;
                    if(gap>maxGap)runL=-1;
                }
            }
            int bw=bestR-bestL+1;
            if(bestL<0 || bw<w*0.42)return info;

            int totalGray=0,leftGray=0,leftTotal=0;
            int leftLimit=bestL+bw/4;
            for(int y=bestTop;y<=bestBot;y++){
                int off=y*stride;
                for(int x=bestL;x<=bestR;x++){
                    bool g=IsHeaderGray(px[off+x*4+2],px[off+x*4+1],px[off+x*4]);
                    if(g)totalGray++;
                    if(x<leftLimit){leftTotal++;if(g)leftGray++;}
                }
            }
            info.Rect=new Rectangle(bestL,bestTop,bw,bh);
            info.Coverage=(double)totalGray/(bw*bh);
            info.LeftCoverage=leftTotal>0?(double)leftGray/leftTotal:0;

            // Verify top segmented pill above header: left ("詳細") bright, right ("履歴") dark charcoal.
            int ty1=Math.Max(0,bestTop-(int)(bw*0.16));
            int ty2=Math.Max(0,bestTop-(int)(bw*0.085));
            int lx1=Math.Max(0,bestL+(int)(bw*0.18)),lx2=Math.Min(w,bestL+(int)(bw*0.42));
            int rx1=Math.Max(0,bestL+(int)(bw*0.46)),rx2=Math.Min(w,bestL+(int)(bw*0.72));
            long lBright=0,lTotal=0,rDark=0,rTotal=0;
            for(int y=ty1;y<ty2;y++){
                int off=y*stride;
                for(int x=lx1;x<lx2;x++){
                    lTotal++;
                    if(px[off+x*4+2]>185 && px[off+x*4+1]>185 && px[off+x*4]>185)lBright++;
                }
                for(int x=rx1;x<rx2;x++){
                    rTotal++;
                    byte B=px[off+x*4],G=px[off+x*4+1],R=px[off+x*4+2];
                    if(R<95 && G<95 && B<105)rDark++;
                }
            }
            info.HasTitleBar=lTotal>0 && rTotal>0 && (double)lBright/lTotal>=0.45 && (double)rDark/rTotal>=0.45;
            return info;
        }finally{bmp.UnlockBits(data);}
    }

    public static ulong ComputeTableHash(Bitmap bmp,out bool hasValidHeader){
        hasValidHeader=false;
        var hdr=LocateHeader(bmp);
        if(hdr.Rect.IsEmpty || !hdr.HasTitleBar || hdr.Coverage<0.55 || hdr.LeftCoverage<0.55)return 0;
        hasValidHeader=true;
        var r=hdr.Rect;
        double W=r.Width;
        int x1=Math.Max(0,r.X-(int)(W*0.21));
        int x2=Math.Min(bmp.Width,r.Right);
        int y1=Math.Max(0,r.Y-(int)(W*0.04));
        int y2=Math.Min(bmp.Height,r.Bottom+(int)(W*0.32));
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
                    int lum=(px[off+x*4]+px[off+x*4+1]*2+px[off+x*4+2])>>5;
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
    }

    static RowVisual[] MeasureRows(Bitmap bmp,Rectangle hdr){
        var rows=new RowVisual[5];
        int w=bmp.Width,h=bmp.Height;
        double W=hdr.Width;
        double pitch=W*0.04724;
        var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride;
            var px=new byte[stride*h];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            int nx1=Math.Max(0,hdr.X+(int)(W*0.130));
            int nx2=Math.Min(w,hdr.X+(int)(W*0.450));
            int gx1=Math.Max(0,hdr.X+(int)(W*0.935));
            int gx2=Math.Min(w,hdr.X+(int)(W*0.985));
            for(int i=0;i<5;i++){
                int ry1=Math.Max(0,hdr.Bottom+(int)Math.Round(i*pitch)+2);
                int ry2=Math.Min(h,hdr.Bottom+(int)Math.Round((i+1)*pitch)-2);
                if(ry2<=ry1+4)continue;
                int bgOff=((ry1+ry2)/2)*stride+Math.Min(w-1,hdr.X+(int)(W*0.135))*4;
                byte bgB=px[bgOff],bgG=px[bgOff+1],bgR=px[bgOff+2];
                int inkPx=0;
                long sumR=0,sumB=0,bgCnt=0;
                for(int y=ry1;y<ry2;y++){
                    int off=y*stride;
                    for(int x=nx1;x<nx2;x++){
                        byte B=px[off+x*4],G=px[off+x*4+1],R=px[off+x*4+2];
                        int diff=Math.Abs(R-bgR)+Math.Abs(G-bgG)+Math.Abs(B-bgB);
                        if(diff>65)inkPx++;
                    }
                    for(int x=gx1;x<gx2;x++){
                        byte B=px[off+x*4],R=px[off+x*4+2];
                        sumB+=B;sumR+=R;bgCnt++;
                    }
                }
                int minInkPx=Math.Max(10,(int)(W*0.018));
                if(inkPx<minInkPx)continue;
                int stars=3;
                if(bgCnt>0){
                    long avgR=sumR/bgCnt,avgB=sumB/bgCnt;
                    if(avgR>210 && (avgR-avgB)>=18)stars=5;
                    else if(avgB>205 && (avgB-avgR)>=6)stars=4;
                }
                rows[i]=new RowVisual{HasRow=true,Stars=stars};
            }
        }finally{bmp.UnlockBits(data);}
        return rows;
    }

    internal static Rectangle FindActiveSidebarPill(Bitmap bmp,Rectangle hdr){
        int w=bmp.Width,h=bmp.Height;
        double W=hdr.Width;
        int sx1=Math.Max(0,hdr.X-(int)(W*0.215));
        int sx2=Math.Max(0,hdr.X-(int)(W*0.035));
        int sw=sx2-sx1;
        if(sw<=10)return Rectangle.Empty;
        int yStart=Math.Max(0,hdr.Y-(int)(W*0.08));
        int yEnd=Math.Min(h,hdr.Bottom+(int)(W*0.32));
        int minCont=Math.Max(8,(int)(sw*0.15));
        int minPeak=Math.Max(15,(int)(sw*0.42));
        int minHeight=Math.Max(10,(int)(W*0.022));
        int bestTop=-1,bestBot=-1,bestScore=0;
        int curTop=-1,curPeak=0,curSum=0;
        var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride;
            var px=new byte[stride*h];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            for(int y=yStart;y<yEnd;y++){
                int off=y*stride,dk=0;
                for(int x=sx1;x<sx2;x++){
                    byte B=px[off+x*4],G=px[off+x*4+1],R=px[off+x*4+2];
                    if(R<105 && G<105 && B<115)dk++;
                }
                if(dk>=minCont){
                    if(curTop<0){curTop=y;curPeak=0;curSum=0;}
                    if(dk>curPeak)curPeak=dk;
                    curSum+=dk;
                    int hRun=y-curTop+1;
                    if(curPeak>=minPeak && hRun>=minHeight && curSum>bestScore){
                        bestScore=curSum;bestTop=curTop;bestBot=y;
                    }
                }else curTop=-1;
            }
        }finally{bmp.UnlockBits(data);}
        if(bestTop<0)return Rectangle.Empty;
        // Trim right dot edge slightly away from the bullet marker while keeping full pool text.
        return Rectangle.FromLTRB(Math.Max(0,sx1-4),Math.Max(0,bestTop-3),Math.Min(w,sx2),Math.Min(h,bestBot+4));
    }

    // Invert white text on dark charcoal sidebar pill into sharp dark-on-white bitmap for Windows OCR.
    static Bitmap InvertLightOnDark(Bitmap src,Rectangle crop,int scale){
        crop.Intersect(new Rectangle(0,0,src.Width,src.Height));
        if(crop.Width<4 || crop.Height<4)return null;
        int pad=Math.Max(8,scale*5);
        using(var clean=new Bitmap(crop.Width,crop.Height,PixelFormat.Format32bppPArgb)){
            var sdata=src.LockBits(crop,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            var ddata=clean.LockBits(new Rectangle(0,0,crop.Width,crop.Height),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
            try{
                int sStride=sdata.Stride,dStride=ddata.Stride,w=crop.Width,h=crop.Height;
                var spx=new byte[sStride*h];
                var dpx=new byte[dStride*h];
                Marshal.Copy(sdata.Scan0,spx,0,spx.Length);
                for(int y=0;y<h;y++){
                    int so=y*sStride,doff=y*dStride;
                    for(int x=0;x<w;x++){
                        int lum=spx[so+x*4]+spx[so+x*4+1]+spx[so+x*4+2];
                        int v=lum>400?Math.Max(0,255-(lum-400)):255;
                        dpx[doff+x*4]=(byte)v;
                        dpx[doff+x*4+1]=(byte)v;
                        dpx[doff+x*4+2]=(byte)v;
                        dpx[doff+x*4+3]=255;
                    }
                }
                Marshal.Copy(dpx,0,ddata.Scan0,dpx.Length);
            }finally{
                src.UnlockBits(sdata);
                clean.UnlockBits(ddata);
            }
            int sw=clean.Width*scale,sh=clean.Height*scale;
            var dst=new Bitmap(sw+pad*2,sh+pad*2,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(dst)){
                g.Clear(Color.White);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(clean,new Rectangle(pad,pad,sw,sh),new Rectangle(0,0,clean.Width,clean.Height),GraphicsUnit.Pixel);
            }
            return dst;
        }
    }

    internal static string ParseTime(string raw){
        if(String.IsNullOrEmpty(raw))return null;
        string s=raw.Normalize(System.Text.NormalizationForm.FormKC)
            .Replace('O','0').Replace('o','0').Replace('I','1').Replace('l','1').Replace('|','1');
        var m=Regex.Match(s,@"(20\d{2})\D{0,2}(\d{2})\D{0,2}(\d{2})\D{0,2}(\d{2})\D{0,2}(\d{2})");
        if(!m.Success)return null;
        int yr,mo,dy,hr,mi;
        if(!Int32.TryParse(m.Groups[1].Value,out yr) || !Int32.TryParse(m.Groups[2].Value,out mo) ||
           !Int32.TryParse(m.Groups[3].Value,out dy) || !Int32.TryParse(m.Groups[4].Value,out hr) ||
           !Int32.TryParse(m.Groups[5].Value,out mi))return null;
        if(mo<1 || mo>12 || dy<1 || dy>31 || hr<0 || hr>23 || mi<0 || mi>59)return null;
        return String.Format("{0:0000}-{1:00}-{2:00} {3:00}:{4:00}",yr,mo,dy,hr,mi);
    }

    internal static string ParseNameAndStars(string raw,out int starsFromText){
        starsFromText=0;
        string clean=StellaCatalog.Compact(raw);
        if(String.IsNullOrEmpty(clean))return "";
        var m=Regex.Match(clean,@"^(.*?)[\(（]\s*[★☆\*×x]?\s*([345])\s*[\)）]?$");
        if(!m.Success)m=Regex.Match(clean,@"^(.*?)[★☆]\s*([345])\s*[\)）]?$");
        if(m.Success && !String.IsNullOrWhiteSpace(m.Groups[1].Value)){
            Int32.TryParse(m.Groups[2].Value,out starsFromText);
            return m.Groups[1].Value.Trim();
        }
        return clean;
    }

    static string ParseTypeHint(string raw){
        if(String.IsNullOrEmpty(raw))return "";
        if(raw.IndexOf('キ')>=0 || raw.IndexOf('ャ')>=0 || raw.IndexOf('ヤ')>=0 || raw.IndexOf('ラ')>=0)return "character";
        if(raw.IndexOf('ア')>=0 || raw.IndexOf('ニ')>=0 || raw.IndexOf('マ')>=0)return "anima";
        return "";
    }

    // Build high-contrast grayscale page crop and drop faint decorative runes sitting below the blank gap row.
    static Bitmap BuildCleanPageCrop(Bitmap src,Rectangle crop,int scale,double stretchX,bool normalize=true){
        crop.Intersect(new Rectangle(0,0,src.Width,src.Height));
        if(crop.Width<4 || crop.Height<4)return null;
        int w=crop.Width,h=crop.Height;
        int trimH=h;
        using(var clean=new Bitmap(w,h,PixelFormat.Format32bppPArgb)){
            var sdata=src.LockBits(crop,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            var ddata=clean.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
            try{
                int sStride=sdata.Stride,dStride=ddata.Stride;
                var spx=new byte[sStride*h];
                var dpx=new byte[dStride*h];
                Marshal.Copy(sdata.Scan0,spx,0,spx.Length);
                var rowDark=new int[h];
                for(int y=0;y<h;y++){
                    int so=y*sStride,doff=y*dStride,dk=0;
                    for(int x=0;x<w;x++){
                        byte B=spx[so+x*4],G=spx[so+x*4+1],R=spx[so+x*4+2];
                        int lum=R+G+B;
                        if(lum<430)dk++;
                        byte bOut=B,gOut=G,rOut=R;
                        if(normalize){
                            // Drop light-gray rune noise & brighten background cleanly to pure white.
                            int v=lum>=480?255:Math.Max(0,Math.Min(255,(lum-180)*255/300));
                            bOut=gOut=rOut=(byte)v;
                        }
                        dpx[doff+x*4]=bOut;dpx[doff+x*4+1]=gOut;dpx[doff+x*4+2]=rOut;dpx[doff+x*4+3]=255;
                    }
                    rowDark[y]=dk;
                }
                // Detect main number band and cut below the clean blank gap before runes.
                int firstInk=-1;
                for(int y=0;y<h;y++)if(rowDark[y]>=2){firstInk=y;break;}
                if(firstInk>=0){
                    int minGapScan=firstInk+Math.Max(4,h/4);
                    for(int y=minGapScan;y<h;y++){
                        if(rowDark[y]==0){trimH=y;break;}
                    }
                }
                Marshal.Copy(dpx,0,ddata.Scan0,dpx.Length);
            }finally{
                src.UnlockBits(sdata);
                clean.UnlockBits(ddata);
            }
            trimH=Math.Max(4,trimH);
            int pad=Math.Max(8,scale*5);
            int sw=Math.Max(2,(int)Math.Round(w*scale*stretchX)),sh=Math.Max(2,trimH*scale);
            var dst=new Bitmap(sw+pad*2,sh+pad*2,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(dst)){
                g.Clear(Color.White);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(clean,new Rectangle(pad,pad,sw,sh),new Rectangle(0,0,w,trimH),GraphicsUnit.Pixel);
            }
            return dst;
        }
    }

    static async Task<string> ReadCleanPage(OcrEngine engine,Bitmap src,Rectangle crop,int scale,double stretchX,bool normalize=true){
        using(var bmp=BuildCleanPageCrop(src,crop,scale,stretchX,normalize)){
            return await StellaOcr.ReadTextFromBitmap(engine,bmp).ConfigureAwait(false);
        }
    }

    static Rectangle TrimRuneBand(Bitmap src,Rectangle pr,double W){
        int w=pr.Width,h=pr.Height;
        if(w<8 || h<6)return pr;
        var rowDark=new int[h];
        var data=src.LockBits(pr,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride;
            var px=new byte[stride*h];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            for(int y=0;y<h;y++){
                int off=y*stride,dk=0;
                for(int x=0;x<w;x++){
                    if(px[off+x*4]+px[off+x*4+1]+px[off+x*4+2]<420)dk++;
                }
                rowDark[y]=dk;
            }
        }finally{src.UnlockBits(data);}
        int firstInk=-1;
        for(int y=0;y<h;y++)if(rowDark[y]>=2){firstInk=y;break;}
        if(firstInk<0)return pr;
        int minGapScan=firstInk+Math.Max(5,(int)Math.Round(W*0.015));
        int trimH=h;
        for(int y=minGapScan;y<h;y++){
            if(rowDark[y]==0){trimH=y;break;}
        }
        int yTop=Math.Max(0,firstInk-2);
        int newH=Math.Max(6,trimH-yTop);
        return new Rectangle(pr.X,pr.Y+yTop,w,Math.Min(h-yTop,newH));
    }

    static Tuple<Rectangle,Rectangle> SplitPageLeftRight(Bitmap src,Rectangle pr,double W,int lumMax=325){
        int w=pr.Width,h=pr.Height;
        if(w<8 || h<6)return null;
        var colCnt=new int[w];
        var minY=new int[w];
        var maxY=new int[w];
        for(int x=0;x<w;x++){minY[x]=h;maxY[x]=-1;}
        var data=src.LockBits(pr,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride;
            var px=new byte[stride*h];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            for(int y=0;y<h;y++){
                int off=y*stride;
                for(int x=0;x<w;x++){
                    int lum=px[off+x*4]+px[off+x*4+1]+px[off+x*4+2];
                    if(lum<lumMax){
                        colCnt[x]++;
                        if(y<minY[x])minY[x]=y;
                        if(y>maxY[x])maxY[x]=y;
                    }
                }
            }
        }finally{src.UnlockBits(data);}
        var groups=new List<Tuple<int,int>>();
        int gs=-1,ge=-1,gapMin=Math.Max(2,(int)Math.Round(W*0.0025));
        for(int x=0;x<w;x++){
            if(colCnt[x]>=2){if(gs<0)gs=x;ge=x;}
            else if(gs>=0 && (x-ge)>=gapMin){groups.Add(Tuple.Create(gs,ge));gs=-1;}
        }
        if(gs>=0)groups.Add(Tuple.Create(gs,ge));
        if(groups.Count<2)return null;
        int splitIdx=0,bestGap=-1;
        for(int i=0;i<groups.Count-1;i++){
            int gap=groups[i+1].Item1-groups[i].Item2;
            if(gap>bestGap){bestGap=gap;splitIdx=i;}
        }
        Func<int,int,Rectangle> boxOf=(a,b)=>{
            int y1=h,y2=-1;
            for(int x=a;x<=b;x++){if(colCnt[x]>=2){if(minY[x]<y1)y1=minY[x];if(maxY[x]>y2)y2=maxY[x];}}
            if(y2<y1)return Rectangle.Empty;
            int xL=Math.Max(0,a-1),xR=Math.Min(w-1,b+1);
            int yT=Math.Max(0,y1-1),yB=Math.Min(h-1,y2+1);
            return new Rectangle(pr.X+xL,pr.Y+yT,xR-xL+1,yB-yT+1);
        };
        var left=boxOf(groups[0].Item1,groups[splitIdx].Item2);
        var right=boxOf(groups[splitIdx+1].Item1,groups[groups.Count-1].Item2);
        return left.IsEmpty || right.IsEmpty?null:Tuple.Create(left,right);
    }

    static Bitmap BuildLeveledPair(int lwSrc,int lhSrc,int rwSrc,int rhSrc,int targetH,double sx,Action<Graphics,Rectangle> drawLeft,Action<Graphics,Rectangle> drawRight){
        int pad=16;
        int lw=Math.Max(4,(int)Math.Round(lwSrc*(targetH/(double)lhSrc)*sx));
        int rw=Math.Max(4,(int)Math.Round(rwSrc*(targetH/(double)rhSrc)*sx));
        using(var f=new Font("Segoe UI",targetH*1.12f,FontStyle.Regular,GraphicsUnit.Pixel)){
            int prefixW,slashW;
            using(var tmp=new Bitmap(1,1))
            using(var tg=Graphics.FromImage(tmp)){
                prefixW=(int)Math.Ceiling(tg.MeasureString("Page",f).Width)+16;
                slashW=(int)Math.Ceiling(tg.MeasureString("/",f).Width)+20;
            }
            var dst=new Bitmap(pad*2+prefixW+lw+slashW+rw+16,targetH+pad*2,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(dst)){
                g.Clear(Color.White);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawString("Page",f,Brushes.Black,pad,pad-2);
                drawLeft(g,new Rectangle(pad+prefixW,pad,lw,targetH));
                g.DrawString("/",f,Brushes.Black,pad+prefixW+lw+10,pad-2);
                drawRight(g,new Rectangle(pad+prefixW+lw+slashW,pad,rw,targetH));
            }
            return dst;
        }
    }

    static Bitmap BuildLeveledPagePair(Bitmap src,Rectangle left,Rectangle right,int targetH,double sx,int whiteCut=420){
        return BuildLeveledPair(left.Width,left.Height,right.Width,right.Height,targetH,sx,
            (g,to)=>DrawContrastCell(src,left,g,to,whiteCut),
            (g,to)=>DrawContrastCell(src,right,g,to,whiteCut));
    }

    static void DrawContrastCell(Bitmap src,Rectangle from,Graphics g,Rectangle to,int whiteCut){
        using(var clean=new Bitmap(from.Width,from.Height,PixelFormat.Format32bppPArgb)){
            var sdata=src.LockBits(from,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            var ddata=clean.LockBits(new Rectangle(0,0,from.Width,from.Height),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
            try{
                int sStride=sdata.Stride,dStride=ddata.Stride;
                var spx=new byte[sStride*from.Height];
                var dpx=new byte[dStride*from.Height];
                Marshal.Copy(sdata.Scan0,spx,0,spx.Length);
                int denom=Math.Max(1,whiteCut-120);
                for(int y=0;y<from.Height;y++){
                    int so=y*sStride,doff=y*dStride;
                    for(int x=0;x<from.Width;x++){
                        int lum=spx[so+x*4]+spx[so+x*4+1]+spx[so+x*4+2];
                        int v=lum>=whiteCut?255:Math.Max(0,Math.Min(255,(lum-120)*255/denom));
                        dpx[doff+x*4]=(byte)v;dpx[doff+x*4+1]=(byte)v;dpx[doff+x*4+2]=(byte)v;dpx[doff+x*4+3]=255;
                    }
                }
                Marshal.Copy(dpx,0,ddata.Scan0,dpx.Length);
            }finally{
                src.UnlockBits(sdata);
                clean.UnlockBits(ddata);
            }
            g.DrawImage(clean,to,new Rectangle(0,0,clean.Width,clean.Height),GraphicsUnit.Pixel);
        }
    }

    sealed class PageComp {
        public int MinX,MaxX,MinY,MaxY,Count;
        public List<int> Pixels=new List<int>();
        public int W { get { return MaxX-MinX+1; } }
        public int H { get { return MaxY-MinY+1; } }
        public double Cx { get { return (MinX+MaxX)*0.5; } }
    }

    sealed class PageSplit : IDisposable {
        public Bitmap LeftBmp,RightBmp;
        public int LeftDigits,RightDigits;
        public bool NarrowLeft,WideLeft,WideRight;
        public void Dispose(){
            if(LeftBmp!=null)LeftBmp.Dispose();
            if(RightBmp!=null)RightBmp.Dispose();
        }
    }

    static bool IsSlashComp(PageComp c,int w,int bandH){
        if(c.W<3 || c.H<Math.Max(5,(int)(bandH*0.22)))return false;
        double ar=c.W/(double)c.H;
        if(ar<0.28 || ar>1.35)return false;
        double fill=c.Count/(double)(c.W*c.H);
        if(fill>0.42)return false;
        double sumD=0,topSumX=0,botSumX=0;
        int topN=0,botN=0,tl=0,tr=0,bl=0,br=0;
        double midX=(c.MinX+c.MaxX)*0.5,midY=(c.MinY+c.MaxY)*0.5;
        int topCut=c.MinY+Math.Max(1,c.H/4);
        int botCut=c.MaxY-Math.Max(1,c.H/4);
        var rowMinX=new Dictionary<int,int>();
        var rowMaxX=new Dictionary<int,int>();
        foreach(int p in c.Pixels){
            int px=p%w,py=p/w;
            double nx=c.W>1?(px-c.MinX)/(double)(c.W-1):0.5;
            double ny=c.H>1?(py-c.MinY)/(double)(c.H-1):0.5;
            sumD+=Math.Abs(nx+ny-1.0);
            if(py<=midY){if(px<=midX)tl++;else tr++;}
            else{if(px<=midX)bl++;else br++;}
            if(py<=topCut){topSumX+=px;topN++;}
            if(py>=botCut){botSumX+=px;botN++;}
            int mn;if(!rowMinX.TryGetValue(py,out mn) || px<mn)rowMinX[py]=px;
            int mx;if(!rowMaxX.TryGetValue(py,out mx) || px>mx)rowMaxX[py]=px;
        }
        if(topN==0 || botN==0)return false;
        if((sumD/c.Count)>=0.16)return false;
        if((tr+bl)<2.2*Math.Max(1,tl+br))return false;
        if((topSumX/topN)<=(botSumX/botN)+c.W*0.45)return false;
        // Reject digits like '2' or '7' that have a wide horizontal bar across rows.
        int maxBar=Math.Max(3,(int)Math.Ceiling(c.W*0.48));
        int wideRows=0;
        foreach(var kv in rowMinX){
            if((rowMaxX[kv.Key]-kv.Value+1)>maxBar)wideRows++;
        }
        return wideRows<=Math.Max(1,c.H/8);
    }

    static int CountOverlapDigits(List<PageComp> list){
        var segs=list.OrderBy(c=>c.MinX).ToList();
        int cnt=0,curR=-999;
        foreach(var c in segs){
            if(cnt==0 || c.MinX>curR){cnt++;curR=c.MaxX;}
            else if(c.MaxX>curR)curR=c.MaxX;
        }
        return cnt;
    }

    static Bitmap RenderPageSide(int[] lumMap,int w,int h,bool[] slashMask,List<PageComp> keep,List<PageComp> other,int whiteCut){
        var forbid=new bool[w*h];
        Array.Copy(slashMask,forbid,w*h);
        foreach(var oc in other)foreach(int p in oc.Pixels)forbid[p]=true;
        foreach(var kc in keep)foreach(int p in kc.Pixels)forbid[p]=false;
        int x1=Math.Max(0,keep.Min(c=>c.MinX)-1);
        int x2=Math.Min(w-1,keep.Max(c=>c.MaxX)+1);
        int y1=Math.Max(0,keep.Min(c=>c.MinY)-1);
        int y2=Math.Min(h-1,keep.Max(c=>c.MaxY)+1);
        int bw=x2-x1+1,bh=y2-y1+1;
        var bmp=new Bitmap(bw,bh,PixelFormat.Format32bppPArgb);
        var bd=bmp.LockBits(new Rectangle(0,0,bw,bh),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
        try{
            int dStride=bd.Stride;
            var dpx=new byte[dStride*bh];
            int denom=Math.Max(1,whiteCut-120);
            for(int y=0;y<bh;y++){
                int doff=y*dStride;
                for(int x=0;x<bw;x++){
                    int idx=(y1+y)*w+(x1+x);
                    int v=forbid[idx]?255:(lumMap[idx]>=whiteCut?255:Math.Max(0,Math.Min(255,(lumMap[idx]-120)*255/denom)));
                    dpx[doff+x*4]=(byte)v;dpx[doff+x*4+1]=(byte)v;dpx[doff+x*4+2]=(byte)v;dpx[doff+x*4+3]=255;
                }
            }
            Marshal.Copy(dpx,0,bd.Scan0,dpx.Length);
        }finally{bmp.UnlockBits(bd);}
        return bmp;
    }

    static PageSplit ExtractPageSides(Bitmap src,Rectangle pr,int lumMax,int whiteCut){
        int w=pr.Width,h=pr.Height;
        if(w<8 || h<6)return null;
        var lumMap=new int[w*h];
        var data=src.LockBits(pr,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            int stride=data.Stride;
            var px=new byte[stride*h];
            Marshal.Copy(data.Scan0,px,0,px.Length);
            for(int y=0;y<h;y++){
                int off=y*stride;
                for(int x=0;x<w;x++)lumMap[y*w+x]=px[off+x*4]+px[off+x*4+1]+px[off+x*4+2];
            }
        }finally{src.UnlockBits(data);}

        var vis=new bool[w*h];
        var comps=new List<PageComp>();
        var q=new Queue<int>();
        for(int y=0;y<h;y++){
            for(int x=0;x<w;x++){
                int idx=y*w+x;
                if(vis[idx] || lumMap[idx]>=lumMax)continue;
                var c=new PageComp{MinX=x,MaxX=x,MinY=y,MaxY=y};
                vis[idx]=true;
                q.Enqueue(idx);
                while(q.Count>0){
                    int cur=q.Dequeue();
                    int cx=cur%w,cy=cur/w;
                    c.Count++;
                    c.Pixels.Add(cur);
                    if(cx<c.MinX)c.MinX=cx;
                    if(cx>c.MaxX)c.MaxX=cx;
                    if(cy<c.MinY)c.MinY=cy;
                    if(cy>c.MaxY)c.MaxY=cy;
                    for(int dy=-1;dy<=1;dy++){
                        int ny=cy+dy;if(ny<0 || ny>=h)continue;
                        for(int dx=-1;dx<=1;dx++){
                            int nx=cx+dx;if(nx<0 || nx>=w)continue;
                            int nidx=ny*w+nx;
                            if(!vis[nidx] && lumMap[nidx]<lumMax){vis[nidx]=true;q.Enqueue(nidx);}
                        }
                    }
                }
                if(c.Count>=2 && (c.H>=Math.Max(3,h/5) || c.W>=Math.Max(3,h/5)))comps.Add(c);
            }
        }
        if(comps.Count<2)return null;
        comps.Sort((a,b)=>a.Cx.CompareTo(b.Cx));

        int bandH=comps.Max(c=>c.H);
        var slashes=new HashSet<PageComp>();
        for(int i=1;i<comps.Count-1;i++){
            if(IsSlashComp(comps[i],w,bandH))slashes.Add(comps[i]);
        }
        var nonSlash=comps.Where(c=>!slashes.Contains(c)).ToList();
        if(nonSlash.Count<2)return null;

        var leftComps=new List<PageComp>();
        var rightComps=new List<PageComp>();
        if(slashes.Count>0){
            double slashCx=slashes.Average(s=>s.Cx);
            foreach(var c in nonSlash){
                if(c.Cx<slashCx)leftComps.Add(c);
                else rightComps.Add(c);
            }
        }
        if(leftComps.Count==0 || rightComps.Count==0){
            leftComps.Clear();rightComps.Clear();
            int majMinH=Math.Max(4,(int)(bandH*0.38));
            int splitIdx=0;
            double bestScore=-1e9;
            for(int i=0;i<nonSlash.Count-1;i++){
                var a=nonSlash[i];var b=nonSlash[i+1];
                double score=b.MinX-a.MaxX;
                int leftMaxH=0,rightMaxH=0,leftMinTop=h,rightMinTop=h;
                for(int k=0;k<=i;k++){
                    if(nonSlash[k].H>leftMaxH)leftMaxH=nonSlash[k].H;
                    if(nonSlash[k].MinY<leftMinTop)leftMinTop=nonSlash[k].MinY;
                }
                for(int k=i+1;k<nonSlash.Count;k++){
                    if(nonSlash[k].H>rightMaxH)rightMaxH=nonSlash[k].H;
                    if(nonSlash[k].MinY<rightMinTop)rightMinTop=nonSlash[k].MinY;
                }
                if(leftMaxH>=rightMaxH*1.25 && rightMinTop>=leftMinTop+Math.Max(2,(int)(bandH*0.14)))score+=100.0;
                if(a.H>=bandH*0.72 && b.H>=bandH*0.72)score-=80.0;
                if(a.H<majMinH || b.H<majMinH)score-=10.0;
                if(score>bestScore){bestScore=score;splitIdx=i;}
            }
            for(int i=0;i<=splitIdx;i++)leftComps.Add(nonSlash[i]);
            for(int i=splitIdx+1;i<nonSlash.Count;i++)rightComps.Add(nonSlash[i]);
        }
        if(leftComps.Count==0 || rightComps.Count==0)return null;

        var slashMask=new bool[w*h];
        foreach(var sl in slashes){
            foreach(int p in sl.Pixels){
                int sx2=p%w,sy2=p/w;
                for(int dy=-1;dy<=1;dy++){
                    int ny=sy2+dy;if(ny<0 || ny>=h)continue;
                    for(int dx=-1;dx<=1;dx++){
                        int nx=sx2+dx;if(nx<0 || nx>=w)continue;
                        slashMask[ny*w+nx]=true;
                    }
                }
            }
        }

        var lBmp=RenderPageSide(lumMap,w,h,slashMask,leftComps,rightComps,whiteCut);
        var rBmp=RenderPageSide(lumMap,w,h,slashMask,rightComps,leftComps,whiteCut);
        int lDigits=CountOverlapDigits(leftComps);
        int rDigits=CountOverlapDigits(rightComps);
        return new PageSplit{
            LeftBmp=lBmp,RightBmp=rBmp,
            LeftDigits=lDigits,RightDigits=rDigits,
            NarrowLeft=lDigits==1 && lBmp.Width<=lBmp.Height*0.58,
            WideLeft=lDigits>=2 || lBmp.Width>=lBmp.Height*0.92,
            WideRight=rDigits>=2 || rBmp.Width>=rBmp.Height*0.96
        };
    }

    static Bitmap BuildLeveledPairFromBitmaps(Bitmap left,Bitmap right,int targetH,double sx){
        return BuildLeveledPair(left.Width,left.Height,right.Width,right.Height,targetH,sx,
            (g,to)=>g.DrawImage(left,to,new Rectangle(0,0,left.Width,left.Height),GraphicsUnit.Pixel),
            (g,to)=>g.DrawImage(right,to,new Rectangle(0,0,right.Width,right.Height),GraphicsUnit.Pixel));
    }

    static string NormalizePageDigits(string s,bool isLeft,bool expectMulti){
        if(String.IsNullOrEmpty(s))return "";
        s=s.Normalize(System.Text.NormalizationForm.FormKC).Replace(" ","");
        s=s.Replace("()","0").Replace("[)","0").Replace("(]","0").Replace("{}","0");
        s=s.Replace('O','0').Replace('o','0').Replace('〇','0').Replace('○','0');
        s=s.Replace('I','1').Replace('l','1').Replace('|','1');
        // A slash fragment above the leading 1 can turn a two-digit total into "i2".
        if(!isLeft && expectMulti && s.Length==2 && s[0]=='i' && Char.IsDigit(s[1]))s="1"+s[1];
        if(s.Length>0 && "]Jー一".IndexOf(s[0])>=0)s="1"+s.Substring(1);
        if(isLeft && expectMulti)s=s.Replace(']','1').Replace('ー','1').Replace('一','1');
        return Regex.Replace(s,@"\D","");
    }

    internal static bool ParseLeveledPair(string raw,bool narrowLeft,bool wideLeft,bool wideRight,out int page,out int total){
        page=total=0;
        if(String.IsNullOrEmpty(raw))return false;
        string s=raw.Normalize(System.Text.NormalizationForm.FormKC);
        int idx=s.IndexOf('/');
        if(idx<0)idx=s.IndexOf('／');
        if(idx<0)return false;
        string l=s.Substring(0,idx).Trim(),r=s.Substring(idx+1).Trim();
        if(l.StartsWith("Page",StringComparison.OrdinalIgnoreCase))l=l.Substring(4);
        string lDigits=NormalizePageDigits(l,true,wideLeft);
        if(lDigits.Length==0 && narrowLeft && l.Trim().Length==1)lDigits="1";
        string rDigits=NormalizePageDigits(r,false,wideRight);
        if((lDigits.Length==1 && wideLeft) || (rDigits.Length==1 && wideRight))return false;
        return Int32.TryParse(lDigits,out page) && Int32.TryParse(rDigits,out total) &&
               page>=1 && total>=page && total<=9999;
    }

    static IEnumerable<PageSplit> PageSplits(Bitmap bmp,Rectangle rect){
        yield return ExtractPageSides(bmp,rect,380,540);
        yield return ExtractPageSides(bmp,rect,330,520);
        yield return ExtractPageSides(bmp,rect,440,560);
        yield return ExtractPageSides(bmp,rect,340,440);
        yield return ExtractPageSides(bmp,rect,290,480);

        // A thin diagonal can touch the last digit (notably 3 or 5). Resample only
        // the page strip to break the pixel bridge before separating the slash again.
        if(rect.Width<8 || rect.Height<8)yield break;
        using(var crop=bmp.Clone(rect,PixelFormat.Format32bppArgb))
        using(var scaled=new Bitmap(crop,(int)Math.Round(rect.Width*0.875),(int)Math.Round(rect.Height*0.875)))
            yield return ExtractPageSides(scaled,new Rectangle(Point.Empty,scaled.Size),330,520);
    }

    static async Task<Tuple<int,int>> ReadPageNumber(OcrEngine jaEngine,OcrEngine digitEngine,Bitmap bmp,Rectangle hdr,int scale,int expectedTotal){
        double W=hdr.Width;
        int tableBot=hdr.Bottom+(int)Math.Round(W*0.236);
        var pageRect=new Rectangle(hdr.X+(int)(W*0.435),tableBot+(int)(W*0.018),(int)(W*0.130),(int)(W*0.056));
        pageRect.Intersect(new Rectangle(0,0,bmp.Width,bmp.Height));
        pageRect=TrimRuneBand(bmp,pageRect,W);
        var primary=digitEngine??jaEngine;
        int pw=digitEngine!=null?2:1;

        var votes=new Dictionary<long,int>();
        Action<bool,int,int,int> addVote=(ok,p,t,weight)=>{
            if(!ok)return;
            long key=((long)p<<20)|(uint)t;
            int bonus=(expectedTotal>0 && t==expectedTotal)?1:0;
            int cur;votes[key]=(votes.TryGetValue(key,out cur)?cur:0)+weight+bonus;
        };

        // 1. Primary pass: connected-component diagonal slash removal + overlap-merged digit counting.
        foreach(var split in PageSplits(bmp,pageRect)){
            using(var si=split){
                if(si==null)continue;
                foreach(var cfg in new[]{
                    Tuple.Create(26,1.15),
                    Tuple.Create(26,1.30),
                    Tuple.Create(24,1.25),
                    Tuple.Create(28,1.0),
                    Tuple.Create(30,1.20)
                }){
                    using(var pair=BuildLeveledPairFromBitmaps(si.LeftBmp,si.RightBmp,cfg.Item1,cfg.Item2)){
                        string rDig=await StellaOcr.ReadTextFromBitmap(primary,pair).ConfigureAwait(false);
                        int lp,lt;
                        addVote(ParseLeveledPair(rDig,si.NarrowLeft,si.WideLeft,si.WideRight,out lp,out lt),lp,lt,pw);
                        if(digitEngine!=null){
                            string rJa=await StellaOcr.ReadTextFromBitmap(jaEngine,pair).ConfigureAwait(false);
                            addVote(ParseLeveledPair(rJa,si.NarrowLeft,si.WideLeft,si.WideRight,out lp,out lt),lp,lt,1);
                        }
                    }
                    if(votes.Count>0 && votes.Values.Max()>=pw+2)break;
                }
            }
            if(votes.Count>0 && votes.Values.Max()>=pw+2)break;
        }
        if(votes.Count>0){
            long bestKey=votes.OrderByDescending(kv=>kv.Value).First().Key;
            return Tuple.Create((int)(bestKey>>20),(int)(bestKey&0xFFFFF));
        }

        // 2. Secondary fallback: column-gap split & baseline leveling.
        foreach(int lumMax in new[]{325,345}){
            var parts=SplitPageLeftRight(bmp,pageRect,W,lumMax);
            if(parts==null)continue;
            bool narrowLeft=parts.Item1.Width<=parts.Item1.Height*0.58;
            bool wideLeft=parts.Item1.Width>=parts.Item1.Height*0.92;
            bool wideRight=parts.Item2.Width>=parts.Item2.Height*0.96;
            foreach(var cfg in new[]{Tuple.Create(26,1.15,540),Tuple.Create(26,1.30,540),Tuple.Create(24,1.25,500)}){
                using(var pair=BuildLeveledPagePair(bmp,parts.Item1,parts.Item2,cfg.Item1,cfg.Item2,cfg.Item3)){
                    string rDig=await StellaOcr.ReadTextFromBitmap(primary,pair).ConfigureAwait(false);
                    int lp,lt;
                    addVote(ParseLeveledPair(rDig,narrowLeft,wideLeft,wideRight,out lp,out lt),lp,lt,pw);
                    if(digitEngine!=null){
                        string rJa=await StellaOcr.ReadTextFromBitmap(jaEngine,pair).ConfigureAwait(false);
                        addVote(ParseLeveledPair(rJa,narrowLeft,wideLeft,wideRight,out lp,out lt),lp,lt,1);
                    }
                }
                if(votes.Count>0 && votes.Values.Max()>=pw+2)break;
            }
            if(votes.Count>0 && votes.Values.Max()>=pw+2)break;
        }
        if(votes.Count>0){
            long bestKey=votes.OrderByDescending(kv=>kv.Value).First().Key;
            return Tuple.Create((int)(bestKey>>20),(int)(bestKey&0xFFFFF));
        }

        // 3. Final fallback: direct clean crop.
        string plain=await ReadCleanPage(primary,bmp,pageRect,scale,1.35,true).ConfigureAwait(false);
        int fp,ft;
        if(StellaOcr.ParsePage(plain,out fp,out ft,expectedTotal))return Tuple.Create(fp,ft);
        return Tuple.Create(0,0);
    }

    // For Azur Promilia colored cells (gold 5* orange ink), paint strong chromatic contrast text cleanly.
    static async Task<string> ReadNameContrast(OcrEngine engine,Bitmap src,Rectangle crop,int scale){
        crop.Intersect(new Rectangle(0,0,src.Width,src.Height));
        if(crop.Width<4 || crop.Height<4)return "";
        var bg=StellaOcr.SampleBackground(src,crop);
        int w=crop.Width,h=crop.Height;
        using(var clean=new Bitmap(w,h,PixelFormat.Format32bppPArgb)){
            var sdata=src.LockBits(crop,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            var ddata=clean.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
            try{
                int sStride=sdata.Stride,dStride=ddata.Stride;
                var spx=new byte[sStride*h];
                var dpx=new byte[dStride*h];
                Marshal.Copy(sdata.Scan0,spx,0,spx.Length);
                for(int y=0;y<h;y++){
                    int so=y*sStride,doff=y*dStride;
                    for(int x=0;x<w;x++){
                        int diff=Math.Abs(spx[so+x*4+2]-bg.R)+Math.Abs(spx[so+x*4+1]-bg.G)+Math.Abs(spx[so+x*4]-bg.B);
                        int v=diff<45?255:Math.Max(0,255-(diff-45)*255/190);
                        dpx[doff+x*4]=(byte)v;dpx[doff+x*4+1]=(byte)v;dpx[doff+x*4+2]=(byte)v;dpx[doff+x*4+3]=255;
                    }
                }
                Marshal.Copy(dpx,0,ddata.Scan0,dpx.Length);
            }finally{
                src.UnlockBits(sdata);
                clean.UnlockBits(ddata);
            }
            int pad=Math.Max(8,scale*5);
            int sw=w*scale,sh=h*scale;
            using(var dst=new Bitmap(sw+pad*2,sh+pad*2,PixelFormat.Format32bppPArgb)){
                using(var g=Graphics.FromImage(dst)){
                    g.Clear(Color.White);
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(clean,new Rectangle(pad,pad,sw,sh),new Rectangle(0,0,w,h),GraphicsUnit.Pixel);
                }
                return await StellaOcr.ReadTextFromBitmap(engine,dst).ConfigureAwait(false);
            }
        }
    }

    public static async Task<StellaPageResult> RecognizeAsync(Bitmap bmp,StellaCatalog catalog,int expectedTotal=0){
        var result=new StellaPageResult();
        var engine=StellaOcr.GetEngine();
        if(engine==null){result.error="no_ocr";return result;}
        var digitEngine=StellaOcr.GetDigitEngine();
        var numEngine=digitEngine??engine;
        var hdr=LocateHeader(bmp);
        if(hdr.Rect.IsEmpty || !hdr.HasTitleBar){result.error="no_table";return result;}
        if(hdr.Coverage<0.55 || hdr.LeftCoverage<0.55){result.error="occluded";return result;}

        var r=hdr.Rect;
        double W=r.Width;
        double pitch=W*0.04724;
        int scale=W>=1100?1:Math.Max(2,Math.Min(4,(int)Math.Ceiling(1600.0/W)));

        StellaStorage sidebarStorage=null;
        var pillRect=FindActiveSidebarPill(bmp,r);
        if(!pillRect.IsEmpty){
            using(var inv=InvertLightOnDark(bmp,pillRect,Math.Min(4,scale+1))){
                string sideRaw=await StellaOcr.ReadTextFromBitmap(engine,inv).ConfigureAwait(false);
                sidebarStorage=catalog.MatchStorage(sideRaw);
            }
            if(sidebarStorage==null){
                using(var inv2=InvertLightOnDark(bmp,pillRect,scale)){
                    string sideRaw2=await StellaOcr.ReadTextFromBitmap(engine,inv2).ConfigureAwait(false);
                    sidebarStorage=catalog.MatchStorage(sideRaw2);
                }
            }
        }

        var pageNum=await ReadPageNumber(engine,digitEngine,bmp,r,scale,expectedTotal).ConfigureAwait(false);
        if(pageNum.Item1>0 && pageNum.Item2>=pageNum.Item1){result.page=pageNum.Item1;result.totalPages=pageNum.Item2;}

        var visuals=MeasureRows(bmp,r);
        int visualCount=0;
        for(int i=0;i<5;i++){if(visuals[i].HasRow)visualCount++;else break;}

        var bannerVotes=new Dictionary<string,int>(StringComparer.Ordinal);
        var rawRows=new List<StellaDraw>();
        for(int i=0;i<visualCount;i++){
            int y=r.Bottom+(int)Math.Round(i*pitch)+2;
            int rh=Math.Max(8,(int)Math.Round(pitch)-4);
            var typeRect=new Rectangle(r.X,(int)y,(int)(W*0.124),rh);
            var nameRect=new Rectangle(r.X+(int)(W*0.125),y,(int)(W*0.330),rh);
            var bannerRect=new Rectangle(r.X+(int)(W*0.456),y,(int)(W*0.273),rh);
            var timeRect=new Rectangle(r.X+(int)(W*0.731),y,(int)(W*0.269),rh);

            string nameRaw=await StellaOcr.ReadText(engine,bmp,nameRect,scale).ConfigureAwait(false);
            string bannerRaw=await StellaOcr.ReadText(engine,bmp,bannerRect,scale).ConfigureAwait(false);
            string timeRaw=await StellaOcr.ReadText(numEngine,bmp,timeRect,scale).ConfigureAwait(false);
            string time=ParseTime(timeRaw);
            if(time==null){
                timeRaw=await StellaOcr.ReadText(numEngine,bmp,timeRect,scale,1.50).ConfigureAwait(false);
                time=ParseTime(timeRaw);
            }
            if(time==null){
                timeRaw=await StellaOcr.ReadText(numEngine,bmp,timeRect,Math.Min(4,scale+1),1.50).ConfigureAwait(false);
                time=ParseTime(timeRaw);
            }
            if(time==null && digitEngine!=null){
                timeRaw=await StellaOcr.ReadText(engine,bmp,timeRect,scale,1.50).ConfigureAwait(false);
                time=ParseTime(timeRaw);
            }
            if(time==null && digitEngine!=null){
                timeRaw=await StellaOcr.ReadText(engine,bmp,timeRect,Math.Min(4,scale+1),1.50).ConfigureAwait(false);
                time=ParseTime(timeRaw);
            }
            if(time==null)continue;

            int textStars;
            string cleanName=ParseNameAndStars(nameRaw,out textStars);
            int effectiveStars=textStars>=3 && textStars<=5?textStars:visuals[i].Stars;
            string typeRaw=await StellaOcr.ReadText(engine,bmp,typeRect,scale).ConfigureAwait(false);
            string typeHint=ParseTypeHint(typeRaw);
            if(String.IsNullOrEmpty(typeHint) && scale<4){
                typeRaw=await StellaOcr.ReadText(engine,bmp,typeRect,scale+1).ConfigureAwait(false);
                typeHint=ParseTypeHint(typeRaw);
            }
            var matched=catalog.MatchItem(cleanName,typeHint,effectiveStars);
            if(matched==null){
                var candidates=new Func<Task<string>>[]{
                    ()=>ReadNameContrast(engine,bmp,nameRect,Math.Min(4,scale+1)),
                    ()=>StellaOcr.ReadStitchedName(engine,bmp,nameRect,bannerRect,scale,true),
                    ()=>StellaOcr.ReadStitchedName(engine,bmp,nameRect,bannerRect,Math.Min(4,scale+1),true),
                    ()=>StellaOcr.ReadText(engine,bmp,StellaOcr.TightInkRect(bmp,nameRect),scale,1.0),
                    ()=>StellaOcr.ReadText(engine,bmp,nameRect,Math.Min(4,scale+1),1.0)
                };
                foreach(var fn in candidates){
                    string retryRaw=await fn().ConfigureAwait(false);
                    if(String.IsNullOrEmpty(retryRaw))continue;
                    int retryStars;
                    string retryClean=ParseNameAndStars(retryRaw,out retryStars);
                    if(String.IsNullOrEmpty(cleanName))cleanName=retryClean;
                    int tryStars=retryStars>=3 && retryStars<=5?retryStars:effectiveStars;
                    var retryMatch=catalog.MatchItem(retryClean,typeHint,tryStars);
                    if(retryMatch!=null){matched=retryMatch;cleanName=retryClean;if(retryStars>=3)textStars=retryStars;break;}
                }
            }
            string finalId=matched!=null?matched.id:"";
            string finalName=matched!=null?matched.jp:cleanName;
            if(String.IsNullOrEmpty(finalName))continue;
            string finalType=matched!=null?matched.type:(String.IsNullOrEmpty(typeHint)?"anima":typeHint);
            int finalStars=matched!=null?matched.stars:(textStars>=3?textStars:visuals[i].Stars);

            // Track banner storage votes to resolve/verify active storage (handles 恒常 vs 恒序 & post-beginner offset).
            string matchedBanner=catalog.MatchBanner(bannerRaw,sidebarStorage!=null?sidebarStorage.id:"");
            if(catalog.FindBanner(matchedBanner)==null && scale<4){
                string retryBanner=await StellaOcr.ReadText(engine,bmp,bannerRect,scale+1,1.25).ConfigureAwait(false);
                string retryMatched=catalog.MatchBanner(retryBanner,sidebarStorage!=null?sidebarStorage.id:"");
                if(catalog.FindBanner(retryMatched)!=null)matchedBanner=retryMatched;
            }
            var bStorage=catalog.MatchStorage(bannerRaw);
            if(bStorage!=null){
                int cur;bannerVotes[bStorage.id]=(bannerVotes.TryGetValue(bStorage.id,out cur)?cur:0)+2;
            }else{
                var foundBanner=catalog.FindBanner(matchedBanner);
                if(foundBanner!=null && !String.IsNullOrEmpty(foundBanner.storage)){
                    int cur;bannerVotes[foundBanner.storage]=(bannerVotes.TryGetValue(foundBanner.storage,out cur)?cur:0)+1;
                }
            }

            rawRows.Add(new StellaDraw{
                id=finalId,
                type=finalType,
                name=finalName,
                banner=matchedBanner,
                time=time,
                stars=finalStars,
                up=false
            });
        }

        // Resolve final storage: cross-check sidebar OCR against ガチャ名 votes.
        StellaStorage finalStorage=sidebarStorage;
        if(bannerVotes.Count>0){
            string bestBannerSid=bannerVotes.OrderByDescending(kv=>kv.Value).First().Key;
            var bannerMatchedStorage=catalog.FindStorage(bestBannerSid);
            if(bannerMatchedStorage!=null){
                // For 始源(8), 恒常(9), 恒序(10), ガチャ名 equals the exact pool name in black-on-white; prefer it over dark pill.
                if(finalStorage==null || bestBannerSid=="8" || bestBannerSid=="9" || bestBannerSid=="10")
                    finalStorage=bannerMatchedStorage;
            }
        }
        if(finalStorage==null){result.error="unknown_pool";return result;}
        result.storage=finalStorage.id;
        result.storageJp=finalStorage.jp;
        foreach(var d in rawRows){
            d.storage=result.storage;
            // Re-match banner inside resolved storage in case initial storage guess differed.
            d.banner=catalog.MatchBanner(d.banner,result.storage);
            result.rows.Add(d);
        }

        if(result.rows.Count==0)result.error="empty_rows";
        else if(result.rows.Count<visualCount ||
                (result.page>0 && result.totalPages>0 && result.page<result.totalPages && result.rows.Count<5))
            result.error="incomplete_rows";
        return result;
    }
 }
}
