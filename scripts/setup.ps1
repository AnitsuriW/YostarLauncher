param([switch]$UseBundledLauncher)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if ($UseBundledLauncher -and !(Test-Path -LiteralPath (Join-Path $root 'Yostar Launcher.exe') -PathType Leaf)) { throw 'Missing bundled launcher. Extract the release ZIP first.' }
$source = Join-Path (Split-Path $root) 'Arknights_JP_Gamelauncher'
$runtime = Join-Path $root 'runtime'
New-Item -ItemType Directory -Force -Path $runtime | Out-Null
& (Join-Path $PSScriptRoot 'icon.ps1')
& (Join-Path $PSScriptRoot 'compile.ps1') -Target (Join-Path $runtime 'brand.tmp.exe')
foreach ($item in Get-ChildItem -LiteralPath $source -File) {
    if ($item.Extension -in '.dll','.pak','.dat','.bin','.json','.txt','.html') {
        Copy-Item -LiteralPath $item.FullName -Destination $runtime -Force
    }
}
Copy-Item -LiteralPath (Join-Path $source 'locales') -Destination $runtime -Recurse -Force
Copy-Item -LiteralPath (Join-Path $source 'Arknights_JP_Gamelauncher.exe') -Destination (Join-Path $runtime 'source.tmp') -Force
& python -X utf8 (Join-Path $PSScriptRoot 'runtime/brand.py')
if ($LASTEXITCODE -ne 0) { throw 'Runtime packaging failed' }
& python -X utf8 (Join-Path $PSScriptRoot 'runtime/prepare.py')
if ($LASTEXITCODE -ne 0) { throw 'Content client preparation failed' }
if (!$UseBundledLauncher) { & (Join-Path $PSScriptRoot 'build.ps1') }
