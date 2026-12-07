[CmdletBinding()]
param(
    [switch]$RebuildAll,
    [switch]$PlanOnly,
    [string[]]$Candidate,
    [string[]]$PackageRoot,
    [string]$HubEditorRoot = 'C:\Program Files\Unity\Hub\Editor',
    [string]$Python = 'C:\Python314\python.exe'
)

$ErrorActionPreference = 'Stop'
$arguments = @('-B', (Join-Path $PSScriptRoot 'SampleProjectAcceptance\update_urp_distribution.py'),
    '--editor-root', $HubEditorRoot)
if ($RebuildAll) { $arguments += '--rebuild-all' }
if ($PlanOnly) { $arguments += '--plan-only' }
foreach ($path in $Candidate) { $arguments += @('--candidate', $path) }
foreach ($path in $PackageRoot) { $arguments += @('--package-root', $path) }
& $Python @arguments
exit $LASTEXITCODE
