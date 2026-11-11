Shader "Hidden/Omni/Radial Camera Motion Vectors"
{
    SubShader
    {
        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
            #include "RadialInject.hlsl"
            #include "RadialDepthEncoding.hlsl"

            struct Attributes
            {
                uint vertexID : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                output.texcoord = GetFullScreenTriangleTexCoord(input.vertexID);
                return output;
            }

            float3 OmniRadialPreviousCameraRelative(
                float3 currentMappedCameraRelative)
            {
                float4 currentState = OmniRadialCameraStateValue();
                float4 currentCurve = OmniRadialCameraCurveValue();
                float4 currentEye = OmniRadialCameraEyeRelativeValue();
                bool currentPresentationEye = currentState.z > 0.5f;
                bool currentFixedComparisonEye = currentState.z < -0.5f;

                RadialMapSample currentEyeSample;
                if (currentPresentationEye)
                {
                    currentEyeSample = RadialSampleRelativeExponent(
                        float3(0.0f, 0.0f, 0.0f), 0.0f,
                        currentCurve.x, currentCurve.y,
                        currentCurve.z, currentCurve.w);
                }
                else
                {
                    currentEyeSample = RadialSampleRelativeExponent(
                        currentEye.xyz, currentEye.w,
                        currentFixedComparisonEye ? 1.0f : currentCurve.x,
                        currentFixedComparisonEye
                            ? OMNI_RADIAL_MODE_IDENTITY
                            : currentCurve.y,
                        currentCurve.z,
                        currentFixedComparisonEye ? 0.0f : currentCurve.w);
                }

                float3 objectMantissa;
                float objectExponent;
                RadialUnmapRelativeExponent(
                    currentMappedCameraRelative + currentEyeSample.mappedRelative,
                    currentCurve.x, currentCurve.y,
                    currentCurve.z, currentCurve.w,
                    objectMantissa, objectExponent);
                if (currentPresentationEye)
                {
                    float3 restoredMantissa;
                    float restoredExponent;
                    RadialAddExponentVectors(
                        objectMantissa, objectExponent,
                        currentEye.xyz, currentEye.w,
                        restoredMantissa, restoredExponent);
                    objectMantissa = restoredMantissa;
                    objectExponent = restoredExponent;
                }

                // current warp center基準からprevious warp center基準へ、centerの移動量を1回足して
                // 移します。world originを中継すると、原点から遠いとき近い物体の位置がfloat仮数から消えます。
                float4 centerShift = OmniRadialCameraPreviousCenterShiftValue();
                float3 previousRelativeMantissa;
                float previousRelativeExponent;
                RadialAddExponentVectors(
                    objectMantissa, objectExponent,
                    centerShift.xyz, centerShift.w,
                    previousRelativeMantissa, previousRelativeExponent);
                objectMantissa = previousRelativeMantissa;
                objectExponent = previousRelativeExponent;

                float4 previousState = OmniRadialCameraPreviousStateValue();
                float4 previousCurve = OmniRadialCameraPreviousCurveValue();
                float4 previousEye = OmniRadialCameraPreviousEyeRelativeValue();
                bool previousPresentationEye = previousState.z > 0.5f;
                bool previousFixedComparisonEye = previousState.z < -0.5f;
                if (previousPresentationEye)
                {
                    float3 shiftedMantissa;
                    float shiftedExponent;
                    RadialAddExponentVectors(
                        objectMantissa, objectExponent,
                        -previousEye.xyz, previousEye.w,
                        shiftedMantissa, shiftedExponent);
                    objectMantissa = shiftedMantissa;
                    objectExponent = shiftedExponent;
                }

                float3 previousObjectMapped = RadialMapRelativeExponent(
                    objectMantissa, objectExponent,
                    previousCurve.x, previousCurve.y,
                    previousCurve.z, previousCurve.w);
                if (previousPresentationEye)
                {
                    return previousObjectMapped;
                }

                float3 previousEyeMapped = RadialMapRelativeExponent(
                    previousEye.xyz, previousEye.w,
                    previousFixedComparisonEye ? 1.0f : previousCurve.x,
                    previousFixedComparisonEye
                        ? OMNI_RADIAL_MODE_IDENTITY
                        : previousCurve.y,
                    previousCurve.z,
                    previousFixedComparisonEye ? 0.0f : previousCurve.w);
                return previousObjectMapped - previousEyeMapped;
            }

            float3 OmniRadialPreviousCameraRelativeToView(float3 cameraRelative)
            {
                return float3(
                    dot(OmniRadialCameraPreviousViewRow0Value().xyz, cameraRelative),
                    dot(OmniRadialCameraPreviousViewRow1Value().xyz, cameraRelative),
                    dot(OmniRadialCameraPreviousViewRow2Value().xyz, cameraRelative));
            }

            float4 OmniRadialCurrentMotionClip(float3 cameraRelative)
            {
                if (unity_OrthoParams.w > 0.5f)
                {
                    return mul(UNITY_MATRIX_P, float4(
                        OmniRadialCameraRelativeToView(cameraRelative), 1.0f));
                }

                return mul(
                    _NonJitteredViewProjMatrix, float4(cameraRelative, 0.0f));
            }

            float4 OmniRadialPreviousMotionClip(float3 cameraRelative)
            {
                if (unity_OrthoParams.w > 0.5f)
                {
                    return mul(UNITY_MATRIX_P, float4(
                        OmniRadialPreviousCameraRelativeToView(cameraRelative), 1.0f));
                }

                return mul(_PrevViewProjMatrix, float4(cameraRelative, 0.0f));
            }

            half4 Frag(Varyings input, out float outDepth : SV_Depth) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float depth = LoadSceneDepth(uv * _CameraDepthTexture_TexelSize.zw);
                outDepth = depth;

            #if !UNITY_REVERSED_Z
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, SampleSceneDepth(uv).x);
            #endif

            #if defined(SUPPORTS_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
                UNITY_BRANCH if (_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
                {
                    uv = RemapFoveatedRenderingNonUniformToLinear(uv);
                }
            #endif

                float3 posWS = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                float4 posCS;
                float4 prevPosCS;
                if (OmniRadialCameraStateValue().x > 0.5f)
                {
                    float3 currentMappedCameraRelative;
                    if (OmniRadialSplitProjectionEnabled())
                    {
                        float eyeDepth = OmniRadialDecodePerspectiveEyeDepth(
                            outDepth, OmniRadialMappedProjectionDepthRow());
                        float3 mappedView = OmniRadialReconstructPerspectiveView(
                            UNITY_MATRIX_I_P, ComputeClipSpacePosition(uv, depth), eyeDepth);
                        currentMappedCameraRelative = mul((float3x3)UNITY_MATRIX_I_V, mappedView);
                    }
                    else
                    {
                        currentMappedCameraRelative = posWS - GetCurrentViewPosition();
                    }
                    posCS = OmniRadialCurrentMotionClip(
                        currentMappedCameraRelative);
                    prevPosCS = OmniRadialCameraPreviousStateValue().x > 0.5f
                        ? OmniRadialPreviousMotionClip(
                            OmniRadialPreviousCameraRelative(
                                currentMappedCameraRelative))
                        : posCS;
                }
                else
                {
                    // 通常CameraはURP 17.5標準shaderと同じworld-space式へ戻します。
                    posCS = mul(_NonJitteredViewProjMatrix, float4(posWS, 1.0f));
                    prevPosCS = mul(_PrevViewProjMatrix, float4(posWS, 1.0f));
                }

                float2 posNDC = posCS.xy * rcp(posCS.w);
                float2 prevPosNDC = prevPosCS.xy * rcp(prevPosCS.w);
                float2 velocity;
            #if defined(SUPPORTS_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
                UNITY_BRANCH if (_FOVEATED_RENDERING_NON_UNIFORM_RASTER)
                {
                    float2 posUV = RemapFoveatedRenderingResolve(
                        posNDC * 0.5f + 0.5f);
                    float2 prevPosUV = RemapFoveatedRenderingPrevFrameLinearToNonUniform(
                        prevPosNDC * 0.5f + 0.5f);
                    velocity = posUV - prevPosUV;
                #if UNITY_UV_STARTS_AT_TOP
                    velocity.y = -velocity.y;
                #endif
                }
                else
            #endif
                {
                    velocity = posNDC - prevPosNDC;
                #if UNITY_UV_STARTS_AT_TOP
                    velocity.y = -velocity.y;
                #endif
                    velocity.xy *= 0.5f;
                }

                return float4(velocity, 0.0f, 0.0f);
            }
        ENDHLSL

        // URP の Camera Motion Vectors。深度の前処理の直後に全画面へ描く(pass 0 を使う)。
        Pass
        {
            Name "Camera Motion Vectors"

            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }

        // URP の Camera Motion Vectors の後に、深度を書いた描画(VirtualGeometry の地形など、注入点が深度の前処理より後)の画素だけを描き直す。
        // 計算は pass 0 と同じ。深度は更新後の深度を書き、motion vector の深度より手前になった画素だけを通す(Less)。
        // 物体の MotionVectors パスが書いた画素(深度が同じ)と、後から描いた物より手前の画素は上書きしない。
        Pass
        {
            Name "Camera Motion Vectors Late Depth"

            Cull Off
            ZWrite On
            ZTest Less

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
