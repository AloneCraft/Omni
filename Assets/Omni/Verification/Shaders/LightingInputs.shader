Shader "Hidden/OmniVerification/LightingInputs"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest Always

        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"

        float4 FragmentDepth(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float rawDepth = SampleSceneDepth(input.texcoord);
            float linearEyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
            return float4(linearEyeDepth, rawDepth, 0.0, 1.0);
        }

        float4 FragmentNormals(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float3 normalWS = SampleSceneNormals(input.texcoord);
            return float4(normalWS * 0.5 + 0.5, 1.0);
        }
        ENDHLSL

        Pass
        {
            Name "Depth"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragmentDepth
            ENDHLSL
        }

        Pass
        {
            Name "Normals"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragmentNormals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
