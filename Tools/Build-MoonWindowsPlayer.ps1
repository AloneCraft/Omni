# Run with the shared background broker on a disposable, prepared Unity project.
param(
    [Parameter(Mandatory=$true)][string]$IsolatedProject,
    [Parameter(Mandatory=$true)][string]$PackSource,
    [Parameter(Mandatory=$true)][string]$UnityExe
)
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath $IsolatedProject).Path
$packRoot = (Resolve-Path -LiteralPath $PackSource).Path
$editor = (Resolve-Path -LiteralPath $UnityExe).Path
if (-not (Test-Path -LiteralPath (Join-Path $project 'moon-windows-isolated.txt') -PathType Leaf) -or
    (Test-Path -LiteralPath (Join-Path $project '.git'))) {
    throw 'Use a disposable Unity project marked with moon-windows-isolated.txt.'
}
foreach ($path in 'Assets/StreamingAssets','Assets/MoonBuildTemp','Build/Moon/Windows','moon-windows-editor.log') {
    if (Test-Path -LiteralPath (Join-Path $project $path)) { throw "Unexpected existing path: $path" }
}
$packNames = foreach ($kind in 'height','albedo') {
    foreach ($face in 0..5) { "moon-$kind-f$face.otp" }
}
$packHashes = @{}
foreach ($name in $packNames) {
    $source = Join-Path $packRoot $name
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing pack: $source" }
    $packHashes[$name] = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
}
$log = Join-Path $project 'moon-windows-editor.log'
$arguments = @('-batchmode','-projectPath',('"' + $project + '"'),'-buildTarget','Win64',
    '-executeMethod','Omni.Moon.Editor.MoonPlayerBuilder.BuildWindowsCommandLine','-logFile',('"' + $log + '"'))
$process = Start-Process -FilePath $editor -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Unity failed (exit $($process.ExitCode)). See $log" }
$output = Join-Path $project 'Build/Moon/Windows'
$player = Join-Path $output 'Moon.exe'
$report = Get-Content -Raw -LiteralPath (Join-Path $output 'build-report.json') | ConvertFrom-Json
if (-not (Test-Path -LiteralPath $player -PathType Leaf) -or $report.target -ne 'StandaloneWindows64') {
    throw "Unexpected build output: $output"
}
$destination = Join-Path $output 'Moon_Data/StreamingAssets/MoonPacks'
New-Item -ItemType Directory -Path $destination | Out-Null
foreach ($name in $packNames) {
    $target = Join-Path $destination $name
    Copy-Item -LiteralPath (Join-Path $packRoot $name) -Destination $target
    if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $packHashes[$name]) {
        throw "Pack hash mismatch: $target"
    }
}
Write-Output "Built $player and verified $($packNames.Count) external packs in $destination."
