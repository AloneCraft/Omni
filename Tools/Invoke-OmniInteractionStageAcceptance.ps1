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
$manifestPath = Join-Path $resultDirectory 'interaction-stages.json'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$stageDefinitions = @(
    [ordered]@{
        scene = 'S00_StandardPrimitive'
        openCommand = 'open-interaction-stage-s00'
        setupCommands = @('scene-brg-legacy')
        scenario = 'InteractionStageFocusGpu'
        artifactKind = 'focus'
    },
    [ordered]@{
        scene = 'S01_LogicalNear'
        openCommand = 'open-interaction-stage-s01'
        setupCommands = @('scene-brg-legacy')
        scenario = 'InteractionStageFocusGpu'
        artifactKind = 'focus'
    },
    [ordered]@{
        scene = 'S02_LogicalFarRadial'
        openCommand = 'open-interaction-stage-s02'
        setupCommands = @('scene-brg-legacy')
        scenario = 'InteractionStageFocusGpu'
        artifactKind = 'focus'
    },
    [ordered]@{
        scene = 'S03_BoundaryComposition'
        openCommand = 'open-interaction-stage-s03'
        setupCommands = @('scene-brg-legacy')
        scenario = 'InteractionStageBoundaryGpu'
        artifactKind = 'boundary'
    },
    [ordered]@{
        scene = 'S04_CachedPopulation'
        openCommand = 'open-interaction-stage-s04'
        setupCommands = @('scene-brg-legacy')
        scenario = 'InteractionStageFocusGpu'
        artifactKind = 'focus'
    },
    [ordered]@{
        scene = 'S05_GalaxyRepresentativeBrg'
        openCommand = 'open-interaction-stage-s05'
        setupCommands = @(
            'prepare-loaded-scene-brg-sidecars',
            'scene-brg-batch'
        )
        scenario = 'InteractionStageFocusGpu'
        artifactKind = 'focus'
    }
)

if ($PlanOnly) {
    $stageDefinitions | ConvertTo-Json -Depth 6
    return
}

$steps = [System.Collections.Generic.List[object]]::new()
$startedUtc = [DateTime]::UtcNow
$initialEditorState = $null
$initialBackendState = $null
$initialBackendMode = $null
$failure = $null
$restoreFailure = $null
$succeeded = $false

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

function Invoke-EditorCommandResult {
    param([Parameter(Mandatory = $true)][string]$Command)

    return & $openEditorRunner `
        -Command $Command `
        -TimeoutSeconds $TimeoutSecondsPerStep `
        -PassThru
}

function Invoke-RequiredEditorCommand {
    param([Parameter(Mandatory = $true)][string]$Command)

    $stepStarted = [DateTime]::UtcNow
    $result = Invoke-EditorCommandResult -Command $Command
    $stepFinished = [DateTime]::UtcNow
    $ok = $null -ne $result -and [bool]$result.Succeeded
    $body = if ($null -ne $result) { [string]$result.Body } else { '<no response>' }
    Add-Step -Kind 'editor-command' -Name $Command -Succeeded $ok `
        -Started $stepStarted -Finished $stepFinished -Evidence $body
    if (-not $ok) {
        throw "Unity command failed: $Command`n$body"
    }
    return $body
}

function Assert-EditorReady {
    param([Parameter(Mandatory = $true)][string]$Context)

    $state = Invoke-RequiredEditorCommand -Command 'editor-state'
    if ($state -notmatch 'isPlaying=False' -or
        $state -notmatch 'isCompiling=False' -or
        $state -notmatch 'scriptCompilationFailed=False' -or
        $state -notmatch 'isUpdating=False' -or
        $state -notmatch 'sceneDirty=False') {
        throw "Unity Editor is not ready for $Context`: $state"
    }
    return $state
}

function Wait-ForStableEditorScene {
    param(
        [Parameter(Mandatory = $true)][string]$ExpectedScenePath,
        [ValidateRange(0.5, 10.0)][double]$StableSeconds = 2.0,
        [ValidateRange(1, 30)][int]$TimeoutSeconds = 6
    )

    $started = [DateTime]::UtcNow
    $deadline = $started.AddSeconds($TimeoutSeconds)
    $stableSince = $null
    $lastState = '<no state>'
    $expectedScenePattern =
        'scene=' + [regex]::Escape($ExpectedScenePath) + '(?:,|$)'
    while ([DateTime]::UtcNow -lt $deadline) {
        $result = Invoke-EditorCommandResult -Command 'editor-state'
        if ($null -eq $result -or -not [bool]$result.Succeeded) {
            $lastState = if ($null -ne $result) {
                [string]$result.Body
            } else {
                '<no response>'
            }
            $stableSince = $null
        } else {
            $lastState = [string]$result.Body
            if ($lastState -match 'scriptCompilationFailed=True') {
                throw "Unity script compilation failed while waiting for $($ExpectedScenePath): " +
                    $lastState
            }
            $ready =
                $lastState -match 'isPlaying=False' -and
                $lastState -match 'isCompiling=False' -and
                $lastState -match 'isUpdating=False' -and
                $lastState -match 'sceneDirty=False' -and
                $lastState -match $expectedScenePattern
            if ($ready) {
                if ($null -eq $stableSince) {
                    $stableSince = [DateTime]::UtcNow
                }
                if (([DateTime]::UtcNow - $stableSince).TotalSeconds -ge $StableSeconds) {
                    return [pscustomobject]@{
                        Succeeded = $true
                        Started = $started
                        Finished = [DateTime]::UtcNow
                        State = $lastState
                    }
                }
            } else {
                $stableSince = $null
            }
        }

        Start-Sleep -Milliseconds 250
    }

    return [pscustomobject]@{
        Succeeded = $false
        Started = $started
        Finished = [DateTime]::UtcNow
        State = $lastState
    }
}

function Copy-FocusArtifacts {
    param(
        [Parameter(Mandatory = $true)][string]$Evidence,
        [Parameter(Mandatory = $true)][string]$Scene,
        [Parameter(Mandatory = $true)][DateTime]$VerificationStarted
    )

    $captureMatch = [regex]::Match(
        $Evidence,
        '(?:^|, )capture=(?<path>[^,\r\n]+\.png)(?=,|\r?$)')
    $maskMatch = [regex]::Match(
        $Evidence,
        'targetMask=(?<path>[^\r\n]+_target-id-mask\.png)')
    if (-not $captureMatch.Success -or -not $maskMatch.Success) {
        throw "Focus response did not contain color and target ID mask paths: $Scene"
    }

    $capturePath = $captureMatch.Groups['path'].Value.Trim()
    $maskPath = $maskMatch.Groups['path'].Value.Trim()
    foreach ($path in @($capturePath, $maskPath)) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Focus artifact was not found: $path"
        }
        $item = Get-Item -LiteralPath $path
        if ($item.LastWriteTimeUtc -lt $VerificationStarted.ToUniversalTime().AddSeconds(-2)) {
            throw "Focus artifact predates this verification step: $path"
        }
    }

    $destination = Join-Path $resultDirectory "Stages\$Scene"
    if (Test-Path -LiteralPath $destination) {
        throw "Stage artifact destination already exists: $destination"
    }
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Copy-Item -LiteralPath $capturePath `
        -Destination (Join-Path $destination 'focus.png')
    Copy-Item -LiteralPath $maskPath `
        -Destination (Join-Path $destination 'target-id-mask.png')
    [System.IO.File]::WriteAllText(
        (Join-Path $destination 'evidence.txt'),
        $Evidence,
        $utf8NoBom)
    return $destination
}

function Copy-BoundaryArtifacts {
    param([Parameter(Mandatory = $true)][DateTime]$VerificationStarted)

    $source = Join-Path $projectRoot 'Temp\InteractionStages\BoundaryGpu'
    $reportPath = Join-Path $source 'report.txt'
    if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf)) {
        throw "Boundary GPU report was not found: $reportPath"
    }
    if ((Get-Item -LiteralPath $reportPath).LastWriteTimeUtc -lt
        $VerificationStarted.ToUniversalTime().AddSeconds(-2)) {
        throw "Boundary GPU report predates this verification step: $reportPath"
    }

    $files = @(Get-ChildItem -LiteralPath $source -File | Where-Object {
        $_.LastWriteTimeUtc -ge $VerificationStarted.ToUniversalTime().AddSeconds(-2)
    })
    if ($files.Count -lt 10) {
        throw "Boundary GPU produced too few same-step artifacts: $($files.Count)"
    }

    $destination = Join-Path $resultDirectory 'Stages\S03_BoundaryComposition'
    if (Test-Path -LiteralPath $destination) {
        throw "Stage artifact destination already exists: $destination"
    }
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    foreach ($file in $files) {
        Copy-Item -LiteralPath $file.FullName -Destination $destination
    }
    return $destination
}

function Invoke-StageVerification {
    param([Parameter(Mandatory = $true)]$Stage)

    $command = 'verify-sceneview:' + [string]$Stage.scenario
    $stepStarted = [DateTime]::UtcNow
    $result = & $externalInputRunner `
        -Command $command `
        -TimeoutSeconds $TimeoutSecondsPerStep `
        -PassThru
    $stepFinished = [DateTime]::UtcNow
    $ok = $null -ne $result -and [bool]$result.Succeeded
    $body = if ($null -ne $result) { [string]$result.Body } else { '<no response>' }
    $artifactDirectory = $null
    if ($ok) {
        if ([string]::Equals(
                [string]$Stage.artifactKind,
                'focus',
                [StringComparison]::Ordinal)) {
            $artifactDirectory = Copy-FocusArtifacts `
                -Evidence $body `
                -Scene ([string]$Stage.scene) `
                -VerificationStarted $stepStarted
        } else {
            $artifactDirectory = Copy-BoundaryArtifacts `
                -VerificationStarted $stepStarted
        }
    }
    Add-Step -Kind 'external-input-gpu' -Name ([string]$Stage.scene) `
        -Succeeded $ok -Started $stepStarted -Finished $stepFinished `
        -Evidence $body -ArtifactDirectory $artifactDirectory
    if (-not $ok) {
        throw "Stage verification failed: $($Stage.scene)`n$body"
    }
}

function Write-Manifest {
    param([Parameter(Mandatory = $true)][bool]$Succeeded)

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
    [System.IO.File]::WriteAllText(
        $manifestPath,
        ($report | ConvertTo-Json -Depth 10),
        $utf8NoBom)
}

New-Item -ItemType Directory -Force -Path $resultDirectory | Out-Null
try {
    $initialEditorState = Assert-EditorReady -Context 'Interaction Stage acceptance'
    if ($initialEditorState -notmatch
        'scene=Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy\.unity') {
        throw "Interaction Stage acceptance must start from Galaxy so it can restore " +
            "the user workspace exactly: $initialEditorState"
    }

    $initialBackendState = Invoke-RequiredEditorCommand -Command 'scene-brg-state'
    if ($initialBackendState -match '^mode=([^,]+)') {
        $initialBackendMode = $Matches[1]
    } else {
        throw "Could not parse initial BRG mode: $initialBackendState"
    }

    Invoke-RequiredEditorCommand -Command 'run-interaction-stage-tests' | Out-Null
    foreach ($stage in $stageDefinitions) {
        $expectedScenePath =
            'Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/' +
            [string]$stage.scene + '.unity'
        $stableScene = $null
        $sceneAttemptUsed = 0
        for ($sceneAttempt = 1; $sceneAttempt -le 2; $sceneAttempt++) {
            $sceneAttemptUsed = $sceneAttempt
            Invoke-RequiredEditorCommand -Command ([string]$stage.openCommand) | Out-Null
            foreach ($setupCommand in $stage.setupCommands) {
                Invoke-RequiredEditorCommand -Command ([string]$setupCommand) | Out-Null
            }
            $stableScene = Wait-ForStableEditorScene -ExpectedScenePath $expectedScenePath
            if ([bool]$stableScene.Succeeded) {
                break
            }
        }
        $sceneStable = $null -ne $stableScene -and [bool]$stableScene.Succeeded
        Add-Step -Kind 'verification-harness-scene-stability' -Name ([string]$stage.scene) -Succeeded $sceneStable -Started $stableScene.Started -Finished $stableScene.Finished -Evidence ("attempt=$sceneAttemptUsed; expected=$expectedScenePath; state=$($stableScene.State)")
        if (-not $sceneStable) {
            throw "Verification harness could not stabilize $expectedScenePath after " +
                "two bounded open attempts. Last state: $($stableScene.State)"
        }
        Invoke-StageVerification -Stage $stage
    }
    $succeeded = $true
} catch {
    $failure = $_.Exception.ToString() + [Environment]::NewLine + $_.ScriptStackTrace
} finally {
    try {
        $restoreOpen = Invoke-EditorCommandResult -Command 'open-galaxy-scene'
        if ($null -eq $restoreOpen -or -not $restoreOpen.Succeeded) {
            throw 'Could not restore Galaxy scene.'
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
            throw "Could not restore Backend mode $initialBackendMode."
        }
        $restoredState = Invoke-EditorCommandResult -Command 'editor-state'
        if ($null -eq $restoredState -or -not $restoredState.Succeeded -or
            ([string]$restoredState.Body) -notmatch
                'scene=Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy\.unity' -or
            ([string]$restoredState.Body) -notmatch 'sceneDirty=False') {
            throw 'Galaxy workspace restoration could not be verified.'
        }
    } catch {
        $restoreFailure = $_.Exception.ToString()
        $succeeded = $false
    }
    Write-Manifest -Succeeded $succeeded
}

if (-not $succeeded) {
    $failureDetail = if (-not [string]::IsNullOrWhiteSpace($failure)) {
        $failure
    } else {
        $restoreFailure
    }
    throw "Interaction Stage acceptance failed. Manifest: $manifestPath`n" +
        $failureDetail
}

$result = [pscustomobject][ordered]@{
    RunId = $RunId
    Succeeded = $true
    ManifestPath = $manifestPath
    ResultDirectory = $resultDirectory
    StepCount = $steps.Count
}
if ($PassThru) {
    return $result
}
$result | Format-List
