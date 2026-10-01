param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$')]
    [string]$RunId = ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)),

    [string]$PackagePath = 'TestResults/Distribution/Omni-0.1.0.unitypackage',

    # Where the throwaway test projects are created. Keep it outside the repository so no Library mixes in.
    [string]$WorkRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'OmniCleanImport'),

    # Add com.unity.entities and com.unity.entities.graphics to the test project.
    [switch]$WithEntities,

    # Add com.unity.visualeffectgraph so the VFX execution paths are judged instead of Unsupported.
    [switch]$WithVfxGraph,

    [switch]$SkipSmoke,

    # Build a Windows Player with the Hub through the purchaser steps and run its Smoke suite.
    [switch]$WithPlayer,

    [ValidateRange(60, 7200)]
    [int]$TimeoutSecondsPerStep = 3600,

    [string]$UnityPath = $(& {
        $__projectRoot = Split-Path -Parent $PSScriptRoot
        $__versionText = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $__projectRoot 'ProjectSettings\ProjectVersion.txt')
        if ($__versionText -notmatch 'm_EditorVersion:\s*(\S+)') {
            throw 'infrastructure: m_EditorVersion not found. Pass -UnityPath explicitly.'
        }
        Join-Path 'C:\Program Files\Unity\Hub\Editor' (Join-Path $Matches[1] 'Editor\Unity.exe')
    })
)

# Imports the distribution package into a clean project made from the URP template bundled with
# Unity, then checks compilation, missing scripts/references/shaders and the Hub Smoke suite.
# The report is written to TestResults/CleanImport/<RunId>-<variant>/clean-import.json.
# Keep this file ASCII: Windows PowerShell 5.1 reads a BOM-less script in the ANSI code page.

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$packageFull = (Resolve-Path (Join-Path $projectRoot $PackagePath)).Path
if (-not (Test-Path -LiteralPath $UnityPath -PathType Leaf)) {
    throw "infrastructure: Unity Editor was not found: $UnityPath"
}

# Stop when a Unity instance already uses the work root; other instances only count through memory.
$conflicting = @(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" |
        Where-Object { $_.CommandLine -and $_.CommandLine.Contains($WorkRoot) })
if ($conflicting.Count -gt 0) {
    throw ("infrastructure: Unity is already using $WorkRoot (PID " +
        (($conflicting | ForEach-Object ProcessId) -join ',') + ').')
}
$os = Get-CimInstance Win32_OperatingSystem
$memoryUse = 1 - $os.FreePhysicalMemory / $os.TotalVisibleMemorySize
if ($memoryUse -gt 0.85) {
    throw ('infrastructure: memory use is {0:P0}; wait until it is below 85%.' -f $memoryUse)
}

$editorData = Join-Path (Split-Path -Parent $UnityPath) 'Data'
$template = @(Get-ChildItem -LiteralPath (Join-Path $editorData 'Resources\PackageManager\ProjectTemplates') `
        -Filter 'com.unity.template.urp-blank-*.tgz' | Sort-Object Name)
if ($template.Count -eq 0) {
    throw 'infrastructure: the URP blank project template was not found in the Unity installation.'
}

$variant = 'Urp'
if ($WithEntities) {
    $variant += '-Entities'
}
if ($WithVfxGraph) {
    $variant += '-VfxGraph'
}
$runRoot = Join-Path $WorkRoot "$RunId-$variant"
$testProject = Join-Path $runRoot 'Project'
$resultRoot = Join-Path $projectRoot "TestResults\CleanImport\$RunId-$variant"
New-Item -ItemType Directory -Force -Path $runRoot, $resultRoot | Out-Null
if (Test-Path -LiteralPath $testProject) {
    throw "infrastructure: the test project already exists: $testProject"
}

function Format-Argument([string]$Value) {
    if ($Value -match '\s') {
        return '"' + $Value + '"'
    }
    return $Value
}

function Invoke-Unity([string]$Step, [string[]]$Arguments, [bool]$BatchMode = $true, [bool]$WithProject = $true) {
    $log = Join-Path $resultRoot "$Step.log"
    $all = @('-logFile', $log) + $Arguments
    if ($WithProject) {
        $all = @('-projectPath', $testProject) + $all
    }
    if ($BatchMode) {
        $all = @('-batchmode') + $all
    }
    $process = Start-Process -FilePath $UnityPath -ArgumentList ($all | ForEach-Object { Format-Argument $_ }) -PassThru
    if (-not $process.WaitForExit($TimeoutSecondsPerStep * 1000)) {
        $process.Kill()
        throw "Unity step '$Step' timed out after $TimeoutSecondsPerStep seconds. See $log"
    }
    return [pscustomobject]@{ exitCode = $process.ExitCode; log = $log }
}

# Create the project the way Unity Hub does (-cloneFromTemplate). Copying the template folders instead
# makes Unity treat the project as a legacy one and add deprecated default packages (com.unity.purchasing),
# which shows a "Packages with Errors" dialog in the windowed Smoke.
$create = Invoke-Unity 'create' @('-quit', '-createProject', $testProject, '-cloneFromTemplate', $template[-1].FullName) $true $false
$manifestPath = Join-Path $testProject 'Packages\manifest.json'
if ($create.exitCode -ne 0 -or -not (Test-Path -LiteralPath $manifestPath)) {
    throw "infrastructure: could not create the test project from $($template[-1].Name). See $($create.log)"
}

# Keep the package versions the template resolves to. Only Input System (listed in the product README) and
# the optional Entities / VFX Graph packages are aligned with this repository.
$repositoryManifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $projectRoot 'Packages\manifest.json') | ConvertFrom-Json
$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestPath | ConvertFrom-Json
$aligned = @('com.unity.inputsystem')
if ($WithEntities) {
    $aligned += 'com.unity.entities', 'com.unity.entities.graphics'
}
if ($WithVfxGraph) {
    $aligned += 'com.unity.visualeffectgraph'
}
foreach ($name in $aligned) {
    $version = $repositoryManifest.dependencies.$name
    if (-not $version) {
        throw "infrastructure: $name is not in this repository's Packages/manifest.json."
    }
    $manifest.dependencies | Add-Member -NotePropertyName $name -NotePropertyValue $version -Force
}
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))

$checkFolder = Join-Path $testProject 'Assets\OmniCleanImportCheck\Editor'
New-Item -ItemType Directory -Force -Path $checkFolder | Out-Null
Copy-Item -Path (Join-Path $PSScriptRoot 'CleanImportCheck\*') -Destination $checkFolder

function Get-CompileErrors([string]$Log) {
    return @(Select-String -LiteralPath $Log -Pattern 'error CS\d+' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique)
}

$report = [ordered]@{
    runId = $RunId
    variant = $variant
    package = $packageFull
    packageSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $packageFull).Hash.ToLowerInvariant()
    template = $template[-1].Name
    testProject = $testProject
    packages = $manifest.dependencies
}

$import = Invoke-Unity 'import' @('-quit', '-importPackage', $packageFull)
$report.importExitCode = $import.exitCode
# The import run also logs intermediate compiles; reopen the project to read the final state.
$compile = Invoke-Unity 'compile' @('-quit')
$report.compileExitCode = $compile.exitCode
$report.compileErrors = @(Get-CompileErrors $compile.log)
$report.assemblies = @(Get-ChildItem -LiteralPath (Join-Path $testProject 'Library\ScriptAssemblies') -Filter '*.dll' |
        Where-Object { $_.BaseName -match '^(Omni|Radial)' -and $_.BaseName -ne 'OmniCleanImportCheck' } |
        ForEach-Object BaseName | Sort-Object)

$reportDirectory = Join-Path $testProject 'CleanImportReport'
if ($report.compileErrors.Count -eq 0) {
    $scan = Invoke-Unity 'scan' @('-quit', '-executeMethod', 'OmniCleanImportCheck.Scan')
    $report.scanExitCode = $scan.exitCode
    $scanText = Join-Path $reportDirectory 'scan.txt'
    if (Test-Path -LiteralPath $scanText) {
        Copy-Item -LiteralPath $scanText -Destination $resultRoot
        $report.scanTotal = (Select-String -LiteralPath $scanText -Pattern '^TOTAL ').Line
        $report.scanFindings = @(Select-String -LiteralPath $scanText -Pattern '^  ' | ForEach-Object { $_.Line.Trim() })
    }
    if (-not $SkipSmoke) {
        # The Smoke runs in a windowed Editor: in -batchmode the VFX Graph particles simulate but are
        # not drawn (VFX-001..004 and ECS-002 capture 0 samples), while the windowed Editor matches
        # the development results.
        $smoke = Invoke-Unity 'smoke' @('-executeMethod', 'OmniCleanImportCheck.Smoke') $false
        $report.smokeExitCode = $smoke.exitCode
        $status = Join-Path $reportDirectory 'smoke-status.txt'
        if (Test-Path -LiteralPath $status) {
            $report.smokeStatus = (Get-Content -Raw -Encoding UTF8 -LiteralPath $status).Trim()
        }
        $smokeJson = Join-Path $reportDirectory 'smoke.json'
        if (Test-Path -LiteralPath $smokeJson) {
            Copy-Item -LiteralPath $smokeJson -Destination $resultRoot
        }
    }
}

if ($WithPlayer -and $report.compileErrors.Count -eq 0) {
    $playerExe = Join-Path $runRoot 'Player\OmniHub.exe'
    $build = Invoke-Unity 'player-build' @('-executeMethod', 'OmniCleanImportCheck.BuildHubPlayer', '-omniCleanPlayerOutput', $playerExe)
    $report.playerBuildExitCode = $build.exitCode
    $buildText = Join-Path $reportDirectory 'player-build.txt'
    if (Test-Path -LiteralPath $buildText) {
        Copy-Item -LiteralPath $buildText -Destination $resultRoot
        # Plain strings: Get-Content adds provider note properties that ConvertTo-Json expands without bound.
        $report.playerBuild = [IO.File]::ReadAllLines($buildText)
    }
    if ($build.exitCode -eq 0 -and (Test-Path -LiteralPath $playerExe)) {
        $settings = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $testProject 'ProjectSettings\ProjectSettings.asset')
        $company = [regex]::Match($settings, '(?m)^\s*companyName:\s*(.+)$').Groups[1].Value.Trim()
        $product = [regex]::Match($settings, '(?m)^\s*productName:\s*(.+)$').Groups[1].Value.Trim()
        $playerResults = Join-Path $env:USERPROFILE "AppData\LocalLow\$company\$product\OmniRenderingRegression"
        $started = Get-Date
        $playerArguments = @('-screen-width', '1280', '-screen-height', '720', '-screen-fullscreen', '0',
            '-logFile', (Join-Path $resultRoot 'player.log'), '-omniRenderingRegressionSuite', 'Smoke')
        $player = Start-Process -FilePath $playerExe -ArgumentList ($playerArguments | ForEach-Object { Format-Argument $_ }) -PassThru
        if (-not $player.WaitForExit($TimeoutSecondsPerStep * 1000)) {
            $player.Kill()
            throw "The Hub Player did not finish within $TimeoutSecondsPerStep seconds."
        }
        $report.playerExitCode = $player.ExitCode
        $playerJson = @(Get-ChildItem -LiteralPath $playerResults -Filter 'rendering-regression.json' -File -Recurse -ErrorAction SilentlyContinue |
                Where-Object { $_.LastWriteTime -ge $started } | Sort-Object LastWriteTime)
        if ($playerJson.Count -gt 0) {
            Copy-Item -LiteralPath $playerJson[-1].FullName -Destination (Join-Path $resultRoot 'player-smoke.json')
            $report.playerSmoke = $playerJson[-1].FullName
        }
    }
}

$reportPath = Join-Path $resultRoot 'clean-import.json'
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
"Clean import ($variant): compileErrors=$($report.compileErrors.Count), $($report.scanTotal), smoke=$($report.smokeStatus), playerExit=$($report.playerExitCode), report=$reportPath"
