param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$')]
    [string]$RunId,

    [ValidateRange(30, 1800)]
    [int]$TimeoutSecondsPerStep = 300,

    [switch]$PlanOnly,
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
$manifestPath = Join-Path $resultDirectory 'u08-acceptance.json'

$perspectiveScenarios = @(
    'upright-horizontal', 'upright-vertical', 'upright-diagonal',
    'upright-horizontal-w',
    'top-horizontal', 'top-vertical', 'top-diagonal',
    'bottom-horizontal', 'bottom-vertical', 'bottom-diagonal',
    'roll-horizontal', 'roll-vertical', 'roll-diagonal',
    'roll-horizontal-world',
    'top-horizontal-world', 'bottom-horizontal-world'
)
$modeScenarios = @(
    'orthographic-roll-horizontal',
    'orthographic-roll-vertical',
    'orthographic-roll-diagonal',
    '2d-horizontal', '2d-vertical', '2d-diagonal',
    'locked-horizontal', 'locked-vertical', 'locked-diagonal'
)
$stageDefinitions = @(
    [ordered]@{
        scene = 'S00_StandardPrimitive'
        openCommand = 'open-interaction-stage-s00'
        setupCommands = @()
        scenarios = @($perspectiveScenarios + $modeScenarios)
    },
    [ordered]@{
        scene = 'S02_LogicalFarRadial'
        openCommand = 'open-interaction-stage-s02'
        setupCommands = @('scene-brg-legacy')
        scenarios = @('roll-horizontal', 'top-horizontal-world')
    },
    [ordered]@{
        scene = 'S05_GalaxyRepresentativeBrg'
        openCommand = 'open-interaction-stage-s05'
        setupCommands = @('prepare-loaded-scene-brg-sidecars', 'scene-brg-batch')
        scenarios = @('roll-horizontal')
    },
    [ordered]@{
        scene = 'CameraCombinationVerification'
        openCommand = 'open-camera-combination-scene'
        setupCommands = @('scene-brg-legacy')
        scenarios = @('upright-horizontal-w')
    },
    [ordered]@{
        scene = 'Galaxy'
        openCommand = 'open-galaxy-scene'
        setupCommands = @('prepare-loaded-scene-brg-sidecars', 'scene-brg-batch')
        scenarios = @('roll-horizontal', 'upright-horizontal-w')
    }
)

if ($PlanOnly) {
    $stageDefinitions | ConvertTo-Json -Depth 6
    exit 0
}

$steps = [System.Collections.Generic.List[object]]::new()
$startedUtc = [DateTime]::UtcNow
$failure = $null
$restoreFailure = $null
$initialEditorState = $null
$initialBackendState = $null
$initialBackendMode = $null

function Invoke-EditorCommandResult {
    param([Parameter(Mandatory = $true)][string]$Command)

    return & $openEditorRunner `
        -Command $Command `
        -TimeoutSeconds $TimeoutSecondsPerStep `
        -PassThru
}

function Add-Step {
    param(
        [Parameter(Mandatory = $true)][string]$Kind,
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][bool]$Succeeded,
        [Parameter(Mandatory = $true)][DateTime]$Started,
        [Parameter(Mandatory = $true)][DateTime]$Finished,
        [string]$Evidence,
        [string]$ArtifactDirectory
    )

    $steps.Add([pscustomobject][ordered]@{
        sequence = $steps.Count
        kind = $Kind
        name = $Name
        succeeded = $Succeeded
        startedUtc = $Started.ToString('O')
        finishedUtc = $Finished.ToString('O')
        elapsedMilliseconds = [math]::Round(($Finished - $Started).TotalMilliseconds, 3)
        evidence = $Evidence
        artifactDirectory = $ArtifactDirectory
    })
}

function Invoke-RequiredEditorCommand {
    param([Parameter(Mandatory = $true)][string]$Command)

    $stepStarted = [DateTime]::UtcNow
    $result = Invoke-EditorCommandResult -Command $Command
    $stepFinished = [DateTime]::UtcNow
    $succeeded = $null -ne $result -and [bool]$result.Succeeded
    $body = if ($null -ne $result) { [string]$result.Body } else { '<no response>' }
    Add-Step -Kind 'editor-command' -Name $Command -Succeeded $succeeded `
        -Started $stepStarted -Finished $stepFinished -Evidence $body
    if (-not $succeeded) {
        throw "Unity command failed: $Command`n$body"
    }
    return $body
}

function Copy-U08Artifacts {
    param(
        [Parameter(Mandatory = $true)][string]$Evidence,
        [Parameter(Mandatory = $true)][string]$Scene,
        [Parameter(Mandatory = $true)][string]$Scenario
    )

    $captureMatch = [regex]::Match(
        $Evidence,
        'captures=(?<before>[^|\r\n]+)\|(?<after>[^\r\n]+)')
    if (-not $captureMatch.Success) {
        throw "U-08 response did not contain exact capture paths: $Scene/$Scenario"
    }

    $beforePath = $captureMatch.Groups['before'].Value.Trim()
    $afterPath = $captureMatch.Groups['after'].Value.Trim()
    if (-not (Test-Path -LiteralPath $beforePath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $afterPath -PathType Leaf)) {
        throw "U-08 capture files were not found: $beforePath | $afterPath"
    }

    $sourceDirectory = Split-Path -Parent $beforePath
    if (-not [string]::Equals(
            $sourceDirectory,
            (Split-Path -Parent $afterPath),
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "U-08 before/after captures came from different runs: $Scene/$Scenario"
    }

    $safeScene = $Scene -replace '[^A-Za-z0-9._-]', '_'
    $safeScenario = $Scenario -replace '[^A-Za-z0-9._-]', '_'
    $destination = Join-Path $resultDirectory "U08\$safeScene\$safeScenario"
    if (Test-Path -LiteralPath $destination) {
        throw "U-08 parent artifact destination already exists: $destination"
    }
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Get-ChildItem -LiteralPath $sourceDirectory -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $destination -Recurse -Force
    }
    return $destination
}

function Invoke-U08Scenario {
    param(
        [Parameter(Mandatory = $true)][string]$Scene,
        [Parameter(Mandatory = $true)][string]$Scenario
    )

    $command = "verify-sceneview:InteractionStageSpaceLookGpu.$Scenario"
    $stepStarted = [DateTime]::UtcNow
    $result = & $externalInputRunner `
        -Command $command `
        -TimeoutSeconds $TimeoutSecondsPerStep `
        -PassThru
    $stepFinished = [DateTime]::UtcNow
    $succeeded = $null -ne $result -and [bool]$result.Succeeded
    $body = if ($null -ne $result) { [string]$result.Body } else { '<no response>' }
    $artifactDirectory = $null
    if ($succeeded) {
        $artifactDirectory = Copy-U08Artifacts `
            -Evidence $body -Scene $Scene -Scenario $Scenario
    }
    Add-Step -Kind 'external-rmb' -Name "$Scene/$Scenario" -Succeeded $succeeded `
        -Started $stepStarted -Finished $stepFinished -Evidence $body `
        -ArtifactDirectory $artifactDirectory
    if (-not $succeeded) {
        throw "External U-08 input failed: $Scene/$Scenario`n$body"
    }
}

function Write-Manifest {
    param([bool]$Succeeded)

    $report = [ordered]@{
        schemaVersion = 1
        runId = $RunId
        generatedUtc = [DateTime]::UtcNow.ToString('O')
        startedUtc = $startedUtc.ToString('O')
        finishedUtc = [DateTime]::UtcNow.ToString('O')
        succeeded = $Succeeded
        gitHead = (& git -C $projectRoot rev-parse HEAD).Trim()
        unityVersion = (Get-Content -Raw -Encoding UTF8 `
            -LiteralPath (Join-Path $projectRoot 'ProjectSettings\ProjectVersion.txt')).Trim()
        initialEditorState = $initialEditorState
        initialBackendState = $initialBackendState
        failure = $failure
        restoreFailure = $restoreFailure
        steps = $steps
    }
    $report | ConvertTo-Json -Depth 10 |
        Set-Content -LiteralPath $manifestPath -Encoding UTF8
}

New-Item -ItemType Directory -Force -Path $resultDirectory | Out-Null
$succeeded = $false
try {
    $initialEditorResult = Invoke-EditorCommandResult -Command 'editor-state'
    if ($null -eq $initialEditorResult -or -not $initialEditorResult.Succeeded) {
        throw 'Could not read the initial Unity Editor state.'
    }
    $initialEditorState = [string]$initialEditorResult.Body
    if ($initialEditorState -notmatch 'scene=Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy\.unity' -or
        $initialEditorState -notmatch 'sceneDirty=False' -or
        $initialEditorState -notmatch 'isPlaying=False') {
        throw "U-08 acceptance must start from a clean, non-playing Galaxy scene: $initialEditorState"
    }

    $initialBackendResult = Invoke-EditorCommandResult -Command 'scene-brg-state'
    if ($null -eq $initialBackendResult -or -not $initialBackendResult.Succeeded) {
        throw 'Could not read the initial BRG backend state.'
    }
    $initialBackendState = [string]$initialBackendResult.Body
    if ($initialBackendState -match '^mode=([^,]+)') {
        $initialBackendMode = $Matches[1]
    } else {
        throw "Could not parse the initial BRG mode: $initialBackendState"
    }

    foreach ($stage in $stageDefinitions) {
        Invoke-RequiredEditorCommand -Command ([string]$stage.openCommand) | Out-Null
        foreach ($setupCommand in $stage.setupCommands) {
            Invoke-RequiredEditorCommand -Command ([string]$setupCommand) | Out-Null
        }
        foreach ($scenario in $stage.scenarios) {
            Invoke-U08Scenario -Scene ([string]$stage.scene) -Scenario ([string]$scenario)
        }
    }
    $succeeded = $true
} catch {
    $failure = $_.Exception.ToString() + [Environment]::NewLine + $_.ScriptStackTrace
} finally {
    try {
        $restoreOpen = Invoke-EditorCommandResult -Command 'open-galaxy-scene'
        if ($null -eq $restoreOpen -or -not $restoreOpen.Succeeded) {
            throw 'Could not restore the Galaxy scene.'
        }
        if ([string]::Equals(
                $initialBackendMode,
                'BatchRendererGroup',
                [StringComparison]::Ordinal)) {
            $restoreSidecars = Invoke-EditorCommandResult `
                -Command 'prepare-loaded-scene-brg-sidecars'
            if ($null -eq $restoreSidecars -or -not $restoreSidecars.Succeeded) {
                throw 'Could not restore Galaxy BRG sidecars.'
            }
            $restoreBackend = Invoke-EditorCommandResult -Command 'scene-brg-batch'
        } else {
            $restoreBackend = Invoke-EditorCommandResult -Command 'scene-brg-legacy'
        }
        if ($null -eq $restoreBackend -or -not $restoreBackend.Succeeded) {
            throw "Could not restore backend mode $initialBackendMode."
        }
    } catch {
        $restoreFailure = $_.Exception.ToString()
        $succeeded = $false
    }
    Write-Manifest -Succeeded $succeeded
}

if ($PassThru) {
    return [pscustomobject]@{
        RunId = $RunId
        Succeeded = $succeeded
        ResultPath = $manifestPath
        Failure = $failure
        RestoreFailure = $restoreFailure
        StepCount = $steps.Count
    }
}
if ($succeeded) { exit 0 }
exit 1
