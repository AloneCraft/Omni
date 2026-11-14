// 惑星の地表(PlanetHeightTerrainSource の Cell)の色の共通部品です。SolarSystem・Moon・EarthToMoon が同じものを使います。
// - 色タイル: StreamedCellTileSource が Cell ごとに書く _PlanetTileSlice・_PlanetTileMap から、タイルの配列を読みます(配列は呼び出し側が渡す)。
// - 色のゆらぎ: 色画像の 1 画素より細かい帯域だけに、零平均の変動を掛けます(全球画像の大きな模様と平均反射率は保ちます)。
//   各 octave の格子原点は PlanetNoiseColorSource(CPU)が Cell ごとに 48bit で符号化して書きます(_VGColorNoiseInfo.x = 0 なら何もしません)。
// 帯域は画面微分で決めます(1px 以下の帯域は評価せず、次の半分の尺度が 1〜2px になる間だけ滑らかに足します)。
#ifndef VG_PLANET_SURFACE_COLOR_INCLUDED
#define VG_PLANET_SURFACE_COLOR_INCLUDED
#include "Assets/Omni/Experimental/VirtualGeometry/Shaders/PlanetNoiseShading.hlsl"

// 色タイル(StreamedCellTileSource)。x = slice(タイルが無ければ −1)。Map = (scaleU, scaleV, offsetU, offsetV): Cell の面の UV からタイルの UV。
float4 _PlanetTileSlice;
float4 _PlanetTileMap;
// 色のゆらぎ(PlanetNoiseColorSource)。x = octave 数、y = 色画像の 1 画素(m)、z = 強さ、w = 球の半径(m)。
float4 _VGColorNoiseInfo;
float4 _VGColorNoiseA[32],_VGColorNoiseB[32],_VGColorNoiseC[32],_VGColorNoiseD[32];

// 元データの 1 画素(sourceMeters)が画面の 1〜2 画素以上に広がる分だけ 0→1。元データが無ければ 0。
float VGSourceDetailWeight(float sourceMeters,float pixelMeters)
{
    return sourceMeters>0?smoothstep(1.0,2.0,sourceMeters/max(pixelMeters,1e-8)):0.0;
}

// 最大/最小特異値の画素 footprint。斜面の縮みと可視の拡大を分離し、異方性が高い場所の alias を防ぐ。
void VGPixelFootprint(float3 localMeters,out float minimumMeters,out float maximumMeters)
{
    float3 dx=ddx(localMeters),dy=ddy(localMeters);
    float a=dot(dx,dx),b=dot(dx,dy),c=dot(dy,dy);
    float discriminant=sqrt(max(0.0,(a-c)*(a-c)+4*b*b));
    maximumMeters=sqrt(max(1e-16,.5*(a+c+discriminant)));
    minimumMeters=sqrt(max(1e-16,(a*c-b*b)/max(1e-16,.5*(a+c+discriminant))));
}

// Cell の局所の位置(m)。Cell の原点(方向 × (距離 − 球の半径))+ 物体空間の位置。球の半径は _VGColorNoiseInfo.w。
float3 VGColorLocalMeters(float3 objectPosition,float4 cellUp)
{
    return objectPosition+cellUp.xyz*(cellUp.w-_VGColorNoiseInfo.w);
}

// Cell の色タイルを読みます。タイルがまだ無ければ false(呼び出し側が補う)。
// slice は float のまま渡します(D3D12 で (uint) の動的な値が別の slice に化けた。Moon デモで確認、2026-10-19)。
bool VGSampleCellTile(TEXTURE2D_ARRAY_PARAM(tiles,tilesSampler),float2 cellUv,out float3 albedo)
{
    albedo=0;
    if(_PlanetTileSlice.x<=-0.5)return false;
    float2 tileUv=cellUv*_PlanetTileMap.xy+_PlanetTileMap.zw;
    albedo=SAMPLE_TEXTURE2D_ARRAY(tiles,tilesSampler,tileUv,round(_PlanetTileSlice.x)).rgb;
    return true;
}

// 色画像より細かい帯域の、零平均の変動(−1〜1)。
float VGPlanetProceduralColor(float3 localMeters,float pixelMeters)
{
    float variation=0;
    [loop]for(int i=0;i<min((int)_VGColorNoiseInfo.x,32);i++)
    {
        float4 A=_VGColorNoiseA[i],B=_VGColorNoiseB[i],C=_VGColorNoiseC[i],D=_VGColorNoiseD[i];
        float weight=VGSourceDetailWeight(D.x*.5,pixelMeters);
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

// 色に色のゆらぎを掛けます。画素が色画像の 1 画素より細かくなった分だけ効きます。_VGColorNoiseInfo.x = 0 なら albedo のまま。
float3 VGApplyColorNoise(float3 albedo,float3 localMeters,float minimumPixelMeters,float maximumPixelMeters)
{
    if(_VGColorNoiseInfo.x<=0)return albedo;
    float colorWeight=VGSourceDetailWeight(_VGColorNoiseInfo.y,minimumPixelMeters);
    if(colorWeight<=0)return albedo;
    return albedo*(1.0+_VGColorNoiseInfo.z*colorWeight*VGPlanetProceduralColor(localMeters,maximumPixelMeters));
}
#endif
