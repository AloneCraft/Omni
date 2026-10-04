// CosmicScale のシェーダー共通部: global（CosmicScaleDirector が毎フレーム書く）、材質の定数（全シェーダー・全パスで同一の UnityPerMaterial）、
// 手続き生成の部品（CosmicNoise.hlsl）。keyword は使いません。
#ifndef COSMIC_COMMON_INCLUDED
#define COSMIC_COMMON_INCLUDED

#define COSMIC_MAX_BODIES 64

#include "Assets/Omni/Demo/CosmicScale/Shaders/Common/CosmicNoise.hlsl"

// x = 表示の重み（0 で消す）、y = 発光の倍率（比較の演出）。添字は材質の _CosmicBody.x（梯子の段の番号）。
float4 _CosmicState[COSMIC_MAX_BODIES];
// x = 経過秒（周期で畳んだ値）、y = 分。
float4 _CosmicTime;
// xyz = 惑星を照らす演出用の主光源の向き（天体から光源へ、Logical の世界軸）、w = 強さ。
float4 _CosmicKeyLight;
// x = 星空の明るさ、y = 遠方の銀河の場、z = 入れ子（宇宙地図）の重み。
float4 _CosmicSky;
// Radial の歪みの中心にない目（俯瞰のワイプ、Scene View などの観察者・比較の目）で描いているか。製品のカメラの情報
// _OmniRadialCamera_State（x = Radial が有効、z = 1 主の視点・0 観察者・−1 比較）で判定します。観察者の目は Radial で圧縮した世界を
// 外から見るので、物体空間の視線の復元が近似になります。そこでは視線に強く依存する表現（ブラックホールの空の置き換え、銀河の星）を省き、
// 歩数も減らします（主画面の約 8% の画素なのに、ワイプが毎フレーム 4〜8 ms かかっていた）。RadialInject を含まない描画（全画面の効果）は主の視点です。
bool CosmicIsObserverPass()
{
#if defined(OMNI_RADIAL_INJECT_INCLUDED)
    float4 state = OmniRadialCameraStateValue();
    return state.x > 0.5 && state.z <= 0.5;
#else
    return false;
#endif
}

// 全シェーダー・全パスで同じ配置（BRG は UnityPerMaterial の大きさが違う描画を拒否します）。
CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    float4 _BaseColor;
    // x = 段の番号（global 配列の添字）、y = 種類・形の番号、z = シード、w = 予備。
    float4 _CosmicBody;
    float4 _CosmicP0;
    float4 _CosmicP1;
    float4 _CosmicP2;
    float4 _CosmicP3;
CBUFFER_END

uint CosmicBodyIndex(){return min((uint)(_CosmicBody.x+0.5),(uint)(COSMIC_MAX_BODIES-1));}
float CosmicFade(){return _CosmicState[CosmicBodyIndex()].x;}
float CosmicEmission(){return _CosmicState[CosmicBodyIndex()].y;}
float CosmicSeconds(){return _CosmicTime.x;}

// 不透明な球の表面の点の情報（CosmicOpaquePass が作り、各シェーダーの CosmicSurfaceColor が受け取る）。
// unitPosition は単位半径の球の上の点（物体空間）、footprint は画素の大きさ（同じ単位、半径 = 1）。
struct CosmicSurface
{
    float3 unitPosition;
    float3 normalWS;
    float3 viewWS;
    float2 uv;
    float footprint;
};

#endif
