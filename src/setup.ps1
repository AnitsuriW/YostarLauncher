$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$source = Join-Path (Split-Path $root) 'Arknights_JP_Gamelauncher'
$runtime = Join-Path $root 'runtime'
New-Item -ItemType Directory -Force -Path $runtime | Out-Null
& (Join-Path $PSScriptRoot 'icon.ps1')
$target = Join-Path $root '悠星启动器.exe'
& (Join-Path $PSScriptRoot 'compile.ps1') -Target $target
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
