Shader "Omni/SolarSystem/SaturnRingIceMesh" {
    Properties {
        _RingNearCoverage("VG coverage",Float)=1
        _RingResolvedCoverage("Resolved coverage",Float)=1
        _RingTint("Ice/rock tint",Color)=(1,1,1,1)
        _RingOpacity("Near layer coverage",Float)=1
        [HideInInspector] _RingDiameter("Physical ice diameter m",Float)=1
        [HideInInspector] _RingSeed("Stable seed limbs",Vector)=(0,0,0,0)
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
        #include "Assets/Omni/Demos/Shared/Shaders/SaturnRingIce.hlsl"
        #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SaturnRingDetail.hlsl"
        #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SaturnRingMotion.hlsl"
        #include "Assets/Omni/Experimental/Core/VirtualGeometry/Shaders/VirtualGeometryVertexInput.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _RingTint;
            float _RingOpacity; float _RingNearCoverage; float _RingResolvedCoverage;
            float _RingDiameter; float4 _RingSeed;
            float4 _RingBasisRow0, _RingBasisRow1, _RingBasisRow2;
            float4 _MinorSun;
            float _MinorSunAngle;
            float _MinorAlbedo;
            float4 _MinorOccluders[4];
        CBUFFER_END
        struct Attributes { UNITY_VERTEX_INPUT_INSTANCE_ID float4 positionOS:POSITION; float3 normalOS:NORMAL; };
        struct Varyings { UNITY_VERTEX_INPUT_INSTANCE_ID float4 positionCS:SV_POSITION; float4 positionOS:TEXCOORD0; float3 physicalNormal:TEXCOORD1; float3 mappedNormal:TEXCOORD2; nointerpolation float3 eyeOS:TEXCOORD3; float3 meshNormalOS:TEXCOORD4; };
        Varyings MinorVertex(Attributes input){
            UNITY_SETUP_INSTANCE_ID(input);Varyings output=(Varyings)0;UNITY_TRANSFER_INSTANCE_ID(input,output);
            if(OmniRadialUsesLogicalTransform()){
                RadialMapSample sample=OmniRadialObjectSample(input.positionOS.xyz);
                output.positionCS=SolarInvariantLogicalClip(input.positionOS.xyz);
                output.physicalNormal=OmniRadialObjectToLogicalNormal(input.normalOS);
                output.mappedNormal=OmniRadialObjectToMappedNormal(input.positionOS.xyz,input.normalOS,sample);
            }else{
                output.positionCS=SolarInvariantObjectClip(input.positionOS.xyz);
                output.physicalNormal=TransformObjectToWorldNormal(input.normalOS);
                output.mappedNormal=output.physicalNormal;
            }
            // Logical差をobject基底で戻す。巨大な絶対Unity座標は使用しない。
            if(OmniRadialUsesLogicalTransform()&&!OmniRadialUsesSharedUnityTransform()){
                float3 mantissa;float exponent;OmniRadialLogicalEyePosition(float3(0,0,0),mantissa,exponent);
                output.eyeOS=OmniRadialInverseDirection(OmniRadialBasis(),-mantissa)*exp2(clamp(exponent-OmniRadialTransformExponentsValue().y,-126.0,126.0));
            }else output.eyeOS=TransformWorldToObject(GetCameraPositionWS());
            output.positionOS=SolarInvariantDepthPosition(input.positionOS.xyz);
            output.meshNormalOS=input.normalOS*output.positionOS.w;output.physicalNormal*=output.positionOS.w;output.mappedNormal*=output.positionOS.w;return output;
        }
        float MinorVisibility(float3 positionOS){
            if(_SolarShadowsOff>0.5)return 1.0;
            positionOS=float3(dot(_RingBasisRow0.xyz,positionOS),dot(_RingBasisRow1.xyz,positionOS),dot(_RingBasisRow2.xyz,positionOS));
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
        // 可視・深度・法線で同じcoverageを使い、透明な岩の深度だけが残ることを防ぐ。
        void RingCoverage(float2 pixel){
            uint2 q=(uint2)floor(pixel) & 3;
            const float bayer[16]={0,8,2,10,12,4,14,6,3,11,1,9,15,7,13,5};
            clip(_RingNearCoverage-(bayer[q.y*4+q.x]+0.5)/16.0);
        }
        // VGが復元した実meshの表面を使う。解析球の交点へ置き換えない。
        void MeshSurface(Varyings input,out float3 p,out float3 direction,out float3 h,out float3 h2){
            p=input.positionOS.xyz/max(input.positionOS.w,1e-30);
            direction=normalize(p-input.eyeOS);
            int3 seed=int3(_RingSeed.xy,0);h=CosmicHash3(seed);h2=CosmicHash3(seed+int3(7,131,17));
        }
        // 実mesh表面の投影深度。Forward/Depth/Normalsは同じ表面と関数を使う。
        float MeshSurfaceDepth(float3 p){
            precise float4 projected=OmniRadialUsesLogicalTransform()?SolarInvariantLogicalClip(p):SolarInvariantObjectClip(p);
            clip(projected.w-1e-30);
            precise float raw=projected.z/projected.w;
            #if !defined(UNITY_REVERSED_Z)
                raw=(raw-UNITY_NEAR_CLIP_VALUE)/(1.0-UNITY_NEAR_CLIP_VALUE);
            #endif
            clip(raw);clip(1.0-raw);
            return SolarInvariantFragmentDepth(SolarInvariantDepthPosition(p),raw);
        }
        void MinorForward(Varyings input,out half4 color:SV_Target,out float depth:SV_Depth){
            UNITY_SETUP_INSTANCE_ID(input);RingCoverage(input.positionCS.xy);
            float3 p,direction,h,h2;MeshSurface(input,p,direction,h,h2);
            // 基底の列で物理world方向をobject方向へ戻す（行のdotは順変換なので使わない）。
            float3 lightDir=_RingBasisRow0.xyz*_MinorSun.x+_RingBasisRow1.xyz*_MinorSun.y+_RingBasisRow2.xyz*_MinorSun.z;
            float3 meshNormal=normalize(input.meshNormalOS/max(input.positionOS.w,1e-30));
            float albedo;uint seed=(uint)_RingSeed.x|((uint)_RingSeed.y<<16);meshNormal=SaturnRockNormal(meshNormal,seed,albedo);
            float3 ice=OmniSaturnRingSurface(meshNormal,normalize(lightDir),-direction)*MinorVisibility(p)*_MinorSun.w*_MinorAlbedo*albedo;ice=SaturnDebug(ice,float3(1,.18,.04));
            color=half4(ice,1);
            depth=MeshSurfaceDepth(p);
        }
        void MinorDepth(Varyings input,out half4 color:SV_Target,out float depth:SV_Depth){
            UNITY_SETUP_INSTANCE_ID(input);RingCoverage(input.positionCS.xy);
            float3 p,direction,h,h2;MeshSurface(input,p,direction,h,h2);
            depth=MeshSurfaceDepth(p);color=depth;
        }
        void MinorNormals(Varyings input,out half4 color:SV_Target,out float depth:SV_Depth){
            UNITY_SETUP_INSTANCE_ID(input);RingCoverage(input.positionCS.xy);
            float3 p,direction,h,h2;MeshSurface(input,p,direction,h,h2);
            float3 normal=normalize(input.meshNormalOS/max(input.positionOS.w,1e-30));
            if(OmniRadialUsesLogicalTransform()){
                RadialMapSample sample=OmniRadialObjectSample(p);normal=OmniRadialObjectToMappedNormal(p,normal,sample);
            }else normal=TransformObjectToWorldNormal(normal);
            color=half4(normalize(normal)*.5+.5,0);
            depth=MeshSurfaceDepth(p);
        }
        Varyings RingVgVertex(uint vertexID:SV_VertexID){
            VGVertexData vertex=VGLoadVertexData(vertexID);Attributes input=(Attributes)0;
            input.positionOS=float4(vertex.positionOS,1);input.normalOS=vertex.normalOS;return MinorVertex(input);
        }
        void RingMotion(Varyings input,out half4 color:SV_Target,out float depth:SV_Depth){
            UNITY_SETUP_INSTANCE_ID(input);
            RingCoverage(input.positionCS.xy);float3 p,d,h,h2;MeshSurface(input,p,d,h,h2);
            color=SaturnSurfaceVelocity(p,p);depth=MeshSurfaceDepth(p);
        }
        ENDHLSL
        Pass { Name "VirtualGeometryForward" Tags { "LightMode"="VirtualGeometryForward" } Cull Back ZTest LEqual ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RingVgVertex
            #pragma fragment MinorForward
            ENDHLSL
        }
        Pass { Name "VirtualGeometryDepthOnly" Tags { "LightMode"="VirtualGeometryDepthOnly" } ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RingVgVertex
            #pragma fragment MinorDepth
            ENDHLSL
        }
        Pass { Name "VirtualGeometryDepthNormals" Tags { "LightMode"="VirtualGeometryDepthNormals" } ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RingVgVertex
            #pragma fragment MinorNormals
            ENDHLSL
        }
        Pass { Name "MotionVectors" Tags { "LightMode"="MotionVectors" } Cull Off ZWrite On ColorMask RG
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RingVgVertex
            #define OMNI_VIRTUAL_GEOMETRY_PROCEDURAL 1
            #pragma fragment RingMotion
            ENDHLSL
        }
    }
    FallBack Off
}
