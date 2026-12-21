param(
    [string]$Version,
    [string]$OutDir,
    [switch]$SkipBuild,
    [switch]$SkipFonts
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($Version)) {
    try {
        $tag = (& git -C $root describe --tags --abbrev=0 2>$null)
        if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($tag)) {
            $candidate = $tag.Trim().TrimStart('v','V')
            if ($candidate -match '^\d+\.\d+\.\d+$') { $Version = $candidate }
        }
    } catch {}
}
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = '1.2.5'
}
$Version = $Version.Trim().TrimStart('v','V')
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Invalid SemVer version '$Version'. Expected x.y.z"
}

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $root 'work\release'
}

if (-not $SkipBuild) {
    $buildArgs = @{ Version = $Version }
    if ($SkipFonts) { $buildArgs['SkipFonts'] = $true }
    & (Join-Path $PSScriptRoot 'build.ps1') @buildArgs
    if ($LASTEXITCODE -ne 0) {
        throw 'Build failed'
    }
}

$exePath = Join-Path $root 'Yostar Launcher.exe'
if (-not (Test-Path $exePath -PathType Leaf)) {
    throw "Missing build output: $exePath"
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$stageDir = Join-Path $OutDir ("_stage_v" + $Version)
if (Test-Path $stageDir) {
    Remove-Item -Path $stageDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

$zipName = "YostarLauncher-v$Version.zip"
$zipPath = Join-Path $OutDir $zipName
$sumsPath = Join-Path $OutDir 'SHA256SUMS.txt'

try {
    $rootFiles = @(
        'Yostar Launcher.exe',
        'Microsoft.Web.WebView2.Core.dll',
        'Microsoft.Web.WebView2.Wpf.dll',
        'WebView2Loader.dll',
        'README.md',
        'LICENSE',
        'THIRD_PARTY_NOTICES.md'
    )
    foreach ($file in $rootFiles) {
        $srcFile = Join-Path $root $file
        if (-not (Test-Path $srcFile -PathType Leaf)) {
            throw "Missing required distributable file: $srcFile"
        }
        Copy-Item -Path $srcFile -Destination (Join-Path $stageDir $file) -Force
    }

    $distDirs = @('assets', 'config', 'dicts', 'docs', 'scripts', 'src')
    foreach ($dirName in $distDirs) {
        $srcDir = Join-Path $root $dirName
        if (-not (Test-Path $srcDir -PathType Container)) { continue }
        $prefixLen = $root.Length + 1
        Get-ChildItem -Path $srcDir -Recurse -File | ForEach-Object {
            $rel = $_.FullName.Substring($prefixLen)
            $segments = $rel -split '[\\/]'
            if ($segments -contains '__pycache__' -or $segments -contains '.git') { return }
            if ($_.Extension -in @('.pyc', '.pyo', '.tmp', '.bak')) { return }
            $dest = Join-Path $stageDir $rel
            $destParent = Split-Path $dest -Parent
            if (-not (Test-Path $destParent)) {
                New-Item -ItemType Directory -Force -Path $destParent | Out-Null
            }
            Copy-Item -Path $_.FullName -Destination $dest -Force
        }
    }

    if (Test-Path $zipPath) {
        Remove-Item -Path $zipPath -Force
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stageDir,
        $zipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false
    )

    $hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($sumsPath, "$hash  $zipName`n", $utf8NoBom)

    $sizeMb = [Math]::Round(((Get-Item $zipPath).Length / 1MB), 2)
    Write-Host "Package: $zipPath ($sizeMb MB)"
    Write-Host "SHA256:  $hash"
    Write-Host "Sums:    $sumsPath"
} finally {
    if (Test-Path $stageDir) {
        Remove-Item -Path $stageDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
