using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace YostarDesktop {
 internal static class Logos {
    static string Folder {get{return Path.Combine(Store.Profile,"logos");}}
    static string Reference(Game g){return Path.Combine(g.Assets,"logo.png");}
    static string Script(string file){return Path.Combine(Store.Root,"scripts","logos",file);}
    static string Hash(string file){
        using(var hash=SHA256.Create())
        using(var input=File.OpenRead(file))
            return BitConverter.ToString(hash.ComputeHash(input)).Replace("-","");
    }
    static string Quote(string s){return "\""+s+"\"";}
    static string openCvPython;
    static bool openCvInstallFailed;
    static string ResolvePython(){
        if(!String.IsNullOrEmpty(openCvPython) && File.Exists(openCvPython))return openCvPython;
        string found=LauncherSetup.FindOpenCvPython(Store.Root);
        if(!String.IsNullOrEmpty(found)){openCvPython=found;return found;}
        if(!openCvInstallFailed && Store.Config!=null && Store.Config.online){
            try{
                found=LauncherSetup.EnsureOpenCvPythonAsync(Store.Root).GetAwaiter().GetResult();
                if(!String.IsNullOrEmpty(found)){openCvPython=found;return found;}
            }catch(Exception){openCvInstallFailed=true;}
        }
        return null;
    }
    static string Python(string args,int timeout){
        string exe=ResolvePython();
        if(String.IsNullOrEmpty(exe))throw new FileNotFoundException("Python with OpenCV not found");
        var start=new ProcessStartInfo(exe,"-E -B "+args){
            WorkingDirectory=Store.Root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true
        };
        using(var p=Process.Start(start)){
            var output=p.StandardOutput.ReadToEndAsync();
            var errors=p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(timeout)){p.Kill();throw new TimeoutException();}
            if(p.ExitCode!=0)throw new IOException(errors.Result+" "+output.Result);
            return output.Result.Trim();
        }
    }
    static readonly object gate=new object();
    static string Detect(Game g,string path){
        try {
            string reference=Reference(g),script=Script("logo_match.py");
            string folder=Path.Combine(Folder,"matches",g.id);
            string key=Hash(path)+"-"+Hash(reference).Substring(0,16)+"-"+Hash(script).Substring(0,16);
            string file=Path.Combine(folder,key+".txt");
            lock(gate){
                if(File.Exists(file)){
                    string cached=File.ReadAllText(file);
                    if(cached=="present"||cached=="absent"||cached=="uncertain")return cached;
                }
                string result=Python(Quote(script)+" "+Quote(reference)+" "+Quote(path),20000);
                if(result!="present"&&result!="absent"&&result!="uncertain")return "error";
                try{Directory.CreateDirectory(folder);File.WriteAllText(file,result);}catch(IOException){}catch(UnauthorizedAccessException){}
                return result;
            }
        }catch(Exception){return "error";}
    }
    public static int Mode(Game game){
        string mode;
        if(!Store.Config.logoModes.TryGetValue(game.id,out mode))return 0;
        return mode=="always"?1:mode=="original"?2:0;
    }
    static BitmapSource ReadLogo(Game g){
        if(g.id=="AZUPRO_JP")return Store.Image(Reference(g));
        string hd=Path.Combine(Folder,g.id+".png");
        if(File.Exists(hd)){
            try{return Store.Image(hd);}catch(Exception){}
        }
        return Store.Image(Reference(g));
    }
    static double Width(Game g){
        switch(g.id){
            case "Arknights_JP":return 170;
            case "BlueArchive_JP":return 194;
            case "StellaSora_JP":return 183;
            case "MajSoul_JP":return 90;
            default:return 204;
        }
    }
    public static void Apply(Game g,string path,Border logo,ListBox selector){
        // The first call precedes Application.Run, so await cannot rely on a UI context.
        var dispatcher=logo.Dispatcher;
        dispatcher.VerifyAccess();
        object ticket=new object();
        logo.Tag=ticket;
        logo.Visibility=Visibility.Collapsed;
        logo.Background=null;
        int mode=Mode(g);
        selector.ToolTip=null;
        if(mode==2)return;
        if(mode==0){
            Task.Run(()=>{
                string result=Detect(g,path);
                if(dispatcher.HasShutdownStarted)return;
                dispatcher.BeginInvoke(new Action(()=>{
                    if(logo.Tag!=ticket)return;
                    selector.ToolTip=result=="present"?L.T("背景左上角已有游戏 Logo","背景の左上にゲームロゴがあります","Game logo already present in artwork"):
                        result=="absent"?L.T("自动补充游戏 Logo","ゲームロゴを自動で補完します","Automatically overlaying game logo"):
                        result=="uncertain"?L.T("匹配不确定，保留官方背景","判定が不確実なため公式背景をそのまま表示します","Detection uncertain; keeping original artwork"):
                        L.T("识别不可用，保留官方背景。请检查 Python 和 OpenCV。","検出が利用できません。公式背景を表示します（Python / OpenCV を確認してください）。","Detection unavailable; keeping original artwork. Check Python and OpenCV.");
                    if(result=="absent")Show(g,logo,selector);
                }));
            });
            return;
        }
        Show(g,logo,selector);
    }
    static void Show(Game g,Border logo,ListBox selector){
        try {
            var image=ReadLogo(g);
            logo.Width=Width(g);
            logo.Height=logo.Width*image.PixelHeight/image.PixelWidth;
            logo.Background=new ImageBrush(image){Stretch=Stretch.Uniform};
            logo.Visibility=Visibility.Visible;
        }catch(Exception){selector.ToolTip=L.T("无法加载透明 Logo，保留官方背景。","透過ロゴを読み込めないため公式背景を表示します。","Failed to load transparent logo; keeping original artwork.");}
    }
 }
}
