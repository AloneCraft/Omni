#ifndef OMNI_GAS_GIANT_FIELD
#define OMNI_GAS_GIANT_FIELD
float4 _GasEye, _GasSun, _GasCloudColor, _GasDeepColor, _GasSettings, _GasLayer, _GasStorm;
float4 _GasRight, _GasUp, _GasForward;
float4x4 _GasPreviousViewProjection;
float4 _GasPreviousEye, _GasHistory;
float4 _GasLobes[8];
float GasCloudSdf(float3 p)
{
    float d=10;
    [unroll] for(int i=0;i<8;i++)
    {
        float b=length(p-_GasLobes[i].xyz)-_GasLobes[i].w;
        float h=saturate(.5+.5*(b-d)/.08);
        d=lerp(b,d,h)-.08*h*(1-h);
    }
    return d;
}
uint GasHash(int3 p,uint seed)
{
    uint h=(uint)p.x*1597334677u^(uint)p.y*3812015801u^(uint)p.z*2798796415u^seed;
    h^=h>>16;h*=2246822519u;return h^(h>>13);
}
float GasHeight(float3 p) { return p.y+dot(p.xz,p.xz)/(2*_GasEye.w); }
float GasFunnel(float height) { return _GasSettings.z*(1+.12*sin(height*.18)); }
float3 GasRotate(float3 p,float angle){float c=cos(angle),s=sin(angle);return float3(c*p.x-s*p.z,p.y,s*p.x+c*p.z);}
float GasDensity(float3 p)
{
    float height=GasHeight(p);
    float upper=1-smoothstep(_GasLayer.x-12,_GasLayer.x,height);
    float billowLayer=smoothstep(_GasLayer.y,_GasLayer.y+8,height);
    float3 advected=GasRotate(p-float3(_GasSettings.x,0,0),-_GasStorm.z*_GasStorm.x-p.y*_GasStorm.w);
    int3 cell=(int3)floor(advected/8+.5);
    float3 q=advected/8-cell;
    float scale=.87+.20*(GasHash(cell,(uint)_GasLayer.z)&65535u)/65535.0;
    float billow=saturate(-GasCloudSdf(q/scale)*35);
    float channel=smoothstep(GasFunnel(height)-.8,GasFunnel(height)+1.2,length(p.xz));
    // 雲塊の下端はガスの底ではない。深くなるほど霞を厚くし、下向きの視線を宇宙へ抜かない。
    float haze=.025+.035*saturate(-height/50)+.6*smoothstep(20,60,-height);
    return upper*_GasSettings.y*(billowLayer*billow*channel+haze);
}
float GasLightning(float3 p)
{
    float cycle=floor(_GasStorm.x/3.7),t=frac(_GasStorm.x/3.7)*3.7;
    float pulse=exp(-pow((t-.25)/.035,2))+ .5*exp(-pow((t-.38)/.05,2));
    float a=cycle*2.39996;float3 source=float3(cos(a)*7,-18+6*sin(a*1.7),sin(a)*7);
    return _GasStorm.y*pulse*exp(-length(p-source)*.16);
}
#endif
