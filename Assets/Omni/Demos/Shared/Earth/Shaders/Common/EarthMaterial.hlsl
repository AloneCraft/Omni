// 地球の地表の材質の値(全ての pass で同じ並びにする。SRP Batcher の決まり)。
#ifndef EARTH_MATERIAL_INCLUDED
#define EARTH_MATERIAL_INCLUDED
CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    float4 _BaseColor;
    float  _NightIntensity;
    float  _OceanRoughness;
    float  _CloudOpacity;
    float  _Cutoff;
    float  _Metallic;
    float  _Smoothness;
CBUFFER_END
#endif
