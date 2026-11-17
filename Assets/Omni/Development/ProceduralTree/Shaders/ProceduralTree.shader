// 手続きの木(ProceduralTreeGenerator のメッシュ)。Radial(対数圧縮)と BRG に対応したシェーダーで、keyword は使いません。
// 1 つのシェーダーを、樹皮(切り抜きなし、表だけ)と小枝の板(切り抜き、両面、透け)の 2 つの材質で使います。
// 揺れは頂点関数で動かします(ProceduralTreePass.hlsl)。ベイクした資産では _WindBones = 1 にして、幹と枝はボーンに任せます。
Shader "Omni/ProceduralTree/Tree"
{
    Properties
    {
        [MainTexture] _BaseMap("Albedo (A = coverage)", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        [Normal][NoScaleOffset] _BumpMap("Normal Map", 2D) = "bump" {}
        _NormalStrength("Normal Strength", Range(0, 2)) = 1
        _Cutoff("Alpha Cutoff (0 = off)", Range(0, 1)) = 0
        _Translucency("Translucency", Range(0, 2)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2
        _TreeHeight("Tree Height (m)", Float) = 24
        _TrunkSway("Trunk Sway", Float) = 0.008
        _TrunkFrequency("Trunk Frequency (Hz)", Float) = 0.25
        _BranchSway("Branch Sway", Float) = 0.04
        _BranchFrequency("Branch Frequency (Hz)", Float) = 0.9
        _SprayFlutter("Spray Flutter (m)", Float) = 0.02
        _FlutterFrequency("Flutter Frequency (Hz)", Float) = 4
        _WindBones("Bones Drive Trunk And Branches", Float) = 0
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
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "UniversalMaterialType" = "Lit"
            "OmniRadial" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull [_Cull]
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex ProceduralTreeVertex
            #pragma fragment ProceduralTreeFragment
            #pragma target 4.5
            #define PROCEDURAL_TREE_PASS_FORWARD

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Development/ProceduralTree/Shaders/ProceduralTreePass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull [_Cull]
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex ProceduralTreeVertex
            #pragma fragment ProceduralTreeFragment
            #pragma target 4.5
            #define PROCEDURAL_TREE_PASS_DEPTH_ONLY

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Development/ProceduralTree/Shaders/ProceduralTreePass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }
            Cull [_Cull]
            ZWrite On

            HLSLPROGRAM
            #pragma vertex ProceduralTreeVertex
            #pragma fragment ProceduralTreeFragment
            #pragma target 4.5
            #define PROCEDURAL_TREE_PASS_DEPTH_NORMALS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Development/ProceduralTree/Shaders/ProceduralTreePass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Cull Off
            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ProceduralTreeVertex
            #pragma fragment ProceduralTreeFragment
            #pragma target 4.5
            #define PROCEDURAL_TREE_PASS_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Development/ProceduralTree/Shaders/ProceduralTreePass.hlsl"
            ENDHLSL
        }

        // 木の絵(インポスター)を撮るパス。URP は使わず、ProceduralTreeImpostor が CommandBuffer で直接描く。
        // 揺れなし・光なしで、色(RGB、A = 1)と物体空間の法線(RGB = 法線 × 0.5 + 0.5、A = 樹冠の奥の深さ)を 2 枚へ書く。位置は _ProceduralTreeBakeMatrix(物体 → クリップ)だけで決める
        // (Radial の大域の状態に影響されない)。小枝の切り抜きは本番と同じ _Cutoff で行う。
        Pass
        {
            Name "ImpostorBake"
            Tags { "LightMode" = "ProceduralTreeImpostorBake" }
            Cull Off
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex BakeVertex
            #pragma fragment BakeFragment
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float  _Cutoff;
                float  _Translucency;
                float  _NormalStrength;
                float  _TreeHeight;
                float  _TrunkSway;
                float  _TrunkFrequency;
                float  _BranchSway;
                float  _BranchFrequency;
                float  _SprayFlutter;
                float  _FlutterFrequency;
                float  _WindBones;
            CBUFFER_END
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            float4x4 _ProceduralTreeBakeMatrix;

            struct BakeAttributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 tangentOS : TANGENT; float2 uv : TEXCOORD0; float4 windParams : TEXCOORD3; };
            struct BakeVaryings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 normalOS : TEXCOORD1; float4 tangentOS : TEXCOORD2; float crownDepth : TEXCOORD3; };

            BakeVaryings BakeVertex(BakeAttributes input)
            {
                BakeVaryings output;
                output.positionCS = mul(_ProceduralTreeBakeMatrix, float4(input.positionOS.xyz, 1));
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalOS = input.normalOS;
                output.tangentOS = input.tangentOS;
                output.crownDepth = input.windParams.w;
                return output;
            }

            void BakeFragment(BakeVaryings input, bool frontFace : SV_IsFrontFace, out half4 albedo : SV_Target0, out half4 normal : SV_Target1)
            {
                float4 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                clip(_Cutoff > 0.0 ? color.a - _Cutoff : 1.0);
                float3 n = normalize(input.normalOS);
                float3 t = normalize(input.tangentOS.xyz - n * dot(input.tangentOS.xyz, n) + 1e-6);
                float3 b = cross(n, t) * input.tangentOS.w;
                float3 ts = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _NormalStrength);
                float3 shading = normalize(t * ts.x + b * ts.y + n * ts.z);
                shading = frontFace ? shading : -shading;
                albedo = half4(color.rgb, 1);
                // 法線の A は樹冠の奥の深さ(0 = 外側。葉の陰の近似。ProceduralTreeGenerator.ComputeCrownDepth)
                normal = half4(shading * 0.5 + 0.5, saturate(input.crownDepth));
            }
            ENDHLSL
        }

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
