// EarthToMoonの地球を、VG(Virtual Geometry)の地形(PlanetHeightTerrainSource)で描くシェーダー(Omni/EarthToMoon/EarthTerrainVG)。
// EarthSurfaceLitからPlanetSurfaceの分割LOD専用の層(SurfaceMorph)を外した版で、昼・夜・雲・陸海の反射・島・波・大気との合成は同じ。
// 物体空間はCellの原点からの差で、頂点の法線は起伏のある地面の法線。UV(地球の画像)は、Cellの原点の方向と物体空間の位置から画素ごとに求めます。
// .vgshader(EarthTerrainVG.vgshader)が、ForwardLit・DepthOnly・DepthNormals・ShadowCasterをVG用のpassへ複製します。
Shader "Omni/EarthToMoon/EarthTerrainVG"
{
    Properties
    {
        [MainTexture] _BaseMap("Day Albedo", 2D) = "white" {}
        [NoScaleOffset] _NightMap("Night Lights", 2D) = "black" {}
        [NoScaleOffset] _LandMask("Land Mask", 2D) = "black" {}
        [NoScaleOffset] _CloudMap("Cloud Coverage", 2D) = "black" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _NightIntensity("Night Intensity", Float) = 1.5
        _OceanSmoothness("Ocean Smoothness", Range(0, 1)) = 0.86
        _LandSmoothness("Land Smoothness", Range(0, 1)) = 0.18
        _CloudOpacity("Cloud Opacity", Range(0, 1)) = 0.85
        [NoScaleOffset] _IslandAlbedo("Island Albedo (far)", 2D) = "black" {}
        [NoScaleOffset] _IslandMask("Island Mask", 2D) = "black" {}
        [NoScaleOffset] _IslandHeight("Island Height", 2D) = "black" {}
        [NoScaleOffset] _IslandDetailAlbedo("Island Detail Albedo", 2DArray) = "" {}
        [NoScaleOffset] _IslandDetailSurface("Island Detail Surface", 2DArray) = "" {}
        _IslandMean0("Island Layer Mean 0 (rgb, w=tile m)", Vector) = (0.5, 0.5, 0.5, 2)
        _IslandMean1("Island Layer Mean 1", Vector) = (0.5, 0.5, 0.5, 2)
        _IslandMean2("Island Layer Mean 2", Vector) = (0.5, 0.5, 0.5, 2)
        _IslandMean3("Island Layer Mean 3", Vector) = (0.5, 0.5, 0.5, 2)
        _IslandMean4("Island Layer Mean 4", Vector) = (0.5, 0.5, 0.5, 2)
        _IslandMean5("Island Layer Mean 5", Vector) = (0.5, 0.5, 0.5, 2)
        _IslandOcean("Island Deep Water", Vector) = (0.002, 0.005, 0.02, 0)
        _IslandParams("Island Params (half extent, height min, height range, detail fade m)", Vector) = (5120, -200, 1200, 600)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
        _Metallic("Metallic", Range(0.0, 1.0)) = 0
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _Surface("__surface", Float) = 0.0
        [HideInInspector] _Cull("__cull", Float) = 2.0
        [HideInInspector] _ZWrite("__zw", Float) = 1.0
        [HideInInspector] _ReceiveShadows("Receive Shadows", Float) = 1.0
        [HideInInspector] _QueueOffset("Queue Offset", Float) = 0.0

        // Radial ワープ用プロパティ(MaterialPropertyBlockで上書きされる)。宣言が無いとMPBの上書きが無視されます。
        [HideInInspector] _RadialGlobal_RadialScale("_RadialGlobal_RadialScale", Float) = 1
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 2
        [HideInInspector] _RadialGlobal_LinearRadius("_RadialGlobal_LinearRadius", Float) = 10
        [HideInInspector] _RadialGlobal_Log2ViewScale("_RadialGlobal_Log2ViewScale", Float) = 0
        [HideInInspector] _RadialGlobal_EyeRelative("_RadialGlobal_EyeRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("_RadialGlobal_EyeRelativeExponent", Float) = 0
        [HideInInspector] _RadialGlobal_ViewRow0("_RadialGlobal_ViewRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow1("_RadialGlobal_ViewRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow2("_RadialGlobal_ViewRow2", Vector) = (0, 0, -1, 0)
        [HideInInspector] _RadialGlobal_UseRadialTransform("_RadialGlobal_UseRadialTransform", Float) = 0
        [HideInInspector] _RadialGlobal_RadialTransformRelative("_RadialGlobal_RadialTransformRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformExponents("_RadialGlobal_RadialTransformExponents", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0("_RadialGlobal_RadialTransformBasisRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1("_RadialGlobal_RadialTransformBasisRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2("_RadialGlobal_RadialTransformBasisRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0("_RadialGlobal_RadialTransformNormalRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1("_RadialGlobal_RadialTransformNormalRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2("_RadialGlobal_RadialTransformNormalRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_UseRigidAnchor("_RadialGlobal_UseRigidAnchor", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "UniversalMaterialType" = "Lit"
            "OmniRadial" = "True"
        }

        // ── Forward Lit Pass ──
        Pass
        {
            Name "ForwardLit"
            // GBufferに物理照明位置を保存しないため、Forward照明だけを使います。
            Tags { "LightMode" = "UniversalForwardOnly" }

            Cull Back
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment
            #pragma target 4.5

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2DepthInvariance.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl"

            TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);
            TEXTURE2D(_NightMap);  SAMPLER(sampler_NightMap);
            TEXTURE2D(_LandMask);  SAMPLER(sampler_LandMask);
            TEXTURE2D(_CloudMap);  SAMPLER(sampler_CloudMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float  _NightIntensity;
                float  _OceanSmoothness;
                float  _LandSmoothness;
                float  _CloudOpacity;
                float  _Cutoff;
                float  _Metallic;
                float  _Smoothness;
                float4 _IslandMean0;
                float4 _IslandMean1;
                float4 _IslandMean2;
                float4 _IslandMean3;
                float4 _IslandMean4;
                float4 _IslandMean5;
                float4 _IslandOcean;
                float4 _IslandParams;
            CBUFFER_END

            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2IslandSurface.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2AtmosphereCommon.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2Clouds.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2Ocean.hlsl"

// VGがCellごとにMaterialPropertyBlockで書く値(PlanetLayerSource.WriteCellProperties)。xyz = Cellの原点の外向きの単位方向(地球の局所)、w = 地球の中心からの距離。
            float4 _PlanetCellUp;

            // 地球の画像のUV(equirect。u = atan2(x, y) / 2π + 0.5、v = asin(z) / π + 0.5。地球の局所は+Zが北極、+Yが経度0)を方向から求めます。
            // 経度の継ぎ目(uが1から0へ跳ぶ所)でミップが最も粗くならないよう、継ぎ目を反対側へ移したuと比べて画面上の変化が小さい方を使います。
            float2 E2EarthUvFromDirection(float3 direction)
            {
                float u = atan2(direction.x, direction.y) / (2.0 * PI) + 0.5;
                float v = asin(clamp(direction.z, -1.0, 1.0)) / PI + 0.5;
                float wrapped = frac(u + 0.5) - 0.5;
                return float2(fwidth(u) <= fwidth(wrapped) + 1e-6 ? u : wrapped, v);
            }

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 trueWS     : TEXCOORD2;
                float3 logicalViewDirectionWS : TEXCOORD3;
                float4 positionOS : TEXCOORD4;
                float3 shadowWS   : TEXCOORD5;
                float3 cellOS     : TEXCOORD6;
            };

            Varyings LitPassVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionOS = input.positionOS.xyz;
                output.trueWS = TransformObjectToWorld(positionOS);
                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
                    // 照明へはJacobian変形後ではなく、元のLogical/World基底を渡します。
                    output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
                    output.logicalViewDirectionWS = OmniGetLogicalViewDirection(positionOS);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(positionOS);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                    output.logicalViewDirectionWS = GetWorldSpaceNormalizeViewDir(output.trueWS);
                }
                output.shadowWS = OmniRadialObjectToLogicalCameraRelative(positionOS);
                output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
                output.normalWS *= output.positionOS.w;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.cellOS = positionOS;
                return output;
            }

            void LitPassFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                input.cellOS = input.positionOS.xyz / max(input.positionOS.w, 1.0e-30f);
                input.trueWS = OmniRadialReconstructPhysicalWorldPosition(input.positionOS);
                input.shadowWS = OmniRadialObjectToLogicalCameraRelative(input.cellOS);
                input.logicalViewDirectionWS = OmniRadialUsesLogicalTransform()
                    ? OmniRadialReconstructLogicalViewDirection(input.positionOS)
                    : GetWorldSpaceNormalizeViewDir(input.trueWS);
                input.normalWS /= max(input.positionOS.w, 1.0e-30f);
                float3 cellDirection = normalize(_PlanetCellUp.xyz * _PlanetCellUp.w + input.cellOS);
                float2 uv = E2EarthUvFromDirection(cellDirection);
                half3 day = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb * _BaseColor.rgb;
                half land = SAMPLE_TEXTURE2D(_LandMask, sampler_LandMask, uv).r;
                half cloud = SAMPLE_TEXTURE2D(_CloudMap, sampler_CloudMap, uv).r * _CloudOpacity;
                half3 normalWS = normalize(input.normalWS);
                half smoothness = lerp(_OceanSmoothness, _LandSmoothness, land);

                // Radial無効時のshadowWSは絶対world位置なので、カメラ相対へ直します。
                float3 relative = input.shadowWS;
                if (!OmniRadialUsesAnyTransform())
                {
                    relative -= _WorldSpaceCameraPos;
                }
                // 地上アンカーの島(焼き込みと近景レイヤー)。島の外ではweight=0で何も変えません。
                E2IslandSurface island = E2EvaluateIsland(relative, normalWS);
                day = lerp(day, island.albedo, island.weight);
                land = lerp(land, island.land, island.weight);
                smoothness = lerp(smoothness, island.smoothness, island.weight);
                normalWS = normalize(lerp(normalWS, island.normalWS, island.weight));

                // 海面(E2Ocean.hlsl)。水の画素だけ、波の法線・粗さ・泡で塗り替えます。形状は海抜0のままです。
                half water = saturate(1.0 - land);
                half3 geometricNormal = normalize(input.normalWS);
                half3 upWS = geometricNormal;
                float shelter = 1.0 - smoothstep(-12.0, -4.0, island.ground) * saturate(island.weight * 2.0);
                E2OceanSurface ocean = E2EvaluateOcean(island.position, island.footprint, island.valid > 0.5, shelter, geometricNormal, _Time.y);
                float foam = 0.0;
                if (island.valid > 0.5)
                {
                    float outer = 0.0;
                    if (island.mask.a > 0.4 && island.ground > -1.5)
                    {
                        outer = E2OuterReef(island.position);
                    }
                    foam = saturate(ocean.foam + E2ShoreFoam(island.position, island.ground, island.mask.a, outer, island.footprint, _Time.y));
                }
                foam *= water;
                normalWS = normalize(lerp(normalWS, ocean.normalWS, water * (1.0 - foam)));
                smoothness = lerp(smoothness, ocean.smoothness, water);
                day = lerp(day, half3(0.8, 0.82, 0.84), foam);
                smoothness = lerp(smoothness, 0.25, foam);

                // 雲は反射率の高い拡散面として表面へ合成します(雲の立体殻は大気段階で重ねます)。
                // 近くの地表に貼った雲は地面の模様に見えるため、画素までの距離15〜60kmで消します。
                cloud *= smoothstep(15000.0, 60000.0, length(relative));
                // 大気合成が雲の殻(P7)を描くカメラでは、地表に貼った雲は描きません(二重になるため)。
                bool cloudShells = _E2CloudAnchor.w > 0.5 && _E2AtmCamera.w > 0.5;
                if (cloudShells)
                {
                    cloud = 0;
                }
                half3 albedo = lerp(day, half3(0.92, 0.93, 0.95), cloud);
                smoothness = lerp(smoothness, 0.05, cloud);

                // 夜の街明かりは、主光源の昼夜境界より夜側でだけ発光させます。
                Light mainLight = GetMainLight();
                half sunCosine = dot(normalWS, mainLight.direction);
                half night = smoothstep(0.08h, -0.12h, sunCosine) * (1 - cloud * 0.8h);
                half3 emission = SAMPLE_TEXTURE2D(_NightMap, sampler_NightMap, uv).rgb * _NightIntensity * night;
                // 空の映り込み。Skyboxは星空なので、水面のフレネル反射に空(SkyView LUT、大気合成と同じ単位)を足します。
                // Main Camera以外(Scene Viewなど)はLUTの基準位置がないため、太陽高度からの近似色を使います。
                {
                    float3 view = normalize(input.logicalViewDirectionWS);
                    float3 reflected = reflect(-view, normalWS);
                    float fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(normalWS, view)), 5.0);
                    float3 sky = E2OceanSkyApprox(reflected, upWS, mainLight.direction, mainLight.color);
                    if (_E2AtmCamera.w > 0.5)
                    {
                        sky = E2SampleSkyView(reflected) * _E2AtmSun.w;
                    }
                    emission += sky * fresnel * water * (1.0 - foam) * (1.0 - cloud);
                }

                InputData inputData = (InputData)0;
                // Mappedはラスタ専用です。PBRの位置・視線方向・影は物理/Logical空間を使います。
                inputData.positionWS = input.trueWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = normalize(input.logicalViewDirectionWS);
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                // 画面空間の影(URP の Screen Space Shadows、Omni の仮想シャドウマップ)は、ラスタの画素の位置で引きます。
                // 物理座標をカメラの行列で投影すると、Radial の写像後の画素とずれます。
                inputData.shadowCoord = float4(GetNormalizedScreenSpaceUV(input.positionCS), input.positionCS.z, 1.0);
            #else
                inputData.shadowCoord = TransformWorldToShadowCoord(input.shadowWS);
            #endif
                inputData.bakedGI = SAMPLE_GI(float2(0, 0), half3(0, 0, 0), normalWS);
                // Forward+のクラスタ検索はスクリーン空間タイル座標を使います。
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = _Metallic;
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = half3(0, 0, 1);
                surfaceData.occlusion = 1;
                surfaceData.emission = emission;
                surfaceData.alpha = 1;

                outputColor = UniversalFragmentPBR(inputData, surfaceData);
                // 雲の影。太陽方向の積雲の密度から求め、発光(夜の街明かり)以外の反射光を暗くします。
                if (cloudShells)
                {
                    float shadow = E2CloudShadow(_E2AtmCamera.xyz + relative * 0.001);
                    outputColor.rgb = (outputColor.rgb - emission) * shadow + emission;
                }
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Shadow Caster Pass ──(Radial投影せず物理空間のまま)
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowCasterVertex
            #pragma fragment ShadowCasterFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float  _NightIntensity;
                float  _OceanSmoothness;
                float  _LandSmoothness;
                float  _CloudOpacity;
                float  _Cutoff;
                float  _Metallic;
                float  _Smoothness;
                float4 _IslandMean0;
                float4 _IslandMean1;
                float4 _IslandMean2;
                float4 _IslandMean3;
                float4 _IslandMean4;
                float4 _IslandMean5;
                float4 _IslandOcean;
                float4 _IslandParams;
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
            };

            Varyings ShadowCasterVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionWS = OmniRadialObjectToLogicalCameraRelative(input.positionOS.xyz);
                float3 normalWS = OmniRadialUsesLogicalTransform()
                    ? OmniRadialObjectToLogicalNormal(input.normalOS)
                    : TransformObjectToWorldNormal(input.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                output.positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                output.positionCS = ApplyShadowClamping(output.positionCS);
                return output;
            }

            half4 ShadowCasterFragment(Varyings input) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return 0;
            }
            ENDHLSL
        }

        // ── Depth Only Pass ──
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2DepthInvariance.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float  _NightIntensity;
                float  _OceanSmoothness;
                float  _LandSmoothness;
                float  _CloudOpacity;
                float  _Cutoff;
                float  _Metallic;
                float  _Smoothness;
                float4 _IslandMean0;
                float4 _IslandMean1;
                float4 _IslandMean2;
                float4 _IslandMean3;
                float4 _IslandMean4;
                float4 _IslandMean5;
                float4 _IslandOcean;
                float4 _IslandParams;
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float4 positionOS : TEXCOORD0;
            };

            Varyings DepthOnlyVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = OmniRadialInvariantLogicalClip(input.positionOS.xyz);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(input.positionOS.xyz);
                }
                output.positionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);
                return output;
            }

            void DepthOnlyFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                outputColor = input.positionCS.z;
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Depth Normals Pass ──(深度と同じラスタ空間の法線)
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }

            ZWrite On

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/EarthToMoon/Shaders/Common/E2DepthInvariance.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float  _NightIntensity;
                float  _OceanSmoothness;
                float  _LandSmoothness;
                float  _CloudOpacity;
                float  _Cutoff;
                float  _Metallic;
                float  _Smoothness;
                float4 _IslandMean0;
                float4 _IslandMean1;
                float4 _IslandMean2;
                float4 _IslandMean3;
                float4 _IslandMean4;
                float4 _IslandMean5;
                float4 _IslandOcean;
                float4 _IslandParams;
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float4 positionOS : TEXCOORD1;
            };

            Varyings DepthNormalsVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                if (OmniRadialUsesLogicalTransform())
                {
                    RadialMapSample sample = OmniRadialObjectSample(input.positionOS.xyz);
                    output.positionCS = OmniRadialInvariantLogicalClip(input.positionOS.xyz);
                    output.normalWS = OmniRadialObjectToMappedNormal(input.positionOS.xyz, input.normalOS, sample);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(input.positionOS.xyz);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                }
                output.positionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);
                output.normalWS *= output.positionOS.w;
                return output;
            }

            void DepthNormalsFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                input.normalWS /= max(input.positionOS.w, 1.0e-30f);
                outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Scene View 選択(Picking / SceneSelectionPass) ── 製品の RadialPickingPass.hlsl(可視描画と同じ camera-relative Radial 投影)。
        Pass
        {
            Name "ScenePickingPass"
            Tags { "LightMode" = "Picking" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "SceneSelectionPass"
            Tags { "LightMode" = "SceneSelectionPass" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingSelectionFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
