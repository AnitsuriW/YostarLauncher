param([switch]$UseBundledLauncher)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if ($UseBundledLauncher -and !(Test-Path -LiteralPath (Join-Path $root 'Yostar Launcher.exe') -PathType Leaf)) { throw 'Missing bundled launcher. Extract the release ZIP first.' }
$retired = @()
$settingsPath = Join-Path $root 'data/settings.json'
if (Test-Path -LiteralPath $settingsPath -PathType Leaf) {
    try {
        $cfg = Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($cfg.retiredGames) { $retired += @($cfg.retiredGames) }
    } catch {}
}
foreach ($sunsetPath in @((Join-Path $root 'config/sunset.json'), (Join-Path $root 'data/sunset.json'))) {
    if (Test-Path -LiteralPath $sunsetPath -PathType Leaf) {
        try {
            $rules = Get-Content -LiteralPath $sunsetPath -Raw -Encoding UTF8 | ConvertFrom-Json
            foreach ($p in $rules.PSObject.Properties) {
                if ($p.Value -and $p.Value.retireAt) {
                    $dt = [DateTimeOffset]::Parse($p.Value.retireAt, [Globalization.CultureInfo]::InvariantCulture)
                    if ($dt -le [DateTimeOffset]::UtcNow) { $retired += $p.Name }
                }
            }
        } catch {}
    }
}
$gamesList = Get-Content -LiteralPath (Join-Path $root 'config/games.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$source = $null; $sourceExe = $null
foreach ($g in $gamesList) {
    if ($retired -contains $g.id) { continue }
    $candDir = Join-Path (Split-Path $root) ($g.id + '_Gamelauncher')
    $candExe = Join-Path $candDir ($g.id + '_Gamelauncher.exe')
    if ((Test-Path -LiteralPath $candExe -PathType Leaf) -and
        (Test-Path -LiteralPath (Join-Path $candDir 'resources/app.asar') -PathType Leaf)) {
        $source = $candDir; $sourceExe = $candExe; break
    }
}
if (!$source) { throw 'Missing installed *_JP_Gamelauncher directory next to YostarLauncher.' }
$runtime = Join-Path $root 'runtime'
New-Item -ItemType Directory -Force -Path $runtime | Out-Null
$brand = Join-Path $runtime 'brand.tmp.exe'
if ($UseBundledLauncher) {
    # brand.py only reads the icon, version and manifest. The release EXE already has them.
    Copy-Item -LiteralPath (Join-Path $root 'Yostar Launcher.exe') -Destination $brand -Force
} else {
    & (Join-Path $PSScriptRoot 'icon.ps1')
    & (Join-Path $PSScriptRoot 'compile.ps1') -Target $brand
}
foreach ($item in Get-ChildItem -LiteralPath $source -File) {
    if ($item.Extension -in '.dll','.pak','.dat','.bin','.json','.txt','.html') {
        Copy-Item -LiteralPath $item.FullName -Destination $runtime -Force
    }
}
Copy-Item -LiteralPath (Join-Path $source 'locales') -Destination $runtime -Recurse -Force
Copy-Item -LiteralPath $sourceExe -Destination (Join-Path $runtime 'source.tmp') -Force
& python -X utf8 (Join-Path $PSScriptRoot 'runtime/brand.py')
if ($LASTEXITCODE -ne 0) { throw 'Runtime packaging failed' }
& python -X utf8 (Join-Path $PSScriptRoot 'runtime/prepare.py')
if ($LASTEXITCODE -ne 0) { throw 'Content client preparation failed' }
if (!$UseBundledLauncher) { & (Join-Path $PSScriptRoot 'build.ps1') }
