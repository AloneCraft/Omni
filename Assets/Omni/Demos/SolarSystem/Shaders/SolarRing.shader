// 土星の遠景円環。固定粒fieldの断面積・半径のmipと球面法線分布を使う。
// 近中景と同じ投影径の重みで寄与を分け、平面法線のcosを粒の反射に流用しない。
// 土星の本影とLogical/Radial深度の契約は維持する。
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
            #include "Assets/Omni/Demos/Shared/Shaders/SaturnRingIce.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _SolarBody;
                float4 _SolarRadii;
                float4 _SolarRing;
            CBUFFER_END
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarRingGeometry.hlsl"

            TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);
            TEXTURE2D(_SaturnRingParticleAtlas); SAMPLER(sampler_SaturnRingParticleAtlas);
            float4 _SaturnRingParticleStatistics;float _SaturnRingDebug,_SaturnDebugExposure;
            // Explicit owned capture only; zero leaves ordinary/debug rendering unchanged.
            float _SaturnRingFarProbe;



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
                float3 positionOS = RingAdaptivePosition(input.positionOS.xyz,input.uv);
                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(positionOS);
                }
                // 上の層は+Y(北)向き、下の層は−Y向きの法線を持つ。
                output.layerSign = input.normalOS.y >= 0.0 ? 1.0 : -1.0;
                output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
                // uvは写像後のclip-Wではなく物理clip-Wで補間する(positionOS.wを掛け、fragmentで割る。DevelopmentDocs/OmniUniversalInvariants.md「手書きRadialシェーダー」)。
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
                float3 eyeOS=RingEyeObjectPosition();
                float3 eyeLocal=eyeOS*(2*_SolarRadii.xyz);
                float3 delta=positionLocal-eyeLocal;
                float distance=max(length(delta),.001);
                float3 viewDir=-delta/distance;
                float radius=length(positionLocal.xz);
                float band=radius<74658000||radius>136780000?0:radius<92000000?.3:radius<117580000?1:radius<122170000?.025:.65;
                band*=.8+.2*sin(radius/15000);
                float projection=.5*_ScreenParams.y*abs(unity_CameraProjection._m11);
                float2 grainData=SAMPLE_TEXTURE2D(_SaturnRingParticleAtlas,sampler_SaturnRingParticleAtlas,positionLocal.xz/256).rg;
                float effectiveRadius=grainData.r>1e-5?grainData.g/grainData.r:_SaturnRingParticleStatistics.y;
                float pixels=2*effectiveRadius*sqrt(band)*projection/distance;
                float detail=smoothstep(.3,1.5,pixels);
                float atlas=grainData.r;
                // minificationで同じ断面積の平均へ収束する。粒が未解像のため画素位置の個粒一致は主張しない。
                float tau=atlas*band;
                float alpha=OmniSaturnFarCoverage(tau,abs(viewDir.y),detail);
                if(abs(_SaturnRingFarProbe)<.5)clip(alpha-1e-5);
                float3 sphereLight=OmniSaturnRingSphereMean(normalize(sunLocal),viewDir);
                // 土星(回転楕円体)の本影。楕円体を単位球へ正規化して、太陽へ向かう光線が球に入るかを見る。
                float3 radii = _SolarRadii.xyz;
                float3 p = positionLocal / radii;
                float3 d = sunLocal / radii;
                float closest = -dot(p, d) / dot(d, d);
                float axisDistance = length(cross(p, d)) / length(d);
                float shadow = (closest > 0.0 && _SolarShadowsOff < 0.5) ? smoothstep(1.0, 1.0 - 0.003, axisDistance) : 0.0;
                float3 color = sphereLight * _BaseColor.rgb * (irradiance * .6 * (1.0-shadow));
                if(_SaturnRingDebug>.5)color=float3(.4,.15,1)*exp2(-_SaturnDebugExposure);
                outputColor = half4(color, alpha * _SolarRing.y);
                if(_SaturnRingFarProbe < -.5)discard;
                if(_SaturnRingFarProbe > .5){
                    float3 probe=_SaturnRingFarProbe<1.5?float3(detail,alpha,abs(viewDir.y)):
                        _SaturnRingFarProbe<2.5?float3(detail,distance/100000,atlas*band*10):float3(1,1,1);
                    outputColor=half4(probe,1);
                }
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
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
            #pragma vertex RingAdaptivePickingVert
            #pragma fragment RingAdaptivePickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _SolarBody;
                float4 _SolarRadii;
                float4 _SolarRing;
            CBUFFER_END
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarRingGeometry.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            OmniPickingVaryings RingAdaptivePickingVert(OmniPickingAttributes input){
                UNITY_SETUP_INSTANCE_ID(input);
                input.positionOS.xyz=RingAdaptivePosition(input.positionOS.xyz,RingPickingMeshUV(input.positionOS.xyz));
                return OmniPickingVert(input);
            }
            void RingAdaptivePickFrag(OmniPickingVaryings input,out half4 color:SV_Target,out float depth:SV_Depth){
                RingPickingDomain(input.positionOS);OmniPickingPickFrag(input,color,depth);
            }
            void RingAdaptiveSelectionFrag(OmniPickingVaryings input,out half4 color:SV_Target,out float depth:SV_Depth){
                RingPickingDomain(input.positionOS);OmniPickingSelectionFrag(input,color,depth);
            }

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
            #pragma vertex RingAdaptivePickingVert
            #pragma fragment RingAdaptiveSelectionFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _SolarBody;
                float4 _SolarRadii;
                float4 _SolarRing;
            CBUFFER_END
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarRingGeometry.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            OmniPickingVaryings RingAdaptivePickingVert(OmniPickingAttributes input){
                UNITY_SETUP_INSTANCE_ID(input);
                input.positionOS.xyz=RingAdaptivePosition(input.positionOS.xyz,RingPickingMeshUV(input.positionOS.xyz));
                return OmniPickingVert(input);
            }
            void RingAdaptivePickFrag(OmniPickingVaryings input,out half4 color:SV_Target,out float depth:SV_Depth){
                RingPickingDomain(input.positionOS);OmniPickingPickFrag(input,color,depth);
            }
            void RingAdaptiveSelectionFrag(OmniPickingVaryings input,out half4 color:SV_Target,out float depth:SV_Depth){
                RingPickingDomain(input.positionOS);OmniPickingSelectionFrag(input,color,depth);
            }

            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
