param(
    [Parameter(Mandatory = $true)]
    [ValidateSet(
        'refresh',
        'migrate-logical-transform',
        'run-editmode-tests',
        'generate-radial-shaders',
        'check-generated-shader-errors')]
    [string]$Command,

    [int]$TimeoutSeconds = 180
)

$projectRoot = Split-Path -Parent $PSScriptRoot
$automationDirectory = Join-Path $projectRoot 'Temp\OmniOpenEditorAutomation'
$requestPath = Join-Path $automationDirectory 'request.txt'
$responsePath = Join-Path $automationDirectory 'response.txt'
$requestId = [Guid]::NewGuid().ToString('N')

New-Item -ItemType Directory -Force -Path $automationDirectory | Out-Null
if (Test-Path -LiteralPath $responsePath) {
    Remove-Item -LiteralPath $responsePath -Force
}

Set-Content -LiteralPath $requestPath -Value "$requestId|$Command" -Encoding UTF8
$deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
while ([DateTime]::UtcNow -lt $deadline) {
    if (Test-Path -LiteralPath $responsePath) {
        $response = Get-Content -Raw -Encoding UTF8 -LiteralPath $responsePath
        if ($response.StartsWith("$requestId|")) {
            $response
            if ($response.StartsWith("$requestId|OK")) { exit 0 }
            exit 1
        }
    }

    Start-Sleep -Milliseconds 250
}

throw "Unity Editor automation timed out: $Command"
