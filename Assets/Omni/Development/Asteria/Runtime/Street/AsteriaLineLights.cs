using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 線光源 1 つ（円筒の発光）。位置は惑星の中心からの天体座標（倍精度、m）。見える発光のメッシュと同じ値から作る
    /// （Docs/Plans/AsteriaNightStreet.md「光」、Shaders/Common/AsteriaLineLights.hlsl）。
    /// </summary>
    public readonly struct AsteriaLineLight{
        public readonly double AX,AY,AZ,BX,BY,BZ;
        /// <summary>円筒の半径（m）。</summary>
        public readonly float Radius;
        /// <summary>光が届く距離（m）。これより遠くは 0。</summary>
        public readonly float Range;
        /// <summary>表面の放射輝度（HDR。見える発光と同じ値）。</summary>
        public readonly Vector3 Radiance;

        public AsteriaLineLight(double ax,double ay,double az,double bx,double by,double bz,float radius,float range,Vector3 radiance){
            if(!(radius>0f)||!(range>0f)){throw new ArgumentOutOfRangeException(nameof(radius),"半径と届く距離は正です。");}
            this.AX=ax;this.AY=ay;this.AZ=az;this.BX=bx;this.BY=by;this.BZ=bz;
            this.Radius=radius;this.Range=range;this.Radiance=radiance;
        }

        public double Length=>Math.Sqrt((this.BX-this.AX)*(this.BX-this.AX)+(this.BY-this.AY)*(this.BY-this.AY)+(this.BZ-this.AZ)*(this.BZ-this.AZ));
    }

    /// <summary>
    /// 線光源を、カメラ相対の float の配列として Shader のグローバルへ渡す。位置の差は倍精度で求めてから float へ（Logical が正本。変換は描画の境界だけ）。
    /// 上限 <see cref="MaxLights"/> を超える光源は捨て、<see cref="Dropped"/> に数える（黙って減らさず記録する）。
    /// </summary>
    public static class AsteriaLineLights{
        /// <summary>Shader の配列の長さ（AsteriaLineLights.hlsl の ASTERIA_MAX_LINE_LIGHTS と同じ）。</summary>
        public const int MaxLights=64;
        private static readonly int AId=Shader.PropertyToID("_AsteriaLineLightsA");
        private static readonly int BId=Shader.PropertyToID("_AsteriaLineLightsB");
        private static readonly int CId=Shader.PropertyToID("_AsteriaLineLightsC");
        private static readonly int ParamsId=Shader.PropertyToID("_AsteriaLineLightsParams");
        private static readonly Vector4[] ArrayA=new Vector4[MaxLights],ArrayB=new Vector4[MaxLights],ArrayC=new Vector4[MaxLights];

        /// <summary>最後に Shader へ渡した光源の数。</summary>
        public static int Uploaded{get;private set;}
        /// <summary>上限を超えて捨てた光源の数（最後の Upload）。</summary>
        public static int Dropped{get;private set;}
        /// <summary>診断の表示（0 = 通常、1 = 拡散だけ、2 = 鏡面だけ、3 = 面の色を出さない）。Shader の _AsteriaLineLightsParams.y。</summary>
        public static int DebugMode{get;set;}
        /// <summary>渡す光源の数の上限（計測用に下げられる。0〜<see cref="MaxLights"/>）。</summary>
        public static int Limit{get=>limit;set=>limit=Math.Clamp(value,0,MaxLights);}
        private static int limit=MaxLights;

        /// <summary>
        /// 光源を、カメラ（惑星の中心からの天体座標 cameraX/Y/Z、倍精度）からの相対にして渡す。
        /// 光源が無い・カメラの位置が取れないときは count = 0（光を足さない）。
        /// </summary>
        public static void Upload(IReadOnlyList<AsteriaLineLight> lights,bool haveCamera,double cameraX,double cameraY,double cameraZ){
            int count=0;
            Dropped=0;
            if(haveCamera&&lights!=null){
                for(int i=0;i<lights.Count;i++){
                    if(count>=limit){Dropped=lights.Count-limit;break;}
                    AsteriaLineLight l=lights[i];
                    ArrayA[count]=new Vector4((float)(l.AX-cameraX),(float)(l.AY-cameraY),(float)(l.AZ-cameraZ),l.Range);
                    ArrayB[count]=new Vector4((float)(l.BX-cameraX),(float)(l.BY-cameraY),(float)(l.BZ-cameraZ),l.Radius);
                    ArrayC[count]=new Vector4(l.Radiance.x,l.Radiance.y,l.Radiance.z,0f);
                    count++;
                }
            }
            Uploaded=count;
            Shader.SetGlobalVectorArray(AId,ArrayA);
            Shader.SetGlobalVectorArray(BId,ArrayB);
            Shader.SetGlobalVectorArray(CId,ArrayC);
            Shader.SetGlobalVector(ParamsId,new Vector4(count,DebugMode,0,0));
        }

        /// <summary>光を止める（count = 0）。</summary>
        public static void Clear(){
            Uploaded=0;Dropped=0;
            Shader.SetGlobalVector(ParamsId,Vector4.zero);
        }
    }

    /// <summary>
    /// 線光源の拡散の放射照度の CPU 側の基準（AsteriaLineLights.hlsl と同じ式。EditMode のテストが、点の数を増やした参照との差を確かめる）。
    /// 位置はすべて画素から見たカメラ相対（画素が原点）。
    /// </summary>
    public static class AsteriaLineLightMath{
        /// <summary>UE 風の距離の窓（range で 0）。</summary>
        public static float Window(float distance,float range){
            float x=Mathf.Clamp01(distance/Mathf.Max(range,1e-3f));
            float w=Mathf.Clamp01(1f-x*x*x*x);
            return w*w;
        }

        /// <summary>
        /// 画素（原点）での、法線 normal に対する放射照度（rgb）。線分 a→b を samples 点に分けた点光源の和（Shader は 3 点）。
        /// 放射強度 I = Le × 2r × L / samples、E = I × cos / (d² + r²) × 窓。
        /// </summary>
        public static Vector3 Diffuse(Vector3 a,Vector3 b,float radius,float range,Vector3 radiance,Vector3 normal,int samples){
            if(samples<1){throw new ArgumentOutOfRangeException(nameof(samples));}
            Vector3 ab=b-a;
            float segment=ab.magnitude;
            float intensity=2f*radius*segment/samples;
            Vector3 sum=Vector3.zero;
            for(int s=0;s<samples;s++){
                float t=(s+0.5f)/samples;
                Vector3 d=a+ab*t;
                float dist2=d.sqrMagnitude+radius*radius;
                float dist=Mathf.Sqrt(dist2);
                Vector3 l=d/dist;
                float cos=Mathf.Clamp01(Vector3.Dot(normal,l));
                sum+=radiance*(intensity*cos*Window(dist,range)/dist2);
            }
            return sum;
        }

        /// <summary>
        /// 鏡面の割合（放射輝度に掛ける）。反射の光線（原点から向き reflect）と線分の最近点で、円筒＋粗さの円錐の中に入る割合と、
        /// 円錐が円筒より広いときのエネルギーの薄まり（AsteriaLineLights.hlsl と同じ式）。
        /// </summary>
        public static float SpecularCoverage(Vector3 a,Vector3 b,float radius,float range,Vector3 reflect,float roughness){
            float alpha=Mathf.Max(roughness*roughness,0.002f);
            Vector3 ab=b-a;
            float length2=Vector3.Dot(ab,ab);
            float roD=Vector3.Dot(reflect,ab);
            float denom=Mathf.Max(length2-roD*roD,1e-6f);
            float tSeg=Mathf.Clamp01((Vector3.Dot(a,reflect)*roD-Vector3.Dot(a,ab))/denom);
            Vector3 p=a+ab*tSeg;
            float along=Vector3.Dot(p,reflect);
            if(along<=0f){return 0f;}
            float miss=(p-reflect*along).magnitude;
            float dist=Mathf.Max(p.magnitude,1e-3f);
            float spread=radius+dist*alpha;
            float coverage=Mathf.Exp(-2f*miss*miss/(spread*spread));
            float energy=Mathf.Min(1f,radius/Mathf.Max(dist*alpha,1e-4f));
            return coverage*energy*Window(dist,range);
        }
    }
}
