param(
    [string]$ProjectPath = (Split-Path -Parent $PSScriptRoot),
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path -LiteralPath $ProjectPath).Path
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $projectRoot ('TestResults\DecalInjectorOffline\' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
}
$runDirectory = [IO.Path]::GetFullPath($OutputPath)
$allowedResultsRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot 'TestResults')) + [IO.Path]::DirectorySeparatorChar
if (!$runDirectory.StartsWith($allowedResultsRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'OutputPath must be below this project TestResults directory.'
}
if (Test-Path -LiteralPath $runDirectory) { throw "Output directory already exists: $runDirectory" }
$null = New-Item -ItemType Directory -Path $runDirectory
$utf8 = [Text.UTF8Encoding]::new($false)
$startedUtc = [DateTime]::UtcNow

$injectorPath = Join-Path $projectRoot 'Assets\Omni\Converter\OmniShaderGraphInjector.cs'
$testsPath = Join-Path $projectRoot 'Assets\Development\Tests\EditMode\OmniManager\ShaderPatcherCorpusTests.cs'
$injectorHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $injectorPath).Hash
$fixtureHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $testsPath).Hash
[string]$injectorSource = Get-Content -Raw -Encoding UTF8 -LiteralPath $injectorPath
[string]$testSource = Get-Content -Raw -Encoding UTF8 -LiteralPath $testsPath
$fixtureDeclaration = 'private static string CreateDecalContractGraph()'
$fixtureStart = $testSource.IndexOf($fixtureDeclaration, [StringComparison]::Ordinal)
if ($fixtureStart -lt 0) { throw 'EditMode Decal fixture declaration was not found.' }
$fixtureEnd = $testSource.IndexOf('[Test]', $fixtureStart, [StringComparison]::Ordinal)
if ($fixtureEnd -lt 0) { throw 'EditMode Decal fixture end was not found.' }
$fixtureMethod = $testSource.Substring($fixtureStart, $fixtureEnd - $fixtureStart).Trim()
$fixtureMethod = $fixtureMethod.Replace($fixtureDeclaration, 'public static string CreateDecalContractGraph()')

# 実Injectorをそのままコンパイルし、Unityへの唯一の依存である情報ログだけを置き換えます。
$harness = @'
namespace UnityEngine
{
    public static class Debug { public static void Log(object value) { } }
}
public static class OmniDecalOfflineFixture
{
    public static bool Validate(string text, out string reason) =>
        Omni.Converter.OmniShaderGraphInjector.TryValidateDecalProjectorGraph(text, out reason);
'@ + [Environment]::NewLine + $fixtureMethod + [Environment]::NewLine + '}'
Add-Type -TypeDefinition ($injectorSource + [Environment]::NewLine + $harness) -ErrorAction Stop

$results = [Collections.Generic.List[object]]::new()
function Assert-Contract([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
}
function Write-TestGraph([string]$Name, [string]$Text) {
    $path = Join-Path $runDirectory ($Name + '.shadergraph')
    [IO.File]::WriteAllText($path, $Text, $utf8)
    return $path
}
function Assert-GeneratedContract([string]$Path) {
    [string]$text = Get-Content -Raw -Encoding UTF8 -LiteralPath $Path
    $reason = ''
    Assert-Contract ([OmniDecalOfflineFixture]::Validate($text, [ref]$reason)) $reason
    return $text
}
function Assert-RejectedGraph([string]$Path, [string]$ExpectedReason) {
    [string]$before = Get-Content -Raw -Encoding UTF8 -LiteralPath $Path
    $rejected = $false
    $reason = ''
    try {
        [Omni.Converter.OmniShaderGraphInjector]::InjectRadialWarp($Path)
    }
    catch {
        $cause = $_.Exception.GetBaseException()
        if ($cause -isnot [IO.InvalidDataException]) { throw }
        $rejected = $true
        $reason = $cause.Message
    }
    Assert-Contract $rejected 'Unsupported Graph was accepted.'
    Assert-Contract ($reason.Contains($ExpectedReason)) ("Unexpected rejection: " + $reason)
    Assert-Contract ($before -ceq [IO.File]::ReadAllText($Path)) 'Rejected Graph was changed.'
    return $reason
}
function Run-ContractCase([string]$Name, [scriptblock]$Body) {
    $caseStarted = [DateTime]::UtcNow
    try {
        $evidence = & $Body
        $results.Add([pscustomobject]@{
            name = $Name; passed = $true; evidence = $evidence
            seconds = ([DateTime]::UtcNow - $caseStarted).TotalSeconds
        })
    }
    catch {
        $results.Add([pscustomobject]@{
            name = $Name; passed = $false; error = $_.Exception.GetBaseException().Message
            seconds = ([DateTime]::UtcNow - $caseStarted).TotalSeconds
        })
    }
}

$urpDirectories = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'Library\PackageCache') -Directory -Filter 'com.unity.render-pipelines.universal@*')
if ($urpDirectories.Count -ne 1) { throw 'Expected exactly one installed URP package directory.' }
$realCases = [ordered]@{
    'urp-package' = Join-Path $urpDirectories[0].FullName 'Shaders\Decal.shadergraph'
    'terminal-source' = Join-Path $projectRoot 'Assets\Scenes\Terminal\Shaders\Decal_Graph.shadergraph'
    'terminal-generated' = Join-Path $projectRoot 'Assets\Radial\User\Scenes\Terminal\Shaders\Decal_Graph.shadergraph'
    'checker-source' = Join-Path $projectRoot 'Assets\Omni\Verification\Generated\Shaders\DecalChecker_Source.shadergraph'
}
foreach ($entry in $realCases.GetEnumerator()) {
    Run-ContractCase ('real-' + $entry.Key) {
        $sourceHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $entry.Value).Hash
        $copy = Write-TestGraph ('real-' + $entry.Key) ([IO.File]::ReadAllText($entry.Value))
        [Omni.Converter.OmniShaderGraphInjector]::InjectRadialWarp($copy)
        $generated = Assert-GeneratedContract $copy
        [Omni.Converter.OmniShaderGraphInjector]::InjectRadialWarp($copy)
        Assert-Contract ($generated -ceq [IO.File]::ReadAllText($copy)) 'Valid Graph is not idempotent.'
        Assert-Contract ($sourceHash -eq (Get-FileHash -Algorithm SHA256 -LiteralPath $entry.Value).Hash) 'Source asset changed.'
        [pscustomobject]@{ source = $entry.Value; sourceSha256 = $sourceHash; generatedCopy = $copy; idempotent = $true }
    }
}

$fixture = [OmniDecalOfflineFixture]::CreateDecalContractGraph()
Run-ContractCase 'alpha-value-and-idempotence' {
    $copy = Write-TestGraph 'alpha-value' $fixture
    [Omni.Converter.OmniShaderGraphInjector]::InjectRadialWarp($copy)
    $generated = Assert-GeneratedContract $copy
    Assert-Contract ([regex]::IsMatch($generated, '"m_DisplayName":"OriginalAlpha"[^}]*"m_Value":0\.25')) 'UI Alpha 0.25 was not preserved.'
    [Omni.Converter.OmniShaderGraphInjector]::InjectRadialWarp($copy)
    Assert-Contract ($generated -ceq [IO.File]::ReadAllText($copy)) 'Reinjection changed the valid Graph.'
    [pscustomobject]@{ graph = $copy; alpha = 0.25; idempotent = $true }
}

Run-ContractCase 'connected-alpha-source-preserved' {
    $edge = '{"m_OutputSlot":{"m_Node":{"m_Id":"source"},"m_SlotId":0},"m_InputSlot":{"m_Node":{"m_Id":"alpha"},"m_SlotId":0}}'
    $connected = $fixture.Replace('"m_Nodes":[{"m_Id":"alpha"}]', '"m_Nodes":[{"m_Id":"alpha"},{"m_Id":"source"}]').Replace('"m_Edges":[]', '"m_Edges":[' + $edge + ']')
    $connected += "`n`n" + '{"m_Type":"UnityEditor.ShaderGraph.Vector1Node","m_ObjectId":"source","m_Slots":[{"m_Id":"source-slot"}]}'
    $connected += "`n`n" + '{"m_Type":"UnityEditor.ShaderGraph.Vector1MaterialSlot","m_ObjectId":"source-slot","m_Id":0,"m_SlotType":1,"m_StageCapability":3,"m_Value":0.75,"m_DefaultValue":0.0}'
    $copy = Write-TestGraph 'connected-alpha' $connected
    [Omni.Converter.OmniShaderGraphInjector]::InjectRadialWarp($copy)
    $generated = Assert-GeneratedContract $copy
    Assert-Contract (!$generated.Contains($edge)) 'Original Alpha connection was not routed through the identity function.'
    Assert-Contract ($generated.Contains('"m_OutputSlot":{"m_Node":{"m_Id":"source"},"m_SlotId":0}')) 'Original Alpha source edge was lost.'
    [Omni.Converter.OmniShaderGraphInjector]::InjectRadialWarp($copy)
    Assert-Contract ($generated -ceq [IO.File]::ReadAllText($copy)) 'Connected Graph is not idempotent.'
    [pscustomobject]@{ graph = $copy; originalSourcePreserved = $true; idempotent = $true }
}

$unsupported = @(
    @{ name = 'inactive-alpha'; text = $fixture.Replace('"affectsAlbedo":true', '"affectsAlbedo":false'); reason = 'Alpha is not active' },
    @{ name = 'missing-slot'; text = $fixture.Replace('"m_Slots":[{"m_Id":"alpha-slot"}]', '"m_Slots":[]'); reason = 'Alpha slot' },
    @{ name = 'missing-fragment-block'; text = $fixture.Replace('"m_Blocks":[{"m_Id":"alpha"}]', '"m_Blocks":[]'); reason = 'fragment context' },
    @{ name = 'invalid-source'; text = $fixture.Replace('"m_Edges":[]', '"m_Edges":[{"m_OutputSlot":{"m_Node":{"m_Id":"missing"},"m_SlotId":0},"m_InputSlot":{"m_Node":{"m_Id":"alpha"},"m_SlotId":0}}]'); reason = 'Alpha source' }
)
foreach ($case in $unsupported) {
    Run-ContractCase $case.name {
        $copy = Write-TestGraph $case.name $case.text
        $reason = Assert-RejectedGraph $copy $case.reason
        [pscustomobject]@{ graph = $copy; rejection = $reason; unchanged = $true }
    }
}
foreach ($unregistered in @($false, $true)) {
    $caseName = if ($unregistered) { 'unregistered-existing-function' } else { 'disconnected-existing-function' }
    Run-ContractCase $caseName {
        $copy = Write-TestGraph $caseName $fixture
        [Omni.Converter.OmniShaderGraphInjector]::InjectRadialWarp($copy)
        $generated = [IO.File]::ReadAllText($copy)
        $damaged = if ($unregistered) {
            [regex]::Replace($generated, '"m_Nodes"\s*:\s*\[[^\]]*\]', '"m_Nodes":[{"m_Id":"alpha"}]')
        } else {
            [regex]::Replace($generated, '"m_Edges"\s*:\s*\[[^\]]*\]', '"m_Edges":[]')
        }
        [IO.File]::WriteAllText($copy, $damaged, $utf8)
        $reason = ''
        Assert-Contract (![OmniDecalOfflineFixture]::Validate($damaged, [ref]$reason)) 'Material shared validation accepted a broken Graph.'
        $expected = if ($unregistered) { 'registered' } else { 'connect' }
        $injectionReason = Assert-RejectedGraph $copy $expected
        [pscustomobject]@{ graph = $copy; materialValidationReason = $reason; injectionReason = $injectionReason; unchanged = $true }
    }
}

$passed = @($results | Where-Object passed).Count
$failed = $results.Count - $passed
$sourcesUnchanged = $injectorHash -eq (Get-FileHash -Algorithm SHA256 -LiteralPath $injectorPath).Hash -and
    $fixtureHash -eq (Get-FileHash -Algorithm SHA256 -LiteralPath $testsPath).Hash
$report = [ordered]@{
    suite = 'Decal Injector offline contract'; startedUtc = $startedUtc.ToString('o')
    endedUtc = [DateTime]::UtcNow.ToString('o'); project = $projectRoot
    injectorPath = $injectorPath; injectorSha256 = $injectorHash
    editModeFixturePath = $testsPath; editModeFixtureSha256 = $fixtureHash
    sourcesUnchanged = $sourcesUnchanged
    total = $results.Count; passed = $passed; failed = $failed
    editorUsed = $false; assetsEdited = $false; unityDebugStubOnly = $true
    unverified = @('Unity shader import/compilation', 'AssetDatabase Converter rollback and GUID preservation', 'Material service AssetDatabase integration', 'GPU rendering and OctaveStep image acceptance')
    tests = $results.ToArray()
}
$reportPath = Join-Path $runDirectory 'result.json'
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 8), $utf8)
[pscustomobject]@{ result = $reportPath; total = $results.Count; passed = $passed; failed = $failed } | ConvertTo-Json -Compress
if (!$sourcesUnchanged) { throw "Source changed during offline tests. Evidence: $reportPath" }
if ($failed -ne 0) { exit 1 }
