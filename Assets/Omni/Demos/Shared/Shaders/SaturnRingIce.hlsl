// CosmicScaleの環氷の解析球と表面評価の正本。両デモから同じ関数を呼ぶ。
// 実座標・カメラ・深度・光源の取得は呼出し側が持ち、この部品はglobal状態を持たない。
#ifndef OMNI_SATURN_RING_ICE_INCLUDED
#define OMNI_SATURN_RING_ICE_INCLUDED
#include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicNoise.hlsl"
// Visible coverage handoff is tested independently from the full optical column.
float OmniSaturnFarCoverage(float opticalDepth,float absViewCosine,float resolved){
    float columnAlpha=1-exp(-max(0,opticalDepth)/max(absViewCosine,.015));
    // Coverage is a representation weight, not a change of material density.
    // Applying it inside the exponential makes a small residual nearly opaque at grazing angles.
    return (1-saturate(resolved))*columnAlpha;
}
// SolarSystemのVG、2D球、遠景の積分が共有する物理方向の散乱。時間で材質を変えない。
float3 OmniSaturnRingSurface(float3 normal,float3 lightDir,float3 viewDir)
{
    float diffuse=.85*saturate(dot(normal,lightDir))+.04;
    float specular=.15*pow(saturate(dot(reflect(-lightDir,normal),viewDir)),32);
    float transmission=.10*pow(saturate(dot(-viewDir,lightDir)),6);
    return float3(.88,.84,.75)*(diffuse+transmission)+specular;
}
// 画素内の球を、視線に垂直な投影円板の面積で積分する。平面法線のcos照明ではない。
float3 OmniSaturnRingSphereMean(float3 lightDir,float3 viewDir)
{
    float3 axis=abs(viewDir.y)<.95?float3(0,1,0):float3(1,0,0);
    float3 right=normalize(cross(axis,viewDir)),up=cross(viewDir,right),sum=0;
    [unroll] for(int i=0;i<32;i++)
    {
        float r=sqrt((i+.5)/32.0),phi=i*2.39996323;
        float3 n=right*(r*cos(phi))+up*(r*sin(phi))+viewDir*sqrt(1-r*r);
        sum+=OmniSaturnRingSurface(n,lightDir,viewDir);
    }
    return sum/32;
}
float2 OmniSaturnIceRaySphere(float3 origin,float3 direction,float radius)
{
    return CosmicRaySphere(origin,direction,radius);
}
float3 OmniSaturnIceNormal(float3 local,float3 h)
{
    float3 normal=normalize(local);
    return normalize(normal + 0.22 * float3(CosmicNoise(local * 1.7 + h * 17.0), CosmicNoise(local * 1.7 + h * 29.0 + 3.1), CosmicNoise(local * 1.7 + h * 41.0 + 7.3)));
}
// local: 球半径で正規化した交点。direction/lightDir: 同じ物理直交基底の単位方向。
// SolarはkeyIntensityに物理太陽強度、sunlitに実遮蔽、planetShineWeight=0を渡す。
float3 OmniSaturnIceShade(float3 local,float3 h,float3 h2,float3 lightDir,float3 direction,
    float height,float slab,float sunlit,float keyIntensity,float brightness,float seconds,float planetShineWeight)
{
    float3 normal = OmniSaturnIceNormal(local,h);
    // 氷の塊の凸凹（3 次元ノイズ）と、小さな平らな面（ファセット）。
    // 小さな平らな面（ファセット）: 粒の表面の向きを 3 次元のノイズの勾配で細かく傾けます（格子で区切ると四角い模様になった）。
    float3 fq = local * 9.0 + h * 13.0;
    float3 facet = normalize(normal + 0.6 * float3(CosmicNoise(fq) - CosmicNoise(fq + float3(0.7, 0, 0)), CosmicNoise(fq) - CosmicNoise(fq + float3(0, 0.7, 0)), CosmicNoise(fq) - CosmicNoise(fq + float3(0, 0, 0.7))) * 4.0);
    float3 ice = lerp(float3(0.94, 0.93, 0.91), float3(0.86, 0.80, 0.70), h.z * 0.6);
    float nl = dot(normal, lightDir);
    float diffuse = saturate(nl) * 0.85 + saturate(-nl) * 0.06;
    float3 view = -direction;
    float smoothSpecular = pow(saturate(dot(reflect(-lightDir, normal), view)), 40.0) * 0.5;
    float twinkle = 0.55 + 0.45 * sin(seconds * (2.0 + 3.0 * h2.x) + h2.y * 40.0);
    float glint = pow(saturate(dot(reflect(-lightDir, facet), view)), 90.0) * 5.0 * twinkle;
    // 衝の効果（光源と同じ側から見ると、氷の粒の影が隠れて明るく輝く）。
    float opposition = pow(saturate(dot(view, lightDir)), 10.0) * 0.5;
    float backlit = pow(saturate(dot(direction, lightDir)), 6.0) * 0.35;
    // 層の下の方の粒ほど、上の粒の影で暗い（光が上から来るとき）。
    float depthShade = lerp(0.55, 1.0, saturate((height + slab) / (2.0 * slab)));
    float3 saturnshine = float3(0.06, 0.05, 0.035) * saturate(0.5 + 0.5 * normal.y);
    float3 color = (ice * (diffuse * depthShade + backlit + opposition) + (smoothSpecular + glint) * float3(1.0, 0.98, 0.94)) * sunlit * keyIntensity * brightness
        + ice * saturnshine * planetShineWeight;
    return color;
}
#endif
