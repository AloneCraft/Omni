#ifndef PLANET_GPU_KEY_INCLUDED
#define PLANET_GPU_KEY_INCLUDED
// StructuredBufferで32 B。uint64・floatをidentityの演算に使わない。
struct PlanetGpuKey {uint3 x;uint3 y;uint meta;uint reserved;};
uint PlanetKeyFace(PlanetGpuKey key){return key.meta&7u;}
uint PlanetKeyLevel(PlanetGpuKey key){return (key.meta>>3u)&127u;}
bool PlanetKeyWithin(uint3 value,uint level)
{
    if(level==96u){return true;}
    if(level>=64u){return value.z<(1u<<(level-64u));}
    if(level>=32u){return value.z==0u&&value.y<(1u<<(level-32u));}
    return value.z==0u&&value.y==0u&&value.x<(1u<<level);
}
bool PlanetKeyCanonical(PlanetGpuKey key)
{
    uint level=PlanetKeyLevel(key);
    if(key.reserved!=0u||(key.meta&~1023u)!=0u||PlanetKeyFace(key)>=6u||level>96u){return false;}
    return PlanetKeyWithin(key.x,level)&&PlanetKeyWithin(key.y,level);
}
bool PlanetKeyEqual(PlanetGpuKey a,PlanetGpuKey b){return all(a.x==b.x)&&all(a.y==b.y)&&a.meta==b.meta&&a.reserved==b.reserved;}
bool PlanetKeyChild(PlanetGpuKey key,uint quadrant,out PlanetGpuKey result)
{
    result=key;uint level=PlanetKeyLevel(key);
    if(!PlanetKeyCanonical(key)||level==96u||quadrant>3u){return false;}
    result.x=uint3((key.x.x<<1u)|(quadrant&1u),(key.x.y<<1u)|(key.x.x>>31u),(key.x.z<<1u)|(key.x.y>>31u));
    result.y=uint3((key.y.x<<1u)|(quadrant>>1u),(key.y.y<<1u)|(key.y.x>>31u),(key.y.z<<1u)|(key.y.y>>31u));
    result.meta=PlanetKeyFace(key)|((level+1u)<<3u);return true;
}
bool PlanetKeyParent(PlanetGpuKey key,out PlanetGpuKey result)
{
    result=key;uint level=PlanetKeyLevel(key);
    if(!PlanetKeyCanonical(key)||level==0u){return false;}
    result.x=uint3((key.x.x>>1u)|(key.x.y<<31u),(key.x.y>>1u)|(key.x.z<<31u),key.x.z>>1u);
    result.y=uint3((key.y.x>>1u)|(key.y.y<<31u),(key.y.y>>1u)|(key.y.z<<31u),key.y.z>>1u);
    result.meta=PlanetKeyFace(key)|((level-1u)<<3u);return true;
}
uint3 PlanetKeyShiftRight(uint3 value,uint amount)
{
    uint words=amount>>5u,bits=amount&31u;
    uint3 p=words==0u?value:words==1u?uint3(value.y,value.z,0u):words==2u?uint3(value.z,0u,0u):uint3(0u,0u,0u);
    if(bits==0u){return p;}
    return uint3((p.x>>bits)|(p.y<<(32u-bits)),(p.y>>bits)|(p.z<<(32u-bits)),p.z>>bits);
}
bool PlanetKeyContains(PlanetGpuKey key,PlanetGpuKey other)
{
    if(!PlanetKeyCanonical(key)||!PlanetKeyCanonical(other)||PlanetKeyFace(key)!=PlanetKeyFace(other)||PlanetKeyLevel(key)>PlanetKeyLevel(other)){return false;}
    uint shift=PlanetKeyLevel(other)-PlanetKeyLevel(key);
    return all(key.x==PlanetKeyShiftRight(other.x,shift))&&all(key.y==PlanetKeyShiftRight(other.y,shift));
}
uint PlanetKeyHash(PlanetGpuKey key)
{
    uint h=2166136261u;
    h=(h^key.x.x)*16777619u;h=(h^key.x.y)*16777619u;h=(h^key.x.z)*16777619u;
    h=(h^key.y.x)*16777619u;h=(h^key.y.y)*16777619u;h=(h^key.y.z)*16777619u;h=(h^key.meta)*16777619u;
    h^=h>>16u;h*=0x7feb352du;h^=h>>15u;h*=0x846ca68bu;return h^(h>>16u);
}
#endif
