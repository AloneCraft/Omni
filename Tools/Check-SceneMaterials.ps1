<#
.SYNOPSIS
    シーン/プレハブの「マテリアルスロットが明示的に None」なオーバーライドを検出します。

.DESCRIPTION
    PrefabInstance の m_Modifications に

        propertyPath: 'm_Materials.Array.data[N]'
        value:
        objectReference: {fileID: 0}

    という形が書かれていると、そのインスタンスのマテリアルスロットは Inspector 上で
    「なし (None)」になります。これは TerminalScene で 2026-08-01 以降 5 回再発している
    データ破損の形そのものです。

    一度 None になると、Omni の適用/復元ツールはどちらも `if (mat == null) continue;` で
    素通りするため自力で復旧できません（吸収状態）。したがって git へ入る前に止めます。

    正常なシーンにこのパターンは現れません（意図的に None にしたいならプレハブ側で外す）。
    実測でも、リポジトリ全体で破損箇所以外に一致は 0 件です。

    Unity を起動せずに動くことが重要です。Unity 側のガード（OmniSceneMaterialGuard）は
    エディタで保存するときにしか働かないため、外部ツールやマージが書いた破損は
    このスクリプトだけが捕まえられます。

.PARAMETER Path
    走査対象。ファイルでもディレクトリでも可。既定はリポジトリの Assets 配下全体。
    pre-commit フックからは、ステージされたファイルのパスを列挙して渡します。

.OUTPUTS
    破損が 1 件でもあれば exit 1、無ければ exit 0。

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Check-SceneMaterials.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Check-SceneMaterials.ps1 -Path Assets/Development/ReferenceScenes/Terminal/TerminalScene.unity

.NOTES
    このファイルだけは UTF-8 BOM 付きで保存します。
    AI_SYNTAX_RULES.md の「BOM を付けて文字化けを回避しない」は、Unity や
    Get-Content が読むテキストに対する規則です（読み取り側で -Encoding UTF8 を
    明示すれば済むため）。一方 .ps1 は Windows PowerShell 5.1 自身が構文解析する
    ソースであり、BOM が無いと必ずシステム ANSI コードページとして解釈されます。
    読み取り側を指定する手段が無いので、ここだけは BOM が唯一の正しい解です。
    この環境には pwsh（PowerShell 7、既定 UTF-8）がありません。
#>
[CmdletBinding()]
param(
    [string[]]$Path
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot

if(-not $Path -or $Path.Count -eq 0){
    $Path = @(Join-Path $repoRoot 'Assets')
}

# 走査対象のファイルを集めます。ディレクトリなら再帰、ファイルならそのまま。
# 拡張子で絞るのは、YAML テキストとして読めるものだけを対象にするためです
# （.unity / .prefab 以外に PrefabInstance の m_Modifications は現れません）。
$targets = New-Object System.Collections.Generic.List[string]
foreach($p in $Path){
    if(-not (Test-Path -LiteralPath $p)){
        continue
    }
    $item = Get-Item -LiteralPath $p
    if($item.PSIsContainer){
        Get-ChildItem -LiteralPath $p -Recurse -File -Include '*.unity','*.prefab' |
            ForEach-Object { $targets.Add($_.FullName) }
    }elseif($item.Extension -in @('.unity','.prefab')){
        $targets.Add($item.FullName)
    }
}

# propertyPath 行。data[N] の N は任意のスロット番号。
# Unity は m_Materials 系の propertyPath を必ずシングルクォートで囲って書きます。
$propertyPattern = "^\s*propertyPath:\s*'m_Materials\.Array\.data\[(\d+)\]'\s*$"
# 明示的 null。value: は空のまま objectReference だけが 0 になります。
$nullPattern = '^\s*objectReference:\s*\{fileID:\s*0\}\s*$'
# 破損箇所の持ち主を人間に伝えるため、直前の target 行から fileID/guid を拾います。
$targetPattern = '^\s*-\s*target:\s*\{fileID:\s*(-?\d+),\s*guid:\s*([0-9a-f]{32})'

$findings = New-Object System.Collections.Generic.List[psobject]

foreach($file in $targets){
    # 日本語を含む可能性があるため UTF-8 を明示します（AI_SYNTAX_RULES.md の Encoding ルール）。
    $lines = (Get-Content -Raw -Encoding UTF8 -LiteralPath $file) -split "`r?`n"

    $lastTargetFileId = ''
    $lastTargetGuid = ''

    for($i = 0; $i -lt $lines.Count; $i++){
        if($lines[$i] -match $targetPattern){
            $lastTargetFileId = $Matches[1]
            $lastTargetGuid = $Matches[2]
            continue
        }

        if($lines[$i] -notmatch $propertyPattern){
            continue
        }

        $slot = $Matches[1]

        # propertyPath / value / objectReference の 3 行組です。
        # value 行が省略されることは無いので固定オフセットで見ます。
        if($i + 2 -ge $lines.Count){
            continue
        }
        if($lines[$i + 2] -notmatch $nullPattern){
            continue
        }

        $relative = $file
        if($file.StartsWith($repoRoot, [System.StringComparison]::OrdinalIgnoreCase)){
            $relative = $file.Substring($repoRoot.Length).TrimStart('\','/') -replace '\\','/'
        }

        $findings.Add([pscustomobject]@{
            File = $relative
            # objectReference 行の 1 始まり行番号。エディタでそのまま飛べる形にします。
            Line = $i + 3
            Slot = $slot
            TargetFileId = $lastTargetFileId
            TargetGuid = $lastTargetGuid
        })
    }
}

if($findings.Count -eq 0){
    Write-Host "[Check-SceneMaterials] OK: マテリアルスロットが None のオーバーライドはありません（$($targets.Count) ファイル走査）。"
    exit 0
}

Write-Host ''
Write-Host "[Check-SceneMaterials] 破損を検出しました: $($findings.Count) 件" -ForegroundColor Red
Write-Host 'PrefabInstance のマテリアルスロットが明示的に None になっています。' -ForegroundColor Red
Write-Host 'この状態は Omni の適用/復元ツールでは直せません（null は素通りするため）。' -ForegroundColor Red
Write-Host ''
foreach($f in $findings){
    Write-Host ("  {0}:{1}  m_Materials.Array.data[{2}]  (target fileID: {3}, guid: {4})" -f `
        $f.File, $f.Line, $f.Slot, $f.TargetFileId, $f.TargetGuid)
}
Write-Host ''
Write-Host '対処: Unity で該当 PrefabInstance にマテリアルを再設定するか、' -ForegroundColor Yellow
Write-Host '      Assets/Omni/SceneMaterials.manifest.json（台帳）から正しい値を引いて戻してください。' -ForegroundColor Yellow
Write-Host '      台帳がある場合は、Unity でシーンを保存するときに OmniSceneMaterialGuard が復元を提案します。' -ForegroundColor Yellow
Write-Host ''

exit 1
