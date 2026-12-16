Shader "Hidden/OmniVerification/PerspectiveWeightProbe"
{
    SubShader
    {
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            float4 _Physical, _Mapped;
            int _Mode;
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(uint i : SV_VertexID)
            {
                float2 xy = i == 0 ? float2(-1, -1) : (i == 1 ? float2(3, -1) : float2(-1, 3));
                float p = _Physical[i], m = _Mapped[i];
                float w = _Mode == 0 ? p : m;
                float r = _Mode == 2 ? m / p : (_Mode == 3 ? p / m : 1.0);
                Varyings o;
                o.position = float4(xy, 0.5, 1.0) * w;
                o.uv = float2(i == 1 ? r : 0.0, r);
                return o;
            }
            float4 Frag(Varyings i) : SV_Target
            {
                float u = i.uv.x / i.uv.y;
                return float4(u, ddx(u), ddy(u), 1.0);
            }
            ENDHLSL
        }
    }
}
