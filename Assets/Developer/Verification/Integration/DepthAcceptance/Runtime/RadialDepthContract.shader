Shader "Hidden/Omni/Tests/RadialDepthContract"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZTest Always ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4x4 _ProbeProjection;
            #define OMNI_RADIAL_DEPTH_PROJECTION _ProbeProjection
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            float _ProbeMode;
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings Vert(float3 positionOS : POSITION)
            {
                Varyings output;
                output.positionCS=float4(positionOS.xy,0.5,1);
                return output;
            }
            void Frag(Varyings input, out float4 color : SV_Target, out float depth : SV_Depth)
            {
                float4 position=float4(0,0,1,1);
                if(_ProbeMode==1) position.w=0;
                if(_ProbeMode==2) position.w=-1;
                if(_ProbeMode==3) position.w=asfloat(0x7fc00000u);
                if(_ProbeMode==4) position.x=asfloat(0x7f800000u);
                depth=OmniRadialResolveFragmentDepth(position,input.positionCS.z,1.0);
                color=1;
            }
            ENDHLSL
        }
    }
}
