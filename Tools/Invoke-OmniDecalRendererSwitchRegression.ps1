[CmdletBinding(DefaultParameterSetName = 'Live')]
param(
    [Parameter(ParameterSetName = 'Live')][int]$TimeoutSeconds = 45,
    [Parameter(Mandatory, ParameterSetName = 'Replay')][string[]]$ReplayCapture
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$bridge = Join-Path $PSScriptRoot 'Invoke-OmniOpenEditorCommand.ps1'
$examples = 'Assets/Developer/Verification/Core/Examples'
$destination = Join-Path $project ('TestResults/DecalRendererSwitch/' +
    [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $destination)
$results = [System.Collections.Generic.List[object]]::new()

function Send-BridgeCommand([string]$Command) {
    $response = & $bridge -Command $Command -TimeoutSeconds $TimeoutSeconds -PassThru
    $response | ConvertTo-Json -Depth 5 -Compress | Add-Content -LiteralPath "$destination/commands.jsonl" -Encoding UTF8
    return $response
}

function Invoke-Bridge([string]$Command) {
    $response = Send-BridgeCommand $Command
    if (!$response.Succeeded) {
        throw "$Command failed. $($response.Body)"
    }
    return $response.Body
}

function Get-EditorState([switch]$AllowPlayMode) {
    $response = Send-BridgeCommand 'observation-preconditions'
    $playModeOnly = $response.Outcome -eq 'Unavailable' -and
        @($response.Reasons).Count -eq 1 -and $response.Reasons[0] -eq 'PlayModeActive'
    if (!$response.Succeeded -and !($AllowPlayMode -and $playModeOnly)) {
        throw $response.Body
    }
    return (($response.Body -replace '(?s)^.*?(?=\{)', '') | ConvertFrom-Json).environment
}

function Open-Example([string]$Name) {
    $null = Invoke-Bridge "open-scene-single:$examples/$Name.unity"
}

function Find-Capture([string]$Body, [string]$Scene) {
    return [regex]::Match($Body, ('[A-Za-z]:[\\/][^\r\n]*[\\/]' + [regex]::Escape($Scene) +
        '[\\/]Capture-\d{8}-\d{6}(?:-[0-9a-f]{32})?')).Value
}

function Get-CaptureRenderer([string]$Capture) {
    if (!$Capture) { throw 'Missing comparison capture.' }
    $projection = Get-Content -LiteralPath "$Capture/depth-projections.txt" | Select-Object -First 1
    $renderer = [regex]::Match($projection, '\brenderer=(\S+)').Groups[1].Value
    if (!$renderer) { throw "Missing Renderer evidence. $Capture" }
    return $renderer
}

function Get-BlueColumns([string]$Counts) {
    if ($Counts -match '^\d{1,9},\d{1,9},\d{1,9}$') {
        $Counts.Split(',') | ForEach-Object { [int]$_ }
    }
}

function Get-FootprintObservation([string]$Stage, [string]$Capture, $Response) {
    $metrics = @{}
    $renderer = $null
    $evidenceError = $null
    try {
        if (!$Capture) { throw 'Missing comparison capture.' }
        $metrics = ConvertFrom-StringData (Get-Content -Raw -LiteralPath "$Capture/result.txt")
        $renderer = Get-CaptureRenderer $Capture
    }
    catch {
        $evidenceError = $_.Exception.Message
    }

    $blue = @(Get-BlueColumns $metrics['blue-standard-logarithmic-cpu'])
    # Older captures report only the offscreen projection in the passed field.
    $projection = if ($metrics.ContainsKey('projection-passed')) { $metrics['projection-passed'] } else { $metrics.passed }
    $projectionPassed = $projection -eq 'True' -and $metrics.depth -eq 'D24_UNorm_S8_UInt' -and
        $blue.Count -eq 3 -and $blue[0] -gt 100 -and $blue[1] -gt 100 -and $blue[2] -gt 100
    $gameView = $Capture -and (Test-Path -LiteralPath "$Capture/game-view.png" -PathType Leaf)
    $report = "$Capture/game-view-decal-pixels.txt"
    $hasGameViewReport = $Capture -and (Test-Path -LiteralPath $report -PathType Leaf)
    $reportedGameView = $metrics['game-view-decal-passed']
    # Historical Play Mode captures never measured the visible Game View.
    $legacyPlay = $null -eq $Response -and $Capture -and !$hasGameViewReport -and
        (!$reportedGameView -or $reportedGameView -eq 'not-required') -and
        (Test-Path -LiteralPath "$Capture/scene-view.txt" -PathType Leaf) -and
        (Get-Content -Raw -LiteralPath "$Capture/scene-view.txt") -match '(?m)^play-mode=True\r?$'
    $gameViewBlue = @()
    $gameViewFloor = @()
    $gameViewSamples = 0
    $gameViewPassed = $null
    $gameViewOutcome = 'NotRequired'
    if (!$legacyPlay) {
        $failedSample = $false
        if ($hasGameViewReport) {
            foreach ($sample in Get-Content -LiteralPath $report) {
                if ($sample -notmatch '^frame=\d+ width=\d+ height=\d+ .*\bblue-standard-logarithmic-cpu=(\S+)$') { continue }
                $sampleBlue = @(Get-BlueColumns $Matches[1])
                if ($sampleBlue.Count -ne 3) { continue }
                $gameViewSamples++
                $sampleFloor = @()
                $hasFloor = $sample -match '\bfloor-green-standard-logarithmic-cpu=(\S+)'
                if ($hasFloor) { $sampleFloor = @(Get-BlueColumns $Matches[1]) }
                # Earlier Game View reports measured blue only; new reports require floor in each column too.
                $modern = $hasFloor -or $sample -match '\boutcome='
                $hasMissingColor = ($sampleBlue | Measure-Object -Minimum).Minimum -le 1000 -or
                    ($modern -and ($sampleFloor.Count -ne 3 -or ($sampleFloor | Measure-Object -Minimum).Minimum -le 1000))
                $sampleFailed = $hasMissingColor -or $sample -match '\boutcome=Failed\b'
                if (!$failedSample -and ($gameViewBlue.Count -eq 0 -or $sampleFailed)) {
                    $gameViewBlue = $sampleBlue
                    $gameViewFloor = $sampleFloor
                }
                $failedSample = $failedSample -or $sampleFailed
            }
        }
        $gameViewPassed = $gameView -and $gameViewSamples -gt 0 -and !$failedSample
        $gameViewOutcome = if ($gameViewSamples -eq 0) { 'Unavailable' } elseif ($gameViewPassed) { 'Passed' } else { 'Failed' }
    }
    $capturePassed = $projectionPassed -and ($legacyPlay -or $gameViewPassed)
    $reportedPassed = if ($metrics.ContainsKey('passed')) { $metrics.passed -eq 'True' } else { $null }
    $expectedGameView = if ($legacyPlay) { 'not-required' } else { $gameViewPassed.ToString() }
    $gameViewReportMatches = !$metrics.ContainsKey('game-view-decal-passed') -or $reportedGameView -eq $expectedGameView
    $passed = $capturePassed -and !$evidenceError -and $gameViewReportMatches -and
        ($null -eq $Response -or ($Response.Succeeded -and $reportedPassed -eq $capturePassed))
    return [pscustomobject]@{
        stage = $Stage; passed = $passed; capturePassed = $capturePassed; reportedPassed = $reportedPassed
        projectionPassed = $projectionPassed; gameViewPassed = $gameViewPassed; gameViewBlue = $gameViewBlue
        gameViewFloor = $gameViewFloor; gameViewSamples = $gameViewSamples; gameViewOutcome = $gameViewOutcome
        standardBlue = $blue[0]; logarithmicBlue = $blue[1]
        cpuBlue = $blue[2]; depth = $metrics.depth; gameView = $gameView; capture = $Capture
        renderer = $renderer; evidenceError = $evidenceError
    }
}

function Measure-Footprint([string]$Stage) {
    $response = Send-BridgeCommand 'capture-comparison-example'
    $capture = Find-Capture $response.Body 'Decal_CheckerFootprint'
    $observation = Get-FootprintObservation $Stage $capture -Response $response
    $results.Add($observation)
    if (!$observation.projectionPassed -or $observation.evidenceError) {
        throw "The decal projection check failed at $Stage. $capture $($observation.evidenceError) $($response.Body)"
    }
}

function Write-Results {
    ConvertTo-Json -InputObject $results.ToArray() -Depth 5 | Set-Content -LiteralPath "$destination/results.json" -Encoding UTF8
    Write-Output "$destination/results.json"
}

function Assert-ResultsPassed {
    if (@($results | Where-Object { !$_.passed }).Count -gt 0) {
        throw "One or more observations did not pass. $destination/results.json"
    }
}

function Invoke-RendererSwitch {
    Open-Example 'Decal_ProjectedChecker'
    Open-Example 'Texture_FloorUvAtHighViewScale'
    Open-Example 'Decal_CheckerFootprint'
}

if ($PSCmdlet.ParameterSetName -eq 'Replay') {
    try {
        foreach ($path in $ReplayCapture) {
            $capture = [IO.Path]::GetFullPath($path)
            $results.Add((Get-FootprintObservation (Split-Path -Leaf $capture) $capture))
        }
    }
    finally { Write-Results }
    Assert-ResultsPassed
    return
}

$snapshotPath = Join-Path $destination 'editor-before.json'
$sharedScene = 'Assets/Developer/Verification/Core/SharedScenes/3Cameras.unity'
$runScenes = @('Decal_ProjectedChecker', 'Texture_FloorUvAtHighViewScale', 'Decal_CheckerFootprint', 'Lighting_SixWay') |
    ForEach-Object { "$examples/$_.unity" }
$enteredPlay = $false
$sceneChanged = $false
try {
    $initial = Get-EditorState
    if ($initial.isPlayingOrWillChangePlaymode -or $initial.dirtyScenePaths.Count -gt 0 -or
        !$initial.activeScenePath -or @($initial.loadedScenePaths | Where-Object {
            $_ -ne $initial.activeScenePath -and $_ -ne $sharedScene
        }).Count -gt 0) {
        throw 'The regression requires a clean Edit Mode scene setup that can be restored.'
    }
    $snapshot = Invoke-Bridge 'acceptance-state'
    $snapshot | Set-Content -LiteralPath $snapshotPath -Encoding UTF8
    $sceneChanged = $true
    Invoke-RendererSwitch
    Measure-Footprint 'historical-scene-switch'

    Open-Example 'Texture_FloorUvAtHighViewScale'
    $null = Invoke-Bridge 'build-decal-examples'
    Open-Example 'Decal_CheckerFootprint'
    Measure-Footprint 'regenerated'
    Invoke-RendererSwitch
    Measure-Footprint 'regenerated-scene-switch'

    # The three historical scenes now share the Decal renderer. Render a scene
    # using the BasicExamples renderer before returning to the projector scene.
    Open-Example 'Lighting_SixWay'
    $otherCapture = Find-Capture (Invoke-Bridge 'capture-comparison-example') 'Lighting_SixWay'
    Open-Example 'Decal_CheckerFootprint'
    Measure-Footprint 'different-renderer-switch'
    $transition = $results[$results.Count - 1]
    $otherRenderer = Get-CaptureRenderer $otherCapture
    $transition | Add-Member -NotePropertyName previousRenderer -NotePropertyValue $otherRenderer
    $transition | Add-Member -NotePropertyName previousCapture -NotePropertyValue $otherCapture
    if ($transition.renderer -eq $otherRenderer) {
        $transition.passed = $false
        throw "The comparison cameras used the same Renderer across both scenes. $otherRenderer"
    }

    $null = Invoke-Bridge 'enter-playmode'
    $enteredPlay = $true
    if (!(Get-EditorState -AllowPlayMode).isPlaying) { throw 'Play Mode has not started.' }
    Measure-Footprint 'play-mode'
    $null = Invoke-Bridge 'exit-playmode'
    if ((Get-EditorState).isPlayingOrWillChangePlaymode) { throw 'Edit Mode has not resumed.' }
    $enteredPlay = $false
    Measure-Footprint 'returned-to-edit-mode'
}
finally {
    Write-Results
    if ($enteredPlay) { $null = Invoke-Bridge 'exit-playmode' }
    if ($sceneChanged) {
        $current = Get-EditorState
        $owned = @($initial.loadedScenePaths) + @($sharedScene) + @($runScenes)
        if ($current.isPlayingOrWillChangePlaymode -or $current.dirtyScenePaths.Count -gt 0 -or
            @($current.loadedScenePaths | Where-Object { $owned -notcontains $_ }).Count -gt 0) {
            throw "Editor setup changed during the regression. Current edits were kept. Original setup: $snapshotPath"
        }
        $null = Invoke-Bridge "restore-comparison-editor-state:$snapshotPath"
    }
}
Assert-ResultsPassed
