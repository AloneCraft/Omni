Shader "Omni/Generated/BRG/bf30c44cab50a0548a0882f3340220d9"
{
    Properties
    {
        _Color("Color", Color) = (1,1,1,1)
    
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
        ZWrite Off

        Stencil
        {
            Ref 1
            Comp Always
            Pass Replace
        }

        ColorMask 0

        Pass
        {
            HLSLPROGRAM
            #define OMNI_BRG_SIDECAR 1
            #pragma target 4.5
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #pragma vertex RadialStencilVertex
            #pragma fragment RadialStencilFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings RadialStencilVertex(Attributes input)
            {
    UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                output.positionCS = OmniRadialUsesLogicalTransform()
                    ? OmniRadialCameraRelativeToHClip(
                        OmniRadialObjectToCameraRelative(input.positionOS.xyz))
                    : TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 RadialStencilFragment(Varyings input) : SV_TARGET
            {
                return 0;
            }
            ENDHLSL
        }

        // ── Scene View 選択(Picking / SceneSelectionPass) ──
        // 「見えている位置」と同じワープ後座標で当たり判定しないと、Unity のフォールバック
        // ピッキング(実座標ベース)がワープ前の位置で判定し、選択できなくなる。
        Pass
        {
            Name "ScenePickingPass"
            Tags { "LightMode" = "Picking" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #define OMNI_BRG_SIDECAR 1
            #pragma target 4.5
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialPickingPass.hlsl"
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
            #define OMNI_BRG_SIDECAR 1
            #pragma target 4.5
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingSelectionFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }
    }
}
