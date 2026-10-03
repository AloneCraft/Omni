// AsteriaStructure（軌道リング、軌道都市、巨大構造の遠景）の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → AsteriaDepthInvariance.hlsl → AsteriaCommon.hlsl →
// （ForwardLit だけ AsteriaPatterns.hlsl）→ このファイルの順に読みます。
// パスは ASTERIA_PASS_FORWARD / ASTERIA_PASS_DEPTH_ONLY / ASTERIA_PASS_DEPTH_NORMALS のどれかを define します。
// 深度を書く 3 つのパスは同じ precise の式で位置とクリップ座標と SV_Depth を求めます（Depth Priming の穴を防ぐ）。
// 頂点関数は 1 引数、構造体は UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます（BRG の sidecar 生成の条件）。
// UV0 は構造物の面の上の長さ（m）: x = 長さ方向（リングでは区間の中心からの弧長）、y = 幅方向（中心から）。
#ifndef ASTERIA_STRUCTURE_PASS_INCLUDED
#define ASTERIA_STRUCTURE_PASS_INCLUDED

CBUFFER_START(UnityPerMaterial)
    // x = 種類（0 トラスのリング、1 軌道都市）、y = トラスの区切りの間隔(m)、z = 幅(m)、w = 灯りの強さ
    float4 _AsteriaStructure;
    // rgb = 下地の反射率（リニア）、a = 未使用
    float4 _AsteriaStructureColor;
CBUFFER_END

struct AsteriaStructureAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 uv         : TEXCOORD0;
};

struct AsteriaStructureVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float2 uv         : TEXCOORD2;
};

AsteriaStructureVaryings AsteriaStructureVertex(AsteriaStructureAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    AsteriaStructureVaryings output = (AsteriaStructureVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 positionOS = input.positionOS.xyz;
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = AsteriaInvariantLogicalClip(positionOS);
#if defined(ASTERIA_PASS_DEPTH_NORMALS)
        RadialMapSample mapSample = OmniRadialObjectSample(positionOS);
        output.normalWS = OmniRadialObjectToMappedNormal(positionOS, input.normalOS, mapSample);
#else
        output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
#endif
    }
    else
    {
        output.positionCS = AsteriaInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(input.normalOS);
    }
    output.positionOS = AsteriaInvariantDepthPosition(positionOS);
    output.uv = input.uv;
    return output;
}

#if defined(ASTERIA_PASS_FORWARD)
// 惑星の影（円柱の影、主星の視直径 0.71° の半影の幅）。planet は惑星の中心からの位置（m）、l は主星の向き。
float AsteriaPlanetShadow(float3 planet, float3 l)
{
    float s = dot(planet, l);
    if (s >= 0.0) { return 1.0; }
    float d = length(planet - s * l);
    float penumbra = max(-s * 0.0062, 1000.0);
    return smoothstep(_AsteriaPlanetRadius - penumbra, _AsteriaPlanetRadius + penumbra, d);
}
#endif

void AsteriaStructureFragment(AsteriaStructureVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
#if defined(ASTERIA_PASS_FORWARD)
    float3 objectPosition = input.positionOS.xyz / input.positionOS.w;
    float3 planet = AsteriaPlanetPosition(objectPosition);
    float2 uv = input.uv;
    float footprint = max(length(ddx(uv)), length(ddy(uv)));
    float bay = _AsteriaStructure.y;
    float halfWidth = 0.5 * _AsteriaStructure.z;
    float3 albedo = _AsteriaStructureColor.rgb;
    float lights;
    if (_AsteriaStructure.x < 0.5)
    {
        // トラス: 6 本の弦材（明るい）の間は抜けていて暗く見え、区切りの節は太い。
        float chords = AsteriaLineCoverage(uv.y + halfWidth, _AsteriaStructure.z / 5.0, 300.0, footprint);
        float joints = AsteriaLineCoverage(uv.x, bay, 250.0, footprint);
        float frame = 1.0 - (1.0 - chords) * (1.0 - joints);
        albedo *= lerp(0.6, 1.1, frame);
        // 標識灯: 区切りの節の両端（幅 80 m の点）。遠くでは平均の明るさになる。
        float along = AsteriaLineCoverage(uv.x, bay, 80.0, footprint);
        float edge = AsteriaSingleLine(abs(uv.y) - (halfWidth - 150.0), 80.0, footprint);
        lights = along * edge * 40.0;
    }
    else
    {
        // 軌道都市: 床の区画（1 km）の格子と、窓の灯りの帯。
        float decks = AsteriaLineCoverage(uv.y, 1000.0, 120.0, footprint);
        float blocks = AsteriaLineCoverage(uv.x, 1000.0, 120.0, footprint);
        albedo *= lerp(1.0, 0.6, 1.0 - (1.0 - decks) * (1.0 - blocks));
        lights = 0.35 + 0.65 * AsteriaLineCoverage(uv.y, 400.0, 120.0, footprint);
    }
    float3 l = normalize(_AsteriaSunDirection.xyz);
    float3 n = normalize(input.normalWS);
    float shadow = AsteriaPlanetShadow(planet, l);
    float3 sun = _AsteriaSunColor.rgb * _AsteriaSunDirection.w;
    // トラスは向きのいろいろな部材の格子なので、面の向きによらず部材の側面が光を返します（両面、0.4 + 0.6 |n·l| の近似）。
    // 平面の Lambert だと、主星が輪の面の近くにあるとき（赤道のリングではいつも）真っ黒になります。軌道都市は中身の詰まった箱。
    float facing = _AsteriaStructure.x < 0.5 ? 0.4 + 0.6 * abs(dot(n, l)) : saturate(dot(n, l));
    float3 color = albedo * sun * facing * shadow + albedo * _AsteriaParams.z;
    // 灯りは惑星の影の中で目立つ（昼の明るさに埋もれる分は弱める）。
    color += float3(1.0, 0.8, 0.55) * _AsteriaStructure.w * lights * lerp(1.0, 0.15, shadow);
    outputColor = half4(color * _AsteriaSunColor.a, 1);
#elif defined(ASTERIA_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    outputDepth = AsteriaInvariantFragmentDepth(input.positionOS, input.positionCS.z);
}

#endif
