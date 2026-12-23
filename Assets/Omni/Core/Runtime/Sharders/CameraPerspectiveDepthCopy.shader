Shader "Hidden/Omni/CameraPerspectiveDepthCopy"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        HLSLINCLUDE
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "RadialDepthEncoding.hlsl"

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

            float FragWriteColor(Varyings input) : SV_Target { return LoadDepth(input); }
            float FragWriteDepth(Varyings input) : SV_Depth { return LoadDepth(input); }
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
            Name "WritePerspectiveColor"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragWriteColor
            ENDHLSL
        }

        Pass
        {
            Name "WritePerspectiveDepth"
            ZTest Always ZWrite On Cull Off ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragWriteDepth
            ENDHLSL
        }
    }
}
