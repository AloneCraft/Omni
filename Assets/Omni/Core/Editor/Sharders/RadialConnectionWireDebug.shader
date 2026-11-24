// Standard/Radial比較表示の対応頂点を結ぶ、GPU接続線専用シェーダーです。
// 両端をそれぞれのLogical camera-relative packetから計算し、巨大な絶対world floatを
// 経由しません。
Shader "Hidden/Omni/RadialConnectionWireDebug"
{
    Properties
    {
        _Color("Color", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
        }

        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ConnectionWireVertex
            #pragma fragment ConnectionWireFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../../Runtime/Sharders/RadialWarp.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                // x = 散らして選ぶ歩幅(0 なら全頂点を順に使う)、y = 頂点数。線が多すぎると対応が読めないので、
                // 1 つの物から引く線を少数に絞り、頂点番号 i の線は元の頂点 (i × 歩幅) % 頂点数 から引く。
                float4 _ConnectionSample;

                float4 _StandardCurve;
                float4 _StandardEyeRelative;
                float _StandardEyeRelativeExponent;
                float4 _StandardViewRow0;
                float4 _StandardViewRow1;
                float4 _StandardViewRow2;
                float4 _StandardTransformRelative;
                float4 _StandardTransformExponents;
                float4 _StandardTransformBasisRow0;
                float4 _StandardTransformBasisRow1;
                float4 _StandardTransformBasisRow2;

                float4 _RadialCurve;
                float4 _RadialEyeRelative;
                float _RadialEyeRelativeExponent;
                float4 _RadialViewRow0;
                float4 _RadialViewRow1;
                float4 _RadialViewRow2;
                float4 _RadialTransformRelative;
                float4 _RadialTransformExponents;
                float4 _RadialTransformBasisRow0;
                float4 _RadialTransformBasisRow1;
                float4 _RadialTransformBasisRow2;
            CBUFFER_END

            StructuredBuffer<float3> _Positions;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            float3 ComparisonMappedRelative(
                float3 positionOS,
                float4 curve,
                float4 eyeRelative,
                float eyeRelativeExponent,
                float4 transformRelative,
                float4 transformExponents,
                float4 basisRow0,
                float4 basisRow1,
                float4 basisRow2)
            {
                float3 localMantissa = float3(
                    dot(basisRow0.xyz, positionOS),
                    dot(basisRow1.xyz, positionOS),
                    dot(basisRow2.xyz, positionOS));

                float3 objectMantissa;
                float objectExponent;
                RadialAddExponentVectors(
                    transformRelative.xyz,
                    transformExponents.x,
                    localMantissa,
                    transformExponents.y,
                    objectMantissa,
                    objectExponent);

                if (eyeRelative.w > 0.5f)
                {
                    float3 correctedMantissa;
                    float correctedExponent;
                    RadialAddExponentVectors(
                        objectMantissa,
                        objectExponent,
                        -eyeRelative.xyz,
                        eyeRelativeExponent,
                        correctedMantissa,
                        correctedExponent);
                    return RadialSampleRelativeExponent(
                        correctedMantissa,
                        correctedExponent,
                        curve.x,
                        curve.y,
                        curve.z,
                        curve.w).mappedRelative;
                }

                RadialMapSample objectSample = RadialSampleRelativeExponent(
                    objectMantissa,
                    objectExponent,
                    curve.x,
                    curve.y,
                    curve.z,
                    curve.w);
                if (eyeRelative.w < -0.5f)
                {
                    float3 physicalEye = eyeRelative.xyz * exp2(clamp(
                        eyeRelativeExponent,
                        -126.0f,
                        126.0f));
                    return objectSample.mappedRelative - physicalEye;
                }
                RadialMapSample eyeSample = RadialSampleRelativeExponent(
                    eyeRelative.xyz,
                    eyeRelativeExponent,
                    curve.x,
                    curve.y,
                    curve.z,
                    curve.w);
                return objectSample.mappedRelative - eyeSample.mappedRelative;
            }

            float4 ComparisonToClip(
                float3 cameraRelative,
                float4 viewRow0,
                float4 viewRow1,
                float4 viewRow2)
            {
                float3 positionVS = float3(
                    dot(viewRow0.xyz, cameraRelative),
                    dot(viewRow1.xyz, cameraRelative),
                    dot(viewRow2.xyz, cameraRelative));
                return mul(UNITY_MATRIX_P, float4(positionVS, 1.0f));
            }

            Varyings ConnectionWireVertex(uint vertexID : SV_VertexID)
            {
                Varyings output;
                uint sampleIndex = vertexID >> 1;
                uint sourceCount = max((uint)_ConnectionSample.y, 1u);
                uint srcIndex = _ConnectionSample.x > 0.5f
                    ? (sampleIndex * (uint)_ConnectionSample.x) % sourceCount
                    : sampleIndex;
                bool isRadial = (vertexID & 1u) != 0u;
                float3 positionOS = _Positions[srcIndex];

                if (isRadial)
                {
                    float3 radial = ComparisonMappedRelative(
                        positionOS,
                        _RadialCurve,
                        _RadialEyeRelative,
                        _RadialEyeRelativeExponent,
                        _RadialTransformRelative,
                        _RadialTransformExponents,
                        _RadialTransformBasisRow0,
                        _RadialTransformBasisRow1,
                        _RadialTransformBasisRow2);
                    output.positionCS = ComparisonToClip(
                        radial,
                        _RadialViewRow0,
                        _RadialViewRow1,
                        _RadialViewRow2);
                }
                else
                {
                    float3 standard = ComparisonMappedRelative(
                        positionOS,
                        _StandardCurve,
                        _StandardEyeRelative,
                        _StandardEyeRelativeExponent,
                        _StandardTransformRelative,
                        _StandardTransformExponents,
                        _StandardTransformBasisRow0,
                        _StandardTransformBasisRow1,
                        _StandardTransformBasisRow2);
                    output.positionCS = ComparisonToClip(
                        standard,
                        _StandardViewRow0,
                        _StandardViewRow1,
                        _StandardViewRow2);
                }
                return output;
            }

            half4 ConnectionWireFragment(Varyings input) : SV_TARGET
            {
                return _Color;
            }
            ENDHLSL
        }
    }
}
