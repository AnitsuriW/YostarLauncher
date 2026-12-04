using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace YostarDesktop {
 internal static class Artwork {
    [ComImport,Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop {
        void CreateDesktopWindowTarget(IntPtr handle,int topmost,out IntPtr target);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct QueueOptions { public int Size,ThreadType,Apartment; }
    [DllImport("CoreMessaging.dll")]
    static extern int CreateDispatcherQueueController(QueueOptions options,out IntPtr controller);
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr handle,int attribute,ref int value,int size);
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr handle,out Bounds bounds);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr handle,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("gdi32.dll")]
    static extern IntPtr CreateRoundRectRgn(int left,int top,int right,int bottom,int width,int height);
    [DllImport("user32.dll")]
    static extern int SetWindowRgn(IntPtr handle,IntPtr region,bool redraw);
    public static void EnableGlass(Window window) {
        window.SourceInitialized+=(s,e)=>{
            HwndSource background=null;
            IntPtr controller=IntPtr.Zero;
            Windows.UI.Composition.Compositor compositor=null;
            Windows.UI.Composition.Desktop.DesktopWindowTarget desktop=null;
            Action release=()=>{
                if(desktop!=null)desktop.Dispose();
                if(compositor!=null)compositor.Dispose();
                if(background!=null)background.Dispose();
                if(controller!=IntPtr.Zero)Marshal.Release(controller);
            };
            try {
                var owner=new WindowInteropHelper(window).Handle;
                var source=HwndSource.FromHwnd(owner);
                var clear=Color.FromArgb(0,0,0,0);
                source.CompositionTarget.BackgroundColor=clear;
                var options=new QueueOptions{Size=12,ThreadType=2,Apartment=2};
                IntPtr target;
                Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options,out controller));
                background=new HwndSource(new HwndSourceParameters("YostarGlass"){
                    WindowStyle=unchecked((int)0x88000000),ExtendedWindowStyle=0x080000A0,Width=1,Height=1
                });
                var handle=background.Handle;
                int enabled=1;
                Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(handle,17,ref enabled,4));
                compositor=new Windows.UI.Composition.Compositor();
                ((ICompositorDesktopInterop)(object)compositor).CreateDesktopWindowTarget(handle,1,out target);
                try{desktop=(Windows.UI.Composition.Desktop.DesktopWindowTarget)Marshal.GetObjectForIUnknown(target);}
                finally{Marshal.Release(target);}
                var visual=compositor.CreateSpriteVisual();
                visual.RelativeSizeAdjustment=new System.Numerics.Vector2(1,1);
                visual.Brush=compositor.CreateHostBackdropBrush();
                desktop.Root=visual;
                int previousWidth=0,previousHeight=0;
                Action align=()=>{
                    Bounds rect;
                    if(background.IsDisposed || source.IsDisposed || !GetWindowRect(owner,out rect))return;
                    if(source.CompositionTarget.BackgroundColor!=clear)source.CompositionTarget.BackgroundColor=clear;
                    int width=rect.Right-rect.Left,height=rect.Bottom-rect.Top;
                    if(!window.IsVisible || window.WindowState==WindowState.Minimized){
                        SetWindowPos(handle,IntPtr.Zero,0,0,0,0,0x97);
                        return;
                    }
                    if(width!=previousWidth || height!=previousHeight){
                        int diameter=(int)Math.Round(44*source.CompositionTarget.TransformToDevice.M11);
                        SetWindowRgn(handle,CreateRoundRectRgn(0,0,width+1,height+1,diameter,diameter),true);
                        previousWidth=width;previousHeight=height;
                    }
                    SetWindowPos(handle,owner,rect.Left,rect.Top,width,height,0x50);
                };
                HwndSourceHook hook=(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)=>{
                    if(msg==0x47)align();
                    return IntPtr.Zero;
                };
                source.AddHook(hook);
                window.ContentRendered+=(sender,args)=>align();
                window.StateChanged+=(sender,args)=>align();
                window.Activated+=(sender,args)=>align();
                window.Closed+=(sender,args)=>{
                    source.RemoveHook(hook);
                    release();
                };
            } catch(Exception error) {
                release();
                System.Diagnostics.Trace.WriteLine(error);
            }
        };
    }
    public static void PositionButton(Image art,BitmapSource bitmap,Button button) {
        var source=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);
        int width=source.PixelWidth,height=source.PixelHeight;
        var pixels=new byte[width*height*4];
        source.CopyPixels(pixels,width*4,0);
        int left=width,top=height,right=0,bottom=0;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){
            if(pixels[(y*width+x)*4+3]<121)continue;
            left=Math.Min(left,x);right=Math.Max(right,x+1);
            top=Math.Min(top,y);bottom=Math.Max(bottom,y+1);
        }
        if(right<=left || bottom<=top)throw new InvalidDataException("启动按钮图片为空");
        double scale=Math.Min(78.0/(bottom-top),Math.Max(1,244.0/(right-left)));
        art.Width=width*scale;
        art.Height=height*scale;
        Canvas.SetLeft(art,(button.Width-(left+right)*scale)/2);
        Canvas.SetTop(art,(button.Height-(top+bottom)*scale)/2);
    }
    public static void Frost(FrameworkElement wallpaper,Border surface) {
        var brush=new VisualBrush(wallpaper){ViewboxUnits=BrushMappingMode.Absolute,Stretch=Stretch.Fill};
        surface.Background=brush;
        surface.LayoutUpdated+=(s,e)=>{
            if(surface.ActualWidth<=0 || surface.ActualHeight<=0)return;
            var origin=surface.TranslatePoint(new Point(),wallpaper);
            var region=new Rect(origin,surface.RenderSize);
            if(brush.Viewbox!=region)brush.Viewbox=region;
        };
    }
    public static void RoundCorners(FrameworkElement element,double radius) {
        element.SizeChanged+=(s,e)=>{
            element.Clip=new RectangleGeometry(new Rect(e.NewSize),radius,radius);
        };
    }

    static bool HasTitle(Game game,string path) {
        if(Path.GetFileName(path)=="default.png")return game.id!="MajSoul_JP";
        string name=Path.GetFileName(path)=="cover.png" || Path.GetFileName(path)=="cover.jpeg"
            ?game.Seed.@base.launcher_background_img:game.Current.@base.launcher_background_img;
        return Path.GetFileName((name??"").Split('?')[0])==EmbeddedCampaign(game.id);
    }
    static string EmbeddedCampaign(string id) {
        switch(id) {
            case "StellaSora_JP":return "b33cc2301aa15b9944cf8863f7fb9864.jpg";
            case "MajSoul_JP":return "087a892bfbbe6842da5e6f0f44a66ca9.png";
            case "AZUPRO_JP":return "794bc729cf5682f946a4e1b8d5c0e8c8.png";
            default:return null;
        }
    }

    static BitmapSource OnTransparentMatte(BitmapSource title,byte blue,byte green,byte red) {
        var source=new FormatConvertedBitmap(title,PixelFormats.Bgra32,null,0);
        int stride=source.PixelWidth*4;
        var pixels=new byte[stride*source.PixelHeight];
        source.CopyPixels(pixels,stride,0);
        for(int i=0;i<pixels.Length;i+=4) {
            double alpha=Math.Max((pixels[i]-blue)/(255.0-blue),
                         Math.Max((pixels[i+1]-green)/(255.0-green),(pixels[i+2]-red)/(255.0-red)));
            if(alpha<.06)alpha=0;
            pixels[i]=Premultiplied(pixels[i],blue,alpha);
            pixels[i+1]=Premultiplied(pixels[i+1],green,alpha);
            pixels[i+2]=Premultiplied(pixels[i+2],red,alpha);
            pixels[i+3]=(byte)Math.Round(255*alpha);
        }
        var result=BitmapSource.Create(source.PixelWidth,source.PixelHeight,96,96,PixelFormats.Pbgra32,null,pixels,stride);
        result.Freeze();
        return result;
    }
    static byte Premultiplied(byte color,byte matte,double alpha) {
        return (byte)Math.Round(Math.Max(0,Math.Min(255*alpha,color-matte*(1-alpha))));
    }
    public static void Wallpaper(Game game,Image cover,Border logo) {
        string path=game.Cover();
        cover.Source=Store.Image(path);
        logo.Visibility=Visibility.Collapsed;
        logo.Background=null;
        if(HasTitle(game,path))return;
        var original=Store.Image(Path.Combine(game.Assets,"default.png"));
        BitmapSource title;
        double width;
        switch(game.id) {
            case "Arknights_JP":
                title=OnTransparentMatte(new CroppedBitmap(original,new Int32Rect(45,39,179,66)),32,15,7);
                width=170;
                break;
            case "BlueArchive_JP":
                title=OnTransparentMatte(new CroppedBitmap(original,new Int32Rect(12,10,256,100)),76,45,43);
                width=194;
                break;
            case "StellaSora_JP":
                title=new CroppedBitmap(original,new Int32Rect(29,23,214,74));
                width=183;
                break;
            case "MajSoul_JP":
                title=new CroppedBitmap(original,new Int32Rect(1162,1,117,125));
                width=90;
                break;
            case "AZUPRO_JP":
                title=new CroppedBitmap(original,new Int32Rect(37,15,352,116));
                width=204;
                break;
            default:return;
        }
        logo.Width=width;
        logo.Height=width*title.PixelHeight/title.PixelWidth;
        logo.Background=new ImageBrush(title);
        logo.Visibility=Visibility.Visible;
    }
 }
}
