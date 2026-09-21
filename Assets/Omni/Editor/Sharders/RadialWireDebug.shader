// Standard/Radial比較表示のWireframe専用シェーダーです。
// Shading本体と同じLogical camera-relative packetを使い、巨大な絶対world floatや
// unity_ObjectToWorldを表示座標の正本にしません。
Shader "Hidden/Omni/RadialWireDebug"
{
    Properties
    {
        _Color("Color", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        Cull Off
        ZWrite On

        Pass
        {
            HLSLPROGRAM
            #pragma vertex RadialWireVertex
            #pragma fragment RadialWireFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _ComparisonCurve;
                float4 _ComparisonEyeRelative;
                float _ComparisonEyeRelativeExponent;
                float4 _ComparisonViewRow0;
                float4 _ComparisonViewRow1;
                float4 _ComparisonViewRow2;
                float4 _ComparisonTransformRelative;
                float4 _ComparisonTransformExponents;
                float4 _ComparisonTransformBasisRow0;
                float4 _ComparisonTransformBasisRow1;
                float4 _ComparisonTransformBasisRow2;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            float3 ComparisonMappedRelative(float3 positionOS)
            {
                float3 localMantissa = float3(
                    dot(_ComparisonTransformBasisRow0.xyz, positionOS),
                    dot(_ComparisonTransformBasisRow1.xyz, positionOS),
                    dot(_ComparisonTransformBasisRow2.xyz, positionOS));

                float3 objectMantissa;
                float objectExponent;
                RadialAddExponentVectors(
                    _ComparisonTransformRelative.xyz,
                    _ComparisonTransformExponents.x,
                    localMantissa,
                    _ComparisonTransformExponents.y,
                    objectMantissa,
                    objectExponent);

                // 自己中心Orbitの表示残差packetでは、残差を写像前に対象から引き、
                // eye側は原点として扱う。本番RadialInject.hlslと同じ契約です。
                if (_ComparisonEyeRelative.w > 0.5f)
                {
                    float3 correctedMantissa;
                    float correctedExponent;
                    RadialAddExponentVectors(
                        objectMantissa,
                        objectExponent,
                        -_ComparisonEyeRelative.xyz,
                        _ComparisonEyeRelativeExponent,
                        correctedMantissa,
                        correctedExponent);
                    return RadialSampleRelativeExponent(
                        correctedMantissa,
                        correctedExponent,
                        _ComparisonCurve.x,
                        _ComparisonCurve.y,
                        _ComparisonCurve.z,
                        _ComparisonCurve.w).mappedRelative;
                }

                RadialMapSample objectSample = RadialSampleRelativeExponent(
                    objectMantissa,
                    objectExponent,
                    _ComparisonCurve.x,
                    _ComparisonCurve.y,
                    _ComparisonCurve.z,
                    _ComparisonCurve.w);
                if (_ComparisonEyeRelative.w < -0.5f)
                {
                    float3 physicalEye = _ComparisonEyeRelative.xyz * exp2(clamp(
                        _ComparisonEyeRelativeExponent,
                        -126.0f,
                        126.0f));
                    return objectSample.mappedRelative - physicalEye;
                }
                RadialMapSample eyeSample = RadialSampleRelativeExponent(
                    _ComparisonEyeRelative.xyz,
                    _ComparisonEyeRelativeExponent,
                    _ComparisonCurve.x,
                    _ComparisonCurve.y,
                    _ComparisonCurve.z,
                    _ComparisonCurve.w);
                return objectSample.mappedRelative - eyeSample.mappedRelative;
            }

            Varyings RadialWireVertex(Attributes input)
            {
                Varyings output;
                float3 cameraRelative = ComparisonMappedRelative(input.positionOS.xyz);
                float3 positionVS = float3(
                    dot(_ComparisonViewRow0.xyz, cameraRelative),
                    dot(_ComparisonViewRow1.xyz, cameraRelative),
                    dot(_ComparisonViewRow2.xyz, cameraRelative));
                output.positionCS = mul(UNITY_MATRIX_P, float4(positionVS, 1.0f));
                return output;
            }

            half4 RadialWireFragment(Varyings input) : SV_TARGET
            {
                return _Color;
            }
            ENDHLSL
        }
    }
}
