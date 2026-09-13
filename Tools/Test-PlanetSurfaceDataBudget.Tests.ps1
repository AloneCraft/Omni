$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$projectRoot=Split-Path -Parent $PSScriptRoot
$fixtureRelative='Temp/PlanetSurfaceBudgetTests/'+[Guid]::NewGuid().ToString('N')
$fixture=Join-Path $projectRoot $fixtureRelative
New-Item -ItemType Directory -Path $fixture -Force | Out-Null
$audit=Join-Path $PSScriptRoot 'Test-PlanetSurfaceDataBudget.ps1'
$manifestPath=Join-Path $projectRoot 'ExternalData/PlanetSurface/base-data.manifest.json'
$original=Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestPath
$utf8=New-Object Text.UTF8Encoding($false)
$script:checks=0
function Check-Failure([string]$name,[scriptblock]$change,[string]$expected) {
    $document=$original | ConvertFrom-Json
    & $change $document
    $relative=$fixtureRelative+'/'+$name+'.json'
    [IO.File]::WriteAllText((Join-Path $projectRoot $relative),($document|ConvertTo-Json -Depth 20),$utf8)
    $failed=$false
    try { & $audit -ManifestPath $relative -RequireContent | Out-Null }
    catch {
        if($_.Exception.Message -notlike "*$expected*"){throw}
        $failed=$true
    }
    if(-not $failed){throw "Expected rejection: $name"}
    Write-Output "PASS: $name"
    $script:checks++
}
& $audit -RequireContent
Check-Failure 'moon-cap' {param($d) $d.bodies[0].budgetBytes=1} 'Body budget exceeded'
Check-Failure 'total-cap' {param($d) $d.totalBudgetBytes=1} 'Total base-data budget exceeded'
Check-Failure 'hash-change' {param($d) $d.bodies[0].files[0].sha256=('0'*64)} 'SHA256 mismatch'
Check-Failure 'size-change' {param($d) $d.bodies[0].files[0].bytes=4} 'Size mismatch'
Check-Failure 'path-escape' {param($d) $d.bodies[0].files[0].path='../outside.bin'} 'Path outside project'
Check-Failure 'duplicate-body' {param($d) $d.bodies=@($d.bodies[0],$d.bodies[0])} 'Duplicate body ID'
# A pointer must be charged as the 2GB object, not as a tiny text file.
$pointerRelative=$fixtureRelative+'/large-lfs.bin'
[IO.File]::WriteAllText((Join-Path $projectRoot $pointerRelative),
    "version https://git-lfs.github.com/spec/v1`noid sha256:$('0'*64)`nsize 2000000000`n",$utf8)
$document=$original|ConvertFrom-Json
$document.bodies[0].id='TestBody'
$document.bodies[0].budgetBytes=3000000000
$document.bodies[0].files=@([pscustomobject]@{path=$pointerRelative;bytes=2000000000;sha256=('0'*64)})
$relative=$fixtureRelative+'/lfs.json'
[IO.File]::WriteAllText((Join-Path $projectRoot $relative),($document|ConvertTo-Json -Depth 20),$utf8)
$failed=$false
try { & $audit -ManifestPath $relative | Out-Null }
catch {if($_.Exception.Message -notlike '*Total base-data budget exceeded*'){throw};$failed=$true}
if(-not $failed){throw 'LFS pointer bypassed real-size budget.'}
Write-Output "PASS: lfs-real-size"
Write-Output "PASS: $($script:checks+1) negative checks; fixtures retained in $fixtureRelative"
