#ifndef VG_PLANET_NOISE_SHADING_INCLUDED
#define VG_PLANET_NOISE_SHADING_INCLUDED
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/PlanetGradientNoise.hlsl"
float4 _VGNoiseShadingInfo;
float4 _VGNoiseShadingA[64],_VGNoiseShadingB[64],_VGNoiseShadingC[64],_VGNoiseShadingD[64];

// CPU の形の帯域とは独立に、画素が表せる帯域だけの勾配を評価する。元の頂点法線には noise を含めない。
float3 VGPlanetNoiseShadingNormal(float3 basisNormal,float3 direction,float3 localMeters,float pixelMeters)
{
    float3 gradient=0.0;
    [loop] for(int i=0;i<min((int)_VGNoiseShadingInfo.x,64);i++)
    {
        float4 A=_VGNoiseShadingA[i],B=_VGNoiseShadingB[i],C=_VGNoiseShadingC[i],D=_VGNoiseShadingD[i];
        float weight=PlanetNoiseBandWeight(D.x,pixelMeters);
        if(weight<=0.0){continue;}
        float3 coordinate=C.xyz+localMeters/D.x;
        float3 integer=floor(coordinate),g;
        uint2 ix=PlanetNoiseAdd(PlanetNoiseDecode(A.x,A.y),(int)integer.x);
        uint2 iy=PlanetNoiseAdd(PlanetNoiseDecode(A.z,A.w),(int)integer.y);
        uint2 iz=PlanetNoiseAdd(PlanetNoiseDecode(B.x,B.y),(int)integer.z);
        uint seed=(uint)C.w|((uint)D.w<<16);
        uint octaveSeed=PlanetNoiseMix(seed+0x9e3779b9u*((uint)(B.z+0.5)+1u));
        PlanetNoiseSample(ix,iy,iz,octaveSeed,coordinate-integer,g);
        gradient+=g*(weight*D.y/D.x);
    }
    gradient-=direction*dot(direction,gradient);
    return normalize(basisNormal/max(dot(basisNormal,direction),0.05)-gradient);
}
#endif
