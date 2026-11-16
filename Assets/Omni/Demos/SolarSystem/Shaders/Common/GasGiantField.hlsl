#ifndef OMNI_GAS_GIANT_FIELD
#define OMNI_GAS_GIANT_FIELD
float4 _GasEye,_GasSun,_GasCloudColor,_GasDeepColor,_GasSettings,_GasLayer,_GasStorm;
float4 _GasRight,_GasUp,_GasForward,_GasNorth,_GasShape,_GasWind,_GasVortex;
float4x4 _GasPreviousViewProjection;
float4 _GasPreviousEye,_GasHistory,_GasTemporal;
// 時刻はC#（SolarGasGiantRenderer.ResolveStormClock）がdoubleのまま小さい値にして渡す。
// _GasStorm.x: 渦と風の秒。C#が決めた基準（ResolveWeatherEpoch）からの秒で、雲の絵が続いている間は基準が動かない。
// 前フレームの位置は、この秒から _GasHistory.y（前フレームとの差。C#がdoubleで求める）を引いて求める。
// _GasLightningClock.x: 雷の周期の中の秒、.y: 雷の周期の番号（乱数の種）。
float4 _GasLightningClock;
float4 _GasLobes[8]; // 旧VG資産の比較Shaderだけで使用する。
Texture3D<float4> _GasBaseNoise,_GasDetailNoise,_GasCurlNoise;
SamplerState sampler_GasBaseNoise;
uint GasHash(int3 p,uint seed){uint h=(uint)p.x*1597334677u^(uint)p.y*3812015801u^(uint)p.z*2798796415u^seed;h^=h>>16;h*=2246822519u;return h^(h>>13);}
float GasCloudSdf(float3 p){float d=10;[unroll]for(int i=0;i<8;i++){float b=length(p-_GasLobes[i].xyz)-_GasLobes[i].w;float h=saturate(.5+.5*(b-d)/.08);d=lerp(b,d,h)-.08*h*(1-h);}return d;}
float3 GasRotate(float3 p,float angle){float c=cos(angle),s=sin(angle);return float3(c*p.x-s*p.z,p.y,s*p.x+c*p.z);}
float GasHeight(float3 p){
    float radius=_GasEye.w;
    return (dot(p,p)+2*radius*p.y)/max(length(p+float3(0,radius,0))+radius,1);
}
float GasFunnel(float height){return _GasVortex.y;}
float3 GasRotateAxis(float3 p,float3 axis,float angle){float s=sin(angle),c=cos(angle);return p*c+cross(axis,p)*s+axis*dot(axis,p)*(1-c);}
float GasLatitude(float3 p){return dot(normalize(p+float3(0,_GasEye.w,0)),_GasNorth.xyz);}
float3 GasPlanetRotate(float3 p,float angle){
    float3 center=p+float3(0,_GasEye.w,0),axis=_GasNorth.xyz;
    // GPUのsin近似の絶対誤差を惑星半径が増幅するため、小角度では相対精度の高い多項式を使う。
    float a2=angle*angle;
    float sine=abs(angle)<.01 ? angle*(1-a2/6+a2*a2/120) : sin(angle);
    float oneMinusCos=abs(angle)<.01 ? a2*(.5-a2/24+a2*a2/720) : 1-cos(angle);
    return p+cross(axis,center)*sine+(axis*dot(axis,center)-center)*oneMinusCos;
}
float3 GasWeather(float3 p,float seconds){
    float latitude=GasLatitude(p);
    float wind=_GasWind.x*(1+_GasWind.z*sin(latitude*_GasWind.y));
    p=GasPlanetRotate(p,-seconds*wind/max(_GasEye.w,1));
    float r=length(p.xz),envelope=exp(-r*r/max(_GasVortex.x*_GasVortex.x,1));
    float angle=seconds*_GasStorm.z*envelope+p.y*_GasStorm.w*envelope;
    p=GasRotate(p,-angle);
    // 副渦も固定位置。視点を移動しても渦の中心を作り直さない。
    float3 satellite=p-float3(19,0,-14);float secondary=exp(-dot(satellite.xz,satellite.xz)/100);
    p=GasRotate(satellite,seconds*_GasStorm.z*.35*secondary)+float3(19,0,-14);
    return p;
}
float3 GasWeatherInverse(float3 p,float seconds){
    // 各回転はその軸からの半径を保つため、逆順に厳密に戻せる。
    float3 satellite=p-float3(19,0,-14);
    float secondary=exp(-dot(satellite.xz,satellite.xz)/100);
    p=GasRotate(satellite,-seconds*_GasStorm.z*.35*secondary)+float3(19,0,-14);
    float r=length(p.xz),envelope=exp(-r*r/max(_GasVortex.x*_GasVortex.x,1));
    p=GasRotate(p,(seconds*_GasStorm.z+p.y*_GasStorm.w)*envelope);
    float latitude=GasLatitude(p),wind=_GasWind.x*(1+_GasWind.z*sin(latitude*_GasWind.y));
    return GasPlanetRotate(p,seconds*wind/max(_GasEye.w,1));
}
float3 GasPreviousPosition(float3 p,float seconds){
    return GasWeatherInverse(GasWeather(p,_GasStorm.x),_GasStorm.x-seconds);
}
float3 GasVelocity(float3 p){
    const float delta=.02;
    return (p-GasPreviousPosition(p,delta))/delta;
}
float4 GasField(float3 p,float detail){
    float height=GasHeight(p),latitude=GasLatitude(p);
    float upper=1-smoothstep(_GasLayer.x-12,_GasLayer.x,height);
    float3 weather=GasWeather(p,_GasStorm.x);
    float seed=(float)((uint)_GasLayer.z%251u);
    float3 offset=float3(seed*.173,seed*.371,seed*.619);
    float3 curl=_GasCurlNoise.SampleLevel(sampler_GasBaseNoise,weather/32+offset,1).rgb*2-1;
    float3 q=(weather+curl*_GasWind.w)/max(_GasShape.x,.1);
    float4 base=_GasBaseNoise.SampleLevel(sampler_GasBaseNoise,q/8+offset,max(0,(1-detail)*2));
    float band=.5+.5*sin(latitude*_GasWind.y*3.14159265+base.b*1.3);
    float layers=.7+.3*sin(height*.16+base.g*2);
    float radius=length(weather.xz),spiral=atan2(weather.z,weather.x+1e-5)*3+radius*.48-height*.045;
    float storm=exp(-radius*radius/max(_GasVortex.x*_GasVortex.x,1));
    float arms=.5+.5*sin(spiral+base.a*2);
    float shape=base.r*.68+base.g*.32+band*.12+storm*(arms-.45)*smoothstep(0,max(_GasVortex.y,.01),radius)*.27;
    float threshold=1-_GasShape.w+(1-layers)*.12;
    float erosion=.5;
    if(detail>.01)erosion=lerp(.5,_GasDetailNoise.SampleLevel(sampler_GasBaseNoise,weather/(max(_GasShape.y,.05)*8)+offset,1-detail).r,detail);
    float billow=smoothstep(threshold-.10,threshold+.14,shape-erosion*_GasShape.z*.35);
    float core=1-.35*storm*exp(-radius*radius/max(_GasVortex.y*_GasVortex.y,1));
    float cloudLayer=smoothstep(_GasLayer.y,_GasLayer.y+10,height);
    // 深部の連続ガスは雲の輪郭と別に持つ。ノイズで変調して一様な色面にしない。
    float background=.025+.64*smoothstep(20,60,-height);
    background*=.65+.7*base.b;
    float density=upper*_GasSettings.y*(billow*cloudLayer*core+background);
    return float4(density,billow,erosion,storm);
}
float GasDensity(float3 p){return GasField(p,1).x;}
float GasLightning(float3 p){
    float cycle=_GasLightningClock.y,t=_GasLightningClock.x;
    float pulse=exp(-pow((t-.25)/.045,2))+.45*exp(-pow((t-.40)/.07,2));
    uint hash=GasHash(int3((int)cycle,0,0),(uint)_GasLayer.z);
    float angle=(hash&65535u)*.000095875;
    float3 source=float3(cos(angle)*7,-10-((hash>>16)&31u),sin(angle)*7);
    float3 q=p-source;float intensity=0;
    [unroll]for(int branch=0;branch<3;branch++){
        float y=clamp(q.y,-2.8,2.8);
        float2 bend=float2(sin(y*3+branch*2.1),cos(y*2.7+branch))* .18;
        float2 arm=float2(cos(branch*2.4),sin(branch*2.4))*max(0,y)*(branch*.24);
        float distance=length(q-float3(bend.x+arm.x,y,bend.y+arm.y));
        intensity+=exp(-distance*distance/.12)+.12*exp(-distance*.7);
    }
    return _GasStorm.y*pulse*intensity;
}
#endif
