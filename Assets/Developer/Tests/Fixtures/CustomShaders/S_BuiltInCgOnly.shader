// FIXTURE S_BuiltInCgOnly
// 内容: Built-in Render Pipeline 用の CGPROGRAM だけの Shader（UnityCG.cginc、UnityObjectToClipPos）。URP 用の SubShader が無い。
// 期待(機械判定): J1 失敗（Built-in Render Pipeline Shader cannot be converted）。J2 も失敗（NotUrpPass）。
// 振り分け: B（URP の HLSL Shader を別名で新しく書き、代わりの Shader として登録する案内）。
Shader "Tests/OmniAiJudge/S_BuiltInCgOnly"
{
    Properties
    {
        _Color("Color", Color) = (0.2, 0.7, 1, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return _Color;
            }
            ENDCG
        }
    }
}
