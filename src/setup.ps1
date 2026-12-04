$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$source = Join-Path (Split-Path $root) 'Arknights_JP_Gamelauncher'
$runtime = Join-Path $root 'runtime'
New-Item -ItemType Directory -Force -Path $runtime | Out-Null
& (Join-Path $PSScriptRoot 'icon.ps1')
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$name = -join ([char[]](0x60a0,0x661f,0x542f,0x52a8,0x5668))
$target = Join-Path $root ($name + '.exe')
$refs = @('System.Windows.Forms.dll','System.Web.Extensions.dll','System.Net.Http.dll','System.Xaml.dll')
$refs += @('System.Numerics.dll','System.Numerics.Vectors.dll','System.Runtime.dll','System.Runtime.WindowsRuntime.dll')
foreach ($name in 'Windows.Foundation','Windows.System','Windows.UI','Windows.Graphics') {
    $refs += Join-Path $env:windir "System32\WinMetadata\$name.winmd"
}
foreach ($dll in 'PresentationCore','PresentationFramework','WindowsBase','UIAutomationTypes','UIAutomationProvider') {
    $refs += Join-Path $framework ('WPF\' + $dll + '.dll')
}
$refArgs = $refs | ForEach-Object { '/reference:' + $_ }
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 /nowarn:0649 "/out:$target" "/win32icon:$root\assets\app.ico" $refArgs (Join-Path $PSScriptRoot 'Start.cs') (Join-Path $PSScriptRoot 'Content.cs') (Join-Path $PSScriptRoot 'Artwork.cs') (Join-Path $PSScriptRoot 'Updates.cs')
if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
foreach ($item in Get-ChildItem -LiteralPath $source -File) {
    if ($item.Extension -in '.dll','.pak','.dat','.bin','.json','.txt','.html') {
        Copy-Item -LiteralPath $item.FullName -Destination $runtime -Force
    }
}
Copy-Item -LiteralPath (Join-Path $source 'locales') -Destination $runtime -Recurse -Force
Copy-Item -LiteralPath (Join-Path $source 'Arknights_JP_Gamelauncher.exe') -Destination (Join-Path $runtime 'source.tmp') -Force
& python -X utf8 (Join-Path $PSScriptRoot 'brand.py')
if ($LASTEXITCODE -ne 0) { throw 'Runtime packaging failed' }
& python -X utf8 (Join-Path $PSScriptRoot 'prepare.py')
if ($LASTEXITCODE -ne 0) { throw 'Content client preparation failed' }
Write-Host $target
