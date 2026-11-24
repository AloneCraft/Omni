Shader "Omni/SolarSystem/GasCloudVG"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "OmniRadial"="True" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl"
        #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
        #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SaturnRingMotion.hlsl"
        #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/GasGiantField.hlsl"
        #include "Assets/Omni/Experimental/Core/VirtualGeometry/Shaders/VirtualGeometryVertexInput.hlsl"
        float4 _GasChunk;float _GasChunkAngle;
        float _SaturnRingDebug,_SaturnDebugExposure;
        struct GasVaryings { float4 positionCS:SV_POSITION;float4 positionOS:TEXCOORD0;float3 normal:TEXCOORD1; };
        GasVaryings GasVertex(uint id:SV_VertexID)
        {
            VGVertexData v=VGLoadVertexData(id);GasVaryings o;
            o.positionCS=SolarInvariantLogicalClip(v.positionOS);
            o.positionOS=SolarInvariantDepthPosition(v.positionOS);o.normal=v.normalOS*o.positionOS.w;return o;
        }
        float3 GasSurface(GasVaryings input)
        {
            float3 p=input.positionOS.xyz/max(input.positionOS.w,1e-30);
            float3 field=_GasChunk.xyz+GasRotate(p,_GasChunkAngle)*_GasChunk.w;
            float height=GasHeight(field);
            clip(height-_GasLayer.y);clip(_GasLayer.x-height);
            clip(length(field.xz)-GasFunnel(height));
            return p;
        }
        float GasSurfaceDepth(float3 p)
        {
            float4 projected=SolarInvariantLogicalClip(p);clip(projected.w-1e-30);
            float raw=projected.z/projected.w;
            #if !defined(UNITY_REVERSED_Z)
                raw=(raw-UNITY_NEAR_CLIP_VALUE)/(1-UNITY_NEAR_CLIP_VALUE);
            #endif
            clip(raw);clip(1-raw);return SolarInvariantFragmentDepth(SolarInvariantDepthPosition(p),raw);
        }
        void GasForward(GasVaryings input,out half4 color:SV_Target,out float depth:SV_Depth)
        {
            float3 p=GasSurface(input);float3 field=_GasChunk.xyz+GasRotate(p,_GasChunkAngle)*_GasChunk.w;
            float3 normal=GasRotate(normalize(input.normal/max(input.positionOS.w,1e-30)),_GasChunkAngle);
            float height=GasHeight(field);
            float3 tint=lerp(_GasCloudColor.rgb,_GasDeepColor.rgb,saturate((15-height)/65));
            float daylight=saturate(_GasSun.y*.8+.2);
            float direct=saturate(dot(normal,_GasSun.xyz));
            float attenuation=exp(-max(0,-height)*.018);
            float3 light=tint*_GasSun.w*daylight*(.12+.88*direct*attenuation);
            light+=float3(.8,.88,1)*GasLightning(field)*_GasSun.w*3;
            if(_SaturnRingDebug>.5)light=float3(1,.22,.06)*exp2(-_SaturnDebugExposure);
            color=half4(light,1);depth=GasSurfaceDepth(p);
        }
        void GasDepth(GasVaryings input,out half4 color:SV_Target,out float depth:SV_Depth)
        { float3 p=GasSurface(input);color=0;depth=GasSurfaceDepth(p); }
        void GasNormals(GasVaryings input,out half4 color:SV_Target,out float depth:SV_Depth)
        { float3 p=GasSurface(input);RadialMapSample sample=OmniRadialObjectSample(p);color=half4(OmniRadialObjectToMappedNormal(p,normalize(input.normal),sample)*.5+.5,0);depth=GasSurfaceDepth(p); }
        void GasMotion(GasVaryings input,out half4 color:SV_Target,out float depth:SV_Depth)
        { float3 p=GasSurface(input);color=SaturnSurfaceVelocity(p,p);depth=GasSurfaceDepth(p); }
        ENDHLSL
        Pass { Name "VirtualGeometryForward" Tags { "LightMode"="VirtualGeometryForward" } ZWrite On Cull Back
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex GasVertex
            #pragma fragment GasForward
            ENDHLSL
        }
        Pass { Name "VirtualGeometryDepthOnly" Tags { "LightMode"="VirtualGeometryDepthOnly" } ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex GasVertex
            #pragma fragment GasDepth
            ENDHLSL
        }
        Pass { Name "VirtualGeometryDepthNormals" Tags { "LightMode"="VirtualGeometryDepthNormals" } ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex GasVertex
            #pragma fragment GasNormals
            ENDHLSL
        }
        Pass { Name "MotionVectors" Tags { "LightMode"="MotionVectors" } ZWrite On ColorMask RG
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex GasVertex
            #pragma fragment GasMotion
            ENDHLSL
        }
    }
}
