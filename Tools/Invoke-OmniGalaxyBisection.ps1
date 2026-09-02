param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$')]
    [string]$RunId,
    [int]$TimeoutSecondsPerProbe = 300,
    [switch]$PassThru
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$projectRoot = Split-Path -Parent $PSScriptRoot
$openEditorRunner = Join-Path $PSScriptRoot 'Invoke-OmniOpenEditorCommand.ps1'
$externalInputRunner = Join-Path $PSScriptRoot 'Invoke-OmniGalaxyExternalInput.ps1'
if ([string]::IsNullOrWhiteSpace($RunId)) {
    $RunId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-' +
        [Guid]::NewGuid().ToString('N').Substring(0, 8)
}
$resultDirectory = Join-Path $projectRoot "TestResults\GalaxyFull\$RunId"
$resultPath = Join-Path $resultDirectory 'bisection-results.json'

$levels = @(
    [ordered]@{ level = 0; scene = 'S05_GalaxyRepresentativeBrg'; command = 'open-interaction-stage-s05'; condition = 'representative BRG fixture' },
    [ordered]@{ level = 1; scene = 'S06_ActualGalaxyAssets'; command = 'open-galaxy-stage-s06'; condition = 'actual Galaxy Mesh/Material' },
    [ordered]@{ level = 2; scene = 'S07_DuplicateNameIslands'; command = 'open-galaxy-stage-s07'; condition = 'duplicate names and logical islands' },
    [ordered]@{ level = 3; scene = 'S08A_TransparentRingsOnly'; command = 'open-galaxy-stage-s08a'; condition = 'transparent rings only' },
    [ordered]@{ level = 4; scene = 'S08B_AmbientFlatBaseline'; command = 'open-galaxy-stage-s08b'; condition = 'ambient mode changed to Flat while default skybox remains' },
    [ordered]@{ level = 5; scene = 'S08Y_GalaxyKeyLightFlat'; command = 'open-galaxy-stage-s08y'; condition = 'exact Galaxy Key Light added' },
    [ordered]@{ level = 6; scene = 'S08Z_GalaxyKeyLightSkyboxFlat'; command = 'open-galaxy-stage-s08z'; condition = 'Galaxy skybox Material added after Key Light' },
    [ordered]@{ level = 7; scene = 'S08_TransparentRingAndSkybox'; command = 'open-galaxy-stage-s08'; condition = 'Galaxy ambient color applied' },
    [ordered]@{ level = 8; scene = 'S09A_GalaxyLineupOnly'; command = 'open-galaxy-stage-s09a'; condition = 'exact Galaxy Universe with Lineup only and auxiliary roots disabled' },
    [ordered]@{ level = 9; scene = 'S09B_GalaxyAllIslands'; command = 'open-galaxy-stage-s09b'; condition = 'all Galaxy islands active simultaneously' },
    [ordered]@{ level = 10; scene = 'S09C_GalaxyCameraVolume'; command = 'open-galaxy-stage-s09c'; condition = 'Main Camera and Global Volume enabled' },
    [ordered]@{ level = 11; scene = 'S09D_GalaxyCaptionCanvas'; command = 'open-galaxy-stage-s09d'; condition = 'Caption Canvas enabled' },
    [ordered]@{ level = 12; scene = 'S09_GalaxyHierarchyDirectorDisabled'; command = 'open-galaxy-stage-s09'; condition = 'Galaxy Audio and disabled Director root enabled' },
    [ordered]@{ level = 13; scene = 'S10_GalaxyCloneDirectorEnabled'; command = 'open-galaxy-stage-s10'; condition = 'Galaxy Director enabled' },
    [ordered]@{ level = 14; scene = 'Galaxy'; command = 'open-galaxy-scene'; condition = 'original scene path and scene-scoped manifest' }
)

$probes = [System.Collections.Generic.List[object]]::new()
$cache = @{}

function Invoke-OpenEditorCommand {
    param([Parameter(Mandatory = $true)][string]$Command)

    $result = & $openEditorRunner `
        -Command $Command `
        -TimeoutSeconds $TimeoutSecondsPerProbe `
        -PassThru
    if ($null -eq $result -or -not $result.Succeeded) {
        $body = if ($null -ne $result) { [string]$result.Body } else { '<no response>' }
        throw "Unity command failed: $Command`n$body"
    }
    return [string]$result.Body
}

function Invoke-OpenEditorCommandResult {
    param([Parameter(Mandatory = $true)][string]$Command)

    return & $openEditorRunner `
        -Command $Command `
        -TimeoutSeconds $TimeoutSecondsPerProbe `
        -PassThru
}

function Copy-FocusArtifact {
    param(
        [Parameter(Mandatory = $true)][string]$Evidence,
        [Parameter(Mandatory = $true)][string]$Scene
    )

    $captureMatch = [regex]::Match(
        $Evidence,
        '(?:^|, )capture=(?<path>[^,\r\n]+\.png)(?=,|\r?$)')
    if (-not $captureMatch.Success) {
        throw "Focus verification did not report a capture path: $Scene"
    }
    $sourcePath = $captureMatch.Groups['path'].Value.Trim()
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
        throw "Focus verification capture was not found: $sourcePath"
    }

    $safeScene = $Scene -replace '[^A-Za-z0-9._-]', '_'
    $destinationDirectory = Join-Path $resultDirectory "Focus\$safeScene"
    New-Item -ItemType Directory -Force -Path $destinationDirectory | Out-Null
    $destinationPath = Join-Path $destinationDirectory 'focus.png'
    Copy-Item -LiteralPath $sourcePath -Destination $destinationPath -Force
    return $destinationPath
}

function Invoke-LevelProbe {
    param([Parameter(Mandatory = $true)][int]$Level)

    Write-Host "[bisection] begin L$Level"

    $key = [string]$Level
    if ($cache.ContainsKey($key)) {
        return $cache[$key]
    }

    $definition = $levels[$Level]
    Write-Host "[bisection] open $($definition.scene)"
    $openEvidence = Invoke-OpenEditorCommand -Command ([string]$definition.command)
    $sidecarResult = Invoke-OpenEditorCommandResult -Command 'prepare-loaded-scene-brg-sidecars'
    $sidecarEvidence = if ($null -ne $sidecarResult) {
        [string]$sidecarResult.Body
    } else {
        '<no sidecar preparation response>'
    }
    if ($null -eq $sidecarResult -or -not $sidecarResult.Succeeded) {
        $failedProbe = [ordered]@{
            level = $Level
            scene = [string]$definition.scene
            condition = [string]$definition.condition
            passed = $false
            startedUtc = [DateTime]::UtcNow.ToString('O')
            finishedUtc = [DateTime]::UtcNow.ToString('O')
            elapsedMilliseconds = 0
            openEvidence = $openEvidence
            sidecarEvidence = $sidecarEvidence
            backendEvidence = '<not-started>'
            verificationEvidence = 'Product prerequisite failed before input: ' +
                $sidecarEvidence
            artifactPath = $null
        }
        $probes.Add([pscustomobject]$failedProbe)
        $cache[$key] = [pscustomobject]$failedProbe
        return $cache[$key]
    }
    $backendEvidence = Invoke-OpenEditorCommand -Command 'scene-brg-batch'
    $started = [DateTime]::UtcNow
    $verification = & $externalInputRunner `
        -Command 'verify-sceneview:InteractionStageFocusGpu' `
        -TimeoutSeconds $TimeoutSecondsPerProbe `
        -PassThru
    $finished = [DateTime]::UtcNow
    $succeeded = $null -ne $verification -and [bool]$verification.Succeeded
    $body = if ($null -ne $verification) {
        [string]$verification.Body
    } else {
        '<external input runner returned no result>'
    }
    $artifactPath = $null
    if ($succeeded) {
        try {
            $artifactPath = Copy-FocusArtifact `
                -Evidence $body -Scene ([string]$definition.scene)
        } catch {
            $succeeded = $false
            $body += [Environment]::NewLine +
                'Verification infrastructure failure: ' + $_.Exception.Message
        }
    }
    $probe = [ordered]@{
        level = $Level
        scene = [string]$definition.scene
        condition = [string]$definition.condition
        passed = $succeeded
        startedUtc = $started.ToString('O')
        finishedUtc = $finished.ToString('O')
        elapsedMilliseconds = [math]::Round(($finished - $started).TotalMilliseconds, 3)
        openEvidence = $openEvidence
        sidecarEvidence = $sidecarEvidence
        backendEvidence = $backendEvidence
        verificationEvidence = $body
        artifactPath = $artifactPath
    }
    $probes.Add([pscustomobject]$probe)
    $cache[$key] = [pscustomobject]$probe
    return $cache[$key]
}

New-Item -ItemType Directory -Force -Path $resultDirectory | Out-Null
$classification = 'unclassified'
$firstFailingLevel = $null
$introducedCondition = $null
$failure = $null
$baseline = $null
$galaxy = $null
$probe = $null

try {
    # 二分探索の端点を先に確定します。L0が失敗するならGalaxy固有差分ではありません。
    Write-Host "[bisection] invoking baseline"
    $baseline = & ${function:Invoke-LevelProbe} -Level 0
    Write-Host "[bisection] baseline returned: $($null -ne $baseline)"
    if (-not $baseline.passed) {
        $classification = 'common-layer-failure-at-or-before-s05'
        $firstFailingLevel = 0
        $introducedCondition = 'common F/projection/Picking/selection/outline layer at or before S05'
    } else {
        $lastLevel = $levels.Count - 1
        $galaxy = & ${function:Invoke-LevelProbe} -Level $lastLevel
        if ($galaxy.passed) {
            $classification = 'no-current-monotonic-failure'
        } else {
            $low = 0
            $high = $lastLevel
            while (($high - $low) -gt 1) {
                $mid = [int][math]::Floor(($low + $high) / 2.0)
                $probe = & ${function:Invoke-LevelProbe} -Level $mid
                if ($probe.passed) {
                    $low = $mid
                } else {
                    $high = $mid
                }
            }
            $classification = 'first-failing-cumulative-level-isolated'
            $firstFailingLevel = $high
            $introducedCondition = [string]$levels[$high].condition
        }
    }
} catch {
    $classification = 'verification-infrastructure-failure'
    $failure = $_.Exception.ToString() + [Environment]::NewLine + $_.ScriptStackTrace
}

$report = [ordered]@{
    schemaVersion = 2
    runId = $RunId
    generatedUtc = [DateTime]::UtcNow.ToString('O')
    method = 'cumulative binary search'
    classification = $classification
    firstFailingLevel = $firstFailingLevel
    introducedCondition = $introducedCondition
    failure = $failure
    probes = $probes
}
$report | ConvertTo-Json -Depth 8 |
    Set-Content -LiteralPath $resultPath -Encoding UTF8

if ($PassThru) {
    [pscustomobject]@{
        RunId = $RunId
        Classification = $classification
        FirstFailingLevel = $firstFailingLevel
        IntroducedCondition = $introducedCondition
        ResultPath = $resultPath
        Probes = $probes
    }
} else {
    "Galaxy cumulative bisection: $classification"
    if ($null -ne $firstFailingLevel) {
        "first failing level: L$firstFailingLevel ($introducedCondition)"
    }
    "evidence: $resultPath"
}

if ($classification -eq 'no-current-monotonic-failure') { exit 0 }
exit 1
