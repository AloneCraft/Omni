param(
    [string]$UnityEditorPath = 'C:/Program Files/Unity/Hub/Editor/6000.5.10f1/Editor'
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskOutput = Join-Path $taskRoot 'Library/FixedMathCheck'
[IO.Directory]::CreateDirectory($taskOutput) | Out-Null
$sources = @('Precision', 'IntRaw', 'WideInt', 'Scalar', 'BitUtility', 'Decimal', 'FixedUnsigned', 'Math', 'MathConstants')
$items = foreach ($name in $sources) {
    '<Compile Include="' + (Join-Path $taskRoot "Assets/Omni/Runtime/Logical/$name.cs") + '" />'
}
$items += '<Compile Include="' + (Join-Path $PSScriptRoot 'Program.cs') + '" />'
$items += '<Compile Include="' + (Join-Path $taskRoot 'Assets/Omni/Editor/Logical/ScalarExpression.cs') + '" />'
$items += '<Reference Include="UnityEngine.CoreModule"><HintPath>' + (Join-Path $UnityEditorPath 'Data/Managed/UnityEngine/UnityEngine.CoreModule.dll') + '</HintPath></Reference>'
$project = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>' + ($items -join "`n") + '</ItemGroup></Project>'
$projectPath = Join-Path $taskOutput 'FixedMathCheck.csproj'
# Build the fixed production sources; only the cache project is generated.
[IO.File]::WriteAllText($projectPath, $project, [Text.UTF8Encoding]::new($false))
dotnet run --project $projectPath -c Release --verbosity quiet
if ($LASTEXITCODE -ne 0) { throw 'Fixed 128-bit arithmetic reference checks failed.' }
