# Builds the Asteria city kit with Blender (build_kit.py) and optionally verifies determinism / installs it into the Unity project.
# ASCII only on purpose: Windows PowerShell 5.1 reads BOM-less files as cp932.
#
# Usage (from anywhere):
#   powershell -File Invoke-BuildKit.ps1 [-Out <dir>] [-Res 4096] [-Verify] [-Install] [-Preview <dir>] [-Samples 64]
#     -Verify   build twice into <Out>\a and <Out>\b and compare every file byte for byte (fails on any difference)
#     -Reimport re-read every FBX in Blender and compare triangles / bounds / UV / materials with kit.json (verify_kit.py)
#     -Install  copy Textures, Models and kit.json of the (first) build into Assets/Omni/Development/Asteria/Kit
#     -Preview  also render the preview images (not part of the determinism check)
# Blender runs at below-normal priority on half of the logical cores (user rule, 2026-10-15).
param(
    [string]$Out = '',
    [int]$Res = 4096,
    [switch]$Verify,
    [switch]$Reimport,
    [switch]$Install,
    [string]$Preview = '',
    [int]$Samples = 64,
    [string]$BlenderExe = ''
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$script = Join-Path $here 'build_kit.py'
$project = (Resolve-Path (Join-Path $here '..\..\..\..\..')).Path
if (-not $Out) { $Out = Join-Path $here 'out' }
if (-not $BlenderExe) {
    $found = Get-ChildItem 'G:\Application\Blender\stable' -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending |
        ForEach-Object { Join-Path $_.FullName 'blender.exe' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $found) { throw 'blender.exe not found under G:\Application\Blender\stable. Pass -BlenderExe.' }
    $BlenderExe = $found
}
$cores = [int]([Environment]::ProcessorCount / 2)
$os = Get-CimInstance Win32_OperatingSystem
$used = [int](100 - 100 * $os.FreePhysicalMemory / $os.TotalVisibleMemorySize)
if ($used -ge 80) { throw "Memory use is $used percent (limit 80). Wait for other work to finish." }

function Invoke-Kit([string]$Dir, [string]$PreviewDir) {
    if (Test-Path -LiteralPath $Dir) { Remove-Item -LiteralPath $Dir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $Dir | Out-Null
    $arguments = @('--background', '--factory-startup', '--threads', "$cores", '--python', "`"$script`"", '--', '--out', "`"$Dir`"", '--res', "$Res", '--threads', "$cores")
    if ($PreviewDir) { $arguments += @('--preview', "`"$PreviewDir`"", '--samples', "$Samples") }
    $log = Join-Path $Dir 'blender.log'
    $process = Start-Process -FilePath $BlenderExe -ArgumentList $arguments -PassThru -WindowStyle Hidden -RedirectStandardOutput $log -RedirectStandardError ($log + '.err')
    $null = $process.Handle   # keeps the exit code readable after WaitForExit (Windows PowerShell 5.1)
    $mask = [int64]0
    for ($i = 0; $i -lt $cores; $i++) { $mask = $mask -bor ([int64]1 -shl $i) }
    try { $process.ProcessorAffinity = [IntPtr]$mask; $process.PriorityClass = 'BelowNormal' } catch { Write-Warning "could not limit Blender: $_" }
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "Blender failed (exit $($process.ExitCode)). See $log" }
    $text = Get-Content -LiteralPath $log -Raw
    if ($text -notmatch 'KIT done') { throw "build_kit.py did not finish. See $log" }
    Write-Output (($text -split "`n" | Where-Object { $_ -match '^KIT ' }) -join "`n")
}

$first = if ($Verify) { Join-Path $Out 'a' } else { Join-Path $Out 'build' }
Invoke-Kit $first $Preview
if ($Verify) {
    $second = Join-Path $Out 'b'
    Invoke-Kit $second ''
    $bad = @()
    $files = Get-ChildItem -LiteralPath $first -Recurse -File | Where-Object { $_.Name -notlike 'blender.log*' }
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($first.Length).TrimStart('\')
        $other = Join-Path $second $relative
        if (-not (Test-Path -LiteralPath $other)) { $bad += "missing in b: $relative"; continue }
        if ((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $other -Algorithm SHA256).Hash) { $bad += "differs: $relative" }
    }
    $count = ($files | Measure-Object).Count
    if ($bad.Count -gt 0) { $bad | ForEach-Object { Write-Output $_ }; throw "determinism check FAILED ($($bad.Count) of $count files)" }
    Write-Output "determinism check OK: $count files are byte-identical across two runs"
}
if ($Reimport) {
    $verifyScript = Join-Path $here 'verify_kit.py'
    $verifyLog = Join-Path $first 'verify.log'
    $p = Start-Process -FilePath $BlenderExe -ArgumentList @('--background', '--factory-startup', '--python', "`"$verifyScript`"", '--', '--dir', "`"$first`"") -PassThru -WindowStyle Hidden -RedirectStandardOutput $verifyLog -RedirectStandardError ($verifyLog + '.err')
    $null = $p.Handle
    $p.WaitForExit()
    $lines = Get-Content -LiteralPath $verifyLog | Where-Object { $_ -match '^VERIFY' }
    $lines | ForEach-Object { Write-Output $_ }
    if ($p.ExitCode -ne 0 -or -not ($lines -match 'problems=0')) { throw "FBX reimport check FAILED. See $verifyLog" }
}
if ($Install) {
    $kit = Join-Path $project 'Assets\Omni\Development\Asteria\Kit'
    foreach ($folder in 'Textures', 'Models') {
        $dest = Join-Path $kit $folder
        New-Item -ItemType Directory -Force -Path $dest | Out-Null
        Copy-Item -Path (Join-Path $first "$folder\*") -Destination $dest -Force
    }
    Copy-Item -LiteralPath (Join-Path $first 'kit.json') -Destination (Join-Path $kit 'kit.json') -Force
    Write-Output "installed into $kit"
}
