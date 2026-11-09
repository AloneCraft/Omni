#ifndef SOLAR_RING_GEOMETRY_INCLUDED
#define SOLAR_RING_GEOMETRY_INCLUDED

            float3 RingEyeObjectPosition(){
                if(OmniRadialUsesLogicalTransform()&&!OmniRadialUsesSharedUnityTransform()){
                    float3 m;float e;OmniRadialLogicalEyePosition(float3(0,0,0),m,e);
                    return OmniRadialInverseDirection(OmniRadialBasis(),-m)*exp2(clamp(e-OmniRadialTransformExponentsValue().y,-126.0,126.0));
                }
                return TransformWorldToObject(GetCameraPositionWS());
            }

            float3 RingAdaptivePosition(float3 positionOS,float2 meshUV){
                float3 eye=RingEyeObjectPosition()*(2*_SolarRadii.xyz);
                float radial=length(eye.xz);
                float nearest=max(abs(eye.y),max(74658000-radial,radial-136780000));
                float projection=.5*_ScreenParams.y*abs(unity_CameraProjection._m11);
                float range=6*projection/.3+16;
                // The fixed 512x16 annulus has no vertices near an observer inside it.
                // Radial mapping bends those distant triangles away from the detail handoff.
                // Reuse its UV topology as a camera-centred logarithmic grid before detail resolves.
                float weight=1-smoothstep(2*range,4*range,nearest);
                if(weight<=0)return positionOS;
                float extent=radial+136780000+256;
                float radius=64*(exp2(log2(1+extent/64)*meshUV.x)-1);
                float angle=frac(meshUV.y)*6.28318530718;
                float3 local=float3(eye.x+cos(angle)*radius,0,eye.z+sin(angle)*radius);
                return lerp(positionOS,local/(2*_SolarRadii.xyz),weight);
            }

        float2 RingPickingMeshUV(float3 p){
            float radius=length(p.xz*(2*_SolarRadii.xz));
            return float2(saturate((radius-74658000)/(136780000-74658000)),atan2(p.z,p.x)/6.28318530718);
        }
        void RingPickingDomain(float4 p){
            float3 physical=p.xyz/max(p.w,1e-30)*(2*_SolarRadii.xyz);
            float radius=length(physical.xz);clip(radius-74658000);clip(136780000-radius);
        }

#endif
