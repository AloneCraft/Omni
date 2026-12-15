param(
    [ValidateSet('OmniRelease','UnityUpgrade')][string]$Profile = 'OmniRelease',
    [string]$Config,
    [string]$RunId,
    [ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256,
    [string[]]$Samples,
    [string[]]$FirstSamples,
    [string[]]$SampleBatch,
    [switch]$Preflight,
    [switch]$Direct,
    [switch]$PlanOnly,
    [string]$PriorityInput,
    [string]$PriorityTable,
    [switch]$Resume,
    [switch]$Full,
    [switch]$CorpusProjects,
    [switch]$QualifyConverter,
    [switch]$StandardUrpConfig,
    [switch]$WithPlayer,
    [ValidateSet('environment','shaders','render','samples','player')][string]$StopAfter,
    [string]$Python = 'python.exe',
    [string]$CaseFile,
    [switch]$ReportOnly,
    [string]$ReportOutput,
    [string]$ImageManifest,
    [string]$ImageOutput,
    [string]$Environment
)

$ErrorActionPreference = 'Stop'
if ($ImageManifest) {
    if (-not $ImageOutput -or $ReportOnly) { throw 'ImageManifest requires ImageOutput and cannot combine with ReportOnly.' }
    & $Python -B (Join-Path $PSScriptRoot 'SampleProjectAcceptance\image_report.py') --manifest $ImageManifest --output $ImageOutput
    exit $LASTEXITCODE
}
if ($ImageOutput) { throw 'ImageOutput requires ImageManifest.' }
if ($ReportOnly) {
    if (-not $CaseFile) { throw 'ReportOnly requires CaseFile.' }
    $reportArguments = @('-B', (Join-Path $PSScriptRoot 'SampleProjectAcceptance\workflow.py'), '--case', $CaseFile)
    if ($ReportOutput) { $reportArguments += @('--output', $ReportOutput) }
    & $Python @reportArguments
    exit $LASTEXITCODE
}
if ($CaseFile -or $ReportOutput) { throw 'CaseFile and ReportOutput require ReportOnly.' }
if (-not $Config -or -not $RunId -or -not $Sha256) { throw 'Execution requires Config, RunId and Sha256.' }
$arguments = @('-B', (Join-Path $PSScriptRoot 'SampleProjectAcceptance\accept.py'),
    $Profile, '--config', $Config, '--run-id', $RunId, '--sha256', $Sha256)
if ($Environment) { $arguments += @('--environment', $Environment) }
if ($Samples) { $arguments += @('--samples') + $Samples }
if ($FirstSamples) { $arguments += @('--first-samples') + $FirstSamples }
if ($PSBoundParameters.ContainsKey('SampleBatch')) {
    if (-not $SampleBatch) { throw 'SampleBatch must not be empty.' }
    $arguments += @('--sample-batch') + $SampleBatch
}
if ($Preflight) { $arguments += '--preflight' }
if ($Direct) { $arguments += '--direct' }
if ($PlanOnly) { $arguments += '--plan-only' }
if ($PriorityInput) { $arguments += @('--priority-input', $PriorityInput) }
if ($PriorityTable) { $arguments += @('--priority-table', $PriorityTable) }
if ($Resume) { $arguments += '--resume' }
if ($Full) { $arguments += '--full' }
if ($CorpusProjects) { $arguments += '--corpus-projects' }
if ($QualifyConverter) { $arguments += '--qualify-converter' }
if ($StandardUrpConfig) { $arguments += '--standard-urp-config' }
if ($WithPlayer) { $arguments += '--with-player' }
if ($StopAfter) { $arguments += @('--stop-after', $StopAfter) }
& $Python @arguments
exit $LASTEXITCODE
