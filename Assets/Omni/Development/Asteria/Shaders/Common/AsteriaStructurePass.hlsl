// AsteriaStructure（軌道リング、軌道都市、名所などの構造物）の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → AsteriaDepthInvariance.hlsl → AsteriaCommon.hlsl →
// （ForwardLit だけ AsteriaPatterns.hlsl）→ このファイルの順に読みます。
// パスは ASTERIA_PASS_FORWARD / ASTERIA_PASS_DEPTH_ONLY / ASTERIA_PASS_DEPTH_NORMALS のどれかを define します。
// 深度を書く 3 つのパスは同じ precise の式で位置とクリップ座標と SV_Depth を求めます（Depth Priming の穴を防ぐ）。
// 頂点関数は 1 引数、構造体は UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます（BRG の sidecar 生成の条件）。
// UV0 は構造物の面の上の長さ（m）: x = 長さ方向（リングでは区間の中心からの弧長）、y = 幅方向（中心から）。
// UV1.x は名所の部位（AsteriaPart: 0 壁面、1 暗い金属、2 金、3 明るい床、4 垂れ幕、5 公園の緑、6 運河の水）。リングでは使いません。
// UV1.y は付加の値（Tag）。都市の建物の壁面では、絶対値が世代の素材の明るさ（0 は名所＝1 倍）、負なら灯りの消えた地区（窓が灯らない）。
// UV2 は都市の建物の壁（足元からの高さ m、路地の狭さ、建物の種、灯りの色温度の寄せ）と名所の照らし上げ（足元からの高さ、−1、名所の高さ、0）。
// ほかの形は 0（暗くせず、ばらつきなし）。AsteriaMeshKit が書きます。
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
    float4 extra      : TEXCOORD2;
};

struct AsteriaStructureVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float2 uv         : TEXCOORD2;
    float2 part       : TEXCOORD3;
    float4 extra      : TEXCOORD4;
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
    output.extra = input.extra;
    return output;
}

#if defined(ASTERIA_PASS_FORWARD)
#include "Assets/Omni/Development/Asteria/Shaders/Common/AsteriaLighting.hlsl"
#include "Assets/Omni/Development/Asteria/Shaders/Common/AsteriaCityPlan.hlsl"

uint AsteriaStructurePcg(uint v)
{
    v = v * 747796405u + 2891336453u;
    uint w = ((v >> ((v >> 28u) + 4u)) ^ v) * 277803737u;
    return (w >> 22u) ^ w;
}

// 惑星の影（円柱の影、主星の視直径 0.27°（角半径 0.00236 rad）の半影の幅）。planet は惑星の中心からの位置（m）、l は主星の向き。
// ブラックホールの光の影は、広がった光源（角半径 0.25 rad）の隠れる割合で求めます（AsteriaBlackHoleLight）。
float AsteriaPlanetShadow(float3 planet, float3 l)
{
    float s = dot(planet, l);
    if (s >= 0.0) { return 1.0; }
    float d = length(planet - s * l);
    float penumbra = max(-s * 0.00236, 1000.0);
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
    float4 extra = input.extra;
    // 地面近くの暗さ（1 で暗くしない）、鏡のように映す面の割合（mirror）と正面の反射率（mirrorF0）と映った光の色（ガラス・金・水）、名所の照らし上げ
    float occlusion = 1.0;
    float mirror = 0.0;
    float mirrorF0 = 0.0;
    float3 reflectTint = 1.0;
    float metal = 0.0;
    float flood = 0.0;
    float3 groundLights = 0.0;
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
        if (part == 0 && input.part.y != 0.0)
        {
            // 都市の建物: Tag の絶対値が世代の素材の明るさ、負なら灯りの消えた地区。窓の区画（柱間 6 m × 階 4.5 m、腰壁 1.5 m）。
            // 点く窓の割合は建物ごと（0.4〜1.6 倍）・階ごと（15% の階は消え、残りは 1/0.85 倍）に変え、窓ごとに色温度（地区の寄せ ± 0.15）と
            // 明るさ（0.5〜1.5 倍）を揺らします。どれも平均は変えないので、遠くの平均（AsteriaCityWindowAverage、遠景のラスタと同じ）と一致します。
            float tone = abs(input.part.y) / 0.7;
            float lit = input.part.y < 0.0 ? AsteriaAwakeActivity(0.0) : 1.0;
            float2 cellSize = AsteriaCityWindowCell;
            float floors = AsteriaLineCoverage(uv.y, cellSize.y, AsteriaCityWindowSpandrel, footprint);
            float mullions = AsteriaLineCoverage(uv.x, cellSize.x, 1.0, footprint);
            float glass = (1.0 - floors) * (1.0 - mullions);
            albedo = float3(0.52, 0.53, 0.55) * tone * lerp(1.0, 0.55, 1.0 - glass);
            uint seed = (uint)(extra.z * 16777216.0);
            int2 cell = (int2)floor(uv / cellSize);
            float building = 0.4 + 1.2 * extra.z;
            uint floorHash = AsteriaStructurePcg((uint)cell.y ^ AsteriaStructurePcg(seed ^ 0xF100u));
            float floorFactor = (float)(floorHash >> 8) * (1.0 / 16777216.0) < 0.15 ? 0.0 : 1.0 / 0.85;
            uint h = AsteriaStructurePcg((uint)cell.x ^ AsteriaStructurePcg((uint)cell.y ^ seed));
            float on = (float)(h >> 8) * (1.0 / 16777216.0) < AsteriaCityWindowLit * building * floorFactor ? 1.0 : 0.0;
            float warmthJitter = (float)(AsteriaStructurePcg(h) >> 8) * (1.0 / 16777216.0) - 0.5;
            float brightness = 0.5 + (float)(AsteriaStructurePcg(h ^ 0xB7u) >> 8) * (1.0 / 16777216.0);
            float resolved = AsteriaResolved(min(cellSize.x, cellSize.y), footprint);
            lightColor = lerp(AsteriaWindowColor(extra.w), AsteriaWindowColor(extra.w + 0.3 * warmthJitter), resolved);
            lights = lerp(AsteriaCityWindowLit, on * brightness, resolved) * (1.0 - floors) * AsteriaCityWindowGain * _AsteriaLandmarkGlow.y * lit;
            specular = 0.15;
            roughness = 0.4;
            // 地面近くの暗さ: 壁の下ほど（足元から約 14 m で弱まる）、路地が狭いほど暗い（UV2.y、街路に面して約 0.6、細い隙間で 1）
            occlusion = 1.0 - 0.65 * saturate(extra.y) * exp(-max(extra.x, 0.0) / 14.0);
            // ガラス（窓の帯の面積）は空を映す（斜めから見るほど強い。Schlick、F0 = 0.04）
            mirror = glass;
            mirrorF0 = 0.04;
        }
        else if (part == 0)
        {
            // 名所（スパイア・名所の塔）と峡谷・レイヤードシティの壁面: 階（24 m）と縦の方立（12 m）の目地と、夜の窓の灯り（2 割ほどが灯る。遠くでは平均）
            float floors = AsteriaLineCoverage(uv.y, 24.0, 2.0, footprint);
            float mullions = AsteriaLineCoverage(uv.x, 12.0, 1.0, footprint);
            float glass = (1.0 - floors) * (1.0 - mullions);
            albedo = float3(0.52, 0.53, 0.55) * lerp(1.0, 0.55, 1.0 - glass);
            int2 cell = (int2)floor(uv / float2(12.0, 24.0));
            uint h = AsteriaStructurePcg((uint)cell.x ^ AsteriaStructurePcg((uint)cell.y ^ 0x5157u));
            float on = (float)(h >> 8) * (1.0 / 16777216.0) < 0.22 ? 1.0 : 0.0;
            float resolved = AsteriaResolved(12.0, footprint);
            lights = lerp(0.22, on, resolved) * (1.0 - floors) * 1.2 * _AsteriaLandmarkGlow.y;
            specular = 0.15;
            roughness = 0.4;
            mirror = glass;
            mirrorF0 = 0.04;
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
            // 金は金色に空を映す（粗い金属なので映り込みは鈍く、半分）
            mirror = 0.5;
            mirrorF0 = 1.0;
            reflectTint = float3(1.0, 0.78, 0.45);
            metal = 1.0;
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
            // 運河（深い青の水面。空を映す。Schlick、F0 = 0.02）
            albedo = float3(0.025, 0.05, 0.09);
            specular = 0.9;
            roughness = 0.08;
            mirror = 1.0;
            mirrorF0 = 0.02;
        }
        else
        {
            albedo = float3(0.05, 0.09, 0.20);
        }
        // 都市の地面のメッシュ（公園・広場・回廊・運河。UV2.y = −2 の印）は、遠景のラスタと同じ線の灯り（駅前広場・運河の岸・回廊の縁）で光る
        if (extra.y < -1.5)
        {
            float3 d = normalize(planet);
            float2 p, planUv;
            float weight;
            if (AsteriaCityPlanCoordinates(float3(d.y, d.x, d.z), p, planUv, weight))
            {
                groundLights = AsteriaCityGroundLights(SAMPLE_TEXTURE2D_GRAD(_AsteriaCityLights, sampler_AsteriaCityLights, planUv, ddx(planUv), ddy(planUv))) * weight;
            }
        }
        // 名所の照らし上げ（UV2.y = −1 の印。足元が明るく、名所の高さの 1/3 ほどで弱まり、縦の光の筋が 30 m ごと）。夜の主役にします。
        if (extra.y < 0.0 && extra.y > -1.5)
        {
            float rise = saturate(extra.x / max(extra.z, 1.0));
            flood = (0.12 + 0.88 * exp(-rise / 0.33)) * (0.55 + 0.45 * AsteriaLineCoverage(uv.x, 30.0, 10.0, footprint));
        }
    }
    // 地表の構造物（名所・都市・峡谷）は地表と同じ照明（AsteriaLighting.hlsl: 大気を通った主星とブラックホールの直射、空の光、地面の照り返し）。
    // 軌道のリングと都市は、惑星の影（主星の視直径の半影、ブラックホールは広がった光源の隠れる割合）と星明かりの環境光だけ。
    // 惑星の影の中のリングは、ブラックホールに赤橙に照らされる（反対側の季節の夜。境目は白と赤橙の色の境目になる）。
    float3 sun;
    float3 ambient;
    float lightsOn;
    AsteriaBlackHoleLighting bh = AsteriaBlackHoleLight(planet);
    float3 blackHole;
    if (_AsteriaStructure.x > 1.5)
    {
        float3 up = normalize(planet);
        sun = AsteriaSunIrradiance(planet, l);
        ambient = AsteriaAmbientIrradiance(n, up, l, planet, sun, 1.0, bh);
        lightsOn = AsteriaLightsOn(up, l);
        blackHole = AsteriaBlackHoleDiffuse(n, bh);
    }
    else
    {
        float shadow = AsteriaPlanetShadow(planet, l);
        sun = _AsteriaSunColor.rgb * _AsteriaSunDirection.w * shadow;
        ambient = _AsteriaParams.zzz;
        lightsOn = 1.0 - shadow;
        // トラスは主星と同じく両面の部材の近似（0.4 + 0.6 |n·l|）、軌道都市は広がった光源の Lambert
        blackHole = _AsteriaStructure.x < 0.5 ? bh.irradiance * (0.4 + 0.6 * abs(dot(n, bh.direction))) : AsteriaBlackHoleDiffuse(n, bh);
    }
    // 地面近くの暗さは、空の光と照り返しには全部、直射には 6 割だけ掛けます（路地の奥は日が当たりにくい。影は作らない近似）
    float3 color = albedo * (sun * facing + blackHole) * lerp(1.0, occlusion, 0.6) + albedo * ambient * occlusion;
    float3 viewWS = OmniRadialUsesLogicalTransform()
        ? OmniRadialReconstructLogicalViewDirection(input.positionOS)
        : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(objectPosition));
    if (specular > 0.0)
    {
        float3 h = normalize(l + viewWS);
        float power = 2.0 / max(roughness * roughness, 1e-3);
        color += sun * specular * pow(saturate(dot(n, h)), power) * (power + 2.0) / 8.0 * saturate(dot(n, l));
        color += AsteriaBlackHoleSpecular(n, viewWS, bh, roughness) * specular;
    }
    // 空の映り込み（環境の近似。地表の構造物だけ）: 反射の向きの空（カメラが大気の中なら SkyView LUT、外なら天空照度の平均）。Schlick の Fresnel。
    if (mirror > 0.0 && _AsteriaStructure.x > 1.5)
    {
        float3 up = normalize(planet);
        float fresnel = mirrorF0 + (1.0 - mirrorF0) * pow(1.0 - saturate(dot(n, viewWS)), 5.0);
        // 金は金属なので向きによらず正面の反射率、ガラスと水は Fresnel。どれも鏡のように映す面の割合を掛けます
        float weight = mirror * lerp(fresnel, mirrorF0, metal);
        color += reflectTint * weight * AsteriaSkyReflection(reflect(-viewWS, n), up, l, planet, bh) * occlusion;
    }
    // 灯りは夜に点く（昼の明るさに埋もれる分は弱める）。名所の窓と金の縁は、昼はほぼ消す（窓の白い四角に見えるため）。
    // 人工の灯りは、どれも目の順応の補償（AsteriaLightsExposure）を掛けます。
    float daylightLights = _AsteriaStructure.x > 1.5 ? 0.03 : 0.15;
    float lightsExposure = AsteriaLightsExposure();
    color += lightColor * _AsteriaStructure.w * lights * lerp(daylightLights, 1.0, lightsOn) * lightsExposure;
    // 名所の照らし上げ（夜だけ。暖かい白の投光）
    color += albedo * AsteriaFloodlightColor * AsteriaFloodlight * flood * lightsOn * lightsExposure;
    // 都市の地面のメッシュの線と広場の灯り（地表の灯りと同じく _AsteriaParams.y 倍）
    color += groundLights * _AsteriaParams.y * lightsOn * lightsExposure;
    outputColor = half4(color * _AsteriaSunColor.a, 1);
#elif defined(ASTERIA_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    outputDepth = AsteriaInvariantFragmentDepth(input.positionOS, input.positionCS.z);
}

#endif
