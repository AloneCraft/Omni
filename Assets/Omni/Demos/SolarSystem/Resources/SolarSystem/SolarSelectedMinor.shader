Shader "Omni/SolarSystem/SelectedMinor" {
    Properties {
        [HideInInspector] _MinorSun("Physical sun",Vector)=(0,0,0,0)
        [HideInInspector] _MinorSunAngle("Sun angular radius",Float)=0
        [HideInInspector] _MinorAlbedo("Geometric albedo proxy",Float)=0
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
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "UniversalMaterialType"="Lit" "OmniRadial"="True" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl"
        #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
        #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarShading.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _MinorSun;
            float _MinorSunAngle;
            float _MinorAlbedo;
            float4 _MinorOccluders[4];
        CBUFFER_END
        struct Attributes { UNITY_VERTEX_INPUT_INSTANCE_ID float4 positionOS:POSITION; float3 normalOS:NORMAL; };
        struct Varyings { UNITY_VERTEX_INPUT_INSTANCE_ID float4 positionCS:SV_POSITION; float4 positionOS:TEXCOORD0; float3 physicalNormal:TEXCOORD1; float3 mappedNormal:TEXCOORD2; };
        Varyings MinorVertex(Attributes input){
            UNITY_SETUP_INSTANCE_ID(input);Varyings output=(Varyings)0;UNITY_TRANSFER_INSTANCE_ID(input,output);
            if(OmniRadialUsesLogicalTransform()){
                RadialMapSample sample=OmniRadialObjectSample(input.positionOS.xyz);
                output.positionCS=OmniRadialInvariantLogicalClip(input.positionOS.xyz);
                output.physicalNormal=OmniRadialObjectToLogicalNormal(input.normalOS);
                output.mappedNormal=OmniRadialObjectToMappedNormal(input.positionOS.xyz,input.normalOS,sample);
            }else{
                output.positionCS=OmniRadialInvariantObjectClip(input.positionOS.xyz);
                output.physicalNormal=TransformObjectToWorldNormal(input.normalOS);
                output.mappedNormal=output.physicalNormal;
            }
            output.positionOS=OmniRadialInvariantDepthPosition(input.positionOS.xyz);
            output.physicalNormal*=output.positionOS.w;output.mappedNormal*=output.positionOS.w;return output;
        }
        float MinorVisibility(float3 positionOS){
            if(_SolarShadowsOff>0.5)return 1.0;
            float visible=1;
            [unroll] for(uint k=0;k<4;k++){
                float4 occluder=_MinorOccluders[k];
                if(occluder.w>0){
                    float3 toward=occluder.xyz-positionOS;float distance=max(length(toward),occluder.w);
                    float cosine=dot(toward/distance,_MinorSun.xyz);
                    if(cosine>0){float angle=asin(min(occluder.w/distance,1.0));float separation=acos(clamp(cosine,-1.0,1.0));
                        visible*=SolarDiscVisibleFraction(_MinorSunAngle,angle,separation);}
                }
            }
            return visible;
        }
        void MinorForward(Varyings input,out half4 color:SV_Target,out float depth:SV_Depth){
            UNITY_SETUP_INSTANCE_ID(input);
            float w=max(input.positionOS.w,1e-30);float3 p=input.positionOS.xyz/w;
            float3 normal=normalize(input.physicalNormal/w);
            float diffuse=saturate(dot(normal,_MinorSun.xyz))*MinorVisibility(p);
            // 観測色は不明。表の幾何アルベドを無彩色 Lambert反射率の代理値として使う。
            float brightness=_MinorAlbedo*_MinorSun.w*diffuse;
            color=half4(brightness,brightness,brightness,1);
            depth=OmniRadialResolveFragmentDepth(input.positionOS,input.positionCS.z);
        }
        void MinorDepth(Varyings input,out half4 color:SV_Target,out float depth:SV_Depth){
            UNITY_SETUP_INSTANCE_ID(input);color=input.positionCS.z;depth=OmniRadialResolveFragmentDepth(input.positionOS,input.positionCS.z);
        }
        void MinorNormals(Varyings input,out half4 color:SV_Target,out float depth:SV_Depth){
            UNITY_SETUP_INSTANCE_ID(input);color=half4(normalize(input.mappedNormal/max(input.positionOS.w,1e-30))*0.5+0.5,0);
            depth=OmniRadialResolveFragmentDepth(input.positionOS,input.positionCS.z);
        }
        ENDHLSL
        Pass { Name "ForwardLit" Tags { "LightMode"="UniversalForwardOnly" } Cull Back ZTest LEqual ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex MinorVertex
            #pragma fragment MinorForward
            ENDHLSL
        }
        Pass { Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex MinorVertex
            #pragma fragment MinorDepth
            ENDHLSL
        }
        Pass { Name "DepthNormals" Tags { "LightMode"="DepthNormalsOnly" } ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex MinorVertex
            #pragma fragment MinorNormals
            ENDHLSL
        }
    }
    FallBack Off
}
