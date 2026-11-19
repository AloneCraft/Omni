param(
    [ValidateSet('Status','Calibrate','Sweep','Restore')][string]$Action = 'Status',
    [string]$Root = (Split-Path -Parent $PSScriptRoot),
    [ValidateRange(4,32)][int]$Pairs = 8,
    [ValidateRange(0,1000)][int]$MinimumRequests = 6,
    [switch]$IfNeeded,
    [switch]$Apply,
    [string]$Name
)

$ErrorActionPreference = 'Stop'
$Root = [IO.Path]::GetFullPath($Root)
. (Join-Path $PSScriptRoot 'OmniVerificationTooling.ps1')
. (Join-Path $PSScriptRoot 'OmniObservationOutcome.ps1')

$directory = Get-OmniToolingDirectory $Root
$runs = Join-Path $directory 'runs.jsonl'
$history = @(if (Test-Path -LiteralPath $runs) {
    Get-Content -LiteralPath $runs -Encoding UTF8 -Tail 1000 | ForEach-Object { ConvertFrom-Json -InputObject $_ }
})
$requests = [int]($history | Measure-Object -Property Requests -Sum).Sum

if ($Action -eq 'Sweep') {
    $plan = @(Invoke-OmniResponseGc $Root -Apply:$Apply)
    [pscustomobject]@{ Candidates = $plan.Count; Bytes = ($plan | Measure-Object Bytes -Sum).Sum; Entries = $plan }
    return
}
if ($Action -eq 'Restore') {
    Restore-OmniOwnedResponse $Root $Name
    return
}
if ($Action -eq 'Status') {
    [pscustomobject]@{
        ExecutionMode = Get-OmniToolingSelection $Root 'Auto'
        RecentRequests = $requests
        ChildStarts = ($history | Measure-Object -Property ChildStarts -Sum).Sum
        CacheHits = @($history | Where-Object CacheHit).Count
        PendingCollection = @(Invoke-OmniResponseGc $Root).Count
        History = $runs
    }
    return
}

if ($requests -lt $MinimumRequests) {
    [pscustomobject]@{ Accepted = $false; Reason = 'InsufficientHistory'; RecentRequests = $requests }
    return
}

[IO.Directory]::CreateDirectory($directory) | Out-Null
$lock = [IO.File]::Open((Join-Path $directory 'calibration.lock'), [IO.FileMode]::OpenOrCreate,
    [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
try {
    if ($IfNeeded -and !(Test-OmniToolingCalibrationNeeded $Root $MinimumRequests)) { return }
    $bridge = Join-Path $Root 'Tools/Invoke-OmniOpenEditorCommand.ps1'
    $key = Get-OmniToolingKey $Root
    $calibration = [Diagnostics.Stopwatch]::StartNew()
    $trials = @(
        for ($pair = 0; $pair -lt $Pairs; $pair++) {
            # 順序を交互にし、起動済み Editor へ状態照会だけを送ります。
            $routes = if ($pair % 2 -eq 0) { @('Legacy','InProcess') } else { @('InProcess','Legacy') }
            $observed = @{}
            foreach ($route in $routes) {
                $timer = [Diagnostics.Stopwatch]::StartNew()
                if ($route -eq 'Legacy') {
                    $lines = @(& powershell -NoProfile -ExecutionPolicy Bypass -File $bridge -Command editor-state -TimeoutSeconds 10)
                    $exitCode = $LASTEXITCODE
                    $body = ($lines | Select-Object -Skip 1) -join "`n"
                    $id = ($body -split '\|', 2)[0]
                    $response = if ($id -match '^[0-9a-f]{32}$') {
                        ConvertFrom-OmniAutomationResponse -RequestId $id -Response $body
                    }
                    $editorSeconds = if ($lines[0] -match '^elapsedSeconds=(.+)$') { [double]$Matches[1] } else { 0 }
                } else {
                    $response = & $bridge -Command editor-state -TimeoutSeconds 10 -PassThru -OwnResponse
                    $exitCode = $response.ExitCode
                    $editorSeconds = $response.ElapsedSeconds
                }
                $timer.Stop()
                if ($null -eq $response -or $exitCode -ne 0 -or !$response.Succeeded) {
                    throw 'Editor state comparison was unavailable. The execution policy was left unchanged.'
                }
                $observed[$route] = [pscustomobject]@{
                    Body = $response.Body.Trim(); ExitCode = $exitCode; Outcome = $response.Outcome
                    TotalMs = $timer.Elapsed.TotalMilliseconds; EditorRoundTripMs = [double]$editorSeconds * 1000
                }
                if ($route -eq 'InProcess') { Move-OmniOwnedResponse $Root $response | Out-Null }
            }
            [pscustomobject]@{
                Equivalent = $observed.Legacy.Body -ceq $observed.InProcess.Body -and
                    $observed.Legacy.ExitCode -eq $observed.InProcess.ExitCode -and $observed.Legacy.Outcome -eq $observed.InProcess.Outcome
                LegacyMs = $observed.Legacy.TotalMs; InProcessMs = $observed.InProcess.TotalMs
                LegacyRoundTripMs = $observed.Legacy.EditorRoundTripMs; InProcessRoundTripMs = $observed.InProcess.EditorRoundTripMs
            }
        }
    )
    $legacy = ($trials | Measure-Object -Property LegacyMs -Average).Average
    $fast = ($trials | Measure-Object -Property InProcessMs -Average).Average
    $consistent = @($trials | Where-Object { $_.LegacyMs -gt $_.InProcessMs }).Count -gt ($Pairs / 2)
    $accepted = @($trials | Where-Object { !$_.Equivalent }).Count -eq 0 -and $consistent -and
        ($legacy - $fast) -ge [Math]::Max(25, $legacy * 0.10) -and $key -ceq (Get-OmniToolingKey $Root)
    $saving = $legacy - $fast
    $result = [ordered]@{
        Accepted = $accepted; Key = $key; Utc = [DateTime]::UtcNow.ToString('O')
        Pairs = $Pairs; LegacyMeanMs = $legacy; InProcessMeanMs = $fast
        LegacyChildStarts = $Pairs; InProcessChildStarts = 0
        CalibrationMs = $calibration.Elapsed.TotalMilliseconds; Trials = $trials
        BreakEvenRequests = if ($accepted) { [Math]::Ceiling($calibration.Elapsed.TotalMilliseconds / $saving) } else { $null }
    }
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $temporary = Join-Path $directory "selection-$([Guid]::NewGuid().ToString('N')).tmp"
    $target = Join-Path $directory 'selection.json'
    $previous = "$temporary.previous"
    [IO.File]::WriteAllText($temporary, ($result | ConvertTo-Json -Depth 5))
    try {
        if (Test-Path -LiteralPath $target) { [IO.File]::Replace($temporary, $target, $previous) }
        else { [IO.File]::Move($temporary, $target) }
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
        if (Test-Path -LiteralPath $previous) { Remove-Item -LiteralPath $previous }
    }
    [pscustomobject]$result
} finally {
    $lock.Dispose()
}
