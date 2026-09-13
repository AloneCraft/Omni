param(
    [string]$ManifestPath='ExternalData/PlanetSurface/base-data.manifest.json',
    [switch]$RequireContent
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$projectRoot=[IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
function Resolve-ProjectFile([string]$relative) {
    if([IO.Path]::IsPathRooted($relative)){throw "Expected project-relative path: $relative"}
    $resolved=[IO.Path]::GetFullPath((Join-Path $projectRoot $relative))
    if(-not $resolved.StartsWith($projectRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
        throw "Path outside project: $relative"
    }
    return $resolved
}
$manifestFile=Resolve-ProjectFile $ManifestPath
$manifest=Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestFile | ConvertFrom-Json
if($manifest.schemaVersion -ne 1){throw 'Unsupported manifest schema.'}
if($manifest.totalBudgetBytes -gt 1000000000 -or $manifest.totalBudgetBytes -le 0){throw 'Invalid total base-data budget.'}
$seen=@{}
$bodyIds=@{}
[long]$total=(Get-Item -LiteralPath $manifestFile).Length
foreach($body in $manifest.bodies){
    if($bodyIds.ContainsKey($body.id)){throw "Duplicate body ID: $($body.id)"}
    $bodyIds[$body.id]=$true
    [long]$subtotal=0
    foreach($entry in $body.files){
        $path=Resolve-ProjectFile $entry.path
        if($seen.ContainsKey($path)){throw "Duplicate base-data registration: $($entry.path)"}
        $seen[$path]=$true
        if($entry.sha256 -notmatch '^[a-fA-F0-9]{64}$' -or $entry.bytes -le 0){throw "Invalid content identity: $path"}
        $file=Get-Item -LiteralPath $path
        [long]$size=$file.Length
        $hash=$null
        $pointer=$false
        if($size -lt 1024){
            $small=Get-Content -Raw -Encoding UTF8 -LiteralPath $path
            if($small.StartsWith('version https://git-lfs.github.com/spec/v1')){
                if($small -notmatch '(?m)^size (\d+)\r?$'){throw "Invalid LFS size: $path"}
                $size=[long]$Matches[1]
                if($small -notmatch '(?m)^oid sha256:([a-f0-9]{64})\r?$'){throw "Invalid LFS object ID: $path"}
                $hash=$Matches[1]
                $pointer=$true
            }
        }
        if($size -ne $entry.bytes){throw "Size mismatch: $path expected=$($entry.bytes) actual=$size"}
        if(-not $pointer){$hash=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash}
        if($hash -ne $entry.sha256){throw "SHA256 mismatch: $path"}
        if($pointer){
            if($RequireContent){throw "LFS content must be downloaded before verification: $path"}
            Write-Warning "Counted real LFS object size (content not present): $($entry.path)"
        }
        $subtotal+=$size
    }
    if($body.budgetBytes -le 0 -or ($body.id -eq 'Moon' -and $body.budgetBytes -gt 100000000)){
        throw "Invalid body budget: $($body.id)"
    }
    # Charge the entire manifest conservatively to each body, including seed/settings.
    $charged=$subtotal+(Get-Item -LiteralPath $manifestFile).Length
    if($charged -gt $body.budgetBytes){throw "Body budget exceeded: $($body.id) $charged > $($body.budgetBytes)"}
    Write-Output "$($body.id): $subtotal data bytes, $charged including manifest / $($body.budgetBytes)"
    $total+=$subtotal
}
if($total -gt $manifest.totalBudgetBytes){throw "Total base-data budget exceeded: $total > $($manifest.totalBudgetBytes)"}
Write-Output "TOTAL: $total / $($manifest.totalBudgetBytes) bytes (manifest included; actual LFS sizes)"
