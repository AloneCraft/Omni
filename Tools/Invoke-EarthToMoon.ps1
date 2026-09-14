param(
    [Parameter(Mandatory=$true)]
    [ValidatePattern('^(build|regenerate|route|status|screenshot|validate|player|surface-trial|surface-migrate|surface-validate|surface-ground|surface-state|surface-profile|surface-view-on|surface-view-off|diagnostic-shadows-off|diagnostic-shadows-restore|diagnostic-foundation-off|diagnostic-foundation-restore|standard-build|standard-player|play|show|preview|stop|toggle-pause|seek:[0-9.]+|acceptance-capture:[A-Za-z0-9][A-Za-z0-9._-]{0,63}:[0-9]+(?:\.[0-9]+)?:(?:first|settled):foundation-(?:on|off):shadows-(?:on|off)|standard-acceptance-capture:[A-Za-z0-9][A-Za-z0-9._-]{0,63}:[0-9]+(?:\.[0-9]+)?)$')]
    [string]$Command,
    [int]$TimeoutSeconds=600
)
$projectRoot=Split-Path -Parent $PSScriptRoot
$directory=Join-Path $projectRoot 'Temp/EarthToMoon'
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$request=Join-Path $directory 'request.txt'
$response=Join-Path $directory 'response.txt'
if(Test-Path -LiteralPath $request){throw 'A demo command is already pending.'}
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
throw "EarthToMoon command timed out: $Command"
