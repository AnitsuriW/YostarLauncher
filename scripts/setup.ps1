param([switch]$UseBundledLauncher,[string]$PythonPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot

function Test-PythonExe([string]$ExePath) {
    if ([string]::IsNullOrWhiteSpace($ExePath)) { return $false }
    try {
        if (!(Test-Path -LiteralPath $ExePath -PathType Leaf)) { return $false }
        if ((Get-Item -LiteralPath $ExePath).Length -eq 0) { return $false }
        $psi = New-Object Diagnostics.ProcessStartInfo
        $psi.FileName = $ExePath
        $psi.Arguments = '-X utf8 -c "import sys; raise SystemExit(0 if sys.version_info>=(3,8) else 1)"'
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $proc = [Diagnostics.Process]::Start($psi)
        if (!$proc) { return $false }
        try {
            $null = $proc.StandardOutput.ReadToEndAsync()
            $null = $proc.StandardError.ReadToEndAsync()
            if (!$proc.WaitForExit(5000)) {
                try { $proc.Kill() } catch {}
                return $false
            }
            return ($proc.ExitCode -eq 0)
        } finally {
            $proc.Dispose()
        }
    } catch {
        return $false
    }
}

function Resolve-PyLauncher([string]$PyExe) {
    if ([string]::IsNullOrWhiteSpace($PyExe)) { return $null }
    try {
        if (!(Test-Path -LiteralPath $PyExe -PathType Leaf)) { return $null }
        if ((Get-Item -LiteralPath $PyExe).Length -eq 0) { return $null }
        $psi = New-Object Diagnostics.ProcessStartInfo
        $psi.FileName = $PyExe
        $psi.Arguments = '-3 -c "import sys; print(sys.executable)"'
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.StandardOutputEncoding = [Text.Encoding]::UTF8
        $proc = [Diagnostics.Process]::Start($psi)
        if (!$proc) { return $null }
        try {
            $outTask = $proc.StandardOutput.ReadToEndAsync()
            $null = $proc.StandardError.ReadToEndAsync()
            if (!$proc.WaitForExit(5000)) {
                try { $proc.Kill() } catch {}
                return $null
            }
            if ($proc.ExitCode -ne 0) { return $null }
            $lines = ($outTask.Result -split "\r?\n") | Where-Object { ![string]::IsNullOrWhiteSpace($_) }
            $exe = if ($lines) { $lines[-1].Trim() } else { $null }
            if (Test-PythonExe $exe) { return $exe }
            return $null
        } finally {
            $proc.Dispose()
        }
    } catch {
        return $null
    }
}

function Resolve-Python3([string]$RootDir, [string]$Preferred) {
    if (Test-PythonExe $Preferred) { return $Preferred }
    $seen = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $pathDirs = @($env:PATH -split ';' | ForEach-Object { $_.Trim().Trim('"') } | Where-Object { ![string]::IsNullOrWhiteSpace($_) })
    foreach ($dir in $pathDirs) {
        foreach ($name in @('python.exe','python3.exe')) {
            try { $cand = Join-Path $dir $name } catch { continue }
            if (!$seen.Add($cand)) { continue }
            if ($cand -like '*\Microsoft\WindowsApps\*') {
                if (!(Test-Path -LiteralPath $cand -PathType Leaf)) { continue }
                if ((Get-Item -LiteralPath $cand).Length -eq 0) { continue }
            }
            if (Test-PythonExe $cand) { return $cand }
        }
    }
    $pyList = @()
    foreach ($dir in $pathDirs) {
        try { $pyList += Join-Path $dir 'py.exe' } catch {}
    }
    if ($env:SystemRoot) { $pyList += Join-Path $env:SystemRoot 'py.exe' }
    if ($env:LOCALAPPDATA) { $pyList += Join-Path $env:LOCALAPPDATA 'Programs\Python\Launcher\py.exe' }
    foreach ($py in $pyList) {
        if (!$seen.Add($py)) { continue }
        $resolved = Resolve-PyLauncher $py
        if ($resolved) { return $resolved }
    }
    $installRoots = @()
    if ($env:LOCALAPPDATA) { $installRoots += Join-Path $env:LOCALAPPDATA 'Programs\Python' }
    if ($env:ProgramFiles) { $installRoots += $env:ProgramFiles }
    if (${env:ProgramFiles(x86)}) { $installRoots += ${env:ProgramFiles(x86)} }
    foreach ($base in $installRoots) {
        if (!(Test-Path -LiteralPath $base -PathType Container)) { continue }
        $dirs = Get-ChildItem -LiteralPath $base -Directory -Filter 'Python3*' -ErrorAction SilentlyContinue | Sort-Object Name -Descending
        foreach ($d in $dirs) {
            $cand = Join-Path $d.FullName 'python.exe'
            if (!$seen.Add($cand)) { continue }
            if (Test-PythonExe $cand) { return $cand }
        }
    }
    $portableDir = Join-Path $RootDir 'runtime\python'
    $portableExe = Join-Path $portableDir 'python.exe'
    if (Test-PythonExe $portableExe) { return $portableExe }

    $pyUrl = 'https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip'
    $expectedSha = '4acbed6dd1c744b0376e3b1cf57ce906f9dc9e95e68824584c8099a63025a3c3'
    $runtimeDir = Join-Path $RootDir 'runtime'
    New-Item -ItemType Directory -Force -Path $runtimeDir | Out-Null
    $zipPath = Join-Path $runtimeDir ('.python-' + [guid]::NewGuid().ToString('N') + '.zip')
    $stagingDir = Join-Path $runtimeDir ('.python-' + [guid]::NewGuid().ToString('N'))
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $wc = New-Object Net.WebClient
        try {
            $wc.DownloadFile($pyUrl, $zipPath)
        } finally {
            $wc.Dispose()
        }
        $actualSha = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actualSha -ne $expectedSha) {
            throw "Portable Python package failed SHA-256 verification."
        }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        New-Item -ItemType Directory -Force -Path $stagingDir | Out-Null
        $fullTarget = [IO.Path]::GetFullPath($stagingDir).TrimEnd('\','/')
        $prefix = $fullTarget + [IO.Path]::DirectorySeparatorChar
        $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            foreach ($entry in $zip.Entries) {
                $raw = $entry.FullName
                if ([string]::IsNullOrEmpty($raw)) { continue }
                if ($raw.Contains(':') -or $raw.StartsWith('/') -or $raw.StartsWith('\') -or [IO.Path]::IsPathRooted($raw)) {
                    throw "Unsafe archive path: $raw"
                }
                $segments = $raw -split '[/\\]' | Where-Object { $_ -ne '' }
                if ($segments.Count -eq 0) { continue }
                foreach ($seg in $segments) {
                    if ($seg -eq '.' -or $seg -eq '..') { throw "Path traversal in archive: $raw" }
                }
                $dest = [IO.Path]::GetFullPath([IO.Path]::Combine($fullTarget, ($segments -join [IO.Path]::DirectorySeparatorChar)))
                if (!$dest.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
                    throw "Archive entry escapes target directory: $raw"
                }
                if (($raw.EndsWith('/') -or $raw.EndsWith('\')) -and [string]::IsNullOrEmpty($entry.Name)) {
                    New-Item -ItemType Directory -Force -Path $dest | Out-Null
                    continue
                }
                $parent = [IO.Path]::GetDirectoryName($dest)
                if (![string]::IsNullOrEmpty($parent)) {
                    New-Item -ItemType Directory -Force -Path $parent | Out-Null
                }
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dest, $true)
            }
        } finally {
            $zip.Dispose()
        }
        $stagedExe = Join-Path $stagingDir 'python.exe'
        if (!(Test-PythonExe $stagedExe)) {
            throw 'Extracted portable Python failed to run.'
        }
        if (Test-Path -LiteralPath $portableDir) {
            Remove-Item -LiteralPath $portableDir -Recurse -Force
        }
        Move-Item -LiteralPath $stagingDir -Destination $portableDir
        return $portableExe
    } finally {
        if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue }
        if (Test-Path -LiteralPath $stagingDir) { Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue }
    }
}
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
$pythonExe = Resolve-Python3 -RootDir $root -Preferred $PythonPath
& $pythonExe -X utf8 (Join-Path $PSScriptRoot 'runtime/brand.py')
if ($LASTEXITCODE -ne 0) { throw 'Runtime packaging failed' }
& $pythonExe -X utf8 (Join-Path $PSScriptRoot 'runtime/prepare.py')
if ($LASTEXITCODE -ne 0) { throw 'Content client preparation failed' }
if (!$UseBundledLauncher) { & (Join-Path $PSScriptRoot 'build.ps1') }
