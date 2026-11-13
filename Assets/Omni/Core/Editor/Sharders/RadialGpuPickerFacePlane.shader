// GPU ピッカーの新方式(面と視線の交点)。見えている描画が新方式の SubShader を持つ材質(HlslRadialFacePlaneRewrite が作る生成シェーダー)だけに使う。
// 3 頂点の値を読める環境(DX12)では先頭の SubShader(新方式)、読めない環境では 2 つ目(今の方式)が選ばれ、見えている描画と同じ規則で同じ方式になる。
Shader "Hidden/Omni/RadialGpuPickerFacePlane"
{
    Properties
    {
        _SelectionID("Selection ID", Vector) = (0, 0, 0, 0)
        [HideInInspector] _OmniRadialConservativeDepth("Conservative Radial Depth", Float) = 0
        [HideInInspector] _OmniPickerZTest("Picker ZTest", Float) = 4
        [HideInInspector] _OmniPickerCull("Picker Cull", Float) = 2
        [HideInInspector] _RadialGlobal_RadialScale("Radial Scale", Float) = 1
        [HideInInspector] _RadialGlobal_Mode("Radial Mode", Float) = 2
        [HideInInspector] _RadialGlobal_LinearRadius("Linear Radius", Float) = 10
        [HideInInspector] _RadialGlobal_Log2ViewScale("Log2 View Scale", Float) = 0
        [HideInInspector] _RadialGlobal_EyeRelative("Eye Relative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("Eye Exponent", Float) = 0
        [HideInInspector] _RadialGlobal_ViewRow0("View Row 0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow1("View Row 1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow2("View Row 2", Vector) = (0, 0, -1, 0)
        [HideInInspector] _RadialGlobal_UseRadialTransform("Use Transform", Float) = 0
        [HideInInspector] _RadialGlobal_RadialTransformRelative("Transform Relative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformExponents("Transform Exponents", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0("Basis Row 0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1("Basis Row 1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2("Basis Row 2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0("Normal Row 0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1("Normal Row 1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2("Normal Row 2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_UseRigidAnchor("Rigid Anchor", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Pass
        {
            Name "OmniRadialGpuPicker"
            ZWrite On
            ZTest [_OmniPickerZTest]
            Cull [_OmniPickerCull]
            ColorMask RGBA

            HLSLPROGRAM
            #pragma target 4.5
            #pragma use_dxc
            #pragma require barycentrics
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4x4 _OmniPickerProjection;
            float4x4 _OmniPickerViewProjection;
            #define OMNI_RADIAL_DEPTH_PROJECTION _OmniPickerProjection
            #define OMNI_RADIAL_PICKER_PROJECTION 1
            #define OMNI_FACE_PLANE_PICKING 1
            #include "../../Runtime/Sharders/RadialInject.hlsl"
            #include "../../Runtime/Sharders/RadialConservativeDepth.hlsl"
            float _OmniRadialConservativeDepth;
            #define OMNI_PICKING_RASTER_CLIP(value) OmniRadialRasterClip(value, _OmniRadialConservativeDepth)
            #define OMNI_PICKING_FRAGMENT_DEPTH(position, raster) OmniRadialResolveFragmentDepth(position, raster, _OmniRadialConservativeDepth)
            #include "../../Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Pass
        {
            Name "OmniRadialGpuPicker"
            ZWrite On
            ZTest [_OmniPickerZTest]
            Cull [_OmniPickerCull]
            ColorMask RGBA

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4x4 _OmniPickerProjection;
            float4x4 _OmniPickerViewProjection;
            #define OMNI_RADIAL_DEPTH_PROJECTION _OmniPickerProjection
            #define OMNI_RADIAL_PICKER_PROJECTION 1
            #include "../../Runtime/Sharders/RadialInject.hlsl"
            #include "../../Runtime/Sharders/RadialConservativeDepth.hlsl"
            float _OmniRadialConservativeDepth;
            #define OMNI_PICKING_RASTER_CLIP(value) OmniRadialRasterClip(value, _OmniRadialConservativeDepth)
            #define OMNI_PICKING_FRAGMENT_DEPTH(position, raster) OmniRadialResolveFragmentDepth(position, raster, _OmniRadialConservativeDepth)
            #include "../../Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }
    }
}
