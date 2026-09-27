param(
    [string]$RunId = (Get-Date -Format 'yyyyMMdd-HHmmss'),
    [ValidateRange(1, 3)]
    [int]$Repetitions = 3,
    [int]$RendererScreenX = -1,
    [int]$RendererScreenY = -1,
    [int]$BackgroundScreenX = -1,
    [int]$BackgroundScreenY = -1,
    [string]$ConditionIds = '',
    [switch]$BuildPlayer
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$editorRunner = Join-Path $PSScriptRoot 'Invoke-OmniOpenEditorCommand.ps1'
$runDirectory = Join-Path $projectRoot (Join-Path 'TestResults/TerminalPerformance' $RunId)
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

if (-not ('OmniTerminalPerformanceNativeMethods' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class OmniTerminalPerformanceNativeMethods {
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X; public int Y; }
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point point);
}
'@
}

function Write-JsonFile([string]$Path, $Value) {
    $json = $Value | ConvertTo-Json -Depth 12
    [IO.File]::WriteAllText($Path, $json + [Environment]::NewLine, $utf8NoBom)
}

function Invoke-Editor([string]$Command, [int]$TimeoutSeconds = 180) {
    $result = & $editorRunner -Command $Command -TimeoutSeconds $TimeoutSeconds -PassThru
    if (-not $result.Succeeded) {
        throw "Editor command failed: $Command`n$($result.Body)"
    }
    return $result
}

function Get-WorkspaceFingerprint {
    $status = @(git -C $projectRoot status --porcelain=v1 --untracked-files=all)
    $files = @()
    foreach ($line in $status) {
        if ([string]::IsNullOrWhiteSpace($line) -or $line.Length -lt 4) { continue }
        $relative = $line.Substring(3).Trim('"')
        if ($relative.Contains(' -> ')) { $relative = $relative.Split(' -> ')[-1] }
        $full = Join-Path $projectRoot $relative
        $hash = if (Test-Path -LiteralPath $full -PathType Leaf) {
            (Get-FileHash -Algorithm SHA256 -LiteralPath $full).Hash
        } else { $null }
        $files += [ordered]@{ path = $relative; sha256 = $hash }
    }
    return [ordered]@{
        head = (git -C $projectRoot rev-parse HEAD).Trim()
        files = $files
    }
}

function Copy-ProfilerExports(
        [string]$CapturePath,
        [string]$Destination,
        [datetime]$NotBefore) {
    $stem = [IO.Path]::GetFileNameWithoutExtension($CapturePath)
    $sourceRoot = Join-Path $projectRoot 'Temp/OmniPerformance'
    $summary = Get-ChildItem -Path (Join-Path $sourceRoot ($stem + '-*-summary.json')) -File |
        Where-Object { $_.LastWriteTime -ge $NotBefore.AddSeconds(-2) } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if ($null -eq $summary) {
        throw "Expected timestamped Profiler export was not created for: $CapturePath"
    }

    $exportStem = $summary.Name.Substring(
        0, $summary.Name.Length - '-summary.json'.Length)
    foreach ($suffix in @('-summary.json','-frames.csv','-markers.csv','-allocations.csv')) {
        $source = Join-Path $sourceRoot ($exportStem + $suffix)
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "Profiler export set is incomplete: $source"
        }
        Copy-Item -LiteralPath $source -Destination $Destination -Force
    }
}

function Invoke-SceneViewCondition($Condition, [int]$Iteration) {
    $conditionDirectory = Join-Path $runDirectory ("{0}-r{1}" -f $Condition.id, $Iteration)
    [IO.Directory]::CreateDirectory($conditionDirectory) | Out-Null
    $shadingCommand = if ($Condition.radial) {
        'sceneview-comparison-radial-shading'
    } else { 'sceneview-comparison-standard-shading' }
    $overlayCommand = if ($Condition.overlay) {
        'navigator-overlay-on'
    } else { 'navigator-overlay-off' }
    $gridCommand = if ($Condition.grid) { 'grid-planes-on' } else { 'grid-planes-off' }
    Invoke-Editor $shadingCommand | Out-Null
    Invoke-Editor $overlayCommand | Out-Null
    Invoke-Editor $gridCommand | Out-Null
    if ($Condition.pointer -eq 'renderer') {
        if (-not [OmniTerminalPerformanceNativeMethods]::SetCursorPos(
                $RendererScreenX, $RendererScreenY)) {
            throw 'Could not place the OS cursor over the requested Renderer point.'
        }
    } elseif ($Condition.pointer -eq 'background') {
        if (-not [OmniTerminalPerformanceNativeMethods]::SetCursorPos(
                $BackgroundScreenX, $BackgroundScreenY)) {
            throw 'Could not place the OS cursor over the requested background point.'
        }
    }
    $capturePath = Join-Path $conditionDirectory ($Condition.id + '.data')
    if ($Condition.motion) {
        $command = 'capture-terminal-sceneview-profiler:{0}:{1}:{2}' -f `
            $Condition.radial.ToString().ToLowerInvariant(), `
            $Condition.suppressHover.ToString().ToLowerInvariant(), `
            $capturePath
    } else {
        $command = 'capture-sceneview-profiler-cpu-radial:{0}:{1}' -f `
            $Condition.radial.ToString().ToLowerInvariant(), $capturePath
    }
    Invoke-Editor $command | Out-Null
    $exportStarted = Get-Date
    Invoke-Editor ('export-profiler:' + $capturePath) 1200 | Out-Null
    Copy-ProfilerExports $capturePath $conditionDirectory $exportStarted
    Invoke-Editor ('capture-sceneview:' + (Join-Path $conditionDirectory 'condition.png')) | Out-Null
}

[IO.Directory]::CreateDirectory($runDirectory) | Out-Null
if ($RendererScreenX -lt 0 -or $RendererScreenY -lt 0 -or
    $BackgroundScreenX -lt 0 -or $BackgroundScreenY -lt 0) {
    throw 'Specify verified Scene canvas OS coordinates for RendererScreenX/Y and BackgroundScreenX/Y.'
}
$originalCursor = New-Object OmniTerminalPerformanceNativeMethods+Point
if (-not [OmniTerminalPerformanceNativeMethods]::GetCursorPos([ref]$originalCursor)) {
    throw 'Could not snapshot the OS cursor position.'
}
$initialFingerprint = Get-WorkspaceFingerprint
Write-JsonFile (Join-Path $runDirectory 'workspace-fingerprint.json') $initialFingerprint

$projectVersion = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $projectRoot 'ProjectSettings/ProjectVersion.txt')
$environment = [ordered]@{
    projectVersion = $projectVersion.Trim()
    packagesManifestSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $projectRoot 'Packages/manifest.json')).Hash
    computerName = $env:COMPUTERNAME
    os = [Environment]::OSVersion.VersionString
    processorCount = [Environment]::ProcessorCount
}
Write-JsonFile (Join-Path $runDirectory 'environment.json') $environment

$acceptancePath = Join-Path $runDirectory 'editor-state-before.json'
$conditions = @(
    [ordered]@{id='SV-01';radial=$false;overlay=$false;grid=$true;suppressHover=$false;motion=$true;pointer='renderer'},
    [ordered]@{id='SV-02';radial=$false;overlay=$true; grid=$true;suppressHover=$false;motion=$true;pointer='background'},
    [ordered]@{id='SV-03';radial=$false;overlay=$true; grid=$true;suppressHover=$false;motion=$true;pointer='renderer'},
    [ordered]@{id='SV-04';radial=$false;overlay=$true; grid=$true;suppressHover=$true; motion=$true;pointer='renderer'},
    [ordered]@{id='SV-05';radial=$false;overlay=$true; grid=$true;suppressHover=$false;motion=$false;pointer='renderer'},
    [ordered]@{id='SV-06';radial=$true; overlay=$true; grid=$true;suppressHover=$false;motion=$true;pointer='renderer'},
    [ordered]@{id='SV-07';radial=$false;overlay=$true; grid=$false;suppressHover=$false;motion=$true;pointer='renderer'}
)

if (-not [string]::IsNullOrWhiteSpace($ConditionIds)) {
    $requestedConditionIds = @($ConditionIds.Split(',') |
        ForEach-Object { $_.Trim() } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $knownConditionIds = @($conditions | ForEach-Object { $_.id })
    $unknownConditionIds = @($requestedConditionIds |
        Where-Object { $_ -notin $knownConditionIds })
    if ($unknownConditionIds.Count -gt 0) {
        throw ('Unknown Terminal condition ID(s): ' + ($unknownConditionIds -join ', '))
    }
    $conditions = @($conditions |
        Where-Object { $_.id -in $requestedConditionIds })
    if ($conditions.Count -eq 0) {
        throw 'ConditionIds did not select any Terminal performance condition.'
    }
}

$manifest = [ordered]@{
    schemaVersion = 1
    runId = $RunId
    scene = 'Assets/Scenes/Terminal/TerminalScene.unity'
    head = $initialFingerprint.head
    quality = 'PC High'
    sceneViewPixelRect = '1280x720 (must be verified in condition screenshots)'
    playerResolution = '1920x1080'
    vSyncCount = 0
    targetFrameRate = -1
    warmupFrames = 120
    sampleFrames = 600
    repetitions = $Repetitions
    order = 'forward, reverse, forward'
    conditions = $conditions
}
Write-JsonFile (Join-Path $runDirectory 'manifest.json') $manifest

try {
    $editorState = Invoke-Editor 'editor-state'
    if ($editorState.Body -notmatch 'isCompiling=False' -or
        $editorState.Body -notmatch 'scriptCompilationFailed=False') {
        throw "Editor is not quiescent: $($editorState.Body)"
    }
    $acceptance = Invoke-Editor 'acceptance-state'
    [IO.File]::WriteAllText($acceptancePath, $acceptance.Body, $utf8NoBom)
    $open = Invoke-Editor 'open-terminal-scene'
    if ($open.Body -match 'skipped:.*unsaved changes') {
        throw 'Terminal performance run refused because a loaded Scene has unsaved changes.'
    }

    for ($iteration = 1; $iteration -le $Repetitions; $iteration++) {
        $ordered = if ($iteration -eq 2) { @($conditions[($conditions.Count-1)..0]) } else { $conditions }
        foreach ($condition in $ordered) {
            Invoke-SceneViewCondition $condition $iteration
        }
    }

    if ($BuildPlayer) {
        $build = Invoke-Editor 'build-performance:Terminal'
        [IO.File]::WriteAllText((Join-Path $runDirectory 'player-build.txt'), $build.Body, $utf8NoBom)
    }

    $finalFingerprint = Get-WorkspaceFingerprint
    Write-JsonFile (Join-Path $runDirectory 'workspace-fingerprint-after.json') $finalFingerprint
    if (($initialFingerprint | ConvertTo-Json -Depth 12) -ne ($finalFingerprint | ConvertTo-Json -Depth 12)) {
        throw 'Workspace fingerprint changed during capture; the run is invalid.'
    }
    Write-JsonFile (Join-Path $runDirectory 'comparison.json') ([ordered]@{
        status = 'CAPTURED_PENDING_CAUSAL_ANALYSIS'
        acceptanceThresholds = [ordered]@{
            slowerThanBaseline = '1 ms and 15 percent'
            hoverRecovery = '80 percent'
            markerExplanation = '70 percent'
        }
    })
} finally {
    [OmniTerminalPerformanceNativeMethods]::SetCursorPos(
        $originalCursor.X, $originalCursor.Y) | Out-Null
    if (Test-Path -LiteralPath $acceptancePath -PathType Leaf) {
        Invoke-Editor ('restore-acceptance-state:' + $acceptancePath) | Out-Null
    }
}

Write-Host "Terminal performance evidence: $runDirectory"
