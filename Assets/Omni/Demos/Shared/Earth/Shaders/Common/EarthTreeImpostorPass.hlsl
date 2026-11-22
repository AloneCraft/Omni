// 遠くの木の絵(EarthTreeImpostor.shader)の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl →(ForwardLit だけ EarthFrame.hlsl・EarthAtmosphere.hlsl・EarthClouds.hlsl・EarthRegion.hlsl)→ このファイルの順に読みます。
// パスは EARTH_TREE_IMPOSTOR_PASS_FORWARD / _DEPTH_ONLY / _DEPTH_NORMALS のどれかを define します。
// 頂点関数は 1 引数、構造体は UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます(BRG の sidecar 生成の条件)。全パスで UnityPerMaterial を同じにします。
//
// 頂点の値(EarthGroundScatterModel.BuildImpostorTile): 位置 = 木の絵の中心(全部の角で同じ)、法線 = 角 (横 ±1, 縦 ±1, 0)、
// UV0 = 足元(区画の局所座標)と中心の高さ(m)、UV1.x = 色調、UV2 = (木の絵の番号、向き(ラジアン)、横の半幅 m、縦の半幅 m)。
// 木の絵(ProceduralTreeImpostorAtlas): 升 (方位 a, 仰角 e) は木の物体空間で、方位 a × 45 度(+Z から +X)・仰角 0 / 40 度から見た絵。
// 色の A は覆い、法線の A は樹冠の奥の深さ。空きの画素は色も法線も 0 なので、縮小した段でも「値 ÷ 覆い」で元に戻します。
#ifndef EARTH_TREE_IMPOSTOR_PASS_INCLUDED
#define EARTH_TREE_IMPOSTOR_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    // 色調(UV1.x)で掛ける明るさの幅(1 ± この値の半分)
    float  _EarthTreeImpostorToneRange;
    // 覆いをこの値で切り抜く
    float  _EarthTreeImpostorCutoff;
    // 葉の透け(手続きの木の小枝の材質と同じ値。樹冠の外側ほど強く掛ける)
    float  _EarthTreeImpostorTranslucency;
CBUFFER_END

// 木の絵(EarthGroundScatter が置く)。色(sRGB、A = 覆い)と、物体空間の法線(× 0.5 + 0.5、A = 樹冠の奥の深さ)。
TEXTURE2D(_EarthTreeImpostorAlbedo); SAMPLER(sampler_EarthTreeImpostorAlbedo);
TEXTURE2D(_EarthTreeImpostorNormal); SAMPLER(sampler_EarthTreeImpostorNormal);
// x: 横の升の数、y: 縦の升の数、z: 1 列の木の本数、w: 1 = 絵がある(0 なら描かない)
float4 _EarthTreeImpostorLayout;
// 遠くの木(x〜y: 範囲の端で、木ごとに距離をずらして 1 本ずつ間引く距離、z〜w: 近くの木が消える距離で現す)
float4 _EarthTreeFarFade;

#define EARTH_TREE_IMPOSTOR_AZIMUTHS 8
#define EARTH_TREE_IMPOSTOR_ELEVATIONS 2

struct EarthTreeImpostorAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 foot       : TEXCOORD0;
    float2 tone       : TEXCOORD1;
    float4 impostor   : TEXCOORD2;
};

struct EarthTreeImpostorVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    // xy: 近い方位の升の UV、zw: 次の方位の升の UV(同次 w を掛けて渡す)
    float4 uv         : TEXCOORD1;
    // x: 次の方位の割合、y: 色調、z: 現す割合(0〜1。ディザで切り抜く。間引き・現れる時刻・近くの木との入れ替えの最小)、w: 向きの cos
    float4 blend      : TEXCOORD2;
    // 区画の局所の X・Y・Z 軸の、Logical の世界での向き(四角形の上で一定)。w: 向きの sin(X だけ)
    float4 axisX      : TEXCOORD3;
    float3 axisY      : TEXCOORD4;
    float3 axisZ      : TEXCOORD5;
    // 樹冠の陰の見積もり用。xyz: 絵の右の向き(Logical の世界)、w: 絵の横の位置(−1〜1。同次 w を掛けて渡す)
    float4 side       : TEXCOORD6;
    // 目への向き(Logical の世界、四角形の上で一定)
    float3 toEyeDir   : TEXCOORD7;
#if defined(EARTH_TREE_IMPOSTOR_PASS_FORWARD)
    // 山の影(0〜1)。木 1 本ごとに、頂点関数で木の中心で求める(四角形の上で一定)
    float regionShadow : TEXCOORD8;
#endif
};

// 樹冠の太陽と反対の側の、太陽の光の残る割合。近くの木(ProceduralTreePass.hlsl の ProceduralTreeCrownSideShade)と同じ式。変えるときは両方を変える。
float EarthTreeImpostorSideShade(float3 outward, float3 up, float3 sun)
{
    float3 sunHorizontal = sun - up * dot(sun, up);
    float3 outwardHorizontal = outward - up * dot(outward, up);
    float sunSide = length(sunHorizontal);
    if (sunSide < 1.0e-4 || dot(outwardHorizontal, outwardHorizontal) < 1.0e-8)
    {
        return 1.0;
    }
    float away = saturate(-dot(normalize(outwardHorizontal), sunHorizontal / sunSide));
    return 1.0 - 0.6 * smoothstep(0.0, 0.8, away) * saturate(sunSide * 1.5);
}

// 升 (方位, 仰角) の中の点 (0〜1) の、アトラスの UV
float2 EarthTreeImpostorUv(float tree, float azimuth, float elevation, float2 local)
{
    float perRow = _EarthTreeImpostorLayout.z;
    float column = fmod(tree, perRow) * EARTH_TREE_IMPOSTOR_AZIMUTHS + azimuth;
    float row = floor(tree / perRow) * EARTH_TREE_IMPOSTOR_ELEVATIONS + elevation;
    return (float2(column, row) + local) / _EarthTreeImpostorLayout.xy;
}

EarthTreeImpostorVaryings EarthTreeImpostorVertex(EarthTreeImpostorAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    EarthTreeImpostorVaryings output = (EarthTreeImpostorVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 footOS = input.foot.xyz;
    float distance = length(OmniRadialObjectToLogicalCameraRelative(footOS));
    // 範囲の端では、木ごとに距離をずらして 1 本ずつ間引く(縮めて消すと、木が地面から伸びて現れるように見えた)。
    // 木ごとの値(0〜1)は、足元と向きから決める。thin は近いほど 1、遠いほど 0。木ごとの値が大きい木ほど、早く(近い距離から)薄くなり始める。
    float4 fade = _EarthTreeFarFade;
    float treeHash = frac(sin(dot(float3(footOS.x, footOS.z, input.impostor.y), float3(12.9898, 78.233, 37.719))) * 43758.5453);
    float thin = fade.y > fade.x ? 1.0 - smoothstep(fade.x, fade.y, distance) : 1.0;
    float thinVisible = saturate((thin - treeHash * 0.8) / 0.2);
    // 区画を作った時刻(UV1.y)から 0.8 秒かけて、木ごとにずらして現す。作るのが遅れても、いきなり現れない(古い区画・Edit Mode は 1)。
    float age = saturate((_Time.y - input.tone.y) / 0.8);
    float ageVisible = saturate((age - treeHash * 0.6) / 0.4);
    // 近くの木が消える距離では、大きさはそのままでディザで現す
    float appear = fade.w > fade.z ? smoothstep(fade.z, fade.w, distance) : 1.0;
    float visible = min(appear, min(thinVisible, ageVisible));
    // 絵が無いか、見えない木は描かない(大きさ 0)
    float shrink = (_EarthTreeImpostorLayout.w > 0.5 && visible > 0.0) ? 1.0 : 0.0;

    float3 centerOS = footOS + float3(0, input.foot.w * shrink, 0);
    float3 axisX = OmniRadialObjectToLogicalDirection(float3(1, 0, 0));
    float3 axisY = OmniRadialObjectToLogicalDirection(float3(0, 1, 0));
    float3 axisZ = OmniRadialObjectToLogicalDirection(float3(0, 0, 1));
    // 目への向き(区画の局所)
    float3 toEyeWS = -OmniRadialObjectToLogicalCameraRelative(centerOS);
    float3 toEye = OmniRadialSafeNormalize(float3(dot(toEyeWS, axisX), dot(toEyeWS, axisY), dot(toEyeWS, axisZ)), float3(0, 0, 1));
    // 木の物体空間へ(木は区画の局所で、上の軸のまわりに向き yaw だけ回してある。Unity の AngleAxis と同じ向き)
    float yaw = input.impostor.y;
    float c = cos(yaw), s = sin(yaw);
    float3 toEyeTree = float3(c * toEye.x - s * toEye.z, toEye.y, s * toEye.x + c * toEye.z);
    float azimuth = atan2(toEyeTree.x, toEyeTree.z) * (EARTH_TREE_IMPOSTOR_AZIMUTHS / (2.0 * PI));
    azimuth = azimuth < 0.0 ? azimuth + EARTH_TREE_IMPOSTOR_AZIMUTHS : azimuth;
    float azimuth0 = floor(azimuth);
    float azimuthBlend = azimuth - azimuth0;
    float azimuth1 = fmod(azimuth0 + 1.0, EARTH_TREE_IMPOSTOR_AZIMUTHS);
    azimuth0 = fmod(azimuth0, EARTH_TREE_IMPOSTOR_AZIMUTHS);
    // 仰角: 20 度より上なら 40 度の升
    float elevation = toEyeTree.y > 0.342 ? 1.0 : 0.0;

    // 四角形は目へ向ける(絵の右 = 目への向き × 上、絵の上 = 右と目への向きに垂直)
    float3 right = OmniRadialSafeNormalize(cross(toEye, float3(0, 1, 0)), float3(c, 0, -s));
    float3 up = cross(-toEye, right);
    float2 corner = input.normalOS.xy;
    float3 positionOS = centerOS + (right * corner.x * input.impostor.z + up * corner.y * input.impostor.w) * shrink;

    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
    }
    else
    {
        output.positionCS = OmniRadialInvariantObjectClip(positionOS);
    }
    output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
    float weight = output.positionOS.w;
    float2 local = corner * 0.5 + 0.5;
    float tree = input.impostor.x;
    output.uv = float4(EarthTreeImpostorUv(tree, azimuth0, elevation, local), EarthTreeImpostorUv(tree, azimuth1, elevation, local)) * weight;
    output.blend = float4(azimuthBlend, input.tone.x, visible, c);
    output.axisX = float4(axisX, s);
    output.axisY = axisY;
    output.axisZ = axisZ;
    output.side = float4(axisX * right.x + axisY * right.y + axisZ * right.z, corner.x * weight);
    output.toEyeDir = axisX * toEye.x + axisY * toEye.y + axisZ * toEye.z;
#if defined(EARTH_TREE_IMPOSTOR_PASS_FORWARD)
    // 山の影は、木 1 本ごとに木の中心で 1 回だけ求める。画素ごとに 28 歩たどると、重なった木の絵の画素の数だけ繰り返し、
    // 止まった地上で 1 フレーム約 4.6 ms かかっていた(2026-11-22、2560×1440)。木の絵は 20 m 以下で、山の影の最初の 1 歩(60 m)と
    // ぼかしの幅(15 m 以上)より小さいので、木の中の位置による違いはほぼ無い。大気の値が無いときは画素の側で黒にする(ここは 1 のまま)。
    output.regionShadow = 1.0;
    if (shrink > 0.0 && EarthAtmosphereReady() && dot(_EarthAtmCamera.xyz, _EarthAtmCamera.xyz) >= 1.0)
    {
        float3 centerKm = _EarthAtmCamera.xyz + EarthWorldToBody(OmniRadialObjectToLogicalCameraRelative(centerOS)) * 0.001;
        output.regionShadow = EarthRegionSunShadowFast(centerKm, normalize(_EarthAtmSun.xyz));
    }
#endif
    return output;
}

void EarthTreeImpostorFragment(EarthTreeImpostorVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
    float inverseWeight = rcp(max(input.positionOS.w, 1.0e-30f));
    float4 uv = input.uv * inverseWeight;
    float blend = input.blend.x;
    float4 albedo = lerp(
        SAMPLE_TEXTURE2D(_EarthTreeImpostorAlbedo, sampler_EarthTreeImpostorAlbedo, uv.xy),
        SAMPLE_TEXTURE2D(_EarthTreeImpostorAlbedo, sampler_EarthTreeImpostorAlbedo, uv.zw), blend);
    // 縮小した段では細い葉の覆いが薄まって木が消えていくので、段が上がるほど覆いを強める
    float lod = CALCULATE_TEXTURE2D_LOD(_EarthTreeImpostorAlbedo, sampler_EarthTreeImpostorAlbedo, uv.xy);
    float coverage = albedo.a;
    clip(coverage * (1.0 + 0.3 * max(lod, 0.0)) - _EarthTreeImpostorCutoff);
    // 近くの木が消える距離では、画面のディザで少しずつ現す。近くの木(ProceduralTreePass.hlsl)は ノイズ < 残す割合 の画素を描くので、
    // こちらは ノイズ ≥ 1 − 現す割合 の画素を描く(同じ距離の式なので、画素を分け合う)
    clip(input.blend.z - (1.0 - InterleavedGradientNoise(input.positionCS.xy, 0)) - 1.0e-4);
    outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
    float4 encoded = lerp(
        SAMPLE_TEXTURE2D(_EarthTreeImpostorNormal, sampler_EarthTreeImpostorNormal, uv.xy),
        SAMPLE_TEXTURE2D(_EarthTreeImpostorNormal, sampler_EarthTreeImpostorNormal, uv.zw), blend) / max(coverage, 1.0e-3);
    float3 normalTree = OmniRadialSafeNormalize(encoded.xyz * 2.0 - 1.0, float3(0, 1, 0));
    // 木の物体空間 → 区画の局所(向き yaw だけ戻す)→ Logical の世界
    float c = input.blend.w, s = input.axisX.w;
    float3 normalLocal = float3(c * normalTree.x + s * normalTree.z, normalTree.y, -s * normalTree.x + c * normalTree.z);
    float3 normalWS = normalize(input.axisX.xyz * normalLocal.x + input.axisY * normalLocal.y + input.axisZ * normalLocal.z);
#if defined(EARTH_TREE_IMPOSTOR_PASS_FORWARD)
    // 大気の値(太陽の向きと強さ、目の位置)が無ければ照らしません(根拠のない照明を出さない)。
    if (!EarthAtmosphereReady() || dot(_EarthAtmCamera.xyz, _EarthAtmCamera.xyz) < 1.0)
    {
        outputColor = half4(0, 0, 0, 1);
        return;
    }
    float3 color = albedo.rgb / max(coverage, 1.0e-3);
    color *= 1.0 + (input.blend.y - 0.5) * _EarthTreeImpostorToneRange;
    // 樹冠の奥の深さ(0 = 外側)。奥は外側の葉に遮られて暗く、透けない(近くの木の ProceduralTreeCrownShade と同じ式)
    float crownDepth = saturate(encoded.a);
    float inner = smoothstep(0.4, 0.85, crownDepth);
    float2 shade = float2(1.0 - 0.85 * inner, 1.0 - 0.6 * inner);
    float translucency = _EarthTreeImpostorTranslucency * (1.0 - crownDepth);
    float3 objectPosition = input.positionOS.xyz * inverseWeight;
    float3 relativeWS = OmniRadialObjectToLogicalCameraRelative(objectPosition);
    float3 positionKm = _EarthAtmCamera.xyz + EarthWorldToBody(relativeWS) * 0.001;
    float3 upBody = normalize(positionKm);
    float3 litKm = upBody * max(length(positionKm), _EarthAtmPlanet.x + 0.001);
    float3 normal = normalize(EarthWorldToBody(normalWS));
    float3 sun = normalize(_EarthAtmSun.xyz);
    float3 view = normalize(EarthWorldToBody(-relativeWS));
    float irradiance = _EarthAtmSun.w;
    // 近くの木(ProceduralTreePass.hlsl)と同じ形の式: 包み込む拡散 + 裏からの透け + 空の光(上向きほど明るい)。
    // 太陽の光は、岩と同じく場所ごとの大気の透過率・雲の影・山の影を掛ける。
    float nl = dot(normal, sun);
    float wrap = saturate((nl + 0.35) / 1.35);
    float back = saturate(-nl) * saturate(dot(-view, sun) * 0.5 + 0.5);
    float3 direct = irradiance * EarthSunTransmittance(litKm, sun) * EarthCloudShadow(litKm, length(fwidth(positionKm))) * input.regionShadow;
    float3 sky = irradiance * EarthSampleSkyIrradiance(upBody, sun) * (0.5 + 0.5 * dot(normal, upBody));
    // 樹冠の陰: 絵の中の横の位置から、樹冠を目に向いた半球とみなして外への向きを見積もる(近くの木は小枝の位置から求める)
    float lateral = clamp(input.side.w * inverseWeight, -1.0, 1.0);
    float3 outwardWS = input.side.xyz * lateral + input.toEyeDir * sqrt(saturate(1.0 - lateral * lateral));
    float sideShade = EarthTreeImpostorSideShade(EarthWorldToBody(outwardWS), upBody, sun);
    color *= (direct * (wrap + translucency * back) * shade.x * sideShade + sky * shade.y) / PI;
    outputColor = half4(color, 1);
#elif defined(EARTH_TREE_IMPOSTOR_PASS_DEPTH_NORMALS)
    outputColor = half4(normalWS * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
}

#endif
