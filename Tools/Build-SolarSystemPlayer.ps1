# Builds the SolarSystem Player (Windows D3D12 or WebGPU) in a clone of this project so the shared Editor never switches
# its build target (same approach as EarthToMoon2, see Docs/Plans/EarthToMoon2Design.md "Player").
# Steps: refuse if a Unity process has the clone open -> robocopy /MIR Assets, Packages, ProjectSettings (Library is kept)
# -> optional overlay copy -> Unity -batchmode -buildTarget <Win64|WebGL> -executeMethod SolarSystemPlayerBuilder.*
# -> copy the clone's Build/SolarSystem/<Target> back into this project.
# Usage: powershell -File Tools/Build-SolarSystemPlayer.ps1 -Target Windows|WebGPU [-Clone <path>] [-OverlayRoot <folder>]
param(
    [Parameter(Mandatory=$true)][ValidateSet('Windows','WebGPU')][string]$Target,
    [string]$Clone='',
    # Optional folder whose contents are copied over Assets/Omni/Demo/SolarSystem in the clone after the mirror
    # (lets a build include staged files before they are added to the shared Editor).
    [string]$OverlayRoot='',
    [string]$UnityExe='C:\Program Files\Unity\Hub\Editor\6000.6.0f1\Editor\Unity.exe',
    [int]$TimeoutMinutes=120
)
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
if(-not $Clone){ if($Target -eq 'Windows'){$Clone='F:\Unity\OmniE2BuildWin'}else{$Clone='F:\Unity\OmniE2Build'} }
if(-not (Test-Path -LiteralPath (Join-Path $Clone 'ProjectSettings/ProjectVersion.txt'))){throw "Clone project not found: $Clone"}
# Match the exact -projectPath value ('F:\Unity\OmniE2Build' must not match 'F:\Unity\OmniE2BuildWin').
$pattern='(?i)-projectpath\s+"?'+[regex]::Escape($Clone.TrimEnd('\','/'))+'[\\/]?"?(\s|$)'
$busy=Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object { $_.CommandLine -and ($_.CommandLine -replace '/','\') -match $pattern }
if($busy){throw "A Unity process already has the clone open: $Clone (PID $($busy.ProcessId -join ','))"}

$stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
$logs=Join-Path $project "Logs/SolarSystem/Build"
New-Item -ItemType Directory -Force -Path $logs | Out-Null
$log=Join-Path $logs "$Target-$stamp.log"

foreach($folder in 'Assets','Packages','ProjectSettings'){
    & robocopy (Join-Path $project $folder) (Join-Path $Clone $folder) /MIR /NFL /NDL /NJH /NJS /NP /R:2 /W:2 | Out-Null
    if($LASTEXITCODE -ge 8){throw "robocopy failed for $folder (exit $LASTEXITCODE)"}
}
if($OverlayRoot){
    $destination=Join-Path $Clone 'Assets/Omni/Demo/SolarSystem'
    & robocopy $OverlayRoot $destination /E /NFL /NDL /NJH /NJS /NP /R:2 /W:2 | Out-Null
    if($LASTEXITCODE -ge 8){throw "robocopy overlay failed (exit $LASTEXITCODE)"}
}
"synced $project -> $Clone (overlay=$OverlayRoot)"

$buildTarget=if($Target -eq 'Windows'){'Win64'}else{'WebGL'}
$method=if($Target -eq 'Windows'){'Omni.SolarSystem.Editor.SolarSystemPlayerBuilder.BuildWindowsCommandLine'}else{'Omni.SolarSystem.Editor.SolarSystemPlayerBuilder.BuildWebGpuCommandLine'}
$arguments=@('-batchmode','-projectPath',$Clone,'-buildTarget',$buildTarget,'-executeMethod',$method,'-logFile',$log)
$started=Get-Date
$process=Start-Process -FilePath $UnityExe -ArgumentList $arguments -PassThru -WindowStyle Hidden
if(-not $process.WaitForExit($TimeoutMinutes*60*1000)){ $process.Kill(); throw "Build timed out after $TimeoutMinutes minutes. Log: $log" }
$elapsed=[int]((Get-Date)-$started).TotalSeconds
$result=Select-String -LiteralPath $log -Pattern '\[SolarSystem' -SimpleMatch:$false | Select-Object -Last 3 | ForEach-Object { $_.Line }
"exit=$($process.ExitCode) elapsed=${elapsed}s log=$log"
$result
if($process.ExitCode -ne 0){throw "Unity build failed (exit $($process.ExitCode)). See $log"}

$source=Join-Path $Clone "Build/SolarSystem/$Target"
$destinationBuild=Join-Path $project "Build/SolarSystem/$Target"
if(-not (Test-Path -LiteralPath $source)){throw "Build output not found: $source"}
# The IL2CPP symbol backup (*_BackUpThisFolder_ButDontShipItWithYourGame, ~1.6 GB) stays in the clone.
& robocopy $source $destinationBuild /MIR /XD '*_BackUpThisFolder_ButDontShipItWithYourGame' /NFL /NDL /NJH /NJS /NP /R:2 /W:2 | Out-Null
if($LASTEXITCODE -ge 8){throw "robocopy of the build output failed (exit $LASTEXITCODE)"}
"copied $source -> $destinationBuild"
# robocopy returns 1..7 on success; do not leak it as this script's exit code.
exit 0
