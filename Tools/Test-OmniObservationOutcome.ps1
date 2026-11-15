# Self-test for OmniObservationOutcome.ps1 and the outcome handling of the runners.
# Does not need the Unity Editor. Exit code 0 when every check passes, 1 otherwise.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File Tools\Test-OmniObservationOutcome.ps1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'OmniObservationOutcome.ps1')

$script:failures = New-Object 'System.Collections.Generic.List[string]'
$script:checks = 0

function Assert-Equal {
    param($Expected, $Actual, [string]$Label)
    $script:checks++
    if ([string]$Expected -cne [string]$Actual) {
        $script:failures.Add("$Label expected=[$Expected] actual=[$Actual]")
    }
}

# 1. Every changed or new script parses under Windows PowerShell 5.1 and is ASCII only
#    (5.1 reads a file without a BOM as cp932, so a non-ASCII byte can swallow the next line).
$scripts = @(
    'OmniObservationOutcome.ps1',
    'Test-OmniObservationOutcome.ps1',
    'Invoke-OmniOpenEditorCommand.ps1',
    'Invoke-OmniGalaxyExternalInput.ps1',
    'Invoke-OmniInteractionStageAcceptance.ps1',
    'Invoke-OmniUserQaInput.ps1',
    'run_tests.ps1')
$asts = @{}
foreach ($name in $scripts) {
    $path = Join-Path $PSScriptRoot $name
    $tokens = $null
    $parseErrors = $null
    $asts[$name] = [System.Management.Automation.Language.Parser]::ParseFile(
        $path, [ref]$tokens, [ref]$parseErrors)
    Assert-Equal 0 @($parseErrors).Count "parse errors in $name"
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $nonAscii = @($bytes | Where-Object { $_ -ge 0x80 }).Count
    Assert-Equal 0 $nonAscii "non-ASCII bytes in $name"
}

# 2. Response interpretation: status line and first-line marker.
$id = '0123456789abcdef0123456789abcdef'
$cases = @(
    @{ Label = 'OK without marker'; Response = "$id|OK`nplain body"; Exit = 0; Outcome = 'Passed'; Protocol = $false },
    @{ Label = 'ERROR without marker'; Response = "$id|ERROR`nplain body"; Exit = 1; Outcome = 'Failed'; Protocol = $false },
    @{ Label = 'OK with Passed'; Response = "$id|OK`nomni-observation-outcome=Passed; reasons=none`nbody"; Exit = 0; Outcome = 'Passed'; Protocol = $false },
    @{ Label = 'ERROR with Failed'; Response = "$id|ERROR`nomni-observation-outcome=Failed; reasons=none`nbody"; Exit = 1; Outcome = 'Failed'; Protocol = $false },
    @{ Label = 'ERROR with Unavailable'; Response = "$id|ERROR`r`nomni-observation-outcome=Unavailable; reasons=ExtraSceneLoaded,ZeroTests`r`nbody"; Exit = 2; Outcome = 'Unavailable'; Protocol = $false },
    @{ Label = 'ERROR with Passed (mismatch)'; Response = "$id|ERROR`nomni-observation-outcome=Passed; reasons=none`nbody"; Exit = 1; Outcome = 'Failed'; Protocol = $true },
    @{ Label = 'OK with Failed (mismatch)'; Response = "$id|OK`nomni-observation-outcome=Failed; reasons=none`nbody"; Exit = 1; Outcome = 'Failed'; Protocol = $true },
    @{ Label = 'OK with Unavailable (mismatch)'; Response = "$id|OK`nomni-observation-outcome=Unavailable; reasons=ZeroTests`nbody"; Exit = 1; Outcome = 'Failed'; Protocol = $true },
    @{ Label = 'marker not on the first line'; Response = "$id|ERROR`nbody`nomni-observation-outcome=Unavailable; reasons=ZeroTests"; Exit = 1; Outcome = 'Failed'; Protocol = $false },
    @{ Label = 'unexpected status line'; Response = "$id|MAYBE`nomni-observation-outcome=Passed; reasons=none"; Exit = 1; Outcome = 'Failed'; Protocol = $true },
    @{ Label = 'status only'; Response = "$id|OK"; Exit = 0; Outcome = 'Passed'; Protocol = $false }
)
foreach ($case in $cases) {
    $parsed = ConvertFrom-OmniAutomationResponse -RequestId $id -Response $case.Response
    Assert-Equal $case.Exit $parsed.ExitCode "$($case.Label) exit"
    Assert-Equal $case.Outcome $parsed.Outcome "$($case.Label) outcome"
    Assert-Equal ($case.Exit -eq 0) $parsed.Succeeded "$($case.Label) succeeded"
    Assert-Equal $case.Protocol (-not [string]::IsNullOrEmpty($parsed.ProtocolError)) "$($case.Label) protocol error"
}
$unavailable = ConvertFrom-OmniAutomationResponse -RequestId $id `
    -Response "$id|ERROR`nomni-observation-outcome=Unavailable; reasons=ExtraSceneLoaded,ZeroTests`nbody"
Assert-Equal 'ExtraSceneLoaded,ZeroTests' ($unavailable.Reasons -join ',') 'reasons are split'
Assert-Equal "omni-observation-outcome=Unavailable; reasons=ExtraSceneLoaded,ZeroTests`nbody" $unavailable.Body 'body keeps the marker line'

# 3. Aggregation of independent observations.
Assert-Equal 0 (Get-OmniAggregateExitCode -ExitCodes @(0, 0)) 'aggregate all passed'
Assert-Equal 2 (Get-OmniAggregateExitCode -ExitCodes @(0, 2)) 'aggregate passed and unavailable'
Assert-Equal 1 (Get-OmniAggregateExitCode -ExitCodes @(2, 1)) 'aggregate failed dominates'
Assert-Equal 1 (Get-OmniAggregateExitCode -ExitCodes @(0, 5)) 'aggregate unknown code is failed'
Assert-Equal 2 (Get-OmniAggregateExitCode -ExitCodes @()) 'aggregate empty is unavailable'
Assert-Equal 2 (Get-OmniAggregateExitCode -ExitCodes $null) 'aggregate null is unavailable'

# 4. The run_tests.ps1 filter rule: exact full name of an executed node, never a prefix.
function Import-ScriptFunction {
    param($Ast, [string]$Name)
    $definition = $Ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -eq $Name
    }, $true)
    if ($null -eq $definition) { throw "function $Name was not found" }
    . ([scriptblock]::Create($definition.Extent.Text))
    Set-Item -Path "function:script:$Name" -Value (Get-Item "function:$Name").ScriptBlock
}
Import-ScriptFunction -Ast $asts['run_tests.ps1'] -Name 'Test-RunTestsFilterMatched'
Import-ScriptFunction -Ast $asts['run_tests.ps1'] -Name 'Get-RunTestsXmlCount'
[xml]$document = @'
<test-run total="4" passed="3" failed="0" skipped="1" inconclusive="0">
  <test-suite type="TestSuite" name="Tests" fullname="Omni.A.Tests">
    <test-suite type="TestFixture" name="Fixture" fullname="Omni.A.Tests.Fixture">
      <test-suite type="ParameterizedMethod" name="Method" fullname="Omni.A.Tests.Fixture.Method">
        <test-case name="NamedCase" fullname="Omni.A.Tests.Fixture.NamedCase" result="Passed" />
      </test-suite>
      <test-case name="Other" fullname="Omni.A.Tests.Fixture.Other" result="Passed" />
      <test-case name="Ignored" fullname="Omni.A.Tests.Fixture.Ignored" result="Skipped" />
    </test-suite>
    <test-suite type="TestFixture" name="FixtureExtra" fullname="Omni.A.Tests.FixtureExtra">
      <test-case name="Case" fullname="Omni.A.Tests.FixtureExtra.Case" result="Passed" />
    </test-suite>
  </test-suite>
</test-run>
'@
Assert-Equal $true (Test-RunTestsFilterMatched -Document $document -FullName 'Omni.A.Tests.Fixture') 'filter fixture'
Assert-Equal $true (Test-RunTestsFilterMatched -Document $document -FullName 'Omni.A.Tests.Fixture.Method') 'filter parameterized method with named case'
Assert-Equal $true (Test-RunTestsFilterMatched -Document $document -FullName 'Omni.A.Tests.Fixture.Other') 'filter plain method (name attribute must not shadow the element name)'
Assert-Equal $true (Test-RunTestsFilterMatched -Document $document -FullName 'Omni.A.Tests.FixtureExtra.Case') 'filter plain method in another fixture'
Assert-Equal $false (Test-RunTestsFilterMatched -Document $document -FullName 'Omni.A.Tests.Fixture.Missing') 'filter absent method'
Assert-Equal $true (Test-RunTestsFilterMatched -Document $document -FullName 'Omni.A.Tests') 'filter namespace'
Assert-Equal $false (Test-RunTestsFilterMatched -Document $document -FullName 'Omni.A.Tests.Fix') 'filter prefix'
Assert-Equal $false (Test-RunTestsFilterMatched -Document $document -FullName 'Omni.A.Tests.Fixture.Ignored') 'filter skipped only'
Assert-Equal $false (Test-RunTestsFilterMatched -Document $document -FullName 'Omni.A.Tests.DoesNotExist') 'filter absent'
Assert-Equal 3 (Get-RunTestsXmlCount -Node $document.DocumentElement -Name 'passed') 'xml count'
Assert-Equal 0 (Get-RunTestsXmlCount -Node $document.DocumentElement -Name 'missing') 'xml missing count'

# 5. The stage runner reads Outcome only when the result has it (StrictMode-safe).
Import-ScriptFunction -Ast $asts['Invoke-OmniInteractionStageAcceptance.ps1'] -Name 'Get-ResultOutcome'
Import-ScriptFunction -Ast $asts['Invoke-OmniInteractionStageAcceptance.ps1'] -Name 'Get-ResultReasons'
Assert-Equal 'Passed' (Get-ResultOutcome -Result ([pscustomobject]@{ Succeeded = $true })) 'old result passed'
Assert-Equal 'Failed' (Get-ResultOutcome -Result ([pscustomobject]@{ Succeeded = $false })) 'old result failed'
Assert-Equal 'Failed' (Get-ResultOutcome -Result $null) 'no result'
Assert-Equal 'Unavailable' (Get-ResultOutcome -Result ([pscustomobject]@{ Succeeded = $false; Outcome = 'Unavailable' })) 'new result unavailable'
Assert-Equal '' (Get-ResultReasons -Result ([pscustomobject]@{ Succeeded = $false })) 'old result reasons'
Assert-Equal 'ExtraSceneLoaded,Compiling' (Get-ResultReasons -Result ([pscustomobject]@{ Reasons = [string[]]@('ExtraSceneLoaded', 'Compiling') })) 'new result reasons'

# 5b. -VerifyDelivery of the QA input driver: the verdict of the delivery log. A marker-less or disagreeing response
#     is never a pass; Unavailable keeps its reason; the parser never throws the type that means "nothing was sent".
$qaAst = $asts['Invoke-OmniUserQaInput.ps1']
foreach ($qaFunction in @('Throw-Arg', 'Get-QaKeyCodeName', 'ConvertFrom-QaDeliveryBody', 'Test-QaDeliveryMarker',
        'Get-QaFirstBodyDetail', 'Get-QaDeliveryStartVerdict', 'Get-QaDeliveryVerdict')) {
    Import-ScriptFunction -Ast $qaAst -Name $qaFunction
}
$qaText = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Invoke-OmniUserQaInput.ps1'))
$patternMatch = [regex]::Match($qaText, "\`$script:deliveryMarkerPattern='([^']+)'")
Assert-Equal $true $patternMatch.Success 'delivery marker pattern is defined'
$script:deliveryMarkerPattern = $patternMatch.Groups[1].Value
$session = '0123456789abcdef0123456789abcdef'
function New-DeliveryResult {
    param([string]$Outcome, [string[]]$Reasons, [string]$Body)
    return [pscustomobject]@{ Outcome = $Outcome; Reasons = [string[]]$Reasons; Body = $Body; Succeeded = ($Outcome -eq 'Passed') }
}
function New-DeliveryBody {
    param([string]$Outcome, [string[]]$Reasons, [string]$ObservationOutcome)
    $reasonText = if ($Reasons.Count -gt 0) { $Reasons -join ',' } else { 'none' }
    $json = ConvertTo-Json -Compress -InputObject ([ordered]@{
        session = $session; matchingSince = 1; eventsSince = 1; dropped = 0; testRunDuringSession = $false
        otherAutomationRequestsDuringSession = 0; sceneViewImguiEvents = 0; downElements = @('x'); events = @()
        subscribedRects = @(); mainWindowRect = @{ x = 0; y = 0; width = 10; height = 10 }
        observation = @{ outcome = $ObservationOutcome; detail = 'fixture' } })
    return "omni-observation-outcome=$Outcome; reasons=$reasonText`n$json"
}
$passedRead = New-DeliveryResult 'Passed' @() (New-DeliveryBody 'Passed' @() 'Passed')
$verdict = Get-QaDeliveryVerdict $passedRead
Assert-Equal 0 $verdict.exitCode 'read passed exit'
Assert-Equal 'Succeeded' $verdict.status 'read passed status'
$verdict = Get-QaDeliveryVerdict (New-DeliveryResult 'Passed' @() "stopped")
Assert-Equal 1 $verdict.exitCode 'read OK without a marker is not a pass'
Assert-Equal 'delivery_log_read_failed' $verdict.failure 'read OK without a marker failure'
$verdict = Get-QaDeliveryVerdict (New-DeliveryResult 'Passed' @() (New-DeliveryBody 'Passed' @() 'Unavailable'))
Assert-Equal 1 $verdict.exitCode 'read marker Passed but JSON Unavailable'
$verdict = Get-QaDeliveryVerdict (New-DeliveryResult 'Failed' @() (New-DeliveryBody 'Passed' @() 'Passed'))
Assert-Equal 1 $verdict.exitCode 'read marker disagrees with the reported outcome'
$verdict = Get-QaDeliveryVerdict (New-DeliveryResult 'Passed' @() "omni-observation-outcome=Passed; reasons=none`nnot json")
Assert-Equal 1 $verdict.exitCode 'read Passed with a broken JSON body'
$verdict = Get-QaDeliveryVerdict $null
Assert-Equal 1 $verdict.exitCode 'read null result'
$unavailableCases = @(
    @{ Reasons = @('InputNotDelivered'); Failure = 'input_not_delivered' },
    @{ Reasons = @('AssemblyReloadInterrupted'); Failure = 'delivery_log_interrupted' },
    @{ Reasons = @('ConcurrentAutomationRequest', 'InputNotDelivered'); Failure = 'delivery_concurrent_request' },
    @{ Reasons = @('TestRunActive'); Failure = 'delivery_test_run_active' },
    @{ Reasons = @('RequestNotAccepted'); Failure = 'delivery_log_unavailable' },
    @{ Reasons = @('EditorNotRunning'); Failure = 'delivery_log_unavailable' })
foreach ($case in $unavailableCases) {
    $label = $case.Reasons -join ','
    $verdict = Get-QaDeliveryVerdict (New-DeliveryResult 'Unavailable' $case.Reasons (New-DeliveryBody 'Unavailable' $case.Reasons 'Unavailable'))
    Assert-Equal 2 $verdict.exitCode "read unavailable exit: $label"
    Assert-Equal 'Unavailable' $verdict.status "read unavailable status: $label"
    Assert-Equal $case.Failure $verdict.failure "read unavailable failure: $label"
}
$runnerUnavailable = New-DeliveryResult 'Unavailable' @('RequestNotAccepted') "omni-observation-outcome=Unavailable; reasons=RequestNotAccepted`nUnity Editor did not accept the request"
$verdict = Get-QaDeliveryVerdict $runnerUnavailable
Assert-Equal 'delivery_log_unavailable' $verdict.failure 'read unavailable from the runner (no JSON)'
$verdict = Get-QaDeliveryVerdict (New-DeliveryResult 'Failed' @() "omni-observation-outcome=Failed; reasons=none`n$(New-DeliveryBody 'Failed' @() 'Failed')")
Assert-Equal 1 $verdict.exitCode 'read failed exit'
Assert-Equal 'delivery_log_read_failed' $verdict.failure 'read failed failure'

$startGood = New-DeliveryResult 'Passed' @() (New-DeliveryBody 'Passed' @() 'Passed')
$startVerdict = Get-QaDeliveryStartVerdict $startGood
Assert-Equal $true $startVerdict.proceed 'start passed proceeds'
$badSession = New-DeliveryResult 'Passed' @() ((New-DeliveryBody 'Passed' @() 'Passed').Replace($session, 'NOT-A-SESSION'))
$startVerdict = Get-QaDeliveryStartVerdict $badSession
Assert-Equal $false $startVerdict.proceed 'start with an invalid session does not proceed'
Assert-Equal 3 $startVerdict.exitCode 'start with an invalid session exit'
$startVerdict = Get-QaDeliveryStartVerdict (New-DeliveryResult 'Unavailable' @('ObservationAlreadyRunning') (New-DeliveryBody 'Unavailable' @('ObservationAlreadyRunning') 'Unavailable'))
Assert-Equal 2 $startVerdict.exitCode 'start busy exit'
Assert-Equal 'delivery_log_busy' $startVerdict.failure 'start busy failure'
$startVerdict = Get-QaDeliveryStartVerdict (New-DeliveryResult 'Unavailable' @('RequestNotAccepted') "omni-observation-outcome=Unavailable; reasons=RequestNotAccepted`nx")
Assert-Equal 2 $startVerdict.exitCode 'start unavailable exit'
Assert-Equal 'delivery_log_unavailable' $startVerdict.failure 'start unavailable failure'
$startVerdict = Get-QaDeliveryStartVerdict (New-DeliveryResult 'Failed' @() "omni-observation-outcome=Failed; reasons=none`nno window")
Assert-Equal 3 $startVerdict.exitCode 'start failed exit (nothing was sent)'
Assert-Equal 'delivery_log_start_failed' $startVerdict.failure 'start failed failure'
$startVerdict = Get-QaDeliveryStartVerdict (New-DeliveryResult 'Passed' @() 'OK without a marker')
Assert-Equal 3 $startVerdict.exitCode 'start without a marker is not usable'

$parseFailure = $null
try { [void](ConvertFrom-QaDeliveryBody "omni-observation-outcome=Passed; reasons=none`n{ broken json") } catch { $parseFailure = $_.Exception }
Assert-Equal $true ($null -ne $parseFailure) 'a broken body throws'
Assert-Equal $false ($parseFailure -is [System.ArgumentException]) 'a broken body does not throw ArgumentException (exit 3 would claim nothing was sent)'
Assert-Equal $true ($parseFailure -is [System.InvalidOperationException]) 'a broken body throws InvalidOperationException'
foreach ($keyCase in @(@('w', 'W'), @('W', 'W'), @('5', 'Alpha5'), @('esc', 'Escape'), @('pageup', 'PageUp'),
        @('f12', 'F12'), @('left', 'LeftArrow'), @('enter', 'Return'))) {
    Assert-Equal $keyCase[1] (Get-QaKeyCodeName $keyCase[0]) "key code name of $($keyCase[0])"
}
$unsupportedKey = $null
try { [void](Get-QaKeyCodeName '[') } catch { $unsupportedKey = $_.Exception }
Assert-Equal $true ($unsupportedKey -is [System.ArgumentException]) 'an unsupported key is an argument error'

# 6. Without an Editor for the project, the command runner answers Unavailable (2) at once and
#    writes no request (a written request would wait for the whole timeout and then run later as a
#    ghost request). The runner is copied under a temporary project root that no Editor has open.
$fakeRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('omni-no-editor-' + [Guid]::NewGuid().ToString('N'))
$fakeTools = Join-Path $fakeRoot 'Tools'
New-Item -ItemType Directory -Force -Path $fakeTools | Out-Null
try {
    foreach ($name in @('Invoke-OmniOpenEditorCommand.ps1', 'OmniObservationOutcome.ps1')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $fakeTools
    }
    $noEditorWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $noEditorOutput = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $fakeTools 'Invoke-OmniOpenEditorCommand.ps1') -Command 'editor-state' -TimeoutSeconds 60 2>&1
    $noEditorExit = $LASTEXITCODE
    $noEditorWatch.Stop()
    Assert-Equal 2 $noEditorExit 'no editor exit code'
    Assert-Equal $true (($noEditorOutput | Out-String) -match '(?m)^omni-observation-outcome=Unavailable; reasons=EditorNotRunning\r?$') 'no editor marker'
    Assert-Equal $true ($noEditorWatch.Elapsed.TotalSeconds -lt 30) 'no editor answers before the timeout'
    Assert-Equal $false (Test-Path -LiteralPath (Join-Path $fakeRoot 'Temp\OmniOpenEditorAutomation\request.txt')) 'no editor request file'

    # 6b. The pointer-log grammar is validated by the runner before anything is written. An invalid command stops at
    #     parameter binding (exit 1, never the Editor-less exit 2); a valid one gets as far as the Editor check (exit 2).
    $hex = '0123456789abcdef0123456789abcdef'
    $invalidPointerLog = @(
        'pointer-log-read:XYZ',
        ('pointer-log-read:' + $hex.ToUpperInvariant()),
        ('pointer-log-read:' + $hex + '|12345678901234567890'),
        ('pointer-log-read:' + $hex + '|1|Down'),
        ('pointer-log-read:' + $hex + '|1|Down:0,Down:0,Down:0,Down:0,Down:0,Down:0,Down:0,Down:0,Down:0'),
        'pointer-log-start:a|b',
        'pointer-log-start:',
        ('pointer-log-start:' + ('a' * 65)),
        'pointer-log-stop:',
        'pointer-log-stop',
        ('pointer-log-stop:' + $hex.ToUpperInvariant()))
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    foreach ($invalid in $invalidPointerLog) {
        $null = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $fakeTools 'Invoke-OmniOpenEditorCommand.ps1') -Command $invalid -TimeoutSeconds 60 2>&1
        Assert-Equal 1 $LASTEXITCODE "invalid pointer-log command is rejected: $invalid"
    }
    $ErrorActionPreference = $previousErrorAction
    $validPointerLog = @(
        'pointer-log-start',
        'pointer-log-start:SceneView',
        'pointer-log-read',
        ('pointer-log-read:' + $hex),
        ('pointer-log-read:' + $hex + '|638000000000000000'),
        ('pointer-log-read:' + $hex + '|1|Down:0,KeyDown:W'),
        ('pointer-log-stop:' + $hex))
    foreach ($valid in $validPointerLog) {
        $null = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $fakeTools 'Invoke-OmniOpenEditorCommand.ps1') -Command $valid -TimeoutSeconds 60 2>&1
        Assert-Equal 2 $LASTEXITCODE "valid pointer-log command reaches the Editor check: $valid"
    }
    Assert-Equal $false (Test-Path -LiteralPath (Join-Path $fakeRoot 'Temp\OmniOpenEditorAutomation\request.txt')) 'pointer-log commands write no request without an Editor'
} finally {
    Remove-Item -LiteralPath $fakeRoot -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:failures.Count -gt 0) {
    "Test-OmniObservationOutcome: FAILED $($script:failures.Count) of $($script:checks) checks"
    foreach ($failure in $script:failures) { "  FAIL $failure" }
    exit 1
}
"Test-OmniObservationOutcome: PASSED $($script:checks) checks"
exit 0
