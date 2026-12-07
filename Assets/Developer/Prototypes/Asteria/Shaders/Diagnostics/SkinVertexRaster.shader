// DX12 validation only. Each primitive/corner writes one private pixel.
Shader "Hidden/Omni/Diagnostics/SkinVertexRasterCandidate"
{
    Properties { _ProbeEnabled("Selected submesh", Float) = 0 _SrcBlend("Source blend", Float) = 1 _DstBlend("Destination blend", Float) = 0 _CaptureMode("Capture mode", Float) = 0 _PrimitiveBase("Primitive base", Float) = 0 _PrimitiveCount("Primitive count", Float) = 0 _TargetWidth("Target width", Float) = 1 _TargetHeight("Target height", Float) = 1 _ProbeTag("Probe tag", Float) = 137 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" "DisableBatching"="True" }
        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _ProbeEnabled;
            float _CaptureMode;
            float _PrimitiveBase;
            float _PrimitiveCount;
            float _TargetWidth;
            float _TargetHeight;
            float _ProbeTag;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; uint vertexID : SV_VertexID; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                nointerpolation float4 data : TEXCOORD0;
                nointerpolation uint id : TEXCOORD1;
            };
            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionCS = float4(input.positionOS.xyz, 1);
                o.data = float4(input.positionOS.xyz, 1);
                o.id = input.vertexID;
                return o;
            }
            [maxvertexcount(18)]
            void Geom(triangle Varyings input[3], uint prim : SV_PrimitiveID, inout TriangleStream<Varyings> stream)
            {
                if (_ProbeEnabled < 0.5 || prim < (uint)_PrimitiveBase || prim >= (uint)(_PrimitiveBase + _PrimitiveCount)) return;
                [unroll] for (uint k = 0; k < 3; ++k)
                {
                    uint pixel = (prim - (uint)_PrimitiveBase) * 3 + k;
                    float2 lower = float2(pixel % (uint)_TargetWidth, pixel / (uint)_TargetWidth);
                    // 2 triangles lie wholly inside this pixel; its centre is covered exactly once.
                    const float2 corner[6] = { float2(.01,.01), float2(.01,.99), float2(.99,.01),
                                               float2(.99,.01), float2(.01,.99), float2(.99,.99) };
                    Varyings o = input[k];
                    o.data = _CaptureMode < .5 ? input[k].data : (_CaptureMode < 1.5 ? float4((float)input[k].id, (float)prim, (float)k, _ProbeTag) : float4(1,1,1,1));
                    [unroll] for (uint j = 0; j < 6; ++j)
                    {
                        float2 xy = (lower + corner[j]) / float2(_TargetWidth, _TargetHeight) * 2 - 1;
                        o.positionCS = float4(xy, .5, 1);
                        stream.Append(o);
                        if (j == 2 || j == 5) stream.RestartStrip();
                    }
                }
            }
            float4 Frag(Varyings input) : SV_Target { return input.data; }
            float4 FragDepth(Varyings input) : SV_Target { return 0; }
        ENDHLSL
        Pass
        {
            Name "SkinVertexRaster" Tags { "LightMode"="UniversalForward" }
            Cull Off ZTest Always ZWrite Off Blend [_SrcBlend] [_DstBlend]
            HLSLPROGRAM
            #pragma target 4.0
            #pragma require geometry
            #pragma vertex Vert
            #pragma geometry Geom
            #pragma fragment Frag
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" }
            Cull Off ZTest LEqual ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma target 4.0
            #pragma require geometry
            #pragma vertex Vert
            #pragma geometry Geom
            #pragma fragment FragDepth
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormalsOnly" Tags { "LightMode"="DepthNormalsOnly" }
            Cull Off ZTest LEqual ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma target 4.0
            #pragma require geometry
            #pragma vertex Vert
            #pragma geometry Geom
            #pragma fragment FragDepth
            ENDHLSL
        }
    }
}
