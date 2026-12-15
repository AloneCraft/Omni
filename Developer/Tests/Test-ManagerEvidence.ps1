param([string]$Configuration = 'Debug', [string]$Python = 'python.exe')

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../Omni.Developer.Cli.csproj'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$work = (New-Item -ItemType Directory -Path (Join-Path $root ('TestResults/DeveloperCli/ManagerEvidence/' + [Guid]::NewGuid().ToString('N'))) -Force).FullName
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet build $project --configuration $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw 'Developer CLI build failed' }
$cli = (Resolve-Path (Join-Path $PSScriptRoot "../bin/$Configuration/net10.0/Omni.Developer.Cli.dll")).Path
$profile = (Get-Content -LiteralPath (Join-Path $root 'Tools/SampleProjectAcceptance/profiles.json') -Raw | ConvertFrom-Json).UnityUpgrade

function New-Project([string]$path) {
    New-Item -ItemType Directory -Force (Join-Path $path 'Assets'), (Join-Path $path 'Packages'), (Join-Path $path 'ProjectSettings') | Out-Null
    [IO.File]::WriteAllText((Join-Path $path 'Assets/対象.asset'), 'fixture')
    [IO.File]::WriteAllText((Join-Path $path 'ProjectSettings/ProjectVersion.txt'), "m_EditorVersion: $($profile.unity)`n")
}

function Invoke-Evidence($arguments, $expected) {
    $result = & dotnet $cli manager-evidence @arguments 2>&1
    if ($LASTEXITCODE -ne $expected) { throw "Unexpected exit $LASTEXITCODE. $($result -join ' ')" }
    return ($result -join "`n")
}

Push-Location $root
try {
    $corpus = Join-Path $work 'corpus'
    $sample = Join-Path $corpus "source/$($profile.environment)/$($profile.representative)"
    New-Project $sample
    if ($IsWindows) {
        # Never target an Editor in this test. Even a valid digest must reject this shell.
        $fixtureFile = Join-Path $work 'fixtures.json'
        $receipt = Join-Path $work 'native-input.json'
        $fixture = @{
            cases = @{zero = @{project = $sample}}
            editor = Join-Path $work 'Unity.exe'
            candidateArchive = $project
            candidateSha256 = '0' * 64
        }
        foreach ($expectedText in @('SHA-256', '起動済み Editor')) {
            $fixture | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $fixtureFile -Encoding utf8
            $message = Invoke-Evidence @('select-logarithmic',$fixtureFile,'zero',$PID,$receipt) 2
            if (!$message.Contains($expectedText) -or (Test-Path -LiteralPath $receipt)) {
                throw "Unexpected native input validation result: $message"
            }
            $fixture.candidateSha256 = (Get-FileHash -LiteralPath $project).Hash.ToLowerInvariant()
        }
    }
    [IO.File]::WriteAllText((Join-Path $sample 'Assets/GBuffer_Visualization.mat'), 'material')
    [IO.File]::WriteAllText((Join-Path $sample 'Assets/GbufferVisualization.cs'), 'renderer feature')
    [IO.File]::WriteAllText((Join-Path $sample 'Assets/𠮷.asset'), 'supplementary character')
    [IO.File]::WriteAllText((Join-Path $sample ('Assets/' + [char]0xE000 + '.asset')), 'BMP character')
    [IO.File]::WriteAllText((Join-Path $sample 'Packages/manifest.json'),
        '{"dependencies":{"com.unity.render-pipelines.universal":"' + $profile.urp + '"}}')
    $package = Join-Path $work 'candidate.tgz'
    [IO.File]::WriteAllText($package, 'fixture')
    $observations = @{ environment=$profile.environment; package=$package; corpus=$corpus; cases=@{};
        packageSha256=(Get-FileHash -LiteralPath $package).Hash.ToLowerInvariant() }
    foreach ($case in @{zero=0; multiple=2; unsupported=0}.GetEnumerator()) {
        $name = $case.Key
        $isolated = Join-Path $work "日本語-$name"
        New-Project $isolated
        $before = Join-Path $work "$name-before.json"
        $after = Join-Path $work "$name-after.json"
        Invoke-Evidence @('snapshot',$isolated,$before) 0 | Out-Null
        Invoke-Evidence @('snapshot',$isolated,$after) 0 | Out-Null
        Invoke-Evidence @('snapshot',$isolated,$after) 2 | Out-Null
        $log = Join-Path $work "$name-editor.log"
        [IO.File]::WriteAllText($log, "Initialize engine version: $($profile.unity) ($($profile.revision))`n")
        $inputPath = Join-Path $work "$name-input.txt"
        $screen = Join-Path $work "$name-screen.png"
        [IO.File]::WriteAllText($inputPath, 'synthetic test input')
        [IO.File]::WriteAllText($screen, 'synthetic test image')
        $observations.cases[$name] = @{matchCount=$case.Value; displayedReason='試験用の理由'; nativeInput=$inputPath;
            screen=$screen; editorLog=$log; assetSnapshotBefore=$before; assetSnapshotAfter=$after}
    }
    $draft = Join-Path $work 'observations.json'
    $output = Join-Path $work 'manager-ui.json'
    [IO.File]::WriteAllText($draft, ($observations | ConvertTo-Json -Depth 10))
    Invoke-Evidence @('assemble',$draft,$output) 0 | Out-Null
    $good = Get-FileHash -LiteralPath $output
    $result = Get-Content -Raw -LiteralPath $output | ConvertFrom-Json
    if ($result.schemaVersion -ne 2 -or $result.inputRoute -ne 'OS' -or $result.cases.multiple.matchCount -ne 2) {
        throw 'C# evidence manifest failed validation'
    }
    @'
import sys
from pathlib import Path

sys.path.insert(0, str(Path("Tools/SampleProjectAcceptance").resolve()))
import accept
import ui_compatibility

source, evidence_path, package_sha = sys.argv[1:]
profiles = accept.read(accept.HERE / "profiles.json")
profile = profiles["UnityUpgrade"]
source_sha = accept.digest_tree(Path(source), accept.INPUT_DIRS, manager_source_order=True)
ui_compatibility.load(Path(evidence_path), profile, package_sha, source_sha)
'@ | & $Python -B - $sample $output $observations.packageSha256
    if ($LASTEXITCODE -ne 0) { throw 'Python acceptance rejected the C# evidence for the same source' }
    [IO.File]::WriteAllText($observations.cases.zero.assetSnapshotAfter, 'changed')
    $errorText = Invoke-Evidence @('assemble',$draft,$output) 2
    if (!$errorText.Contains('identical asset state') -or (Get-FileHash -LiteralPath $output).Hash -ne $good.Hash) {
        throw 'The previous manifest changed after invalid evidence was rejected'
    }
    'PASS isolated project snapshots, C# to Python evidence validation, failure preserves previous manifest'
}
finally { Pop-Location }
