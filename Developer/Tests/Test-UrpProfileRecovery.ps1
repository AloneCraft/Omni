$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$work = (New-Item -ItemType Directory -Path (Join-Path $repo ('TestResults/DeveloperCli/UrpRecovery/' + [guid]::NewGuid().ToString('N'))) -Force).FullName
$binary = Join-Path $work 'build'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet build (Join-Path $repo 'Developer/Omni.Developer.Cli.csproj') --output $binary --nologo
if ($LASTEXITCODE -ne 0) { throw 'Developer CLI build failed' }
$cli = Join-Path $binary 'Omni.Developer.Cli.dll'

$state = 'ProjectSettings/Omni/UrpProfileActivation~/state.json'
$converter = 'Assets/OmniActiveShaderConverter/Editor/Converter.cs'
$added = 'Assets/OmniActiveShaderConverter/Editor/New.cs.meta'
$shader = 'Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/Lit.hlsl'
$pending = '0123456789abcdef0123456789abcdef'

function Put-Text($root, $relative, $text) {
    $path = Join-Path $root $relative
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    [IO.File]::WriteAllText($path, $text)
}

function Hash-Text($value) {
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($value))).ToLowerInvariant()
}

function New-Fixture($label) {
    $folder = Join-Path $work $label
    $journal = "ProjectSettings/Omni/UrpProfileActivation~/journals/$pending"
    Put-Text $folder 'ProjectSettings/ProjectVersion.txt' 'm_EditorVersion: 6000.6.8f1'
    Put-Text $folder $state ([ordered]@{pendingJournal=$pending;phase='compiling';reverting=$false;manual=$true} | ConvertTo-Json -Compress)
    Put-Text $folder $converter 'current converter'
    Put-Text $folder $added 'new metadata'
    Put-Text $folder $shader 'current shader'
    Put-Text $folder "$journal/0.before" 'previous converter'
    Put-Text $folder "$journal/2.before" 'previous shader'
    $changes = @(
        [ordered]@{path=$converter;before=(Hash-Text 'previous converter');after=(Hash-Text 'current converter')},
        [ordered]@{path=$added;before='';after=(Hash-Text 'new metadata')},
        [ordered]@{path=$shader;before=(Hash-Text 'previous shader');after=(Hash-Text 'current shader')}
    )
    Put-Text $folder "$journal/journal.json" ([ordered]@{id=$pending;changes=$changes} | ConvertTo-Json -Depth 4 -Compress)
    return $folder
}

function Recover($folder, [bool]$preview, [int]$expected = 0) {
    $commandArgs = @('urp','recover','--project',$folder)
    if ($preview) { $commandArgs += '--plan-only' }
    $lines = @(& dotnet $cli @commandArgs 2>&1)
    if ($LASTEXITCODE -ne $expected) { throw "Unexpected exit code $LASTEXITCODE. $lines" }
    if ($expected -eq 0) { $lines[0] | ConvertFrom-Json }
}

$root = New-Fixture 'valid'
$plan = Recover $root $true
if ($plan.status -ne 'PlanOnly' -or $plan.restore[0] -ne $converter -or $plan.remove[0] -ne $added -or
    [IO.File]::ReadAllText((Join-Path $root $converter)) -ne 'current converter') { throw 'Invalid recovery preview' }
$result = Recover $root $false
$saved = Get-Content -Raw -LiteralPath (Join-Path $root $state) | ConvertFrom-Json
if ($result.status -ne 'OfflineRestored' -or $saved.phase -ne 'offline-restored' -or !$saved.reverting -or !$saved.manual -or
    [IO.File]::ReadAllText((Join-Path $root $converter)) -ne 'previous converter' -or
    (Test-Path -LiteralPath (Join-Path $root $added)) -or [IO.File]::ReadAllText((Join-Path $root $shader)) -ne 'current shader') {
    throw 'Offline recovery did not preserve the boundary with Unity-managed shader recovery'
}
if ((Recover $root $false).restore.Count -ne 0) { throw 'Recovery could not be repeated safely' }

$changed = New-Fixture 'changed'
Put-Text $changed $shader 'external change'
Recover $changed $false 2
if ([IO.File]::ReadAllText((Join-Path $changed $converter)) -ne 'current converter') { throw 'External changes were detected too late' }

$locked = New-Fixture 'editor-locked'
Put-Text $locked 'Temp/UnityLockfile' 'active'
$lease = [IO.File]::Open((Join-Path $locked 'Temp/UnityLockfile'), [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
try { Recover $locked $false 2 }
finally { $lease.Dispose() }
'PASS preview, converter and metadata recovery, retry, external-change rejection and Unity lock'
