param([Parameter(Mandatory)][string]$Target,[string[]]$Resources=@(),[switch]$TestYostarId)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
& (Join-Path $PSScriptRoot 'webview.ps1')
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$refs = @('System.Windows.Forms.dll','System.Web.Extensions.dll','System.Net.Http.dll','System.Xaml.dll','System.Runtime.Serialization.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll')
$refs += @("$root\Microsoft.Web.WebView2.Core.dll","$root\Microsoft.Web.WebView2.Wpf.dll",'System.Drawing.dll')
$refs += @('System.Numerics.dll','System.Numerics.Vectors.dll','System.Runtime.dll','System.Runtime.WindowsRuntime.dll')
foreach ($name in 'Windows.Foundation','Windows.Globalization','Windows.System','Windows.UI','Windows.Graphics','Windows.Media','Windows.Storage') {
    $refs += Join-Path $env:windir "System32\WinMetadata\$name.winmd"
}
foreach ($dll in 'PresentationCore','PresentationFramework','WindowsBase','UIAutomationTypes','UIAutomationProvider') {
    $refs += Join-Path $framework ('WPF\' + $dll + '.dll')
}
$refArgs = $refs | ForEach-Object { '/reference:' + $_ }
$src=Join-Path $root 'src'
$refArgs += "/resource:$src\account\account-read.js,account-read.js"
$refArgs += "/resource:$root\config\operator-keys.json,operator-keys.json"
$sources = 'app/Localization.cs','app/Fonts.cs','app/Sunset.cs','app/SelfUpdate.cs','app/Start.cs','app/Content.cs','app/Artwork.cs','app/Logos.cs','app/Updates.cs','account/YostarId.cs','account/AccountPanel.cs','gacha/ArkGachaStore.cs','gacha/ArkGachaAnalysis.cs','gacha/ArkGachaAnalysisView.cs','gacha/OcrGachaAnalysis.cs','gacha/OcrGachaAnalysisView.cs','gacha/Gacha.cs','gacha/OperatorUpdate.cs','gacha/StellaCatalog.cs','gacha/StellaOcr.cs','gacha/AzuproOcr.cs','gacha/StellaGachaStore.cs','gacha/StellaGacha.cs' | ForEach-Object { Join-Path $src $_ }
if ($TestYostarId) {
    $sources += Join-Path $root 'tests\test_yostar_id.cs'
    $refArgs += '/main:YostarDesktop.YostarId'
}
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /nowarn:0649 "/out:$target" "/win32icon:$root\assets\app.ico" $refArgs $Resources $sources
if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
