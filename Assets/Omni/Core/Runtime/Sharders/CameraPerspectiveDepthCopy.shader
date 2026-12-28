Shader "Hidden/Omni/CameraPerspectiveDepthCopy"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        HLSLINCLUDE
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "RadialScreenSpace.hlsl"
            #include "RadialScenePhysicalDepth.hlsl"

            TEXTURE2D_X_FLOAT(_OmniLinearDepthSource);
            float4 _OmniDepthSampleLinearRange;
            float4 _OmniDepthSamplePerspectiveRow;

            struct Attributes
            {
                uint vertexID : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_Position;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                return output;
            }

            float LoadDepth(Varyings input)
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return LOAD_TEXTURE2D_X(_OmniLinearDepthSource, (int2)input.positionCS.xy).r;
            }

            float FragConvert(Varyings input) : SV_Target
            {
                if (OmniH2Active(_OmniDepthSampleLinearRange))
                {
                    float raw = LoadDepth(input);
                    if (raw == 0.0f) return 0.0f;
                    float2 uv = input.positionCS.xy / _ScaledScreenParams.xy;
                    float4 clip = ComputeClipSpacePosition(uv, 0.5f);
                    float3 ray = OmniRadialReconstructPerspectiveView(UNITY_MATRIX_I_P,clip,1.0f);
                    float eye = OmniH2DecodeMapped(raw,_OmniDepthSampleLinearRange,length(ray));
                    float4 row = _OmniDepthSamplePerspectiveRow;
                    return saturate((row.w - row.z * eye) / eye);
                }
                return OmniRadialLinearToPerspectiveDepth(LoadDepth(input), _OmniDepthSampleLinearRange,
                    _OmniDepthSamplePerspectiveRow);
            }

            // URP の標準の効果（被写界深度、画面の反射、カメラの動きの Motion Blur など）は、カメラの near・far の透視深度として読む。写像後の深度のままでは
            // 別の距離になるので、物理の奥行きへ戻し、同じ目盛り（_ZBufferParams）で書く。
            float LoadPhysicalDepth(Varyings input)
            {
                float raw = LoadDepth(input);
            #if UNITY_REVERSED_Z
                bool empty = raw <= 0.0f;
            #else
                bool empty = raw >= 1.0f;
            #endif
                if (empty || !OmniRadialScreenEnabled() || unity_OrthoParams.w > 0.5f)
                    return raw;
                float2 uv = input.positionCS.xy / _ScaledScreenParams.xy;
                float3 mappedView = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
                    ComputeClipSpacePosition(uv, OmniRadialNdcFromRawDepth(raw)),
                    raw, _OmniDepthSamplePerspectiveRow, true);
                float3 mappedRelative = _OmniRadialCamera_ViewRow0.xyz * mappedView.x +
                    _OmniRadialCamera_ViewRow1.xyz * mappedView.y + _OmniRadialCamera_ViewRow2.xyz * mappedView.z;
                float eyeDepth = OmniRadialScreenPhysicalLinearEyeDepth(
                    OmniRadialScreenToPhysicalCameraRelative(mappedRelative), -mappedView.z);
                return saturate(OmniRadialEncodePhysicalRawDepth(eyeDepth, _ZBufferParams));
            }

            float FragCopyColor(Varyings input) : SV_Target { return LoadDepth(input); }
            float FragCopyDepth(Varyings input) : SV_Depth { return LoadDepth(input); }
            float FragWriteColor(Varyings input) : SV_Target { return LoadPhysicalDepth(input); }
            float FragWriteDepth(Varyings input) : SV_Depth { return LoadPhysicalDepth(input); }
        ENDHLSL

        Pass
        {
            Name "ConvertCameraDepth"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragConvert
            ENDHLSL
        }

        Pass
        {
            Name "WritePhysicalColor"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragWriteColor
            ENDHLSL
        }

        Pass
        {
            Name "CopyColor"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragCopyColor
            ENDHLSL
        }

        Pass
        {
            Name "CopyDepth"
            ZTest Always ZWrite On Cull Off ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragCopyDepth
            ENDHLSL
        }

        Pass
        {
            Name "WritePhysicalDepth"
            ZTest Always ZWrite On Cull Off ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragWriteDepth
            ENDHLSL
        }
    }
}
