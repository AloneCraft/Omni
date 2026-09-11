Shader "Omni/EarthToMoon/Primitive Sky"{
    Properties{_MainTex("Stars",2D)="black"{} _Atmosphere("Atmosphere",Range(0,1))=1}
    SubShader{
        Tags{"Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox"}
        Cull Off ZWrite Off
        Pass{
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;float _Atmosphere;
            struct varyings{float4 position:SV_POSITION;float3 direction:TEXCOORD0;};
            varyings vert(float4 vertex:POSITION){varyings o;o.position=UnityObjectToClipPos(vertex);o.direction=vertex.xyz;return o;}
            float4 frag(varyings i):SV_Target{
                float3 d=normalize(i.direction);float2 uv=float2(atan2(d.x,d.z)/6.2831853+0.5,asin(d.y)/3.1415927+0.5);
                float3 stars=tex2D(_MainTex,uv).rgb*0.7;
                float horizon=pow(1-saturate(d.z),3);float3 atmosphere=lerp(float3(0.035,0.16,0.38),float3(0.5,0.68,0.82),horizon);
                return float4(lerp(stars,atmosphere,_Atmosphere),1);
            }
            ENDHLSL
        }
    }
}
