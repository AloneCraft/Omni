Shader "Hidden/Omni/Tests/SurfaceUnboundBrg" {
    Properties { _SurfaceNormalAtlas("Atlas",2DArray)="" {} _FixtureColor("Color",Color)=(1,1,1,1) }
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        // PC Highの強制Depth Primingで色パスを落とさないため、同じclip位置を先行描画します。
        Pass {
            Name "DepthNormalsOnly"
            Tags { "LightMode"="DepthNormalsOnly" }
            Cull Off ZTest Always ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct DepthInput { float4 vertex:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            float4 DepthVert(DepthInput v):SV_POSITION { UNITY_SETUP_INSTANCE_ID(v);return float4(v.vertex.xy,0.5,1); }
            float4 DepthFrag():SV_Target { return float4(0,0,1,0); }
            ENDHLSL
        }
        Pass {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma editor_sync_compilation
            #pragma multi_compile DOTS_INSTANCING_ON
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _FixtureColor;
            CBUFFER_END
            // このfixtureは恒等変換下の頂点入力だけを分離し、製品のタイル判定をそのまま呼びます。
            struct RadialMapSample { float unused; };
            bool ScaleSpaceRadialUsesLogicalTransform(){ return false; }
            RadialMapSample ScaleSpaceRadialObjectSample(float3 p){ return (RadialMapSample)0; }
            float3 ScaleSpaceRadialObjectToMappedNormal(float3 p,float3 n,RadialMapSample s){ return n; }
            float3 ScaleSpaceRadialObjectToMappedDirection(float3 n,RadialMapSample s){ return n; }
            float3 ScaleSpaceRadialObjectToLogicalNormal(float3 n){ return n; }
            float3 ScaleSpaceRadialObjectToLogicalDirection(float3 n){ return n; }
            #include "Assets/_Project/Shaders/PlanetSurface/SurfaceDetail.hlsl"
            struct Attributes { float4 vertex:POSITION; float3 normal:NORMAL; float4 detail:TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 position:SV_POSITION; float3 normal:TEXCOORD0; float4 detail:TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
            Varyings Vert(Attributes v){
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o=(Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(v,o);
                o.position=float4(v.vertex.xy,0.5,1);o.normal=v.normal;o.detail=v.detail;
                return o;
            }
            float4 Frag(Varyings i):SV_Target{
                UNITY_SETUP_INSTANCE_ID(i);
                if(_SurfaceDiagnosticMode>1.5 && _SurfaceDiagnosticMode<2.5) return float4(i.normal*0.5+0.5,1)*_FixtureColor;
                if(_SurfaceDiagnosticMode>5.5) return i.detail;
                float roughness,blend;
                float3 n=SurfaceDetailNormal(i.detail,i.normal,0,false,roughness,blend);
                return float4(n*0.5+0.5,1);
            }
            ENDHLSL
        }
    }
}
