$ErrorActionPreference = 'Stop'
$root = 'TestResults/SpatialRefactor/Phase03-20260927'
$baseline = Get-Content -Raw -Encoding UTF8 "$root/baseline/workspace.json" | ConvertFrom-Json
$hashes = Get-Content -Raw -Encoding UTF8 "$root/candidate/hash-comparison.json" | ConvertFrom-Json
$before = Get-Content -Raw -Encoding UTF8 "$root/baseline/acceptance-state.json" | ConvertFrom-Json
$after = Get-Content -Raw -Encoding UTF8 "$root/candidate/acceptance-state.json" | ConvertFrom-Json
$beforeViewId = $before.sceneViews[0].viewEntityId
$afterViewId = $after.sceneViews[0].viewEntityId
$before.sceneViews[0].viewEntityId = 0
$after.sceneViews[0].viewEntityId = 0
$stateDifferences = @($before.PSObject.Properties.Name | Where-Object {
    ($before.$_ | ConvertTo-Json -Depth 30 -Compress) -ne ($after.$_ | ConvertTo-Json -Depth 30 -Compress)
})
if ($stateDifferences.Count -ne 0) { throw "Unexpected acceptance-state changes: $stateDifferences" }
$lines = Get-Content -Encoding UTF8 "$root/candidate/Editor.log"
$tundraEntries = @($lines | Select-String -Pattern 'Tundra build success')
$errors = @($lines | Select-String -Pattern 'error CS')
$recent = $lines | Select-Object -Skip $tundraEntries[-2].LineNumber
$warnings = @($recent | Where-Object { $_ -match 'warning CS' } | Sort-Object -Unique)
$knownWarnings = @(Get-Content -Encoding UTF8 'TestResults/SpatialRefactor/Phase02-20260927/candidate/compiler-warnings.txt')
$newWarnings = @($warnings | Where-Object { $_ -notin $knownWarnings })
if ($errors.Count -gt 0 -or $newWarnings.Count -gt 0) { throw 'Unexpected compiler diagnostics.' }
$compileResponse = Get-Content -Raw -Encoding UTF8 'work/SpatialRefactor/Phase03/end-edit-response.json' | ConvertFrom-Json
if (!$compileResponse.Succeeded -or $compileResponse.Body -notmatch 'tundraCompletions=1') { throw 'Missing compile completion.' }
[xml]$baseXml = Get-Content -Raw -Encoding UTF8 "$root/baseline/brg-resident/results.xml"
[xml]$candidateXml = Get-Content -Raw -Encoding UTF8 "$root/candidate/brg-resident/results.xml"
$cases = @($candidateXml.SelectNodes('//test-case'))
$baseCases = @($baseXml.SelectNodes('//test-case'))
if ($cases.Count -ne 134 -or @($cases | Where-Object {$_.result -ne 'Passed'}).Count -ne 0) { throw 'Unexpected candidate cases.' }
$fixtures = @($cases | Group-Object classname | ForEach-Object {
    [pscustomobject]@{fixture=$_.Name;passed=$_.Count;failed=0;skipped=0}
})
$expectedMethods = @('BrgSamplePosition_ResidentPointUsesNearestRotatedScaledSpace',
    'BrgSamplePosition_MappedPositionOverflowIsRejectedWithReason',
    'Contract_FiniteOriginsWithOverflowingDifference_AreRejected',
    'Component_InvalidVolumeClearsOverrideAndRecoversWithoutChangingSharedProfile')
foreach ($method in $expectedMethods) {
    if (@($cases | Where-Object {$_.fullname.EndsWith('.' + $method)}).Count -ne 1) { throw "Missing $method" }
}
$anchorCases = @($cases | Where-Object {$_.fullname.Contains('.BrgSamplePosition_ExplicitProbeAnchorOverridesMappedSpace(')})
if ($anchorCases.Count -ne 2) { throw 'Missing parameterized anchor cases.' }
$formerFailures = @($baseCases | Where-Object {$_.result -eq 'Failed'} | ForEach-Object {$_.fullname})
if (@($cases | Where-Object {$_.fullname -in $formerFailures -and $_.result -eq 'Passed'}).Count -ne 21) { throw 'Baseline failures not all resolved.' }
$expectedChanged = @(
    'Assets/Development/Tests/EditMode/OmniManager/OmniAdaptiveProbeVolumeSpaceTests.cs',
    'Assets/Development/Tests/EditMode/OmniManager/OmniLightProbeSpaceValidatorTests.cs',
    'Assets/Development/Tests/EditMode/OmniRuntime/BatchRendering/OmniLightProbeSpaceTests.cs')
if ($hashes.changes.Count -ne 3 -or @($hashes.changes | Where-Object {$_.path -notin $expectedChanged}).Count -ne 0) { throw 'Unexpected hash changes.' }
$temporaryAssets = @(Get-ChildItem Assets/Development/Tests/Fixtures -File -Filter 'OmniLightProbeSpaceValidator*.unity*') +
    @(Get-ChildItem Assets/Omni/Verification/Generated/Lighting -File -Filter 'APV-Test-*.unity*')
if ($temporaryAssets.Count -ne 0) { throw 'Temporary test Scene assets remain.' }
$summary = [ordered]@{
    phase='Phase03';head=$baseline.head;productionChanged=$false
    baseline=@{total=129;passed=108;failed=21;skipped=0;failureKind='Validator additive Scene setup before assertions'}
    candidate=@{total=134;passed=134;failed=0;skipped=0;fixtures=$fixtures}
    newCasesNet=5;newMethodsVerified=$expectedMethods;anchorCases=@($anchorCases | ForEach-Object {$_.fullname})
    formerlyFailingCasesNowPassed=21
    compile=@{latestTundraLine=$tundraEntries[-1].LineNumber;latestTundra=$tundraEntries[-1].Line;errors=$errors.Count;warningUnique=$warnings.Count;newWarnings=$newWarnings;batchResponse=$compileResponse.Body}
    baselineFiles=$hashes.compared;unchangedFiles=$hashes.unchanged;changes=$hashes.changes
    acceptanceState=@{unexpectedDifferences=$stateDifferences;previousViewEntityId=$beforeViewId;currentViewEntityId=$afterViewId;restored=$true}
    temporarySceneAssetsRemaining=$temporaryAssets.Count
    notRun=@('SH direction','APV GPU and streaming','bake compatibility','Player','performance')
}
$summary | ConvertTo-Json -Depth 20 | Set-Content -Encoding UTF8 "$root/verification-summary.json"
Copy-Item 'work/SpatialRefactor/Phase03/begin-edit-response.json' "$root/candidate/batch-begin.json"
Copy-Item 'work/SpatialRefactor/Phase03/end-edit-response.json' "$root/candidate/batch-end.json"
$summary | ConvertTo-Json -Depth 8
