// 夜の通りの線光源の深度の門（DevelopmentDocs/Plans/AsteriaNightStreet.md「線光源の深度の門」。C# は Runtime/Street/AsteriaStreetDepthGate.cs）。
// AsteriaStructure の ForwardLit は SV_Depth を書く（Radial の写像の後に物理の深度を画素ごとに求め直す）ので early-Z が効かず、
// Depth Priming の後でも、手前の面に隠れる fragment が線光源のループを含む Shader 全体を実行してから ZTest Equal で捨てられる。
// 門は、深度の前段（DepthOnly）の後に写した深度の画像（_AsteriaStreetGateDepth。activeDepthTexture を R32 の浮動小数へ LOAD で正確に写したもの）と、
// fragment が求め直した深度（SV_Depth と同じ precise の式）を比べ、画像の深度より厳密に奥の fragment では線光源のループを飛ばす。
// 結果の画素が変わらない理由: 深度の値は描画が進むほど手前へしか動かない（ZTest は LEqual / Equal。前段の後に奥へ書き戻す描画は無い）。
// 写した時点の深度より厳密に奥の fragment は、その後の深度の試験（Equal でも LEqual でも）に必ず落ちて捨てられる。見える fragment は前段と同じ式の
// ビット単位で同じ深度なので「厳密に奥」に入らない（等しい値は飛ばさない）。光を足す計算を飛ばすだけで、深度・Stencil・discard は変えない
// （discard にしないのは、同じ 2×2 の画素の微分〔ddx(uv) の mip・模様の足跡〕を変えないため）。
// 浮動小数の深度（D32）でないと、写した値が量子化されて等しさが崩れるので、C# がその場合は門を使わない（Fail Closed = 全部を計算する今までの結果）。
#ifndef ASTERIA_STREET_DEPTH_GATE_INCLUDED
#define ASTERIA_STREET_DEPTH_GATE_INCLUDED

// 門の動作（_AsteriaStreetGate.x）: 0 = 使わない（この画素の深度の画像が無い・Fail Closed）、1 = 隠れる fragment の線光源を飛ばす（既定）、
// 2 = 逆（見える fragment の線光源を飛ばし、隠れる fragment だけ計算する。隠れる面の費用を切り分ける計測専用で、見た目は壊れる）
static const float AsteriaStreetGateOff = 0.0;
static const float AsteriaStreetGateOn = 1.0;
static const float AsteriaStreetGateInverse = 2.0;

// fragment の深度 fragmentDepth が、写した深度 gateDepth より厳密に奥か。reversedZ = 反転 Z（手前ほど大きい。D3D・Metal・Vulkan・WebGPU）。
// 等しい値は奥ではない（見える fragment を飛ばさない）。NaN との比較は false（飛ばさない）。
bool AsteriaDepthGateHidden(float fragmentDepth, float gateDepth, bool reversedZ)
{
    return reversedZ ? (fragmentDepth < gateDepth) : (fragmentDepth > gateDepth);
}

// 門の動作 mode で、この fragment の線光源を飛ばすか（純粋な判定。AsteriaStreetDepthGateTests が GPU で C# の参照と比べる）。
bool AsteriaDepthGateSkipsLineLights(float mode, float fragmentDepth, float gateDepth, bool reversedZ)
{
    if (mode < 0.5)
    {
        return false;
    }
    bool hidden = AsteriaDepthGateHidden(fragmentDepth, gateDepth, reversedZ);
    return mode < 1.5 ? hidden : !hidden;
}

#ifndef ASTERIA_STREET_DEPTH_GATE_NO_TEXTURE
// 深度の前段の後の深度（R32 の浮動小数。カメラの深度と同じ大きさ・向き）。門を使わないカメラでは読まない。
TEXTURE2D_FLOAT(_AsteriaStreetGateDepth);
// x = 門の動作（上の定数）。C# の門のパスが、写した後にこのカメラの命令の中で立て、不透明の描画の後で 0 に戻す。
float4 _AsteriaStreetGate;

// 画素 positionCS（SV_Position。画素の中心）の写した深度。
float AsteriaStreetGateDepthAt(float4 positionCS)
{
    return LOAD_TEXTURE2D(_AsteriaStreetGateDepth, int2(positionCS.xy)).r;
}

bool AsteriaStreetGateReversedZ()
{
#if UNITY_REVERSED_Z
    return true;
#else
    return false;
#endif
}

// この fragment の線光源を飛ばすか。fragmentDepth は SV_Depth と同じ式（OmniRadialResolveFragmentDepth）で求めた値。
bool AsteriaStreetGateSkipsLineLights(float4 positionCS, float fragmentDepth)
{
    if (_AsteriaStreetGate.x < 0.5)
    {
        return false;
    }
    return AsteriaDepthGateSkipsLineLights(_AsteriaStreetGate.x, fragmentDepth, AsteriaStreetGateDepthAt(positionCS), AsteriaStreetGateReversedZ());
}

// 診断（street:debug:9 の b）: 0 = 門を使っていない、1 = 門を使っていて隠れていない、2 = 門を使っていて隠れている（見える画素に 2 が出たら、写した深度の向き・位置がずれている）。
float AsteriaStreetGateDiagnostic(float4 positionCS, float fragmentDepth)
{
    if (_AsteriaStreetGate.x < 0.5)
    {
        return 0.0;
    }
    return AsteriaDepthGateHidden(fragmentDepth, AsteriaStreetGateDepthAt(positionCS), AsteriaStreetGateReversedZ()) ? 2.0 : 1.0;
}
#endif

#endif
