param()
$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object Text.UTF8Encoding($false)

function Invoke-DotNetProcess([string]$arguments) {
    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = 'dotnet'
    $startInfo.WorkingDirectory = $PSScriptRoot
    $startInfo.Arguments = $arguments
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.StandardOutputEncoding = $utf8NoBom
    $startInfo.StandardErrorEncoding = $utf8NoBom
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo
    [void]$process.Start()
    $outputTask = $process.StandardOutput.ReadToEndAsync()
    $errorTask = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    $result = [pscustomobject]@{
        ExitCode = $process.ExitCode
        StandardOutput = $outputTask.Result
        StandardError = $errorTask.Result
    }
    $process.Dispose()
    return $result
}

$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskGenerated = Join-Path $taskRoot 'Temp/LogicalMathCheck'
[IO.Directory]::CreateDirectory($taskGenerated) | Out-Null
$emitterBuild = Invoke-DotNetProcess 'build EmitConstants.csproj -c Release --verbosity quiet'
if($emitterBuild.ExitCode -ne 0) {
    throw "Constant emitter build failed`n$($emitterBuild.StandardOutput)`n$($emitterBuild.StandardError)"
}
$taskLines = [Collections.Generic.List[string]]::new()
$configurations = @(
    [pscustomobject]@{ Bits = 64; FractionalBits = 32 }
    [pscustomobject]@{ Bits = 128; FractionalBits = 64 }
    [pscustomobject]@{ Bits = 192; FractionalBits = 96 }
    [pscustomobject]@{ Bits = 256; FractionalBits = 128 }
    [pscustomobject]@{ Bits = 320; FractionalBits = 160 }
    [pscustomobject]@{ Bits = 384; FractionalBits = 173 }
    [pscustomobject]@{ Bits = 448; FractionalBits = 224 }
    [pscustomobject]@{ Bits = 512; FractionalBits = 256 }
    [pscustomobject]@{ Bits = 512; FractionalBits = 508 }
    [pscustomobject]@{ Bits = 512; FractionalBits = 509 }
)
foreach ($config in $configurations) {
    $bits = $config.Bits
    $fraction = $config.FractionalBits
    # Write generated cache sources only; do not modify the precision files under Assets.
    [IO.File]::WriteAllText((Join-Path $taskGenerated 'Precision.cs'), ('namespace Omni.Core {{ public static class LogicalPrecision {{ public const int TotalBits={0}, FractionalBits={1}, IntegerBits=TotalBits-1-FractionalBits, LimbCount=TotalBits/64, WideBits=TotalBits*2, WideLimbCount=LimbCount*2; }} }}' -f $bits, $fraction), $utf8NoBom)
    $code = [Text.StringBuilder]::new('using System; namespace Omni.Core {')
    $entries = @(
        [pscustomobject]@{ Name = 'LogicalIntRaw'; Count = [int]($bits / 64) }
        [pscustomobject]@{ Name = 'LogicalWideInt'; Count = [int]($bits / 32) }
    )
    foreach ($entry in $entries) {
        $name = $entry.Name
        $count = $entry.Count
        [void]$code.Append("public readonly partial struct $name {")
        for($i = 0; $i -lt $count; $i++) { [void]$code.Append("public readonly ulong Limb$i;") }
        [void]$code.Append("public $name(ReadOnlySpan<ulong> values) {")
        for($i = 0; $i -lt $count; $i++) { [void]$code.Append("Limb$i=values.Length>$i ? values[$i] : 0UL;") }
        [void]$code.Append('} public ulong GetLimb(int i) { switch(i) {')
        for($i = 0; $i -lt $count; $i++) { [void]$code.Append("case ${i}: return Limb$i;") }
        [void]$code.Append('default: return 0UL; } } public void CopyTo(Span<ulong> values) {')
        for($i = 0; $i -lt $count; $i++) { [void]$code.Append("values[$i]=Limb$i;") }
        [void]$code.Append("} public bool Equals($name other) { return ")
        [void]$code.Append(((0..($count - 1) | ForEach-Object { "Limb$_==other.Limb$_" }) -join ' && '))
        [void]$code.Append(';} public override int GetHashCode() => Limb0.GetHashCode(); }')
    }
    [void]$code.Append('}')
    [IO.File]::WriteAllText((Join-Path $taskGenerated 'Limbs.cs'), $code.ToString(), $utf8NoBom)
    $constantGeneration = Invoke-DotNetProcess "bin/EmitConstants/Release/net10.0/EmitConstants.dll $bits $fraction"
    if($constantGeneration.ExitCode -ne 0) {
        throw "Constant generation failed`n$($constantGeneration.StandardError)"
    }
    [IO.File]::WriteAllText(
        (Join-Path $taskGenerated 'Constants.cs'),
        $constantGeneration.StandardOutput,
        $utf8NoBom)
    # Capture native stderr as text and use the process exit code as the result.
    $run = Invoke-DotNetProcess 'run --project LogicalMathCheck.csproj -c Release --verbosity quiet'
    $output = @($run.StandardOutput, $run.StandardError) -join [Environment]::NewLine
    $output -split '\r?\n' | Where-Object { $_ -ne '' } | ForEach-Object {
        $taskLines.Add([string]$_)
        Write-Output $_
    }
    if($run.ExitCode -ne 0) { throw "Precision check failed: $bits/$fraction" }
}
[IO.Directory]::CreateDirectory((Join-Path $taskRoot 'Logs/LogicalExpressions')) | Out-Null
[IO.File]::WriteAllLines((Join-Path $taskRoot 'Logs/LogicalExpressions/precision-matrix.txt'), $taskLines)
