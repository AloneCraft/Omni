#include "Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl"

struct Plate
{
    float4 projection; // A, B, near, far
    float4 anchor; // distance mantissa, fractional index, density, correction
    float4 scale; // exponent, log2(M), unrounded index as float, low mantissa
    uint code;
    float reserved;
    float phase;
    float tableOffset;
};
StructuredBuffer<Plate> _Rows;
float _CameraPhase;
struct Entry { int whole; float fraction; float coefficient; float density; };
StructuredBuffer<Entry> _DistributionTable;

float CommonH2(Plate p, float u, bool d24)
{
    precise float hi = p.anchor.x;
    precise float lo = p.scale.w + hi*u + p.scale.w*u;
    precise float m = hi+lo;
    precise float tail = (hi-m)+lo;
    int e = (int)p.scale.x;
    if (m >= 2) { m *= .5; tail *= .5; ++e; }
    int b = clamp((int)((m-1)*256),0,255);
    int offset = (int)p.tableOffset;
    Entry power = _DistributionTable[offset+e+11];
    Entry baseLog = _DistributionTable[offset+107+b];
    int i = OmniH2Index(m,tail,b,power.whole+baseLog.whole,
        power.fraction+baseLog.fraction,power.density);
    return OmniH2Store(i,d24);
}

// Reversed ordering of normalized positive input floats. Input must be clipped
// to the logical range before encoding. scale.x carries the external exponent.
uint DirectBits(Plate p,float u)
{
    precise float m=p.anchor.x+(p.scale.w+p.anchor.x*u+p.scale.w*u);
    uint units=asuint(m)+(uint)((int)p.scale.x*8388608);
    uint nearBits=asuint(p.tableOffset==0 ? .0005f : .3f);
    return 0x3f800000u-(units-nearBits);
}

// Shift the origin to the local bin before multiplying the residual.
uint SecantCode(Plate p,float u,int bins)
{
    precise float hi=p.anchor.x;
    precise float lo=p.scale.w+hi*u+p.scale.w*u;
    int e=(int)p.scale.x;
    if(hi+lo>=2){hi*=.5;lo*=.5;++e;}
    int b=clamp((int)((hi+lo-1)*bins),0,bins-1);
    int off=(int)p.tableOffset;
    Entry power=_DistributionTable[off+e+11];
    Entry start=_DistributionTable[off+107+b];
    precise float dx=(hi-(1+(float)b/bins))+lo;
    precise float local=power.fraction+start.fraction+start.coefficient*dx;
    int whole=(int)floor(local);
    return 0x3f800000u-(uint)(power.whole+start.whole+whole+(int)(local-whole>=.5));
}

uint TableCode(Plate p, float u, bool single, out float3 parameters)
{
    precise float hi = p.anchor.x;
    precise float lo = p.scale.w + hi*u + p.scale.w*u;
    precise float m = hi+lo;
    precise float tail = single ? 0 : (hi-m)+lo;
    int e = (int)p.scale.x;
    // Rounding onto 2 is valid: the signed tail still belongs to this bin.
    if (m >= 2) { m *= .5; tail *= .5; ++e; }
    int b = clamp((int)((m-1)*256),0,255);
    int offset = (int)p.tableOffset;
    Entry power = _DistributionTable[offset+e+11];
    Entry baseLog = _DistributionTable[offset+107+b];
    precise float origin = 1+b*(1.0/256);
    precise float t = ((m-origin)+tail)/origin;
    precise float ln = t*(1+t*(-.5+t*(1.0/3-t*.25)));
    precise float correction = power.coefficient * ((m-1)+tail) / m;
    // Split the large near correction before combining fractional parts.
    int whole = (int)floor(correction);
    precise float rest = power.fraction + baseLog.fraction + (correction-whole) + power.density*ln;
    int index = power.whole + baseLog.whole + whole + (int)floor(rest+.5);
    parameters = float3(rest-floor(rest+.5), power.density, power.coefficient / (power.density*m));
    return 0x3f800000u - (uint)index;
}
