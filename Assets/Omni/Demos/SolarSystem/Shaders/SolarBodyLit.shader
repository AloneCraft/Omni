// SolarSystemの天体(太陽・惑星・月・衛星)の描画。Radial(対数圧縮)に対応した不透明シェーダーで、keywordは使いません。
// 照明はURPの主光源を使わず、SolarSystemShadingが毎フレーム入れるglobal配列(Common/SolarShading.hlsl)から、
// 受光天体の天体固定座標(メートル)で計算します。太陽円板の可視率(日食・月食・衛星の影、半影つき)を拡散光へ掛けます。
// 材質の種類(_SolarBody.y): 0=拡散面(水星・金星・火星・月・木星型・衛星)、1=太陽(発光と周縁減光)、2=地球(昼夜・街明かり・陸海の反射差・雲・霞)、
// 4=実形状のメッシュの天体(Mimas・Phobos・Deimos: 法線は楕円体ではなくメッシュの頂点法線)。
// パス構造・Radial契約・BRG用の約束は、EarthToMoonのLunarSurfaceLitと同じです(全パスでUnityPerMaterialを同一にし、頂点関数は1引数)。
Shader "Omni/SolarSystem/SolarBodyLit"
{
    Properties
    {
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        [HDR] _EmissionColor("Emission Color (Sun)", Color) = (0,0,0,1)
        _NightMap("Night Lights (Earth)", 2D) = "black" {}
        _LandMask("Land Mask (Earth)", 2D) = "black" {}
        _CloudMap("Clouds (Earth)", 2D) = "black" {}
        _RingMap("Ring (Saturn: ring shadow on the planet, u = radius)", 2D) = "black" {}
        // x = SolarBodyの値(globalの配列の添字)、y = 材質の種類(0 拡散、1 太陽、2 地球、4 実形状)、z = 地球の大気で屈折した光を本影へ足すなら1(月)。
        [HideInInspector] _OmniRadialConservativeDepth("Conservative Radial Depth", Float) = 0
        [HideInInspector] _SolarBody("Solar Body (index, kind, refracted light)", Vector) = (0, 0, 0, 0)
        // Meshローカル軸(X=本初子午線、Y=北極、Z=東経90°)ごとの半径(メートル)。
        [HideInInspector] _SolarRadii("Radii (a, c, b) m", Vector) = (1, 1, 1, 0)
        // 環(土星): x = 内縁(赤道半径の倍数)、y = 外縁、z = 環の影を使うなら1(_RingMapの不透明度が太陽光を遮る)。
        [HideInInspector] _SolarRing("Ring (inner, outer, enabled)", Vector) = (0, 0, 0, 0)
        // 地球: x = 霞(0〜1)、y = 雲の不透明度、z = 街明かりの強さ、w = 海の光沢(照り返し)の強さ。
        [HideInInspector] _SolarEarth("Earth (haze, cloud, night, glint)", Vector) = (1, 0.85, 1.5, 1)

        // Radial ワープ用プロパティ(MaterialPropertyBlock で上書きされる)。宣言が無いと上書きが静かに無視されます。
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
        HLSLINCLUDE
        float _GasActiveBody,_GasSurfaceFade;
        void GasSurfaceCoverage(float2 pixel,float body){
            if(_GasActiveBody>=0&&abs(body-_GasActiveBody)<.25){
                float noise=frac(52.9829189*frac(dot(floor(pixel),float2(.06711056,.00583715))));
                clip(noise-_GasSurfaceFade);
            }
        }
        ENDHLSL

        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "UniversalMaterialType" = "Lit"
            "OmniRadial" = "True"
            "OmniRadialConservativeDepth" = "True"
        }

        // ── Forward Pass ──
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }

            Cull Back
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialConservativeDepth.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarShading.hlsl"

            TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);
            TEXTURE2D(_NightMap);  SAMPLER(sampler_NightMap);
            TEXTURE2D(_LandMask);  SAMPLER(sampler_LandMask);
            TEXTURE2D(_CloudMap);  SAMPLER(sampler_CloudMap);
            TEXTURE2D(_RingMap);   SAMPLER(sampler_RingMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _SolarBody;
                float4 _SolarRadii;
                float4 _SolarRing;
                float4 _SolarEarth;
                float _OmniRadialConservativeDepth;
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
                float3 normalWS   : TEXCOORD1;
                float4 positionOS : TEXCOORD3;
                float3 normalOS   : TEXCOORD4;
            };

            Varyings LitPassVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionOS = input.positionOS.xyz;
                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = OmniRadialRasterClip(OmniRadialInvariantLogicalClip(positionOS), _OmniRadialConservativeDepth);
                    // 照明へはJacobian変形後ではなく、元のLogical/World基底を渡します。
                    output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(positionOS);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                }
                output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
                // uv・normalWS・normalOSは、写像後のclip-Wではなく物理clip-Wで補間する(positionOS.wを掛け、fragmentで割る。
                // DevelopmentDocs/OmniUniversalInvariants.md「手書きRadialシェーダー」)。視線は補間せず、fragmentで物理位置から求める。
                float weight = output.positionOS.w;
                output.normalWS *= weight;
                output.normalOS = input.normalOS * weight;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap) * weight;
                return output;
            }

            void LitPassFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                GasSurfaceCoverage(input.positionCS.xy,_SolarBody.x);
                uint body = (uint)(_SolarBody.x + 0.5);
                uint kind = (uint)(_SolarBody.y + 0.5);
                // 単位直径の球のobject座標(半径0.5)を、直径(2a, 2c, 2b)でスケールした天体固定座標(メートル)。
                float3 unitPosition = input.positionOS.xyz / input.positionOS.w;
                float3 positionLocal = unitPosition * (2.0 * _SolarRadii.xyz);
                float weight = max(input.positionOS.w, 1.0e-30);
                float2 uv = input.uv / weight;
                float3 normalWS = normalize(input.normalWS / weight);
                float3 normalOS = input.normalOS / weight;
                float3 viewWS = normalize(OmniRadialReconstructLogicalViewDirection(input.positionOS));
                half4 baseMap = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
                float3 albedo = baseMap.rgb * _BaseColor.rgb;
                float3 color;

                if (kind == 1)
                {
                    // 太陽: 発光と周縁減光(線形の減光 I(μ) = 1 − 0.6(1 − μ))。
                    float mu = saturate(dot(normalWS, viewWS));
                    color = albedo * _EmissionColor.rgb * (1.0 - 0.6 * (1.0 - mu));
                }
                else
                {
                    float3 normalLocal = SolarEllipsoidNormal(positionLocal, _SolarRadii.xyz);
                    if (kind == 4)
                    {
                        // 実形状のメッシュ: 単位直径の物体空間の法線を、直径(2a, 2c, 2b)のスケールの逆転置で天体固定座標へ。
                        normalLocal = normalize(normalOS / (2.0 * _SolarRadii.xyz));
                    }
                    float3 sunLocal = _SolarSun[body].xyz;
                    float irradiance = _SolarSun[body].w;
                    float sunCosine = dot(normalLocal, sunLocal);
                    float visibility = SolarSunVisibility(body, positionLocal);
                    if (_SolarRing.z > 0.5)
                    {
                        // 土星の環が本体へ落とす影: 太陽へ向かう光線が環の面を通る位置の環の不透明度だけ、太陽光が遮られる。
                        float ringU = SolarRingCoordinate(positionLocal, sunLocal, _SolarRadii.x, _SolarRing.xy);
                        if (ringU >= 0.0)
                        {
                            visibility *= 1.0 - SAMPLE_TEXTURE2D_LOD(_RingMap, sampler_RingMap, float2(ringU, 0.5), 0).a;
                        }
                    }
                    float refracted = _SolarBody.z > 0.5 ? SolarRefractedWeight(body, positionLocal) : 0.0;
                    float3 sunWS = _SolarSunWorld[body].xyz;
                    float3 ambient = float3(0.015, 0.016, 0.02);
                    float3 emission = 0;
                    float cloud = 0;
                    float3 surfaceAlbedo = albedo;
                    float glint = 0;
                    float rim = 0;
                    if (kind == 2)
                    {
                        float land = SAMPLE_TEXTURE2D(_LandMask, sampler_LandMask, uv).r;
                        cloud = saturate(SAMPLE_TEXTURE2D(_CloudMap, sampler_CloudMap, uv).r * _SolarEarth.y);
                        // 霞(大気のレイリー散乱の光路輝度)。昼の反射率の画像は大気を含まず、海がほぼ黒になるため、screen合成で足します。
                        float3 haze = float3(0.02, 0.045, 0.12) * _SolarEarth.x;
                        surfaceAlbedo = 1.0 - (1.0 - surfaceAlbedo) * (1.0 - haze);
                        surfaceAlbedo = lerp(surfaceAlbedo, float3(0.92, 0.93, 0.95), cloud);
                        float water = saturate(1.0 - land) * (1.0 - cloud);
                        // 海面の太陽の照り返し(Blinn-Phong、フレネル反射率0.02)。
                        float3 halfVector = normalize(sunWS + viewWS);
                        float exponent = 4000.0;
                        // 鋭いローブのピークは HDR で大きくなりすぎるので上限を置く（Bloom で白い円板に潰れない）。
                        glint = min(water * 0.02 * (exponent + 2.0) / (2.0 * 3.14159265) * pow(saturate(dot(normalWS, halfVector)), exponent)
                            * saturate(dot(normalWS, sunWS)) * _SolarEarth.w, 6.0);
                        // 夜側の街明かり(昼夜境界より夜側、雲の下では弱める)。
                        float night = smoothstep(0.08, -0.12, sunCosine) * (1.0 - cloud * 0.8);
                        emission = SAMPLE_TEXTURE2D(_NightMap, sampler_NightMap, uv).rgb * _SolarEarth.z * night;
                        // 大気の縁の青い輝き(薄い近似)。
                        rim = pow(1.0 - saturate(dot(normalWS, viewWS)), 4.0) * saturate(sunCosine + 0.15);
                    }
                    float diffuse = saturate(sunCosine) * visibility;
                    // 本影の中は、屈折して届く赤い光を足す(直接光が弱いほど効く)。
                    float3 refractedLight = SOLAR_REFRACTED_TINT * (SOLAR_REFRACTED_BRIGHTNESS * refracted * (1.0 - visibility) * saturate(sunCosine));
                    color = surfaceAlbedo * (irradiance * (diffuse + refractedLight) + ambient) + irradiance * visibility * glint
                        + emission + float3(0.10, 0.24, 0.60) * (irradiance * rim * 0.35 * _SolarEarth.x * (kind == 2 ? 1.0 : 0.0));
                }
                outputColor = half4(color, 1);
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z, _OmniRadialConservativeDepth);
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
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialConservativeDepth.hlsl"

            TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _SolarBody;
                float4 _SolarRadii;
                float4 _SolarRing;
                float4 _SolarEarth;
                float _OmniRadialConservativeDepth;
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
                    output.positionCS = OmniRadialRasterClip(OmniRadialInvariantLogicalClip(input.positionOS.xyz), _OmniRadialConservativeDepth);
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
                GasSurfaceCoverage(input.positionCS.xy,_SolarBody.x);
                outputColor = input.positionCS.z;
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z, _OmniRadialConservativeDepth);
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialConservativeDepth.hlsl"

            TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _SolarBody;
                float4 _SolarRadii;
                float4 _SolarRing;
                float4 _SolarEarth;
                float _OmniRadialConservativeDepth;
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
                    output.positionCS = OmniRadialRasterClip(OmniRadialInvariantLogicalClip(input.positionOS.xyz), _OmniRadialConservativeDepth);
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
                GasSurfaceCoverage(input.positionCS.xy,_SolarBody.x);
                outputColor = half4(normalize(input.normalWS / max(input.positionOS.w, 1.0e-30f)) * 0.5 + 0.5, 0);
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z, _OmniRadialConservativeDepth);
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
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialConservativeDepth.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _SolarBody;
                float4 _SolarRadii;
                float4 _SolarRing;
                float4 _SolarEarth;
                float _OmniRadialConservativeDepth;
            CBUFFER_END
            #define OMNI_PICKING_RASTER_CLIP(value) OmniRadialRasterClip(value, _OmniRadialConservativeDepth)
            #define OMNI_PICKING_FRAGMENT_DEPTH(position, raster) OmniRadialResolveFragmentDepth(position, raster, _OmniRadialConservativeDepth)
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
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialConservativeDepth.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _SolarBody;
                float4 _SolarRadii;
                float4 _SolarRing;
                float4 _SolarEarth;
                float _OmniRadialConservativeDepth;
            CBUFFER_END
            #define OMNI_PICKING_RASTER_CLIP(value) OmniRadialRasterClip(value, _OmniRadialConservativeDepth)
            #define OMNI_PICKING_FRAGMENT_DEPTH(position, raster) OmniRadialResolveFragmentDepth(position, raster, _OmniRadialConservativeDepth)
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
