// EarthToMoonの大気合成(空・空気遠近・地球の縁の光)。不透明描画の後に全画面で1回描きます(EarthToMoonAtmosphere)。
// 深度バッファは写像(Radial)後の空間なので、OmniRadialScreenToPhysicalCameraRelativeで物理距離へ戻してから散乱を積分します。
// 視線方向は写像の前後で同じです。遠方(20km超)で地球へ当たる画素は、深度の量子化を避けるため球との解析交点距離を使います。
// 大気モデルと定数はCommon/E2AtmosphereCommon.hlsl。太陽方向の透過率は透過率LUTから引きます(P6)。
// カメラが大気の中にあるとき、空の画素はSkyView LUTから描きます。大気の外(宇宙)では、地球の縁の細い光を解像するため
// 空の画素もレイマーチします。地表など形状のある画素と雲の手前の空気遠近は、カメラが大気の中にあり200km以内なら
// froxel(Pass 1が毎フレーム生成する32^3の格子)から引き、それ以外は画素ごとに32段のレイマーチです。
Shader "Hidden/Omni/EarthToMoon/AtmosphereComposite"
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
            // 体積雲のレイマーチを含むこのパスはFXCがクラッシュしたため(観測: Lost connection with shader compiler process)、DXCで生成します。
            #pragma use_dxc
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl"

            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2AtmosphereCommon.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2Clouds.hlsl"

            // 診断表示(0=通常、1=視線方向、2=物理距離の対数、3=空の画素判定、4=地球中心から見た上方向との内積、5=SkyView LUTを使った画素、
            // 9=froxelを使わず画素ごとのレイマーチで合成(froxelとの比較用))。Materialへは入れないglobal値です。
            float _AtmDebug;
            // カメラの深度アタッチメント(Radialの写像後深度)。EarthToMoonAtmosphereがパスごとに渡します。
            TEXTURE2D_X_FLOAT(_AtmDepth);
            // 体積雲(半解像度のPass 2が描く): 放射輝度に不透明度を掛けた値と不透明度、不透明度で重み付けした雲までの距離(km)。
            TEXTURE2D(_E2VolumeColor);
            TEXTURE2D(_E2VolumeDepth);
            static const int ViewSteps = 32;

            // 空気遠近のfroxel(P6)。カメラの視錐台を画面32x32、奥行き32段に分け、各点までの散乱光と透過率を1フレームに1回だけ積分します。
            // 32段は256x128のアトラスに8x4枚で並べます。奥行きの段kの距離は 200km*((k+1)/32)^2 で、近いほど細かくなります。
            // カメラが大気の中にあり、200km以内の画素だけがこれを引きます(大気の外や遠い画素は画素ごとのレイマーチのまま)。
            #define E2_FROXEL_SIZE 32
            #define E2_FROXEL_MAX_KM 200.0
            float E2FroxelDistance(int slice)
            {
                float x = (slice + 1.0) / E2_FROXEL_SIZE;
                return E2_FROXEL_MAX_KM * x * x;
            }

            TEXTURE2D(_E2FroxelInscatter);
            TEXTURE2D(_E2FroxelTransmittance);

            void E2FroxelFetch(int slice, float2 local, out float3 light, out float3 transmittance)
            {
                float2 tile = float2(slice % 8, slice / 8);
                float2 atlasUv = (tile * E2_FROXEL_SIZE + local) / float2(8 * E2_FROXEL_SIZE, 4 * E2_FROXEL_SIZE);
                light = SAMPLE_TEXTURE2D_LOD(_E2FroxelInscatter, sampler_LinearClamp, atlasUv, 0).rgb;
                transmittance = SAMPLE_TEXTURE2D_LOD(_E2FroxelTransmittance, sampler_LinearClamp, atlasUv, 0).rgb;
            }

            // 画面uvの画素の、カメラから距離distanceKmまでの散乱光と透過率をfroxelから引きます(奥行きは隣の2段を線形補間、距離0は散乱0・透過1)。
            void E2SampleFroxel(float2 uv, float distanceKm, out float3 light, out float3 transmittance)
            {
                float s = sqrt(saturate(distanceKm / E2_FROXEL_MAX_KM)) * E2_FROXEL_SIZE - 1.0;
                // タイルの境界をまたいで隣のタイルを混ぜないよう、画素中心の範囲に収めます。
                float2 local = clamp(uv * E2_FROXEL_SIZE, 0.5, E2_FROXEL_SIZE - 0.5);
                int s0 = (int)floor(s);
                float f = s - s0;
                float3 l0 = 0;
                float3 t0 = 1;
                if (s0 >= 0)
                {
                    E2FroxelFetch(min(s0, E2_FROXEL_SIZE - 1), local, l0, t0);
                }
                float3 l1, t1;
                E2FroxelFetch(min(s0 + 1, E2_FROXEL_SIZE - 1), local, l1, t1);
                light = lerp(l0, l1, f);
                transmittance = lerp(t0, t1, f);
            }

            // 雲の1層を重ねます。背景の色colorは、カメラから雲までの散乱光Lと透過率Tを使って
            // color*(1-α) + α*(L + T*雲の色) にします(背景側の散乱は元の色に含まれています)。
            void E2ApplyCloudLayer(inout float3 color, float3 origin, float3 direction, float start, float t, float4 cloud, float2 uv, bool froxel)
            {
                if (cloud.a <= 0.001)
                {
                    return;
                }
                float3 light = 0;
                float3 transmittance = 1;
                if (froxel && t <= E2_FROXEL_MAX_KM)
                {
                    E2SampleFroxel(uv, t, light, transmittance);
                }
                else if (t > start)
                {
                    E2IntegrateScattering(origin, direction, start, t, 12, light, transmittance);
                }
                color = color * (1.0 - cloud.a) + cloud.a * (light * _E2AtmSun.w + transmittance * cloud.rgb);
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
                bool froxel = inside && _AtmDebug < 8.5;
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
                        if (!sky && froxel && distanceKm <= E2_FROXEL_MAX_KM)
                        {
                            E2SampleFroxel(uv, distanceKm, light, transmittance);
                        }
                        else
                        {
                            E2IntegrateScattering(origin, direction, start, end, ViewSteps, light, transmittance);
                        }
                        color = scene * transmittance + light * _E2AtmSun.w;
                    }
                }
                // 太陽円盤(視半径約0.27度)。地球に隠れていなければ、カメラから太陽への透過率を掛けて描きます。
                if (sky && mu > 0.99998 && ground.x < 0)
                {
                    color += sunT * _E2AtmSun.w * 4;
                }
                // 雲(P7)。形状のある画素より手前にある殻だけを、奥の層から順に重ねます。
                if (_E2CloudAnchor.w > 0.5)
                {
                    float sceneDistance = 1e9;
                    if (!sky) sceneDistance = distanceKm;
                    if (ground.x > 0) sceneDistance = min(sceneDistance, ground.x);
                    float start = max(top.x, 0);
                    // 主光源の色はカメラ位置の透過率を含むので、それで割って大気の外の太陽の色へ戻します。
                    float3 sunBase = _MainLightColor.rgb / max(sunT, 0.05);
                    float tCumulus = E2ShellDistance(origin, direction, E2_CUMULUS_BASE_KM + E2_CUMULUS_THICKNESS_KM * 0.5);
                    float tCirrus = E2ShellDistance(origin, direction, E2_CIRRUS_BASE_KM);
                    float4 cumulus = 0;
                    float4 cirrus = 0;
                    if (tCumulus > 0 && tCumulus < sceneDistance)
                    {
                        float3 p = origin + direction * tCumulus;
                        float detail = 1.0 - smoothstep(20.0, 80.0, tCumulus);
                        float3 up = normalize(p);
                        float3 ambient = sunBase * 0.22 * saturate(dot(sun, up) + 0.25);
                        // 1画素が数kmを超える距離(約150〜1500km)では、ノイズの閾値で作る塊を、被覆率から作る滑らかな不透明度へ切り替える。
                        float pixelKm = tCumulus * _ScreenSize.w * 1.04; // 縦の画角55度なら 2*tan(27.5度)≈1.04
                        float farMix = smoothstep(150.0, 1500.0, tCumulus);
                        float cumulusDensity = E2CumulusDensity(p, detail);
                        if (farMix > 0.0)
                        {
                            cumulusDensity = lerp(cumulusDensity, E2CumulusFarDensity(p, pixelKm), farMix);
                        }
                        cumulus = E2ShadeCloud(p, direction, cumulusDensity, E2_CUMULUS_THICKNESS_KM, sunBase, ambient);
                        // 体積雲の区域では殻の積雲を消します(同じ雲を二重に描かないため)。
                        cumulus.a *= 1.0 - E2VolumeWeight(p);
                    }
                    float volumeDepth = 0.0;
                    float4 volume = 0.0;
                    if (_E2CloudVolume.x > 0.5)
                    {
                        // 体積雲は半解像度のPass 2が2x2画素のうち最も遠い形状まで積分しているので、補間して読み、形状より奥の雲は重ねません。
                        // 段の縞を隠す画素ごとの揺らぎが網点状に残るので、中心と斜め4点(全解像度の1画素ずつ)で軽くぼかして読みます。
                        float2 blur = _ScreenSize.zw;
                        volume = SAMPLE_TEXTURE2D_LOD(_E2VolumeColor, sampler_LinearClamp, uv, 0) * 0.5;
                        volume += SAMPLE_TEXTURE2D_LOD(_E2VolumeColor, sampler_LinearClamp, uv + float2(-blur.x, -blur.y), 0) * 0.125;
                        volume += SAMPLE_TEXTURE2D_LOD(_E2VolumeColor, sampler_LinearClamp, uv + float2(blur.x, -blur.y), 0) * 0.125;
                        volume += SAMPLE_TEXTURE2D_LOD(_E2VolumeColor, sampler_LinearClamp, uv + float2(-blur.x, blur.y), 0) * 0.125;
                        volume += SAMPLE_TEXTURE2D_LOD(_E2VolumeColor, sampler_LinearClamp, uv + float2(blur.x, blur.y), 0) * 0.125;
                        volumeDepth = SAMPLE_TEXTURE2D_LOD(_E2VolumeDepth, sampler_LinearClamp, uv, 0).r;
                        if (volumeDepth > sceneDistance)
                        {
                            volume = 0.0;
                        }
                    }
                    // 体積雲は放射輝度に不透明度を掛けた値なので、殻と同じ重ね方に合わせて不透明度で割ります。
                    float4 volumeLayer = float4(volume.rgb / max(volume.a, 1e-4), volume.a);
                    if (tCirrus > 0 && tCirrus < sceneDistance)
                    {
                        float3 p = origin + direction * tCirrus;
                        float3 up = normalize(p);
                        float3 ambient = sunBase * 0.3 * saturate(dot(sun, up) + 0.25);
                        cirrus = E2ShadeCloud(p, direction, E2CirrusDensity(p), 0.3, sunBase, ambient);
                    }
                    // 奥の層から重ねます。体積雲と殻の積雲は同じ高さの層なので、巻雲との前後だけを積雲の殻の距離で決めます。
                    if (tCirrus > tCumulus)
                    {
                        E2ApplyCloudLayer(color, origin, direction, start, tCirrus, cirrus, uv, froxel);
                        E2ApplyCloudLayer(color, origin, direction, start, tCumulus, cumulus, uv, froxel);
                        E2ApplyCloudLayer(color, origin, direction, start, volumeDepth, volumeLayer, uv, froxel);
                    }
                    else
                    {
                        E2ApplyCloudLayer(color, origin, direction, start, volumeDepth, volumeLayer, uv, froxel);
                        E2ApplyCloudLayer(color, origin, direction, start, tCumulus, cumulus, uv, froxel);
                        E2ApplyCloudLayer(color, origin, direction, start, tCirrus, cirrus, uv, froxel);
                    }
                }
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "AtmosphereFroxel"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragFroxel
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2AtmosphereCommon.hlsl"

            // 空気遠近のfroxel(P6)。カメラの視錐台を画面32x32、奥行き32段に分け、各点までの散乱光と透過率を1フレームに1回だけ積分します。
            // 32段は256x128のアトラスに8x4枚で並べます。奥行きの段kの距離は 200km*((k+1)/32)^2 で、近いほど細かくなります。
            // カメラが大気の中にあり、200km以内の画素だけがこれを引きます(大気の外や遠い画素は画素ごとのレイマーチのまま)。
            #define E2_FROXEL_SIZE 32
            #define E2_FROXEL_MAX_KM 200.0
            float E2FroxelDistance(int slice)
            {
                float x = (slice + 1.0) / E2_FROXEL_SIZE;
                return E2_FROXEL_MAX_KM * x * x;
            }

            static const int FroxelSteps = 32;

            struct FroxelOutput
            {
                float4 inscatter : SV_Target0;
                float4 transmittance : SV_Target1;
            };

            // アトラスの1画素 = 画面の格子点(uvは合成パスと同じ向き)とひとつの奥行きの段です。カメラからその距離までを積分します。
            FroxelOutput FragFroxel(Varyings input)
            {
                int2 texel = int2(input.positionCS.xy);
                int slice = (texel.y / E2_FROXEL_SIZE) * 8 + texel.x / E2_FROXEL_SIZE;
                float2 uv = (float2(texel % E2_FROXEL_SIZE) + 0.5) / E2_FROXEL_SIZE;
                float3 nearWS = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
                float3 direction = normalize(nearWS - _WorldSpaceCameraPos);
                float3 origin = _E2AtmCamera.xyz;
                float2 top = E2RaySphere(origin, direction, _E2AtmPlanet.y);
                float2 ground = E2RaySphere(origin, direction, _E2AtmPlanet.x);
                float start = max(top.x, 0);
                float end = min(top.y, E2FroxelDistance(slice));
                if (ground.x > 0) end = min(end, ground.x);
                float3 light = 0;
                float3 transmittance = 1;
                if (end > start)
                {
                    E2IntegrateScattering(origin, direction, start, end, FroxelSteps, light, transmittance);
                }
                FroxelOutput o;
                o.inscatter = float4(light, 1);
                o.transmittance = float4(transmittance, 1);
                return o;
            }
            ENDHLSL
        }

        Pass
        {
            Name "AtmosphereVolume"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragVolume
            #pragma target 4.5
            // 体積雲のレイマーチはFXCがクラッシュしたため(観測: Lost connection with shader compiler process)、DXCで生成します。
            #pragma use_dxc
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2AtmosphereCommon.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2Clouds.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2CloudVolume.hlsl"

            TEXTURE2D_X_FLOAT(_AtmDepth);

            struct VolumeOutput
            {
                float4 color : SV_Target0;
                float4 depth : SV_Target1;
            };

            // 全解像度の1画素(uv)の形状までの物理距離(km)。空なら無限遠です。
            float E2SceneDistanceKm(float2 uv)
            {
                float rawDepth = SAMPLE_TEXTURE2D_X(_AtmDepth, sampler_PointClamp, uv).r;
                #if UNITY_REVERSED_Z
                bool sky = rawDepth <= 1e-7;
                #else
                bool sky = rawDepth >= 1 - 1e-7;
                #endif
                if (sky)
                {
                    return 1e9;
                }
                float3 mapped = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP) - _WorldSpaceCameraPos;
                return length(OmniRadialScreenToPhysicalCameraRelative(mapped)) * 0.001;
            }

            // 半解像度の1画素は全解像度の2x2画素に当たります。4画素のうち最も遠い形状までを積分し、合成パスが画素ごとに雲と形状の前後を決めます。
            VolumeOutput FragVolume(Varyings input)
            {
                float2 uv = input.texcoord;
                float3 nearWS = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
                float3 direction = normalize(nearWS - _WorldSpaceCameraPos);
                float3 origin = _E2AtmCamera.xyz;
                float2 texel = _ScreenSize.zw * 0.5;
                float farthest = E2SceneDistanceKm(uv + float2(-texel.x, -texel.y));
                farthest = max(farthest, E2SceneDistanceKm(uv + float2(texel.x, -texel.y)));
                farthest = max(farthest, E2SceneDistanceKm(uv + float2(-texel.x, texel.y)));
                farthest = max(farthest, E2SceneDistanceKm(uv + float2(texel.x, texel.y)));
                float2 ground = E2RaySphere(origin, direction, _E2AtmPlanet.x);
                if (ground.x > 0)
                {
                    farthest = min(farthest, ground.x);
                }
                float3 sun = normalize(_E2AtmSun.xyz);
                // 主光源の色はカメラ位置の透過率を含むので、それで割って大気の外の太陽の色へ戻します(合成パスと同じ)。
                float3 sunBase = _MainLightColor.rgb / max(E2SunTransmittance(origin, sun), 0.05);
                float depthKm;
                VolumeOutput o;
                o.color = E2MarchVolume(origin, direction, farthest, input.positionCS.xy, sunBase, depthKm);
                o.depth = float4(depthKm, 0, 0, 1);
                return o;
            }
            ENDHLSL
        }
    }
}
