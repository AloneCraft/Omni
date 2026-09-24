// EarthToMoon2の大気合成(空・空気遠近・地球の縁の光)。不透明描画の後に全画面で1回描きます(EarthToMoon2Atmosphere)。
// 深度バッファは写像(Radial)後の空間なので、OmniRadialScreenToPhysicalCameraRelativeで物理距離へ戻してから散乱を積分します。
// 視線方向は写像の前後で同じです。遠方(20km超)で地球へ当たる画素は、深度の量子化を避けるため球との解析交点距離を使います。
// 大気モデルと定数はCommon/E2AtmosphereCommon.hlsl。太陽方向の透過率は透過率LUTから引きます(P6)。
// カメラが大気の中にあるとき、空の画素はSkyView LUTから描きます。大気の外(宇宙)では、地球の縁の細い光を解像するため
// 空の画素もレイマーチします。地表など形状のある画素の空気遠近は、画素ごとに32段のレイマーチです。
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

            #include "Assets/Omni/Demo/EarthToMoon2/Shaders/Common/E2AtmosphereCommon.hlsl"

            // 診断表示(0=通常、1=視線方向、2=物理距離の対数、3=空の画素判定、4=地球中心から見た上方向との内積、5=SkyView LUTを使った画素)。Materialへは入れないglobal値です。
            float _AtmDebug;
            // カメラの深度アタッチメント(Radialの写像後深度)。EarthToMoon2Atmosphereがパスごとに渡します。
            TEXTURE2D_X_FLOAT(_AtmDepth);
            static const int ViewSteps = 32;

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

                float3 origin = _E2AtmCamera.xyz;
                float3 sun = normalize(_E2AtmSun.xyz);
                if (_AtmDebug > 0.5 && _AtmDebug < 1.5) return half4(direction * 0.5 + 0.5, 1);
                if (_AtmDebug > 1.5 && _AtmDebug < 2.5) return half4(saturate(log10(max(distanceKm, 1e-4)) / 5 + 0.5).xxx, 1);
                if (_AtmDebug > 2.5 && _AtmDebug < 3.5) return half4(sky ? 1 : 0, sky ? 0 : 1, 0, 1);
                if (_AtmDebug > 3.5 && _AtmDebug < 4.5) return half4(dot(direction, normalize(origin)) * 0.5 + 0.5, 0, 0, 1);
                float mu = dot(direction, sun);
                float2 top = E2RaySphere(origin, direction, _E2AtmPlanet.y);
                float2 ground = E2RaySphere(origin, direction, _E2AtmPlanet.x);
                if (!sky && distanceKm > _E2AtmPlanet.w && ground.x > 0)
                {
                    distanceKm = ground.x;
                }
                bool inside = length(origin) < _E2AtmPlanet.y;
                if (_AtmDebug > 4.5 && _AtmDebug < 5.5) return half4((float)(sky && inside), 0, 0, 1);

                float3 color = scene;
                float3 sunT = E2SunTransmittance(origin, sun);
                if (sky && inside)
                {
                    // 大気の中から見た空はSkyView LUT(カメラ位置で毎フレーム生成)から引きます。
                    // 背景(星空)は視線方向の大気上端までの透過率で減衰させます(透過率LUTは向きを問わず使えます)。
                    color = scene * E2SunTransmittance(origin, direction) + E2SampleSkyView(direction) * _E2AtmSun.w;
                }
                else if (top.y > 0)
                {
                    float start = max(top.x, 0);
                    float end = top.y;
                    if (ground.x > 0) end = min(end, ground.x);
                    if (!sky) end = min(end, distanceKm);
                    if (end > start)
                    {
                        float3 light, transmittance;
                        E2IntegrateScattering(origin, direction, start, end, ViewSteps, light, transmittance);
                        color = scene * transmittance + light * _E2AtmSun.w;
                    }
                }
                // 太陽円盤(視半径約0.27度)。地球に隠れていなければ、カメラから太陽への透過率を掛けて描きます。
                if (sky && mu > 0.99998 && ground.x < 0)
                {
                    color += sunT * _E2AtmSun.w * 4;
                }
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
