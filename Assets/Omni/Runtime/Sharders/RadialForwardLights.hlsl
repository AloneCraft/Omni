// Forward（Forward+ ではない）で、追加ライトを物体ごとの一覧に頼らず全ての可視ライトで評価します。
//
// 理由: URP Forward の追加ライトは、Unity が Renderer の Bounds とライトの範囲の重なりで決めた物体ごとの一覧
// （unity_LightData.y の個数と unity_LightIndices／_AdditionalLightsIndices の添字）で渡ります。Radial では描画位置が
// 写像されるため、この一覧が物理位置のライトと合わず空になり、追加ライトが当たりません（Forward+ はクラスタなので無事）。
// 範囲外のライトは、URP の距離・角度の減衰がピクセルごとに 0 にします。評価は物理位置（positionWS）で行います。
//
// 使い方: Core.hlsl の後、Lighting.hlsl の前に include します（URP の関数が使う前に置き換えるため）。
// 手書きの Radial シェーダーは直接、変換した URP シェーダーはパス HLSL の変換が Lighting.hlsl の前へ注入します。
//
// 代償: 物体ごとの上限（URP 資産の Per Object Limit、既定 4）が外れ、ピクセルごとに全可視ライトを回します。
// ライトが多いシーンは Forward+ を推奨します。クラスタ版（USE_CLUSTER_LIGHT_LOOP）では何もしません。
#ifndef OMNI_RADIAL_FORWARD_LIGHTS_INCLUDED
#define OMNI_RADIAL_FORWARD_LIGHTS_INCLUDED

// _AdditionalLightsCount と USE_CLUSTER_LIGHT_LOOP の宣言が要るので、Core.hlsl を先に取り込みます（二重 include は無害）。
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

#if !USE_CLUSTER_LIGHT_LOOP && (defined(_ADDITIONAL_LIGHTS) || defined(_ADDITIONAL_LIGHTS_VERTEX))

#if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
// 添字は恒等（i 番目はグローバルの i 番目）。URP は _AdditionalLightsIndices[unity_LightData.x + i] を読むので、
// オフセットを 0、配列を恒等にして、個数を全可視ライトにします。
static const int OmniIdentityLightIndices[MAX_VISIBLE_LIGHTS_SSBO] =
{
    0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
    16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31,
    32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47,
    48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63,
    64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79,
    80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95,
    96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111,
    112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126, 127,
    128, 129, 130, 131, 132, 133, 134, 135, 136, 137, 138, 139, 140, 141, 142, 143,
    144, 145, 146, 147, 148, 149, 150, 151, 152, 153, 154, 155, 156, 157, 158, 159,
    160, 161, 162, 163, 164, 165, 166, 167, 168, 169, 170, 171, 172, 173, 174, 175,
    176, 177, 178, 179, 180, 181, 182, 183, 184, 185, 186, 187, 188, 189, 190, 191,
    192, 193, 194, 195, 196, 197, 198, 199, 200, 201, 202, 203, 204, 205, 206, 207,
    208, 209, 210, 211, 212, 213, 214, 215, 216, 217, 218, 219, 220, 221, 222, 223,
    224, 225, 226, 227, 228, 229, 230, 231, 232, 233, 234, 235, 236, 237, 238, 239,
    240, 241, 242, 243, 244, 245, 246, 247, 248, 249, 250, 251, 252, 253, 254, 255
};
#define _AdditionalLightsIndices OmniIdentityLightIndices
#define unity_LightData float4(0.0, _AdditionalLightsCount.x, unity_LightData.z, unity_LightData.w)
#else
// UBO 経路（8 ライトまでの 16bit 添字を float4 に詰める）。恒等の 0..7 にします。
// 添字の語は非正規化数（denormal）の bit 列なので、定数のまま float にすると FXC の畳み込みで 0 に潰れます。
// 実行時にしか決まらない 0 を OR して、畳み込みを避けます。
uint4 OmniIdentityPackedLightIndices()
{
    uint runtimeZero = (float)_AdditionalLightsCount.x < -1.0e30 ? 1u : 0u;
    return uint4(0x00010000u | runtimeZero, 0x00030002u | runtimeZero, 0x00050004u | runtimeZero, 0x00070006u | runtimeZero);
}
#define unity_PackedLightIndices OmniIdentityPackedLightIndices()
#define unity_LightData float4(unity_LightData.x, min(_AdditionalLightsCount.x, 8.0), unity_LightData.z, unity_LightData.w)
#endif

#endif

#endif
