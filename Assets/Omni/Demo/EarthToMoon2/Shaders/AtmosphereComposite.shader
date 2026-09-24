// EarthToMoon2の大気合成(空・空気遠近・地球の縁の光)。不透明描画の後に全画面で1回描きます(EarthToMoon2Atmosphere)。
// 深度バッファは写像(Radial)後の空間なので、OmniRadialScreenToPhysicalCameraRelativeで物理距離へ戻してから散乱を積分します。
// 視線方向は写像の前後で同じです。遠方(20km超)で地球へ当たる画素は、深度の量子化を避けるため球との解析交点距離を使います。
// 単位はkm。Rayleigh・Mie・オゾンの単一散乱に、等方的な多重散乱の近似を足します。Mieは晴れた海洋性大気(散乱2e-3/km、吸収0.22e-3/km)です。
Shader "Hidden/Omni/EarthToMoon2/AtmosphereComposite"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "AtmosphereComposite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialScreenSpace.hlsl"

            // xyz: 地球中心から見たカメラ位置(km、Unityワールド軸)
            float4 _AtmCameraPositionKm;
            // xyz: 太陽への方向、w: 太陽の放射照度倍率
            float4 _AtmSun;
            // x: 地表半径(km)、y: 大気上端半径(km)、z: 多重散乱の近似係数、w: 遠方を解析交点へ置き換える距離(km)
            float4 _AtmPlanet;
            // 診断表示(0=通常、1=視線方向、2=物理距離の対数、3=空の画素判定、4=地球中心から見た上方向との内積)。Materialへは入れないglobal値です。
            float _AtmDebug;
            // カメラの深度アタッチメント(Radialの写像後深度)。EarthToMoon2Atmosphereがパスごとに渡します。
            TEXTURE2D_X_FLOAT(_AtmDepth);

            static const float3 RayleighScattering = float3(5.802e-3, 13.558e-3, 33.1e-3);
            static const float MieScattering = 2.0e-3;
            static const float MieAbsorption = 0.22e-3;
            static const float3 OzoneAbsorption = float3(0.650e-3, 1.881e-3, 0.085e-3);
            static const int ViewSteps = 32;
            static const int SunSteps = 6;

            float2 RaySphere(float3 origin, float3 direction, float radius)
            {
                float b = dot(origin, direction);
                float c = dot(origin, origin) - radius * radius;
                float h = b * b - c;
                if (h < 0) return float2(-1, -1);
                h = sqrt(h);
                return float2(-b - h, -b + h);
            }

            void Density(float height, out float rayleigh, out float mie, out float ozone)
            {
                rayleigh = exp(-max(height, 0) / 8.0);
                mie = exp(-max(height, 0) / 1.2);
                ozone = max(0, 1 - abs(height - 25.0) / 15.0);
            }

            float3 Extinction(float height)
            {
                float r, m, o;
                Density(height, r, m, o);
                return RayleighScattering * r + (MieScattering + MieAbsorption) * m + OzoneAbsorption * o;
            }

            // 点pから太陽方向の大気透過率。地球に遮られる場合は0です。
            float3 SunTransmittance(float3 p, float3 sun)
            {
                float2 ground = RaySphere(p, sun, _AtmPlanet.x);
                if (ground.x > 0) return 0;
                float2 top = RaySphere(p, sun, _AtmPlanet.y);
                float length = max(top.y, 0);
                float dt = length / SunSteps;
                float3 depth = 0;
                for (int i = 0; i < SunSteps; i++)
                {
                    float3 q = p + sun * (dt * (i + 0.5));
                    depth += Extinction(sqrt(dot(q, q)) - _AtmPlanet.x) * dt;
                }
                return exp(-depth);
            }

            float HenyeyGreenstein(float mu, float g)
            {
                float g2 = g * g;
                return (1 - g2) / (4 * PI * pow(max(1 + g2 - 2 * g * mu, 1e-4), 1.5));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float3 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                float rawDepth = SAMPLE_TEXTURE2D_X(_AtmDepth, sampler_PointClamp, uv).r;
                #if UNITY_REVERSED_Z
                bool sky = rawDepth <= 1e-7;
                #else
                bool sky = rawDepth >= 1 - 1e-7;
                #endif

                float3 nearWS = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
                float3 direction = normalize(nearWS - _WorldSpaceCameraPos);
                float distanceKm = 1e9;
                if (!sky)
                {
                    float3 mapped = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP) - _WorldSpaceCameraPos;
                    direction = normalize(mapped);
                    distanceKm = length(OmniRadialScreenToPhysicalCameraRelative(mapped)) * 0.001;
                }

                float3 origin = _AtmCameraPositionKm.xyz;
                float3 sun = normalize(_AtmSun.xyz);
                if (_AtmDebug > 0.5 && _AtmDebug < 1.5) return half4(direction * 0.5 + 0.5, 1);
                if (_AtmDebug > 1.5 && _AtmDebug < 2.5) return half4(saturate(log10(max(distanceKm, 1e-4)) / 5 + 0.5).xxx, 1);
                if (_AtmDebug > 2.5 && _AtmDebug < 3.5) return half4(sky ? 1 : 0, sky ? 0 : 1, 0, 1);
                if (_AtmDebug > 3.5 && _AtmDebug < 4.5) return half4(dot(direction, normalize(origin)) * 0.5 + 0.5, 0, 0, 1);
                float mu = dot(direction, sun);
                float2 top = RaySphere(origin, direction, _AtmPlanet.y);
                float2 ground = RaySphere(origin, direction, _AtmPlanet.x);
                if (!sky && distanceKm > _AtmPlanet.w && ground.x > 0)
                {
                    distanceKm = ground.x;
                }

                float3 color = scene;
                if (top.y > 0)
                {
                    float start = max(top.x, 0);
                    float end = top.y;
                    if (ground.x > 0) end = min(end, ground.x);
                    if (!sky) end = min(end, distanceKm);
                    if (end > start)
                    {
                        float dt = (end - start) / ViewSteps;
                        float phaseR = 3.0 / (16.0 * PI) * (1 + mu * mu);
                        float phaseM = HenyeyGreenstein(mu, 0.8);
                        float3 transmittance = 1;
                        float3 light = 0;
                        for (int i = 0; i < ViewSteps; i++)
                        {
                            float t = start + dt * (i + 0.5);
                            float3 p = origin + direction * t;
                            float height = sqrt(dot(p, p)) - _AtmPlanet.x;
                            float r, m, o;
                            Density(height, r, m, o);
                            float3 extinction = RayleighScattering * r + (MieScattering + MieAbsorption) * m + OzoneAbsorption * o;
                            float3 sunT = SunTransmittance(p, sun);
                            float3 single = (RayleighScattering * r * phaseR + MieScattering * m * phaseM) * sunT;
                            // 多重散乱の近似: 散乱した光の一部が等方的に再散乱するとみなします。
                            float3 multiple = (RayleighScattering * r + MieScattering * m) * sunT * (_AtmPlanet.z / (4 * PI));
                            float3 stepT = exp(-extinction * dt);
                            light += transmittance * (single + multiple) * (1 - stepT) / max(extinction, 1e-6);
                            transmittance *= stepT;
                        }
                        color = scene * transmittance + light * _AtmSun.w;
                        if (sky && mu > 0.99998)
                        {
                            color += transmittance * _AtmSun.w * 4;
                        }
                    }
                }
                else if (sky && mu > 0.99998)
                {
                    color += _AtmSun.w * 4;
                }
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
