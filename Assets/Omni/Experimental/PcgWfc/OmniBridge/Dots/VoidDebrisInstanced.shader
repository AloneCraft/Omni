// 動くブロックを、GraphicsBuffer の位置と向き(SV_InstanceID で引く)で、まとめて描く。
// Graphics.RenderMeshIndirect で使う。1 辺 0.5 m の立方体のメッシュに、位置(float4)と向き(四元数 float4)を掛ける。
// Renderer が深度の前段(Depth Priming)を使うと、本描画は前段の深度と同じ物だけを描く。そのため、前段の深度(DepthOnly)と
// 法線つきの深度(DepthNormals)の両方のパスを持ち、どのパスも、同じ式で位置を決める(深度が 1 ビットもずれないように)。
Shader "Omni/PcgWfc/VoidDebrisInstanced"
{
    Properties
    {
        _BaseColor("色", Color) = (0.72, 0.66, 0.55, 1)
    }

    SubShader
    {
        // 透明のキューに入れる。Renderer が深度の前段(Depth Priming)を使うと、不透明の本描画は、前段の深度と同じ深さの時だけ描く(ZTest Equal)。
        // 前段と 1 ビットも違わない深度を、自前のシェーダーで保証するのは難しいので、前段の対象にならない透明のキューで描く(深度の書き込みは有効)。
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
        CBUFFER_END

        StructuredBuffer<float4> _DebrisPositions;
        StructuredBuffer<float4> _DebrisRotations;

        struct Attributes
        {
            float3 positionOS : POSITION;
            float3 normalOS : NORMAL;
            uint instanceID : SV_InstanceID;
        };

        float3 DebrisRotate(float4 q, float3 v)
        {
            float3 t = 2.0 * cross(q.xyz, v);
            return v + q.w * t + cross(q.xyz, t);
        }

        void DebrisTransform(Attributes input, out float3 positionWS, out float3 normalWS)
        {
            float4 position = _DebrisPositions[input.instanceID];
            float4 rotation = _DebrisRotations[input.instanceID];
            positionWS = DebrisRotate(rotation, input.positionOS) + position.xyz;
            normalWS = DebrisRotate(rotation, input.normalOS);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half shade : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS, normalWS;
                DebrisTransform(input, positionWS, normalWS);
                output.positionWS = positionWS;
                output.normalWS = normalWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                // ブロックごとに、明るさを少し変える(同じ色の塊が平らに見えないように)。
                output.shade = (half)(0.9 + 0.1 * frac(sin((float)input.instanceID * 12.9898) * 43758.5453));
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 normalWS = normalize(input.normalWS);
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half nl = saturate(dot(normalWS, mainLight.direction));
                half3 ambient = SampleSH(normalWS);
                half3 color = _BaseColor.rgb * input.shade * (mainLight.color * (mainLight.shadowAttenuation * nl) + ambient);
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            float4 VertShadow(Attributes input) : SV_POSITION
            {
                float3 positionWS, normalWS;
                DebrisTransform(input, positionWS, normalWS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return positionCS;
            }

            half4 FragShadow() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertDepth
            #pragma fragment FragDepth

            float4 VertDepth(Attributes input) : SV_POSITION
            {
                float3 positionWS, normalWS;
                DebrisTransform(input, positionWS, normalWS);
                return TransformWorldToHClip(positionWS);
            }

            half FragDepth() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertDepthNormals
            #pragma fragment FragDepthNormals
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS

            struct DepthNormalsVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            DepthNormalsVaryings VertDepthNormals(Attributes input)
            {
                DepthNormalsVaryings output;
                float3 positionWS, normalWS;
                DebrisTransform(input, positionWS, normalWS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = normalWS;
                return output;
            }

            void FragDepthNormals(DepthNormalsVaryings input, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out float4 outRenderingLayers : SV_Target1
            #endif
            )
            {
                outNormalWS = half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = float4(EncodeMeshRenderingLayer(GetMeshRenderingLayer()), 0, 0, 0);
            #endif
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertDepthNormals
            #pragma fragment FragDepthNormals
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS

            struct DepthNormalsVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
            };

            DepthNormalsVaryings VertDepthNormals(Attributes input)
            {
                DepthNormalsVaryings output;
                float3 positionWS, normalWS;
                DebrisTransform(input, positionWS, normalWS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = normalWS;
                return output;
            }

            void FragDepthNormals(DepthNormalsVaryings input, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out float4 outRenderingLayers : SV_Target1
            #endif
            )
            {
                outNormalWS = half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = float4(EncodeMeshRenderingLayer(GetMeshRenderingLayer()), 0, 0, 0);
            #endif
            }
            ENDHLSL
        }
    }
}
