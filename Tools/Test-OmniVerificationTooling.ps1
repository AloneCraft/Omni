# Exercise quarantine, restoration, and expiration without starting Unity.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'OmniVerificationTooling.ps1')
$fixture = Join-Path (Split-Path -Parent $PSScriptRoot) "TestResults/VerificationTooling/Acceptance/Gc-$([Guid]::NewGuid().ToString('N'))"
$responses = Join-Path $fixture 'Temp/OmniOpenEditorAutomation/responses'
[IO.Directory]::CreateDirectory($responses) | Out-Null
$id = '0123456789abcdef0123456789abcdef'
$path = Join-Path $responses "$id.txt"
$response = [pscustomobject]@{ RequestId = $id; OwnedResponsePath = $path; RawResponse = "$id|OK`nfixture" }
[IO.File]::WriteAllText($path, "$id|OK`nother body")
if ((Move-OmniOwnedResponse $fixture $response) -or !(Test-Path -LiteralPath $path)) {
    throw 'An unacknowledged response was moved.'
}
[IO.File]::WriteAllText($path, $response.RawResponse)
$quarantined = Move-OmniOwnedResponse $fixture $response
if (!$quarantined -or (Test-Path -LiteralPath $path) -or !(Test-Path -LiteralPath $quarantined)) {
    throw 'An acknowledged response was not quarantined.'
}
$unowned = Join-Path (Split-Path -Parent $quarantined) 'notes.txt'
[IO.File]::WriteAllText($unowned, 'keep this')
if (@(Invoke-OmniResponseGc $fixture -Apply).Count -ne 0) { throw 'A fresh response was removed.' }
$restored = Restore-OmniOwnedResponse $fixture (Split-Path -Leaf $quarantined)
if ($restored -ine $path -or [IO.File]::ReadAllText($restored) -cne $response.RawResponse -or
    (Test-Path -LiteralPath "$quarantined.sha256")) {
    throw 'The restored response did not match.'
}
$quarantined = Move-OmniOwnedResponse $fixture $response
$future = [DateTime]::UtcNow.AddDays(8)
$unverified = Join-Path (Split-Path -Parent $quarantined) '20000101000000-abcdefabcdefabcdefabcdefabcdefab.txt'
[IO.File]::WriteAllText($unverified, 'Keep this file without a receipt.')
[IO.File]::WriteAllText($quarantined, 'Keep this modified response.')
if (@(Invoke-OmniResponseGc $fixture -Now $future -Apply).Count -ne 0 -or
    !(Test-Path -LiteralPath $unverified) -or !(Test-Path -LiteralPath $quarantined)) {
    throw 'Collection accepted an expired file without verified ownership or with changed content.'
}
[IO.File]::WriteAllText($quarantined, $response.RawResponse)
$dryRun = @(Invoke-OmniResponseGc $fixture -Now $future)
if ($dryRun.Count -ne 1 -or $dryRun[0].Removed -or !(Test-Path -LiteralPath $quarantined)) {
    throw 'Dry run did not preserve an expired response.'
}
$removed = @(Invoke-OmniResponseGc $fixture -Now $future -Apply)
if ($removed.Count -ne 1 -or !$removed[0].Removed -or (Test-Path -LiteralPath $quarantined) -or
    (Test-Path -LiteralPath "$quarantined.sha256") -or !(Test-Path -LiteralPath $unverified) -or
    !(Test-Path -LiteralPath $unowned) -or @(Invoke-OmniResponseGc $fixture -Now $future -Apply).Count -ne 0) {
    throw 'Collection did not remove exactly one owned response.'
}
if ((Get-OmniToolingSelection $fixture 'Auto') -ne 'Legacy') { throw 'An uncalibrated project selected the optimized mode.' }
$fixtureTools = Join-Path $fixture 'Tools'
$settings = Join-Path $fixture 'ProjectSettings'
[IO.Directory]::CreateDirectory($fixtureTools) | Out-Null
[IO.Directory]::CreateDirectory($settings) | Out-Null
foreach ($file in 'run_tests.ps1','Invoke-OmniOpenEditorCommand.ps1','Invoke-OmniVerificationToolMaintenance.ps1',
    'OmniObservationOutcome.ps1','OmniVerificationTooling.ps1') {
    [IO.File]::WriteAllText((Join-Path $fixtureTools $file), 'fixture')
}
$version = Join-Path $settings 'ProjectVersion.txt'
[IO.File]::WriteAllText($version, '6000.6.8f1')
Write-OmniToolingRun $fixture @{ Requests = 19; Mode = 'Legacy'; ExitCode = 0 }
if (Test-OmniToolingCalibrationNeeded $fixture 20) { throw 'Tuning was triggered before the history threshold.' }
Write-OmniToolingRun $fixture @{ Requests = 1; Mode = 'Legacy'; ExitCode = 0 }
if (!(Test-OmniToolingCalibrationNeeded $fixture 20)) { throw 'The history threshold did not trigger tuning.' }
$policy = Join-Path (Get-OmniToolingDirectory $fixture) 'selection.json'
$key = Get-OmniToolingKey $fixture
[IO.File]::WriteAllText($policy, (@{ Key = $key; Accepted = $true } | ConvertTo-Json))
if ((Get-OmniToolingSelection $fixture 'Auto') -ne 'InProcess' -or (Test-OmniToolingCalibrationNeeded $fixture 20)) {
    throw 'The validated selection was not reused.'
}
[IO.File]::WriteAllText($version, '6000.6.9f1')
if ((Get-OmniToolingSelection $fixture 'Auto') -ne 'Legacy' -or !(Test-OmniToolingCalibrationNeeded $fixture 20)) {
    throw 'A changed dependency did not invalidate the selection.'
}
"Verification tooling lifecycle passed: $fixture"
