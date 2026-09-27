param(
    [Parameter(Mandatory=$true)][string]$Stage,
    [Parameter(Mandatory=$true)][string]$Name,
    [Parameter(Mandatory=$true)][string]$Command
)
$ErrorActionPreference = 'Stop'
$projectRoot = 'D:\Unity\6.6\Omni'
$destination = Join-Path $projectRoot "TestResults\SpatialRefactor\Phase03-20260927\$Stage\$Name"
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$started = [DateTime]::UtcNow
$response = & (Join-Path $projectRoot 'Tools\Invoke-OmniOpenEditorCommand.ps1') -Command $Command -TimeoutSeconds 300 -PassThru
$response | ConvertTo-Json -Depth 20 | Set-Content -Encoding UTF8 -LiteralPath (Join-Path $destination 'response.json')
$sourceXml = Join-Path $projectRoot 'Temp\OmniOpenEditorAutomation\TestResults.xml'
if (!(Test-Path -LiteralPath $sourceXml)) { throw 'Test XML missing.' }
$xmlInfo = Get-Item -LiteralPath $sourceXml
Copy-Item -LiteralPath $sourceXml -Destination (Join-Path $destination 'results.xml')
[xml]$results = Get-Content -Raw -Encoding UTF8 -LiteralPath $sourceXml
$run = $results.'test-run'
$cases = @($results.SelectNodes('//test-case'))
$summary = [ordered]@{
    command = $Command
    startedUtc = $started.ToString('o')
    xmlWrittenUtc = $xmlInfo.LastWriteTimeUtc.ToString('o')
    responseSucceeded = $response.Succeeded
    result = $run.result
    total = $run.total
    passed = $run.passed
    failed = $run.failed
    skipped = $run.skipped
    testNames = @($cases | ForEach-Object { $_.fullname })
    failures = @($cases | Where-Object { $_.result -eq 'Failed' } | ForEach-Object { @{ name=$_.fullname; detail=$_.failure.InnerText } })
}
$summary | ConvertTo-Json -Depth 10 | Set-Content -Encoding UTF8 -LiteralPath (Join-Path $destination 'summary.json')
[pscustomobject]$summary | Select-Object command,result,total,passed,failed,skipped,failures | ConvertTo-Json -Depth 10
if ($xmlInfo.LastWriteTimeUtc -lt $started) { throw 'Stale Test XML.' }
if ($Command.StartsWith('run-editmode-tests:')) {
    $prefix = $Command.Substring('run-editmode-tests:'.Length)
    if (@($cases | Where-Object { !$_.fullname.StartsWith($prefix + '.') }).Count -gt 0) { throw 'Unexpected test fixture.' }
}
if (!$response.Succeeded -or [int]$run.failed -gt 0 -or [int]$run.passed -eq 0) { throw 'Gate failed. Evidence preserved.' }
