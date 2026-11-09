#ifndef PLANET_GPU_NOISE_DELTA_INCLUDED
#define PLANET_GPU_NOISE_DELTA_INCLUDED
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/PlanetGradientNoise.hlsl"
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/PlanetGpuFinite.hlsl"
float PlanetNoiseFadeValue(float t){return t*t*t*(t*(t*6-15)+10);}
float PlanetNoiseFadeDifference(float t,float d)
{
    return d*(30*t*t*(t-1)*(t-1)+d*(30*t*(2*t*t-3*t+1)+d*(60*t*t-60*t+10+d*(30*t-15+6*d))));
}
float PlanetNoiseDeltaNext(float origin,float delta,int cell){return delta>0?(cell+1-origin)/delta:delta<0?(cell-origin)/delta:2;}
float PlanetNoiseDeltaPiece(uint2 ix,uint2 iy,uint2 iz,uint seed,float3 t,float3 d,out float raw)
{
    float3 u=float3(PlanetNoiseFadeValue(t.x),PlanetNoiseFadeValue(t.y),PlanetNoiseFadeValue(t.z));
    float3 du=float3(PlanetNoiseFadeDifference(t.x,d.x),PlanetNoiseFadeDifference(t.y,d.y),PlanetNoiseFadeDifference(t.z,d.z));
    raw=0;float change=0;
    [unroll]for(int x=0;x<2;x++){[unroll]for(int y=0;y<2;y++){[unroll]for(int z=0;z<2;z++){
        uint2 xx=PlanetNoiseAdd(ix,x),yy=PlanetNoiseAdd(iy,y),zz=PlanetNoiseAdd(iz,z);
        uint h=PlanetNoiseMix(PlanetNoiseMix(PlanetNoiseMix(PlanetNoiseMix(PlanetNoiseMix(PlanetNoiseMix(seed^xx.x)^xx.y)^yy.x)^yy.y)^zz.x)^zz.y);
        float3 g=PlanetNoiseGradientVector(h),w=float3(x==0?1-u.x:u.x,y==0?1-u.y:u.y,z==0?1-u.z:u.z);
        float3 a=float3(x==0?-du.x:du.x,y==0?-du.y:du.y,z==0?-du.z:du.z);
        float weight=(w.x+a.x)*(w.y+a.y)*(w.z+a.z);
        float dw=a.x*(w.y+a.y)*(w.z+a.z)+w.x*a.y*(w.z+a.z)+w.x*w.y*a.z;
        float dotted=dot(g,t-float3(x,y,z));raw+=w.x*w.y*w.z*dotted;
        change+=weight*dot(g,d)+dw*dotted;
    }}}
    return change;
}
float PlanetNoiseClampDifference(float raw,float change)
{
    return raw>1?clamp(change+(raw-1),-2,0):raw< -1?clamp(change+(raw+1),0,2):clamp(change,-1-raw,1-raw);
}
bool PlanetGpuNoiseDifference(uint2 ix,uint2 iy,uint2 iz,uint seed,float3 fraction,float3 delta,out float difference)
{
    difference=0;
    if(!PlanetGpuFinite(fraction)||!PlanetGpuFinite(delta)||any(fraction<0)||any(fraction>=1)||any(abs(delta)>16)){return false;}
    int3 cell=int3(delta.x<0&&fraction.x==0?-1:0,delta.y<0&&fraction.y==0?-1:0,delta.z<0&&fraction.z==0?-1:0);
    float start=0,sum=0,rawOrigin=0;
    [loop]for(int segment=0;segment<52;segment++){
        float3 next=float3(PlanetNoiseDeltaNext(fraction.x,delta.x,cell.x),PlanetNoiseDeltaNext(fraction.y,delta.y,cell.y),PlanetNoiseDeltaNext(fraction.z,delta.z,cell.z));
        float end=max(start,min(1,min(next.x,min(next.y,next.z))));
        float raw;sum+=PlanetNoiseDeltaPiece(PlanetNoiseAdd(ix,cell.x),PlanetNoiseAdd(iy,cell.y),PlanetNoiseAdd(iz,cell.z),seed,fraction+delta*start-float3(cell),delta*(end-start),raw);
        if(segment==0){rawOrigin=raw;}
        if(end>=1){float result=PlanetNoiseClampDifference(rawOrigin,sum);if(!PlanetGpuFinite(result)){return false;}difference=result;return true;}
        if(next.x<=end){cell.x+=delta.x>0?1:-1;}if(next.y<=end){cell.y+=delta.y>0?1:-1;}if(next.z<=end){cell.z+=delta.z>0?1:-1;}
        start=end;
    }
    return false;
}
#endif
