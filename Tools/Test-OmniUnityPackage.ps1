[CmdletBinding()]
param(
    [string]$PackagePath = 'TestResults/Distribution/Omni-0.1.0.unitypackage',
    [string]$ManifestPath = 'TestResults/Distribution/Omni-0.1.0.package-manifest.json'
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$packageFull = (Resolve-Path (Join-Path $projectRoot $PackagePath)).Path
$manifestFull = (Resolve-Path (Join-Path $projectRoot $ManifestPath)).Path
$runId = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$inspectionRoot = Join-Path $projectRoot "Temp/OmniPackageInspection/$runId"
$null = New-Item -ItemType Directory -Path $inspectionRoot -Force

$archiveEntries = @(& tar -tf $packageFull)
if ($LASTEXITCODE -ne 0) {
    throw "Could not list unitypackage archive: $packageFull"
}
$pathnameEntries = @($archiveEntries | Where-Object { $_ -match '(^|/)pathname$' })
if ($pathnameEntries.Count -eq 0) {
    throw "The unitypackage contains no pathname entries: $packageFull"
}

$entryListPath = Join-Path $inspectionRoot 'pathname-entries.txt'
[IO.File]::WriteAllLines($entryListPath, $pathnameEntries, [Text.UTF8Encoding]::new($false))
& tar -xf $packageFull -C $inspectionRoot -T $entryListPath
if ($LASTEXITCODE -ne 0) {
    throw "Could not extract unitypackage pathname entries: $packageFull"
}

$actual = @(
    Get-ChildItem -LiteralPath $inspectionRoot -Recurse -File -Filter pathname |
        ForEach-Object { (Get-Content -Raw -Encoding UTF8 -LiteralPath $_.FullName).Trim() } |
        Sort-Object -Unique
)
$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestFull | ConvertFrom-Json
$expected = @($manifest.assetPaths | Sort-Object -Unique)
$missing = @($expected | Where-Object { $_ -notin $actual })
$unexpected = @($actual | Where-Object { $_ -notin $expected })

$deniedPatterns = @(
    '^Assets/Development(?:/|$)',
    '^Assets/Radial(?:/|$)',
    '(^|/)(Library|Logs|Temp)(/|$)',
    '(?i)(^|/)(\.env|[^/]*credential[^/]*|[^/]*secret[^/]*|[^/]*\.(pfx|p12|pem|key))$'
)
$denied = @(
    $actual | Where-Object {
        $candidate = $_
        @($deniedPatterns | Where-Object { $candidate -match $_ }).Count -gt 0
    }
)

$required = @(
    'Assets/Omni/Radial/Resources/OmniShaderCatalog.asset',
    'Assets/Omni/Radial/Universal Render Pipeline/StandardUrp.manifest.json',
    'Assets/Omni/Radial/Diagnostics/UnsupportedConversion.shader',
    'Assets/Omni/Verification/Hub.unity',
    'Assets/Omni/Verification/Functions/FunctionsVerification.unity',
    'Assets/Omni/Runtime/Sharders/RadialCameraMotionVectors.shader',
    'Assets/Omni/Third-Party Notices.txt',
    'Assets/Omni/Documentation/Licenses/com.unity.render-pipelines.universal-LICENSE.md'
)
$requiredMissing = @($required | Where-Object { $_ -notin $actual })
$actualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $packageFull).Hash.ToLowerInvariant()
$hashMatches = $actualHash -eq [string]$manifest.packageSha256
$passed = $missing.Count -eq 0 -and $unexpected.Count -eq 0 -and
    $denied.Count -eq 0 -and $requiredMissing.Count -eq 0 -and $hashMatches

$report = [ordered]@{
    runId = $runId
    passed = $passed
    packagePath = $packageFull
    packageBytes = (Get-Item -LiteralPath $packageFull).Length
    sha256 = $actualHash
    hashMatchesManifest = $hashMatches
    expectedPathCount = $expected.Count
    actualPathCount = $actual.Count
    missing = $missing
    unexpected = $unexpected
    denied = $denied
    requiredMissing = $requiredMissing
    inspectionRoot = $inspectionRoot
}
$reportPath = Join-Path (Split-Path $manifestFull) 'Omni-0.1.0.package-inspection.json'
# Windows PowerShell 5.1 has no utf8NoBOM encoding; write UTF-8 without BOM explicitly.
[IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))

if (-not $passed) {
    throw "Omni unitypackage inspection failed. See $reportPath"
}

$inspectionRootFull = [IO.Path]::GetFullPath($inspectionRoot)
$inspectionBaseFull = [IO.Path]::GetFullPath((Join-Path $projectRoot 'Temp/OmniPackageInspection'))
if (-not $inspectionRootFull.StartsWith(
    $inspectionBaseFull + [IO.Path]::DirectorySeparatorChar,
    [StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to remove unexpected package inspection path: $inspectionRootFull"
}
Remove-Item -LiteralPath $inspectionRootFull -Recurse -Force
if (-not @(Get-ChildItem -LiteralPath $inspectionBaseFull -Force).Count) {
    Remove-Item -LiteralPath $inspectionBaseFull -Force
}

Write-Output (
    "Omni unitypackage inspection passed: paths={0}, bytes={1}, sha256={2}, report={3}" -f
    $actual.Count, $report.packageBytes, $actualHash, $reportPath)
