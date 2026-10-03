// CosmicScale の不透明な球（CosmicPlanetLit、CosmicGasGiant、CosmicStarSurface）の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → CosmicDepthInvariance.hlsl → CosmicCommon.hlsl → 自分の表面の関数 → このファイルの順に読み、
// 表面の色を返す float3 CosmicSurfaceColor(CosmicSurface s) を、このファイルより前に定義します（ForwardLit のときだけ使います）。
// パスは COSMIC_PASS_FORWARD / COSMIC_PASS_DEPTH_ONLY / COSMIC_PASS_DEPTH_NORMALS のどれかを define して読みます。
// 深度を書く3つのパスは CosmicDepthInvariance の precise 関数でクリップ座標と SV_Depth を一致させます（Depth Priming の穴を防ぐ）。
// 頂点関数は1引数、Attributes/Varyings は最初から UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます（BRG の sidecar 生成の条件）。
#ifndef COSMIC_OPAQUE_PASS_INCLUDED
#define COSMIC_OPAQUE_PASS_INCLUDED

struct CosmicAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 uv         : TEXCOORD0;
};

struct CosmicVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float2 uv         : TEXCOORD1;
    float3 normalWS   : TEXCOORD2;
};

CosmicVaryings CosmicOpaqueVertex(CosmicAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    CosmicVaryings output = (CosmicVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 positionOS = input.positionOS.xyz;
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = CosmicInvariantLogicalClip(positionOS);
#if defined(COSMIC_PASS_DEPTH_NORMALS)
        RadialMapSample mapSample = OmniRadialObjectSample(positionOS);
        output.normalWS = OmniRadialObjectToMappedNormal(positionOS, input.normalOS, mapSample);
#else
        output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
#endif
    }
    else
    {
        output.positionCS = CosmicInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(input.normalOS);
    }
    output.positionOS = CosmicInvariantDepthPosition(positionOS);
    output.uv = input.uv;
    return output;
}

#if defined(COSMIC_PASS_FORWARD)
float3 CosmicSurfaceColor(CosmicSurface s);
#endif

void CosmicOpaqueFragment(CosmicVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
#if defined(COSMIC_PASS_FORWARD)
    float3 objectPosition = input.positionOS.xyz / input.positionOS.w;
    CosmicSurface s;
    s.unitPosition = objectPosition * 2.0;
    // 画素ごとに物理面の点から法線と視線を求め直します（巨大な球でも頂点補間の歪みを受けません）。
    s.normalWS = OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalNormal(normalize(objectPosition)) : normalize(input.normalWS);
    s.viewWS = OmniRadialUsesLogicalTransform() ? OmniRadialReconstructLogicalViewDirection(input.positionOS) : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(objectPosition));
    s.uv = input.uv;
    float3 dx = ddx(s.unitPosition), dy = ddy(s.unitPosition);
    s.footprint = max(sqrt(max(dot(dx, dx), dot(dy, dy))), 1e-7);
    outputColor = half4(CosmicSurfaceColor(s), 1);
#elif defined(COSMIC_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    outputDepth = CosmicInvariantFragmentDepth(input.positionOS, input.positionCS.z);
}

#endif
