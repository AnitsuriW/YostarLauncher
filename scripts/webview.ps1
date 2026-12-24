$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$version = '1.0.3179.45'
$files = @{
    'Microsoft.Web.WebView2.Core.dll' = '4A4EFDF712CEEA4050EB2252EC2A9136CDCF32B9BFBB3AD58D79396F36E9665D'
    'Microsoft.Web.WebView2.Wpf.dll'  = 'D797F41B5B125B7F155E995808AE68377F3F3876AD4DFD86FE2B5EAAF7F8A569'
    'WebView2Loader.dll'              = '1970AE5E398666304483203DAE64F8BC3327811114AE38BB3484ECBCE1386B41'
}

function Test-WebViewFile([string]$Path, [string]$Hash) {
    (Test-Path -LiteralPath $Path -PathType Leaf) -and (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash -eq $Hash
}

$missing = @($files.Keys | Where-Object { !(Test-WebViewFile (Join-Path $root $_) $files[$_]) })
if (!$missing) { return }

$cache = Join-Path $root "work/webview2-$version"
New-Item -ItemType Directory -Force -Path $cache | Out-Null
$package = Join-Path $cache 'sdk.nupkg'
if (!(Test-Path -LiteralPath $package)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $url = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg"
    Invoke-WebRequest -Uri $url -OutFile "$package.tmp" -TimeoutSec 90 -UseBasicParsing
    Move-Item -LiteralPath "$package.tmp" -Destination $package -Force
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    foreach ($name in $missing) {
        $temp = Join-Path $cache $name
        foreach ($entry in $archive.Entries | Where-Object Name -eq $name) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $temp, $true)
            if (Test-WebViewFile $temp $files[$name]) { break }
        }
        if (!(Test-WebViewFile $temp $files[$name])) { throw "WebView2 $version 校验失败：$name" }
        Copy-Item -LiteralPath $temp -Destination (Join-Path $root $name) -Force
    }
} finally { $archive.Dispose() }
