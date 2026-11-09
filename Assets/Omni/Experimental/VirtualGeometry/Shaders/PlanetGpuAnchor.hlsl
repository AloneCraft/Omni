#ifndef PLANET_GPU_ANCHOR_INCLUDED
#define PLANET_GPU_ANCHOR_INCLUDED
#include "PlanetGpuKey.hlsl"
#include "PlanetGpuSmallAngle.hlsl"
struct PlanetGpuAnchor {PlanetGpuKey key;float4 tangentRadiusAngle;float4 fromCamera;};
void PlanetFaceAxes(uint face,out float3 n,out float3 u,out float3 v)
{
    if(face==0u){n=float3(1,0,0);u=float3(0,0,1);v=float3(0,1,0);}
    else if(face==1u){n=float3(-1,0,0);u=float3(0,0,-1);v=float3(0,1,0);}
    else if(face==2u){n=float3(0,1,0);u=float3(1,0,0);v=float3(0,0,1);}
    else if(face==3u){n=float3(0,-1,0);u=float3(1,0,0);v=float3(0,0,-1);}
    else if(face==4u){n=float3(0,0,1);u=float3(-1,0,0);v=float3(0,1,0);}
    else{n=float3(0,0,-1);u=float3(1,0,0);v=float3(0,1,0);}
}
bool PlanetAnchorCenter(PlanetGpuAnchor anchor,PlanetGpuKey child,out float3 sphereOffset,out float3 direction,out float3 fromCamera)
{
    sphereOffset=0;direction=0;fromCamera=0;
    if(!PlanetKeyContains(anchor.key,child)||PlanetKeyLevel(child)>94u){return false;}
    uint depth=PlanetKeyLevel(child)-PlanetKeyLevel(anchor.key);if(depth>10u){return false;}
    uint mask=(1u<<depth)-1u;float2 fraction=(float2(child.x.x&mask,child.y.x&mask)+.5f)*exp2(-float(depth))-.5f;
    float2 t=PlanetTanDisplacement(fraction*anchor.tangentRadiusAngle.w),p=anchor.tangentRadiusAngle.xy;
    float2 d=t*(1+p*p)/(1-p*t);
    float3 n,u,v;PlanetFaceAxes(PlanetKeyFace(anchor.key),n,u,v);
    float3 p0=n+p.x*u+p.y*v,delta=d.x*u+d.y*v,q=p0+delta;
    float l0=sqrt(dot(p0,p0)),l=sqrt(dot(q,q));
    float correction=(2*dot(p0,delta)+dot(delta,delta))/(l*l0*(l0+l));
    sphereOffset=(delta/l-p0*correction)*anchor.tangentRadiusAngle.z;
    direction=q/l;fromCamera=anchor.fromCamera.xyz+sphereOffset;
    return all(isfinite(sphereOffset))&&all(isfinite(direction))&&all(isfinite(fromCamera));
}
#endif
