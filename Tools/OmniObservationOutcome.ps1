# Shared helpers for the observation outcome protocol of the open-Editor automation.
# Dot-source this file: . (Join-Path $PSScriptRoot 'OmniObservationOutcome.ps1')
#
# Outcome and exit code:
#   Passed      = 0  (the observation was valid and the check passed)
#   Failed      = 1  (the observation was valid and the check failed)
#   Unavailable = 2  (the observation itself was invalid; neither a pass nor a failure)
#
# A response is "<requestId>|OK" or "<requestId>|ERROR" on the first line, then the body.
# Commands that return an observation put this marker on the first body line:
#   omni-observation-outcome=<Passed|Failed|Unavailable>; reasons=<Reason[,Reason...]|none>
# Without a marker, OK is Passed and ERROR is Failed (the previous behaviour).
# A marker that disagrees with the status line (Passed with ERROR, or Failed/Unavailable
# with OK) is a protocol error and is reported as Failed, never as a pass.
# This file is ASCII only and must work under Set-StrictMode -Version Latest.

$script:OmniObservationMarkerPattern =
    '^omni-observation-outcome=(Passed|Failed|Unavailable); reasons=(none|[A-Za-z]+(?:,[A-Za-z]+)*)\r?$'

function Get-OmniObservationExitCode {
    param([Parameter(Mandatory = $true)][string]$Outcome)

    switch ($Outcome) {
        'Passed' { return 0 }
        'Unavailable' { return 2 }
        default { return 1 }
    }
}

function ConvertFrom-OmniAutomationResponse {
    param(
        [Parameter(Mandatory = $true)][string]$RequestId,
        [AllowEmptyString()][string]$Response
    )

    if ($null -eq $Response) { $Response = '' }
    $lineBreakIndex = $Response.IndexOf("`n")
    $statusLine = if ($lineBreakIndex -ge 0) {
        $Response.Substring(0, $lineBreakIndex)
    } else {
        $Response
    }
    $statusLine = $statusLine.TrimEnd("`r")
    $body = if ($lineBreakIndex -ge 0) {
        $Response.Substring($lineBreakIndex + 1)
    } else {
        ''
    }

    $statusOk = $statusLine -eq "$RequestId|OK"
    $statusError = $statusLine -eq "$RequestId|ERROR"
    $protocolError = ''
    $reasons = [string[]]@()

    $bodyBreakIndex = $body.IndexOf("`n")
    $firstBodyLine = if ($bodyBreakIndex -ge 0) {
        $body.Substring(0, $bodyBreakIndex)
    } else {
        $body
    }
    $markerMatch = [regex]::Match($firstBodyLine, $script:OmniObservationMarkerPattern)

    if (-not ($statusOk -or $statusError)) {
        $outcome = 'Failed'
        $protocolError = "unexpected status line: $statusLine"
    } elseif ($markerMatch.Success) {
        $outcome = $markerMatch.Groups[1].Value
        $reasonText = $markerMatch.Groups[2].Value
        if ($reasonText -ne 'none') {
            $reasons = [string[]]$reasonText.Split(',')
        }
        if (($outcome -eq 'Passed' -and -not $statusOk) -or
            ($outcome -ne 'Passed' -and $statusOk)) {
            $protocolError = "marker outcome $outcome disagrees with status line $statusLine"
            $outcome = 'Failed'
        }
    } elseif ($statusOk) {
        $outcome = 'Passed'
    } else {
        $outcome = 'Failed'
    }

    return [pscustomobject]@{
        Succeeded = ($outcome -eq 'Passed')
        Outcome = $outcome
        ExitCode = (Get-OmniObservationExitCode -Outcome $outcome)
        Reasons = $reasons
        StatusLine = $statusLine
        Body = $body
        ProtocolError = $protocolError
    }
}

# Aggregates independent observations: any 1 (or an unknown code) -> 1, otherwise any 2 -> 2,
# all 0 -> 0. An empty aggregation is 2 because nothing was observed.
function Get-OmniAggregateExitCode {
    param([AllowNull()][AllowEmptyCollection()][int[]]$ExitCodes)

    if ($null -eq $ExitCodes -or $ExitCodes.Length -eq 0) {
        return 2
    }

    $unavailable = $false
    foreach ($code in $ExitCodes) {
        if ($code -eq 0) { continue }
        if ($code -eq 2) {
            $unavailable = $true
            continue
        }
        return 1
    }
    if ($unavailable) { return 2 }
    return 0
}
