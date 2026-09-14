Shader "Hidden/OmniVerification/DepthHistory"
{
    Properties
    {
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        [HideInInspector] _VerificationDepthMode("Verification depth mode", Float) = 0
        [HideInInspector] _RadialGlobal_RadialScale("_RadialGlobal_RadialScale", Float) = 1
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 2
        [HideInInspector] _RadialGlobal_LinearRadius("_RadialGlobal_LinearRadius", Float) = 10
        [HideInInspector] _RadialGlobal_Log2ViewScale("_RadialGlobal_Log2ViewScale", Float) = 0
        [HideInInspector] _RadialGlobal_EyeRelative("_RadialGlobal_EyeRelative", Vector) = (0,0,0,0)
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("_RadialGlobal_EyeRelativeExponent", Float) = 0
        [HideInInspector] _RadialGlobal_ViewRow0("_RadialGlobal_ViewRow0", Vector) = (1,0,0,0)
        [HideInInspector] _RadialGlobal_ViewRow1("_RadialGlobal_ViewRow1", Vector) = (0,1,0,0)
        [HideInInspector] _RadialGlobal_ViewRow2("_RadialGlobal_ViewRow2", Vector) = (0,0,-1,0)
        [HideInInspector] _RadialGlobal_UseRadialTransform("_RadialGlobal_UseRadialTransform", Float) = 0
        [HideInInspector] _RadialGlobal_RadialTransformRelative("_RadialGlobal_RadialTransformRelative", Vector) = (0,0,0,0)
        [HideInInspector] _RadialGlobal_RadialTransformExponents("_RadialGlobal_RadialTransformExponents", Vector) = (0,0,0,0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0("_RadialGlobal_RadialTransformBasisRow0", Vector) = (1,0,0,0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1("_RadialGlobal_RadialTransformBasisRow1", Vector) = (0,1,0,0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2("_RadialGlobal_RadialTransformBasisRow2", Vector) = (0,0,1,0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0("_RadialGlobal_RadialTransformNormalRow0", Vector) = (1,0,0,0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1("_RadialGlobal_RadialTransformNormalRow1", Vector) = (0,1,0,0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2("_RadialGlobal_RadialTransformNormalRow2", Vector) = (0,0,1,0)
        [HideInInspector] _RadialGlobal_UseRigidAnchor("_RadialGlobal_UseRigidAnchor", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline"="UniversalPipeline"
            "RenderType"="Opaque"
            "ScaleSpaceRadial"="True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float _VerificationDepthMode;
        CBUFFER_END

        struct VerificationAttributes
        {
            float4 positionOS : POSITION;
        };

        struct VerificationVaryings
        {
            float4 positionCS : SV_POSITION;
            float4 logicalPosition : TEXCOORD0;
            float depthBasis : TEXCOORD1;
        };

        float VerificationOldDepthBasis(float3 positionOS)
        {
            float3 mappedView = ScaleSpaceRadialCameraRelativeToView(
                ScaleSpaceRadialObjectToCameraRelative(positionOS));
            float eyeDepth = -mappedView.z;
            if (!(eyeDepth > 1.0e-20f))
            {
                return 0.0f;
            }
            return unity_OrthoParams.w > 0.5f ? eyeDepth : rcp(eyeDepth);
        }

        float4 Verification53DepthPosition(float3 positionOS)
        {
            if (!ScaleSpaceRadialUsesLogicalTransform() || unity_OrthoParams.w > 0.5f ||
                ScaleSpaceRadialUseRigidAnchorValue() > 0.5f)
            {
                return float4(positionOS, 1.0f);
            }
            RadialMapSample eye = ScaleSpaceRadialEyeSample();
            if (dot(eye.mappedRelative, eye.mappedRelative) > 1.0e-12f)
            {
                return float4(positionOS, 1.0f);
            }
            float3 raw;
            float3 origin;
            float exponent;
            float originExponent;
            ScaleSpaceRadialLogicalEyePosition(positionOS, raw, exponent);
            ScaleSpaceRadialLogicalEyePosition(float3(0,0,0), origin, originExponent);
            float eyeZ = -ScaleSpaceRadialCameraRelativeToView(raw).z;
            float mappedZ = -ScaleSpaceRadialCameraRelativeToView(
                ScaleSpaceRadialObjectToCameraRelative(positionOS)).z;
            if (!(eyeZ > 1.0e-20f) || !(mappedZ > 1.0e-20f))
            {
                return float4(positionOS, 1.0f);
            }
            float weight = exp2(clamp(
                log2(mappedZ) - log2(eyeZ) + originExponent - exponent,
                -100.0f,
                100.0f));
            return float4(positionOS * weight, weight);
        }

        VerificationVaryings VerificationVertex(VerificationAttributes input)
        {
            VerificationVaryings output = (VerificationVaryings)0;
            float3 positionOS = input.positionOS.xyz;
            float3 mapped = ScaleSpaceRadialObjectToCameraRelative(positionOS);
            output.positionCS = ScaleSpaceRadialCameraRelativeToHClip(mapped);
            output.depthBasis = VerificationOldDepthBasis(positionOS);
            output.logicalPosition = _VerificationDepthMode >= 1.5f
                ? Verification53DepthPosition(positionOS)
                : float4(positionOS, 1.0f);
            return output;
        }

        float VerificationRatioDepth(
            float3 interpolatedPositionOS,
            float rasterDepth,
            float interpolatedDepthBasis)
        {
            if (!ScaleSpaceRadialUsesLogicalTransform())
            {
                return rasterDepth;
            }
            float3 mappedView = ScaleSpaceRadialCameraRelativeToView(
                ScaleSpaceRadialObjectToCameraRelative(interpolatedPositionOS));
            float actualEyeDepth = -mappedView.z;
            if (!(actualEyeDepth > 1.0e-20f))
            {
                return rasterDepth;
            }
            float ratio;
            if (unity_OrthoParams.w > 0.5f)
            {
                float interpolatedFromFar = interpolatedDepthBasis - _ProjectionParams.z;
                if (!(abs(interpolatedFromFar) > 1.0e-20f))
                {
                    return rasterDepth;
                }
                ratio = (actualEyeDepth - _ProjectionParams.z) / interpolatedFromFar;
            }
            else
            {
                if (!(interpolatedDepthBasis > 1.0e-20f))
                {
                    return rasterDepth;
                }
                ratio = rcp(actualEyeDepth) / interpolatedDepthBasis;
            }
            float farDepth = _ZBufferParams.x > 0.0f ? 0.0f : 1.0f;
            return saturate(farDepth + (rasterDepth - farDepth) * ratio);
        }

        float VerificationResolveDepth(VerificationVaryings input, bool depthPrepass)
        {
            if (_VerificationDepthMode < 0.5f)
            {
                return input.positionCS.z;
            }
            if (_VerificationDepthMode < 1.5f)
            {
                // 635c9611以前の不一致を再現するため、深度プリパスだけ通常ラスタ深度を使います。
                return depthPrepass
                    ? input.positionCS.z
                    : VerificationRatioDepth(
                        input.logicalPosition.xyz,
                        input.positionCS.z,
                        input.depthBasis);
            }
            return ScaleSpaceRadialResolveFragmentDepth(
                input.logicalPosition,
                input.positionCS.z);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZWrite On
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VerificationVertex
            #pragma fragment VerificationFragment
            void VerificationFragment(
                VerificationVaryings input,
                out half4 color : SV_Target,
                out float depth : SV_Depth)
            {
                color = _BaseColor;
                depth = VerificationResolveDepth(input, false);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VerificationVertex
            #pragma fragment VerificationDepthFragment
            void VerificationDepthFragment(
                VerificationVaryings input,
                out half4 color : SV_Target,
                out float depth : SV_Depth)
            {
                color = 0;
                depth = VerificationResolveDepth(input, true);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormalsOnly" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VerificationVertex
            #pragma fragment VerificationDepthNormalsFragment
            void VerificationDepthNormalsFragment(
                VerificationVaryings input,
                out half4 color : SV_Target,
                out float depth : SV_Depth)
            {
                color = half4(0.5h, 0.5h, 1.0h, 0.0h);
                depth = VerificationResolveDepth(input, true);
            }
            ENDHLSL
        }
    }
}
