Shader "Custom/StencilOnly"
{
    Properties
    {
        _Color("Color", Color) = (1,1,1,1)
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
        [HideInInspector] _RadialGlobal_LabelVisible("_RadialGlobal_LabelVisible", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "OmniRadial" = "True"
        }
        LOD 200

        Pass
        {
            Name "StencilOnly"
            ZWrite Off
            ColorMask 0

            Stencil
            {
                Ref 1
                Comp Always
                Pass Replace
            }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniStencilVertex
            #pragma fragment OmniStencilFragment
            #pragma multi_compile _ DOTS_INSTANCING_ON

            // RenderObjects の override material は元の BRG sidecar keyword を継承しません。
            // DOTS variant 自体を BRG 境界として扱い、RadialInject の DOTS property path を有効にします。
            #if defined(DOTS_INSTANCING_ON)
                #define OMNI_BRG_SIDECAR 1
            #endif

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // Override Material はNativeとBRGで同じShaderを共有します。非DOTS variantの
            // Material propertyをSRP Batcherの正規CBufferへ置き、RadialInject側の
            // 独自CBuffer宣言は抑止します。DOTS variantは同名property IDをmetadataから読みます。
            #define OMNI_RADIAL_SHADERGRAPH_PROPERTIES 1
            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float  _RadialGlobal_RadialScale;
                float  _RadialGlobal_Mode;
                float  _RadialGlobal_LinearRadius;
                float  _RadialGlobal_Log2ViewScale;
                float4 _RadialGlobal_EyeRelative;
                float  _RadialGlobal_EyeRelativeExponent;
                float4 _RadialGlobal_ViewRow0;
                float4 _RadialGlobal_ViewRow1;
                float4 _RadialGlobal_ViewRow2;
                float  _RadialGlobal_UseRadialTransform;
                float4 _RadialGlobal_RadialTransformRelative;
                float4 _RadialGlobal_RadialTransformExponents;
                float4 _RadialGlobal_RadialTransformBasisRow0;
                float4 _RadialGlobal_RadialTransformBasisRow1;
                float4 _RadialGlobal_RadialTransformBasisRow2;
                float4 _RadialGlobal_RadialTransformNormalRow0;
                float4 _RadialGlobal_RadialTransformNormalRow1;
                float4 _RadialGlobal_RadialTransformNormalRow2;
                float4 _RadialGlobal_PreviousRadialTransformRelative;
                float4 _RadialGlobal_PreviousRadialTransformExponents;
                float4 _RadialGlobal_PreviousRadialTransformBasisRow0;
                float4 _RadialGlobal_PreviousRadialTransformBasisRow1;
                float4 _RadialGlobal_PreviousRadialTransformBasisRow2;
                float  _RadialGlobal_UseRigidAnchor;
                float  _RadialGlobal_LabelVisible;
            CBUFFER_END

            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialStencilPass.hlsl"
            ENDHLSL
        }
    }
}
