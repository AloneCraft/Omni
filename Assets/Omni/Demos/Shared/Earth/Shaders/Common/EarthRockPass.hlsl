// 地表の岩(EarthRock.shader)の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl →(ForwardLit だけ EarthFrame.hlsl・EarthAtmosphere.hlsl・EarthClouds.hlsl)→ このファイルの順に読みます。
// パスは EARTH_ROCK_PASS_FORWARD / EARTH_ROCK_PASS_DEPTH_ONLY / EARTH_ROCK_PASS_DEPTH_NORMALS のどれかを define します。
// 深度を書く 3 つのパスは、同じ頂点関数(縮め方を含む)と同じ式で位置・クリップ座標・SV_Depth を求めます(深度の穴を作らない)。
// 頂点関数は 1 引数、構造体は UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます(BRG の sidecar 生成の条件)。全パスで UnityPerMaterial を同じにします。
// 頂点の値(EarthGroundScatterModel.MeshData): UV0 = 岩の足元の点(区画の局所座標)と半径(m)、UV1.x = 石の色調(0〜1)。
#ifndef EARTH_ROCK_PASS_INCLUDED
#define EARTH_ROCK_PASS_INCLUDED

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    // 石の反射率(リニア): 暗い石と明るい石。色調で間を取ります。
    float4 _EarthRockDark;
    float4 _EarthRockLight;
    // 地域の色(昼の画像の色合い)を、石の色へ混ぜる割合。
    float  _EarthRockTint;
    // 0: 岩(_EarthScatterFade で縮める)、1: 木(_EarthTreeFade で縮める)
    float  _EarthScatterChannel;
CBUFFER_END

TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

// x: 岩を縮め始める距離(m)、y: 消し終わる距離(m)。EarthGroundScatter が毎フレーム書きます。y が x 以下なら縮めません。
float4 _EarthScatterFade;
// 木の縮め方(x: 縮め始める距離、y: 消し終わる距離。EarthGroundScatter の木の部品が書く)
float4 _EarthTreeFade;
// 遠くの木(x〜y: 範囲の端で縮める距離、z〜w: 近くの木が消える距離で伸ばす。材質の _EarthScatterChannel = 2)
float4 _EarthTreeFarFade;

struct EarthRockAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 rock       : TEXCOORD0;
    float2 tone       : TEXCOORD1;
};

struct EarthRockVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    // x: 石の色調、y: 足元からの高さ ÷ 半径
    float2 rock       : TEXCOORD2;
};

// 岩の大きさの倍率(1 = そのまま、0 = 足元の点へ縮めて見えない)。足元の点の、目からの物理距離で決めます。
float EarthRockScale(float3 footOS)
{
    float4 fade = _EarthScatterChannel > 1.5 ? _EarthTreeFarFade : (_EarthScatterChannel > 0.5 ? _EarthTreeFade : _EarthScatterFade);
    if (fade.y <= fade.x)
    {
        return 1.0;
    }
    float distance = length(OmniRadialObjectToLogicalCameraRelative(footOS));
    float scale = smoothstep(fade.y, fade.x, distance);
    // 遠くの木は、近くの木が消える距離(z〜w)で伸ばして現す
    if (_EarthScatterChannel > 1.5)
    {
        scale *= smoothstep(fade.z, fade.w, distance);
    }
    return scale;
}

EarthRockVaryings EarthRockVertex(EarthRockAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    EarthRockVaryings output = (EarthRockVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 footOS = input.rock.xyz;
    precise float3 positionOS = footOS + (input.positionOS.xyz - footOS) * EarthRockScale(footOS);    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
#if defined(EARTH_ROCK_PASS_DEPTH_NORMALS)
        RadialMapSample mapSample = OmniRadialObjectSample(positionOS);
        output.normalWS = OmniRadialObjectToMappedNormal(positionOS, input.normalOS, mapSample);
#else
        output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
#endif
    }
    else
    {
        output.positionCS = OmniRadialInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(input.normalOS);
    }
    output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
    // 物理 clip-W の補間へ戻すため、面の上で変化する値に同次 w を掛けて渡します(fragment で割る)。
    float weight = output.positionOS.w;
    output.normalWS *= weight;
    output.rock = float2(input.tone.x, (input.positionOS.y - footOS.y) / max(input.rock.w, 1.0e-3)) * weight;
    return output;
}

void EarthRockFragment(EarthRockVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
    float inverseWeight = rcp(max(input.positionOS.w, 1.0e-30f));
    float3 normalWS = input.normalWS * inverseWeight;
    float2 rock = input.rock * inverseWeight;
    outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
#if defined(EARTH_ROCK_PASS_FORWARD)
    // 大気の値(太陽の向きと強さ、目の位置)が無ければ照らしません(根拠のない照明を出さない)。
    if (!EarthAtmosphereReady() || dot(_EarthAtmCamera.xyz, _EarthAtmCamera.xyz) < 1.0)
    {
        outputColor = half4(0, 0, 0, 1);
        return;
    }
    // 位置は地球の中心からの km(天体座標)。目の位置 + 目からの差。照明だけに使うので float の精度(約 0.5 m)で足ります。
    float3 objectPosition = input.positionOS.xyz * inverseWeight;
    float3 relativeWS = OmniRadialObjectToLogicalCameraRelative(objectPosition);
    float3 positionKm = _EarthAtmCamera.xyz + EarthWorldToBody(relativeWS) * 0.001;
    float3 up = normalize(positionKm);
    float3 litKm = up * max(length(positionKm), _EarthAtmPlanet.x + 0.001);
    float3 normal = normalize(EarthWorldToBody(normalWS));
    float3 sun = normalize(_EarthAtmSun.xyz);

    // 石の色: 暗い石と明るい石の間を色調で取り、地域の色合い(昼の画像を粗い mip で読む。約 40 km の平均)を少し混ぜます。
    float3 day = SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, EarthUvFromDirection(up), 3).rgb;
    float luminance = max(dot(day, float3(0.2126, 0.7152, 0.0722)), 0.02);
    float3 hue = clamp(day / luminance, 0.6, 1.6);
    float3 albedo = lerp(_EarthRockDark.rgb, _EarthRockLight.rgb, rock.x) * lerp(1.0, hue, _EarthRockTint);
    // 落ちている岩の細部(岩だけ。木は同じシェーダーで _EarthScatterChannel = 1)。地面と同じ 3 次元のノイズを、岩の区画の座標(m)で読む。
    // 面の平らな一色の塊では作り物に見えた(利用者の指摘、2026-11-20)。
    if (_EarthScatterChannel < 0.5)
    {
        // 岩の表面(EarthRockSurface.hlsl): 割れ目・花崗岩の粒・雨の筋・苔・地衣類・雪・根元の汚れ。法線は画面の上の高さの変化で傾ける(地面と同じ関数)。
        float3 bodyM = EarthWorldToBody(relativeWS);
        float footprint = max(length(fwidth(bodyM)), 1e-4);
        float altitudeM = (length(positionKm) - _EarthAtmPlanet.x) * 1000.0;
        float latitude = degrees(asin(clamp(up.y, -1.0, 1.0)));
        float height;
        EarthRockSurface(objectPosition, normal, up, footprint, rock.y, rock.x, altitudeM, latitude, albedo, height);
        normal = EarthGroundBumpNormalFiltered(bodyM, normal, height);
    }

    // 足元の暗がり: 地面に近い面ほど、空からの光が地面と岩自身に遮られます(影を描かない代わりの近似)。
    float occlusion = lerp(0.35, 1.0, saturate(rock.y * 1.25 + 0.25));
    float irradiance = _EarthAtmSun.w;
    float nl = saturate(dot(normal, sun));
    // 地表と同じ式: 太陽の光 = 大気の外の放射照度 × 大気の透過率 × 雲の影。空からの光は、面の向きで上半分の空の割合を掛けます。
    float3 direct = irradiance * EarthSunTransmittance(litKm, sun) * EarthCloudShadow(litKm, length(fwidth(positionKm))) * EarthRegionSunShadowFast(positionKm, sun);
    float3 skyIrradiance = irradiance * EarthSampleSkyIrradiance(up, sun) * (0.5 + 0.5 * dot(normal, up));
    // 地面からの照り返し: 周りの地面(反射率 約 0.15 とみなす)が受けた太陽と空の光が、下を向く面に届く。
    // 無いと、太陽と反対の面が空の光だけになり、明るい草地の中で岩が真っ黒に見えた。
    float3 groundIrradiance = direct * saturate(dot(up, sun)) + irradiance * EarthSampleSkyIrradiance(up, sun);
    float3 bounce = 0.15 * groundIrradiance * saturate(0.5 - 0.5 * dot(normal, up));
    float3 color = albedo * (direct * nl + skyIrradiance * occlusion + bounce) / PI;    outputColor = half4(color, 1);
#elif defined(EARTH_ROCK_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
}

#endif
