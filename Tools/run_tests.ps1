param(
    [Parameter(Mandatory = $true)][string[]]$Tests,
    [string]$Root = (Split-Path -Parent $PSScriptRoot),
    [string]$OutDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'TestResults\RunTests'),
    [ValidateSet('Auto','Legacy','InProcess')][string]$ExecutionMode = 'Auto'
)
# Run test classes one at a time through the open Editor, keep each result XML,
# and print the counts and the failures.
# Entry format: "m:<FQN>" runs run-editmode-tests (Omni.Manager.Tests),
#               "v:<FQN>" runs run-verification-tests (OmniVerification.Tests).
# Each entry has an outcome (Passed / Failed / Unavailable). Unavailable means the run was
# not a valid observation: NoNewResult (no new XML), ZeroTests (total=0), NoTestExecuted
# (everything skipped or inconclusive), UnmatchedTestFilter (no executed node in the XML has
# exactly the requested full name), or the Editor refused to start it (exit code 2).
# A run with failed tests is Failed even when another reason is present.
# Exit code: 0 = all Passed, 1 = any Failed, 2 = otherwise any Unavailable (also for no entries).
. (Join-Path $PSScriptRoot 'OmniObservationOutcome.ps1')
. (Join-Path $PSScriptRoot 'OmniVerificationTooling.ps1')

function Get-RunTestsXmlCount {
    param($Node, [string]$Name)
    $value = 0
    if ($null -ne $Node -and $Node.HasAttribute($Name) -and
        [int]::TryParse([string]$Node.GetAttribute($Name), [ref]$value)) {
        return $value
    }
    return 0
}

# True when some test-suite or test-case has exactly this full name and at least one
# executed (Passed or Failed) test case below it. A prefix is never a match.
function Test-RunTestsFilterMatched {
    param([xml]$Document, [string]$FullName)
    foreach ($node in $Document.SelectNodes('//test-suite | //test-case')) {
        if ($node.GetAttribute('fullname') -cne $FullName) { continue }
        # LocalName, not Name: the XML adapter makes $node.Name the value of the name attribute.
        if ($node.LocalName -ceq 'test-case') {
            $result = $node.GetAttribute('result')
            if ($result -ceq 'Passed' -or $result -ceq 'Failed') { return $true }
            continue
        }
        if ($node.SelectNodes(".//test-case[@result='Passed' or @result='Failed']").Count -gt 0) {
            return $true
        }
    }
    return $false
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$Root = [IO.Path]::GetFullPath($Root)
$bridge = Join-Path $Root 'Tools\Invoke-OmniOpenEditorCommand.ps1'
$mode = Get-OmniToolingSelection $Root $ExecutionMode
$watch = [Diagnostics.Stopwatch]::StartNew()
$ownedResponses = New-Object 'System.Collections.Generic.List[object]'
$bridgeMilliseconds = 0.0
$editorWaitMilliseconds = 0.0
$xmlPath = Join-Path $Root 'Temp\OmniOpenEditorAutomation\TestResults.xml'
$exitCodes = New-Object 'System.Collections.Generic.List[int]'
foreach ($entry in $Tests) {
    $kind, $name = $entry.Split(':', 2)
    $command = if ($kind -eq 'v') { "run-verification-tests:$name" } else { "run-editmode-tests:$name" }
    $before = if (Test-Path $xmlPath) { (Get-Item $xmlPath).LastWriteTimeUtc } else { [DateTime]::MinValue }
    $bridgeWatch = [Diagnostics.Stopwatch]::StartNew()
    if ($mode -eq 'InProcess') {
        try {
            $response = & $bridge -Command $command -TimeoutSeconds 2400 -PassThru -OwnResponse
            $output = @("elapsedSeconds=$($response.ElapsedSeconds)")
            if ($response.RawResponse) { $output += $response.RawResponse } else { $output += $response.Body }
            if ($response.OwnedResponsePath) { $ownedResponses.Add($response) }
            $childExitCode = $response.ExitCode
        } catch {
            $output = @($_.Exception.Message)
            $childExitCode = 1
        }
    } else {
        $output = & powershell -NoProfile -ExecutionPolicy Bypass -File $bridge -Command $command -TimeoutSeconds 2400 2>&1
        $childExitCode = $LASTEXITCODE
    }
    $bridgeMilliseconds += $bridgeWatch.Elapsed.TotalMilliseconds
    $elapsedMatch = [regex]::Match(($output | Out-String), '(?m)^elapsedSeconds=([0-9.]+)')
    if ($elapsedMatch.Success) { $editorWaitMilliseconds += [double]$elapsedMatch.Groups[1].Value * 1000 }
    $text = ($output | Out-String)
    $markerMatch = [regex]::Match(
        $text,
        '(?m)^omni-observation-outcome=(Passed|Failed|Unavailable); reasons=([A-Za-z,]+)\r?$')
    $markerReasons = if ($markerMatch.Success) { $markerMatch.Groups[2].Value } else { 'none' }
    $last = ($output | Select-Object -Last 1)
    if (-not (Test-Path $xmlPath) -or (Get-Item $xmlPath).LastWriteTimeUtc -le $before) {
        # No new result: a refused start or a withdrawn request (child exit 2) and an OK answer
        # without a new XML (child exit 0) are Unavailable; a rejected request, an exception,
        # or a timeout after the Editor took the request (child exit 1 or other) stays Failed.
        if ($childExitCode -eq 2) {
            $outcome = 'Unavailable'
            $reasonText = "$markerReasons,NoNewResult"
        } elseif ($childExitCode -eq 0) {
            $outcome = 'Unavailable'
            $reasonText = 'NoNewResult'
        } else {
            $outcome = 'Failed'
            $reasonText = "child-exit=$childExitCode"
        }
        $exitCodes.Add((Get-OmniObservationExitCode -Outcome $outcome))
        "OUTCOME={0} {1}: NO NEW RESULT reasons={2} ({3})" -f $outcome, $name, $reasonText, $last
        continue
    }
    $short = $name.Split('.')[-1]
    Copy-Item $xmlPath (Join-Path $OutDir "$short.xml") -Force
    [xml]$xml = Get-Content -Raw -Encoding UTF8 $xmlPath
    $run = $xml.DocumentElement
    $passed = Get-RunTestsXmlCount -Node $run -Name 'passed'
    $failed = Get-RunTestsXmlCount -Node $run -Name 'failed'
    $skipped = Get-RunTestsXmlCount -Node $run -Name 'skipped'
    $inconclusive = Get-RunTestsXmlCount -Node $run -Name 'inconclusive'
    $total = if ($run.HasAttribute('total')) {
        Get-RunTestsXmlCount -Node $run -Name 'total'
    } else {
        $passed + $failed + $skipped + $inconclusive
    }
    $reasons = New-Object 'System.Collections.Generic.List[string]'
    if ($total -eq 0) {
        $reasons.Add('ZeroTests')
    } elseif ($passed + $failed -eq 0) {
        $reasons.Add('NoTestExecuted')
    }
    if (-not [string]::IsNullOrEmpty($name) -and -not (Test-RunTestsFilterMatched -Document $xml -FullName $name)) {
        $reasons.Add('UnmatchedTestFilter')
    }
    $outcome = if ($failed -gt 0) {
        'Failed'
    } elseif ($reasons.Count -gt 0) {
        'Unavailable'
    } else {
        'Passed'
    }
    # The Editor's own verdict (exit code) can only make the entry worse, never better.
    $entryExitCode = Get-OmniAggregateExitCode -ExitCodes @((Get-OmniObservationExitCode -Outcome $outcome), $childExitCode)
    $outcome = switch ($entryExitCode) { 0 { 'Passed' } 2 { 'Unavailable' } default { 'Failed' } }
    $exitCodes.Add($entryExitCode)
    $reasonText = if ($reasons.Count -gt 0) { $reasons -join ',' } else { 'none' }
    "OUTCOME={0} {1}: total={2} passed={3} failed={4} skipped={5} inconclusive={6} reasons={7} child-exit={8}" -f $outcome, $name, $total, $passed, $failed, $skipped, $inconclusive, $reasonText, $childExitCode
    foreach ($case in $xml.SelectNodes("//test-case[@result='Failed']")) {
        $message = $case.failure.message.'#cdata-section'
        if (-not $message) { $message = $case.failure.message.InnerText }
        if ($message) { $message = ($message -replace '\s+', ' ') }
        if ($message -and $message.Length -gt 400) { $message = $message.Substring(0, 400) }
        "   FAIL {0}: {1}" -f $case.fullname, $message
    }
}

$aggregateExitCode = Get-OmniAggregateExitCode -ExitCodes $exitCodes.ToArray()
$quarantined = 0
if ($aggregateExitCode -eq 0) {
    foreach ($owned in $ownedResponses) {
        if (Move-OmniOwnedResponse $Root $owned) { $quarantined++ }
    }
}
try {
    $collection = @(Invoke-OmniResponseGc $Root -Apply -Scheduled)
    Write-OmniToolingRun $Root @{
        Mode = $mode; CacheHit = ($ExecutionMode -eq 'Auto' -and $mode -eq 'InProcess')
        Requests = $Tests.Count; ChildStarts = $(if ($mode -eq 'Legacy') { $Tests.Count } else { 0 })
        TotalMilliseconds = [Math]::Round($watch.Elapsed.TotalMilliseconds, 2)
        BridgeMilliseconds = [Math]::Round($bridgeMilliseconds, 2)
        EditorRoundTripMilliseconds = [Math]::Round($editorWaitMilliseconds, 2)
        Quarantined = $quarantined; Removed = @($collection | Where-Object Removed).Count
        RemovedBytes = ($collection | Where-Object Removed | Measure-Object -Property Bytes -Sum).Sum
        ExitCode = $aggregateExitCode
    }
} catch {
    Write-Verbose "Verification tooling maintenance skipped: $($_.Exception.Message)"
}
$passedCount = @($exitCodes | Where-Object { $_ -eq 0 }).Count
$failedCount = @($exitCodes | Where-Object { $_ -ne 0 -and $_ -ne 2 }).Count
$unavailableCount = @($exitCodes | Where-Object { $_ -eq 2 }).Count
$aggregateOutcome = switch ($aggregateExitCode) { 0 { 'Passed' } 2 { 'Unavailable' } default { 'Failed' } }
"run_tests: outcome={0} passed={1} failed={2} unavailable={3}" -f $aggregateOutcome, $passedCount, $failedCount, $unavailableCount
if ($aggregateExitCode -eq 0 -and $ExecutionMode -eq 'Auto' -and $mode -eq 'Legacy') {
    try {
        if ((Test-Path -LiteralPath (Join-Path $Root 'Temp/OmniOpenEditorAutomation/protocol-v2.txt')) -and
            (Test-OmniToolingCalibrationNeeded $Root 20)) {
            $calibration = @{ Root = $Root; Action = 'Calibrate'; MinimumRequests = 20; Pairs = 4; IfNeeded = $true }
            & (Join-Path $PSScriptRoot 'Invoke-OmniVerificationToolMaintenance.ps1') @calibration | Out-Null
        }
    } catch {
        Write-Verbose "Verification tooling calibration deferred: $($_.Exception.Message)"
    }
}
exit $aggregateExitCode
