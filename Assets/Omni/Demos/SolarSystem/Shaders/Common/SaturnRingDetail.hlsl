// SolarSystem専用。粒の固定seedと基準時刻でCPU/GPUの姿勢と岩肌を共有する。
#ifndef SATURN_RING_DETAIL_INCLUDED
#define SATURN_RING_DETAIL_INCLUDED
float _SaturnDebugExposure;float _SaturnRingDebug, _SaturnRingSeconds,_SaturnDetailStrength;float _SaturnShapeAreas[8];
TEXTURE2D_ARRAY(_SaturnRockNormals); SAMPLER(sampler_SaturnRockNormals);
float4 SaturnRotationAt(uint seed,float seconds){
    float a=(seed&1023)/1023.0,b=((seed>>10)&1023)/1023.0,c=((seed>>20)&1023)/1023.0;
    float4 q=float4(sqrt(1-a)*sin(6.2831853*b),sqrt(1-a)*cos(6.2831853*b),sqrt(a)*sin(6.2831853*c),sqrt(a)*cos(6.2831853*c));
    float3 axis=float3(2*b-1,2*c-1,2*a-1);axis=dot(axis,axis)<.001?float3(0,1,0):normalize(axis);
    float angle=radians(fmod(seconds*(1+(seed%5001)/1000.0),360))*.5;
    float4 r=float4(axis*sin(angle),cos(angle));
    return float4(r.w*q.xyz+q.w*r.xyz+cross(r.xyz,q.xyz),r.w*q.w-dot(r.xyz,q.xyz));
}
float4 SaturnRotation(uint seed){return SaturnRotationAt(seed,_SaturnRingSeconds);}
float3 SaturnRotate(float4 q,float3 p){return p+2*cross(q.xyz,cross(q.xyz,p)+q.w*p);}
float3 SaturnRockNormal(float3 n,uint seed,out float albedo){
    n=normalize(n);float2 uv=float2(atan2(n.z,n.x)/6.2831853+.5,acos(clamp(n.y,-1,1))/3.14159265);
    float4 rock=SAMPLE_TEXTURE2D_ARRAY(_SaturnRockNormals,sampler_SaturnRockNormals,uv,seed%8);
    float3 axis=abs(n.y)<.95?float3(0,1,0):float3(1,0,0),t=normalize(cross(axis,n)),b=cross(n,t);
    float3 detail=rock.xyz*2-1;albedo=lerp(.9,1.1,rock.a);
    return normalize(n*max(.1,detail.z)+(t*detail.x+b*detail.y)*_SaturnDetailStrength);
}
float3 SaturnDebug(float3 color,float3 stage){return _SaturnRingDebug>.5?stage*exp2(-_SaturnDebugExposure):color;}
#endif
