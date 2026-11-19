// 遠くの木の絵(インポスター。EarthGroundScatter の遠くの木の区画)。Radial(対数圧縮)と BRG に対応し、keyword は使いません。
// 木 1 本 = 四角形 1 つを、頂点関数で目へ向け、木の絵(ProceduralTreeImpostorAtlas。global の絵)から近い 2 方位を混ぜて描きます。
// 照明は近くの手続きの木と同じ形の式で、太陽の光は岩と同じく大気の透過率・雲の影・山の影を掛けます(EarthTreeImpostorPass.hlsl)。
Shader "Omni/Earth/EarthTreeImpostor"
{
    Properties
    {
        [NoScaleOffset] _BaseMap("Unused", 2D) = "white" {}
        _EarthTreeImpostorToneRange("Tone Range", Range(0, 1)) = 0.3
        _EarthTreeImpostorCutoff("Coverage Cutoff", Range(0, 1)) = 0.5
        _EarthTreeImpostorTranslucency("Leaf Translucency", Range(0, 2)) = 0.6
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
            // GBuffer に物理照明位置を保存しないため、Forward 照明だけを使います。
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Off
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex EarthTreeImpostorVertex
            #pragma fragment EarthTreeImpostorFragment
            #pragma target 4.5
            #define EARTH_TREE_IMPOSTOR_PASS_FORWARD

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthFrame.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthAtmosphere.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthClouds.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthRegion.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthTreeImpostorPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex EarthTreeImpostorVertex
            #pragma fragment EarthTreeImpostorFragment
            #pragma target 4.5
            #define EARTH_TREE_IMPOSTOR_PASS_DEPTH_ONLY

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthTreeImpostorPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }
            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma vertex EarthTreeImpostorVertex
            #pragma fragment EarthTreeImpostorFragment
            #pragma target 4.5
            #define EARTH_TREE_IMPOSTOR_PASS_DEPTH_NORMALS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthTreeImpostorPass.hlsl"
            ENDHLSL
        }

        // Scene View の選択(Picking / SceneSelectionPass)。Omni 共通の Radial の選択処理を使います。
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
