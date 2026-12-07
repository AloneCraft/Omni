// 検証用(段階 1): Omni/RadialGlobalLit と同じ材質の値で、奥行き・照明の位置・模様を「面と視線の交点」から作ります(RadialFacePlane.hlsl)。
// 奥行きの検証 Scene で、現方式(Omni/RadialGlobalLit)と切り替えて比べるためのもので、製品の描画には使いません。
// DXC と Shader Model 6.1 の barycentrics を使うので DX12 専用です。
Shader "Hidden/OmniVerification/RadialFacePlaneLit"
{
    Properties
    {
        // ── URP Lit 互換プロパティ（シェーダー切替時に値が失われないよう全コピー） ──
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [NoScaleOffset] _PlanetAlbedoTiles("Planet Albedo Tiles", 2DArray) = "" {}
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
        [HideInInspector] _AddPrecomputedVelocity("_AddPrecomputedVelocity", Float) = 0.0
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
            // 物理照明をForwardで評価するため、Deferredでもこのパスを選択します。
            Tags { "LightMode" = "UniversalForwardOnly" }

            Cull Back
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment
            #pragma target 4.5
            #pragma use_dxc
            #pragma require barycentrics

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
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl"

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
            CBUFFER_END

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
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                float2 lightmapUV : TEXCOORD1;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;

                float3 normalWS   : TEXCOORD2;
                float4 tangentWS  : TEXCOORD3;
                float2 lightmapUV : TEXCOORD4;
                float3 trueWS     : TEXCOORD5;
                float3 logicalViewDirectionWS : TEXCOORD6;
                float4 positionOS : TEXCOORD7;
                nointerpolation float4 facePosition : TEXCOORD8;
                nointerpolation float4 faceRelative : TEXCOORD9;
                nointerpolation float4 faceUv       : TEXCOORD10;
                nointerpolation float4 faceNormal   : TEXCOORD11;
                nointerpolation float4 faceTangent  : TEXCOORD12;
            };

            Varyings LitPassVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionOS = input.positionOS.xyz;
                output.trueWS = OmniRadialShadowPhysicalPosition(positionOS);

                if (OmniRadialUsesLogicalTransform())
                {
                    float3 mappedPosition =
                        OmniRadialObjectToCameraRelative(positionOS);
                    output.positionCS =
                        OmniRadialCameraRelativeToHClip(mappedPosition);
                    // PBRへはJacobian変形後ではなく、元のLogical/World基底を渡します。
                    output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
                    output.tangentWS = float4(
                        OmniRadialObjectToLogicalDirection(input.tangentOS.xyz),
                        input.tangentOS.w);
                }
                else
                {
                    output.positionCS = TransformWorldToHClip(output.trueWS);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                    output.tangentWS = float4(
                        TransformObjectToWorldDir(input.tangentOS.xyz),
                        input.tangentOS.w);
                }

                output.logicalViewDirectionWS = OmniRadialUsesLogicalTransform()
                    ? OmniGetLogicalViewDirection(positionOS)
                    : GetWorldSpaceNormalizeViewDir(output.trueWS);
                output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.lightmapUV = input.lightmapUV;
                OmniFacePlaneVertex face = OmniFacePlaneVertexValues(positionOS);
                output.facePosition = face.positionOS;
                output.faceRelative = face.relative;
                output.faceUv = float4(output.uv, input.lightmapUV);
                output.faceNormal = float4(output.normalWS, 0.0f);
                output.faceTangent = output.tangentWS;
                output.positionCS = OmniFacePlaneRasterClip(output.positionCS);
                return output;
            }

            void LitPassFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                bool faceActive = OmniFacePlaneActive();
                OmniFacePlaneHit hit = (OmniFacePlaneHit)0;
                if (faceActive)
                {
                    OmniFacePlaneVertex v0, v1, v2;
                    v0.positionOS = GetAttributeAtVertex(input.facePosition, 0);
                    v1.positionOS = GetAttributeAtVertex(input.facePosition, 1);
                    v2.positionOS = GetAttributeAtVertex(input.facePosition, 2);
                    v0.relative = GetAttributeAtVertex(input.faceRelative, 0);
                    v1.relative = GetAttributeAtVertex(input.faceRelative, 1);
                    v2.relative = GetAttributeAtVertex(input.faceRelative, 2);
                    hit = OmniFacePlaneIntersect(v0, v1, v2, input.positionCS);
                    if (!hit.valid) clip(-1.0f);
                    float3 b = hit.barycentric;
                    float4 uvs = b.x * GetAttributeAtVertex(input.faceUv, 0) +
                        b.y * GetAttributeAtVertex(input.faceUv, 1) +
                        b.z * GetAttributeAtVertex(input.faceUv, 2);
                    input.uv = uvs.xy;
                    input.lightmapUV = uvs.zw;
                    input.normalWS = (b.x * GetAttributeAtVertex(input.faceNormal, 0) +
                        b.y * GetAttributeAtVertex(input.faceNormal, 1) +
                        b.z * GetAttributeAtVertex(input.faceNormal, 2)).xyz;
                    input.tangentWS = b.x * GetAttributeAtVertex(input.faceTangent, 0) +
                        b.y * GetAttributeAtVertex(input.faceTangent, 1) +
                        b.z * GetAttributeAtVertex(input.faceTangent, 2);
                    input.trueWS = OmniFacePlanePhysicalPosition(hit);
                    input.logicalViewDirectionWS = OmniFacePlaneViewDirection(hit);
                }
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
                half smoothness = _Smoothness;
                #ifdef _METALLICSPECGLOSSMAP
                half4 metallicGloss = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, input.uv);
                metallic *= metallicGloss.r;
                smoothness *= metallicGloss.a;
                #endif

                half occlusion = 1;
                #ifdef _OCCLUSIONMAP
                half occlusionMap = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, input.uv).g;
                occlusion = lerp(1, occlusionMap, _OcclusionStrength);
                #endif

                half3 emission = 0;
                #ifdef _EMISSION
                emission = _EmissionColor.rgb;
                #endif

                InputData inputData = (InputData)0;
                // Mappedはラスタ専用です。PBRの位置・視線方向・影は物理/Logical空間を使います。
                inputData.positionWS = input.trueWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = normalize(input.logicalViewDirectionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.trueWS);
                inputData.bakedGI = SAMPLE_GI(input.lightmapUV, half3(0, 0, 0), normalWS);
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

                // URP LitForwardPassと同じ順序でDBufferを物理SurfaceDataへ合成します。
                // positionCSはOmni投影後の画面座標、positionWS/normalWSは物理照明空間の値を
                // 維持するため、投影境界と照明計算を混同しません。
                #if defined(_DBUFFER)
                if (OmniRadialDiagnosticFeatureEnabled(
                        OMNI_RADIAL_DIAGNOSTIC_DECAL_RECEIVER))
                {
                    ApplyDecalToSurfaceData(input.positionCS, surfaceData, inputData);
                }
                #endif

                half4 finalColor = UniversalFragmentPBR(inputData, surfaceData);
                finalColor.rgb = MixFog(finalColor.rgb, inputData.fogCoord);
                outputColor = finalColor;
                outputDepth = faceActive
                    ? OmniFacePlaneDepth(hit)
                    : OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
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

            #pragma shader_feature_local _ALPHATEST_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialInject.hlsl"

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
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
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
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                // ShadowCaster はRadial写像を掛けず、影受けと同じ物理world位置で焼く。
                output.positionCS = TransformWorldToHClip(
                    OmniRadialShadowPhysicalPosition(input.positionOS.xyz));
                output.uv = input.uv;
                return output;
            }

            half4 ShadowCasterFragment(Varyings input) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #if defined(UNITY_DOTS_INSTANCING_ENABLED) && defined(OMNI_BRG_SIDECAR)
                // WebGPUはvertex/fragmentで同じbind group layoutを要求する。
                // vertexが読むDOTS metadataをfragmentでも有効範囲検査に使い、
                // Alpha Clip textureとbufferがstage別のbinding 0へ衝突するのを防ぐ。
                clip(OmniRadialUseTransformValue() + 0.5f);
                #endif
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
            #pragma target 4.5
            #pragma use_dxc
            #pragma require barycentrics

            #pragma shader_feature_local _ALPHATEST_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl"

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
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float4 positionOS : TEXCOORD1;
                nointerpolation float4 facePosition : TEXCOORD2;
                nointerpolation float4 faceRelative : TEXCOORD3;
            };

            Varyings DepthOnlyVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = OmniRadialUsesLogicalTransform()
                    ? OmniRadialCameraRelativeToHClip(
                        OmniRadialObjectToCameraRelative(input.positionOS.xyz))
                    : TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.positionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);
                OmniFacePlaneVertex face = OmniFacePlaneVertexValues(input.positionOS.xyz);
                output.facePosition = face.positionOS;
                output.faceRelative = face.relative;
                output.positionCS = OmniFacePlaneRasterClip(output.positionCS);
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
                if (OmniFacePlaneActive())
                {
                    OmniFacePlaneVertex v0, v1, v2;
                    v0.positionOS = GetAttributeAtVertex(input.facePosition, 0);
                    v1.positionOS = GetAttributeAtVertex(input.facePosition, 1);
                    v2.positionOS = GetAttributeAtVertex(input.facePosition, 2);
                    v0.relative = GetAttributeAtVertex(input.faceRelative, 0);
                    v1.relative = GetAttributeAtVertex(input.faceRelative, 1);
                    v2.relative = GetAttributeAtVertex(input.faceRelative, 2);
                    OmniFacePlaneHit hit = OmniFacePlaneIntersect(v0, v1, v2, input.positionCS);
                    if (!hit.valid) clip(-1.0f);
                    outputDepth = OmniFacePlaneDepth(hit);
                }
                else
                {
                    outputDepth = OmniRadialResolveFragmentDepth(
                        input.positionOS, input.positionCS.z);
                }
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
            #pragma use_dxc
            #pragma require barycentrics

            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _ALPHATEST_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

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
            CBUFFER_END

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
                float3 normalWS   : TEXCOORD0;
                float4 tangentWS  : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float4 positionOS : TEXCOORD3;
                nointerpolation float4 facePosition : TEXCOORD4;
                nointerpolation float4 faceRelative : TEXCOORD5;
                nointerpolation float4 faceNormal   : TEXCOORD6;
                nointerpolation float4 faceUv       : TEXCOORD7;
            };

            Varyings DepthNormalsVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                if (OmniRadialUsesLogicalTransform())
                {
                    RadialMapSample sample =
                        OmniRadialObjectSample(input.positionOS.xyz);
                    output.positionCS =
                        OmniRadialCameraRelativeToHClip(
                            OmniRadialObjectToCameraRelative(
                                input.positionOS.xyz));
                    output.normalWS = OmniRadialObjectToMappedNormal(
                        input.positionOS.xyz, input.normalOS, sample);
                    output.tangentWS = float4(
                        OmniRadialObjectToMappedDirection(
                            input.tangentOS.xyz, sample),
                        input.tangentOS.w);
                }
                else
                {
                    output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                    output.tangentWS = float4(
                        TransformObjectToWorldDir(input.tangentOS.xyz),
                        input.tangentOS.w);
                }
                output.uv = input.uv;
                output.positionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);
                OmniFacePlaneVertex face = OmniFacePlaneVertexValues(input.positionOS.xyz);
                output.facePosition = face.positionOS;
                output.faceRelative = face.relative;
                output.faceNormal = float4(output.normalWS, 0.0f);
                output.faceUv = float4(input.uv, 0.0f, 0.0f);
                output.positionCS = OmniFacePlaneRasterClip(output.positionCS);
                return output;
            }

            void DepthNormalsFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                bool faceActive = OmniFacePlaneActive();
                OmniFacePlaneHit hit = (OmniFacePlaneHit)0;
                if (faceActive)
                {
                    OmniFacePlaneVertex v0, v1, v2;
                    v0.positionOS = GetAttributeAtVertex(input.facePosition, 0);
                    v1.positionOS = GetAttributeAtVertex(input.facePosition, 1);
                    v2.positionOS = GetAttributeAtVertex(input.facePosition, 2);
                    v0.relative = GetAttributeAtVertex(input.faceRelative, 0);
                    v1.relative = GetAttributeAtVertex(input.faceRelative, 1);
                    v2.relative = GetAttributeAtVertex(input.faceRelative, 2);
                    hit = OmniFacePlaneIntersect(v0, v1, v2, input.positionCS);
                    if (!hit.valid) clip(-1.0f);
                    float3 b = hit.barycentric;
                    input.uv = (b.x * GetAttributeAtVertex(input.faceUv, 0) +
                        b.y * GetAttributeAtVertex(input.faceUv, 1) +
                        b.z * GetAttributeAtVertex(input.faceUv, 2)).xy;
                    input.normalWS = (b.x * GetAttributeAtVertex(input.faceNormal, 0) +
                        b.y * GetAttributeAtVertex(input.faceNormal, 1) +
                        b.z * GetAttributeAtVertex(input.faceNormal, 2)).xyz;
                }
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

                outputColor = half4(normalWS * 0.5 + 0.5, 0);
                outputDepth = faceActive
                    ? OmniFacePlaneDepth(hit)
                    : OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Motion Vectors Pass ──
        // URPのMotionVectors textureへ、現在/前フレームそれぞれのRadial写像後位置から
        // 求めた速度を書き込む。Forward色PassだけではURPはobject motionを生成しない。
        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode" = "MotionVectors" }
            ColorMask RG

            HLSLPROGRAM
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialInject.hlsl"

            // 他のPassと同じUnityPerMaterial配置にする。LitInput.hlslのcbufferは大きさが違い、
            // Playerでは「UnityPerMaterial CBuffer inconsistent size inside a SubShader」でBRGが描画を拒否する。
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
            CBUFFER_END

            #include_with_pragmas "../../../../Omni/Core/Runtime/Sharders/RadialObjectMotionVectors.hlsl"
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
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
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
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingSelectionFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "../../../../Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
    }
