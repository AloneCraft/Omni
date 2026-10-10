// アステリアと衛星の地表（PlanetSurfaceLod のパッチ。材質の _AsteriaBody で天体を切り替える）。Radial（対数圧縮）に対応した不透明シェーダーで、keyword は使いません。
// 区域・灯り・照明は Common/AsteriaLayout.hlsl、Common/AsteriaPatterns.hlsl、Common/AsteriaSurfaceShading.hlsl、頂点と深度は Common/AsteriaSurfacePass.hlsl。
// 全パスで UnityPerMaterial を同一にし、頂点関数は 1 引数（BRG の sidecar 生成の条件）。値は AsteriaShading（C#）が global で書きます。
Shader "Omni/Asteria/AsteriaSurface"
{
    Properties
    {
        [HideInInspector] _SurfaceMorphEnabled("Surface Morph Enabled", Float) = 1
        _AsteriaBody("Body (0 Asteria, 1 Ishua, 2 Noctis)", Vector) = (0, 0, 0, 0)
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
            "RenderType" = "Opaque"
            "UniversalMaterialType" = "Lit"
            "OmniRadial" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Back
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex AsteriaSurfaceVertex
            #pragma fragment AsteriaSurfaceFragment
            #pragma target 4.5
            #define ASTERIA_PASS_FORWARD

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/PlanetSurface/Shaders/SurfaceMorph.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaDepthInvariance.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaCommon.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaLayout.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaPatterns.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaSurfaceShading.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaMoonShading.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaSurfacePass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex AsteriaSurfaceVertex
            #pragma fragment AsteriaSurfaceFragment
            #pragma target 4.5
            #define ASTERIA_PASS_DEPTH_ONLY

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/PlanetSurface/Shaders/SurfaceMorph.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaDepthInvariance.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaCommon.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaSurfacePass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex AsteriaSurfaceVertex
            #pragma fragment AsteriaSurfaceFragment
            #pragma target 4.5
            #define ASTERIA_PASS_DEPTH_NORMALS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/PlanetSurface/Shaders/SurfaceMorph.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaDepthInvariance.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaCommon.hlsl"
            #include "Assets/Development/Asteria/Shaders/Common/AsteriaSurfacePass.hlsl"
            ENDHLSL
        }

        // Scene View の選択（Picking / SceneSelectionPass）。共有の PlanetSurface の選択処理（補間後の位置で判定）を使います。
        Pass
        {
            Name "ScenePickingPass"
            Tags { "LightMode" = "Picking" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex SurfacePickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/PlanetSurface/Shaders/SurfaceMorph.hlsl"
            #include "Assets/Omni/Demo/PlanetSurface/Shaders/SurfacePickingPass.hlsl"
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
            #pragma vertex SurfacePickingVert
            #pragma fragment OmniPickingSelectionFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demo/PlanetSurface/Shaders/SurfaceMorph.hlsl"
            #include "Assets/Omni/Demo/PlanetSurface/Shaders/SurfacePickingPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
