#ifndef PLANET_GPU_CUBIC_HEIGHT_INCLUDED
#define PLANET_GPU_CUBIC_HEIGHT_INCLUDED
struct PlanetGpuCubicPatch{int4 region;float4 c0,c1,c2,c3;};
bool PlanetCubicContains(PlanetGpuCubicPatch p,int2 ij){return all(ij>=p.region.xy)&&all(ij<p.region.zw);}
float PlanetCubicHeight(PlanetGpuCubicPatch p,float2 delta)
{
    float y=delta.y;
    float a=((p.c0.w*y+p.c0.z)*y+p.c0.y)*y+p.c0.x;
    float b=((p.c1.w*y+p.c1.z)*y+p.c1.y)*y+p.c1.x;
    float c=((p.c2.w*y+p.c2.z)*y+p.c2.y)*y+p.c2.x;
    float d=((p.c3.w*y+p.c3.z)*y+p.c3.y)*y+p.c3.x;
    return ((d*delta.x+c)*delta.x+b)*delta.x+a;
}
#endif
