param(
    [Parameter(Mandatory)][string]$Target,
    [string[]]$Resources=@(),
    [switch]$TestYostarId,
    [string]$Version
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
& (Join-Path $PSScriptRoot 'webview.ps1')

if ([string]::IsNullOrWhiteSpace($Version)) {
    try {
        $tag = (& git -C $root describe --tags --abbrev=0 2>$null)
        if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($tag)) {
            $candidate = $tag.Trim().TrimStart('v','V')
            if ($candidate -match '^\d+\.\d+\.\d+$') { $Version = $candidate }
        }
    } catch {}
}
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = '1.2.5' }
$Version = $Version.Trim().TrimStart('v','V')
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Invalid SemVer version '$Version'. Expected x.y.z"
}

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
$sources = @('app/Localization.cs','app/Fonts.cs','app/Sunset.cs','app/SelfUpdate.cs','app/Start.cs','app/Content.cs','app/Artwork.cs','app/Logos.cs','app/Updates.cs','account/YostarId.cs','account/AccountPanel.cs','gacha/ArkGachaStore.cs','gacha/ArkGachaAnalysis.cs','gacha/ArkGachaAnalysisView.cs','gacha/OcrGachaAnalysis.cs','gacha/OcrGachaAnalysisView.cs','gacha/Gacha.cs','gacha/OperatorUpdate.cs','gacha/StellaCatalog.cs','gacha/StellaOcr.cs','gacha/AzuproOcr.cs','gacha/StellaGachaStore.cs','gacha/StellaGacha.cs' | ForEach-Object { Join-Path $src $_ })
$sources += Join-Path $src 'app/LauncherSetup.cs'
$sources += Join-Path $src 'app/Predownload.cs'
$sources += Join-Path $src 'app/DownloadCoordinator.cs'
if ($TestYostarId) {
    $sources += Join-Path $root 'tests\test_yostar_id.cs'
    $refArgs += '/main:YostarDesktop.YostarId'
}

$versionFile = Join-Path ([IO.Path]::GetTempPath()) ("YostarLauncher.Version." + [guid]::NewGuid().ToString('N') + '.cs')
try {
    # Pin recovery to this checkout. Hash LF-normalized UTF-8 so Git for Windows
    # and the raw files at the same commit have the same digest.
    $revision = "v$Version"
    if (Test-Path -LiteralPath (Join-Path $root '.git')) {
        try {
            $head = & git -C $root rev-parse HEAD 2>$null
            if ($head -match '^[a-f0-9]{40}$') { $revision = $head }
        } catch {}
    }
    $hashes = [ordered]@{}
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        foreach ($file in 'setup.ps1','runtime/brand.py','runtime/prepare.py','runtime/seed.py','runtime/feed-main.js','runtime/download-core.js','runtime/install.js','runtime/predownload.js') {
            $bytes = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot $file))
            $content = [Text.Encoding]::UTF8.GetString($bytes).Replace("`r`n","`n")
            $hashes[$file] = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($content))).Replace('-','')
        }
    } finally { $sha.Dispose() }
    $manifest = @{ revision=$revision; files=$hashes } | ConvertTo-Json -Compress
    [IO.File]::WriteAllText("$versionFile.json", $manifest)
    $refArgs += "/resource:$versionFile.json,setup-manifest.json"
    $versionCode = "using System.Reflection;`r`n[assembly:AssemblyVersion(`"$Version.0`")]`r`n[assembly:AssemblyFileVersion(`"$Version.0`")]`r`n"
    [IO.File]::WriteAllText($versionFile, $versionCode, (New-Object System.Text.UTF8Encoding($false)))
    $sources += $versionFile
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /nowarn:0649 "/out:$target" "/win32icon:$root\assets\app.ico" $refArgs $Resources $sources
    if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
} finally {
    if (Test-Path -LiteralPath "$versionFile.json") {
        Remove-Item -LiteralPath "$versionFile.json" -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $versionFile) {
        Remove-Item -LiteralPath $versionFile -Force -ErrorAction SilentlyContinue
    }
}
