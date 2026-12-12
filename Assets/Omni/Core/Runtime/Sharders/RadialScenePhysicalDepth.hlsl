// Scene の深度を「標準のカメラで物理の位置を描いたときの深度」として渡すための共通の部品。
// URP 標準の書き方(SampleSceneDepth → LinearEyeDepth(raw, _ZBufferParams))のまま、物理の距離を受け取れるようにする。
//
// Radial の深度バッファには写像後の深度が入っている。物理の距離を Camera の描画上の far を基準に深度へ書き直すと、
// 天体のように far より遠い物は深度が範囲の外(逆 Z では負)になり、何も描かれていない画素(far)のほうが手前と読まれる
// (Fullscreen の Graph のモーションブラーで、宇宙の色が天体の縁に混ざった。2026-11-12)。
// そこで、手前の面を論理の Near Clip、遠くの面を論理の Far Clip(RadialCamera.farClip)にした「物理の基準」の _ZBufferParams で書く。
// 標準の前提「描く物は手前と遠くの面の間にあり、何も描かれていない画素はカメラの遠くの面にある(いちばん奥)」を守る。
// Radial は論理の Far Clip より遠い物を描かないので、何も描かれていない画素はいつもいちばん奥になる。
// 論理の Far Clip の既定は実質無制限(約 3.96e28 m)なので、霧のように距離で決まる効果を標準の far に合わせたい Scene では、
// RadialCamera.farClip を設定する。ここで作る Linear01 は論理 Far に対する割合です。
// 深度を書かない Fullscreen Graph の Linear01 ノードは、その出力を元の Unity Camera Far に対する割合へ変換します。
#ifndef OMNI_RADIAL_SCENE_PHYSICAL_DEPTH_INCLUDED
#define OMNI_RADIAL_SCENE_PHYSICAL_DEPTH_INCLUDED

// 論理の Far Clip が渡されないとき(0 以下)に使う遠くの面。論理の Far Clip の最大値(約 3.96e28 m)より遠い。
#define OMNI_RADIAL_PHYSICAL_FAR 1.0e30f

// 手前の面を logicalNear、遠くの面を logicalFar(どちらも論理の Clip、m)とした _ZBufferParams(URP と同じ形)。
// LinearEyeDepth(raw, 戻り値) = 1 / (z · raw + w) が物理の距離を返す。
float4 OmniRadialPhysicalZBufferParams(float logicalNear, float logicalFar)
{
    float nearClip = max(logicalNear, 1.0e-6f);
    float farClip = logicalFar > nearClip ? logicalFar : OMNI_RADIAL_PHYSICAL_FAR;
    float ratio = farClip / nearClip;
#if UNITY_REVERSED_Z
    float x = ratio - 1.0f;
    return float4(x, 1.0f, x / farClip, 1.0f / farClip);
#else
    float x = 1.0f - ratio;
    return float4(x, ratio, x / farClip, ratio / farClip);
#endif
}

// 物理の距離(カメラの向きに沿った深さ、m)を、params の基準の深度の値へ書く(LinearEyeDepth の逆)。
float OmniRadialEncodePhysicalRawDepth(float physicalEyeDepth, float4 params)
{
    return (rcp(max(physicalEyeDepth, 1.0e-6f)) - params.w) / params.z;
}

#endif // OMNI_RADIAL_SCENE_PHYSICAL_DEPTH_INCLUDED
