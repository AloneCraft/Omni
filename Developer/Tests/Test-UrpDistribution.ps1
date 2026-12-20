param([string]$Configuration = 'Debug')

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../Omni.Developer.Cli.csproj'
$output = Join-Path $PSScriptRoot "../bin/$Configuration/net10.0/Omni.Developer.Cli.dll"
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$work = (New-Item -ItemType Directory -Path (Join-Path $root ('TestResults/DeveloperCli/UrpDistribution/' + [Guid]::NewGuid().ToString('N'))) -Force).FullName
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet build $project --configuration $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw 'Developer CLI build failed' }
$cli = (Resolve-Path $output).Path

function Hash-Bytes([byte[]]$bytes) {
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
}

function Write-Json($path, $value) {
    [IO.File]::WriteAllText($path, ($value | ConvertTo-Json -Depth 8) + "`n")
}

function New-FullProfile($tree, $profile, [hashtable]$payload) {
    $catalog = (New-Item -ItemType Directory -Force (Join-Path $tree 'Compatibility')).FullName
    $descriptor = [ordered]@{profileId=$profile; unityVersion=($profile -split '-URP',2)[0]; verification=@()}
    foreach ($prefix in @('Converter', 'Shaders/URP')) {
        $kind = if ($prefix -eq 'Converter') {'converter'} else {'shaders'}
        $folder = (New-Item -ItemType Directory -Force (Join-Path $tree "$prefix/$profile")).FullName
        $paths = [string[]]@($payload.Keys)
        [Array]::Sort($paths, [StringComparer]::Ordinal)
        $combined = [IO.MemoryStream]::new()
        try {
            $overrides = foreach ($path in $paths) {
                $bytes = [Text.Encoding]::UTF8.GetBytes($payload[$path])
                $destination = Join-Path $folder $path
                New-Item -ItemType Directory -Force (Split-Path $destination) | Out-Null
                [IO.File]::WriteAllBytes($destination, $bytes)
                $combined.Write([Text.Encoding]::UTF8.GetBytes($path + [char]0))
                $combined.Write([Security.Cryptography.SHA256]::HashData($bytes))
                [ordered]@{path=$path; hash=(Hash-Bytes $bytes)}
            }
            $hash = Hash-Bytes ($combined.ToArray())
        }
        finally { $combined.Dispose() }
        Write-Json (Join-Path $folder 'manifest.json') ([ordered]@{schemaVersion=1; profileId=$profile; kind=$kind; mode='full';
            parent=''; parentResolvedHash=''; overrides=@($overrides); deletes=@(); resolvedHash=$hash})
        $descriptor[$kind + 'Manifest'] = "$prefix/$profile/manifest.json"
        $descriptor[$kind + 'ResolvedHash'] = $hash
    }
    Write-Json (Join-Path $catalog ($profile + '.json')) $descriptor
}

# The temporary project contains only discovery markers and test data.
New-Item -ItemType Directory -Force (Join-Path $work 'ProjectSettings'),(Join-Path $work 'Developer') | Out-Null
New-Item -ItemType File (Join-Path $work 'ProjectSettings/ProjectVersion.txt'),(Join-Path $work 'Developer/Omni.Developer.Cli.csproj') | Out-Null
$live = Join-Path $work 'Assets/Omni/Core/VersionedUrp~'
$incoming = Join-Path $work 'candidate'
$recent = '6000.6.12f1-URP17.6.0'
$older = '6000.6.8f1-URP17.6.0'
New-FullProfile $live $recent @{'shared.hlsl'='latest'; 'shared.hlsl.meta'='stable-guid'}
New-FullProfile $incoming $older @{'shared.hlsl'='previous'; 'shared.hlsl.meta'='stable-guid'; 'old-only.hlsl'='old'; 'old-only.hlsl.meta'='old-guid'}

function Invoke-Omni($arguments, $expected) {
    $result = & dotnet $cli urp @arguments 2>&1
    if ($LASTEXITCODE -ne $expected) { throw "Unexpected exit code $LASTEXITCODE. $($result -join ' ')" }
    return ($result -join "`n")
}

Push-Location $work
try {
    $preview = Invoke-Omni @('plan','--candidate',$incoming) 0 | ConvertFrom-Json
    if ($preview.baselines.$recent -ne $older -or !$preview.added.Contains("Shaders/URP/$recent/old-only.hlsl.delete")) {
        throw 'Preview failed to preserve the newer output when rebasing'
    }
    $original = Get-Content -Raw (Join-Path $live "Shaders/URP/$recent/manifest.json")
    Invoke-Omni @('apply','--candidate',$incoming,'--require-plan','stale') 2 | Out-Null
    if ((Get-Content -Raw (Join-Path $live "Shaders/URP/$recent/manifest.json")) -ne $original) {
        throw 'Stale preview modified the live bundle'
    }
    $output = Invoke-Omni @('apply','--candidate',$incoming,'--require-plan',$preview.planToken) 0
    $rebased = Get-Content -Raw (Join-Path $live "Shaders/URP/$recent/manifest.json") | ConvertFrom-Json
    if ($rebased.parent -ne $older -or !$rebased.deletes.Contains('old-only.hlsl.meta') -or
        $rebased.resolvedHash -ne ($original | ConvertFrom-Json).resolvedHash) {
        throw 'The existing resolved shader output changed'
    }
    $backups = @(Get-ChildItem -Path 'TestResults/UrpDistribution/*/previous' -Directory)
    if ($backups.Count -ne 1 -or (Get-Content -Raw (Join-Path $backups[0].FullName "Shaders/URP/$recent/manifest.json")) -ne $original) {
        throw 'Previous bundle was not preserved'
    }
    'PASS C# dry run, stale preview rejection, publication, content preservation and backup'

    $hub = Join-Path $work 'fake-hub'
    $installed = New-Item -ItemType Directory -Path (Join-Path $hub '6000.6.12f1/Editor') -Force
    New-Item -ItemType File -Path (Join-Path $installed.FullName 'Unity.exe') | Out-Null
    $generationPlan = Invoke-Omni @('generate','--unity','6000.6.12f1','--editor-root',$hub,'--plan-only') 0 | ConvertFrom-Json
    if ($generationPlan.manufacture.Count -ne 1 -or $generationPlan.manufacture[0] -ne '6000.6.12f1') {
        throw 'Generation preview did not select the installed Editor'
    }
    Invoke-Omni @('generate','--unity','6000.6.99f1','--editor-root',$hub,'--plan-only') 2 | Out-Null

    $detached = (New-Item -ItemType Directory -Path (Join-Path $work 'detached-layers')).FullName
    Move-Item -LiteralPath (Join-Path $live "Converter/$older") -Destination (Join-Path $detached 'converter')
    Move-Item -LiteralPath (Join-Path $live "Shaders/URP/$older") -Destination (Join-Path $detached 'shaders')
    $repair = Invoke-Omni @('plan','--editor-root',$hub) 0 | ConvertFrom-Json
    if ($repair.manufacture.Count -ne 1 -or $repair.manufacture[0] -ne '6000.6.12f1' -or $repair.planToken) {
        throw 'Missing parent should require regeneration of the surviving profile'
    }
    if (Test-Path (Join-Path $live "Converter/$older")) { throw 'The dry run changed the bundle' }
    'PASS generation selection and missing-parent recovery preview without starting Unity'

    $sampleRoot = (New-Item -ItemType Directory -Force (Join-Path $work 'selected corpus/source/env/base/Packages')).FullName
    $settings = (New-Item -ItemType Directory -Force (Join-Path $work 'UserSettings')).FullName
    Write-Json (Join-Path $settings 'OmniDeveloperAcceptance.json') @{corpus=(Join-Path $work 'selected corpus')}
    $oldMailbox = $env:OMNI_URP_BGO_MAILBOX
    try {
        $env:OMNI_URP_BGO_MAILBOX = ''
        Invoke-Omni @('generate','--unity','6000.6.12f1','--editor-root',$hub) 2 | Out-Null
    }
    finally { $env:OMNI_URP_BGO_MAILBOX = $oldMailbox }
    $request = Get-ChildItem 'TestResults/UrpDistribution/*/request.json' | Get-Content -Raw | ConvertFrom-Json
    if (!$request.packageRoots.Contains($sampleRoot)) { throw 'The selected sample corpus was not searched for exact packages' }
    'PASS the selected sample corpus supplies package search roots without manual entry'

    $target = '6000.7.1f1-URP17.7.0'
    $targetEditor = New-Item -ItemType Directory -Path (Join-Path $hub '6000.7.1f1/Editor') -Force
    New-Item -ItemType File -Path (Join-Path $targetEditor.FullName 'Unity.exe') | Out-Null
    $targetPlan = Invoke-Omni @('generate','--unity','6000.7.1f1','--editor-root',$hub,'--plan-only') 0 | ConvertFrom-Json
    if ($targetPlan.manufacture.Count -ne 1 -or $targetPlan.manufacture[0] -ne '6000.6.12f1' -or
        $targetPlan.targets.Count -ne 1 -or $targetPlan.targets[0] -ne '6000.7.1f1') {
        throw '6.7.1 must use the 6.6.12 manufacturing Editor'
    }

    Move-Item -LiteralPath (Join-Path $detached 'converter') -Destination (Join-Path $live "Converter/$older")
    Move-Item -LiteralPath (Join-Path $detached 'shaders') -Destination (Join-Path $live "Shaders/URP/$older")
    $targetCandidate = Join-Path $work 'target-candidate'
    New-FullProfile $targetCandidate $target @{'shared.hlsl'='changed'; 'shared.hlsl.meta'='stable-guid'}
    $targetPreview = Invoke-Omni @('plan','--candidate',$targetCandidate) 0 | ConvertFrom-Json
    Invoke-Omni @('apply','--candidate',$targetCandidate,'--require-plan',$targetPreview.planToken) 0 | Out-Null
    foreach ($layer in @('Converter', 'Shaders/URP')) {
        $baseManifest = Get-Content -Raw (Join-Path $live "$layer/$recent/manifest.json") | ConvertFrom-Json
        $targetManifest = Get-Content -Raw (Join-Path $live "$layer/$target/manifest.json") | ConvertFrom-Json
        $generated = Get-Content -Raw (Join-Path $targetCandidate "$layer/$target/manifest.json") | ConvertFrom-Json
        if ($baseManifest.mode -ne 'full' -or $targetManifest.mode -ne 'delta' -or $targetManifest.parent -ne $recent -or
            $targetManifest.parentResolvedHash -ne $baseManifest.resolvedHash -or $targetManifest.resolvedHash -ne $generated.resolvedHash -or
            (Test-Path -LiteralPath (Join-Path $live "$layer/$target/shared.hlsl.meta"))) {
            throw "The $layer distribution did not retain the original 6.7.1 output as a direct 6.6.12 delta"
        }
    }
    'PASS manufacturing Editor selection and conversion of a standalone 6.7.1 candidate to a 6.6.12 delta'
}
finally { Pop-Location }
