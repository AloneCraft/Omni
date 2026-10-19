// 診断(MoonPlayCheck): 色のタイルの Texture2DArray の 1 slice を、そのまま RenderTexture へ写す。GPU 側の中身を CPU の写しと比べるために使う。
Shader "Hidden/Omni/MoonSliceProbe"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            UNITY_DECLARE_TEX2DARRAY(_MoonTiles);
            float _Slice;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            float4 frag(v2f i) : SV_Target { return UNITY_SAMPLE_TEX2DARRAY(_MoonTiles, float3(i.uv, _Slice)); }
            ENDHLSL
        }
    }
}
