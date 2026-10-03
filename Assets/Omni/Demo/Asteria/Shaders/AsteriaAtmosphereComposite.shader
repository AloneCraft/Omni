// アステリアの大気合成（空・空気遠近・惑星の縁の光・雲）。不透明描画の後に全画面で 1 回描きます（AsteriaAtmosphere）。
// EarthToMoon の AtmosphereComposite.shader の複製で、体積雲・診断表示・太陽円盤（空のスカイボックスが描く）を除き、
// 雲を手続きの殻（Common/AsteriaClouds.hlsl）にしました。
// 深度バッファは写像（Radial）後の空間なので、OmniRadialScreenToPhysicalCameraRelative で物理距離へ戻してから散乱を積分します。
// 視線方向は写像の前後で同じです。遠方で惑星へ当たる画素は、深度の量子化を避けるため球との解析交点距離を使います。
// カメラが大気の中にあるとき、空の画素は SkyView LUT から描きます。大気の外では、惑星の縁の細い光を解像するため空の画素もレイマーチします。
// 形状のある画素の空気遠近は、カメラが大気の中にあり 200 km 以内なら froxel（Pass 1）から引き、それ以外は画素ごとに 32 段のレイマーチです。
Shader "Hidden/Omni/Asteria/AtmosphereComposite"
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

            #include "Assets/Omni/Demo/Asteria/Shaders/Common/AsteriaAtmosphere.hlsl"
            #include "Assets/Omni/Demo/Asteria/Shaders/Common/AsteriaClouds.hlsl"

            // カメラの深度アタッチメント（Radial の写像後深度）。AsteriaAtmosphere がパスごとに渡します。
            TEXTURE2D_X_FLOAT(_AtmDepth);
            // 主星の色（最大成分 1）と露出。地表・構造物と同じ値（AsteriaShading が書く）で、雲の明るさに使います。
            float4 _AsteriaSunColor;
            float4 _AsteriaSunDirection;
            // z = 環境光の強さ（地表と同じ値。夜の雲が完全な黒にならないように雲にも足す）
            float4 _AsteriaParams;
            static const int ViewSteps = 32;

            #define ASTERIA_ATM_FROXEL_SIZE 32
            #define ASTERIA_ATM_FROXEL_MAX_KM 200.0
            TEXTURE2D(_AsteriaAtmFroxelInscatter);
            TEXTURE2D(_AsteriaAtmFroxelTransmittance);

            void AsteriaAtmFroxelFetch(int slice, float2 local, out float3 light, out float3 transmittance)
            {
                float2 tile = float2(slice % 8, slice / 8);
                float2 atlasUv = (tile * ASTERIA_ATM_FROXEL_SIZE + local) / float2(8 * ASTERIA_ATM_FROXEL_SIZE, 4 * ASTERIA_ATM_FROXEL_SIZE);
                light = SAMPLE_TEXTURE2D_LOD(_AsteriaAtmFroxelInscatter, sampler_LinearClamp, atlasUv, 0).rgb;
                transmittance = SAMPLE_TEXTURE2D_LOD(_AsteriaAtmFroxelTransmittance, sampler_LinearClamp, atlasUv, 0).rgb;
            }

            // 画面 uv の画素の、カメラから距離 distanceKm までの散乱光と透過率を froxel から引きます（奥行きは隣の 2 段を線形補間）。
            void AsteriaAtmSampleFroxel(float2 uv, float distanceKm, out float3 light, out float3 transmittance)
            {
                float s = sqrt(saturate(distanceKm / ASTERIA_ATM_FROXEL_MAX_KM)) * ASTERIA_ATM_FROXEL_SIZE - 1.0;
                float2 local = clamp(uv * ASTERIA_ATM_FROXEL_SIZE, 0.5, ASTERIA_ATM_FROXEL_SIZE - 0.5);
                int s0 = (int)floor(s);
                float f = s - s0;
                float3 l0 = 0;
                float3 t0 = 1;
                if (s0 >= 0)
                {
                    AsteriaAtmFroxelFetch(min(s0, ASTERIA_ATM_FROXEL_SIZE - 1), local, l0, t0);
                }
                float3 l1, t1;
                AsteriaAtmFroxelFetch(min(s0 + 1, ASTERIA_ATM_FROXEL_SIZE - 1), local, l1, t1);
                light = lerp(l0, l1, f);
                transmittance = lerp(t0, t1, f);
            }

            // 雲の 1 層を重ねます。背景の色 color は、カメラから雲までの散乱光 L と透過率 T を使って
            // color*(1-α) + α*(L + T*雲の色) にします（背景側の散乱は元の色に含まれています）。
            void AsteriaAtmApplyCloudLayer(inout float3 color, float3 origin, float3 direction, float start, float t, float4 cloud, float2 uv, bool froxel)
            {
                if (cloud.a <= 0.001)
                {
                    return;
                }
                float3 light = 0;
                float3 transmittance = 1;
                if (froxel && t <= ASTERIA_ATM_FROXEL_MAX_KM)
                {
                    AsteriaAtmSampleFroxel(uv, t, light, transmittance);
                }
                else if (t > start)
                {
                    AsteriaAtmIntegrateScattering(origin, direction, start, t, 12, light, transmittance);
                }
                color = color * (1.0 - cloud.a) + cloud.a * (light * _AsteriaAtmSun.w + transmittance * cloud.rgb);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float3 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                if (_AsteriaAtmCamera.w < 0.5)
                {
                    return half4(scene, 1);
                }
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
                // 1 画素の角度（雲の細部を画素の大きさで平均へ置き換えるため）。
                float pixelAngle = max(length(ddx(direction)), length(ddy(direction)));

                float3 origin = _AsteriaAtmCamera.xyz;
                float3 sun = normalize(_AsteriaAtmSun.xyz);
                float2 top = AsteriaAtmRaySphere(origin, direction, _AsteriaAtmPlanet.y);
                float2 ground = AsteriaAtmRaySphere(origin, direction, _AsteriaAtmPlanet.x);
                if (!sky && distanceKm > _AsteriaAtmPlanet.w && ground.x > 0)
                {
                    distanceKm = ground.x;
                }
                bool inside = length(origin) < _AsteriaAtmPlanet.y;
                bool froxel = inside;

                float3 color = scene;
                if (sky && inside)
                {
                    // 大気の中から見た空は SkyView LUT から引き、背景（星空と主星）は大気上端までの透過率で減衰させます。
                    // 明るい空の下では、星や銀河の帯のような暗い背景は見えません（空の輝度 0.033 で消え、夕暮れには見える）。
                    // 主星の円盤のような明るい背景はそのまま残します（露出の仕組みが入るまでの近似）。
                    float3 background = scene * AsteriaAtmSunTransmittance(origin, direction);
                    float3 skyLight = AsteriaAtmSampleSkyView(direction) * _AsteriaAtmSun.w;
                    float skyLuminance = dot(skyLight, float3(0.2126, 0.7152, 0.0722));
                    float backgroundLuminance = dot(background, float3(0.2126, 0.7152, 0.0722));
                    float visibility = backgroundLuminance > 5.0 ? 1.0 : saturate(1.0 - skyLuminance * 30.0);
                    color = background * visibility + skyLight;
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
                        if (!sky && froxel && distanceKm <= ASTERIA_ATM_FROXEL_MAX_KM)
                        {
                            AsteriaAtmSampleFroxel(uv, distanceKm, light, transmittance);
                        }
                        else
                        {
                            AsteriaAtmIntegrateScattering(origin, direction, start, end, ViewSteps, light, transmittance);
                        }
                        color = scene * transmittance + light * _AsteriaAtmSun.w;
                    }
                }
                // 雲。形状のある画素より手前にある殻だけを、奥の層から順に重ねます。
                if (_AsteriaAtmClouds.x > 0.5)
                {
                    float sceneDistance = 1e9;
                    if (!sky) sceneDistance = distanceKm;
                    if (ground.x > 0) sceneDistance = min(sceneDistance, ground.x);
                    float start = max(top.x, 0);
                    // 大気の外の主星の色（地表と同じ単位: 白い面に真上から当たると 1）。
                    float3 sunBase = _AsteriaSunColor.rgb * _AsteriaSunDirection.w;
                    float cumulusHeight = _AsteriaAtmClouds.z + ASTERIA_ATM_CUMULUS_THICKNESS_KM * 0.5;
                    float tCumulus = AsteriaAtmShellDistance(origin, direction, cumulusHeight);
                    float tCirrus = AsteriaAtmShellDistance(origin, direction, _AsteriaAtmClouds.w);
                    float4 cumulus = 0;
                    float4 cirrus = 0;
                    if (tCumulus > 0 && tCumulus < sceneDistance)
                    {
                        float3 p = origin + direction * tCumulus;
                        float3 up = normalize(p);
                        float3 ambient = sunBase * (0.22 * saturate(dot(sun, up) + 0.25) + _AsteriaParams.z);
                        float footprint = tCumulus * pixelAngle / max(abs(dot(direction, up)), 0.1);
                        cumulus = AsteriaAtmShadeCloud(p, direction, AsteriaCumulusDensity(p, footprint), ASTERIA_ATM_CUMULUS_THICKNESS_KM, sunBase, ambient);
                    }
                    if (tCirrus > 0 && tCirrus < sceneDistance)
                    {
                        float3 p = origin + direction * tCirrus;
                        float3 up = normalize(p);
                        float3 ambient = sunBase * (0.3 * saturate(dot(sun, up) + 0.25) + _AsteriaParams.z);
                        float footprint = tCirrus * pixelAngle / max(abs(dot(direction, up)), 0.1);
                        cirrus = AsteriaAtmShadeCloud(p, direction, AsteriaCirrusDensity(p, footprint), 0.3, sunBase, ambient);
                    }
                    if (tCirrus > tCumulus)
                    {
                        AsteriaAtmApplyCloudLayer(color, origin, direction, start, tCirrus, cirrus, uv, froxel);
                        AsteriaAtmApplyCloudLayer(color, origin, direction, start, tCumulus, cumulus, uv, froxel);
                    }
                    else
                    {
                        AsteriaAtmApplyCloudLayer(color, origin, direction, start, tCumulus, cumulus, uv, froxel);
                        AsteriaAtmApplyCloudLayer(color, origin, direction, start, tCirrus, cirrus, uv, froxel);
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
            #include "Assets/Omni/Demo/Asteria/Shaders/Common/AsteriaAtmosphere.hlsl"

            // 空気遠近の froxel。カメラの視錐台を画面 32x32、奥行き 32 段に分け、各点までの散乱光と透過率を 1 フレームに 1 回だけ積分します。
            // 32 段は 256x128 のアトラスに 8x4 枚で並べます。奥行きの段 k の距離は 200km*((k+1)/32)^2 で、近いほど細かくなります。
            #define ASTERIA_ATM_FROXEL_SIZE 32
            #define ASTERIA_ATM_FROXEL_MAX_KM 200.0
            float AsteriaAtmFroxelDistance(int slice)
            {
                float x = (slice + 1.0) / ASTERIA_ATM_FROXEL_SIZE;
                return ASTERIA_ATM_FROXEL_MAX_KM * x * x;
            }

            static const int FroxelSteps = 32;

            struct FroxelOutput
            {
                float4 inscatter : SV_Target0;
                float4 transmittance : SV_Target1;
            };

            FroxelOutput FragFroxel(Varyings input)
            {
                int2 texel = int2(input.positionCS.xy);
                int slice = (texel.y / ASTERIA_ATM_FROXEL_SIZE) * 8 + texel.x / ASTERIA_ATM_FROXEL_SIZE;
                float2 uv = (float2(texel % ASTERIA_ATM_FROXEL_SIZE) + 0.5) / ASTERIA_ATM_FROXEL_SIZE;
                float3 nearWS = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
                float3 direction = normalize(nearWS - _WorldSpaceCameraPos);
                float3 origin = _AsteriaAtmCamera.xyz;
                float2 top = AsteriaAtmRaySphere(origin, direction, _AsteriaAtmPlanet.y);
                float2 ground = AsteriaAtmRaySphere(origin, direction, _AsteriaAtmPlanet.x);
                float start = max(top.x, 0);
                float end = min(top.y, AsteriaAtmFroxelDistance(slice));
                if (ground.x > 0) end = min(end, ground.x);
                float3 light = 0;
                float3 transmittance = 1;
                if (end > start)
                {
                    AsteriaAtmIntegrateScattering(origin, direction, start, end, FroxelSteps, light, transmittance);
                }
                FroxelOutput o;
                o.inscatter = float4(light, 1);
                o.transmittance = float4(transmittance, 1);
                return o;
            }
            ENDHLSL
        }
    }
}
