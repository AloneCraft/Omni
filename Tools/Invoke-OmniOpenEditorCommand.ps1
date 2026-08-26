param(
    # Accept fixed commands plus colon-delimited command arguments.
    # ValidateSet only accepts exact matches, so ValidateScript allows approved prefixes.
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
            'exit-playmode',
            'editor-state',
            'galaxy-diagnose',
            'galaxy-scale-probe')
        $commandText = [string]$_
        $profilerPrefix = 'export-profiler:'
        if ($commandText.StartsWith($profilerPrefix, [System.StringComparison]::Ordinal)) {
            # Preserve the drive separator after the command delimiter.
            $capturePath = $commandText.Substring($profilerPrefix.Length).Trim()
            if ([string]::IsNullOrWhiteSpace($capturePath)) {
                throw "export-profiler requires an absolute .data path."
            }

            $isDriveAbsolute = $capturePath -match '^[A-Za-z]:[\\/]'
            $isUncAbsolute = $capturePath -match '^(?:\\\\|//)[^\\/]+[\\/][^\\/]+'
            if (-not ($isDriveAbsolute -or $isUncAbsolute)) {
                throw "export-profiler requires an absolute .data path."
            }

            if (-not [string]::Equals(
                [System.IO.Path]::GetExtension($capturePath),
                '.data',
                [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "export-profiler requires a Unity Profiler .data file."
            }

            if (-not (Test-Path -LiteralPath $capturePath -PathType Leaf)) {
                throw "Profiler capture was not found: $capturePath"
            }

            return $true
        }
        if ($_ -eq 'export-profiler') {
            throw "export-profiler requires an absolute .data path."
        }
        $performancePrefix = 'build-performance:'
        if ($_.StartsWith($performancePrefix, [System.StringComparison]::Ordinal)) {
            $isGalaxy = [string]::Equals(
                $_,
                'build-performance:Galaxy',
                [System.StringComparison]::Ordinal)
            $isScale = [string]::Equals(
                $_,
                'build-performance:Scale',
                [System.StringComparison]::Ordinal)
            if ($isGalaxy -or $isScale) {
                return $true
            }

            throw "build-performance requires Galaxy or Scale."
        }
        if ($_ -eq 'build-performance') {
            throw "build-performance requires Galaxy or Scale."
        }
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
