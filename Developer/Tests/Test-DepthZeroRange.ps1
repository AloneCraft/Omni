param(
    [string]$Configuration = 'Debug',
    [string]$WorkRoot,
    [string]$PhaseScan,
    [string]$DistanceScan,
    [string]$MotionScan,
    [string]$RotationScan
)

# 固定位置は合成入力で値と拒否を確かめる。128地点・到達距離・移動は、指定した完成済みの実測を複製して改変する。
$ErrorActionPreference = 'Stop'
$developer = Split-Path $PSScriptRoot
$root = Split-Path $developer
if (!$WorkRoot) { $WorkRoot = Join-Path $root 'TestResults/DeveloperCli/DepthZeroRange' }
$work = (New-Item -ItemType Directory -Force -Path (Join-Path $WorkRoot ([Guid]::NewGuid().ToString('N')))).FullName
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet build (Join-Path $developer 'Omni.Developer.Cli.csproj') --configuration $Configuration -m:2 --nologo
if ($LASTEXITCODE -ne 0) { throw 'Developer CLI build failed' }
$cli = (Resolve-Path (Join-Path $developer "bin/$Configuration/net10.0/Omni.Developer.Cli.dll")).Path
$script:checks = 0
$inv = [Globalization.CultureInfo]::InvariantCulture

function Invoke-Cli([string[]]$arguments, [int]$expected, [string]$message) {
    # Windows PowerShell は native の標準エラーを例外に変えるため、この呼び出しの間だけ続行にする。
    $ErrorActionPreference = 'Continue'
    $result = (& dotnet $cli @arguments 2>&1 | ForEach-Object { "$_" }) -join "`n"
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($code -ne $expected) { throw "Unexpected exit $code for $($arguments[0]). $result" }
    if ($message -and !$result.Contains($message)) { throw "Expected '$message'. Actual: $result" }
    $script:checks++
}

function Assert-Equal($actual, $expected, [string]$name) {
    if ("$actual" -ne "$expected") { throw "$name was '$actual', expected '$expected'" }
    $script:checks++
}

function Write-Lines([string]$path, [string[]]$lines) {
    [IO.File]::WriteAllLines($path, $lines, (New-Object Text.UTF8Encoding($false)))
}

# 1行は間隔と、手前先・奥先の誤表示画素数。重複は100画素。
function New-Run([string]$name, $d32Points, [string]$metric = 'E25', [string]$folder) {
    $run = Join-Path $work $name
    $target = if ($folder) { Join-Path $run $folder } else { $run }
    [IO.Directory]::CreateDirectory($target) | Out-Null
    $info = @("Synthetic GPU H2=True BRG=False timing=False metric=$metric-v2-six")
    foreach ($mode in 'standard', 'd16', 'd24', 'd32', 'standard24', 'standard16') {
        $info += "$mode Synthetic Universal Render Pipeline/Lit near=0.1 far=100000"
        $near = if ($mode.StartsWith('standard')) { '0' } else { '-3.321928' }
        $info += "$mode distance=50000 log2Near=$near log2Scale=0 format=Synthetic"
    }
    Write-Lines (Join-Path $target 'device.txt') $info
    if (!$folder) { Write-Lines (Join-Path $run 'completed.txt') @('2026-12-22T00:00:00.0000000Z') }
    $formats = @('mode,brg,requested,selected,texture,target,active,rangeTag,rangeStep,state')
    foreach ($entry in @(@('standard','D32_SFloat_S8_UInt','0,0'), @('d16','D16_UNorm','-3,0.0015'), @('d24','D24_UNorm_S8_UInt','-1,5.8E-06'),
            @('d32','D32_SFloat_S8_UInt','-2,9.3E-08'), @('standard24','D24_UNorm_S8_UInt','0,0'), @('standard16','D16_UNorm','0,0'))) {
        $formats += "$($entry[0]),False,$($entry[1]),$($entry[1]),$($entry[1]),$($entry[1]),$($entry[1]),$($entry[2]),Matched"
    }
    if (!$folder) { Write-Lines (Join-Path $run 'formats.csv') $formats }
    $limit = @{ E25 = .25; E05 = .05; E01 = .01 }[$metric]
    $basic = @(@(0, 100, 0), @(1, 100, 0), @(1.002, 0, 0), @(2, 0, 0))
    $rows = @('mode,brg,distanceM,requestedGapM,actualGapM,overlap,ordered,ties,reversed,frontFirstWrong,backFirstWrong,orderedRate,loM,hiM,state')
    $script:frames = @(if ($folder) { Get-Content -LiteralPath (Join-Path $run 'frames.jsonl') })
    foreach ($mode in 'standard', 'd16', 'd24', 'd32', 'standard24', 'standard16') {
        $points = if ($mode -eq 'd32') { $d32Points } elseif ($mode -eq 'standard16') { @(@(0, 100, 0), @(1, 100, 0)) }
            elseif ($mode -eq 'standard') { @(@(0, 100, 0), @(.00390625, 0, 0)) } else { $basic }
        $low = '0'; $high = 'NaN'; $index = 0
        foreach ($point in $points) {
            $gap = ([double]$point[0]).ToString('R', $inv)
            $last = $index -eq $points.Count - 1
            $clear = $mode -eq 'standard16' -and $last
            if (!$clear) { if (($point[1] + $point[2]) / 200 -le $limit) { $high = $gap } else { $low = $gap } }
            $state = if ($index -eq 0) { 'Control' } elseif ($clear) { 'ClearCodeLimit' } elseif (!$last) { 'Searching' }
                elseif ($mode -eq 'standard') { 'FloatInputLimit' } else { 'Bracketed' }
            $ordered = 100 - $point[1]
            $rows += "$mode,False,50000,$gap,$gap,100,$ordered,$($point[1] - $point[2]),$($point[2]),$($point[1]),$($point[2]),$(([double]$ordered / 100).ToString('R', $inv)),$low,$high,$state"
            $index++
        }
        # 検査側と同じ順。最初の1組の準備描画のあと、手前だけ、奥だけ、両方を2順で描く。
        $tag = @{ d16 = -3; d24 = -1; d32 = -2 }[$mode]
        if ($null -eq $tag) { $tag = 0 }
        $stages = @(2) + @(0..(4 * $points.Count - 1) | ForEach-Object { $_ % 4 })
        foreach ($stage in $stages) {
            $front = [int]($stage -ne 1); $back = [int]($stage -ne 0); $reverse = [int]($stage -eq 3)
            $script:frames += "{`"frame`":$($script:frames.Count + 1),`"mode`":`"$mode`",`"front`":$front,`"back`":$back,`"reverse`":$reverse,`"sample`":{`"brg`":false,`"packet`":true,`"depthMode`":$tag}}"
        }
    }
    Write-Lines (Join-Path $run 'frames.jsonl') $script:frames
    $scan = Join-Path $target 'scan.csv'
    Write-Lines $scan $rows
    return $scan
}

function Read-Row([string]$output, [string]$method) {
    return Import-Csv -LiteralPath (Join-Path $output 'zero-fixed.csv') -Encoding UTF8 | Where-Object method -eq $method
}

function Copy-Edited([string]$scan, [string]$name, [string]$file, [scriptblock]$edit) {
    $source = Split-Path $scan
    $copy = Join-Path $work $name
    [IO.Directory]::CreateDirectory($copy) | Out-Null
    Get-ChildItem -LiteralPath $source -File | Where-Object Extension -in '.csv', '.txt', '.jsonl' | Copy-Item -Destination $copy
    $path = Join-Path $copy $file
    $lines = [IO.File]::ReadAllLines($path)
    Write-Lines $path @(& $edit $lines)
    return Join-Path $copy (Split-Path $scan -Leaf)
}

Push-Location $root
try {
    # 0.6 で一度0%になり、0.8 で誤表示が戻る。範囲は 0.8 より上だけになる。
    $points = @(@(0, 100, 0), @(.5, 100, 0), @(.6, 0, 0), @(.8, 60, 0), @(1, 0, 0), @(1.001, 0, 0), @(.7, 80, 40), @(.801, 2, 0))
    $scan = New-Run 'returned' $points
    $output = Join-Path $work 'returned-output'
    Invoke-Cli @('depth-zero-range', $output, $scan) 0
    $row = Read-Row $output 'H2 D32'
    foreach ($expected in @{ state='Range'; firstZeroGapM='0.6'; failBelowGapM='0.5'; failBelowMeanError='0.5'; largestFailGapM='0.801'; rangeLowM='1'
            rangeHighM='1.001'; rangePoints='2'; zeroPoints='3'; points='7'; failuresAboveFirstZero='3'; reversedPoints='1'; coarse='True' }.GetEnumerator()) {
        Assert-Equal $row.($expected.Key) $expected.Value $expected.Key
    }
    if (!$row.note.Contains('範囲は測定点の間では未確認')) { throw 'Missing spacing warning' }
    Assert-Equal (Read-Row $output '標準透視 D32').state 'InputLimit' 'standard D32'
    Assert-Equal (Read-Row $output '標準透視 D16').state 'ClearCodeLimit' 'standard D16'
    Assert-Equal @(Import-Csv -LiteralPath (Join-Path $output 'zero-phase128.csv')).Count 0 'phase rows'

    $single = New-Run 'single' @(@(0, 100, 0), @(1, 100, 0), @(1.002, 0, 0))
    Invoke-Cli @('depth-zero-range', "$work/single-output", $single) 0
    Assert-Equal (Read-Row "$work/single-output" 'H2 D32').state 'SinglePoint' 'single'
    $never = New-Run 'never' @(@(0, 100, 0), @(1, 100, 0), @(1.002, 1, 0))
    Invoke-Cli @('depth-zero-range', "$work/never-output", $never) 0
    $row = Read-Row "$work/never-output" 'H2 D32'
    Assert-Equal $row.state 'NoZeroPoint' 'one wrong pixel'
    Assert-Equal $row.firstZeroGapM '' 'no invented boundary'

    # 同じ試行の別の基準は合わせる。同じすき間で結果が違えば拒否する。
    $first = New-Run 'joined' @(@(0, 100, 0), @(1, 100, 0), @(1.002, 0, 0))
    $second = New-Run 'joined' @(@(0, 100, 0), @(1.002, 0, 0), @(1, 100, 0), @(1.001, 0, 0)) 'E05' 'E05'
    Invoke-Cli @('depth-zero-range', "$work/joined-output", $first, $second) 0
    $row = Read-Row "$work/joined-output" 'H2 D32'
    Assert-Equal "$($row.points) $($row.firstZeroGapM) $($row.coarse)" '3 1.001 False' 'joined thresholds'
    $first = New-Run 'conflict' @(@(0, 100, 0), @(1, 100, 0), @(1.002, 0, 0))
    $second = New-Run 'conflict' @(@(0, 100, 0), @(1, 100, 0), @(1.002, 1, 0)) 'E05' 'E05'
    Invoke-Cli @('depth-zero-range', "$work/rejected", $first, $second) 2 'Conflicting results'

    # 誤った入力
    Invoke-Cli @('depth-zero-range', "$work/rejected", $scan, $scan) 2 'Duplicate scan file'
    Invoke-Cli @('depth-zero-range', "$work/rejected", $scan, $single) 2 'Repeated criterion'
    Invoke-Cli @('depth-zero-range', $output, $scan) 2 'new or empty folder'
    Invoke-Cli @('depth-zero-range', (Join-Path (Split-Path $scan) 'inside'), $scan) 2 'inside a measurement'
    $edited = Copy-Edited $scan 'edited-count' 'scan.csv' { param($lines) $lines -replace '^(d32,False,50000,0.8,0.8,100),40,60,0,60,0,0.4,', '$1,100,0,0,0,0,1,' }
    Invoke-Cli @('depth-zero-range', "$work/rejected", $edited) 2 'Inconsistent search bounds'
    $edited = Copy-Edited $scan 'edited-total' 'scan.csv' { param($lines) $lines -replace '^(d32,False,50000,0.8,0.8,100),40,', '$1,41,' }
    Invoke-Cli @('depth-zero-range', "$work/rejected", $edited) 2
    $edited = Copy-Edited $scan 'missing-row' 'scan.csv' { param($lines) $lines | Where-Object { !$_.StartsWith('d32,False,50000,0.7,') } }
    Invoke-Cli @('depth-zero-range', "$work/rejected", $edited) 2
    $edited = Copy-Edited $scan 'wrong-encoding' 'frames.jsonl' { param($lines) $lines -replace '"depthMode":-2', '"depthMode":0' }
    Invoke-Cli @('depth-zero-range', "$work/rejected", $edited) 2
    $edited = Copy-Edited $scan 'incomplete' 'completed.txt' { param($lines) 'running' }
    Invoke-Cli @('depth-zero-range', "$work/rejected", $edited) 2 'Incomplete run'
    Invoke-Cli @('depth-chart-overlay', "$work/rejected", (Join-Path (Split-Path $scan) 'formats.csv')) 2 'Expected scan.csv'
    if (Test-Path -LiteralPath "$work/rejected") { throw 'A rejected input left an output folder' }

    if ($PhaseScan) {
        Invoke-Cli @('depth-zero-range', "$work/phase-output", (Resolve-Path $PhaseScan).Path) 0
        $edited = Copy-Edited $PhaseScan 'edited-phase' 'phase-points.csv' { param($lines) $c = $lines[-1].Split(','); $c[14] = [string]([int]$c[14] + 1); $lines[-1] = $c -join ','; $lines }
        Invoke-Cli @('depth-zero-range', "$work/rejected-phase", $edited) 2
    }
    if ($DistanceScan) {
        $edited = Copy-Edited $DistanceScan 'edited-reach' 'distance.csv' { param($lines) $c = $lines[-1].Split(','); $c[12] = '1'; $lines[-1] = $c -join ','; $lines }
        Invoke-Cli @('depth-chart-overlay', "$work/rejected-reach", $edited) 2
        Assert-Equal (Test-Path -LiteralPath "$work/rejected-reach") 'False' 'rejected reach output'
        if ($MotionScan) {
            # 先に読む移動が正しく、後の到達距離が誤り。途中の出力を残さず、同じ出力先でやり直せる。
            $motion = (Resolve-Path $MotionScan).Path
            $output = Join-Path $work 'retried'
            Invoke-Cli @('depth-chart-overlay', $output, $motion, $edited) 2
            Assert-Equal (Test-Path -LiteralPath $output) 'False' 'late rejected output'
            [IO.Directory]::CreateDirectory($output) | Out-Null
            Invoke-Cli @('depth-chart-overlay', $output, $motion, $edited) 2
            Assert-Equal "$(Test-Path -LiteralPath $output) $(@(Get-ChildItem -LiteralPath $output).Count)" 'True 0' 'existing empty output'
            Invoke-Cli @('depth-chart-overlay', $output, $motion, (Resolve-Path $DistanceScan).Path) 0
            Assert-Equal (Test-Path -LiteralPath (Join-Path $output 'index.html')) 'True' 'retried output'
        }
    }
    if ($MotionScan) {
        $edited = Copy-Edited $MotionScan 'edited-motion' 'motion-summary.csv' { param($lines) $c = $lines[1].Split(','); $c[27] = '0.5'; $lines[1] = $c -join ','; $lines }
        Invoke-Cli @('depth-chart-overlay', "$work/rejected-motion", $edited) 2
        Assert-Equal (Test-Path -LiteralPath "$work/rejected-motion") 'False' 'rejected motion output'
    }
    if ($RotationScan) {
        # 回転の深度変化は計算していない。0 と書かず、空欄と専用の状態にする。
        Invoke-Cli @('depth-chart-overlay', "$work/rotation-output", (Resolve-Path $RotationScan).Path) 0
        $rows = @(Import-Csv -LiteralPath "$work/rotation-output/flicker.csv" -Encoding UTF8 | Where-Object { $_.phase -eq 'rotate' -and $_.state -ne 'ClearCodeLimit' })
        Assert-Equal ($rows.Count -gt 0) 'True' 'rotation rows'
        Assert-Equal @($rows | Where-Object { $_.travelOverStep -ne '' -or $_.state -ne 'TravelNotComputed' }).Count 0 'rotation travel'
    }
    Write-Output "Passed $script:checks checks: $work"
}
finally { Pop-Location }
