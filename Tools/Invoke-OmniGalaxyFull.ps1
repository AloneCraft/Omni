param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$')]
    [string]$RunId,

    [ValidateRange(30, 1800)]
    [int]$TimeoutSecondsPerStep = 300,

    [switch]$PlanOnly,
    [switch]$PassThru,
    [switch]$SkipInteractionStages,
    [switch]$SkipU08,
    [switch]$SkipGalaxySceneView,
    [switch]$SkipGalaxyShowShot,
    [switch]$SkipLifecycle,
    [switch]$SkipEditorRegression,
    [switch]$SkipPlayerBuild,
    [switch]$SkipPlayerInput,
    [switch]$SkipPlayerPerformance,

    [string]$PlayerPath =
        'G:\Unity\6.5\Omni\Temp\OmniPerformance\Players\Galaxy\OmniPerformanceGalaxy.exe',

    [ValidateSet('standard', 'short', 'long')]
    [string[]]$ShowPresets = @('standard', 'short', 'long')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$projectRoot = Split-Path -Parent $PSScriptRoot
$openEditorRunner = Join-Path $PSScriptRoot 'Invoke-OmniOpenEditorCommand.ps1'
$externalInputRunner = Join-Path $PSScriptRoot 'Invoke-OmniGalaxyExternalInput.ps1'
$interactionRunner = Join-Path $PSScriptRoot 'Invoke-OmniInteractionStageAcceptance.ps1'
$u08Runner = Join-Path $PSScriptRoot 'Invoke-OmniGalaxyU08Acceptance.ps1'
$playerInputRunner = Join-Path $PSScriptRoot 'Invoke-OmniGalaxyPlayerInput.ps1'
$playerPerformanceRunner = Join-Path $PSScriptRoot 'Invoke-OmniGalaxyPerformance.ps1'
if ([string]::IsNullOrWhiteSpace($RunId)) {
    $RunId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-' +
        [Guid]::NewGuid().ToString('N').Substring(0, 8)
}

$resultDirectory = Join-Path $projectRoot "TestResults\GalaxyFull\$RunId"
$manifestPath = Join-Path $resultDirectory 'galaxy-full.json'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$galaxyShowPresets = @($ShowPresets)
$galaxyScenarios = @(
    [ordered]@{
        name = 'focus-selection-miss-outline'
        command = 'verify-sceneview:InteractionStageFocusGpu'
        artifactKind = 'focus'
    },
    [ordered]@{
        name = 'wheel-forward-back'
        command = 'verify-sceneview:GalaxyWheelGpu'
        artifactKind = 'wheel'
    },
    [ordered]@{
        name = 'logical-gizmo-roundtrip'
        command = 'verify-sceneview:InteractionStageGizmoGpu'
        artifactKind = 'gizmo'
    },
    [ordered]@{
        name = 'boundary-face-line-alignment'
        command = 'verify-sceneview:InteractionStageBoundaryGpu.GalaxyAlignment'
        artifactKind = 'boundary'
    }
)

if ($PlanOnly) {
    [ordered]@{
        runId = $RunId
        interactionStages = -not $SkipInteractionStages
        u08 = -not $SkipU08
        galaxySceneView = if ($SkipGalaxySceneView) { @() } else { $galaxyScenarios }
        galaxyShowShot = if ($SkipGalaxyShowShot) { @() } else { $galaxyShowPresets }
        lifecycle = -not $SkipLifecycle
        editorRegression = -not $SkipEditorRegression
        playerBuild = -not $SkipPlayerBuild
        playerInput = -not $SkipPlayerInput
        playerPerformance = -not $SkipPlayerPerformance
        playerPath = [IO.Path]::GetFullPath($PlayerPath)
        resultDirectory = $resultDirectory
    } | ConvertTo-Json -Depth 8
    return
}

$steps = [System.Collections.Generic.List[object]]::new()
$startedUtc = [DateTime]::UtcNow
$initialEditorState = $null
$initialBackendState = $null
$initialBackendMode = $null
$initialCullingState = $null
$initialUseCulling = $null
$failure = $null
$failureClass = $null
$restoreFailure = $null
$succeeded = $false
$resolvedPlayerPath = [IO.Path]::GetFullPath($PlayerPath)
$playerInputManifestPath = $null
$playerPerformanceManifestPath = $null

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

    return & $openEditorRunner -Command $Command `
        -TimeoutSeconds $TimeoutSecondsPerStep -PassThru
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

function Invoke-PlayerInputAcceptance {
    param([Parameter(Mandatory = $true)][string]$ExecutablePath)

    $stepStarted = [DateTime]::UtcNow
    $output = Join-Path $resultDirectory 'player-input'
    $result = & $playerInputRunner -PlayerPath $ExecutablePath `
        -OutputDirectory $output -TimeoutSeconds ([Math]::Min($TimeoutSecondsPerStep, 300))
    $stepFinished = [DateTime]::UtcNow
    $ok = $null -ne $result -and [bool]$result.Succeeded
    $script:playerInputManifestPath = if ($null -ne $result) {
        [string]$result.ResultPath
    } else {
        $null
    }
    Add-Step -Kind 'player-acceptance' -Name 'player-external-input' `
        -Succeeded $ok -Started $stepStarted -Finished $stepFinished `
        -Evidence $script:playerInputManifestPath -ArtifactDirectory $output
    if (-not $ok) {
        throw 'Galaxy Player external-input acceptance failed.'
    }
}

function Invoke-PlayerPerformanceAcceptance {
    param([Parameter(Mandatory = $true)][string]$ExecutablePath)

    $stepStarted = [DateTime]::UtcNow
    $output = Join-Path $resultDirectory 'player-performance'
    $result = & $playerPerformanceRunner -PlayerPath $ExecutablePath `
        -OutputDirectory $output -WarmupFrames 300 -SampleFrames 1000 `
        -TimeoutSeconds ([Math]::Min($TimeoutSecondsPerStep, 1800))
    $stepFinished = [DateTime]::UtcNow
    $ok = $null -ne $result -and [bool]$result.Succeeded
    $script:playerPerformanceManifestPath = if ($null -ne $result) {
        [string]$result.ResultPath
    } else {
        $null
    }
    $evidence = if ($ok) {
        '{0}; cpuP95={1:F3}ms; gpuP95={2:F3}ms; gc={3}' -f `
            $script:playerPerformanceManifestPath,
            [double]$result.CpuP95Ms,
            [double]$result.GpuP95Ms,
            [long]$result.GcTotalAllocationCount
    } else {
        $script:playerPerformanceManifestPath
    }
    Add-Step -Kind 'player-performance' -Name 'player-performance' `
        -Succeeded $ok -Started $stepStarted -Finished $stepFinished `
        -Evidence $evidence -ArtifactDirectory $output
    if (-not $ok) {
        throw 'Galaxy Player performance acceptance failed.'
    }
}

function Copy-FreshTree {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$Destination,
        [Parameter(Mandatory = $true)][DateTime]$NotBefore,
        [ValidateRange(1, 1000)][int]$MinimumFiles = 1
    )

    if (-not (Test-Path -LiteralPath $Source -PathType Container)) {
        throw "Verification artifact source was not found: $Source"
    }
    if (Test-Path -LiteralPath $Destination) {
        throw "Verification artifact destination already exists: $Destination"
    }

    $threshold = $NotBefore.ToUniversalTime().AddSeconds(-2)
    $sourceItem = Get-Item -LiteralPath $Source
    $files = @(Get-ChildItem -LiteralPath $Source -File -Recurse | Where-Object {
        $_.LastWriteTimeUtc -ge $threshold
    })
    if ($files.Count -lt $MinimumFiles) {
        throw "Verification produced too few same-step artifacts: " +
            "$Source ($($files.Count) < $MinimumFiles)"
    }

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($sourceItem.FullName.Length).TrimStart('\', '/')
        $target = Join-Path $Destination $relative
        $targetParent = Split-Path -Parent $target
        if (-not (Test-Path -LiteralPath $targetParent -PathType Container)) {
            New-Item -ItemType Directory -Force -Path $targetParent | Out-Null
        }
        Copy-Item -LiteralPath $file.FullName -Destination $target
    }
    return $Destination
}

function Copy-GalaxyScenarioArtifacts {
    param(
        [Parameter(Mandatory = $true)][string]$Kind,
        [Parameter(Mandatory = $true)][string]$Evidence,
        [Parameter(Mandatory = $true)][DateTime]$NotBefore,
        [Parameter(Mandatory = $true)][string]$Name
    )

    $destination = Join-Path $resultDirectory "GalaxySceneView\$Name"
    if ([string]::Equals($Kind, 'focus', [StringComparison]::Ordinal)) {
        return Copy-FreshTree `
            -Source (Join-Path $projectRoot 'Temp\InteractionStages') `
            -Destination $destination -NotBefore $NotBefore -MinimumFiles 3
    }
    if ([string]::Equals($Kind, 'wheel', [StringComparison]::Ordinal)) {
        return Copy-FreshTree `
            -Source (Join-Path $projectRoot 'Temp\GalaxyVerification') `
            -Destination $destination -NotBefore $NotBefore -MinimumFiles 4
    }
    if ([string]::Equals($Kind, 'boundary', [StringComparison]::Ordinal)) {
        return Copy-FreshTree `
            -Source (Join-Path $projectRoot `
                'Temp\InteractionStages\GalaxyBoundaryAlignmentGpu') `
            -Destination $destination -NotBefore $NotBefore -MinimumFiles 8
    }

    $reportMatch = [regex]::Match(
        $Evidence,
        'report=(?<path>[^,\r\n]+gizmo-gpu-report\.txt)')
    if (-not $reportMatch.Success) {
        throw 'Gizmo response did not contain its exact report path.'
    }
    $reportPath = $reportMatch.Groups['path'].Value.Trim()
    if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf)) {
        throw "Gizmo report was not found: $reportPath"
    }
    return Copy-FreshTree -Source (Split-Path -Parent $reportPath) `
        -Destination $destination -NotBefore $NotBefore -MinimumFiles 4
}

function Invoke-GalaxyScenario {
    param([Parameter(Mandatory = $true)]$Scenario)

    $stepStarted = [DateTime]::UtcNow
    $result = & $externalInputRunner -Command ([string]$Scenario.command) `
        -TimeoutSeconds $TimeoutSecondsPerStep -PassThru
    $stepFinished = [DateTime]::UtcNow
    $ok = $null -ne $result -and [bool]$result.Succeeded
    $body = if ($null -ne $result) { [string]$result.Body } else { '<no response>' }
    $artifactDirectory = $null
    if ($ok) {
        $artifactDirectory = Copy-GalaxyScenarioArtifacts `
            -Kind ([string]$Scenario.artifactKind) -Evidence $body `
            -NotBefore $stepStarted -Name ([string]$Scenario.name)
        [System.IO.File]::WriteAllText(
            (Join-Path $artifactDirectory 'evidence.txt'),
            $body,
            $utf8NoBom)
    }
    Add-Step -Kind 'external-input-gpu' -Name ([string]$Scenario.name) `
        -Succeeded $ok -Started $stepStarted -Finished $stepFinished `
        -Evidence $body -ArtifactDirectory $artifactDirectory
    if (-not $ok) {
        throw "Galaxy Scene View verification failed: $($Scenario.name)`n$body"
    }
}

function Invoke-GalaxyLifecycleScenario {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$Scenario
    )

    Invoke-GalaxyScenario -Scenario ([ordered]@{
        name = $Name
        command = 'verify-sceneview:' + $Scenario
        artifactKind = 'wheel'
    })
}

function Invoke-DomainReloadLifecycle {
    $stepStarted = [DateTime]::UtcNow
    $request = Invoke-EditorCommandResult -Command 'diagnostic-domain-reload'
    if ($null -eq $request -or -not [bool]$request.Succeeded) {
        throw 'Could not request the Galaxy lifecycle Domain Reload.'
    }
    $requestBody = [string]$request.Body
    $requestMatch = [regex]::Match(
        $requestBody,
        'requestedGeneration=(?<generation>\d+)')
    if (-not $requestMatch.Success) {
        throw "Domain Reload request did not expose its generation: $requestBody"
    }
    $expectedGeneration = [int]$requestMatch.Groups['generation'].Value

    $stateBody = $null
    $completed = $false
    for ($attempt = 0; $attempt -lt 5 -and -not $completed; $attempt++) {
        $state = Invoke-EditorCommandResult -Command 'diagnostic-domain-reload-state'
        if ($null -ne $state -and [bool]$state.Succeeded) {
            $stateBody = [string]$state.Body
            $completed =
                $stateBody -match "generation=$expectedGeneration(?:,|\s)" -and
                $stateBody -match 'completed=True'
        }
        if (-not $completed) {
            Start-Sleep -Milliseconds 500
        }
    }

    $stepFinished = [DateTime]::UtcNow
    Add-Step -Kind 'lifecycle' -Name 'domain-reload' -Succeeded $completed `
        -Started $stepStarted -Finished $stepFinished `
        -Evidence ($requestBody + [Environment]::NewLine + $stateBody)
    if (-not $completed) {
        throw "Domain Reload generation did not complete: expected=$expectedGeneration, " +
            "state=$stateBody"
    }
}

function Resolve-GalaxyArtifactPath {
    param([Parameter(Mandatory = $true)][string]$Path)

    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $projectRoot $Path))
}

function Wait-FreshGalaxyArtifact {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][DateTime]$NotBefore,
        [ValidateRange(1, 120)][int]$TimeoutSeconds = 30
    )

    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $threshold = $NotBefore.ToUniversalTime().AddSeconds(-2)
    while ([DateTime]::UtcNow -lt $deadline) {
        if (Test-Path -LiteralPath $Path -PathType Leaf) {
            $item = Get-Item -LiteralPath $Path
            if ($item.Length -gt 0 -and $item.LastWriteTimeUtc -ge $threshold) {
                return $item
            }
        }
        Start-Sleep -Milliseconds 100
    }
    throw "Timed out waiting for fresh Galaxy artifact: $Path"
}

function Get-GalaxyEvidenceSamples {
    param(
        [Parameter(Mandatory = $true)][string]$Evidence,
        [Parameter(Mandatory = $true)][string]$Preset
    )

    $sampleLines = @($Evidence -split '\r?\n' | Where-Object {
        $_ -match 'targetPixels='
    })
    if ($sampleLines.Count -eq 0) {
        throw "Galaxy $Preset evidence contains no target samples."
    }

    $samples = [System.Collections.Generic.List[object]]::new()
    foreach ($line in $sampleLines) {
        $match = [regex]::Match(
            $line,
            'targetPixels=(?<pixels>\d+)\s+targetMask=(?<mask>\S+)\s+' +
            'captionMain=(?<main>\S*)\s+captionSub=(?<sub>\S*)')
        if (-not $match.Success) {
            throw "Galaxy $Preset sample lacks target/caption evidence: $line"
        }
        $pixels = [int]$match.Groups['pixels'].Value
        if ($pixels -le 0) {
            throw "Galaxy $Preset sample has no target GPU pixels: $line"
        }
        $maskPath = Resolve-GalaxyArtifactPath -Path $match.Groups['mask'].Value
        if ($maskPath -notmatch '_target-id-mask\.png$') {
            throw "Galaxy $Preset sample has an invalid target mask path: $maskPath"
        }
        $imagePath = $maskPath -replace '_target-id-mask\.png$', '.png'
        $samples.Add([pscustomobject][ordered]@{
            pixels = $pixels
            maskPath = $maskPath
            imagePath = $imagePath
            captionMain = $match.Groups['main'].Value
            captionSub = $match.Groups['sub'].Value
            evidence = $line
        })
    }
    return $samples.ToArray()
}

function Save-GalaxyShowShotArtifacts {
    param(
        [Parameter(Mandatory = $true)][string]$Phase,
        [Parameter(Mandatory = $true)][string]$Preset,
        [Parameter(Mandatory = $true)][string]$Evidence,
        [Parameter(Mandatory = $true)][DateTime]$NotBefore
    )

    $samples = @(Get-GalaxyEvidenceSamples -Evidence $Evidence -Preset $Preset)
    $destination = Join-Path $resultDirectory "GalaxyShowShot\$Phase\$Preset"
    if (Test-Path -LiteralPath $destination) {
        throw "Galaxy Show/Shot artifact destination already exists: $destination"
    }
    New-Item -ItemType Directory -Force -Path $destination | Out-Null

    foreach ($sample in $samples) {
        Wait-FreshGalaxyArtifact -Path ([string]$sample.maskPath) `
            -NotBefore $NotBefore | Out-Null
        Wait-FreshGalaxyArtifact -Path ([string]$sample.imagePath) `
            -NotBefore $NotBefore | Out-Null
        Copy-Item -LiteralPath ([string]$sample.maskPath) `
            -Destination (Join-Path $destination `
                ([System.IO.Path]::GetFileName([string]$sample.maskPath)) )
        Copy-Item -LiteralPath ([string]$sample.imagePath) `
            -Destination (Join-Path $destination `
                ([System.IO.Path]::GetFileName([string]$sample.imagePath)) )
    }
    [System.IO.File]::WriteAllText(
        (Join-Path $destination 'evidence.txt'),
        $Evidence,
        $utf8NoBom)
    return [pscustomobject][ordered]@{
        Directory = $destination
        SampleCount = $samples.Count
    }
}

function Wait-GalaxyPlayResult {
    param(
        [Parameter(Mandatory = $true)][string]$Preset,
        [Parameter(Mandatory = $true)][DateTime]$NotBefore
    )

    $resultPath = Join-Path $projectRoot 'Temp\GalaxyVerification\result.txt'
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSecondsPerStep)
    $threshold = $NotBefore.ToUniversalTime().AddSeconds(-2)
    while ([DateTime]::UtcNow -lt $deadline) {
        if (Test-Path -LiteralPath $resultPath -PathType Leaf) {
            $item = Get-Item -LiteralPath $resultPath
            if ($item.Length -gt 0 -and $item.LastWriteTimeUtc -ge $threshold) {
                $body = Get-Content -Raw -Encoding UTF8 -LiteralPath $resultPath
                if ($body -notmatch "^preset=$([regex]::Escape($Preset))\s+status=完了(?:\r?\n|$)") {
                    throw "Galaxy Play $Preset did not complete successfully:`n$body"
                }
                return $body
            }
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Galaxy Play $Preset result timed out: $resultPath"
}

function Invoke-GalaxyStillShow {
    param([Parameter(Mandatory = $true)][string]$Preset)

    $stepStarted = [DateTime]::UtcNow
    $body = '<no response>'
    $artifactDirectory = $null
    try {
        $result = Invoke-EditorCommandResult -Command "verify-galaxy:$preset"
        $body = if ($null -ne $result) { [string]$result.Body } else { '<no response>' }
        if ($null -eq $result -or -not [bool]$result.Succeeded) {
            throw "Galaxy Edit $Preset failed:`n$body"
        }
        if ($body -notmatch "Galaxy stills: preset=$([regex]::Escape($Preset)), captured=(?<count>\d+)") {
            throw "Galaxy Edit $Preset returned an invalid summary:`n$body"
        }
        $expectedSampleCount = [int]$Matches['count']
        $artifacts = Save-GalaxyShowShotArtifacts -Phase 'Edit' `
            -Preset $Preset -Evidence $body -NotBefore $stepStarted
        if ($expectedSampleCount -ne [int]$artifacts.SampleCount) {
            throw "Galaxy Edit $Preset sample count mismatch: " +
                "$expectedSampleCount != $($artifacts.SampleCount)"
        }
        $artifactDirectory = [string]$artifacts.Directory
        $stepFinished = [DateTime]::UtcNow
        Add-Step -Kind 'GalaxyShowShot.Edit' -Name $Preset -Succeeded $true `
            -Started $stepStarted -Finished $stepFinished -Evidence $body `
            -ArtifactDirectory $artifactDirectory
    } catch {
        $stepFinished = [DateTime]::UtcNow
        Add-Step -Kind 'GalaxyShowShot.Edit' -Name $Preset -Succeeded $false `
            -Started $stepStarted -Finished $stepFinished `
            -Evidence ($body + [Environment]::NewLine + $_.Exception.Message) `
            -ArtifactDirectory $artifactDirectory
        throw
    }
}

function Invoke-GalaxyPlayShow {
    param([Parameter(Mandatory = $true)][string]$Preset)

    $stepStarted = [DateTime]::UtcNow
    $body = '<no response>'
    $artifactDirectory = $null
    try {
        $startResult = Invoke-EditorCommandResult -Command "play-galaxy:$preset"
        $startBody = if ($null -ne $startResult) {
            [string]$startResult.Body
        } else {
            '<no response>'
        }
        if ($null -eq $startResult -or -not [bool]$startResult.Succeeded) {
            throw "Galaxy Play $Preset could not start:`n$startBody"
        }
        $body = Wait-GalaxyPlayResult -Preset $Preset -NotBefore $stepStarted
        $artifacts = Save-GalaxyShowShotArtifacts -Phase 'Play' `
            -Preset $Preset -Evidence $body -NotBefore $stepStarted
        $artifactDirectory = [string]$artifacts.Directory
        $stepFinished = [DateTime]::UtcNow
        Add-Step -Kind 'GalaxyShowShot.Play' -Name $Preset -Succeeded $true `
            -Started $stepStarted -Finished $stepFinished -Evidence $body `
            -ArtifactDirectory $artifactDirectory
    } catch {
        $stepFinished = [DateTime]::UtcNow
        Add-Step -Kind 'GalaxyShowShot.Play' -Name $Preset -Succeeded $false `
            -Started $stepStarted -Finished $stepFinished `
            -Evidence ($body + [Environment]::NewLine + $_.Exception.Message) `
            -ArtifactDirectory $artifactDirectory
        throw
    }
}

function Classify-Failure {
    param([string]$Message)

    if ($Message -match 'response-file-missing|foreground|window|SendInput|' +
            'artifact source was not found|Timed out waiting for fresh Galaxy artifact') {
        return 'TEST_INFRA_FAILURE'
    }
    if ($Message -match 'out of memory|device lost|DXGI|environment') {
        return 'ENVIRONMENT_FAILURE'
    }
    return 'PRODUCT_FAILURE'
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
        acceptanceScope =
            'compile-editmode-interaction-stages-u08-galaxy-sceneview-' +
            'lifecycle-show-shot-edit-play-dx12-player-input-performance'
        requestedScope = [ordered]@{
            editorRegression = -not $SkipEditorRegression
            interactionStages = -not $SkipInteractionStages
            u08 = -not $SkipU08
            galaxySceneView = -not $SkipGalaxySceneView
            lifecycle = -not $SkipLifecycle
            galaxyShowShot = -not $SkipGalaxyShowShot
            playerBuild = -not $SkipPlayerBuild
            playerInput = -not $SkipPlayerInput
            playerPerformance = -not $SkipPlayerPerformance
        }
        gitHead = (& git -C $projectRoot rev-parse HEAD).Trim()
        unityVersion = (Get-Content -Raw -Encoding UTF8 `
            -LiteralPath (Join-Path $projectRoot 'ProjectSettings\ProjectVersion.txt')).Trim()
        initialEditorState = $initialEditorState
        initialBackendState = $initialBackendState
        initialCullingState = $initialCullingState
        failureClass = $failureClass
        failure = $failure
        restoreFailure = $restoreFailure
        steps = $steps
        childManifests = [ordered]@{
            interactionStages = Join-Path $resultDirectory 'interaction-stages.json'
            u08 = Join-Path $resultDirectory 'u08-acceptance.json'
            playerInput = $playerInputManifestPath
            playerPerformance = $playerPerformanceManifestPath
        }
    }
    [System.IO.File]::WriteAllText(
        $manifestPath,
        ($report | ConvertTo-Json -Depth 12),
        $utf8NoBom)
}

if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
    throw "Galaxy full run already exists: $manifestPath"
}
New-Item -ItemType Directory -Force -Path $resultDirectory | Out-Null

try {
    Invoke-RequiredEditorCommand -Command 'refresh' | Out-Null
    $initialEditorState = Invoke-RequiredEditorCommand -Command 'editor-state'
    if ($initialEditorState -notmatch 'scene=Assets/Scenes/Galaxy/Galaxy\.unity' -or
        $initialEditorState -notmatch 'sceneDirty=False' -or
        $initialEditorState -notmatch 'isPlaying=False' -or
        $initialEditorState -notmatch 'isCompiling=False' -or
        $initialEditorState -notmatch 'scriptCompilationFailed=False') {
        throw "verify-galaxy-full requires a clean, compiled, non-playing Galaxy scene: " +
            $initialEditorState
    }

    $initialBackendState = Invoke-RequiredEditorCommand -Command 'scene-brg-state'
    if ($initialBackendState -match '^mode=([^,]+)') {
        $initialBackendMode = $Matches[1]
    } else {
        throw "Could not parse initial BRG mode: $initialBackendState"
    }
    $initialCullingState = Invoke-RequiredEditorCommand -Command 'scene-culling-state'
    if ($initialCullingState -match '^useCulling=(True|False)$') {
        $initialUseCulling = [bool]::Parse($Matches[1])
    } else {
        throw "Could not parse initial culling state: $initialCullingState"
    }

    if (-not $SkipEditorRegression) {
        Invoke-RequiredEditorCommand `
            -Command 'run-galaxy-interaction-regression-tests' | Out-Null
        Invoke-RequiredEditorCommand -Command 'run-galaxy-tests' | Out-Null
        Invoke-RequiredEditorCommand -Command 'run-editmode-tests' | Out-Null
    }

    if (-not $SkipInteractionStages) {
        $phaseStarted = [DateTime]::UtcNow
        $child = & $interactionRunner -RunId $RunId `
            -TimeoutSecondsPerStep $TimeoutSecondsPerStep -PassThru
        $phaseFinished = [DateTime]::UtcNow
        $ok = $null -ne $child -and [bool]$child.Succeeded
        Add-Step -Kind 'child-acceptance' -Name 'interaction-stages' `
            -Succeeded $ok -Started $phaseStarted -Finished $phaseFinished `
            -Evidence ([string]$child.ManifestPath) `
            -ArtifactDirectory ([string]$child.ResultDirectory)
        if (-not $ok) {
            throw 'Interaction Stage child acceptance failed.'
        }
    }

    if (-not $SkipU08) {
        $phaseStarted = [DateTime]::UtcNow
        $child = & $u08Runner -RunId $RunId `
            -TimeoutSecondsPerStep $TimeoutSecondsPerStep -PassThru
        $phaseFinished = [DateTime]::UtcNow
        $ok = $null -ne $child -and [bool]$child.Succeeded
        Add-Step -Kind 'child-acceptance' -Name 'u08' `
            -Succeeded $ok -Started $phaseStarted -Finished $phaseFinished `
            -Evidence ([string]$child.ResultPath) -ArtifactDirectory $resultDirectory
        if (-not $ok) {
            throw 'U-08 child acceptance failed.'
        }
    }

    if (-not $SkipGalaxySceneView) {
        Invoke-RequiredEditorCommand -Command 'open-galaxy-scene' | Out-Null
        Invoke-RequiredEditorCommand -Command 'prepare-loaded-scene-brg-sidecars' | Out-Null
        Invoke-RequiredEditorCommand -Command 'scene-brg-batch' | Out-Null
        foreach ($scenario in $galaxyScenarios) {
            Invoke-GalaxyScenario -Scenario $scenario
        }
    }
    if (-not $SkipLifecycle) {
        Invoke-RequiredEditorCommand -Command 'open-galaxy-scene' | Out-Null
        Invoke-RequiredEditorCommand -Command 'scene-culling-on' | Out-Null

        Invoke-RequiredEditorCommand -Command 'scene-brg-legacy' | Out-Null
        Invoke-GalaxyLifecycleScenario -Name 'lifecycle-legacy' `
            -Scenario 'GalaxyWheelGpuLegacy'

        Invoke-RequiredEditorCommand -Command 'prepare-loaded-scene-brg-sidecars' | Out-Null
        Invoke-RequiredEditorCommand -Command 'scene-brg-batch' | Out-Null
        Invoke-GalaxyLifecycleScenario -Name 'lifecycle-brg' `
            -Scenario 'GalaxyWheelGpu'

        Invoke-RequiredEditorCommand -Command 'scene-culling-off' | Out-Null
        Invoke-GalaxyLifecycleScenario -Name 'lifecycle-culling-off' `
            -Scenario 'GalaxyWheelGpu'
        Invoke-RequiredEditorCommand -Command 'scene-culling-on' | Out-Null
        Invoke-GalaxyLifecycleScenario -Name 'lifecycle-culling-on' `
            -Scenario 'GalaxyWheelGpu'

        Invoke-RequiredEditorCommand -Command 'diagnostic-reload-active-scene' | Out-Null
        Invoke-RequiredEditorCommand -Command 'prepare-loaded-scene-brg-sidecars' | Out-Null
        Invoke-RequiredEditorCommand -Command 'scene-brg-batch' | Out-Null
        Invoke-GalaxyLifecycleScenario -Name 'lifecycle-scene-reload' `
            -Scenario 'GalaxyWheelGpu'

        Invoke-DomainReloadLifecycle
        Invoke-RequiredEditorCommand -Command 'open-galaxy-scene' | Out-Null
        Invoke-RequiredEditorCommand -Command 'prepare-loaded-scene-brg-sidecars' | Out-Null
        Invoke-RequiredEditorCommand -Command 'scene-brg-batch' | Out-Null
        Invoke-RequiredEditorCommand -Command 'scene-culling-on' | Out-Null
        Invoke-GalaxyLifecycleScenario -Name 'lifecycle-domain-reload' `
            -Scenario 'GalaxyWheelGpu'
    }
    if (-not $SkipGalaxyShowShot) {
        Invoke-RequiredEditorCommand -Command 'open-galaxy-scene' | Out-Null
        Invoke-RequiredEditorCommand -Command 'prepare-loaded-scene-brg-sidecars' | Out-Null
        Invoke-RequiredEditorCommand -Command 'scene-brg-batch' | Out-Null
        foreach ($preset in $galaxyShowPresets) {
            Invoke-GalaxyStillShow -Preset $preset
        }
        foreach ($preset in $galaxyShowPresets) {
            Invoke-GalaxyPlayShow -Preset $preset
        }
    }
    if (-not $SkipPlayerBuild) {
        $resolvedPlayerPath = Invoke-RequiredEditorCommand `
            -Command 'build-performance:Galaxy'
        $resolvedPlayerPath = [IO.Path]::GetFullPath($resolvedPlayerPath.Trim())
    }
    if ((-not $SkipPlayerInput -or -not $SkipPlayerPerformance) -and
        -not (Test-Path -LiteralPath $resolvedPlayerPath -PathType Leaf)) {
        throw "Galaxy Player is required but was not found: $resolvedPlayerPath"
    }
    if (-not $SkipPlayerInput) {
        Invoke-PlayerInputAcceptance -ExecutablePath $resolvedPlayerPath
    }
    if (-not $SkipPlayerPerformance) {
        Invoke-PlayerPerformanceAcceptance -ExecutablePath $resolvedPlayerPath
    }
    $succeeded = $true
} catch {
    $failure = $_.Exception.ToString() + [Environment]::NewLine + $_.ScriptStackTrace
    $failureClass = Classify-Failure -Message $failure
} finally {
    try {
        $restoreOpen = Invoke-EditorCommandResult -Command 'open-galaxy-scene'
        if ($null -eq $restoreOpen -or -not [bool]$restoreOpen.Succeeded) {
            throw 'Could not restore Galaxy scene.'
        }
        if ([string]::Equals(
                $initialBackendMode,
                'BatchRendererGroup',
                [StringComparison]::Ordinal)) {
            $restoreSidecars = Invoke-EditorCommandResult `
                -Command 'prepare-loaded-scene-brg-sidecars'
            if ($null -eq $restoreSidecars -or -not [bool]$restoreSidecars.Succeeded) {
                throw 'Could not restore Galaxy BRG sidecars.'
            }
            $restoreBackend = Invoke-EditorCommandResult -Command 'scene-brg-batch'
        } else {
            $restoreBackend = Invoke-EditorCommandResult -Command 'scene-brg-legacy'
        }
        if ($null -eq $restoreBackend -or -not [bool]$restoreBackend.Succeeded) {
            throw "Could not restore backend mode $initialBackendMode."
        }
        if ($null -ne $initialUseCulling) {
            $restoreCullingCommand = if ($initialUseCulling) {
                'scene-culling-on'
            } else {
                'scene-culling-off'
            }
            $restoreCulling = Invoke-EditorCommandResult -Command $restoreCullingCommand
            if ($null -eq $restoreCulling -or -not [bool]$restoreCulling.Succeeded) {
                throw "Could not restore culling state $initialUseCulling."
            }
        }
        $restoredState = Invoke-EditorCommandResult -Command 'editor-state'
        if ($null -eq $restoredState -or -not [bool]$restoredState.Succeeded -or
            ([string]$restoredState.Body) -notmatch
                'scene=Assets/Scenes/Galaxy/Galaxy\.unity' -or
            ([string]$restoredState.Body) -notmatch 'sceneDirty=False') {
            throw 'Galaxy workspace restoration could not be verified.'
        }
    } catch {
        $restoreFailure = $_.Exception.ToString()
        $succeeded = $false
    }
    Write-Manifest -Succeeded $succeeded
}

$result = [pscustomobject][ordered]@{
    RunId = $RunId
    Succeeded = $succeeded
    ManifestPath = $manifestPath
    ResultDirectory = $resultDirectory
    FailureClass = $failureClass
    Failure = $failure
    RestoreFailure = $restoreFailure
    StepCount = $steps.Count
}
if ($PassThru) {
    return $result
}
if (-not $succeeded) {
    throw "Galaxy full acceptance failed. Manifest: $manifestPath`n$failure"
}
$result | Format-List
