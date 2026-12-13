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
    // The games bake the button colours into their PNGs. Tint only the cool
    // tones in the displayed face, retaining alpha, texture and warm accents.
    public static BitmapSource ButtonFace(BitmapSource bitmap) {
        var source=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);
        int width=source.PixelWidth,height=source.PixelHeight;
        var pixels=new byte[width*height*4];
        source.CopyPixels(pixels,width*4,0);
        for(int i=0;i<pixels.Length;i+=4){
            int blue=pixels[i],green=pixels[i+1],red=pixels[i+2];
            if(blue<=red || pixels[i+3]==0)continue;
            byte tone=(byte)((red+2*green+blue+2)/4);
            pixels[i]=pixels[i+1]=pixels[i+2]=tone;
        }
        var face=BitmapSource.Create(width,height,bitmap.DpiX,bitmap.DpiY,PixelFormats.Bgra32,null,pixels,width*4);
        face.Freeze();
        return face;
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
 }
}
