param(
    [switch]$Refresh,
    [switch]$Verify,
    [switch]$SkipFonts,
    [string]$Version
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$fonts=Join-Path $PSScriptRoot 'fonts'
Push-Location $root
try {
    $work=Join-Path $root 'work/font-trial'
    $native=Join-Path $work 'native'
    $cache=Join-Path $work 'site-fonts'
    $engine=Join-Path $work 'engine'
    $app=Join-Path $engine 'resources/app'
    New-Item -ItemType Directory -Force -Path $native,$cache | Out-Null
    $resources=@()
    $missing=@('Arknights_JP','StellaSora_JP','MajSoul_JP') | Where-Object { !(Test-Path "$cache/$_.json") }
    $hasRuntime=Test-Path (Join-Path $root 'runtime') -PathType Container
    $useFonts=(-not $SkipFonts) -and ((-not $missing) -or $hasRuntime)
    if($useFonts){
        if($Refresh -or $missing){
            New-Item -ItemType Directory -Force -Path $app | Out-Null
            Get-ChildItem runtime -File | Copy-Item -Destination $engine -Force
            Copy-Item runtime/locales -Destination $engine -Recurse -Force
            Copy-Item "$fonts/collect.js","$fonts/inspect.js" -Destination $app -Force
            '{"name":"news-font-build","main":"collect.js","version":"0.0.0"}' | Set-Content "$app/package.json" -Encoding ascii
            $proc=Start-Process "$engine/Desktop.exe" -ArgumentList "--in-process-gpu --user-data-dir=`"$cache/profile`"" -WindowStyle Hidden -Wait -PassThru
            Get-Content "$cache/result.txt"
            if($proc.ExitCode){throw 'Font collection failed'}
        }
        python -X utf8 "$fonts/pack.py"
        if($LASTEXITCODE){throw 'Font packaging failed'}
        $resources=@("/resource:$native/map.json,map.json")
        foreach($f in (Get-Content "$native/resources.txt")){$resources+="/resource:$native/embedded/$f,$f"}
    }else{
        Write-Host 'Skipping embedded site fonts (using Windows system fonts).'
    }
    $temp=Join-Path $root 'YostarLauncher.build.exe'
    $compileArgs=@{ Target=$temp; Resources=$resources }
    if(-not [string]::IsNullOrWhiteSpace($Version)){ $compileArgs['Version']=$Version }
    & "$PSScriptRoot/compile.ps1" @compileArgs
    if($Verify){
        $proc=Start-Process $temp -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
        if($proc.ExitCode){throw "Check $work/preview/error.txt"}
    }
    $target=Join-Path $root 'Yostar Launcher.exe'
    if(Test-Path $target){
        [IO.File]::Replace($temp,$target,(Join-Path $work ("backup-"+[guid]::NewGuid()+'.exe')))
    }else{[IO.File]::Move($temp,$target)}
    Write-Host $target
}finally{Pop-Location}
