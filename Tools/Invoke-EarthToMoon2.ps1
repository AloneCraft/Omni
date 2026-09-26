# Sends an EarthToMoon2 editor automation request (handled by Assets/Omni/Demo/EarthToMoon2/Editor/EarthToMoon2Automation.cs).
# Uses Temp/EarthToMoon2, separate from the EarthToMoon request file.
param(
    [Parameter(Mandatory=$true)]
    [ValidatePattern('^(build|status|validate|test|open|play|stop|atm-debug:[0-9]|lunar-debug:[0-9]|descent:[0-9.]+:[0-9.]+:[0-9.]+:[A-Za-z0-9_-]{1,32}(:[0-9.]+)?|seek:[0-9.]+|shot:[SWC][0-9]{1,2}|fallback-active:[01]|warp:[01]|brg:[01]|brg-rebuild|lod-freeze:[01]|lod-budget:[0-9.]+|moon-budget:[0-9.]+|grab:[A-Za-z0-9_-]{1,64}|grabscreen:[A-Za-z0-9_-]{1,64}|capture:[0-9.]+:[A-Za-z0-9_-]{1,64}|hide:[A-Za-z0-9_ -]{1,64}:[01]|enable:[A-Za-z0-9_]{1,64}:[01]|stage-build:E[0-9]{2}|stage-play:E[0-9]{2}|stage-pose(:-?[0-9.]+){4}|stage-grab:[A-Za-z0-9_-]{1,64}|mesh-upload:[A-Za-z0-9_]{1,64}|gpu-sample:[0-9]{2,4}|cloud-volume:[01]|walk-start|walk-stop|walk-state|walk-jump|walk-look|walk-place:(earth|moon):-?[0-9.]+:-?[0-9.]+:[0-9.]+|walk-move:-?[0-9.]+:-?[0-9.]+:[0-9.]+:[01]|walk-ray:(earth|moon)(:-?[0-9.]+){6})$')]
    [string]$Command,
    [int]$TimeoutSeconds=600
)
$projectRoot=Split-Path -Parent $PSScriptRoot
$directory=Join-Path $projectRoot 'Temp/EarthToMoon2'
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$request=Join-Path $directory 'request.txt'
$response=Join-Path $directory 'response.txt'
if(Test-Path -LiteralPath $request){throw 'An EarthToMoon2 command is already pending.'}
if(Test-Path -LiteralPath $response){Remove-Item -LiteralPath $response}
Set-Content -LiteralPath $request -Value $Command -Encoding UTF8
$deadline=[DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
while([DateTime]::UtcNow -lt $deadline){
    if(Test-Path -LiteralPath $response){
        $result=Get-Content -Raw -Encoding UTF8 -LiteralPath $response
        $result
        if($result.StartsWith('OK')){exit 0}
        exit 1
    }
    Start-Sleep -Milliseconds 300
}
throw "EarthToMoon2 command timed out: $Command"
