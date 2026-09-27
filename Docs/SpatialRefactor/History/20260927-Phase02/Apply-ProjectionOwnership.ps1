[CmdletBinding()]
param([switch]$DryRun)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Phase02 専用。実適用は GPU 基準成功後、親担当が外部編集 batch 内で行う。
# -DryRun は work 配下に候補 2 ファイルを保存し、Assets は変更しない。
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
if ($projectRoot -ne 'D:\Unity\6.6\Omni') {
    throw "Unexpected checkout: $projectRoot"
}
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$projectionPath = Join-Path $projectRoot 'Assets\Omni\Runtime\RadialProjectionContract.cs'
$globalPath = Join-Path $projectRoot 'Assets\Omni\Runtime\Render\RadialGlobalRenderSystem.cs'
$projectionBaseline = '631EDC73238759BE1666C8F74F2B709F317A7A60BF8CFFE3A2FE79F2DA2B3F3F'
$globalBaseline = 'A62C57D5E0F90853FE3ABD49A462CDD3D2B0E3851572FFEB97E43C7236EB779C'

function Get-BytesHash([byte[]]$Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Read-Baseline([string]$Path, [string]$ExpectedHash) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    $hash = Get-BytesHash $bytes
    if ($hash -ne $ExpectedHash) {
        throw "Baseline mismatch: $Path`nExpected: $ExpectedHash`nActual: $hash"
    }
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $offset = if ($hasBom) { 3 } else { 0 }
    $body = $utf8.GetString($bytes, $offset, $bytes.Length - $offset)
    return [pscustomobject]@{ Path = $Path; Hash = $hash; HasBom = $hasBom; Text = $body }
}

function Replace-Unique([string]$Text, [string]$Old, [string]$New, [string]$Label) {
    if ($Old.Length -eq 0) { throw "Empty anchor: $Label" }
    $index = $Text.IndexOf($Old, [StringComparison]::Ordinal)
    if ($index -lt 0 -or $Text.IndexOf($Old, $index + $Old.Length, [StringComparison]::Ordinal) -ge 0) {
        throw "Expected exactly one anchor: $Label"
    }
    return $Text.Substring(0, $index) + $New + $Text.Substring($index + $Old.Length)
}

function Use-SourceNewlines([string]$Fragment) {
    # 対象 span は既知 baseline で CRLF。全ファイルの改行は正規化しない。
    return [regex]::Replace($Fragment, '\r\n|\r|\n', "`r`n")
}

function Encode-Candidate($Source, [string]$Text) {
    $payload = $utf8.GetBytes($Text)
    if ($Source.HasBom) {
        $bytes = [byte[]]::new($payload.Length + 3)
        $bytes[0] = 0xEF; $bytes[1] = 0xBB; $bytes[2] = 0xBF
        [Array]::Copy($payload, 0, $bytes, 3, $payload.Length)
    }
    else { $bytes = $payload }
    return [pscustomobject]@{ Source = $Source; Bytes = $bytes; Hash = (Get-BytesHash $bytes) }
}

# 両方を検証した後に変換する。以降の失敗では production を書き込まない。
$projection = Read-Baseline $projectionPath $projectionBaseline
$global = Read-Baseline $globalPath $globalBaseline
$projectionText = $projection.Text
$globalText = $global.Text

$old = @"
    /// float32の<see cref="Matrix4x4.Perspective(float,float,float,float)"/>はnear/far比が
    /// <see cref="RadialGlobalRenderSystem.MaxSafeCullingFarNearRatio"/>を超えるとm22
    /// （<c>-(far+near)/(far-near)</c>）が厳密に-1.0fへ丸まり、Far平面の法線がゼロベクトルになって
    /// 正規化がNaN/Infinityを生みます（near=0.01/far=1,000,000の実測で確認済み。
    /// Console/Editor.logの「Culling plane 5 is non-finite」がこれです）。
"@
$new = @"
    /// float32の<see cref="Matrix4x4.Perspective(float,float,float,float)"/>はfar/near比が
    /// 極端に大きいとm22（<c>-(far+near)/(far-near)</c>）が厳密に-1.0fへ丸まり、
    /// Far平面の法線がゼロベクトルになって正規化がNaN/Infinityを生みます
    /// （near=0.01/far=1,000,000の実測で確認済み）。
    /// <see cref="MaxSafeCullingFarNearRatio"/>はこの退化を避ける保守的な上限であり、
    /// 上限を超えた直後に必ず退化するという境界ではありません。
"@
$projectionText = Replace-Unique $projectionText (Use-SourceNewlines $old) (Use-SourceNewlines $new) 'projection ratio explanation'

$old = @"
    internal static class RadialProjectionContract
    {
        /// <summary>
        /// near/farが<see cref="Matrix4x4.Perspective(float,float,float,float)"/>へfloat32のまま
        /// 渡しても退化しない比に収まっているかを返します。
        /// </summary>
        internal static bool IsWellConditioned(float near, float far)
        {
            return RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe(near, far);
        }
"@
$new = @"
    internal static class RadialProjectionContract
    {
        /// <summary>
        /// float32の透視投影でfar/near比の退化を避けるための保守的な上限です（2^20）。
        /// </summary>
        internal const float MaxSafeCullingFarNearRatio = 1_048_576f;

        /// <summary>
        /// 正の有限なnear/farが順序を満たし、far/near比が保守的な上限内かを返します。
        /// </summary>
        internal static bool IsWellConditioned(float near, float far)
        {
            if (!IsPositiveFinite(near) || !IsPositiveFinite(far) || far <= near)
            {
                return false;
            }

            float ratio = far / near;
            return IsPositiveFinite(ratio) && ratio <= MaxSafeCullingFarNearRatio;
        }
"@
$projectionText = Replace-Unique $projectionText (Use-SourceNewlines $old) (Use-SourceNewlines $new) 'projection constant and predicate'

$old = @"
        /// near/far比が退化する場合、nearを正本として維持しfarだけを縮めます。
        /// nearそのものが不正、またはfarがnear以下の場合はfalseを返します（呼び出し側は
        /// 上書きを諦めて既存の投影を保持してください）。
"@
$new = @"
        /// far/near比が保守的な上限を超える場合、nearを正本として維持しfarだけを縮めます。
        /// near/farが正の有限値でない、farがnear以下、または縮小後のfarが不正な場合は、
        /// farを変更せずfalseを返します（呼び出し側は既存の投影を保持してください）。
"@
$projectionText = Replace-Unique $projectionText (Use-SourceNewlines $old) (Use-SourceNewlines $new) 'TryCondition failure comment'
$projectionText = Replace-Unique $projectionText 'float clampedFar = near * RadialGlobalRenderSystem.MaxSafeCullingFarNearRatio;' 'float clampedFar = near * MaxSafeCullingFarNearRatio;' 'TryCondition constant owner'

$old = @"
        // internal: RadialProjectionContract が投影クリップ側の退化防止で同じ値を再利用します
        // （二重定義を避けるため、こちらを唯一の正本にします）。
        internal const float MaxSafeCullingFarNearRatio=1_048_576f; // 2^20

        /// <summary>
        /// <paramref name="cullNear"/>/<paramref name="cullFar"/>が、
        /// <see cref="Matrix4x4.Perspective(float,float,float,float)"/>へfloat32のまま渡しても
        /// 数値的に破綻しない比に収まっているかを返します。
        /// </summary>
        internal static bool IsCullingPerspectiveRatioSafe(float cullNear, float cullFar)
        {
            if (!IsPositiveFinite(cullNear) || !IsPositiveFinite(cullFar) || cullFar <= cullNear)
            {
                return false;
            }

            float ratio = cullFar / cullNear;
            return IsPositiveFinite(ratio) && ratio <= MaxSafeCullingFarNearRatio;
        }

        private static bool IsPositiveFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;
        }
"@
$new = @"
        // 既存の内部利用者向けの互換名です。数値契約の正本はRadialProjectionContractです。
        internal const float MaxSafeCullingFarNearRatio =
            RadialProjectionContract.MaxSafeCullingFarNearRatio;

        /// <summary>
        /// 正の有限なnear/farが順序を満たし、far/near比が保守的な上限内かを返す互換窓口です。
        /// </summary>
        internal static bool IsCullingPerspectiveRatioSafe(float cullNear, float cullFar)
        {
            return RadialProjectionContract.IsWellConditioned(cullNear, cullFar);
        }
"@
$globalText = Replace-Unique $globalText (Use-SourceNewlines $old) (Use-SourceNewlines $new) 'global compatibility entry points and helper removal'

if ($projectionText.Contains('RadialGlobalRenderSystem.MaxSafeCullingFarNearRatio') -or
    $projectionText.Contains('RadialGlobalRenderSystem.IsCullingPerspectiveRatioSafe') -or
    $globalText.Contains('IsPositiveFinite(')) {
    throw 'Ownership migration left a forbidden old dependency or helper call.'
}

# 2 候補の全 byte を先に準備する。無関係な文字と改行、および BOM 有無は保存する。
$candidates = @(
    (Encode-Candidate $projection $projectionText),
    (Encode-Candidate $global $globalText)
)
foreach ($candidate in $candidates) {
    if ($candidate.Hash -eq $candidate.Source.Hash) { throw 'Candidate unexpectedly unchanged.' }
}

# 生成中の外部変更を検出するため、書込前に両方を再確認する。
foreach ($candidate in $candidates) {
    $currentHash = (Get-FileHash -LiteralPath $candidate.Source.Path -Algorithm SHA256).Hash
    if ($currentHash -ne $candidate.Source.Hash) {
        throw "Source changed while preparing candidates: $($candidate.Source.Path)"
    }
}

if ($DryRun) {
    $candidateDirectory = Join-Path $PSScriptRoot 'ownership-candidate'
    [void][IO.Directory]::CreateDirectory($candidateDirectory)
}
foreach ($candidate in $candidates) {
    $destination = if ($DryRun) {
        Join-Path $candidateDirectory ([IO.Path]::GetFileName($candidate.Source.Path))
    }
    else { $candidate.Source.Path }
    [IO.File]::WriteAllBytes($destination, $candidate.Bytes)
    $writtenHash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
    if ($writtenHash -ne $candidate.Hash) { throw "Post-write hash mismatch: $destination" }
    [pscustomobject]@{
        Mode = $(if ($DryRun) { 'DryRun' } else { 'Applied' })
        Path = $destination
        OriginalHash = $candidate.Source.Hash
        CandidateHash = $candidate.Hash
        Utf8Bom = $candidate.Source.HasBom
        Bytes = $candidate.Bytes.Length
    }
}