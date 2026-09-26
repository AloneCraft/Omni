# Sends a SolarSystem editor automation request (handled by Assets/Omni/Demo/SolarSystem/Editor/SolarSystemAutomation.cs).
# Uses Temp/SolarSystem, separate from the other demo request files.
param(
    [Parameter(Mandatory=$true)]
    [ValidatePattern('^(build|status|validate|test|open|play|stop|free|shots|gameview-rect|epoch:[0-9TZ:.+-]{10,40}|timescale:-?[0-9.eE+]{1,20}|jump:[A-Za-z]{3,8}|overview:[A-Za-z]{3,8}|labels:[01]|pose:[A-Za-z]{3,8}(:-?[0-9.]+){3}|shot:[A-Za-z0-9-]{1,32}|grab:[A-Za-z0-9_-]{1,64}|sweep:[A-Za-z]{3,8})$')]
    [string]$Command,
    [int]$TimeoutSeconds=900
)
$projectRoot=Split-Path -Parent $PSScriptRoot
$directory=Join-Path $projectRoot 'Temp/SolarSystem'
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$request=Join-Path $directory 'request.txt'
$response=Join-Path $directory 'response.txt'
if(Test-Path -LiteralPath $request){throw 'A SolarSystem command is already pending.'}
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
throw "SolarSystem command timed out: $Command"
