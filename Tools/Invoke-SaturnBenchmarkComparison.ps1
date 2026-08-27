[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    # 既存のSaturn性能計測Player。未指定時はTemp配下の既定成果物だけを探索する。
    [string]$PlayerPath = $null,

    # 比較成果物を保存する親ディレクトリ。既存成果物は削除しない。
    [string]$OutputDirectory = $null,

    # 明示時だけPlayerをFrustumOnly→Omniの順で起動する。
    [switch]$Run,

    # 既にある2本のJSONだけを比較入力として準備する。
    [switch]$ValidateOnly,

    # ValidateOnly時に渡すFrustumOnly JSONです。
    [string]$FrustumOnlyJsonPath = $null,

    # ValidateOnly時に渡すOmni JSONです。
    [string]$OmniJsonPath = $null,

    # 旧来の診断hook。C# schema v4 validatorの合否には影響せず、両JSONの絶対パスを
    # 位置引数として受け取ります。
    [scriptblock]$ValidatorCommand = $null,

    # Player完走を待つ上限秒数です。
    [ValidateRange(1, 7200)]
    [int]$TimeoutSeconds = 1800
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $PSBoundParameters.ContainsKey('PlayerPath')) {
    $PlayerPath = ''
}
if (-not $PSBoundParameters.ContainsKey('OutputDirectory')) {
    $OutputDirectory = ''
}
if (-not $PSBoundParameters.ContainsKey('FrustumOnlyJsonPath')) {
    $FrustumOnlyJsonPath = ''
}
if (-not $PSBoundParameters.ContainsKey('OmniJsonPath')) {
    $OmniJsonPath = ''
}
if (-not $PSBoundParameters.ContainsKey('ValidatorCommand')) {
    $ValidatorCommand = $null
}
if (-not $PSBoundParameters.ContainsKey('Run')) {
    $Run = $false
}
if (-not $PSBoundParameters.ContainsKey('ValidateOnly')) {
    $ValidateOnly = $false
}
function Get-ProjectRoot {
    return (Split-Path -Parent $PSScriptRoot)
}

function Resolve-ExistingFile {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,
        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    if ([string]::IsNullOrWhiteSpace($Path) -or
        -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "$Description was not found: $Path"
    }

    return (Resolve-Path -LiteralPath $Path).Path
}

function Get-NewestBenchmarkJson {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Directory,
        [Parameter(Mandatory = $true)]
        [datetime]$NotBeforeUtc,
        [Parameter(Mandatory = $true)]
        [string]$Mode
    )

    $candidate = Get-ChildItem -LiteralPath $Directory -Filter 'omni-benchmark-*.json' -File |
        Where-Object { $_.LastWriteTimeUtc -ge $NotBeforeUtc } |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1
    if ($null -eq $candidate) {
        throw "$Mode benchmark JSON was not written: $Directory"
    }

    return $candidate.FullName
}

function Invoke-PlayerRun {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ExecutablePath,
        [Parameter(Mandatory = $true)]
        [string]$Mode,
        [Parameter(Mandatory = $true)]
        [string]$ModeOutputDirectory,
        [Parameter(Mandatory = $true)]
        [int]$WaitTimeoutSeconds
    )

    New-Item -ItemType Directory -Force -Path $ModeOutputDirectory | Out-Null
    $arguments = @(
        '-omni-benchmark',
        '-omni-benchmark-scene', 'Saturn',
        '-omni-benchmark-kind', 'SaturnLargeResident',
        '-omni-benchmark-culling', $Mode,
        '-omni-benchmark-residency', 'Resident',
        '-omni-benchmark-sequence-time', '156',
        '-omni-benchmark-warmup', '120',
        '-omni-benchmark-frames', '600',
        '-omni-benchmark-output', $ModeOutputDirectory,
        '-omni-benchmark-quit',
        '-screen-width', '1920',
        '-screen-height', '1080',
        '-screen-fullscreen', '0'
    )
    $argumentLine = $arguments
    $startedUtc = [DateTime]::UtcNow
    $process = Start-Process -FilePath $ExecutablePath -ArgumentList $argumentLine -PassThru
    if (-not $process.WaitForExit($WaitTimeoutSeconds * 1000)) {
        throw "$Mode Player did not exit within $WaitTimeoutSeconds seconds. It was not terminated automatically. PID=$($process.Id)"
    }

    if ($process.ExitCode -ne 0) {
        throw "$Mode Player failed. exitCode=$($process.ExitCode)"
    }

    return Get-NewestBenchmarkJson -Directory $ModeOutputDirectory -NotBeforeUtc $startedUtc -Mode $Mode
}

function Write-ValidatorInput {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Directory,
        [Parameter(Mandatory = $true)]
        [string]$FrustumJson,
        [Parameter(Mandatory = $true)]
        [string]$OmniJson
    )

    $request = [ordered]@{
        schemaVersion = 1
        validator = 'Omni.Diagnostics.OmniBenchmarkComparisonValidator.ValidateJson'
        frustumOnlyJsonPath = $FrustumJson
        omniJsonPath = $OmniJson
        expected = [ordered]@{
            benchmarkKind = 'SaturnLargeResident'
            residencyMode = 'Resident'
            sequenceTimeSeconds = 156
            warmupFrames = 120
            sampleFrames = 600
            screenWidth = 1920
            screenHeight = 1080
            vSyncCount = 0
        }
    }
    $requestPath = Join-Path $Directory 'saturn-benchmark-comparison-input.json'
    $requestJson = $request | ConvertTo-Json -Depth 4
    [System.IO.File]::WriteAllText($requestPath, $requestJson, [System.Text.UTF8Encoding]::new($false))
    return $requestPath
}

function Invoke-CSharpBenchmarkComparisonValidator {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ComparisonInputPath,
        [Parameter(Mandatory = $true)]
        [int]$WaitTimeoutSeconds
    )

    $openEditorCommandPath = Join-Path $PSScriptRoot 'Invoke-OmniOpenEditorCommand.ps1'
    $resolvedOpenEditorCommand = Resolve-ExistingFile -Path $openEditorCommandPath -Description 'Omni Open Editor command bridge'
    $command = 'validate-saturn-benchmark:' + $ComparisonInputPath
    $responses = @(& $resolvedOpenEditorCommand -Command $command -TimeoutSeconds $WaitTimeoutSeconds -PassThru)
    if ($responses.Count -ne 1) {
        throw "C# benchmark comparison bridge returned $($responses.Count) responses."
    }

    $ipcResponse = $responses[0]
    if ($null -eq $ipcResponse -or
        $null -eq $ipcResponse.PSObject.Properties['Succeeded'] -or
        $null -eq $ipcResponse.PSObject.Properties['Body']) {
        throw 'C# benchmark comparison bridge returned an invalid response object.'
    }

    $body = [string]$ipcResponse.Body
    try {
        $comparison = $body | ConvertFrom-Json -ErrorAction Stop
    } catch {
        throw "C# benchmark comparison bridge did not return comparison JSON: $body"
    }

    if ($null -eq $comparison -or
        $null -eq $comparison.PSObject.Properties['passed'] -or
        $comparison.passed -isnot [bool]) {
        throw 'C# benchmark comparison bridge returned JSON without a Boolean passed field.'
    }

    $failureReasons = @()
    if ($null -ne $comparison.PSObject.Properties['failureReasons'] -and
        $null -ne $comparison.failureReasons) {
        $failureReasons = @($comparison.failureReasons | ForEach-Object {
                [string]$_
            })
    }

    $ipcSucceeded = [bool]$ipcResponse.Succeeded
    $passed = [bool]$comparison.passed
    if ($passed -and -not $ipcSucceeded) {
        throw 'C# benchmark comparison bridge returned a contradictory ERROR/PASS response.'
    }

    return [pscustomobject]@{
        RequestId = [string]$ipcResponse.RequestId
        Succeeded = $ipcSucceeded
        Passed = $passed
        FailureReasons = $failureReasons
        Result = $comparison
    }
}

$projectRoot = Get-ProjectRoot
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $projectRoot 'Temp\OmniPerformance\Comparisons'
}

$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)

if ($Run -and $ValidateOnly) {
    throw '-Run and -ValidateOnly cannot be used together.'
}

if (-not $Run -and -not $ValidateOnly) {
    $defaultPlayer = Join-Path $projectRoot 'Temp\OmniPerformance\Players\Saturn\OmniPerformanceSaturn.exe'
    [pscustomobject]@{
        Action = 'DryRun'
        ExistingPlayerPath = if (Test-Path -LiteralPath $defaultPlayer -PathType Leaf) {
            (Resolve-Path -LiteralPath $defaultPlayer).Path
        } else {
            $null
        }
        RequiredRunSwitch = $true
        RequiredValidateOnlySwitch = $true
        Note = 'Player launch, Unity IPC, and Player build were not performed.'
    }
    return
}

if ($Run) {
    if ([string]::IsNullOrWhiteSpace($PlayerPath)) {
        $PlayerPath = Join-Path $projectRoot 'Temp\OmniPerformance\Players\Saturn\OmniPerformanceSaturn.exe'
    }

    $resolvedPlayer = Resolve-ExistingFile -Path $PlayerPath -Description 'existing Saturn performance Player'
    $runDirectory = Join-Path $OutputDirectory (
        'run-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff', [Globalization.CultureInfo]::InvariantCulture))
    $frustumDirectory = Join-Path $runDirectory 'FrustumOnly'
    $omniDirectory = Join-Path $runDirectory 'Omni'
    if (-not $PSCmdlet.ShouldProcess(
        $resolvedPlayer,
        'Run Saturn Large Resident sequentially with FrustumOnly then Omni, each at 120 warmup + 600 samples')) {
        return
    }

    $FrustumOnlyJsonPath = Invoke-PlayerRun -ExecutablePath $resolvedPlayer -Mode 'FrustumOnly' -ModeOutputDirectory $frustumDirectory -WaitTimeoutSeconds $TimeoutSeconds
    $OmniJsonPath = Invoke-PlayerRun -ExecutablePath $resolvedPlayer -Mode 'Omni' -ModeOutputDirectory $omniDirectory -WaitTimeoutSeconds $TimeoutSeconds
    $OutputDirectory = $runDirectory
} else {
    $FrustumOnlyJsonPath = Resolve-ExistingFile -Path $FrustumOnlyJsonPath -Description 'FrustumOnly JSON'
    $OmniJsonPath = Resolve-ExistingFile -Path $OmniJsonPath -Description 'Omni JSON'
    New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
}

$comparisonInputPath = Write-ValidatorInput -Directory $OutputDirectory -FrustumJson $FrustumOnlyJsonPath -OmniJson $OmniJsonPath
$comparisonValidation = Invoke-CSharpBenchmarkComparisonValidator -ComparisonInputPath $comparisonInputPath -WaitTimeoutSeconds $TimeoutSeconds

# 旧hookは診断だけに残し、C# validatorの合否を変更できないようにします。
$legacyValidatorResult = $null
$legacyValidatorError = $null
if ($null -ne $ValidatorCommand) {
    try {
        $legacyValidatorResult = & $ValidatorCommand $FrustumOnlyJsonPath $OmniJsonPath
    } catch {
        $legacyValidatorError = $_.Exception.Message
    }
}

if (-not $comparisonValidation.Passed) {
    $failureText = @($comparisonValidation.FailureReasons) -join '; '
    if ([string]::IsNullOrWhiteSpace($failureText)) {
        $failureText = 'C# validator returned passed=false without failureReasons.'
    }

    Write-Error "Saturn benchmark comparison failed: $failureText"
    exit 1
}

[pscustomobject]@{
    FrustumOnlyJsonPath = $FrustumOnlyJsonPath
    OmniJsonPath = $OmniJsonPath
    ValidatorInputPath = $comparisonInputPath
    ValidatorInvoked = $true
    ValidatorResult = $comparisonValidation.Result
    CSharpValidatorRequestId = $comparisonValidation.RequestId
    CSharpValidatorSucceeded = $comparisonValidation.Succeeded
    CSharpValidatorPassed = $comparisonValidation.Passed
    CSharpValidatorFailureReasons = $comparisonValidation.FailureReasons
    LegacyValidatorInvoked = $null -ne $ValidatorCommand
    LegacyValidatorResult = $legacyValidatorResult
    LegacyValidatorError = $legacyValidatorError
    Note = 'The C# schema v4 comparison validator passed; optional legacy output is diagnostic only.'
}
