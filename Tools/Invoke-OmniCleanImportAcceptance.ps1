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

$extract = Join-Path $runRoot 'Template'
New-Item -ItemType Directory -Force -Path $extract | Out-Null
& tar -xzf $template[-1].FullName -C $extract
if ($LASTEXITCODE -ne 0) {
    throw "infrastructure: could not extract $($template[-1].FullName)"
}
New-Item -ItemType Directory -Force -Path $testProject | Out-Null
foreach ($folder in 'Assets', 'Packages', 'ProjectSettings') {
    Copy-Item -Recurse -LiteralPath (Join-Path $extract "package\ProjectData~\$folder") -Destination (Join-Path $testProject $folder)
}

# Keep the template package versions. Only Input System (listed in the product README) and the
# optional Entities / VFX Graph packages are aligned with this repository.
$repositoryManifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $projectRoot 'Packages\manifest.json') | ConvertFrom-Json
$manifestPath = Join-Path $testProject 'Packages\manifest.json'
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

function Invoke-Unity([string]$Step, [string[]]$Arguments, [bool]$BatchMode = $true) {
    $log = Join-Path $resultRoot "$Step.log"
    $all = @('-projectPath', $testProject, '-logFile', $log) + $Arguments
    if ($BatchMode) {
        $all = @('-batchmode') + $all
    }
    $process = Start-Process -FilePath $UnityPath -ArgumentList $all -PassThru
    if (-not $process.WaitForExit($TimeoutSecondsPerStep * 1000)) {
        $process.Kill()
        throw "Unity step '$Step' timed out after $TimeoutSecondsPerStep seconds. See $log"
    }
    return [pscustomobject]@{ exitCode = $process.ExitCode; log = $log }
}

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
        # the development results. A windowed run can show Unity dialogs that must be closed by hand.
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

$reportPath = Join-Path $resultRoot 'clean-import.json'
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
"Clean import ($variant): compileErrors=$($report.compileErrors.Count), $($report.scanTotal), smoke=$($report.smokeStatus), report=$reportPath"
