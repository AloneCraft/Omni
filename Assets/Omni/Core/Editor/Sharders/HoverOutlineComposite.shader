Shader "Hidden/Omni/HoverOutlineComposite"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("ID Mask", 2D) = "black" {}
        _OmniHoverTargetId ("Target ID", Vector) = (0, 0, 0, 0)
        _OmniHoverColor ("Outline Color", Color) = (0, 1, 1, 1)
        _OmniHoverRadiusPixels ("Radius Pixels", Float) = 2
    }

    SubShader
    {
        Tags { "Queue"="Overlay" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float4 _OmniHoverTargetId;
            float4 _OmniHoverColor;
            float _OmniHoverRadiusPixels;

            bool IsTarget(float2 uv)
            {
                float4 sampleValue = tex2D(_MainTex, uv);
                float3 difference = abs(sampleValue.rgb - _OmniHoverTargetId.rgb);
                return max(difference.r, max(difference.g, difference.b)) < 0.002;
            }

            fixed4 frag(v2f_img input) : SV_Target
            {
                if (IsTarget(input.uv))
                {
                    return fixed4(0, 0, 0, 0);
                }

                const float2 directions[8] =
                {
                    float2( 1,  0), float2(-1,  0),
                    float2( 0,  1), float2( 0, -1),
                    float2( 1,  1), float2(-1,  1),
                    float2( 1, -1), float2(-1, -1)
                };

                [unroll]
                for (int radius = 1; radius <= 8; radius++)
                {
                    if (radius > _OmniHoverRadiusPixels)
                    {
                        break;
                    }

                    [unroll]
                    for (int directionIndex = 0; directionIndex < 8; directionIndex++)
                    {
                        float2 offset = directions[directionIndex] *
                            _MainTex_TexelSize.xy * radius;
                        if (IsTarget(input.uv + offset))
                        {
                            return _OmniHoverColor;
                        }
                    }
                }

                return fixed4(0, 0, 0, 0);
            }
            ENDCG
        }
    }
}
