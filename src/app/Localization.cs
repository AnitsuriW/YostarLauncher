using System;
using System.Globalization;
using System.Windows.Markup;
using System.Windows.Media;

namespace YostarDesktop {
 internal enum UiLang { Zh, Ja, En }

 internal static class L {
    public const string AppName="Yostar Launcher";
    public static UiLang Current {get;private set;}
    public static bool ExplicitOverride {get;private set;}

    static L(){
        Current=DetectFromName(CultureInfo.CurrentUICulture.Name);
    }

    internal static UiLang DetectFromName(string name){
        if(String.IsNullOrWhiteSpace(name))return UiLang.En;
        string trimmed=name.Trim();
        if(trimmed.StartsWith("zh",StringComparison.OrdinalIgnoreCase))return UiLang.Zh;
        if(trimmed.StartsWith("ja",StringComparison.OrdinalIgnoreCase))return UiLang.Ja;
        return UiLang.En;
    }

    public static void Set(UiLang lang){
        Current=lang;
    }

    static bool TryParseCode(string code,out UiLang lang){
        lang=UiLang.En;
        if(String.IsNullOrWhiteSpace(code))return false;
        string c=code.Trim().ToLowerInvariant();
        if(c=="zh" || c=="zh-cn" || c=="zh-hans" || c=="zh-tw" || c=="zh-hant" || c=="cn"){
            lang=UiLang.Zh;
            return true;
        }
        if(c=="ja" || c=="ja-jp" || c=="jp"){
            lang=UiLang.Ja;
            return true;
        }
        if(c=="en" || c=="en-us" || c=="en-gb"){
            lang=UiLang.En;
            return true;
        }
        return false;
    }

    public static void ApplyArgs(string[] args){
        UiLang parsed;
        string env=Environment.GetEnvironmentVariable("YOSTAR_LANG");
        if(TryParseCode(env,out parsed)){
            Current=parsed;
            ExplicitOverride=true;
        }
        if(args==null)return;
        foreach(string arg in args){
            if(String.IsNullOrEmpty(arg))continue;
            if(arg.StartsWith("--lang=",StringComparison.OrdinalIgnoreCase) &&
               TryParseCode(arg.Substring(7),out parsed)){
                Current=parsed;
                ExplicitOverride=true;
            }
        }
    }

    public static bool IsZh {get{return Current==UiLang.Zh;}}
    public static bool IsJa {get{return Current==UiLang.Ja;}}
    public static bool IsEn {get{return Current==UiLang.En;}}
    public static string Code {get{return Current==UiLang.Zh?"zh":Current==UiLang.Ja?"ja":"en";}}
    public static bool ShowGachaNameControls {get{return Current!=UiLang.Ja;}}
    public static bool ShowGachaAnalysis {get{return Current==UiLang.Zh;}}

    static readonly FontFamily ZhFont=new FontFamily("Microsoft YaHei UI, Yu Gothic UI, Segoe UI");
    static readonly FontFamily JaFont=new FontFamily("Meiryo, Noto Sans JP, Yu Gothic UI, Segoe UI");
    static readonly FontFamily EnFont=new FontFamily("Segoe UI, Meiryo, Noto Sans JP, Yu Gothic UI");
    public static FontFamily UiFont {
        get {
            if(Current==UiLang.Ja)return JaFont;
            if(Current==UiLang.En)return EnFont;
            return ZhFont;
        }
    }
    static readonly XmlLanguage ZhLang=XmlLanguage.GetLanguage("zh-CN");
    static readonly XmlLanguage JaLang=XmlLanguage.GetLanguage("ja-JP");
    static readonly XmlLanguage EnLang=XmlLanguage.GetLanguage("en-US");
    public static XmlLanguage UiLanguage {
        get {
            if(Current==UiLang.Ja)return JaLang;
            if(Current==UiLang.En)return EnLang;
            return ZhLang;
        }
    }

    public static string T(string zh,string ja,string en){
        if(Current==UiLang.Ja)return ja;
        if(Current==UiLang.En)return en;
        return zh;
    }

    public static string F(string zh,string ja,string en,params object[] args){
        return String.Format(CultureInfo.InvariantCulture,T(zh,ja,en),args);
    }

    public static string Ok {get{return T("确定","OK","OK");}}
    public static string Cancel {get{return T("取消","キャンセル","Cancel");}}
    public static string Close {get{return T("关闭","閉じる","Close");}}
    public static string LoginShort {get{return T("登录","ログイン","Log In");}}
    public static string LoginYostarId {get{return T("登录 Yostar ID","Yostar ID にログイン","Sign in to Yostar ID");}}
    public static string AccountGuest {get{return T("登录已失效，请重新验证。","セッションの有効期限が切れました。再度ログインしてください。","Session expired. Please sign in again.");}}
    public static string GachaTitle {get{return T("抽卡记录","ガチャ履歴","Gacha History");}}
    public static string DevicesTitle {get{return T("设备管理","デバイス管理","Device Management");}}
    public static string TransfersTitle {get{return T("引继码管理","引継ぎコード管理","Transfer Code");}}
    public static string ProfileTitle {get{return T("个人中心","マイページ","Profile");}}
    public static string SignOutTitle {get{return T("退出登录","ログアウト","Sign Out");}}
    public static string DeleteBtn {get{return T("删除","削除","Remove");}}
    public static string ReissueBtn {get{return T("重新发行","再発行","Reissue");}}
    public static string Unissued {get{return T("未发行","未発行","Not Issued");}}
    public static string MonitorStart {get{return T("开始监测","監視開始","Start Monitor");}}
    public static string MonitorStop {get{return T("停止监测","監視停止","Stop Monitor");}}
    public static string UpdateTableBtn {get{return T("更新对照表","対応表を更新","Update Table");}}
    public static string UpdateDictBtn {get{return T("更新词典","辞書を更新","Update Dict");}}
    public static string UpdatingBtn {get{return T("更新中…","更新中…","Updating…");}}
    public static string LogoUnavailableMarker {get{return T("不可用","利用できません","unavailable");}}
 }
}
