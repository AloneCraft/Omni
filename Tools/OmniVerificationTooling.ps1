# Select the execution route and collect responses owned by that route.
function Get-OmniToolingDirectory {
    param([string]$ProjectRoot)
    $directory = [IO.Path]::GetFullPath((Join-Path $ProjectRoot 'TestResults/VerificationTooling'))
    $current = [IO.DirectoryInfo]::new($directory)
    while ($null -ne $current) {
        if ($current.Exists -and ($current.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Verification tooling state cannot pass through a reparse point: $($current.FullName)"
        }
        $current = $current.Parent
    }
    return $directory
}

function Get-OmniToolingKey {
    param([string]$ProjectRoot)
    $paths = @('Tools/run_tests.ps1', 'Tools/Invoke-OmniOpenEditorCommand.ps1', 'Tools/Invoke-OmniVerificationToolMaintenance.ps1',
        'Tools/OmniObservationOutcome.ps1', 'Tools/OmniVerificationTooling.ps1', 'ProjectSettings/ProjectVersion.txt')
    $hashes = foreach ($path in $paths) {
        (Get-FileHash -LiteralPath (Join-Path $ProjectRoot $path) -Algorithm SHA256 -ErrorAction Stop).Hash
    }
    $protocol = Test-Path -LiteralPath (Join-Path $ProjectRoot 'Temp/OmniOpenEditorAutomation/protocol-v2.txt')
    return "1|$($PSVersionTable.PSVersion)|$($PSVersionTable.PSEdition)|$([Environment]::OSVersion.Version)|$protocol|$($hashes -join '|')"
}

function Get-OmniToolingSelection {
    param([string]$ProjectRoot, [string]$Mode)
    if ($Mode -ne 'Auto') { return $Mode }
    try {
        $directory = Get-OmniToolingDirectory $ProjectRoot
        $policy = Join-Path $directory 'selection.json'
        if (Test-Path -LiteralPath $policy -PathType Leaf) {
            $data = Get-Content -LiteralPath $policy -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
            if ($data.Accepted -eq $true -and $data.Key -ceq (Get-OmniToolingKey $ProjectRoot)) { return 'InProcess' }
        }
    } catch {
        Write-Verbose "Verification tooling selection unavailable: $($_.Exception.Message)"
    }
    return 'Legacy'
}

function Test-OmniToolingCalibrationNeeded {
    param([string]$ProjectRoot, [int]$MinimumRequests)
    $directory = Get-OmniToolingDirectory $ProjectRoot
    $history = Join-Path $directory 'runs.jsonl'
    if (!(Test-Path -LiteralPath $history -PathType Leaf)) { return $false }
    $lines = @(Get-Content -LiteralPath $history -Tail $MinimumRequests -Encoding UTF8)
    $requests = ($lines | ForEach-Object { ConvertFrom-Json -InputObject $_ } |
        Where-Object { $_.Mode -eq 'Legacy' -and $_.ExitCode -eq 0 } | Measure-Object Requests -Sum).Sum
    if ([int]$requests -lt $MinimumRequests) { return $false }
    $policy = Join-Path $directory 'selection.json'
    if (!(Test-Path -LiteralPath $policy -PathType Leaf)) { return $true }
    $data = Get-Content -LiteralPath $policy -Raw -Encoding UTF8 | ConvertFrom-Json
    return $data.Key -cne (Get-OmniToolingKey $ProjectRoot)
}

function Write-OmniToolingRun {
    param([string]$ProjectRoot, [hashtable]$Data)
    $directory = Get-OmniToolingDirectory $ProjectRoot
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $Data.Utc = [DateTime]::UtcNow.ToString('O')
    $path = Join-Path $directory 'runs.jsonl'
    # Append once. The caller can skip telemetry if another process holds the file.
    [IO.File]::AppendAllText($path, (($Data | ConvertTo-Json -Compress) + "`n"))
}

function Move-OmniOwnedResponse {
    param([string]$ProjectRoot, $Response)
    if ($null -eq $Response -or !$Response.OwnedResponsePath -or $Response.RequestId -cnotmatch '^[0-9a-f]{32}$') { return $null }
    $expected = Join-Path $ProjectRoot "Temp/OmniOpenEditorAutomation/responses/$($Response.RequestId).txt"
    if ([IO.Path]::GetFullPath($Response.OwnedResponsePath) -ine [IO.Path]::GetFullPath($expected)) { return $null }
    try {
        if ([IO.File]::GetAttributes((Split-Path -Parent $expected)) -band [IO.FileAttributes]::ReparsePoint) { return $null }
        $source = Get-Item -LiteralPath $expected -ErrorAction Stop
        if ($source.PSIsContainer -or ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) { return $null }
        if ([IO.File]::ReadAllText($source.FullName) -cne $Response.RawResponse) { return $null }
        $directory = Join-Path (Get-OmniToolingDirectory $ProjectRoot) 'Quarantine'
        [IO.Directory]::CreateDirectory($directory) | Out-Null
        if ([IO.File]::GetAttributes($directory) -band [IO.FileAttributes]::ReparsePoint) { return $null }
        # Quarantine only a response that the requesting client has acknowledged.
        $stamp = [DateTime]::UtcNow.ToString('yyyyMMddHHmmss', [Globalization.CultureInfo]::InvariantCulture)
        $target = Join-Path $directory "$stamp-$($Response.RequestId).txt"
        $hash = (Get-FileHash -LiteralPath $source.FullName -Algorithm SHA256 -ErrorAction Stop).Hash
        [IO.File]::Move($source.FullName, $target)
        try {
            $receipt = [IO.File]::Open("$target.sha256", [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try {
                $bytes = [Text.Encoding]::ASCII.GetBytes($hash)
                $receipt.Write($bytes, 0, $bytes.Length)
            } finally {
                $receipt.Dispose()
            }
        } catch {
            # Without a receipt, leave the response available for manual restoration.
            Write-Verbose "Retaining response without a receipt: $($_.Exception.Message)"
        }
        return $target
    } catch {
        Write-Verbose "Retaining response: $($_.Exception.Message)"
        return $null
    }
}

function Get-OmniVerifiedQuarantineReceipt {
    param([string]$ResponsePath)
    try {
        $receipt = Get-Item -LiteralPath "$ResponsePath.sha256" -ErrorAction Stop
        if ($receipt.PSIsContainer -or ($receipt.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $receipt.Length -ne 64) {
            return $null
        }
        $hash = [IO.File]::ReadAllText($receipt.FullName)
        if ($hash -cmatch '^[0-9A-F]{64}$' -and
            (Get-FileHash -LiteralPath $ResponsePath -Algorithm SHA256 -ErrorAction Stop).Hash -ceq $hash) {
            return $receipt.FullName
        }
    } catch {
        Write-Verbose "Retaining response without a verified receipt: $($_.Exception.Message)"
    }
}

function Invoke-OmniResponseGc {
    param([string]$ProjectRoot, [switch]$Apply, [datetime]$Now = [DateTime]::UtcNow, [switch]$Scheduled)
    $directory = Get-OmniToolingDirectory $ProjectRoot
    $quarantine = Join-Path $directory 'Quarantine'
    if (!(Test-Path -LiteralPath $quarantine -PathType Container) -or
        ([IO.File]::GetAttributes($quarantine) -band [IO.FileAttributes]::ReparsePoint)) { return }
    $stampFile = Join-Path $directory 'gc-last-run.txt'
    if ($Scheduled -and (Test-Path -LiteralPath $stampFile -PathType Leaf) -and
        [IO.File]::GetLastWriteTimeUtc($stampFile) -gt $Now.AddHours(-24)) { return }
    foreach ($candidate in (Get-ChildItem -LiteralPath $quarantine -File)) {
        if ($candidate.Name -cnotmatch '^(\d{14})-[0-9a-f]{32}\.txt$' -or
            ($candidate.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
        $date = [datetime]::MinValue
        $styles = [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal
        if (![datetime]::TryParseExact($Matches[1], 'yyyyMMddHHmmss', [Globalization.CultureInfo]::InvariantCulture,
                 $styles, [ref]$date) -or $date -gt $Now.AddDays(-7)) { continue }
        $receipt = Get-OmniVerifiedQuarantineReceipt $candidate.FullName
        if (!$receipt) { continue }
        $removed = $false
        if ($Apply) {
            try {
                Remove-Item -LiteralPath $candidate.FullName -ErrorAction Stop
                $removed = $true
                Remove-Item -LiteralPath $receipt -ErrorAction Stop
            } catch {
                Write-Verbose "Retaining quarantined response: $($_.Exception.Message)"
            }
        }
        [pscustomobject]@{ Path = $candidate.FullName; Bytes = $candidate.Length; Removed = $removed }
    }
    if ($Scheduled -and $Apply) {
        [IO.File]::WriteAllText($stampFile, $Now.ToString('O'))
    }
}

function Restore-OmniOwnedResponse {
    param([string]$ProjectRoot, [string]$Name)
    if ($Name -cnotmatch '^\d{14}-([0-9a-f]{32})\.txt$') { throw 'Expected a quarantined response file name.' }
    $requestId = $Matches[1]
    $quarantine = Join-Path (Get-OmniToolingDirectory $ProjectRoot) 'Quarantine'
    if ([IO.File]::GetAttributes($quarantine) -band [IO.FileAttributes]::ReparsePoint) { throw 'Invalid quarantine directory.' }
    $source = Get-Item -LiteralPath (Join-Path $quarantine $Name) -ErrorAction Stop
    if ($source.PSIsContainer -or ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid quarantined file.' }
    $responses = Join-Path $ProjectRoot 'Temp/OmniOpenEditorAutomation/responses'
    if ([IO.File]::GetAttributes($responses) -band [IO.FileAttributes]::ReparsePoint) { throw 'Invalid response directory.' }
    $target = Join-Path $responses "$requestId.txt"
    $receipt = Get-OmniVerifiedQuarantineReceipt $source.FullName
    [IO.File]::Move($source.FullName, $target)
    if ($receipt) { Remove-Item -LiteralPath $receipt -ErrorAction Continue }
    return $target
}
