param([switch]$ObserveProcesses)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$cliProject = Join-Path $repo 'Developer/Omni.Developer.Cli.csproj'
$work = (New-Item -ItemType Directory -Path (Join-Path $repo ('TestResults/DeveloperCli/ToolInventory/' + [guid]::NewGuid().ToString('N'))) -Force).FullName
$binary = Join-Path $work 'build'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet build $cliProject --output $binary --nologo
if ($LASTEXITCODE -ne 0) { throw 'Developer CLI build failed' }
$cli = Join-Path $binary 'Omni.Developer.Cli.dll'

function Invoke-Inventory {
    param([string[]]$Arguments, [int]$ExitCode = 0)
    $result = & dotnet $cli tools inventory @Arguments 2>&1
    if ($LASTEXITCODE -ne $ExitCode) { throw "Unexpected exit code $LASTEXITCODE. $result" }
    if ($ExitCode -eq 0) { Get-Content -Raw -LiteralPath (($result | ConvertFrom-Json).report) | ConvertFrom-Json }
}

Push-Location $work
try {
    New-Item -ItemType Directory -Force scratch/copy,Developer,ProjectSettings | Out-Null
    New-Item -ItemType File Developer/Omni.Developer.Cli.csproj,ProjectSettings/ProjectVersion.txt | Out-Null
    [IO.File]::WriteAllText((Join-Path $work 'scratch/worker.py'), "print('proof')")
    [IO.File]::WriteAllText((Join-Path $work 'scratch/copy/worker.py'), "print('proof')")
    [IO.File]::WriteAllText((Join-Path $work 'scratch/helper.dll'), 'fixture')
    [IO.File]::WriteAllText((Join-Path $work 'config.json'), '{"command":"G:\\Project\\scratch\\worker.py"}')
    git init --quiet
    if ($LASTEXITCODE -ne 0) { throw 'Cannot create test repository' }
    git -c user.name=Omni -c user.email=verification@example.invalid add -- config.json scratch/worker.py
    if ($LASTEXITCODE -ne 0) { throw 'Cannot stage fixtures' }
    git -c user.name=Omni -c user.email=verification@example.invalid commit --quiet -m 'Fixture'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot commit fixtures' }

    $first = Invoke-Inventory -Arguments @('--scope','scratch')
    if ($first.summary.tools -ne 3 -or $first.summary.tracked -ne 1 -or $first.summary.duplicateGroups -ne 1 -or
        ($first.references | Where-Object target -eq 'scratch/worker.py').evidence -ne 'path' -or
        ($first.references | Where-Object target -eq 'scratch/copy/worker.py').evidence -ne 'name' -or
        $first.eligibleForAutomaticRemoval.Count -ne 0) { throw 'Inventory or reference classification differs' }

    [IO.File]::WriteAllText((Join-Path $work 'scratch/copy/worker.py'), "print('changed')")
    [IO.File]::WriteAllText((Join-Path $work 'config.json'), '{"command":"other.py"}')
    $second = Invoke-Inventory -Arguments @('--scope','scratch')
    if ($second.summary.reusedHashes -ne 2 -or $second.summary.duplicateGroups -ne 0 -or $second.references.Count -ne 0) {
        throw 'Inventory used stale file evidence'
    }
    git restore -- config.json
    if ($LASTEXITCODE -ne 0) { throw 'Cannot reset the test reference' }
    $restored = Invoke-Inventory -Arguments @('--scope','scratch')
    if ($restored.references.Count -ne 2) { throw 'Reset tracked references were not inspected again' }
    Invoke-Inventory -Arguments @('--scope','../outside') -ExitCode 2

    if ($ObserveProcesses) {
        $script = Join-Path $work 'delay.ps1'
        [IO.File]::WriteAllText($script, 'param([string]$Candidate) [Threading.Thread]::Sleep(20000)')
        $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        foreach ($arg in @('-NoProfile','-NonInteractive','-File',$script,'-Candidate','scratch/worker.py')) { $start.ArgumentList.Add($arg) }
        $child = [Diagnostics.Process]::Start($start)
        try {
            $live = Invoke-Inventory -Arguments @('--scope','scratch','--observe-processes')
            $edge = $live.processObservation.references | Where-Object { $_.pid -eq $child.Id -and $_.target -eq 'scratch/worker.py' }
            if ($live.processObservation.status -ne 'observed' -or $edge.evidence -ne 'command-path' -or $edge.PSObject.Properties.Count -gt 3) {
                throw 'Windows process references were not identified or disclosed extra fields'
            }
        }
        finally {
            if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
            $child.Dispose()
        }
    }
    'PASS inventory, duplicate content, incremental Git references, scope confinement and opt-in process observation'
}
finally { Pop-Location }
