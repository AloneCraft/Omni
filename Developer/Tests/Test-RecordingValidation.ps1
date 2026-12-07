param([string]$Configuration = 'Debug')

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../Omni.Developer.Cli.csproj'
$cli = Join-Path $PSScriptRoot "../bin/$Configuration/net10.0/Omni.Developer.Cli.dll"
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$parent = Join-Path $repo 'TestResults/DeveloperCli/RecordingValidation'
$work = (New-Item -ItemType Directory -Path (Join-Path $parent ([Guid]::NewGuid().ToString('N'))) -Force).FullName
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet build $project --configuration $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw 'Developer CLI build failed' }

function Write-Json($path, $value) {
    [IO.File]::WriteAllText($path, ($value | ConvertTo-Json -Depth 10))
}

function Write-Lane($name) {
    $lane = (New-Item -ItemType Directory -Path (Join-Path $work $name) -Force).FullName
    $png = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAC0lEQVR4nGNgAAMAAAcAAbKGrPQAAAAASUVORK5CYII=')
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($png)).ToLowerInvariant()
    $frames = foreach ($tick in 4..6) {
        [IO.File]::WriteAllBytes((Join-Path $lane "$tick.png"), $png)
        @{tick=$tick; png="$tick.png"; pngSha256=$hash; simulationSha256=('{0:x64}' -f $tick); cameraSha256=('{0:x64}' -f ($tick+1))}
    }
    $path = Join-Path $lane 'recording.json'
    Write-Json $path @{
        schemaVersion=1; lane=$name; state='complete'; coreSha256=('3' * 64); frames=@($frames)
        contract=@{firstTick=4; lastTick=6; width=2; height=1; fixedDeltaSeconds=0.02; warmupTicks=3; seed=7;
            replaySha256=('0' * 64); inputSha256=('1' * 64); urpSha256=('2' * 64); unityRevision='6000.6.8f1'; route='paired-projects'}
    }
    return $path
}

function Test-Result($description, $expectedReason, [scriptblock]$edit) {
    $standard = Write-Lane 'standard'
    $radial = Write-Lane 'radial'
    $data = Get-Content -Raw -LiteralPath $radial | ConvertFrom-Json -AsHashtable
    & $edit
    Write-Json $radial $data
    Push-Location $work
    try {
        $raw = & dotnet (Resolve-Path $cli).Path recording validate $standard $radial
        $exit = $LASTEXITCODE
        $result = $raw | ConvertFrom-Json
    }
    finally { Pop-Location }
    if ($expectedReason) {
        if ($exit -ne 2 -or $result.status -ne 'Unavailable' -or !$result.reason.Contains($expectedReason)) {
            throw "$description failed [$exit] $($raw -join ' ')"
        }
    }
    elseif ($exit -ne 0 -or $result.status -ne 'Comparable' -or $result.pixelVerdict -ne 'NotRun') {
        throw "$description failed [$exit] $($raw -join ' ')"
    }
    "PASS $description"
}

$cli = (Resolve-Path $cli).Path
Test-Result 'complete pair' $null {}
Test-Result 'missing tick' 'missing or extra frames' { $data.frames = @($data.frames[0], $data.frames[2]) }
Test-Result 'duplicate tick' 'missing, duplicate or out-of-order' { $data.frames[1].tick = 4 }
Test-Result 'camera mismatch' 'differs at tick 5' { $data.frames[1].cameraSha256 = '0' * 64 }
Test-Result 'simulation mismatch' 'differs at tick 5' { $data.frames[1].simulationSha256 = '0' * 64 }
Test-Result 'aborted recording' 'recording is incomplete' { $data.state = 'aborted' }
Test-Result 'resolution mismatch' 'resolution mismatch' {
    $standardRecord = Get-Content -Raw -LiteralPath $standard | ConvertFrom-Json -AsHashtable
    $standardRecord.contract.width = $data.contract.width = 3
    Write-Json $standard $standardRecord
}
Test-Result 'reused image' 'image escapes recording or is reused' { $data.frames[1].png = '4.png' }
Test-Result 'corrupt PNG' 'invalid PNG' {
    $image = Join-Path (Split-Path $radial) '5.png'
    $bytes = [IO.File]::ReadAllBytes($image)
    $bytes[29] = $bytes[29] -bxor 1
    [IO.File]::WriteAllBytes($image, $bytes)
}
Test-Result 'path escape' 'image escapes recording or is reused' { $data.frames[1].png = '../standard/5.png' }
