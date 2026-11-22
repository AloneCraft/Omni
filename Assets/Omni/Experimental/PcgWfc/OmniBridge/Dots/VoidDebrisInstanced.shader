// 動くブロックを、GraphicsBuffer の位置と向き(SV_InstanceID で引く)で、まとめて描く。1 辺 0.5 m の立方体のメッシュに、位置(float4)と向き(四元数 float4)を掛ける。
// 2 つの描き方に使う(VoidDebrisRadial.hlsl):
//  - Radial の描画: DebrisRenderer の ScriptableRenderPass が、DrawMeshInstancedProcedural で描く。位置はアリーナの原点(アンカー)からの局所座標で、
//    Radial の値(RadialGlobal)は draw ごとの MaterialPropertyBlock で受け取る。深度は SV_Depth に書く。
//  - Radial でない描画: Graphics.RenderMeshIndirect で描く。位置は Unity のワールド座標のまま(影も落とす)。
// Renderer が深度の前段(Depth Priming)を使うと、本描画は前段の深度と同じ物だけを描く。そのため、前段の深度(DepthOnly)と
// 法線つきの深度(DepthNormals)の両方のパスを持ち、どのパスも、同じ式で位置を決める(深度が 1 ビットもずれないように)。
Shader "Omni/PcgWfc/VoidDebrisInstanced"
{
    Properties
    {
        _BaseColor("色", Color) = (0.72, 0.66, 0.55, 1)
        // アリーナの原点(Unity のワールド座標)。Radial の描画では、位置からこれを引いてアンカーの局所座標にする。Radial でない描画では 0。
        [HideInInspector] _DebrisLocalOrigin("_DebrisLocalOrigin", Vector) = (0, 0, 0, 0)
        // Radial ワープ用プロパティ(MaterialPropertyBlock で上書きされる)。宣言が無いと上書きが静かに無視されます。
        [HideInInspector] _RadialGlobal_RadialScale("_RadialGlobal_RadialScale", Float) = 1
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 2
        [HideInInspector] _RadialGlobal_LinearRadius("_RadialGlobal_LinearRadius", Float) = 10
        [HideInInspector] _RadialGlobal_Log2ViewScale("_RadialGlobal_Log2ViewScale", Float) = 0
        [HideInInspector] _RadialGlobal_EyeRelative("_RadialGlobal_EyeRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("_RadialGlobal_EyeRelativeExponent", Float) = 0
        [HideInInspector] _RadialGlobal_ViewRow0("_RadialGlobal_ViewRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow1("_RadialGlobal_ViewRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow2("_RadialGlobal_ViewRow2", Vector) = (0, 0, -1, 0)
        [HideInInspector] _RadialGlobal_UseRadialTransform("_RadialGlobal_UseRadialTransform", Float) = 0
        [HideInInspector] _RadialGlobal_RadialTransformRelative("_RadialGlobal_RadialTransformRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformExponents("_RadialGlobal_RadialTransformExponents", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0("_RadialGlobal_RadialTransformBasisRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1("_RadialGlobal_RadialTransformBasisRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2("_RadialGlobal_RadialTransformBasisRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0("_RadialGlobal_RadialTransformNormalRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1("_RadialGlobal_RadialTransformNormalRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2("_RadialGlobal_RadialTransformNormalRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_UseRigidAnchor("_RadialGlobal_UseRigidAnchor", Float) = 0
    }

    SubShader
    {
        // 透明のキューに入れる。Renderer が深度の前段(Depth Priming)を使うと、不透明の本描画は、前段の深度と同じ深さの時だけ描く(ZTest Equal)。
        // 前段と 1 ビットも違わない深度を、自前のシェーダーで保証するのは難しいので、前段の対象にならない透明のキューで描く(深度の書き込みは有効)。
        // Radial の描画は、自前の段(前段 + 本描画)で描くので、この回避策は関係しない。
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "OmniRadial" = "True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            float4 _DebrisLocalOrigin;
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

        // 位置は、バッファの値(Unity のワールド座標)からアリーナの原点を引いた局所座標。Radial でない描画では原点が 0 なので、ワールド座標のまま。
        void DebrisPose(Attributes input, out float3 positionOS, out float3 normalOS)
        {
            float4 position = _DebrisPositions[input.instanceID];
            float4 rotation = _DebrisRotations[input.instanceID];
            positionOS = DebrisRotate(rotation, input.positionOS) + position.xyz - _DebrisLocalOrigin.xyz;
            normalOS = DebrisRotate(rotation, input.normalOS);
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
            #pragma vertex DebrisVertex
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Experimental/PcgWfc/OmniBridge/Dots/VoidDebrisRadial.hlsl"

            half4 Frag(DebrisVaryings input, out float outputDepth : SV_Depth) : SV_Target
            {
                outputDepth = DebrisDepth(input);
                float3 normalWS = DebrisNormal(input);
                // Radial の描画では、影を受け取らない(影の座標が Radial の物理位置と合わず、影が常に全面に掛かって暗くなった。
                // 2026-11-22 の実測。木のまとめ描き ProceduralTreePass.hlsl も、主の光に影の座標を渡さない)。影の受け取りは未対応。
                Light mainLight = GetMainLight();
                if (!OmniRadialUsesLogicalTransform())
                {
                    mainLight = GetMainLight(TransformWorldToShadowCoord(DebrisLightingPosition(input)));
                }
                half nl = saturate(dot(normalWS, mainLight.direction));
                // 周りの光(SH)は、DrawMeshInstancedProcedural では物体ごとの値が 0 になりうる(日陰の面が真っ黒になった)。
                // 空の色(_GlossyEnvironmentColor)を下限にする(上向きほど明るい)。木のまとめ描き(ProceduralTreePass.hlsl)と同じ方針。
                half3 ambient = max(SampleSH(normalWS), _GlossyEnvironmentColor.rgb * (0.6 + 0.4 * normalWS.y));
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

            // Radial でない描画(Graphics.RenderMeshIndirect)の影だけ。Radial の描画は影の地図に描かない(未対応)。
            float4 VertShadow(Attributes input) : SV_POSITION
            {
                float3 positionOS, normalWS;
                DebrisPose(input, positionOS, normalWS);
                float3 positionWS = positionOS + _DebrisLocalOrigin.xyz;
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
            #pragma vertex DebrisVertex
            #pragma fragment FragDepth
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Experimental/PcgWfc/OmniBridge/Dots/VoidDebrisRadial.hlsl"

            half FragDepth(DebrisVaryings input, out float outputDepth : SV_Depth) : SV_Target
            {
                outputDepth = DebrisDepth(input);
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
            #pragma vertex DebrisVertex
            #pragma fragment FragDepthNormals
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Experimental/PcgWfc/OmniBridge/Dots/VoidDebrisRadial.hlsl"

            void FragDepthNormals(DebrisVaryings input, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out float4 outRenderingLayers : SV_Target1
            #endif
                , out float outputDepth : SV_Depth)
            {
                outputDepth = DebrisDepth(input);
                outNormalWS = half4(DebrisNormal(input), 0.0);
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
            #pragma vertex DebrisVertex
            #pragma fragment FragDepthNormals
            #pragma multi_compile_fragment _ _WRITE_RENDERING_LAYERS
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Experimental/PcgWfc/OmniBridge/Dots/VoidDebrisRadial.hlsl"

            void FragDepthNormals(DebrisVaryings input, out half4 outNormalWS : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out float4 outRenderingLayers : SV_Target1
            #endif
                , out float outputDepth : SV_Depth)
            {
                outputDepth = DebrisDepth(input);
                outNormalWS = half4(DebrisNormal(input), 0.0);
            #ifdef _WRITE_RENDERING_LAYERS
                outRenderingLayers = float4(EncodeMeshRenderingLayer(GetMeshRenderingLayer()), 0, 0, 0);
            #endif
            }
            ENDHLSL
        }
    }
}
