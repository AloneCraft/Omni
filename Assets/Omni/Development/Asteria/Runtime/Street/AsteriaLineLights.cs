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
        /// <summary>診断の表示（0 = 通常、1 = 拡散だけ、2 = 鏡面だけ、3 = 面の色を出さない、4〜8 = 位置の精度の検査。AsteriaLineLights.hlsl の AsteriaStreetDebugOutput）。Shader の _AsteriaLineLightsParams.y。</summary>
        public static int DebugMode{get;set;}
        /// <summary>精度の検査（DebugMode 5・6）で端点を調べる光源の番号（Shader の _AsteriaLineLightsParams.z）。</summary>
        public static int ProbeIndex{get;set;}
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
            Shader.SetGlobalVector(ParamsId,new Vector4(count,DebugMode,ProbeIndex,0));
        }

        /// <summary>光を止める（count = 0）。</summary>
        public static void Clear(){
            Uploaded=0;Dropped=0;
            Shader.SetGlobalVector(ParamsId,Vector4.zero);
        }
    }

    /// <summary>
    /// 線光源の CPU 側の式（AsteriaLineLights.hlsl の AsteriaLineLightDiffuse・AsteriaLineLightSpecular と同じ式を float で。EditMode のテストが、
    /// 細かい点の和の参照（<see cref="Diffuse(Vector3,Vector3,float,float,Vector3,Vector3,int)"/>）と比べ、GPU で評価した HLSL の値とも比べる）。
    /// 位置はすべて画素から見たカメラ相対（画素が原点）。
    /// </summary>
    public static class AsteriaLineLightMath{
        /// <summary>UE 風の距離の窓（range で 0）。</summary>
        public static float Window(float distance,float range){
            float x=Mathf.Clamp01(distance/Mathf.Max(range,1e-3f));
            float w=Mathf.Clamp01(1f-x*x*x*x);
            return w*w;
        }

        /// <summary>erf（Abramowitz &amp; Stegun 7.1.26、誤差 1.5e-7。奇関数）。HLSL の AsteriaLineLightErf と同じ。</summary>
        public static float Erf(float x){
            float ax=Mathf.Abs(x);
            float t=1f/(1f+0.3275911f*ax);
            float poly=t*(0.254829592f+t*(-0.284496736f+t*(1.421413741f+t*(-1.453152027f+t*1.061405429f))));
            float y=1f-poly*Mathf.Exp(-ax*ax);
            return x<0f?-y:y;
        }

        /// <summary>
        /// 画素（原点）での、法線 normal に対する放射照度（rgb）。Shader の式（線光源の放射照度の閉じた式。面の裏の部分は切り、範囲の窓は積分の重みで平均した距離で 1 回）。
        /// 点の和と違い、面が線に近くても点の間隔の明るい点（ビーズ）が出ず、線分を分けても和が変わらない。
        /// </summary>
        public static Vector3 DiffuseClosedForm(Vector3 a,Vector3 b,float radius,float range,Vector3 radiance,Vector3 normal){
            Vector3 ab=b-a;
            float segLength=ab.magnitude;
            if(segLength<1e-6f){return Vector3.zero;}
            Vector3 u=ab/segLength;
            float f0=Vector3.Dot(normal,a),fu=Vector3.Dot(normal,u);
            float x0=0f,x1=segLength;
            if(Mathf.Abs(fu)>1e-7f){
                float xz=-f0/fu;
                if(fu>0f){x0=Mathf.Max(x0,xz);}else{x1=Mathf.Min(x1,xz);}
            }
            else if(f0<=0f){return Vector3.zero;}
            if(x1<=x0){return Vector3.zero;}
            float along=Vector3.Dot(a,u);
            Vector3 perpendicular=a-u*along;
            float h2=Vector3.Dot(perpendicular,perpendicular)+radius*radius;
            float y0=x0+along,y1=x1+along;
            float s0=Mathf.Sqrt(y0*y0+h2),s1=Mathf.Sqrt(y1*y1+h2);
            float invS01=1f/(s0*s1);
            float dInv=(y0*y0-y1*y1)*invS01/(s0+s1);
            bool sameSide=y0*y1>0f;
            float dSin=(sameSide?h2*(y1*y1-y0*y0):(y1*s0-y0*s1))*invS01/(sameSide?(y1*s0+y0*s1):1f);
            float c0=f0-along*fu;
            float irradiance=Mathf.Max(2f*radius*(c0*dSin/h2-fu*dInv),0f);
            float logNum=y0>=0f?(y1+s1):(y1<=0f?(s0-y0):(y1+s1)*(s0-y0));
            float logDen=y0>=0f?(y0+s0):(y1<=0f?(s1-y1):h2);
            float dAsinh=Mathf.Log(logNum/logDen);
            float meanY2=h2*Mathf.Max(dAsinh-dSin,0f)/Mathf.Max(dSin,1e-12f);
            return radiance*(irradiance*Window(Mathf.Sqrt(h2+meanY2),range));
        }

        /// <summary>
        /// 細かい点の和の参照: 線分 a→b を samples 点に分けた点光源の和（Shader は使わない。閉じた式の確かめと、点の和のビーズの再現に使う）。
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
        /// 鏡面の割合（放射輝度に掛ける）。反射の光線（原点から向き reflect）と、線分を含む直線の最近点で、円筒＋粗さの円錐の中に入る割合
        /// （線に沿った方向は線分の範囲の中の分だけ = erf の差。連続する線分の和は 1）と、円錐が円筒より広いときのエネルギーの薄まり（AsteriaLineLights.hlsl と同じ式）。
        /// </summary>
        public static float SpecularCoverage(Vector3 a,Vector3 b,float radius,float range,Vector3 reflect,float roughness){
            float coneTan=Mathf.Max(roughness*roughness,0.002f);
            Vector3 ab=b-a;
            float segLength=ab.magnitude;
            if(segLength<1e-6f){return 0f;}
            Vector3 u=ab/segLength;
            float roU=Vector3.Dot(reflect,u);
            float sin2=Mathf.Max(1f-roU*roU,1e-6f);
            float x=(Vector3.Dot(a,reflect)*roU-Vector3.Dot(a,u))/sin2;
            Vector3 q=a+u*x;
            float along=Vector3.Dot(q,reflect);
            if(along<=0f){return 0f;}
            float miss2=(q-reflect*along).sqrMagnitude;
            float dist=Mathf.Max(q.magnitude,1e-3f);
            float spread=radius+dist*coneTan;
            if(miss2>9f*spread*spread){return 0f;}
            float k=Mathf.Sqrt(2f*sin2)/spread;
            float share=0.5f*(Erf(k*(segLength-x))+Erf(k*x));
            float coverage=Mathf.Exp(-2f*miss2/(spread*spread))*share;
            float energy=Mathf.Min(1f,radius/Mathf.Max(dist*coneTan,1e-4f));
            return coverage*energy*Window(dist,range);
        }
    }
}
