// 月面を(デモ共通。2026-11-19 に EarthToMoon から Demos/Shared/Moon へ移した)、VG(Virtual Geometry)の地形(PlanetHeightTerrainSource)で描くシェーダー(Omni/EarthToMoon/LunarTerrainVG)。
// LunarSurfaceLitからPlanetSurfaceの分割LOD専用の層(SurfaceMorph・SurfaceDetail・微小粒、法線atlas)を外した版で、
// Common/E2LunarSurface.hlslの近景の詳細層(輝度比・法線・微小な自己影)、主光源のLunar-Lambert・衝効果、Radial契約は同じ。
// 物体空間はCellの原点からの差で、頂点の法線は起伏のある地面の法線。UV(月の画像)は、Cellの原点の方向と物体空間の位置から画素ごとに求めます。
// .vgshader(LunarTerrainVG.vgshader)が、ForwardLit・DepthOnly・DepthNormals・ShadowCasterをVG用のpassへ複製します。
Shader "Omni/EarthToMoon/LunarTerrainVG"
{
    Properties
    {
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
            // Omni の仮想シャドウマップ(OmniVirtualShadowsFeature)が有効な Camera では、影を直接引きます。
            // VG の地形は深度の前段で描かれないので、前段の直後に作る画面空間の影には地形の画素が入りません(施設の影が地面に落ちなかった。2026-11-12)。
            #pragma multi_compile_fragment _ _OMNI_VIRTUAL_SHADOWS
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

            // 仮想シャドウマップを直接引く variant では、URP の主光源の影(画面空間の影・カスケード)を使いません
            // (URP は影なしで照らし、fragment の最後で仮想シャドウマップの影を掛けます)。
            #if defined(_OMNI_VIRTUAL_SHADOWS)
                #undef _MAIN_LIGHT_SHADOWS
                #undef _MAIN_LIGHT_SHADOWS_CASCADE
                #undef _MAIN_LIGHT_SHADOWS_SCREEN
            #endif

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #if defined(_OMNI_VIRTUAL_SHADOWS)
                #include "Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowSampling.hlsl"
            #endif
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/Shared/Moon/Shaders/Common/LunarDepthInvariance.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl"
            #include "Assets/Omni/Demos/Shared/Moon/Shaders/Common/E2LunarSurface.hlsl"
            // 色タイルと色のゆらぎ(VG の共通部品。SolarSystem・Moon と同じ)。
            #include "Assets/Omni/Experimental/Core/VirtualGeometry/Shaders/PlanetSurfaceColor.hlsl"
            // 生成クレーター(VG の共通部品。Moon・SolarSystem と同じ値。Cell ごとの値は PlanetCraterShadingSource が書く)。
            #include "Assets/Omni/Experimental/Core/VirtualGeometry/Shaders/PlanetCraters.hlsl"

            TEXTURE2D(_BaseMap);            SAMPLER(sampler_BaseMap);
            // Moon デモと同じパックの色タイル(EarthToMoonMoonSurface が材質の複製に置く)。
            TEXTURE2D_ARRAY(_E2MoonTiles);  SAMPLER(sampler_E2MoonTiles);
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
                float  _E2LunarRock;
            CBUFFER_END
            // VGがCellごとにMaterialPropertyBlockで書く値(PlanetLayerSource.WriteCellProperties)。xyz = Cellの原点の外向きの単位方向(月の局所)、w = 月の中心からの距離。
            float4 _PlanetCellUp;
            // メッシュより細かい凹凸の法線(Moon デモの足元。値が無ければ働かない)。
            #include "Assets/Omni/Demos/Shared/Moon/Shaders/Common/LunarDetailInputs.hlsl"
            // VGがCellごとに書く基準点との差(xyz = Cellの原点 − 基準点、w = 基準点があれば 1)。着地した球の接触の影(球が無い場面では何も変えない)。
            float4 _PlanetCellRef;
            #include "Assets/Omni/Demos/Shared/Moon/Shaders/Common/LunarContactShade.hlsl"

            // 月の画像のUV(equirect。u = atan2(z, x) / 2π + 0.5、v = asin(y) / π + 0.5)を方向から求めます。
            // 月の局所は VG の向き(+Y が北極、+X が経度0、+Z が東経90度。Moon デモのパックと同じ。2026-11-12 より前は +Z が北極、+Y が経度0)。
            // 経度の継ぎ目(uが1から0へ跳ぶ所)でミップが最も粗くならないよう、継ぎ目を反対側へ移したuと比べて画面上の変化が小さい方を使います。
            float2 E2MoonUvFromDirection(float3 direction)
            {
                float u = atan2(direction.z, direction.x) / (2.0 * PI) + 0.5;
                float v = asin(clamp(direction.y, -1.0, 1.0)) / PI + 0.5;
                float wrapped = frac(u + 0.5) - 0.5;
                return float2(fwidth(u) <= fwidth(wrapped) + 1e-6 ? u : wrapped, v);
            }

            // 月面接近演出だけが設定するglobal値です。Material/BRG定数レイアウトへ入れません。
            float _SurfaceLunarLightingWeight;

            // world(Logical)の方向を、Cell の物体空間(月のローカルの軸)へ戻します。
            float3 E2WorldToObjectDirection(float3 directionWS)
            {
                if (OmniRadialUsesLogicalTransform() && !OmniRadialUsesSharedUnityTransform())
                {
                    return normalize(OmniRadialInverseDirection(OmniRadialBasis(), directionWS));
                }
                return normalize(TransformWorldToObjectDir(directionWS));
            }

            // Cell の物体空間の勾配(長さを保つ)を world(Logical)へ。
            float3 E2ObjectToWorldVector(float3 vectorOS)
            {
                float length_ = length(vectorOS);
                if (!(length_ > 0.0))
                {
                    return 0.0;
                }
                float3 directionWS = OmniRadialUsesLogicalTransform()
                    ? OmniRadialObjectToLogicalDirection(vectorOS / length_)
                    : normalize(TransformObjectToWorldDir(vectorOS / length_));
                return directionWS * length_;
            }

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
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;

                float3 normalWS   : TEXCOORD2;
                float4 tangentWS  : TEXCOORD3;
                float3 trueWS     : TEXCOORD5;
                float3 logicalViewDirectionWS : TEXCOORD6;
                float4 positionOS : TEXCOORD7;
                float3 shadowWS   : TEXCOORD9;
                float3 cellOS     : TEXCOORD10;
                float3 normalOS   : TEXCOORD11;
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
                    // PBRへはJacobian変形後ではなく、元のLogical/World基底を渡します。
                    output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
                    output.tangentWS = float4(
                        OmniRadialObjectToLogicalDirection(input.tangentOS.xyz),
                        input.tangentOS.w);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(positionOS);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                    output.tangentWS = float4(
                        TransformObjectToWorldDir(input.tangentOS.xyz),
                        input.tangentOS.w);
                }

                output.logicalViewDirectionWS = OmniRadialUsesLogicalTransform()
                    ? OmniGetLogicalViewDirection(positionOS)
                    : GetWorldSpaceNormalizeViewDir(output.trueWS);
                output.shadowWS = OmniRadialObjectToLogicalCameraRelative(positionOS);
                output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
                output.normalWS *= output.positionOS.w;
                output.tangentWS *= output.positionOS.w;
                // Cell の面の UV(色タイルの位置)。他の Logical の値と同じく w を掛けて補間し、fragment で割り戻します。
                output.uv = input.uv * output.positionOS.w;
                output.cellOS = positionOS;
                // 物体空間の法線(メッシュより細かい凹凸を足すため)。他の値と同じく w を掛けて補間する。
                output.normalOS = input.normalOS * output.positionOS.w;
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
                input.tangentWS /= max(input.positionOS.w, 1.0e-30f);
                float3 cellDirection = normalize(_PlanetCellUp.xyz * _PlanetCellUp.w + input.cellOS);
                float2 uv = E2MoonUvFromDirection(cellDirection);
                half4 baseMap = SamplePlanetAlbedo(uv);
                // 色: 届いた色タイルを使い、届くまでは月全体の画像。その上に、色画像より細かい帯域の色のゆらぎを掛けます
                // (降下中は SolarSystem と同じ見え方。四角い画素を拡大したままにしません)。
                float3 tileAlbedo;
                if (VGSampleCellTile(TEXTURE2D_ARRAY_ARGS(_E2MoonTiles, sampler_E2MoonTiles), input.uv / max(input.positionOS.w, 1.0e-30f), tileAlbedo))
                {
                    baseMap.rgb = tileAlbedo;
                }
                float3 colorLocal = VGColorLocalMeters(input.cellOS, _PlanetCellUp);
                float colorPixelMinimum, colorPixelMaximum;
                VGPixelFootprint(colorLocal, colorPixelMinimum, colorPixelMaximum);
                baseMap.rgb = VGApplyColorNoise(baseMap.rgb, colorLocal, colorPixelMinimum, colorPixelMaximum);
                half4 color = baseMap * _BaseColor;

                #ifdef _ALPHATEST_ON
                clip(color.a - _Cutoff);
                #endif

                half3 normalTS = half3(0, 0, 1);
                #ifdef _NORMALMAP
                half4 normalMap = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv);
                normalTS = UnpackNormalScale(normalMap, _BumpScale);
                #endif

                half3 normalWS = normalize(input.normalWS);
                // メッシュより細かい凹凸(Moon デモの足元。形と同じ関数の、メッシュが落とした octave)を法線へ足す。陰影だけで、位置と深度は変えない。
                if (LunarDetailActive())
                {
                    float3 normalOS = normalize(input.normalOS / max(input.positionOS.w, 1.0e-30f));
                    float3 detailedOS = normalize(normalOS - LunarDetailGradient(input.cellOS, normalOS));
                    normalWS = OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalNormal(detailedOS) : TransformObjectToWorldNormal(detailedOS);
                }
                #ifdef _NORMALMAP
                half3 tangentWS = normalize(input.tangentWS.xyz);
                half3 bitangentWS = normalize(cross(normalWS, tangentWS) * input.tangentWS.w);
                normalWS = TransformTangentToWorld(normalTS, half3x3(tangentWS, bitangentWS, normalWS));
                #endif

                half metallic = _Metallic;
                // PlanetSurface の法線 atlas・微小粒の層は使わない(VG の頂点が増幅した起伏を持つ)。
                float detailRoughness = 0, detailBlend = 0;
                // 近景の詳細層(E2LunarSurface.hlsl)。Radial無効時のshadowWSは絶対world位置なので、カメラ相対へ直します。
                float3 lunarRelative = input.shadowWS;
                if (!OmniRadialUsesAnyTransform())
                {
                    lunarRelative -= _WorldSpaceCameraPos;
                }
                // 仮想シャドウマップの影(1 = 光が当たる)。カメラからの相対位置(物理座標)で引きます。ページがまだ無ければ 1。
                float omniShadow = 1.0;
            #if defined(_OMNI_VIRTUAL_SHADOWS)
                float omniVsm = OmniVirtualShadow(lunarRelative);
                omniShadow = omniVsm < 0.0 ? 1.0 : omniVsm;
            #endif
                Light detailLight = GetMainLight();
                // 岩はPlanetSurfaceLodが作る_E2LunarRock=1の複製材質で描かれます(頂点属性の既定値では見分けられませんでした)。
                bool lunarRock = _E2LunarRock > 0.5;
                E2LunarDetail lunar = E2EvaluateLunarDetail(lunarRelative, normalWS, detailLight.direction, lunarRock);
                normalWS = lunar.normalWS;
                color.rgb *= lunar.ratio;
                // 生成クレーター(月全体の共通部品)。画素の点を基準球へ投影した位置で評価し、法線の勾配・明るさ・太陽の影を足します。
                // 造成面の上では重み 0(E2LunarSurface の craterWeight。CPU の凹みと同じ重み)。
                if (!lunarRock)
                {
                    float craterRadius = max(_VGCraterInfo.y, 1.0);
                    float3 craterLocal = PlanetNoiseLocalMeters(input.cellOS, _PlanetCellUp.xyz, _PlanetCellUp.w, craterRadius);
                    float3 craterUp = normalize(_PlanetCellUp.xyz + craterLocal / craterRadius);
                    float craterPixelMinimum, craterPixelMaximum;
                    VGPixelFootprint(craterLocal, craterPixelMinimum, craterPixelMaximum);
                    float3 craterGradient = 0.0;
                    float craterRatio = 1.0;
                    float craterShadow = 1.0;
                    VGPlanetCraters(craterLocal, craterUp, E2WorldToObjectDirection(detailLight.direction), craterPixelMaximum, lunar.craterWeight,
                        craterGradient, craterRatio, craterShadow);
                    normalWS = normalize(normalWS - E2ObjectToWorldVector(craterGradient));
                    color.rgb *= craterRatio;
                    lunar.sunShadow = min(lunar.sunShadow, craterShadow);
                }
                half smoothness = _Smoothness;
                #ifdef _METALLICSPECGLOSSMAP
                half4 metallicGloss = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, uv);
                metallic *= metallicGloss.r;
                smoothness *= metallicGloss.a;
                #endif

                smoothness = lerp(smoothness, 1 - detailRoughness, detailBlend);
                half occlusion = 1;
                // 着地した球の接触の影(基準点と球が無ければ 1)。遮蔽は環境光に、落ち影は主光源の拡散に掛ける。
                float contactOcclusion = 1.0, contactShadow = 1.0;
                if (_PlanetCellRef.w > 0.5)
                {
                    float3 contactNormalOS = normalize(input.normalOS / max(input.positionOS.w, 1.0e-30f));
                    LunarContactShade(_PlanetCellRef.xyz + input.cellOS, contactNormalOS, contactOcclusion, contactShadow);
                }
                #ifdef _OCCLUSIONMAP
                half occlusionMap = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, uv).g;
                occlusion = lerp(1, occlusionMap, _OcclusionStrength);
                #endif
                // 間接光はEarthToMoonPhaseLightingが月面の照り返しから作る環境光(SH)をそのまま使います(原本の一律0.12倍は使いません)。

                half3 emission = 0;
                #ifdef _EMISSION
                emission = _EmissionColor.rgb;
                #endif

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
                surfaceData.occlusion = occlusion * contactOcclusion;
                surfaceData.emission = emission;
                surfaceData.alpha = color.a;

                half4 finalColor = UniversalFragmentPBR(inputData, surfaceData);
                // 主光源の拡散項をLambertからLunar-Lambert・衝効果へ置き換え、微小な自己影を掛けます(差分を足します)。
                {
                    Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, half4(1, 1, 1, 1));
                    float lambert = saturate(dot(normalWS, mainLight.direction));
                    float lunarDiffuse = E2LunarDiffuse(normalWS, mainLight.direction, inputData.viewDirectionWS) * lunar.sunShadow;
                    float attenuation = mainLight.distanceAttenuation * mainLight.shadowAttenuation;
                #if defined(_OMNI_VIRTUAL_SHADOWS)
                    // URP は影なしで照らしたので、Lambert の拡散の影の分を引き、下の Lunar-Lambert との差にも同じ影を掛けます(合わせて 影 × Lunar-Lambert)。
                    finalColor.rgb -= color.rgb * (1.0 - metallic) * 0.96 * mainLight.color * mainLight.distanceAttenuation * lambert * (1.0 - omniShadow);
                    attenuation = mainLight.distanceAttenuation * omniShadow;
                #endif
                    // 着地した球の落ち影: 掛かっていた拡散の分を引き、以降の差分にも同じ影を掛ける。
                    if (contactShadow < 1.0)
                    {
                        finalColor.rgb -= color.rgb * (1.0 - metallic) * 0.96 * mainLight.color * attenuation * lambert * (1.0 - contactShadow);
                        attenuation *= contactShadow;
                    }
                    // 誘電体(metallic 0)のURP拡散反射率は albedo*0.96 です。
                    finalColor.rgb += color.rgb * (1.0 - metallic) * 0.96 * mainLight.color * attenuation * (lunarDiffuse - lambert);
                }
                finalColor.rgb = MixFog(finalColor.rgb, inputData.fogCoord);
                outputColor = finalColor;
                // 月面の生成クレーターの診断表示(_E2LunarDebug)。2=段の重みの合計(赤、6段で最大)、3=月面座標の有効フラグ(赤)。
                if (_E2LunarDebug > 1.5 && _E2LunarDebug < 2.5)
                    outputColor = float4(saturate(lunar.craterCoverage / 6.0), lunar.valid * 0.25, 0, 1);
                if (_E2LunarDebug > 2.5)
                    outputColor = float4(lunar.valid, 0, 0, 1);
                outputDepth = OmniRadialResolveFragmentDepth(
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
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"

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
                float  _E2LunarRock;
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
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
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/Shared/Moon/Shaders/Common/LunarDepthInvariance.hlsl"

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
                float  _E2LunarRock;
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
                output.uv = input.uv;
                output.positionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);
                output.uv *= output.positionOS.w;
                return output;
            }

            void DepthOnlyFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                input.uv /= max(input.positionOS.w, 1.0e-30f);
                #ifdef _ALPHATEST_ON
                half4 baseMap = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                clip(baseMap.a - _Cutoff);
                #endif
                outputColor = input.positionCS.z;
                outputDepth = OmniRadialResolveFragmentDepth(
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
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/Shared/Moon/Shaders/Common/LunarDepthInvariance.hlsl"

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
                float  _E2LunarRock;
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
                    output.positionCS = OmniRadialInvariantLogicalClip(input.positionOS.xyz);
                    output.normalWS = OmniRadialObjectToMappedNormal(
                        input.positionOS.xyz, input.normalOS, sample);
                    output.tangentWS = float4(
                        OmniRadialObjectToMappedDirection(
                            input.tangentOS.xyz, sample),
                        input.tangentOS.w);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(input.positionOS.xyz);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                    output.tangentWS = float4(
                        TransformObjectToWorldDir(input.tangentOS.xyz),
                        input.tangentOS.w);
                }
                output.uv = input.uv;
                output.positionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);
                output.uv *= output.positionOS.w;
                output.normalWS *= output.positionOS.w;
                output.tangentWS *= output.positionOS.w;
                return output;
            }

            void DepthNormalsFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                input.uv /= max(input.positionOS.w, 1.0e-30f);
                input.normalWS /= max(input.positionOS.w, 1.0e-30f);
                input.tangentWS /= max(input.positionOS.w, 1.0e-30f);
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
                outputDepth = OmniRadialResolveFragmentDepth(
                    input.positionOS, input.positionCS.z);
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
    CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.LitShader"
}
