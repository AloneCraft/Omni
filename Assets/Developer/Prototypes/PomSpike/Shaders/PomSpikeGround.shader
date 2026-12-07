// Radial下のPOM成立を測るスパイク用シェーダー(製品には入れない)。詳細は PomSpike.hlsl と DevelopmentDocs/Plans/PomSpike.md。
// _PomMode 0=平面そのまま(実メッシュにも使う) 1=POMの色だけ(深度は平面のまま) 2=POMの色+SV_Depth補正。
Shader "Omni/Development/PomSpike/Ground"
{
    Properties
    {
        [NoScaleOffset] _PomHeight("Height (R, 1=top)", 2D) = "white" {}
        _PomAmp("Amplitude (m)", Float) = 0.12
        _PomTile("Tile (m)", Float) = 4
        _PomMode("Mode", Float) = 0
        _PomSteps("Steps", Float) = 64
        _PomClipZ("Clip Z", Float) = 0
        _PomClipSide("Clip Side", Float) = 0
        _PomXMax("X Max", Float) = 1.95
        _PomSource("Source", Float) = 1
        _PomDebug("Debug", Float) = 0
        [HideInInspector] _BaseMap("Base", 2D) = "white" {}
        [HideInInspector] _BaseColor("Color", Color) = (1,1,1,1)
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
            "RenderType" = "Opaque"
            "UniversalMaterialType" = "Lit"
            "OmniRadial" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Off
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Developer/Prototypes/PomSpike/Shaders/PomSpike.hlsl"

            struct Attributes { UNITY_VERTEX_INPUT_INSTANCE_ID float4 positionOS : POSITION; };
            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float4 depthPositionOS : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                o.positionCS = PomInvariantClip(input.positionOS.xyz);
                o.depthPositionOS = PomInvariantDepthPosition(input.positionOS.xyz);
                return o;
            }

            void Frag(Varyings input, out float4 outColor : SV_Target, out float outDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                PomSurface s = PomEvaluate(input.depthPositionOS);
                clip(s.clipped ? -1.0 : 1.0);
                outDepth = PomDepth(s.depthPoint, input.positionCS.z);
                outColor = PomOutput(s, outDepth);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Developer/Prototypes/PomSpike/Shaders/PomSpike.hlsl"

            struct Attributes { UNITY_VERTEX_INPUT_INSTANCE_ID float4 positionOS : POSITION; };
            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float4 depthPositionOS : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                o.positionCS = PomInvariantClip(input.positionOS.xyz);
                o.depthPositionOS = PomInvariantDepthPosition(input.positionOS.xyz);
                return o;
            }

            void Frag(Varyings input, out half4 outColor : SV_Target, out float outDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                PomSurface s = PomEvaluate(input.depthPositionOS);
                clip(s.clipped ? -1.0 : 1.0);
                outDepth = PomDepth(s.depthPoint, input.positionCS.z);
                outColor = input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }
            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Developer/Prototypes/PomSpike/Shaders/PomSpike.hlsl"

            struct Attributes { UNITY_VERTEX_INPUT_INSTANCE_ID float4 positionOS : POSITION; };
            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float4 depthPositionOS : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                o.positionCS = PomInvariantClip(input.positionOS.xyz);
                o.depthPositionOS = PomInvariantDepthPosition(input.positionOS.xyz);
                return o;
            }

            void Frag(Varyings input, out half4 outColor : SV_Target, out float outDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                PomSurface s = PomEvaluate(input.depthPositionOS);
                clip(s.clipped ? -1.0 : 1.0);
                outDepth = PomDepth(s.depthPoint, input.positionCS.z);
                float3 n = PomNormal(s.colorPoint.xz);
                outColor = half4(n * 0.5 + 0.5, 0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
