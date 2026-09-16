param(
    [string]$PlayerPath = 'G:\Unity\6.6\Omni\Temp\OmniPerformance\Players\Galaxy\OmniPerformanceGalaxy.exe',
    [string]$OutputDirectory,
    [ValidateRange(1, 100000)]
    [int]$WarmupFrames = 300,
    [ValidateRange(1, 100000)]
    [int]$SampleFrames = 1000,
    [ValidateRange(30, 1800)]
    [int]$TimeoutSeconds = 180
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$projectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
    $OutputDirectory = Join-Path $projectRoot "TestResults\GalaxyFull\$runId-player-performance"
}

$PlayerPath = [IO.Path]::GetFullPath($PlayerPath)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-Path -LiteralPath $PlayerPath -PathType Leaf)) {
    throw "Galaxy Player was not found: $PlayerPath"
}
if (Test-Path -LiteralPath $OutputDirectory) {
    throw "OutputDirectory already exists: $OutputDirectory"
}
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null

$logPath = Join-Path $OutputDirectory 'Player.log'
$comparisonReportPath = Join-Path $OutputDirectory 'galaxy-comparison.json'
$player = $null
$succeeded = $false
$startedUtc = [DateTime]::UtcNow
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Get-ComparisonCounterMaximum {
    param(
        [Parameter(Mandatory = $true)]$Benchmark,
        [Parameter(Mandatory = $true)][string]$CounterName
    )

    $matches = @($Benchmark.counters | Where-Object {
        [string]$_.counterName -eq $CounterName
    })
    if ($matches.Count -ne 1) {
        throw "Required Galaxy comparison counter is missing or duplicated: $CounterName"
    }
    return [long]$matches[0].maximumPerFrame
}

function ConvertTo-GalaxyComparisonReport {
    param([Parameter(Mandatory = $true)]$Benchmark)

    $rendererTraversal = Get-ComparisonCounterMaximum `
        -Benchmark $Benchmark -CounterName 'rendererTraversalPerFrame'
    $propertyBlockOperations = Get-ComparisonCounterMaximum `
        -Benchmark $Benchmark -CounterName 'propertyBlockOperationsPerFrame'
    $boundsWrites = Get-ComparisonCounterMaximum `
        -Benchmark $Benchmark -CounterName 'boundsWritesPerFrame'
    $environmentFingerprint = [string]::Join('|', @(
        [string]$Benchmark.unityVersion
        [string]$Benchmark.environment.operatingSystem
        [string]$Benchmark.environment.processorType
        [string]$Benchmark.environment.processorCount
        [string]$Benchmark.environment.graphicsDeviceName
        [string]$Benchmark.environment.graphicsDeviceVersion
        [string]$Benchmark.environment.graphicsDeviceType
        [string]$Benchmark.screenWidth
        [string]$Benchmark.screenHeight
        [string]$Benchmark.qualityName
        [string]$Benchmark.backend
        [string]$Benchmark.cullingMode
        [string]$Benchmark.residencyMode
        [string]$Benchmark.contentFingerprint
    ))

    return [ordered]@{
        schemaVersion = 1
        generatedUtc = [DateTime]::UtcNow.ToString('O')
        sourceBenchmarkPath = $script:benchmarkPath
        warmupFrames = [int]$Benchmark.warmupFrames
        requestedSampleFrames = [int]$Benchmark.requestedSampleFrames
        collectedSampleFrames = [int]$Benchmark.collectedSampleFrames
        frameTimingSampleCount = [int]$Benchmark.frameTimingSampleCount
        completed = [string]$Benchmark.benchmarkStatus -eq 'completed'
        platform = [string]$Benchmark.platform
        developmentBuild = [bool]$Benchmark.developmentBuild
        scriptingBackend = [string]$Benchmark.scriptingBackend
        direct3D12 = [string]$Benchmark.environment.graphicsDeviceType -eq 'Direct3D12'
        quality = [string]$Benchmark.qualityName
        backend = if ([string]$Benchmark.backend -eq 'BatchRendererGroup') { 'BRG' } else { [string]$Benchmark.backend }
        culling = [string]$Benchmark.cullingMode
        residency = [string]$Benchmark.residencyMode
        environmentFingerprint = $environmentFingerprint
        contentFingerprint = [string]$Benchmark.contentFingerprint
        unityVersion = [string]$Benchmark.unityVersion
        operatingSystem = [string]$Benchmark.environment.operatingSystem
        processorType = [string]$Benchmark.environment.processorType
        processorCount = [int]$Benchmark.environment.processorCount
        graphicsDeviceName = [string]$Benchmark.environment.graphicsDeviceName
        graphicsDeviceVersion = [string]$Benchmark.environment.graphicsDeviceVersion
        screenWidth = [int]$Benchmark.screenWidth
        screenHeight = [int]$Benchmark.screenHeight
        cpuP95Ms = [double]$Benchmark.postWarmupCpuFrameTiming.p95Ms
        cpuMaximumMs = [double]$Benchmark.postWarmupCpuFrameTiming.maximumMs
        gpuP95Ms = [double]$Benchmark.postWarmupGpuFrameTiming.p95Ms
        gpuMaximumMs = [double]$Benchmark.postWarmupGpuFrameTiming.maximumMs
        managedGcTotal = [long]$Benchmark.postWarmupGcAllocation.totalAllocationCount
        managedGcMaximumPerFrame = [long]$Benchmark.postWarmupGcAllocation.maximumAllocationCountPerFrame
        rendererTraversalPerFrame = $rendererTraversal
        propertyBlockOperationsPerFrame = $propertyBlockOperations
        boundsWritesPerFrame = $boundsWrites
        hasRequiredHotPathCounters = [bool]$Benchmark.hasRequiredHotPathCounters
    }
}
try {
    $arguments = @(
        '-omni-benchmark',
        '-omni-benchmark-scene', 'Galaxy',
        '-omni-benchmark-kind', 'GalaxyRegression',
        '-omni-benchmark-culling', 'Omni',
        '-omni-benchmark-residency', 'Resident',
        '-omni-benchmark-warmup', [string]$WarmupFrames,
        '-omni-benchmark-frames', [string]$SampleFrames,
        '-omni-benchmark-output', $OutputDirectory,
        '-omni-benchmark-quit',
        '-force-d3d12',
        '-screen-fullscreen', '0',
        '-screen-width', '1920',
        '-screen-height', '1080',
        '-logFile', $logPath)

    # Unityは非表示Windowへ実フレームタイミングを供給しないことがあるため、
    # このWindowは測定装置の一部として通常表示する。
    $player = Start-Process -FilePath $PlayerPath -ArgumentList $arguments `
        -PassThru -WindowStyle Normal
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while (-not $player.HasExited -and [DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 100
        $player.Refresh()
    }
    if (-not $player.HasExited) {
        throw "Timed out waiting for Galaxy performance Player after $TimeoutSeconds seconds."
    }
    if ($player.ExitCode -ne 0) {
        throw "Galaxy performance Player failed with exit code $($player.ExitCode)."
    }

    $jsonFiles = @(Get-ChildItem -LiteralPath $OutputDirectory -File `
        -Filter 'omni-benchmark-*.json')
    if ($jsonFiles.Count -ne 1) {
        throw "Expected exactly one benchmark JSON, found $($jsonFiles.Count)."
    }
    $benchmarkPath = $jsonFiles[0].FullName
    $benchmark = Get-Content -Raw -Encoding UTF8 -LiteralPath $benchmarkPath |
        ConvertFrom-Json
    $screenshotPath = Join-Path $OutputDirectory 'omni-benchmark-last-frame.png'

    $failures = [Collections.Generic.List[string]]::new()
    if ([string]$benchmark.benchmarkStatus -ne 'completed') {
        $failures.Add("status=$($benchmark.benchmarkStatus)")
    }
    if ([string]$benchmark.benchmarkKind -ne 'GalaxyRegression') {
        $failures.Add("kind=$($benchmark.benchmarkKind)")
    }
    if ([string]$benchmark.activeSceneName -ne 'Galaxy') {
        $failures.Add("scene=$($benchmark.activeSceneName)")
    }
    if ([string]$benchmark.backend -ne 'BatchRendererGroup') {
        $failures.Add("backend=$($benchmark.backend)")
    }
    if ([string]$benchmark.cullingMode -ne 'Omni') {
        $failures.Add("culling=$($benchmark.cullingMode)")
    }
    if ([string]$benchmark.residencyMode -ne 'Resident') {
        $failures.Add("residency=$($benchmark.residencyMode)")
    }
    if ([string]$benchmark.environment.graphicsDeviceType -ne 'Direct3D12') {
        $failures.Add("graphics=$($benchmark.environment.graphicsDeviceType)")
    }
    if ([string]$benchmark.qualityName -ne 'PC High') {
        $failures.Add("quality=$($benchmark.qualityName)")
    }
    if ([int]$benchmark.screenWidth -ne 1920 -or [int]$benchmark.screenHeight -ne 1080) {
        $failures.Add("resolution=$($benchmark.screenWidth)x$($benchmark.screenHeight)")
    }
    if ([int]$benchmark.warmupFrames -ne $WarmupFrames) {
        $failures.Add("warmup=$($benchmark.warmupFrames)/$WarmupFrames")
    }
    if ([int]$benchmark.requestedSampleFrames -ne $SampleFrames -or
        [int]$benchmark.collectedSampleFrames -ne $SampleFrames -or
        [int]$benchmark.frameTimingSampleCount -ne $SampleFrames) {
        $failures.Add(
            "samples=$($benchmark.collectedSampleFrames)/$($benchmark.requestedSampleFrames)/" +
            "$($benchmark.frameTimingSampleCount)/$SampleFrames")
    }
    if (-not [bool]$benchmark.validForComparison) {
        $failures.Add("comparison=$($benchmark.comparisonInvalidReason)")
    }
    if (-not [bool]$benchmark.hasRequiredHotPathCounters) {
        $failures.Add('hot-path-counters-missing')
    }
    if (-not [bool]$benchmark.gatePassed) {
        $failures.Add('performance-gate=false')
    }
    if (-not [bool]$benchmark.hasSteadyStateZeroGcAllocation -or
        [long]$benchmark.postWarmupGcAllocation.totalAllocationCount -ne 0 -or
        [long]$benchmark.postWarmupGcAllocation.maximumAllocationCountPerFrame -ne 0) {
        $failures.Add(
            "gc=$($benchmark.postWarmupGcAllocation.totalAllocationCount)/" +
            "$($benchmark.postWarmupGcAllocation.maximumAllocationCountPerFrame)")
    }
    if (-not (Test-Path -LiteralPath $screenshotPath -PathType Leaf)) {
        $failures.Add('last-frame-screenshot-missing')
    }
    if ($failures.Count -gt 0) {
        throw "Galaxy performance acceptance failed: $($failures -join ', ')"
    }

    $comparisonReport = ConvertTo-GalaxyComparisonReport -Benchmark $benchmark
    [IO.File]::WriteAllText(
        $comparisonReportPath,
        ($comparisonReport | ConvertTo-Json -Depth 8),
        $utf8NoBom)

    $manifestPath = Join-Path $OutputDirectory 'performance-result.json'
    [pscustomobject][ordered]@{
        schemaVersion = 1
        status = 'completed'
        startedUtc = $startedUtc.ToString('O')
        finishedUtc = [DateTime]::UtcNow.ToString('O')
        playerPath = $PlayerPath
        benchmarkPath = $benchmarkPath
        comparisonReportPath = $comparisonReportPath
        screenshotPath = $screenshotPath
        backend = [string]$benchmark.backend
        graphicsDeviceType = [string]$benchmark.environment.graphicsDeviceType
        qualityName = [string]$benchmark.qualityName
        cullingMode = [string]$benchmark.cullingMode
        residencyMode = [string]$benchmark.residencyMode
        warmupFrames = [int]$benchmark.warmupFrames
        sampleFrames = [int]$benchmark.collectedSampleFrames
        cpuP95Ms = [double]$benchmark.postWarmupCpuFrameTiming.p95Ms
        cpuMaximumMs = [double]$benchmark.postWarmupCpuFrameTiming.maximumMs
        gpuP95Ms = [double]$benchmark.postWarmupGpuFrameTiming.p95Ms
        gpuMaximumMs = [double]$benchmark.postWarmupGpuFrameTiming.maximumMs
        gcTotalAllocationCount = [long]$benchmark.postWarmupGcAllocation.totalAllocationCount
        gcMaximumAllocationCountPerFrame =
            [long]$benchmark.postWarmupGcAllocation.maximumAllocationCountPerFrame
        gatePassed = [bool]$benchmark.gatePassed
        validForComparison = [bool]$benchmark.validForComparison
    } | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 -LiteralPath $manifestPath

    $succeeded = $true
    [pscustomobject]@{
        Succeeded = $true
        OutputDirectory = $OutputDirectory
        ResultPath = $manifestPath
        BenchmarkPath = $benchmarkPath
        CpuP95Ms = [double]$benchmark.postWarmupCpuFrameTiming.p95Ms
        GpuP95Ms = [double]$benchmark.postWarmupGpuFrameTiming.p95Ms
        GcTotalAllocationCount =
            [long]$benchmark.postWarmupGcAllocation.totalAllocationCount
        ComparisonPath = $comparisonReportPath
    }
} finally {
    if ($null -ne $player -and -not $player.HasExited) {
        if (-not $player.WaitForExit(5000)) {
            Stop-Process -Id $player.Id -Force
        }
    }
    if (-not $succeeded -and -not (Test-Path -LiteralPath $logPath -PathType Leaf)) {
        [System.IO.File]::WriteAllText(
            $logPath,
            'Galaxy performance runner failed before the Player log was created.',
            [System.Text.UTF8Encoding]::new($false))
    }
}
