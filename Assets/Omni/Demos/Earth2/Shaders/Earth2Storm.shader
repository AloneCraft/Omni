// 嵐の全画面の後処理(Earth2Storm)。透明の描画の後に 1 回:
//   1. 嵐の暗さ(雲の厚い空の下の明るさ。表現上の係数)
//   2. 雨の帯(視線に沿って数点を取り、世界に固定した縦長の 3D ノイズから、雨のカーテンと低い雲の底の霞みを作る)
//   3. 稲妻の閃光(空は全量、地表は距離で弱める)
// 深度は写像(Radial)後の空間なので、EarthSky.shader の EarthPhysicalCameraRelative と同じ手順で物理の距離(m)へ戻してから使う。
// 視線の向きは写像の前後で同じ。雨の帯のノイズの座標は、目の位置(局所の東・上・北。C# が倍精度で作り、周期で巻いた値)に、
// 視線 × 距離(局所の軸へ回す)を足して作るので、カメラが動くと雨も世界に対して正しく見える(画面に貼り付かない)。
Shader "Hidden/Omni/Earth2/Storm"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "Earth2Storm"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl"

            TEXTURE2D_X_FLOAT(_Earth2StormDepth);
            // x: 暗さ(0〜1)、y: 閃光の強さ(0〜1)、z: 閃光が地表へ届く距離(m)、w: 空の閃光の強さの倍率
            float4 _Earth2StormParams;
            // 雨の帯。x: 降水の強さ(0〜1)、y: 経過時間(s)、z: 雲の底の高さ(目から。m)、w: 帯の最大の距離(m)
            float4 _Earth2RainVeil;
            // 局所の軸(東・上・北)の、ワールドでの向き(単位ベクトル)。
            float4 _Earth2RainEast, _Earth2RainUp, _Earth2RainNorth;
            // 目の位置(局所の東・上・北、m。周期 16384 m で巻いた値)と、風(局所の東・上・北、m/s)。
            float4 _Earth2RainEye, _Earth2RainWind;

            float3 Earth2PhysicalCameraRelative(float2 uv, float rawDepth)
            {
                if (!OmniRadialScreenEnabled())
                {
                    return ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP) - _WorldSpaceCameraPos;
                }
                bool split = OmniRadialSplitProjectionEnabled();
                float3 mappedView = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
                    ComputeClipSpacePosition(uv, split ? OmniRadialNdcFromRawDepth(rawDepth) : rawDepth),
                    rawDepth, OmniRadialMappedProjectionDepthRow(), split);
                float3 mappedCameraRelative =
                    _OmniRadialCamera_ViewRow0.xyz * mappedView.x +
                    _OmniRadialCamera_ViewRow1.xyz * mappedView.y +
                    _OmniRadialCamera_ViewRow2.xyz * mappedView.z;
                return OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative);
            }

            // 視線の向き(物理。写像の前後で同じ)。近い面の点から目へ。
            float3 Earth2ViewDirection(float2 uv)
            {
                float3 nearWS = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
                return normalize(nearWS - _WorldSpaceCameraPos);
            }

            bool Earth2IsSkyDepth(float rawDepth)
            {
                #if UNITY_REVERSED_Z
                return rawDepth <= 1e-7;
                #else
                return rawDepth >= 1 - 1e-7;
                #endif
            }

            float Earth2Hash(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            // 値ノイズ(0〜1)。
            float Earth2ValueNoise(float3 p)
            {
                float3 i = floor(p);
                float3 f = p - i;
                f = f * f * (3.0 - 2.0 * f);
                float a = Earth2Hash(i), b = Earth2Hash(i + float3(1, 0, 0)), c = Earth2Hash(i + float3(0, 1, 0)), d = Earth2Hash(i + float3(1, 1, 0));
                float e = Earth2Hash(i + float3(0, 0, 1)), g = Earth2Hash(i + float3(1, 0, 1)), h = Earth2Hash(i + float3(0, 1, 1)), k = Earth2Hash(i + float3(1, 1, 1));
                return lerp(lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y), lerp(lerp(e, g, f.x), lerp(h, k, f.x), f.y), f.z);
            }

            // 雨のカーテンの密度(0〜1)。座標は局所(東・上・北)の位置 q(m)。水平は 80〜500 m の塊、縦は 6 倍長く引き伸ばし、
            // 風と落ちる速さで流れる。小さい塊を重ねて、ちぎれた帯にする。
            float Earth2RainDensity(float3 q, float time)
            {
                float3 flow = float3(_Earth2RainWind.x, -9.0, _Earth2RainWind.z) * time;
                float3 p = (q - flow) * float3(1.0 / 220.0, 1.0 / 1300.0, 1.0 / 220.0);
                float n = Earth2ValueNoise(p) * 0.62 + Earth2ValueNoise(p * 2.7 + 11.3) * 0.38;
                return smoothstep(0.38, 0.78, n);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float3 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                float rawDepth = SAMPLE_TEXTURE2D_X(_Earth2StormDepth, sampler_PointClamp, uv).r;
                bool sky = Earth2IsSkyDepth(rawDepth);
                float distanceMeters = sky ? 1e9 : length(Earth2PhysicalCameraRelative(uv, rawDepth));

                // 1. 暗さ: 空は強く、地表は弱く(雲の厚い空の下の明るさ)。
                float darkness = _Earth2StormParams.x;
                color *= lerp(1.0, sky ? 0.3 : 0.65, darkness);

                // 2. 雨の帯: 視線に沿って 8 点。各点の密度で光を減らし(透過)、霞みの色を足す。
                float precipitation = _Earth2RainVeil.x;
                if (precipitation > 0.001)
                {
                    float3 direction = Earth2ViewDirection(uv);
                    float3 local = float3(dot(direction, _Earth2RainEast.xyz), dot(direction, _Earth2RainUp.xyz), dot(direction, _Earth2RainNorth.xyz));
                    float maxDistance = min(distanceMeters, _Earth2RainVeil.w);
                    float cloudBase = _Earth2RainVeil.z;
                    float transmittance = 1.0;
                    float3 haze = 0.0;
                    // 画素ごとにずらした出発点(縞を消す)
                    float jitter = frac(52.9829189 * frac(dot(uv * _ScreenParams.xy, float2(0.06711056, 0.00583715))));
                    [loop] for (int s = 0; s < 8; s++)
                    {
                        // 距離は近くを細かく(二乗で並べる)
                        float t = (s + jitter) / 8.0;
                        float d = maxDistance * t * t;
                        float stepLength = maxDistance * (2.0 * t + 1.0 / 8.0) / 8.0;
                        float3 q = _Earth2RainEye.xyz + local * d;
                        // 雲の底(目から cloudBase の高さ)より上は雨が無い。底の近くは霞み(低い雲)が濃い。
                        float below = saturate((cloudBase - local.y * d) / 600.0);
                        float density = Earth2RainDensity(q, _Earth2RainVeil.y) * below * precipitation;
                        float ragged = smoothstep(cloudBase - 500.0, cloudBase, local.y * d) * Earth2ValueNoise(q * float3(1.0 / 300.0, 1.0 / 220.0, 1.0 / 300.0));
                        density = saturate(density + ragged * 0.5 * precipitation);
                        float extinction = density * 0.00045 * stepLength;
                        float scatter = 1.0 - exp(-extinction);
                        haze += transmittance * scatter * float3(0.55, 0.6, 0.68);
                        transmittance *= exp(-extinction * 0.6);
                    }
                    // 帯の明るさは、空の明るさに従う(暗い嵐では暗い灰色)。
                    float skyLight = lerp(1.0, 0.45, darkness);
                    color = color * transmittance + haze * skyLight;
                }

                // 3. 閃光: 空 = 全量、地表 = 距離で弱める。青白い色。
                float reach = max(_Earth2StormParams.z, 1.0);
                float weight = sky ? _Earth2StormParams.w : exp(-distanceMeters / reach);
                color += float3(0.55, 0.65, 1.0) * (0.6 * _Earth2StormParams.y * weight);
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
