Shader "Hidden/Omni/ScreenSpaceAmbientOcclusion"
{
    HLSLINCLUDE
        #pragma editor_sync_compilation
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
    ENDHLSL

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
        }
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            Name "SSAO_Occlusion"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment SSAO
                #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
                #pragma multi_compile_local_fragment _ _GTAO_MODE
                #pragma multi_compile_local_fragment _INTERLEAVED_GRADIENT _BLUE_NOISE
                #pragma multi_compile_local_fragment _SOURCE_DEPTH_LOW _SOURCE_DEPTH_MEDIUM _SOURCE_DEPTH_HIGH _SOURCE_DEPTH_NORMALS
                #pragma multi_compile_local_fragment _ _ORTHOGRAPHIC
                #pragma multi_compile_local_fragment _SAMPLE_COUNT_LOW _SAMPLE_COUNT_MEDIUM _SAMPLE_COUNT_HIGH
                #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
                #include "Assets/Omni/Runtime/Sharders/RadialScreenSpaceAmbientOcclusion.hlsl"
            ENDHLSL
        }

        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Bilateral_HorizontalBlur"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Bilateral_VerticalBlur"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Bilateral_FinalBlur"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Bilateral_FinalBlur_AfterOpaque"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Gaussian_HorizontalBlur"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Gaussian_VerticalBlur"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Gaussian_VerticalBlur_AfterOpaque"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Kawase"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Kawase_AfterOpaque"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_Box_AfterOpaque"
    }
}
