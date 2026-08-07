Shader "Omni/RadialStencilOnly"
{
    Properties
    {
        _Color("Color", Color) = (1,1,1,1)
        [HideInInspector] _RadialGlobal_CameraPos("_RadialGlobal_CameraPos", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_CameraPosLo("_RadialGlobal_CameraPosLo", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialScale("_RadialGlobal_RadialScale", Float) = 1
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 2
        [HideInInspector] _RadialGlobal_NearClip("_RadialGlobal_NearClip", Float) = 0.01
        [HideInInspector] _RadialGlobal_LinearRadius("_RadialGlobal_LinearRadius", Float) = 10
        [HideInInspector] _RadialGlobal_Log2ViewScale("_RadialGlobal_Log2ViewScale", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "ScaleSpaceRadial" = "True"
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
            #pragma vertex RadialStencilVertex
            #pragma fragment RadialStencilFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings RadialStencilVertex(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                positionWS = SCALESPACE_RADIAL_WARP_WORLD(positionWS);
                output.positionCS = TransformWorldToHClip(positionWS);
                return output;
            }

            half4 RadialStencilFragment(Varyings input) : SV_TARGET
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
