// 元データの画素と画面微分で帯域を決める。各octaveの格子原点はCPUの48bit符号化を使う。
#ifndef SOLAR_SURFACE_DETAIL_INCLUDED
#define SOLAR_SURFACE_DETAIL_INCLUDED
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/PlanetNoiseShading.hlsl"
float4 _SolarColorNoiseInfo;
float4 _SolarColorNoiseA[32],_SolarColorNoiseB[32],_SolarColorNoiseC[32],_SolarColorNoiseD[32];
float SolarSourceDetailWeight(float sourceMeters,float pixelMeters)
{
    return sourceMeters>0?smoothstep(1.0,2.0,sourceMeters/max(pixelMeters,1e-8)):0.0;
}
// 最大/最小特異値の画素footprint。斜面の縮みと可視の拡大を分離し、異方性が高い場所のaliasを防ぐ。
void SolarPixelFootprint(float3 localMeters,out float minimumMeters,out float maximumMeters)
{
    float3 dx=ddx(localMeters),dy=ddy(localMeters);
    float a=dot(dx,dx),b=dot(dx,dy),c=dot(dy,dy);
    float discriminant=sqrt(max(0.0,(a-c)*(a-c)+4*b*b));
    maximumMeters=sqrt(max(1e-16,.5*(a+c+discriminant)));
    minimumMeters=sqrt(max(1e-16,(a*c-b*b)/max(1e-16,.5*(a+c+discriminant))));
}
float SolarProceduralColor(float3 localMeters,float pixelMeters,float sourceMeters)
{
    float variation=0;
    [loop]for(int i=0;i<min((int)_SolarColorNoiseInfo.x,32);i++)
    {
        float4 A=_SolarColorNoiseA[i],B=_SolarColorNoiseB[i],C=_SolarColorNoiseC[i],D=_SolarColorNoiseD[i];
        // 1px以下の帯域は評価しない。次の半分の尺度が1〜2pxになる間だけ滑らかに追加する。
        float weight=SolarSourceDetailWeight(D.x*.5,pixelMeters);
        if(weight<=0)continue;
        float3 coordinate=C.xyz+localMeters/D.x;
        float3 integer=floor(coordinate),gradient;
        uint2 ix=PlanetNoiseAdd(PlanetNoiseDecode(A.x,A.y),(int)integer.x);
        uint2 iy=PlanetNoiseAdd(PlanetNoiseDecode(A.z,A.w),(int)integer.y);
        uint2 iz=PlanetNoiseAdd(PlanetNoiseDecode(B.x,B.y),(int)integer.z);
        uint seed=(uint)C.w|((uint)D.w<<16);
        uint octaveSeed=PlanetNoiseMix(seed+0x9e3779b9u*((uint)(B.z+.5)+1u));
        float value=PlanetNoiseSample(ix,iy,iz,octaveSeed,coordinate-integer,gradient);
        variation+=value*weight*pow(.5,.35*i);
    }
    return clamp(variation,-1.0,1.0);
}
#endif
