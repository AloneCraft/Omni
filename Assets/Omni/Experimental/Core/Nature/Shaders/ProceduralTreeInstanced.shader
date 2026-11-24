// 手続きの木のまとめ描き(Omni/ProceduralTree/Tree と同じ見た目)。地球の EarthForestBatch が、区画ごとに (形, submesh, 材質) の組で
// DrawMeshInstancedProcedural で描きます。物体空間は区画の局所で、木ごとの位置・大きさ・向き・揺れの位相は _TreeInstances から引きます
// (ProceduralTreePass.hlsl の PROCEDURAL_TREE_INSTANCED)。Radial の値は区画ごとに MaterialPropertyBlock で受け取ります。
// 段は色(ForwardLit)、奥行き(DepthOnly)、奥行きと法線(DepthNormals)だけで、URP が自分で描く Renderer には使いません。
Shader "Omni/ProceduralTree/TreeInstanced"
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
            #define PROCEDURAL_TREE_INSTANCED
            #define PROCEDURAL_TREE_PASS_FORWARD

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Experimental/Core/Nature/Shaders/ProceduralTreePass.hlsl"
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
            #define PROCEDURAL_TREE_INSTANCED
            #define PROCEDURAL_TREE_PASS_DEPTH_ONLY

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Experimental/Core/Nature/Shaders/ProceduralTreePass.hlsl"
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
            #define PROCEDURAL_TREE_INSTANCED
            #define PROCEDURAL_TREE_PASS_DEPTH_NORMALS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Experimental/Core/Nature/Shaders/ProceduralTreePass.hlsl"
            ENDHLSL
        }
    }
}
