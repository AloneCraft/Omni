param(
    [Parameter(Mandatory=$true)][string]$Id,
    [string]$ManifestPath='ExternalData/PlanetSurface/base-data.manifest.json'
)
$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$manifest=Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $projectRoot $ManifestPath) | ConvertFrom-Json
$entries=@($manifest.developmentOriginals | Where-Object {$_.id -eq $Id})
if($entries.Count -ne 1){throw "Unknown or ambiguous original ID: $Id"}
$entry=$entries[0]
$target=[IO.Path]::GetFullPath((Join-Path $projectRoot $entry.path))
$allowed=[IO.Path]::GetFullPath((Join-Path $projectRoot 'ExternalData/EarthToMoon/NASA/Originals'))+[IO.Path]::DirectorySeparatorChar
if(-not $target.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Download target outside development originals.'}
if(([Uri]$entry.url).Scheme -ne 'https'){throw 'HTTPS source required.'}
function Test-Original([string]$path) {
    if((Get-Item -LiteralPath $path).Length -ne $entry.bytes){throw "Original size mismatch: $path"}
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.sha256){throw "Original SHA256 mismatch: $path"}
}
if(Test-Path -LiteralPath $target){
    Test-Original $target
    Write-Output "Already verified: $target"
    exit 0
}
New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
$temporary=$target+'.'+[Guid]::NewGuid().ToString('N')+'.part'
try {
    Invoke-WebRequest -Uri $entry.url -OutFile $temporary -UseBasicParsing
    Test-Original $temporary
    # Publish only verified content. Never overwrite an existing original.
    Move-Item -LiteralPath $temporary -Destination $target -ErrorAction Stop
    Write-Output "Downloaded and SHA256 verified: $target"
} finally {
    if(Test-Path -LiteralPath $temporary){Remove-Item -LiteralPath $temporary}
}
