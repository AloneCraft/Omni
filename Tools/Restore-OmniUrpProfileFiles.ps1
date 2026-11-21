[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [string] $ProjectPath
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path -LiteralPath $ProjectPath).ProviderPath
if (!(Test-Path -LiteralPath (Join-Path $projectRoot 'ProjectSettings/ProjectVersion.txt'))) {
    throw 'ProjectPath must identify a Unity project.'
}

function Resolve-RecoveryPath([string] $BasePath, [string] $RelativePath) {
    $resolved = $BasePath
    foreach ($part in $RelativePath.Split('/')) {
        if (!$part -or $part -match '[<>:"\\|?*\x00-\x1f]|[ .]$|^(?i:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\.|$)') {
            throw "Invalid recovery path: $RelativePath"
        }
        $resolved = Join-Path $resolved $part
        $entry = Get-Item -LiteralPath $resolved -Force -ErrorAction SilentlyContinue
        if ($entry -and ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Recovery path contains a link or junction: $RelativePath"
        }
    }
    return $resolved
}

function Get-RecoveryHash([string] $Path) {
    if ([IO.File]::Exists($Path)) {
        return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    return ''
}

function Write-Atomically([string] $Path, [byte[]] $Content) {
    $directory = [IO.Path]::GetDirectoryName($Path)
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $temporary = Join-Path $directory ([Guid]::NewGuid().ToString('N') + '~')
    try {
        $stream = [IO.File]::Open($temporary, 'CreateNew', 'Write', 'None')
        try {
            $stream.Write($Content, 0, $Content.Length)
            $stream.Flush($true)
        }
        finally { $stream.Dispose() }
        if ([IO.File]::Exists($Path)) { [IO.File]::Replace($temporary, $Path, [NullString]::Value) }
        else { [IO.File]::Move($temporary, $Path) }
    }
    finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
}

$editorLockPath = Resolve-RecoveryPath $projectRoot 'Temp/UnityLockfile'
$editorLock = $null
$writer = $null
try {
    if ([IO.File]::Exists($editorLockPath)) {
        try { $editorLock = [IO.File]::Open($editorLockPath, 'Open', 'ReadWrite', 'None') }
        catch { throw 'Close the Unity Editor for this project before restoring its profile files.' }
    }

    $storage = Resolve-RecoveryPath $projectRoot 'ProjectSettings/Omni/UrpProfileActivation~'
    $statePath = Resolve-RecoveryPath $storage 'state.json'
    $writerPath = Resolve-RecoveryPath $storage 'writer.lock'
    $writer = [IO.File]::Open($writerPath, 'OpenOrCreate', 'ReadWrite', 'None')
    $state = Get-Content -Raw -Encoding UTF8 -LiteralPath $statePath | ConvertFrom-Json
    if ($state.pendingJournal -cnotmatch '^[0-9a-f]{32}$') { throw 'There is no valid pending profile transaction.' }
    $journalDir = Resolve-RecoveryPath $storage "journals/$($state.pendingJournal)"
    $journalPath = Resolve-RecoveryPath $journalDir 'journal.json'
    $journal = Get-Content -Raw -Encoding UTF8 -LiteralPath $journalPath | ConvertFrom-Json
    if ($journal.id -cne $state.pendingJournal -or !$journal.changes) { throw 'Invalid profile recovery journal.' }

    $permitted = '^(Assets/OmniActiveShaderConverter/Editor/(.+\.cs|Omni\.ActiveShaderConverter\.asmdef)|Assets/Radial/(Packages/|Hlsl/(FacePlane/)?Packages/)com\.unity\.render-pipelines\.(universal|core)/.+\.(shader|shadergraph|hlsl)|Assets/Radial/Hlsl/GraphFunctions/[0-9a-f]{32}\.hlsl)(\.meta)?$'
    $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $operations = for ($index = 0; $index -lt $journal.changes.Count; $index++) {
        $change = $journal.changes[$index]
        if ($change.path -cnotmatch $permitted -or !$seen.Add($change.path) -or
            [string]$change.before -cnotmatch '^([0-9a-f]{64})?$' -or [string]$change.after -cnotmatch '^([0-9a-f]{64})?$') {
            throw "Invalid recovery record: $($change.path)"
        }
        $destination = Resolve-RecoveryPath $projectRoot $change.path
        $current = Get-RecoveryHash $destination
        if ($current -ceq [string]$change.before) { continue }
        if ($current -cne [string]$change.after) { throw "File changed outside the transaction: $($change.path)" }
        $backupBytes = $null
        if ($change.before) {
            $backup = Resolve-RecoveryPath $journalDir "$index.before"
            $backupBytes = [IO.File]::ReadAllBytes($backup)
            $digest = [Security.Cryptography.SHA256]::Create()
            try { $actual = [BitConverter]::ToString($digest.ComputeHash($backupBytes)).Replace('-', '').ToLowerInvariant() }
            finally { $digest.Dispose() }
            if ($actual -cne $change.before) { throw "Backup checksum mismatch: $($change.path)" }
        }
        if ($change.path.StartsWith('Assets/OmniActiveShaderConverter/Editor/', [StringComparison]::Ordinal)) {
            [pscustomobject]@{ Path = $destination; BackupBytes = $backupBytes }
        }
    }

    if ($PSCmdlet.ShouldProcess($projectRoot, 'Restore the Converter files recorded in the pending URP profile journal')) {
        foreach ($operation in $operations) {
            if ($null -eq $operation.BackupBytes) { [IO.File]::Delete($operation.Path) }
            else { Write-Atomically $operation.Path $operation.BackupBytes }
        }
        $state.reverting = $true
        $state.phase = 'offline-restored'
        Write-Atomically $statePath ([Text.Encoding]::UTF8.GetBytes(($state | ConvertTo-Json -Depth 12 -Compress)))
        Write-Output 'Previous Converter sources restored. Reopen Unity to restore and verify the remaining profile assets.'
    }
}
finally {
    if ($writer) { $writer.Dispose() }
    if ($editorLock) { $editorLock.Dispose() }
}
