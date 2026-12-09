param([Parameter(Mandatory)][string]$Target,[string[]]$Resources=@())
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$refs = @('System.Windows.Forms.dll','System.Web.Extensions.dll','System.Net.Http.dll','System.Xaml.dll')
$refs += @('System.Numerics.dll','System.Numerics.Vectors.dll','System.Runtime.dll','System.Runtime.WindowsRuntime.dll')
foreach ($name in 'Windows.Foundation','Windows.System','Windows.UI','Windows.Graphics') {
    $refs += Join-Path $env:windir "System32\WinMetadata\$name.winmd"
}
foreach ($dll in 'PresentationCore','PresentationFramework','WindowsBase','UIAutomationTypes','UIAutomationProvider') {
    $refs += Join-Path $framework ('WPF\' + $dll + '.dll')
}
$refArgs = $refs | ForEach-Object { '/reference:' + $_ }
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 /nowarn:0649 "/out:$target" "/win32icon:$root\assets\app.ico" $refArgs $Resources (Join-Path $PSScriptRoot 'Fonts.cs') (Join-Path $PSScriptRoot 'Start.cs') (Join-Path $PSScriptRoot 'Content.cs') (Join-Path $PSScriptRoot 'Artwork.cs') (Join-Path $PSScriptRoot 'Logos.cs') (Join-Path $PSScriptRoot 'Updates.cs')
if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
