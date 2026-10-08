# Builds and statically validates the Omni release packages locally (same scripts as GitHub Actions).
# Usage: powershell -File Packaging/BuildPackages.ps1 -Version 0.1.0 [-Out dist]
# Keep this file ASCII (Windows PowerShell 5.1 reads a BOM-less script in the ANSI code page).
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Out = 'dist'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    python Packaging/build_packages.py all --version $Version --out $Out
    if ($LASTEXITCODE -ne 0) { throw 'build_packages.py failed.' }
    python Packaging/validate_packages.py --dir $Out --version $Version
    if ($LASTEXITCODE -ne 0) { throw 'validate_packages.py failed.' }
} finally {
    Pop-Location
}
