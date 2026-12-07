// 視差効果(足元の数 m の地面の凹凸)を測るための地面。式は ParallaxGround.hlsl。
//   ForwardUnlit : シーンの地面メッシュを URP の camera で描く(目で見る絵と、画像の差分に使う絵)。ライトは使わず、太陽方向は _PGSunDir で与える。
//   Analytic     : Graphics.Blit で全画面に描く(LightMode = PGAnalytic。URP は描かない)。camera の位置と向きから画素ごとの光線を作り、面(y = _PGPlaneY)との交点に
//                  同じ式を当てる。_PGOutput 0 = ForwardUnlit と同じ色、1 = (視差で動いた座標 - 面の座標 xz, 目から面の交点までの距離, 1)。
Shader "Omni/Development/ParallaxGround"
{
    Properties
    {
        _PGMode("Mode (0 Off, 1 Single, 2 Pom)", Float) = 0
        _PGHeightScale("Height scale (m)", Float) = 0.026
        _PGRefLevel("Reference level (H of the plane)", Float) = 0.5
        _PGMinEyeUp("Minimum eye elevation (sin)", Float) = 0.02
        _PGMaxSteps("Pom max steps", Float) = 64
        _PGShading("Shading (0 flat, 1 bump)", Float) = 1
        _PGSunDir("Sun direction (to sun)", Vector) = (0.5, 0.4, 0.3, 0)
        _PGPlaneY("Plane Y", Float) = 0
        _PGCamPos("Analytic camera position", Vector) = (0, 1, 0, 0)
        _PGCamRight("Analytic camera right", Vector) = (1, 0, 0, 0)
        _PGCamUp("Analytic camera up", Vector) = (0, 1, 0, 0)
        _PGCamFwd("Analytic camera forward", Vector) = (0, 0, 1, 0)
        _PGProj("Analytic tanHalfFovY, aspect, pixel angle", Vector) = (0.577, 1.78, 0.001, 0)
        _PGOutput("Analytic output (0 color, 1 geometry)", Float) = 0
        _PGBackground("Background", Color) = (0.05, 0.05, 0.05, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Developer/Prototypes/ParallaxMeasure/Shaders/ParallaxGround.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 v = normalize(_WorldSpaceCameraPos - input.positionWS);
                float footprint = length(fwidth(input.positionWS.xz));
                float2 q = PGSurfacePoint(input.positionWS.xz, v);
                return half4(PGShade(q, footprint), 1);
            }
            ENDHLSL
        }

        // Omni の Renderer(PC_High など)は Depth Priming が有効で、不透明の物は DepthOnly の深度と ZTest Equal で描かれる。
        // DepthOnly が無いと ForwardUnlit が深度テストを通らず、何も描かれない。頂点の計算は ForwardUnlit と同じ式にして、深度を一致させる。
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // 深度の先行描画が DepthNormals の場合(Decal や SSAO があるとき)も同じ。法線は水平な面の上向き固定(視差は法線の向きを変えない扱い)。
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 normalWS = float3(0.0, 1.0, 0.0);
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 octNormalWS = PackNormalOctQuadEncode(normalWS);
                float2 remappedOctNormalWS = saturate(octNormalWS * 0.5 + 0.5);
                half3 packedNormalWS = PackFloat2To888(remappedOctNormalWS);
                return half4(packedNormalWS, 0.0);
            #else
                return half4(normalWS, 0.0);
            #endif
            }
            ENDHLSL
        }

        Pass
        {
            Name "Analytic"
            Tags { "LightMode" = "PGAnalytic" }
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Developer/Prototypes/ParallaxMeasure/Shaders/ParallaxGround.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float2 ndc = input.uv * 2.0 - 1.0;
                float3 d = normalize(_PGCamFwd.xyz + _PGCamRight.xyz * (ndc.x * _PGProj.x * _PGProj.y) + _PGCamUp.xyz * (ndc.y * _PGProj.x));
                if (d.y > -1e-6)
                {
                    return _PGOutput > 0.5 ? float4(0, 0, 0, 0) : _PGBackground;
                }
                float t = (_PGPlaneY - _PGCamPos.y) / d.y;
                float3 p = _PGCamPos.xyz + d * t;
                float2 q = PGSurfacePoint(p.xz, -d);
                if (_PGOutput > 0.5)
                {
                    return float4(q - p.xz, t, 1);
                }
                float footprint = t * _PGProj.z / max(-d.y, 0.05);
                return float4(PGShade(q, footprint), 1);
            }
            ENDHLSL
        }
    }
}
