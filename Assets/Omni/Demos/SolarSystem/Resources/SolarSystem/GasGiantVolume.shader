Shader "Omni/SolarSystem/GasGiantVolume"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl"
        #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/GasGiantField.hlsl"
        TEXTURE2D_X(_GasDepth);
        TEXTURE2D(_GasVolume);SAMPLER(sampler_GasVolume);
        TEXTURE2D(_GasVolumeMotion);SAMPLER(sampler_GasVolumeMotion);
        TEXTURE2D(_GasCurrentMotion);TEXTURE2D(_GasHistoryColor);TEXTURE2D(_GasHistoryMotion);
        float4 _GasVolumeTexelSize;float _GasResolveHistory;
        float _SaturnRingDebug,_SaturnDebugExposure;
        float3 GasRay(float2 uv){
            float2 clip=uv*2-1;
            #if UNITY_UV_STARTS_AT_TOP
            clip.y=-clip.y;
            #endif
            return normalize(_GasForward.xyz+clip.x*_GasRight.xyz+clip.y*_GasUp.xyz);
        }
        float GasOpaqueDistance(float2 uv){
            float raw=SAMPLE_TEXTURE2D_X(_GasDepth,sampler_PointClamp,uv).r;
            #if UNITY_REVERSED_Z
            bool hit=raw>1e-7;
            #else
            bool hit=raw<1-1e-7;
            #endif
            if(!hit)return 1e8;
            float3 mapped=ComputeWorldSpacePosition(uv,raw,UNITY_MATRIX_I_VP)-_WorldSpaceCameraPos;
            return length(OmniRadialScreenToPhysicalCameraRelative(mapped))*.001;
        }
        float GasSunTransmission(float3 p){
            float optical=0;
            [unroll]for(int j=0;j<4;j++){
                float distance=.6*exp2(j);float step=.6*exp2(j);
                optical+=GasField(p+_GasSun.xyz*distance,0).x*step;
            }
            return exp(-min(optical,16));
        }
        struct MarchOutput{half4 color:SV_Target0;half4 motion:SV_Target1;};
        MarchOutput March(Varyings input){
            float3 direction=GasRay(input.texcoord),origin=_GasEye.xyz;
            float range=min(GasHeight(origin)>_GasLayer.x?180:65,GasOpaqueDistance(input.texcoord));
            int count=(int)_GasLayer.w;
            float jitter=frac(52.9829189*frac(dot(input.positionCS.xy,float2(.06711056,.00583715))+_GasTemporal.x*.0618));
            float transmission=1;float3 radiance=0;float distanceMean=0,weight=0,sunBeer=1;
            float cosine=dot(direction,_GasSun.xyz),g=_GasVortex.z;
            float phase=(1-g*g)/(12.5663706*pow(max(.03,1+g*g-2*g*cosine),1.5));
            [loop]for(int i=0;i<count;i++){
                float u=(i+jitter)/count,t=range*u*u,dt=range*(2*i+1)/(count*count);
                float3 p=origin+direction*t;float detail=1-smoothstep(6,24,t);
                float4 field=GasField(p,detail);float density=field.x;
                if(density<.0001){continue;}
                // 低周波の照明は4区間で共有し、視線の細部密度と別に更新する。
                if((i&3)==0||weight==0)sunBeer=GasSunTransmission(p);
                float height=GasHeight(p);float3 radial=normalize(p+float3(0,_GasEye.w,0));
                float daylight=saturate(dot(radial,_GasSun.xyz)*.8+.2);
                float3 albedo=lerp(_GasCloudColor.rgb,_GasDeepColor.rgb,saturate((10-height)/80));
                float depthAttenuation=exp(-max(0,-height)*.006);
                float multi=_GasVortex.w*(1-sunBeer)*depthAttenuation;
                float3 light=albedo*_GasSun.w*daylight*(sunBeer*(phase+.10)+multi);
                light+=float3(.7,.82,1)*GasLightning(p)*_GasSun.w*4*saturate(density*12);
                if(_SaturnRingDebug>.5){
                    int mode=(int)_GasHistory.w;
                    float3 debug=lerp(float3(.08,.32,.9),float3(1,.38,.08),field.y);
                    if(mode==1)debug=field.y*float3(1,.38,.08);
                    if(mode==2)debug=field.z*float3(1,.9,.1);
                    if(mode==4)debug=.5+.5*normalize(GasVelocity(p)+float3(.0001,0,0));
                    if(mode==5)debug=transmission.xxx;
                    if(mode==6)debug=(sunBeer*.8+multi).xxx;
                    if(mode==7)debug=lerp(float3(1,.1,.1),float3(.1,1,.2),_GasHistory.x);
                    light=debug*exp2(-_SaturnDebugExposure);
                }
                float absorption=1-exp(-density*dt),w=transmission*absorption;
                radiance+=w*light;distanceMean+=w*t;weight+=w;transmission*=1-absorption;
                if(transmission<.0005)break;
            }
            float mean=distanceMean/max(weight,1e-6);float3 samplePosition=origin+direction*mean;
            float3 previousPoint=GasPreviousPosition(samplePosition,_GasHistory.y)-_GasPreviousEye.xyz;
            float4 previous=mul(_GasPreviousViewProjection,float4(previousPoint,1));
            float2 previousUv=previous.xy/max(previous.w,1e-5)*.5+.5;
            #if UNITY_UV_STARTS_AT_TOP
            previousUv.y=1-previousUv.y;
            #endif
            float2 velocity=(input.texcoord-previousUv)*_GasHistory.x;
            if(previous.w<=0||any(abs(velocity)>1)||weight<1e-5)velocity=0;
            MarchOutput output;output.color=half4(radiance,1-transmission);output.motion=half4(velocity,mean,1-transmission);return output;
        }
        MarchOutput Resolve(Varyings input){
            float2 uv=input.texcoord;float4 current=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv);
            float4 motion=SAMPLE_TEXTURE2D(_GasCurrentMotion,sampler_PointClamp,uv);
            float2 previousUv=uv-motion.xy;float valid=_GasResolveHistory;
            if(any(previousUv<0)||any(previousUv>1))valid=0;
            if(valid>.5){
                float4 oldMotion=SAMPLE_TEXTURE2D(_GasHistoryMotion,sampler_PointClamp,previousUv);
                if(abs(oldMotion.z-motion.z)>max(.25,motion.z*.15)||abs(oldMotion.w-motion.w)>.2)valid=0;
            }
            if(valid>.5){
                float4 lo=current,hi=current;
                [unroll]for(int y=-1;y<=1;y++)[unroll]for(int x=-1;x<=1;x++){
                    float4 sampleColor=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,uv+float2(x,y)*_GasVolumeTexelSize.xy);
                    lo=min(lo,sampleColor);hi=max(hi,sampleColor);
                }
                float4 old=SAMPLE_TEXTURE2D(_GasHistoryColor,sampler_LinearClamp,previousUv);
                old=clamp(old,lo,hi);float temporal=_GasHistory.z*saturate(1-length(motion.xy)*8);
                current=lerp(current,old,temporal);
            }
            MarchOutput result;result.color=current;result.motion=motion;return result;
        }
        half4 Composite(Varyings input):SV_Target{
            half4 scene=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,input.texcoord);
            half4 cloud=SAMPLE_TEXTURE2D(_GasVolume,sampler_LinearClamp,input.texcoord);
            return half4(scene.rgb*(1-cloud.a)+cloud.rgb,scene.a);
        }
        half4 Motion(Varyings input):SV_Target{half4 m=SAMPLE_TEXTURE2D(_GasVolumeMotion,sampler_PointClamp,input.texcoord);return half4(m.xy,0,m.a);}
        ENDHLSL
        Pass{Name "GasVolume" HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment March
            ENDHLSL
        }
        Pass{Name "GasComposite" HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Composite
            ENDHLSL
        }
        Pass{Name "GasMotion" Blend SrcAlpha OneMinusSrcAlpha HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Motion
            ENDHLSL
        }
        Pass{Name "GasTemporal" HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Resolve
            ENDHLSL
        }
    }
}
