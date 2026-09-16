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

    # 既定値はこのプロジェクト（$PSScriptRoot の親）を基準に解決します。別プロジェクトの Player を
    # 誤って検証しないよう、6.5 系の固定パスへは戻しません（-PlayerPath で明示指定すれば上書きできます）。
    [string]$PlayerPath =
        (Join-Path (Split-Path -Parent $PSScriptRoot) 'Temp\OmniPerformance\Players\Galaxy\OmniPerformanceGalaxy.exe'),

    # 既定値は ProjectSettings/ProjectVersion.txt の m_EditorVersion から Unity Hub のインストール先を
    # 動的に解決します。旧バージョンの Editor でこのプロジェクトを開くと Library が壊れるため、
    # 解決できない・インストールが見つからない場合は既定値を古いバージョンへ静かに戻さず、
    # 明示エラーで停止します（-UnityPath で明示指定すれば回避できます）。
    [string]$UnityPath = $(& {
        $__projectRoot = Split-Path -Parent $PSScriptRoot
        $__versionFile = Join-Path $__projectRoot 'ProjectSettings\ProjectVersion.txt'
        $__versionText = Get-Content -Raw -Encoding UTF8 -LiteralPath $__versionFile
        if ($__versionText -notmatch 'm_EditorVersion:\s*(\S+)') {
            throw "infrastructure: m_EditorVersion not found in $__versionFile. Pass -UnityPath explicitly."
        }
        $__version = $Matches[1]
        $__candidate = Join-Path 'C:\Program Files\Unity\Hub\Editor' (Join-Path $__version 'Editor\Unity.exe')
        if (-not (Test-Path -LiteralPath $__candidate -PathType Leaf)) {
            throw ("infrastructure: Unity Editor $__version (from ProjectVersion.txt) was not found at " +
                "$__candidate. Install it via Unity Hub or pass -UnityPath explicitly.")
        }
        $__candidate
    }),

    [ValidatePattern('^[0-9a-fA-F]{7,40}$')]
    [string]$BaselineCommit = '202eacc',

    [ValidateRange(60, 3600)]
    [int]$DedicatedBuildTimeoutSeconds = 1800,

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
        unityPath = [IO.Path]::GetFullPath($UnityPath)
        baselineCommit = $BaselineCommit
        baselineWorktree = Join-Path (Split-Path -Parent $projectRoot) ('Omni-baseline-' + $RunId)
        dedicatedBuildTimeoutSeconds = $DedicatedBuildTimeoutSeconds
        noAutoRetry = $true
        requiresExclusiveSession = $true
        resultDirectory = $resultDirectory
    } | ConvertTo-Json -Depth 8
    return
}

$steps = [System.Collections.Generic.List[object]]::new()
$startedUtc = [DateTime]::UtcNow
$initialEditorState = $null
$initialAcceptanceState = $null
$initialAcceptanceStatePath = Join-Path $resultDirectory 'initial-editor-state.json'
$restoreAcceptanceResult = $null
$baselineWorktreePath = Join-Path (Split-Path -Parent $projectRoot) ('Omni-baseline-' + $RunId)
$baselinePlayerPath = $null
$candidatePlayerPath = $null
$baselinePerformanceManifestPath = $null
$candidatePerformanceManifestPath = $null
$performanceComparisonPath = $null
$exclusiveSessionVerified = $false
# no-auto-retry: 一つのRunIdで失敗を確定し、同じ入力を自動再実行しません。
$noAutoRetry = $true
$failure = $null
$failureClass = $null
$restoreFailure = $null
$succeeded = $false
$resolvedPlayerPath = [IO.Path]::GetFullPath($PlayerPath)
$playerInputManifestPath = $null
$playerPerformanceManifestPath = $null

if (-not ('OmniGalaxyFull.NativeWindow' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace OmniGalaxyFull
{
    [StructLayout(LayoutKind.Sequential)]
    public struct NativePoint
    {
        public int X;
        public int Y;
    }

    public static class NativeWindow
    {
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out NativePoint point);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr handle);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int x, int y);
    }
}
'@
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

function Get-UnityEditorProcesses {
    return @(Get-Process -Name 'Unity' -ErrorAction SilentlyContinue | Where-Object {
        [Int64]$_.MainWindowHandle -ne 0
    })
}

function Capture-InitialAcceptanceState {
    $body = Invoke-RequiredEditorCommand -Command 'acceptance-state'
    try {
        $state = $body | ConvertFrom-Json
    } catch {
        throw "infrastructure: acceptance-state JSON could not be parsed: $($_.Exception.Message)"
    }
    if ($null -eq $state -or [string]::IsNullOrWhiteSpace([string]$state.activeScenePath)) {
        throw 'requires-exclusive-session: active-scene-missing'
    }

    $foregroundHandle = [OmniGalaxyFull.NativeWindow]::GetForegroundWindow()
    $cursor = New-Object OmniGalaxyFull.NativePoint
    $cursorCaptured = [OmniGalaxyFull.NativeWindow]::GetCursorPos([ref]$cursor)
    $state | Add-Member -NotePropertyName foregroundWindowHandle `
        -NotePropertyValue ([Int64]$foregroundHandle.ToInt64()) -Force
    $state | Add-Member -NotePropertyName hasForegroundWindow `
        -NotePropertyValue ([Int64]$foregroundHandle.ToInt64() -ne 0) -Force
    $state | Add-Member -NotePropertyName hasCursorPosition `
        -NotePropertyValue ([bool]$cursorCaptured) -Force
    $state | Add-Member -NotePropertyName cursorX `
        -NotePropertyValue ([int]$cursor.X) -Force
    $state | Add-Member -NotePropertyName cursorY `
        -NotePropertyValue ([int]$cursor.Y) -Force

    [System.IO.File]::WriteAllText(
        $initialAcceptanceStatePath,
        ($state | ConvertTo-Json -Depth 20),
        $utf8NoBom)
    $script:initialAcceptanceState = $state
    $script:initialEditorState = $body
    return $state
}

function Assert-ExclusiveAcceptanceSession {
    param([Parameter(Mandatory = $true)][string]$Phase)

    $editors = @(Get-UnityEditorProcesses)
    if ($editors.Count -gt 1) {
        throw "requires-exclusive-session: multiple-unity-editors during $Phase"
    }

    $activeTestRequestPath = Join-Path $projectRoot 'Temp\OmniOpenEditorAutomation\active-test-request.txt'
    if (Test-Path -LiteralPath $activeTestRequestPath -PathType Leaf) {
        throw "requires-exclusive-session: active-test-request during $Phase"
    }

    if ($null -ne $initialAcceptanceState) {
        if ([bool]$initialAcceptanceState.activeSceneDirty) {
            throw "requires-exclusive-session: scene-dirty during $Phase"
        }
        if ([bool]$initialAcceptanceState.isCompiling -or
            [bool]$initialAcceptanceState.isUpdating) {
            throw "requires-exclusive-session: editor-busy during $Phase"
        }
    }
    $script:exclusiveSessionVerified = $true
}

function Ensure-EditorReadyForAcceptance {
    if ($initialEditorState -notmatch 'scriptCompilationFailed=False') {
        throw 'requires-exclusive-session: script-compilation-failed'
    }
    if ([bool]$initialAcceptanceState.isCompiling -or
        [bool]$initialAcceptanceState.isUpdating) {
        throw 'requires-exclusive-session: editor-busy'
    }
    if ([bool]$initialAcceptanceState.activeSceneDirty) {
        throw 'requires-exclusive-session: scene-dirty'
    }

    if ([bool]$initialAcceptanceState.isPlaying) {
        Invoke-RequiredEditorCommand -Command 'exit-playmode' | Out-Null
        $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSecondsPerStep)
        while ([DateTime]::UtcNow -lt $deadline) {
            $state = Invoke-EditorCommandResult -Command 'editor-state'
            if ($null -ne $state -and [bool]$state.Succeeded -and
                ([string]$state.Body) -match 'isPlaying=False') {
                break
            }
            Start-Sleep -Milliseconds 250
        }
        $afterExit = Invoke-RequiredEditorCommand -Command 'editor-state'
        if ($afterExit -notmatch 'isPlaying=False') {
            throw 'requires-exclusive-session: play-mode-did-not-exit'
        }
    }
}

function Wait-EditorCompilationReady {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSecondsPerStep)
    $lastState = '<no response>'
    while ([DateTime]::UtcNow -lt $deadline) {
        $state = Invoke-EditorCommandResult -Command 'editor-state'
        if ($null -ne $state -and [bool]$state.Succeeded) {
            $lastState = [string]$state.Body
            if ($lastState -match 'isCompiling=False' -and
                $lastState -match 'isUpdating=False' -and
                $lastState -match 'scriptCompilationFailed=False') {
                return $lastState
            }
        }
        Start-Sleep -Milliseconds 500
    }
    throw "requires-exclusive-session: Editor did not reach a clean compile state: $lastState"
}

function Restore-ForegroundAndCursor {
    if ($null -eq $initialAcceptanceState) {
        return
    }

    $handleValue = [Int64]$initialAcceptanceState.foregroundWindowHandle
    if ($handleValue -ne 0) {
        $handle = [IntPtr]::new($handleValue)
        [void][OmniGalaxyFull.NativeWindow]::SetForegroundWindow($handle)
    }
    if ([bool]$initialAcceptanceState.hasCursorPosition) {
        [void][OmniGalaxyFull.NativeWindow]::SetCursorPos(
            [int]$initialAcceptanceState.cursorX,
            [int]$initialAcceptanceState.cursorY)
    }

    $foregroundRestored = $handleValue -eq 0
    if (-not $foregroundRestored) {
        $currentHandle = [OmniGalaxyFull.NativeWindow]::GetForegroundWindow()
        $foregroundRestored = $currentHandle.ToInt64() -eq $handleValue
    }
    $cursorRestored = $true
    if ([bool]$initialAcceptanceState.hasCursorPosition) {
        $currentCursor = New-Object OmniGalaxyFull.NativePoint
        $cursorCaptured = [OmniGalaxyFull.NativeWindow]::GetCursorPos([ref]$currentCursor)
        $cursorRestored = $cursorCaptured -and
            $currentCursor.X -eq [int]$initialAcceptanceState.cursorX -and
            $currentCursor.Y -eq [int]$initialAcceptanceState.cursorY
    }
    if (-not $foregroundRestored -or -not $cursorRestored) {
        throw 'infrastructure: foreground/cursor restoration could not be verified'
    }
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

function Invoke-GalaxyPlayerPerformanceAcceptance {
    param(
        [Parameter(Mandatory = $true)][string]$ExecutablePath,
        [Parameter(Mandatory = $true)][ValidateSet('baseline', 'candidate')]
        [string]$Label
    )

    $stepStarted = [DateTime]::UtcNow
    $output = Join-Path $resultDirectory "player-performance\$Label"
    $result = & $playerPerformanceRunner -PlayerPath $ExecutablePath `
        -OutputDirectory $output -WarmupFrames 300 -SampleFrames 1000 `
        -TimeoutSeconds ([Math]::Min($TimeoutSecondsPerStep, 1800))
    $stepFinished = [DateTime]::UtcNow
    $ok = $null -ne $result -and [bool]$result.Succeeded
    $manifestPath = if ($null -ne $result) {
        [string]$result.ResultPath
    } else {
        $null
    }
    if ([string]::Equals($Label, 'baseline', [StringComparison]::Ordinal)) {
        $script:baselinePerformanceManifestPath = $manifestPath
    } else {
        $script:candidatePerformanceManifestPath = $manifestPath
        $script:playerPerformanceManifestPath = $manifestPath
    }
    $evidence = if ($ok) {
        '{0}; cpuP95={1:F3}ms; gpuP95={2:F3}ms; gc={3}' -f `
            $manifestPath,
            [double]$result.CpuP95Ms,
            [double]$result.GpuP95Ms,
            [long]$result.GcTotalAllocationCount
    } else {
        $manifestPath
    }
    Add-Step -Kind 'player-performance' -Name "player-performance:$Label" `
        -Succeeded $ok -Started $stepStarted -Finished $stepFinished `
        -Evidence $evidence -ArtifactDirectory $output
    if (-not $ok) {
        throw "Galaxy Player performance acceptance failed: $Label"
    }
    if ([string]::IsNullOrWhiteSpace([string]$result.ComparisonPath) -or
        -not (Test-Path -LiteralPath ([string]$result.ComparisonPath) -PathType Leaf)) {
        throw "Galaxy Player performance comparison artifact is missing: $Label"
    }
    return $result
}

function Get-LogTail {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return '<no Unity build log>'
    }
    return ((Get-Content -Encoding UTF8 -LiteralPath $Path -Tail 80) -join [Environment]::NewLine)
}

function Assert-FreshGalaxyPlayer {
    param(
        [Parameter(Mandatory = $true)][string]$ExecutablePath,
        [Parameter(Mandatory = $true)][DateTime]$NotBefore,
        [Parameter(Mandatory = $true)][ValidateSet('baseline', 'candidate')]
        [string]$Label,
        [Parameter(Mandatory = $true)][string]$ProjectPath,
        [Parameter(Mandatory = $true)][string]$Commit
    )

    $path = [IO.Path]::GetFullPath($ExecutablePath)
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "infrastructure: $Label Player executable was not produced: $path"
    }
    $item = Get-Item -LiteralPath $path
    if ($item.Length -le 0 -or
        $item.LastWriteTimeUtc -lt $NotBefore.ToUniversalTime().AddSeconds(-2)) {
        throw "infrastructure: $Label Player executable is stale or empty: $path"
    }

    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant()
    $buildManifestPath = Join-Path $resultDirectory "$Label-build.json"
    [ordered]@{
        schemaVersion = 1
        label = $Label
        projectPath = $ProjectPath
        commit = $Commit
        executablePath = $path
        sha256 = $hash
        length = [long]$item.Length
        lastWriteTimeUtc = $item.LastWriteTimeUtc.ToString('O')
        builtNotBeforeUtc = $NotBefore.ToUniversalTime().ToString('O')
        stalePlayerExcluded = $true
        noAutoRetry = $noAutoRetry
    } | ConvertTo-Json -Depth 8 | Set-Content -Encoding UTF8 -LiteralPath $buildManifestPath

    return [pscustomobject][ordered]@{
        Label = $Label
        ExecutablePath = $path
        Sha256 = $hash
        ManifestPath = $buildManifestPath
    }
}

function Initialize-BaselineWorktree {
    if (Test-Path -LiteralPath $baselineWorktreePath) {
        throw "requires-exclusive-session: baseline-worktree already exists: $baselineWorktreePath"
    }

    $gitOutput = @(& git -C $projectRoot worktree add --detach `
        $baselineWorktreePath $BaselineCommit 2>&1)
    if ($LASTEXITCODE -ne 0) {
        throw "infrastructure: baseline-worktree creation failed for ${BaselineCommit}: " +
            ($gitOutput -join [Environment]::NewLine)
    }

    $metadataPath = Join-Path $resultDirectory 'baseline-worktree.json'
    [ordered]@{
        schemaVersion = 1
        kind = 'baseline-worktree'
        commit = $BaselineCommit
        path = $baselineWorktreePath
        gitOutput = $gitOutput -join [Environment]::NewLine
        noAutoRetry = $noAutoRetry
    } | ConvertTo-Json -Depth 8 | Set-Content -Encoding UTF8 -LiteralPath $metadataPath
}

function Invoke-DedicatedGalaxyBuild {
    param(
        [Parameter(Mandatory = $true)][ValidateSet('baseline')][string]$Label,
        [Parameter(Mandatory = $true)][string]$ProjectPath,
        [Parameter(Mandatory = $true)][string]$Commit
    )

    Assert-ExclusiveAcceptanceSession -Phase "$Label-build"
    if (-not (Test-Path -LiteralPath $UnityPath -PathType Leaf)) {
        throw "environment: Unity executable was not found: $UnityPath"
    }

    $outputDirectory = Join-Path $resultDirectory "player-build\$Label"
    if (Test-Path -LiteralPath $outputDirectory) {
        throw "infrastructure: $Label Player build output already exists: $outputDirectory"
    }
    New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
    $logPath = Join-Path $outputDirectory 'Unity-build.log'
    $buildStarted = [DateTime]::UtcNow
    $arguments = @(
        '-batchmode',
        '-quit',
        '-projectPath', $ProjectPath,
        '-executeMethod',
        'Omni.Editor.Performance.OmniPerformancePlayerBuilder.BuildFromCommandLine',
        '-omni-benchmark-scene', 'Galaxy',
        '-omni-performance-build-output', $outputDirectory,
        '-buildTarget', 'StandaloneWindows64',
        '-logFile', $logPath)
    $builder = $null
    try {
        $builder = Start-Process -FilePath $UnityPath -ArgumentList $arguments `
            -PassThru -WindowStyle Hidden
        $deadline = [DateTime]::UtcNow.AddSeconds($DedicatedBuildTimeoutSeconds)
        while (-not $builder.HasExited -and [DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 500
            $builder.Refresh()
        }
        if (-not $builder.HasExited) {
            $diagnostic = Get-LogTail -Path $logPath
            throw "infrastructure: $Label dedicated build timeout after " +
                "$DedicatedBuildTimeoutSeconds seconds; " +
                "variant/sidecar/shader diagnostics: $diagnostic"
        }
        if ($builder.ExitCode -ne 0) {
            $diagnostic = Get-LogTail -Path $logPath
            throw "infrastructure: $Label dedicated build failed with exit code " +
                "$($builder.ExitCode); variant/sidecar/shader diagnostics: $diagnostic"
        }

        $executable = Join-Path $outputDirectory 'OmniPerformanceGalaxy.exe'
        $artifact = Assert-FreshGalaxyPlayer -ExecutablePath $executable `
            -NotBefore $buildStarted -Label $Label -ProjectPath $ProjectPath -Commit $Commit
        $script:baselinePlayerPath = $artifact.ExecutablePath
        return $artifact
    } finally {
        # Stop-Process対象はこの関数が起動した専用Builderだけです。
        if ($null -ne $builder -and -not $builder.HasExited) {
            Stop-Process -Id $builder.Id -Force
        }
    }
}

function Invoke-CandidateGalaxyBuild {
    param([Parameter(Mandatory = $true)][string]$RequestedPlayerPath)

    Assert-ExclusiveAcceptanceSession -Phase 'candidate-build'
    Invoke-RequiredEditorCommand -Command 'open-galaxy-scene' | Out-Null
    Invoke-RequiredEditorCommand -Command 'prepare-loaded-scene-brg-sidecars' | Out-Null
    Invoke-RequiredEditorCommand -Command 'scene-brg-batch' | Out-Null

    $buildStarted = [DateTime]::UtcNow
    $body = Invoke-RequiredEditorCommand -Command 'build-performance:Galaxy'
    $pathText = $body.Trim()
    if ($pathText -notmatch '(?i)\.exe$') {
        $pathText = @($body -split '\r?\n' | Where-Object {
            $_.Trim() -match '(?i)\.exe$'
        } | Select-Object -Last 1)[0]
    }
    if ([string]::IsNullOrWhiteSpace([string]$pathText)) {
        throw "infrastructure: candidate build did not return an executable path: $body"
    }

    $artifact = Assert-FreshGalaxyPlayer -ExecutablePath $pathText.Trim() `
        -NotBefore $buildStarted -Label 'candidate' -ProjectPath $projectRoot `
        -Commit ((& git -C $projectRoot rev-parse HEAD).Trim())
    $script:candidatePlayerPath = $artifact.ExecutablePath
    $script:resolvedPlayerPath = $artifact.ExecutablePath
    return $artifact
}

function Invoke-GalaxyPerformanceComparison {
    param(
        [Parameter(Mandatory = $true)][string]$BaselineComparisonPath,
        [Parameter(Mandatory = $true)][string]$CandidateComparisonPath
    )

    $stepStarted = [DateTime]::UtcNow
    $command = 'validate-galaxy-benchmark:' +
        [IO.Path]::GetFullPath($BaselineComparisonPath) + '|' +
        [IO.Path]::GetFullPath($CandidateComparisonPath)
    $result = Invoke-EditorCommandResult -Command $command
    $body = if ($null -ne $result) { [string]$result.Body } else { '<no response>' }
    $ok = $null -ne $result -and [bool]$result.Succeeded
    $comparison = $null
    if ($ok) {
        try {
            $comparison = $body | ConvertFrom-Json
            $ok = $null -ne $comparison -and [bool]$comparison.passed
        } catch {
            $ok = $false
            $body += [Environment]::NewLine + $_.Exception.Message
        }
    }
    $comparisonPath = Join-Path $resultDirectory 'performance-comparison.json'
    [ordered]@{
        schemaVersion = 1
        validator = 'OmniGalaxyPerformanceComparison'
        baseline = [IO.Path]::GetFullPath($BaselineComparisonPath)
        candidate = [IO.Path]::GetFullPath($CandidateComparisonPath)
        sampleFrameRule = 'exact-1000'
        passed = $ok
        result = $comparison
        evidence = $body
    } | ConvertTo-Json -Depth 12 | Set-Content -Encoding UTF8 -LiteralPath $comparisonPath
    $stepFinished = [DateTime]::UtcNow
    Add-Step -Kind 'player-performance-comparison' `
        -Name 'performance-comparison:baseline-vs-candidate' -Succeeded $ok `
        -Started $stepStarted -Finished $stepFinished -Evidence $body `
        -ArtifactDirectory $resultDirectory
    if (-not $ok) {
        throw "Galaxy baseline/candidate performance comparison failed: $body"
    }
    $script:performanceComparisonPath = $comparisonPath
    return $comparison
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

function Test-AcceptanceStateEquivalent {
    param(
        [Parameter(Mandatory = $true)]$Expected,
        [Parameter(Mandatory = $true)]$Actual
    )

    $scalarProperties = @(
        'activeScenePath',
        'activeSceneDirty',
        'sceneViewOrthographic',
        'sceneViewIn2D',
        'sceneViewRotationLocked',
        'navigatorOverlayVisible',
        'renderingMode',
        'brgEnabled',
        'cullingEnabled',
        'qualityName',
        'graphicsDeviceType',
        'useDefaultGraphicsApis',
        'isPlaying')
    foreach ($property in $scalarProperties) {
        if ([string]$Expected.$property -ne [string]$Actual.$property) {
            return $false
        }
    }

    $arrayProperties = @(
        'selectionGlobalObjectIds',
        'graphicsApis',
        'logicalSceneViewPivotX',
        'logicalSceneViewPivotY',
        'logicalSceneViewPivotZ')
    foreach ($property in $arrayProperties) {
        if ((@($Expected.$property) -join ',') -ne (@($Actual.$property) -join ',')) {
            return $false
        }
    }

    $expectedPivot = $Expected.sceneViewPivot
    $actualPivot = $Actual.sceneViewPivot
    if ($null -eq $expectedPivot -or $null -eq $actualPivot -or
        [math]::Abs([double]$expectedPivot.x - [double]$actualPivot.x) -gt 0.001 -or
        [math]::Abs([double]$expectedPivot.y - [double]$actualPivot.y) -gt 0.001 -or
        [math]::Abs([double]$expectedPivot.z - [double]$actualPivot.z) -gt 0.001) {
        return $false
    }
    if ([math]::Abs([double]$Expected.sceneViewSize -
            [double]$Actual.sceneViewSize) -gt 0.001) {
        return $false
    }
    foreach ($component in @('x', 'y', 'z', 'w')) {
        if ([math]::Abs([double]$Expected.sceneViewRotation.$component -
                [double]$Actual.sceneViewRotation.$component) -gt 0.001) {
            return $false
        }
    }
    return $true
}

function Ensure-EditorExitedPlayModeForRestore {
    $state = Invoke-EditorCommandResult -Command 'editor-state'
    if ($null -eq $state -or -not [bool]$state.Succeeded) {
        throw 'infrastructure: could not inspect Editor Play state before restoration.'
    }
    if ([string]$state.Body -notmatch 'isPlaying=True') {
        return
    }

    $exit = Invoke-EditorCommandResult -Command 'exit-playmode'
    if ($null -eq $exit -or -not [bool]$exit.Succeeded) {
        throw 'requires-exclusive-session: could not request Play Mode exit for restoration.'
    }
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSecondsPerStep)
    while ([DateTime]::UtcNow -lt $deadline) {
        $poll = Invoke-EditorCommandResult -Command 'editor-state'
        if ($null -ne $poll -and [bool]$poll.Succeeded -and
            ([string]$poll.Body) -match 'isPlaying=False') {
            return
        }
        Start-Sleep -Milliseconds 250
    }
    throw 'requires-exclusive-session: Play Mode did not exit before restoration.'
}

function Classify-Failure {
    param([string]$Message)

    if ($Message -match 'requires-exclusive-session|scene-dirty|multiple-unity-editors|' +
            'play-mode-did-not-exit') {
        return 'requires-exclusive-session'
    }
    if ($Message -match 'out of memory|device lost|DXGI|environment:|graphicsDevice|' +
            'Direct3D12|IL2CPP module|GPU driver') {
        return 'environment'
    }
    if ($Message -match 'response-file-missing|foreground|window|SendInput|' +
            'artifact source was not found|Timed out waiting for fresh Galaxy artifact|' +
            'infrastructure:|timed out|process failed|build failed') {
        return 'infrastructure'
    }
    return 'product'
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
        acceptanceContract = [ordered]@{
            baselineCommit = $BaselineCommit
            baselineWorktree = $baselineWorktreePath
            candidateProject = $projectRoot
            buildTarget = 'StandaloneWindows64'
            configuration = 'Development'
            scriptingBackend = 'IL2CPP'
            graphicsApi = 'Direct3D12-only'
            resolution = '1920x1080'
            performanceWarmupFrames = 300
            performanceSampleFrames = 1000
            performanceSampleRule = 'exact-1000'
            noAutoRetry = $noAutoRetry
            requiresExclusiveSession = $true
        }
        gitHead = (& git -C $projectRoot rev-parse HEAD).Trim()
        unityVersion = (Get-Content -Raw -Encoding UTF8 `
            -LiteralPath (Join-Path $projectRoot 'ProjectSettings\ProjectVersion.txt')).Trim()
        initialEditorState = $initialEditorState
        initialAcceptanceStatePath = $initialAcceptanceStatePath
        initialAcceptanceState = $initialAcceptanceState
        restoreAcceptanceResult = $restoreAcceptanceResult
        foregroundCursorRestored = $null -eq $restoreFailure
        exclusiveSessionVerified = $exclusiveSessionVerified
        baselineWorktreePath = $baselineWorktreePath
        baselinePlayerPath = $baselinePlayerPath
        candidatePlayerPath = $candidatePlayerPath
        baselinePerformanceManifestPath = $baselinePerformanceManifestPath
        candidatePerformanceManifestPath = $candidatePerformanceManifestPath
        performanceComparisonPath = $performanceComparisonPath
        failureClass = $failureClass
        failure = $failure
        restoreFailure = $restoreFailure
        steps = $steps
        childManifests = [ordered]@{
            interactionStages = Join-Path $resultDirectory 'interaction-stages.json'
            u08 = Join-Path $resultDirectory 'u08-acceptance.json'
            playerInput = $playerInputManifestPath
            playerPerformance = $playerPerformanceManifestPath
            baselineWorktree = Join-Path $resultDirectory 'baseline-worktree.json'
            baselineBuild = Join-Path $resultDirectory 'baseline-build.json'
            candidateBuild = Join-Path $resultDirectory 'candidate-build.json'
            baselinePerformance = $baselinePerformanceManifestPath
            candidatePerformance = $candidatePerformanceManifestPath
            performanceComparison = $performanceComparisonPath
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
    $initialAcceptanceState = Capture-InitialAcceptanceState
    Invoke-RequiredEditorCommand -Command 'refresh' | Out-Null
    $initialEditorState = Wait-EditorCompilationReady
    Ensure-EditorReadyForAcceptance
    Assert-ExclusiveAcceptanceSession -Phase 'initialization'

    if (-not $SkipEditorRegression) {
        Invoke-RequiredEditorCommand `
            -Command 'run-galaxy-acceptance-contract-tests' | Out-Null
        Invoke-RequiredEditorCommand `
            -Command 'run-shader-pipeline-validator-tests' | Out-Null
        Invoke-RequiredEditorCommand `
            -Command 'run-tmp-brg-regression-tests' | Out-Null
        Invoke-RequiredEditorCommand `
            -Command 'run-camera-combination-regression-tests' | Out-Null
        Invoke-RequiredEditorCommand `
            -Command 'run-scene-brg-editmode-tests' | Out-Null
        Invoke-RequiredEditorCommand `
            -Command 'run-brg-material-resolver-test' | Out-Null
        Invoke-RequiredEditorCommand `
            -Command 'run-galaxy-intermediate-scene-tests' | Out-Null
        Invoke-RequiredEditorCommand `
            -Command 'run-galaxy-interaction-regression-tests' | Out-Null
        Invoke-RequiredEditorCommand -Command 'run-galaxy-tests' | Out-Null
    }

    if (-not $SkipInteractionStages) {
        Invoke-RequiredEditorCommand -Command 'open-galaxy-scene' | Out-Null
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
        Invoke-RequiredEditorCommand -Command 'scene-brg-state' | Out-Null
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
        Assert-ExclusiveAcceptanceSession -Phase 'player-build'
        if (-not $SkipPlayerPerformance) {
            Initialize-BaselineWorktree
            $baselineArtifact = Invoke-DedicatedGalaxyBuild -Label 'baseline' `
                -ProjectPath $baselineWorktreePath -Commit $BaselineCommit
            $baselinePlayerPath = $baselineArtifact.ExecutablePath
        }
        $candidateArtifact = Invoke-CandidateGalaxyBuild `
            -RequestedPlayerPath $PlayerPath
        $candidatePlayerPath = $candidateArtifact.ExecutablePath
        $resolvedPlayerPath = $candidatePlayerPath
    } elseif ((-not $SkipPlayerInput) -or (-not $SkipPlayerPerformance)) {
        throw 'infrastructure: full acceptance cannot skip the Candidate Player build '
            + 'when Player input or performance is requested.'
    }

    if (-not $SkipPlayerPerformance) {
        if ([string]::IsNullOrWhiteSpace([string]$baselinePlayerPath) -or
            [string]::IsNullOrWhiteSpace([string]$candidatePlayerPath)) {
            throw 'infrastructure: baseline and candidate Players are both required for '
                + 'OmniGalaxyPerformanceComparison.'
        }
        Assert-ExclusiveAcceptanceSession -Phase 'player-performance-baseline'
        $baselinePerformance = Invoke-GalaxyPlayerPerformanceAcceptance `
            -ExecutablePath $baselinePlayerPath -Label 'baseline'
        Assert-ExclusiveAcceptanceSession -Phase 'player-performance-candidate'
        $candidatePerformance = Invoke-GalaxyPlayerPerformanceAcceptance `
            -ExecutablePath $candidatePlayerPath -Label 'candidate'
        Invoke-GalaxyPerformanceComparison `
            -BaselineComparisonPath ([string]$baselinePerformance.ComparisonPath) `
            -CandidateComparisonPath ([string]$candidatePerformance.ComparisonPath) | Out-Null
    }

    # Invoke-PlayerPerformanceAcceptance: 実Playerの性能ゲートを完了した後にだけ、全回帰を許可します。
    if (-not $SkipPlayerInput) {
        Assert-ExclusiveAcceptanceSession -Phase 'player-external-input'
        Invoke-PlayerInputAcceptance -ExecutablePath $candidatePlayerPath
    }

    if (-not $SkipEditorRegression) {
        # 全EditMode回帰は受入ゲートをすべて通過した最後に一度だけ実行します。
        Invoke-RequiredEditorCommand -Command 'run-editmode-tests' | Out-Null
    }
    $succeeded = $true
} catch {
    $failure = $_.Exception.ToString() + [Environment]::NewLine + $_.ScriptStackTrace
    $failureClass = Classify-Failure -Message $failure
} finally {
    try {
        if (-not (Test-Path -LiteralPath $initialAcceptanceStatePath -PathType Leaf)) {
            throw 'infrastructure: initial-editor-state.json was not captured; restoration skipped.'
        }

        Ensure-EditorExitedPlayModeForRestore
        $restoreCommand = 'restore-acceptance-state:' +
            [IO.Path]::GetFullPath($initialAcceptanceStatePath)
        $restoreResponse = Invoke-EditorCommandResult -Command $restoreCommand
        $restoreBody = if ($null -ne $restoreResponse) {
            [string]$restoreResponse.Body
        } else {
            '<no response>'
        }
        if ($null -eq $restoreResponse -or -not [bool]$restoreResponse.Succeeded) {
            throw "infrastructure: acceptance state restore command failed: $restoreBody"
        }
        try {
            $restoredState = $restoreBody | ConvertFrom-Json
        } catch {
            throw "infrastructure: restored acceptance state JSON could not be parsed: " +
                $_.Exception.Message
        }
        if ($null -eq $restoredState) {
            throw 'infrastructure: restored acceptance state was empty.'
        }
        $restoreAcceptanceResult = $restoredState
        $restorationEvidence = [ordered]@{
            expected = $initialAcceptanceState
            actual = $restoredState
            editorCommand = $restoreCommand
        }
        [System.IO.File]::WriteAllText(
            (Join-Path $resultDirectory 'restore-acceptance-state.json'),
            ($restorationEvidence | ConvertTo-Json -Depth 20),
            $utf8NoBom)
        if (-not (Test-AcceptanceStateEquivalent `
                -Expected $initialAcceptanceState -Actual $restoredState)) {
            throw 'infrastructure: acceptance state restoration verification failed.'
        }
        Restore-ForegroundAndCursor
    } catch {
        $restoreFailure = $_.Exception.ToString()
        if ($null -eq $failure) {
            $failure = $restoreFailure
        }
        if ([string]::IsNullOrWhiteSpace([string]$failureClass)) {
            $failureClass = Classify-Failure -Message $restoreFailure
        }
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
