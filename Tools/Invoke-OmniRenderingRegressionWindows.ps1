[CmdletBinding(DefaultParameterSetName = 'Launch')]
param(
    [Parameter(ParameterSetName = 'Launch')]
    [string]$ExecutablePath = 'Build/OmniRenderingRegression/Windows/OmniRenderingRegression.exe',

    [Parameter(ParameterSetName = 'Launch')]
    [string]$LogPath = 'Logs/OmniRenderingRegression-Windows-Player.log',

    [Parameter(ParameterSetName = 'Launch')]
    [ValidateRange(1, 3600)]
    [int]$TimeoutSeconds = 600,

    [Parameter(ParameterSetName = 'Validate', Mandatory = $true)]
    [string]$ResultDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Test-OmniRenderingRegressionResult {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Directory,

        [Nullable[int]]$PlayerExitCode
    )

    $resolvedDirectory = (Resolve-Path -LiteralPath $Directory).Path
    $jsonPath = Join-Path $resolvedDirectory 'rendering-regression.json'
    $xmlPath = Join-Path $resolvedDirectory 'rendering-regression.xml'
    if (-not (Test-Path -LiteralPath $jsonPath -PathType Leaf)) {
        throw "Rendering regression JSON was not saved: $jsonPath"
    }
    if (-not (Test-Path -LiteralPath $xmlPath -PathType Leaf)) {
        throw "Rendering regression XML was not saved: $xmlPath"
    }

    $report = Get-Content -Raw -Encoding UTF8 -LiteralPath $jsonPath |
        ConvertFrom-Json
    $results = @($report.results)
    if ($results.Count -eq 0) {
        throw "Rendering regression report has no results: $jsonPath"
    }
    if ($report.environment.platform -ne 'WindowsPlayer') {
        throw "Expected WindowsPlayer, actual: $($report.environment.platform)"
    }
    if ($report.environment.graphicsApi -ne 'Direct3D12') {
        throw "Expected Direct3D12, actual: $($report.environment.graphicsApi)"
    }

    $failed = @($results | Where-Object { [int]$_.status -ne 1 })
    $requiredVfxCases = @('VFX-001', 'VFX-002', 'VFX-003', 'VFX-004', 'VFX-012', 'ECS-002')
    $missingOrEmpty = @()
    foreach ($caseId in $requiredVfxCases) {
        foreach ($rendererMode in @('Forward', 'Forward+')) {
            $match = @($results | Where-Object {
                    $_.caseId -eq $caseId -and
                    $_.requestedRendererModeName -eq $rendererMode
                })
            if ($match.Count -ne 1 -or [int]$match[0].renderedSampleCount -le 0) {
                $missingOrEmpty += "$caseId/$rendererMode"
            }
        }
    }

    if ($failed.Count -gt 0) {
        $details = $failed | ForEach-Object {
            "$($_.caseId)/$($_.requestedRendererModeName): $($_.reason)"
        }
        throw "Rendering regression has $($failed.Count) non-passing result(s): $($details -join '; ')"
    }
    if ($missingOrEmpty.Count -gt 0) {
        throw "Mandatory VFX output did not produce target pixels: $($missingOrEmpty -join ', ')"
    }
    if ($null -ne $PlayerExitCode -and [int]$PlayerExitCode -ne 0) {
        throw "Windows Player returned exit code $PlayerExitCode despite saving a report."
    }

    [pscustomobject]@{
        RunId = $report.environment.runId
        ResultDirectory = $resolvedDirectory
        JsonPath = $jsonPath
        XmlPath = $xmlPath
        UnityVersion = $report.environment.unityVersion
        GraphicsApi = $report.environment.graphicsApi
        GraphicsDevice = $report.environment.graphicsDeviceName
        Total = $results.Count
        Passed = $results.Count - $failed.Count
        Failed = $failed.Count
        PlayerExitCode = $PlayerExitCode
    }
}

if ($PSCmdlet.ParameterSetName -eq 'Validate') {
    Test-OmniRenderingRegressionResult -Directory $ResultDirectory
    return
}

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$resolvedExecutable = (Resolve-Path -LiteralPath (Join-Path $repositoryRoot $ExecutablePath)).Path
$resolvedLogPath = Join-Path $repositoryRoot $LogPath
$logDirectory = Split-Path -Parent $resolvedLogPath
if (-not (Test-Path -LiteralPath $logDirectory)) {
    New-Item -ItemType Directory -Path $logDirectory | Out-Null
}

$resultRoot = Join-Path $env:USERPROFILE 'AppData/LocalLow/DefaultCompany/Omni/OmniRenderingRegression'
$startedAt = Get-Date

# VFX Graph does not submit its regular presentation output in Windows batch mode.
# Keep this as a visible graphics Player and let the autorun Scene quit it.
$player = Start-Process -FilePath $resolvedExecutable -ArgumentList @(
    '-logFile', $resolvedLogPath,
    '-screen-width', '1280',
    '-screen-height', '720',
    '-screen-fullscreen', '0'
) -PassThru

if (-not $player.WaitForExit($TimeoutSeconds * 1000)) {
    $player.Kill()
    throw "Windows rendering regression timed out after $TimeoutSeconds seconds."
}
$player.WaitForExit()
$exitCode = $player.ExitCode

$json = Get-ChildItem -LiteralPath $resultRoot -Filter 'rendering-regression.json' -File -Recurse |
    Where-Object { $_.LastWriteTime -ge $startedAt.AddSeconds(-5) } |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1
if ($null -eq $json) {
    throw "Windows Player did not save a new rendering regression report under $resultRoot. See $resolvedLogPath"
}

Test-OmniRenderingRegressionResult -Directory $json.DirectoryName -PlayerExitCode $exitCode
