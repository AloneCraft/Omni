param(
    # 既定値は ProjectSettings/ProjectVersion.txt の m_EditorVersion から Unity Hub のインストール先を
    # 動的に解決します。旧バージョンの Editor でこのプロジェクトを開くと Library が壊れるため、
    # 解決できない・インストールが見つからない場合は既定値を古いバージョンへ静かに戻さず、
    # 明示エラーで停止します（-UnityEditorPath で明示指定すれば回避できます）。
    [string]$UnityEditorPath = $(& {
        $__taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
        $__versionFile = Join-Path $__taskRoot 'ProjectSettings/ProjectVersion.txt'
        $__versionText = Get-Content -Raw -Encoding UTF8 -LiteralPath $__versionFile
        if ($__versionText -notmatch 'm_EditorVersion:\s*(\S+)') {
            throw "infrastructure: m_EditorVersion not found in $__versionFile. Pass -UnityEditorPath explicitly."
        }
        $__version = $Matches[1]
        $__candidate = "C:/Program Files/Unity/Hub/Editor/$__version/Editor"
        if (-not (Test-Path -LiteralPath $__candidate -PathType Container)) {
            throw ("infrastructure: Unity Editor $__version (from ProjectVersion.txt) was not found at " +
                "$__candidate. Install it via Unity Hub or pass -UnityEditorPath explicitly.")
        }
        $__candidate
    })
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
