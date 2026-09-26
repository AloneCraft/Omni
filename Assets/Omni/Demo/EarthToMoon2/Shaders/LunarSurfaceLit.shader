// EarthToMoon2の月面(P9 E1)。EarthToMoonのProceduralSurface.shader(Omni/PlanetSurface/ProceduralLit)の複製で、原本は変更しません。
// パス構造・Radial契約・PlanetSurfaceの詳細(SurfaceDetail/SurfaceMorph)は原本と同じです。ForwardLitにだけ、
// Common/E2LunarSurface.hlslの近景の詳細層(輝度比・法線・微小な自己影)と、主光源のLunar-Lambert・衝効果を加えます。
// 間接光は原本のように一律に抑えず、EarthToMoon2PhaseLightingが月面の照り返しから作る環境光(SH)をそのまま使います。
Shader "Omni/EarthToMoon2/LunarSurfaceLit"
{
    Properties
    {
        [HideInInspector] _SurfaceMorphEnabled("Surface Morph Enabled", Float) = 1
        [NoScaleOffset] _SurfaceNormalAtlas("Surface Normal Atlas", 2DArray) = "" {}
        [HideInInspector] _SurfaceMicroSeed("Surface Micro Seed", Float) = 1
        [HideInInspector] _SurfaceMicroStrength("Surface Micro Strength", Float) = 0.035
        // 岩の複製材質だけ1(PlanetSurfaceLod.RockMaterialFlagProperty)。
        [HideInInspector] _E2LunarRock("Lunar Rock", Float) = 0
        // ── URP Lit 互換プロパティ（シェーダー切替時に値が失われないよう全コピー） ──
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [NoScaleOffset] _PlanetAlbedoTiles("Planet Albedo Tiles", 2DArray) = "" {}
        [NoScaleOffset] _MoonDetailA("Moon Detail (ratio, height, AO)", 2DArray) = "" {}
        [NoScaleOffset] _MoonDetailN("Moon Detail Normal", 2DArray) = "" {}
        [HideInInspector] _PlanetTileLayout("Planet Tile Layout", Vector) = (16, 8, 0.001953125, 0.99609375)
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
        _Metallic("Metallic", Range(0.0, 1.0)) = 0
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.5
        _MetallicGlossMap("Metallic Gloss Map", 2D) = "white" {}
        _SpecColor("Specular Color", Color) = (0.5, 0.5, 0.5, 1)
        [HideInInspector] _SpecGlossMap("Specular Gloss Map", 2D) = "white" {}
        [HideInInspector] _SpecularHighlights("Specular Highlights", Float) = 1.0
        [HideInInspector] _EnvironmentReflections("Environment Reflections", Float) = 1.0
        _BumpMap("Normal Map", 2D) = "bump" {}
        _BumpScale("Normal Scale", Range(-2, 2)) = 1
        _OcclusionMap("Occlusion Map", 2D) = "white" {}
        _OcclusionStrength("Occlusion Strength", Range(0.0, 1.0)) = 1
        _EmissionMap("Emission Map", 2D) = "white" {}
        [HDR] _EmissionColor("Emission Color", Color) = (0,0,0,1)
        [HideInInspector] _WorkflowMode("WorkflowMode", Float) = 1.0
        [HideInInspector] _Surface("__surface", Float) = 0.0
        [HideInInspector] _Blend("__blend", Float) = 0.0
        [HideInInspector] _AlphaClip("__clip", Float) = 0.0
        [HideInInspector] _SrcBlend("__src", Float) = 1.0
        [HideInInspector] _DstBlend("__dst", Float) = 0.0
        [HideInInspector] _Cull("__cull", Float) = 2.0
        [HideInInspector] _ZWrite("__zw", Float) = 1.0
        [HideInInspector] _AlphaToMask("__alphaToMask", Float) = 0.0
        [HideInInspector] _ReceiveShadows("Receive Shadows", Float) = 1.0
        [HideInInspector] _QueueOffset("Queue Offset", Float) = 0.0
        [HideInInspector] _QueueControl("Queue Control", Float) = 0.0

        // Radial ワープ用プロパティ（MaterialPropertyBlock で上書きされる）
        // MaterialPropertyBlock / Material.SetFloat が実際にGPU側の uniform へバインドされるには、
        // ここに宣言されている必要がある（未宣言のグローバルは HasProperty=false になり、
        // MPB からの上書きが静かに無視される）。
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
            // GBufferに物理照明位置を保存しないため、DeferredでもこのForward照明を使います。
            Tags { "LightMode" = "UniversalForwardOnly" }

            Cull Back
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment
            #pragma target 4.5

            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _PLANET_ALBEDO_ARRAY
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local _ALPHAPREMULTIPLY_ON
            #pragma shader_feature_local _EMISSION
            #pragma shader_feature_local _METALLICSPECGLOSSMAP
            #pragma shader_feature_local _OCCLUSIONMAP
            #pragma shader_feature_local _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ DYNAMICLIGHTMAP_ON
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon2/Shaders/Common/E2DepthInvariance.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceMorph.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialVertexHooks.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceDetail.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon2/Shaders/Common/E2LunarSurface.hlsl"

            TEXTURE2D(_BaseMap);            SAMPLER(sampler_BaseMap);
            TEXTURE2D_ARRAY(_PlanetAlbedoTiles); SAMPLER(sampler_PlanetAlbedoTiles);
            TEXTURE2D(_BumpMap);            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap);   SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_OcclusionMap);       SAMPLER(sampler_OcclusionMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _PlanetTileLayout;
                float4 _BaseColor;
                float  _Cutoff;
                float  _Metallic;
                float  _Smoothness;
                float  _BumpScale;
                float  _OcclusionStrength;
                float4 _EmissionColor;
                float  _SurfaceMicroSeed;
                float  _SurfaceMicroStrength;
                float  _E2LunarRock;
            CBUFFER_END
            // 月面接近演出だけが設定するglobal値です。Material/BRG定数レイアウトへ入れません。
            float _SurfaceLunarLightingWeight;

            half4 SamplePlanetAlbedo(float2 globalUv)
            {
                #if defined(_PLANET_ALBEDO_ARRAY)
                float2 layout = max(_PlanetTileLayout.xy, 1.0);
                float2 wrappedUv = float2(
                    frac(globalUv.x),
                    min(saturate(globalUv.y), 0.99999994));
                float2 tilePosition = wrappedUv * layout;
                uint2 tile = min((uint2)floor(tilePosition), (uint2)layout - 1);
                float2 localUv = frac(tilePosition);
                localUv = _PlanetTileLayout.zz + localUv * _PlanetTileLayout.ww;
                uint slice = tile.y * (uint)layout.x + tile.x;
                return SAMPLE_TEXTURE2D_ARRAY(
                    _PlanetAlbedoTiles,
                    sampler_PlanetAlbedoTiles,
                    localUv,
                    slice);
                #else
                return SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, globalUv);
                #endif
            }

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float4 morphPosition : TEXCOORD3;
                float4 morphNormal : TEXCOORD4;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                float3 microPosition : TEXCOORD1;
                float4 detailUv   : TEXCOORD2;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;

                float3 normalWS   : TEXCOORD2;
                float4 tangentWS  : TEXCOORD3;
                float3 microPosition : TEXCOORD4;
                float3 trueWS     : TEXCOORD5;
                float3 logicalViewDirectionWS : TEXCOORD6;
                float4 positionOS : TEXCOORD7;
                float4 detailUv   : TEXCOORD8;
                float3 shadowWS   : TEXCOORD9;
            };

            Varyings LitPassVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                SurfaceMorphFrame(input.positionOS.xyz, input.normalOS, input.tangentOS,
                    input.morphPosition, input.morphNormal, _Time.y);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionOS = input.positionOS.xyz;
                output.trueWS = TransformObjectToWorld(positionOS);

                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = E2InvariantLogicalClip(positionOS);
                    // PBRへはJacobian変形後ではなく、元のLogical/World基底を渡します。
                    output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
                    output.tangentWS = float4(
                        OmniRadialObjectToLogicalDirection(input.tangentOS.xyz),
                        input.tangentOS.w);
                }
                else
                {
                    output.positionCS = E2InvariantObjectClip(positionOS);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                    output.tangentWS = float4(
                        TransformObjectToWorldDir(input.tangentOS.xyz),
                        input.tangentOS.w);
                }

                output.logicalViewDirectionWS = OmniRadialUsesLogicalTransform()
                    ? OmniGetLogicalViewDirection(positionOS)
                    : GetWorldSpaceNormalizeViewDir(output.trueWS);
                output.shadowWS = OmniRadialObjectToLogicalCameraRelative(positionOS);
                output.positionOS = E2InvariantDepthPosition(positionOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.microPosition = input.microPosition;
                output.detailUv = input.detailUv;
                return output;
            }

            void LitPassFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half4 baseMap = SamplePlanetAlbedo(input.uv);
                half4 color = baseMap * _BaseColor;

                #ifdef _ALPHATEST_ON
                clip(color.a - _Cutoff);
                #endif

                half3 normalTS = half3(0, 0, 1);
                #ifdef _NORMALMAP
                half4 normalMap = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv);
                normalTS = UnpackNormalScale(normalMap, _BumpScale);
                #endif

                half3 normalWS = normalize(input.normalWS);
                #ifdef _NORMALMAP
                half3 tangentWS = normalize(input.tangentWS.xyz);
                half3 bitangentWS = normalize(cross(normalWS, tangentWS) * input.tangentWS.w);
                normalWS = TransformTangentToWorld(normalTS, half3x3(tangentWS, bitangentWS, normalWS));
                #endif

                half metallic = _Metallic;
                float detailRoughness, detailBlend;
                normalWS = SurfaceDetailNormal(input.detailUv, normalWS, input.positionOS.xyz / input.positionOS.w,
                    false, detailRoughness, detailBlend);
                float microGrain;
                normalWS = SurfaceMicroDetail(input.microPosition, normalWS,
                    input.positionOS.xyz / input.positionOS.w, false, detailBlend,
                    (uint)max(_SurfaceMicroSeed, 0), _SurfaceMicroStrength, microGrain);
                color.rgb *= SurfaceDetailAlbedoMultiplier(detailRoughness, detailBlend, microGrain);
                // 近景の詳細層(E2LunarSurface.hlsl)。Radial無効時のshadowWSは絶対world位置なので、カメラ相対へ直します。
                float3 lunarRelative = input.shadowWS;
                if (!OmniRadialUsesAnyTransform())
                {
                    lunarRelative -= _WorldSpaceCameraPos;
                }
                Light detailLight = GetMainLight();
                // 岩はPlanetSurfaceLodが作る_E2LunarRock=1の複製材質で描かれます(頂点属性の既定値では見分けられませんでした)。
                bool lunarRock = _E2LunarRock > 0.5;
                E2LunarDetail lunar = E2EvaluateLunarDetail(lunarRelative, normalWS, detailLight.direction, lunarRock);
                normalWS = lunar.normalWS;
                color.rgb *= lunar.ratio;
                half smoothness = _Smoothness;
                #ifdef _METALLICSPECGLOSSMAP
                half4 metallicGloss = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, input.uv);
                metallic *= metallicGloss.r;
                smoothness *= metallicGloss.a;
                #endif

                smoothness = lerp(smoothness, 1 - detailRoughness, detailBlend);
                half occlusion = 1;
                #ifdef _OCCLUSIONMAP
                half occlusionMap = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, input.uv).g;
                occlusion = lerp(1, occlusionMap, _OcclusionStrength);
                #endif
                // 間接光はEarthToMoon2PhaseLightingが月面の照り返しから作る環境光(SH)をそのまま使います(原本の一律0.12倍は使いません)。

                half3 emission = 0;
                #ifdef _EMISSION
                emission = _EmissionColor.rgb;
                #endif

                InputData inputData = (InputData)0;
                // Mappedはラスタ専用です。PBRの位置・視線方向・影は物理/Logical空間を使います。
                inputData.positionWS = input.trueWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = normalize(input.logicalViewDirectionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.shadowWS);
                // 動的惑星パッチはLightmapを持たない。TEXCOORD1は高精度な微細座標に使用します。
                inputData.bakedGI = SAMPLE_GI(float2(0, 0), half3(0, 0, 0), normalWS);
                // Forward+ のクラスタ化ライト/リフレクションプローブ検索はスクリーン空間タイル座標を
                // 使う。これを設定しないと (0,0) 固定になり、画面外タイルのデータを参照して
                // 反射・追加ライトが真っ黒になる（URP 本家 LitForwardPass.hlsl の InitializeInputData 参照）。
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = color.rgb;
                surfaceData.metallic = metallic;
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = normalTS;
                surfaceData.occlusion = occlusion;
                surfaceData.emission = emission;
                surfaceData.alpha = color.a;

                half4 finalColor = UniversalFragmentPBR(inputData, surfaceData);
                // 主光源の拡散項をLambertからLunar-Lambert・衝効果へ置き換え、微小な自己影を掛けます(差分を足します)。
                {
                    Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, half4(1, 1, 1, 1));
                    float lambert = saturate(dot(normalWS, mainLight.direction));
                    float lunarDiffuse = E2LunarDiffuse(normalWS, mainLight.direction, inputData.viewDirectionWS) * lunar.sunShadow;
                    float attenuation = mainLight.distanceAttenuation * mainLight.shadowAttenuation;
                    // 誘電体(metallic 0)のURP拡散反射率は albedo*0.96 です。
                    finalColor.rgb += color.rgb * (1.0 - metallic) * 0.96 * mainLight.color * attenuation * (lunarDiffuse - lambert);
                }
                finalColor.rgb = MixFog(finalColor.rgb, inputData.fogCoord);
                outputColor = finalColor;
                // 同一メッシュ・同一フレームで、法線/反射色/タイル境界を分離して記録します。
                if (_SurfaceDiagnosticMode > 1.5 && _SurfaceDiagnosticMode < 2.5)
                    outputColor = float4(normalize(input.normalWS) * 0.5 + 0.5, 1);
                if (_SurfaceDiagnosticMode > 2.5 && _SurfaceDiagnosticMode < 3.5)
                    outputColor = float4(normalWS * 0.5 + 0.5, 1);
                if (_SurfaceDiagnosticMode > 3.5 && _SurfaceDiagnosticMode < 4.5)
                    outputColor = float4(color.rgb, 1);
                if (_SurfaceDiagnosticMode > 4.5)
                    outputColor = float4(detailBlend, 0.1, 1 - detailBlend, 1);
                // 月面の生成クレーターの診断表示(_E2LunarDebug)。2=段の重みの合計(赤、6段で最大)、3=月面座標の有効フラグ(赤)。
                if (_E2LunarDebug > 1.5 && _E2LunarDebug < 2.5)
                    outputColor = float4(saturate(lunar.craterCoverage / 6.0), lunar.valid * 0.25, 0, 1);
                if (_E2LunarDebug > 2.5)
                    outputColor = float4(lunar.valid, 0, 0, 1);
                outputDepth = E2InvariantFragmentDepth(
                    input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Shadow Caster Pass ──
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

            #pragma shader_feature_local _ALPHATEST_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceMorph.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            float3 _LightDirection;
            float3 _LightPosition;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _PlanetTileLayout;
                float4 _BaseColor;
                float  _Cutoff;
                float  _Metallic;
                float  _Smoothness;
                float  _BumpScale;
                float  _OcclusionStrength;
                float4 _EmissionColor;
                float  _SurfaceMicroSeed;
                float  _SurfaceMicroStrength;
                float  _E2LunarRock;
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 morphPosition : TEXCOORD3;
                float4 morphNormal : TEXCOORD4;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            Varyings ShadowCasterVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                input.positionOS.xyz = SurfaceMorphPosition(input.positionOS.xyz,
                    input.morphPosition, input.morphNormal.w, _Time.y);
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
                output.positionCS = TransformWorldToHClip(
                    ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                output.positionCS = ApplyShadowClamping(output.positionCS);
                output.uv = input.uv;
                return output;
            }

            half4 ShadowCasterFragment(Varyings input) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #ifdef _ALPHATEST_ON
                half4 baseMap = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                clip(baseMap.a - _Cutoff);
                #endif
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

            #pragma shader_feature_local _ALPHATEST_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon2/Shaders/Common/E2DepthInvariance.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceMorph.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _PlanetTileLayout;
                float4 _BaseColor;
                float  _Cutoff;
                float  _Metallic;
                float  _Smoothness;
                float  _BumpScale;
                float  _OcclusionStrength;
                float4 _EmissionColor;
                float  _SurfaceMicroSeed;
                float  _SurfaceMicroStrength;
                float  _E2LunarRock;
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float4 morphPosition : TEXCOORD3;
                float4 morphNormal : TEXCOORD4;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float4 positionOS : TEXCOORD1;

            };

            Varyings DepthOnlyVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                input.positionOS.xyz = SurfaceMorphPosition(input.positionOS.xyz,
                    input.morphPosition, input.morphNormal.w, _Time.y);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = E2InvariantLogicalClip(input.positionOS.xyz);
                }
                else
                {
                    output.positionCS = E2InvariantObjectClip(input.positionOS.xyz);
                }
                output.uv = input.uv;
                output.positionOS = E2InvariantDepthPosition(input.positionOS.xyz);
                return output;
            }

            void DepthOnlyFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #ifdef _ALPHATEST_ON
                half4 baseMap = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                clip(baseMap.a - _Cutoff);
                #endif
                outputColor = input.positionCS.z;
                outputDepth = E2InvariantFragmentDepth(
                    input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Depth Normals Pass ──
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }

            ZWrite On

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma target 4.5

            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _ALPHATEST_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon2/Shaders/Common/E2DepthInvariance.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceMorph.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceDetail.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _PlanetTileLayout;
                float4 _BaseColor;
                float  _Cutoff;
                float  _Metallic;
                float  _Smoothness;
                float  _BumpScale;
                float  _OcclusionStrength;
                float4 _EmissionColor;
                float  _SurfaceMicroSeed;
                float  _SurfaceMicroStrength;
                float  _E2LunarRock;
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float4 morphPosition : TEXCOORD3;
                float4 morphNormal : TEXCOORD4;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                float3 microPosition : TEXCOORD1;
                float4 detailUv   : TEXCOORD2;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float4 tangentWS  : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float4 positionOS : TEXCOORD3;
                float4 detailUv   : TEXCOORD4;
                float3 microPosition : TEXCOORD5;

            };

            Varyings DepthNormalsVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                SurfaceMorphFrame(input.positionOS.xyz, input.normalOS, input.tangentOS,
                    input.morphPosition, input.morphNormal, _Time.y);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                if (OmniRadialUsesLogicalTransform())
                {
                    RadialMapSample sample =
                        OmniRadialObjectSample(input.positionOS.xyz);
                    output.positionCS = E2InvariantLogicalClip(input.positionOS.xyz);
                    output.normalWS = OmniRadialObjectToMappedNormal(
                        input.positionOS.xyz, input.normalOS, sample);
                    output.tangentWS = float4(
                        OmniRadialObjectToMappedDirection(
                            input.tangentOS.xyz, sample),
                        input.tangentOS.w);
                }
                else
                {
                    output.positionCS = E2InvariantObjectClip(input.positionOS.xyz);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                    output.tangentWS = float4(
                        TransformObjectToWorldDir(input.tangentOS.xyz),
                        input.tangentOS.w);
                }
                output.uv = input.uv;
                output.positionOS = E2InvariantDepthPosition(input.positionOS.xyz);
                output.detailUv = input.detailUv;
                output.microPosition = input.microPosition;
                return output;
            }

            void DepthNormalsFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #ifdef _ALPHATEST_ON
                half4 baseMap = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                clip(baseMap.a - _Cutoff);
                #endif

                half3 normalWS = normalize(input.normalWS);
                #ifdef _NORMALMAP
                half4 normalMap = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv);
                half3 normalTS = UnpackNormalScale(normalMap, _BumpScale);
                half3 tangentWS = normalize(input.tangentWS.xyz);
                half3 bitangentWS = normalize(
                    cross(normalWS, tangentWS) * input.tangentWS.w);
                normalWS = TransformTangentToWorld(
                    normalTS, half3x3(tangentWS, bitangentWS, normalWS));
                #endif

                float detailRoughness, detailBlend;
                normalWS = SurfaceDetailNormal(input.detailUv, normalWS, input.positionOS.xyz / input.positionOS.w,
                    true, detailRoughness, detailBlend);
                float microGrain;
                normalWS = SurfaceMicroDetail(input.microPosition, normalWS,
                    input.positionOS.xyz / input.positionOS.w, true, detailBlend,
                    (uint)max(_SurfaceMicroSeed, 0), _SurfaceMicroStrength, microGrain);
                outputColor = half4(normalWS * 0.5 + 0.5, 0);
                outputDepth = E2InvariantFragmentDepth(
                    input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Scene View 選択(Picking / SceneSelectionPass) ──
        // シーンビューのクリック選択・選択アウトラインは「見えている位置」と同じ
        // ワープ後座標で当たり判定する必要がある。無いと Unity のフォールバック描画が
        // 実座標(ワープ前)で判定し、対数表示オブジェクトがクリックで選択できなくなる。
        Pass
        {
            Name "ScenePickingPass"
            Tags { "LightMode" = "Picking" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex SurfacePickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceMorph.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfacePickingPass.hlsl"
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
            #pragma target 2.0
            #pragma vertex SurfacePickingVert
            #pragma fragment OmniPickingSelectionFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfaceMorph.hlsl"
            #include "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/SurfacePickingPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
    CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.LitShader"
}
