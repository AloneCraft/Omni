Shader "Hidden/Omni/Development/DotsRadial/SceneSelection"
{
    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        // Native Pickingは色Passと別時点で描画される。Camera globalではなく、
        // Scene View Camera専用のBRG metadataから同じpacketを読みます。
        #define OMNI_BRG_SIDECAR 1
        #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"

        ENDHLSL

        Pass
        {
            Name "ScenePickingPass"
            Tags { "LightMode" = "Picking" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingPickFrag
            ENDHLSL
        }

        Pass
        {
            Name "SceneSelectionPass"
            Tags { "LightMode" = "SceneSelectionPass" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingSelectionFrag
            ENDHLSL
        }
    }

    FallBack Off
}
