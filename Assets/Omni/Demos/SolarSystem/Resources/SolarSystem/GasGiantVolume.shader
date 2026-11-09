Shader "Omni/SolarSystem/GasGiantVolume"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/GasGiantField.hlsl"
#include "Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl"
        TEXTURE2D_X(_GasDepth);
TEXTURE2D(_GasVolume); SAMPLER(sampler_GasVolume);
        TEXTURE2D(_GasVolumeMotion); SAMPLER(sampler_GasVolumeMotion);
        float _SaturnRingDebug, _SaturnDebugExposure;
        float3 GasRay(float2 uv)
        {
            float2 clip=uv*2-1;
            #if UNITY_UV_STARTS_AT_TOP
                clip.y=-clip.y;
            #endif
            return normalize(_GasForward.xyz+clip.x*_GasRight.xyz+clip.y*_GasUp.xyz);
        }
        struct MarchOutput { half4 color:SV_Target0; half4 motion:SV_Target1; };
        MarchOutput March(Varyings input)
        {
            float3 direction=GasRay(input.texcoord),origin=_GasEye.xyz;
            float transmittance=1;float3 radiance=0;float distanceMean=0,weight=0;
            float range=GasHeight(origin)>_GasLayer.x?160:65;
            // 奥の体積を手前のVG表面に重ねない。Radial写像を戻して物理距離で比較する。
            float rawDepth=SAMPLE_TEXTURE2D_X(_GasDepth,sampler_PointClamp,input.texcoord).r;
            #if UNITY_REVERSED_Z
            bool hasSurface=rawDepth>1e-7;
            #else
            bool hasSurface=rawDepth<1-1e-7;
            #endif
            if(hasSurface){
                float3 mapped=ComputeWorldSpacePosition(input.texcoord,rawDepth,UNITY_MATRIX_I_VP)-_WorldSpaceCameraPos;
                float distanceKm=length(OmniRadialScreenToPhysicalCameraRelative(mapped))*.001;
                if(isfinite(distanceKm))range=min(range,max(distanceKm,0));
            }
            int count=(int)_GasLayer.w;
            [loop] for(int i=0;i<count;i++)
            {
                float u=(i+.5)/count;float t=range*u*u;
                float dt=range*(2*i+1)/(count*count);
                float3 p=origin+direction*t;
                float density=GasDensity(p); if(density<.0001)continue;
                float height=GasHeight(p);
                float sunBeer=exp(-GasDensity(p+_GasSun.xyz*2)*5)*exp(-max(0,-height)*.018);
                float3 albedo=lerp(_GasCloudColor.rgb,_GasDeepColor.rgb,saturate((15-height)/65));
                float daylight=saturate(_GasSun.y*.8+.2);
                float phase=.55+.45*pow(saturate(dot(direction,_GasSun.xyz)),6);
                float3 light=albedo*_GasSun.w*daylight*(.10+sunBeer*phase*.85);
                light+=float3(.8,.88,1)*GasLightning(p)*_GasSun.w*3;
                if(_SaturnRingDebug>.5)light=float3(.08,.8,1)*exp2(-_SaturnDebugExposure);
                float absorption=1-exp(-density*dt),w=transmittance*absorption;
                radiance+=w*light;distanceMean+=w*t;weight+=w;transmittance*=1-absorption;
                if(transmittance<.0005)break;
            }
            MarchOutput output;output.color=half4(radiance,1-transmittance);
            float3 samplePosition=origin+direction*(distanceMean/max(weight,.00001));
            float3 previousPoint=GasRotate(samplePosition-float3(_GasSettings.x,0,0),-_GasHistory.z)+float3(_GasHistory.w,0,0)-_GasPreviousEye.xyz;
            float4 previous=mul(_GasPreviousViewProjection,float4(previousPoint,1));
            float2 previousUv=previous.xy/max(previous.w,.00001)*.5+.5;
            #if UNITY_UV_STARTS_AT_TOP
                previousUv.y=1-previousUv.y;
            #endif
            float2 velocity=(input.texcoord-previousUv)*_GasHistory.x;
            if(previous.w<=0||any(abs(velocity)>1))velocity=0;
            output.motion=half4(velocity,distanceMean/max(weight,.00001),1-transmittance);
            return output;
        }
        half4 Composite(Varyings input):SV_Target
        {
            half4 scene=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,input.texcoord);
            half4 cloud=SAMPLE_TEXTURE2D(_GasVolume,sampler_GasVolume,input.texcoord);
            return half4(scene.rgb*(1-cloud.a)+cloud.rgb,scene.a);
        }
        half4 Motion(Varyings input):SV_Target
        {
            half4 motion=SAMPLE_TEXTURE2D(_GasVolumeMotion,sampler_GasVolumeMotion,input.texcoord);
            return half4(motion.xy,0,motion.a);
        }
        ENDHLSL
        Pass { Name "GasVolume"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment March
            ENDHLSL
        }
        Pass { Name "GasComposite"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Composite
            ENDHLSL
        }
        Pass { Name "GasMotion" Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Motion
            ENDHLSL
        }
    }
}
