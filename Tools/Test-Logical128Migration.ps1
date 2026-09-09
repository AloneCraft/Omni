param()

# 既存アセットは変更せず、Q173/Q382から128-bit固定形式への移行可否を検査します。
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Numerics
$projectDirectory = Split-Path -Parent $PSScriptRoot
$assetPaths = @(& git -C $projectDirectory ls-files Assets '*.unity' '*.prefab' '*.asset') |
    Where-Object { $_ -match '\.(unity|prefab|asset)$' }
$minimum = -[System.Numerics.BigInteger]::Pow(2, 127)
$maximum = [System.Numerics.BigInteger]::Pow(2, 127) - 1
$pattern = '(?m)^\s*(?<field>m_(?:Position[XYZ]|Rotation[XYZW]|Scale[XYZ]|Limbs)):\s*(?<hex>[0-9a-fA-F]{96})\s*$'
$checkedCount = 0
$overflowCount = 0
$underflowCount = 0
foreach ($assetPath in $assetPaths) {
    $assetText = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $projectDirectory $assetPath)
    foreach ($match in [regex]::Matches($assetText, $pattern)) {
        $hex = $match.Groups['hex'].Value
        $bytes = [byte[]]::new(48)
        for ($index = 0; $index -lt 48; $index++) {
            $bytes[$index] = [Convert]::ToByte($hex.Substring($index * 2, 2), 16)
        }
        $raw = [System.Numerics.BigInteger]::new($bytes)
        $rotation = $match.Groups['field'].Value.StartsWith('m_Rotation')
        $shift = if ($rotation) { 256 } else { 141 }
        $divisor = [System.Numerics.BigInteger]::Pow(2, $shift)
        $remainder = [System.Numerics.BigInteger]::Zero
        $rounded = [System.Numerics.BigInteger]::DivRem(
            [System.Numerics.BigInteger]::Abs($raw), $divisor, [ref]$remainder)
        $twice = $remainder * 2
        if ($twice -gt $divisor -or ($twice -eq $divisor -and -not $rounded.IsEven)) {
            $rounded += 1
        }
        if ($raw.Sign -lt 0) { $rounded = -$rounded }
        $checkedCount++
        if ($rounded -lt $minimum -or $rounded -gt $maximum) {
            $overflowCount++
            $line = 1 + [regex]::Matches($assetText.Substring(0, $match.Index), '\n').Count
            $oldFraction = if ($rotation) { 382 } else { 173 }
            $approximate = [double]$raw / [Math]::Pow(2, $oldFraction)
            '{0}:{1}: {2} = {3:E8} (overflow)' -f $assetPath, $line, $match.Groups['field'].Value, $approximate
        }
        elseif (-not $raw.IsZero -and $rounded.IsZero) { $underflowCount++ }
    }
}
'Checked={0}, Overflow={1}, RoundedToZero={2}' -f $checkedCount, $overflowCount, $underflowCount
if ($overflowCount -gt 0) { exit 1 }
