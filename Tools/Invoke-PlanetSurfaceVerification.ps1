param(
    [Parameter(Mandatory=$true)][ValidateSet('build-scene','build-windows','build-webgpu','build-earth-webgpu','prepare-webgpu-data','restore-windows')][string]$Command,
    [int]$TimeoutSeconds=600
)
$ErrorActionPreference='Stop'
$directory=Join-Path (Split-Path -Parent $PSScriptRoot) 'Temp/PlanetSurfaceVerification'
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$request=Join-Path $directory 'request.txt'
$response=Join-Path $directory 'response.txt'
if(Test-Path -LiteralPath $request){throw 'A verification command is already pending.'}
if(Test-Path -LiteralPath $response){Remove-Item -LiteralPath $response}
Set-Content -LiteralPath $request -Value $Command -Encoding UTF8
$deadline=[DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
while([DateTime]::UtcNow -lt $deadline){
    if(Test-Path -LiteralPath $response){
        $result=Get-Content -Raw -Encoding UTF8 -LiteralPath $response
        Write-Output $result
        if($result.StartsWith('OK')){exit 0}
        exit 1
    }
    Start-Sleep -Milliseconds 250
}
throw "Verification timed out: $Command"
