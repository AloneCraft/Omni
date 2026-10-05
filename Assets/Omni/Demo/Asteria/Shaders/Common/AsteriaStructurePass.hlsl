// AsteriaStructure（軌道リング、軌道都市、名所などの構造物）の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → AsteriaDepthInvariance.hlsl → AsteriaCommon.hlsl →
// （ForwardLit だけ AsteriaPatterns.hlsl）→ このファイルの順に読みます。
// パスは ASTERIA_PASS_FORWARD / ASTERIA_PASS_DEPTH_ONLY / ASTERIA_PASS_DEPTH_NORMALS のどれかを define します。
// 深度を書く 3 つのパスは同じ precise の式で位置とクリップ座標と SV_Depth を求めます（Depth Priming の穴を防ぐ）。
// 頂点関数は 1 引数、構造体は UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます（BRG の sidecar 生成の条件）。
// UV0 は構造物の面の上の長さ（m）: x = 長さ方向（リングでは区間の中心からの弧長）、y = 幅方向（中心から）。
// UV1.x は名所の部位（AsteriaPart: 0 壁面、1 暗い金属、2 金、3 明るい床、4 垂れ幕、5 公園の緑、6 運河の水）。リングでは使いません。
// UV1.y は付加の値（Tag）。都市の建物の壁面では、絶対値が世代の素材の明るさ（0 は名所＝1 倍）、負なら灯りの消えた地区（窓が灯らない）。
#ifndef ASTERIA_STRUCTURE_PASS_INCLUDED
#define ASTERIA_STRUCTURE_PASS_INCLUDED

CBUFFER_START(UnityPerMaterial)
    // x = 種類（0 トラスのリング、1 軌道都市、2 名所）、y = トラスの区切りの間隔(m)、z = 幅(m)、w = 灯りの強さ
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
    float2 part       : TEXCOORD1;
};

struct AsteriaStructureVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float2 uv         : TEXCOORD2;
    float2 part       : TEXCOORD3;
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
    output.part = input.part;
    return output;
}

#if defined(ASTERIA_PASS_FORWARD)
// 名所の灯り（x = 金の縁の灯り、y = 窓の灯り。AsteriaShading が書く。エンディングで物語が変える）
float4 _AsteriaLandmarkGlow;

uint AsteriaStructurePcg(uint v)
{
    v = v * 747796405u + 2891336453u;
    uint w = ((v >> ((v >> 28u) + 4u)) ^ v) * 277803737u;
    return (w >> 22u) ^ w;
}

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
    float lights = 0.0;
    float3 lightColor = float3(1.0, 0.8, 0.55);
    float specular = 0.0;
    float roughness = 0.5;
    float3 l = normalize(_AsteriaSunDirection.xyz);
    float3 n = normalize(input.normalWS);
    float facing = saturate(dot(n, l));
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
        // トラスは向きのいろいろな部材の格子なので、面の向きによらず部材の側面が光を返します（両面、0.4 + 0.6 |n·l| の近似）。
        // 平面の Lambert だと、主星が輪の面の近くにあるとき（赤道のリングではいつも）真っ黒になります。
        facing = 0.4 + 0.6 * abs(dot(n, l));
    }
    else if (_AsteriaStructure.x < 1.5)
    {
        // 軌道都市: 床の区画（1 km）の格子と、窓の灯りの帯。
        float decks = AsteriaLineCoverage(uv.y, 1000.0, 120.0, footprint);
        float blocks = AsteriaLineCoverage(uv.x, 1000.0, 120.0, footprint);
        albedo *= lerp(1.0, 0.6, 1.0 - (1.0 - decks) * (1.0 - blocks));
        lights = 0.35 + 0.65 * AsteriaLineCoverage(uv.y, 400.0, 120.0, footprint);
    }
    else
    {
        // 名所: 部位ごとの材質。壁面は階（24 m）と縦の方立（12 m）の目地と、夜の窓の灯り（2 割ほどが灯る。遠くでは平均）。
        int part = (int)round(input.part.x);
        if (part == 0)
        {
            // 都市の建物は Tag の絶対値が世代の素材の明るさ（名所は 0 → 1 倍）、負なら灯りの消えた地区
            float tone = input.part.y == 0.0 ? 1.0 : abs(input.part.y) / 0.7;
            float lit = input.part.y < 0.0 ? 0.0 : 1.0;
            float floors = AsteriaLineCoverage(uv.y, 24.0, 2.0, footprint);
            float mullions = AsteriaLineCoverage(uv.x, 12.0, 1.0, footprint);
            albedo = float3(0.52, 0.53, 0.55) * tone * lerp(1.0, 0.55, 1.0 - (1.0 - floors) * (1.0 - mullions));
            int2 cell = (int2)floor(uv / float2(12.0, 24.0));
            uint h = AsteriaStructurePcg((uint)cell.x ^ AsteriaStructurePcg((uint)cell.y ^ 0x5157u));
            float on = (float)(h >> 8) * (1.0 / 16777216.0) < 0.22 ? 1.0 : 0.0;
            float resolved = AsteriaResolved(12.0, footprint);
            lights = lerp(0.22, on, resolved) * (1.0 - floors) * 1.2 * _AsteriaLandmarkGlow.y * lit;
            specular = 0.15;
            roughness = 0.4;
        }
        else if (part == 1)
        {
            albedo = float3(0.09, 0.09, 0.10);
            specular = 0.2;
            roughness = 0.35;
        }
        else if (part == 2)
        {
            albedo = float3(0.80, 0.62, 0.30);
            specular = 0.7;
            roughness = 0.25;
            lights = 0.8 * _AsteriaLandmarkGlow.x;
            lightColor = float3(1.0, 0.78, 0.45);
        }
        else if (part == 3)
        {
            float seams = 1.0 - (1.0 - AsteriaLineCoverage(uv.x, 50.0, 0.5, footprint)) * (1.0 - AsteriaLineCoverage(uv.y, 50.0, 0.5, footprint));
            albedo = float3(0.62, 0.62, 0.60) * (1.0 - 0.35 * seams);
        }
        else if (part == 5)
        {
            // 公園（保守アンドロイドが維持する人工の生態系。彩度を抑えた銀緑。植え込みの列が 20 m ごと）
            float rows = AsteriaLineCoverage(uv.x, 20.0, 4.0, footprint);
            albedo = float3(0.20, 0.27, 0.23) * lerp(1.0, 0.75, rows);
            roughness = 0.8;
        }
        else if (part == 6)
        {
            // 運河（深い青の水面。空を映す）
            albedo = float3(0.025, 0.05, 0.09);
            specular = 0.9;
            roughness = 0.08;
        }
        else
        {
            albedo = float3(0.05, 0.09, 0.20);
        }
    }
    float shadow = AsteriaPlanetShadow(planet, l);
    float3 sun = _AsteriaSunColor.rgb * _AsteriaSunDirection.w;
    // 地表の構造物（名所・都市・峡谷）は空の光と地面の照り返しを受けます。軌道のリングと都市は定数の環境光だけ。
    float3 ambient = _AsteriaStructure.x > 1.5 ? AsteriaGroundAmbient(n, normalize(planet), l, 1.0) : _AsteriaParams.zzz;
    float3 color = albedo * sun * facing * shadow + albedo * ambient;
    if (specular > 0.0)
    {
        float3 viewWS = OmniRadialUsesLogicalTransform()
            ? OmniRadialReconstructLogicalViewDirection(input.positionOS)
            : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(objectPosition));
        float3 h = normalize(l + viewWS);
        float power = 2.0 / max(roughness * roughness, 1e-3);
        color += sun * specular * pow(saturate(dot(n, h)), power) * (power + 2.0) / 8.0 * saturate(dot(n, l)) * shadow;
    }
    // 灯りは惑星の影の中（夜）で目立つ（昼の明るさに埋もれる分は弱める）。名所の窓と金の縁は、昼はほぼ消す（窓の白い四角に見えるため）。
    float daylightLights = _AsteriaStructure.x > 1.5 ? 0.03 : 0.15;
    color += lightColor * _AsteriaStructure.w * lights * lerp(1.0, daylightLights, shadow);
    outputColor = half4(color * _AsteriaSunColor.a, 1);
#elif defined(ASTERIA_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    outputDepth = AsteriaInvariantFragmentDepth(input.positionOS, input.positionCS.z);
}

#endif
