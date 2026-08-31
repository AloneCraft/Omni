param(
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\6000.5.10f1\Editor\Unity.exe',
    [string]$OutputDirectory = ''
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$logDirectory = Join-Path $projectRoot 'Logs'
New-Item -ItemType Directory -Force -Path $logDirectory | Out-Null
$script:projectSettingsPath = Join-Path $projectRoot 'ProjectSettings\ProjectSettings.asset'
$script:windowsEntryPattern = '(?m)^  - m_BuildTarget: WindowsStandaloneSupport\r?\n    m_APIs: [^\r\n]*\r?\n    m_Automatic: [^\r\n]*\r?\n'
$script:graphicsApiSectionEnd = '  m_DefaultShaderChunkSizeInMB:'
$originalProjectSettings = [IO.File]::ReadAllText($script:projectSettingsPath)
$script:originalWindowsEntry = [regex]::Match(
    $originalProjectSettings,
    $script:windowsEntryPattern).Value
Write-Output "[Omni] Captured original Windows Graphics API entry: length=$($script:originalWindowsEntry.Length)."
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $projectRoot 'Temp\OmniPerformance\Players\Garden'
}

function Invoke-UnityStep {
    param(
        [string]$Method,
        [string]$LogName,
        [string[]]$AdditionalArguments = @()
    )

    $arguments = @(
        '-batchmode',
        '-force-d3d12',
        '-projectPath', $projectRoot,
        '-executeMethod', $Method
    ) + $AdditionalArguments + @(
        '-logFile', (Join-Path $logDirectory $LogName),
        '-quit'
    )

    $startArguments = @{
        FilePath = $UnityPath
        ArgumentList = $arguments
        PassThru = $true
        WindowStyle = 'Hidden'
    }
    $process = Start-Process @startArguments
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw "Unity step failed: method=$Method, exitCode=$($process.ExitCode)"
    }
}

$pendingError = $null
try {
    Invoke-UnityStep -Method 'Omni.Editor.Performance.OmniPerformancePlayerBuilder.PrepareGardenDx12FromCommandLine' -LogName 'GardenDx12Prepare.log'

    Invoke-UnityStep -Method 'Omni.Editor.Performance.OmniPerformancePlayerBuilder.BuildPreparedGardenFromCommandLine' -LogName 'GardenDx12DevelopmentBuild.log' -AdditionalArguments @(
        '-omni-performance-build-output', $OutputDirectory
    )
}
catch {
    $pendingError = $_
}
finally {
    try {
        Invoke-UnityStep -Method 'Omni.Editor.Performance.OmniPerformancePlayerBuilder.RestoreGardenGraphicsApisFromCommandLine' -LogName 'GardenDx12Restore.log'
    }
    catch {
        Write-Warning "Garden Graphics API settings could not be restored automatically: $_"
        if ($null -eq $pendingError) {
            $pendingError = $_
        }
    }

    # C#側のraw復元とUnity終了時シリアライズが競合しないよう、Editor終了後に静止時間を置きます。
    Start-Sleep -Milliseconds 2000
    $restoreSucceeded = $false
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        $settingsText = [IO.File]::ReadAllText($script:projectSettingsPath)
        $entryBeforeRestore = [regex]::Match(
            $settingsText,
            $script:windowsEntryPattern).Value
        Write-Output "[Omni] Graphics API restore attempt=$attempt, currentLength=$($entryBeforeRestore.Length)."
        $settingsText = [regex]::Replace(
            $settingsText,
            $script:windowsEntryPattern,
            [string]::Empty)
        if (-not [string]::IsNullOrEmpty($script:originalWindowsEntry)) {
            $insertIndex = $settingsText.IndexOf(
                $script:graphicsApiSectionEnd,
                [StringComparison]::Ordinal)
            if ($insertIndex -lt 0) {
                throw 'PlayerSettings Graphics API section was not found.'
            }

            $settingsText = $settingsText.Insert(
                $insertIndex,
                $script:originalWindowsEntry)
        }

        [IO.File]::WriteAllText(
            $script:projectSettingsPath,
            $settingsText,
            [Text.UTF8Encoding]::new($false))
        Start-Sleep -Milliseconds 750
        $restoredWindowsEntry = [regex]::Match(
            [IO.File]::ReadAllText($script:projectSettingsPath),
            $script:windowsEntryPattern).Value
        if ([string]::Equals(
            $restoredWindowsEntry,
            $script:originalWindowsEntry,
            [StringComparison]::Ordinal)) {
            $restoreSucceeded = $true
            Write-Output "[Omni] Verified Graphics API restore: path=$($script:projectSettingsPath), attempt=$attempt."
            break
        }
    }

    if (-not $restoreSucceeded) {
        throw 'The original Windows Graphics API entry was not restored exactly.'
    }

    Write-Output '[Omni] Original Windows Graphics API entry restored.'
}

if ($null -ne $pendingError) {
    throw $pendingError
}
