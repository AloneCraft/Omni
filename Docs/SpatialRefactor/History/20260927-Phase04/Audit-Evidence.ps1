$ErrorActionPreference = 'Stop'
$phaseWork = 'work/SpatialRefactor/Phase04'
$phase3Root = 'TestResults/SpatialRefactor/Phase03-20260927'
$start = Get-Content -Raw -Encoding UTF8 "$phaseWork/workspace-start.json" | ConvertFrom-Json
$drift = @(foreach ($entry in $start.files) {
    $actual = if (Test-Path -LiteralPath $entry.path) { (Get-FileHash -LiteralPath $entry.path -Algorithm SHA256).Hash } else { 'MISSING' }
    if ($actual -ne $entry.sha256) { [pscustomobject]@{path=$entry.path;before=$entry.sha256;after=$actual} }
})
if ($drift.Count -ne 0) { throw "Phase04 changed baseline files: $($drift | ConvertTo-Json -Compress)" }
$phase3Summary = Get-Content -Raw -Encoding UTF8 "$phase3Root/verification-summary.json" | ConvertFrom-Json
$xmlRecords = @(foreach ($stage in @('baseline','candidate')) {
    $live = "$phase3Root/$stage/brg-resident/results.xml"
    $archived = "Docs/SpatialRefactor/History/20260927-Phase03/$stage-results.xml"
    $digest = (Get-FileHash -LiteralPath $live -Algorithm SHA256).Hash
    if ($digest -ne (Get-FileHash -LiteralPath $archived -Algorithm SHA256).Hash) { throw 'Archived result XML differs.' }
    [xml]$xml = Get-Content -Raw -Encoding UTF8 $live
    $cases = @($xml.SelectNodes('//test-case'))
    $failures = @($cases | Where-Object {$_.result -eq 'Failed'})
    $skipped = @($cases | Where-Object {$_.result -eq 'Skipped'})
    [pscustomobject]@{stage=$stage;sha256=$digest;declaredTotal=[int]$xml.'test-run'.total;actualCases=$cases.Count;passed=@($cases | Where-Object {$_.result -eq 'Passed'}).Count;failed=$failures.Count;skipped=$skipped.Count;startUtc=$xml.'test-run'.'start-time';endUtc=$xml.'test-run'.'end-time'}
})
if ($xmlRecords[0].actualCases -ne 129 -or $xmlRecords[0].failed -ne 21 -or $xmlRecords[1].actualCases -ne 134 -or $xmlRecords[1].passed -ne 134 -or $xmlRecords[1].skipped -ne 0) { throw 'Unexpected recorded test results.' }
$sourceHashes = @(foreach ($entry in $phase3Summary.changes) {
    $actual = (Get-FileHash -LiteralPath $entry.path -Algorithm SHA256).Hash
    if ($actual -ne $entry.after) { throw 'Test source changed since verified run.' }
    [pscustomobject]@{path=$entry.path;verifiedSha256=$entry.after;currentSha256=$actual}
})
$log = Get-Content -Encoding UTF8 "$phase3Root/candidate/Editor.log"
$tundra = @($log | Select-String -Pattern 'Tundra build success')
$errors = @($log | Select-String -Pattern 'error CS')
if ($tundra[-1].LineNumber -ne $phase3Summary.compile.latestTundraLine -or $errors.Count -ne 0) { throw 'Stored compile evidence mismatch.' }
$stateBefore = Get-Content -Raw -Encoding UTF8 "$phase3Root/baseline/acceptance-state.json" | ConvertFrom-Json
$stateAfter = Get-Content -Raw -Encoding UTF8 "$phase3Root/candidate/acceptance-state.json" | ConvertFrom-Json
$stateBefore.sceneViews[0].viewEntityId = 0
$stateAfter.sceneViews[0].viewEntityId = 0
$unexpectedState = @($stateBefore.PSObject.Properties.Name | Where-Object {
    ($stateBefore.$_ | ConvertTo-Json -Depth 30 -Compress) -ne ($stateAfter.$_ | ConvertTo-Json -Depth 30 -Compress)
})
if ($unexpectedState.Count -gt 0) { throw 'Stored acceptance-state restoration mismatch.' }
$gitignoreHash = (Get-FileHash -LiteralPath '.gitignore').Hash
if ($gitignoreHash -ne $start.unownedGitignoreHash) { throw 'Unowned gitignore changed.' }
$existingStaged = @(git diff --cached --name-status)
if (($existingStaged -join "`n") -ne ($start.existingStaged -join "`n")) { throw 'Unowned staged state changed.' }
$assetDelta = @(git diff --name-only bdedd18d4be17193b111a5be693691a7fc2a2f30 HEAD -- Assets Packages ProjectSettings Tools)
$expectedAssets = @(
    'Assets/Omni/Runtime/RadialProjectionContract.cs',
    'Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs',
    'Assets/Development/Tests/EditMode/OmniManager/RadialProjectionContractTests.cs',
    'Assets/Development/Tests/EditMode/OmniManager/RadialProjectionContractTests.cs.meta',
    'Assets/Development/Tests/EditMode/OmniManager/OmniAdaptiveProbeVolumeSpaceTests.cs',
    'Assets/Development/Tests/EditMode/OmniManager/OmniLightProbeSpaceValidatorTests.cs',
    'Assets/Development/Tests/EditMode/OmniRuntime/BatchRendering/OmniLightProbeSpaceTests.cs')
if ($assetDelta.Count -ne 7 -or @($assetDelta | Where-Object {$_ -notin $expectedAssets}).Count -ne 0) { throw 'Unexpected committed asset scope.' }
$record = [ordered]@{
    phase='Phase04';capturedUtc=[DateTime]::UtcNow.ToString('o');head=(git rev-parse HEAD);branch=(git branch --show-current)
    phase02Commit='51a2ec1f6ddc3117aa2cf555e2fda08debcc81bb';phase03Commit='68af02e21fb3abf4e727ab64a7859aafc9eab4fc'
    baselineCompared=$start.files.Count;phase03ToCurrentUnexpectedDrift=$start.unexpectedDrift;phase04UnexpectedDrift=$drift
    phase03Xml=$xmlRecords;phase03CurrentTestHashes=$sourceHashes
    savedCompile=@{source="$phase3Root/candidate/Editor.log";latestTundraLine=$tundra[-1].LineNumber;errors=$errors.Count;newWarningCount=$phase3Summary.compile.newWarnings.Count}
    savedEditorRestoreUnexpectedDifferences=$unexpectedState;editorCommandsRunInPhase04=0;testsRerunInPhase04=0
    phase02And03CommittedAssetChanges=$assetDelta;unownedGitignoreHash=$gitignoreHash;unownedStaged=$existingStaged
    charterSha256=(Get-FileHash Docs/SpatialRefactor/Charter.md).Hash
}
$record | ConvertTo-Json -Depth 15 | Set-Content -Encoding UTF8 "$phaseWork/verification-summary.json"
$record | ConvertTo-Json -Depth 8
