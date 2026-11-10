param(
    [ValidateRange(1, 3600)]
    [int]$TimeoutSeconds = 900
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$mailbox = Join-Path $projectRoot 'Temp/OmniOpenEditorAutomation'
if (-not (Test-Path -LiteralPath (Join-Path $mailbox 'protocol-v2.txt'))) {
    throw 'Open this project in a signed-in Unity Editor with automation protocol v2.'
}

$requests = Join-Path $mailbox 'requests'
$responses = Join-Path $mailbox 'responses'
New-Item -ItemType Directory -Force -Path $requests, $responses | Out-Null
$id = [Guid]::NewGuid().ToString('N')
$request = Join-Path $requests "$id.txt"
$temporaryRequest = Join-Path $requests "$id.tmp"
$response = Join-Path $responses "$id.txt"
[IO.File]::WriteAllText($temporaryRequest, "$id|export-omni-core-signed", [Text.UTF8Encoding]::new($false))
Move-Item -LiteralPath $temporaryRequest -Destination $request

$deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
try {
    while ([DateTime]::UtcNow -lt $deadline) {
        if (Test-Path -LiteralPath $response) {
            $header, $body = (Get-Content -Raw -Encoding UTF8 -LiteralPath $response) -split '\r?\n', 2
            if ($header -eq "$id|OK") {
                $body
                return
            }
            if ($header -eq "$id|ERROR") {
                throw "Signed Core export failed (request $id): $body"
            }
            throw "Unexpected Editor response for request $id. See '$response'."
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Signed Core export response timed out (request $id). The Editor may already be signing. Check '$response' before retrying."
}
finally {
    Remove-Item -LiteralPath $request -Force -ErrorAction SilentlyContinue
}
