// 土星の環の描画。Radial(対数圧縮)に対応した半透明シェーダーで、keywordは使いません。
// 環のMeshは土星の子(単位直径の球と同じ座標系)で、上下2層(Cull Back)。照明は土星の太陽方向(SolarShading.hlsl)で、
// 太陽側の面は反射、反対側の面は透過光だけにし、土星の本影が環へ落ちます(楕円体の影の円筒)。
// パス構造・Radial契約・BRG用の約束は、SolarBodyLitと同じです(UnityPerMaterialは同一、頂点関数は1引数)。
Shader "Omni/SolarSystem/SolarRing"
{
    Properties
    {
        [MainTexture] _BaseMap("Ring (u = radius, rgba)", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        // x = SolarBodyの値(土星)、y = 材質の種類(3 = 環)。
        [HideInInspector] _SolarBody("Solar Body (index, kind)", Vector) = (0, 3, 0, 0)
        [HideInInspector] _SolarRadii("Parent radii (a, c, b) m", Vector) = (1, 1, 1, 0)
        // x = 透過光の明るさ(太陽と反対側の面)、y = 環の不透明度の倍率。
        [HideInInspector] _SolarRing("Ring (transmit, opacity)", Vector) = (0.3, 1, 0, 0)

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
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "UniversalMaterialType" = "Lit"
            "OmniRadial" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            Cull Back
            ZTest LEqual
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex RingPassVertex
            #pragma fragment RingPassFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarShading.hlsl"

            TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _SolarBody;
                float4 _SolarRadii;
                float4 _SolarRing;
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float  layerSign  : TEXCOORD1;
                float4 positionOS : TEXCOORD2;
            };

            Varyings RingPassVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionOS = input.positionOS.xyz;
                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = SolarInvariantLogicalClip(positionOS);
                }
                else
                {
                    output.positionCS = SolarInvariantObjectClip(positionOS);
                }
                // 上の層は+Y(北)向き、下の層は−Y向きの法線を持つ。
                output.layerSign = input.normalOS.y >= 0.0 ? 1.0 : -1.0;
                output.positionOS = SolarInvariantDepthPosition(positionOS);
                // uvは写像後のclip-Wではなく物理clip-Wで補間する(positionOS.wを掛け、fragmentで割る。Docs/OmniUniversalInvariants.md「手書きRadialシェーダー」)。
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap) * output.positionOS.w;
                return output;
            }

            void RingPassFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                uint body = (uint)(_SolarBody.x + 0.5);
                float3 unitPosition = input.positionOS.xyz / input.positionOS.w;
                float3 positionLocal = unitPosition * (2.0 * _SolarRadii.xyz);
                half4 ring = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv / max(input.positionOS.w, 1.0e-30));
                float3 sunLocal = _SolarSun[body].xyz;
                float irradiance = _SolarSun[body].w;
                // 太陽側の面は反射(cos)、反対側の面は透過光(弱い)。環の面の法線は赤道面の北(Y)。
                float signedCosine = sunLocal.y * input.layerSign;
                float reflected = saturate(signedCosine);
                float transmitted = saturate(-signedCosine) * _SolarRing.x;
                // 土星(回転楕円体)の本影。楕円体を単位球へ正規化して、太陽へ向かう光線が球に入るかを見る。
                float3 radii = _SolarRadii.xyz;
                float3 p = positionLocal / radii;
                float3 d = sunLocal / radii;
                float closest = -dot(p, d) / dot(d, d);
                float axisDistance = length(cross(p, d)) / length(d);
                float shadow = (closest > 0.0 && _SolarShadowsOff < 0.5) ? smoothstep(1.0, 1.0 - 0.003, axisDistance) : 0.0;
                float lit = (reflected + transmitted) * (1.0 - shadow);
                float3 color = ring.rgb * _BaseColor.rgb * (irradiance * lit + 0.015);
                outputColor = half4(color, ring.a * _SolarRing.y);
                outputDepth = SolarInvariantFragmentDepth(input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ScenePickingPass"
            Tags { "LightMode" = "Picking" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "SceneSelectionPass"
            Tags { "LightMode" = "SceneSelectionPass" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingSelectionFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
