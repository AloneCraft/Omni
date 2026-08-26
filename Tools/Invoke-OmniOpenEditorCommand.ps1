param(
    # 引数を取らない固定コマンドに加えて、'verify-sceneview[:シナリオ]' や
    # 'verify-galaxy[:プリセット[:時刻,...]]' のようにコロン区切りの引数を伴う形も受け付けます。
    # ValidateSet は完全一致しか許さないため、ここでは ValidateScript で前方一致を許しています。
    [Parameter(Mandatory = $true)]
    [ValidateScript({
        $fixed = @(
            'refresh',
            'sync-csharp-project',
            'run-editmode-tests',
            'run-galaxy-tests',
            'generate-radial-shaders',
            'check-generated-shader-errors',
            'build-galaxy-scene',
            'rebuild-galaxy-spheres',
            'rebuild-galaxy-shows',
            'rebake-logical-radial',
            'migrate-radial-material-schema',
            'exit-playmode',
            'editor-state',
            'galaxy-diagnose',
            'galaxy-scale-probe')
        $prefixes = @('verify-sceneview', 'verify-galaxy', 'play-galaxy')
        if ($fixed -contains $_) { return $true }
        foreach ($prefix in $prefixes) {
            if ($_ -eq $prefix -or $_.StartsWith("${prefix}:")) { return $true }
        }

        throw "Unknown command: $_"
    })]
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
