using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.SolarSystem{
    /// <summary>
    /// 軌道線の画面投影（画素座標は左上原点、y は下向き）。ラベルと同じく、中心天体とカメラの差を Logical で求めてから
    /// 倍精度で楕円の点を足し、方向を透視投影します（自己中心の Radial は視線の方向を保つので描画された天体と一致します）。
    /// 点は離心近点角で取り、天体の現在位置の近くほど細かくします（一様な分割だけでは地球の軌道の弦が地球半径より大きく外れるため）。
    /// カメラの後ろは近接面で切り、手前の天体の円板に隠れる点では線を切ります。結果は折れ線の列で、区切りは NaN の点です。
    /// </summary>
    public static class SolarSystemOrbitProjection{
        /// <summary>一様に取る点の数（1 周）。</summary>
        public const int UniformSamples=360;
        /// <summary>現在位置の前後で、一様な刻みを半分ずつにしながら足す段数。</summary>
        public const int RefinementLevels=44;
        private const double NearDistance=1.0;
        private static readonly double[] s_Offsets=BuildOffsets();

        /// <summary>現在位置からの離心近点角のずれ（ラジアン、昇順、-π〜π）。</summary>
        public static IReadOnlyList<double> Offsets=>s_Offsets;

        private static double[] BuildOffsets(){
            var offsets=new List<double>();
            double step=2*Math.PI/UniformSamples;
            for(int j=-UniformSamples/2;j<=UniformSamples/2;j++){offsets.Add(j*step);}
            double fine=step;
            for(int k=0;k<RefinementLevels;k++){fine*=0.5;offsets.Add(fine);offsets.Add(-fine);}
            offsets.Sort();
            return offsets.ToArray();
        }

        public static void Project(L.Vector3 cameraPosition,Q cameraRotation,float verticalFovDegrees,float pixelWidth,float pixelHeight,
            SolarSystemCameraController.IBodyState bodies,L.Vector3 center,OrbitEllipse orbit,List<Vector2> result){
            if(result==null){throw new ArgumentNullException(nameof(result));}
            result.Clear();
            Q inverse=Q.Inverse(cameraRotation);
            double tanHalf=Math.Tan(verticalFovDegrees*Math.PI/360.0);
            double aspect=pixelWidth/Math.Max(1.0,pixelHeight);
            Double3 centerFromCamera=SolarSystemMath.Difference(center,cameraPosition);
            // 隠す判定に使う天体の方向・距離・見かけの半径。
            int count=SolarBodies.Count;
            Span<Double3> directions=stackalloc Double3[count];
            Span<double> distances=stackalloc double[count];
            Span<double> angular=stackalloc double[count];
            foreach(SolarBody body in SolarBodies.All){
                int i=(int)body;
                Double3 world=SolarSystemMath.Difference(bodies.Position(body),cameraPosition);
                distances[i]=world.Length;directions[i]=world.Normalized;
                angular[i]=Math.Asin(Math.Min(1,bodies.Radius(body)/Math.Max(distances[i],1)));
            }
            bool hasPrevious=false;Double3 previous=default;bool previousHidden=true;
            foreach(double offset in s_Offsets){
                Double3 world=centerFromCamera+orbit.Point(orbit.CurrentEccentricAnomaly+offset).SwapYZ;
                double length=world.Length;
                Double3 direction=world*(1/Math.Max(length,1e-9));
                bool hidden=false;
                for(int i=0;i<count&&!hidden;i++){
                    if(distances[i]>=length){continue;}
                    hidden=Math.Acos(Math.Clamp(Double3.Dot(direction,directions[i]),-1,1))<angular[i];
                }
                // 方向を float で回しても、各点の方向の誤差は 1e-7 rad 程度（画面で 1e-4 画素）です。
                Double3 view=SolarSystemMath.ToDouble3(inverse*SolarSystemMath.ToVector3(direction))*length;
                if(hasPrevious&&!hidden&&!previousHidden){
                    AddSegment(previous,view,tanHalf,aspect,pixelWidth,pixelHeight,result);
                }else{
                    Break(result);
                }
                previous=view;previousHidden=hidden;hasPrevious=true;
            }
            Break(result);
        }

        private static void AddSegment(Double3 a,Double3 b,double tanHalf,double aspect,float width,float height,List<Vector2> result){
            if(a.Z<NearDistance&&b.Z<NearDistance){Break(result);return;}
            if(a.Z<NearDistance){a=a+(b-a)*((NearDistance-a.Z)/(b.Z-a.Z));Break(result);}
            if(b.Z<NearDistance){b=a+(b-a)*((NearDistance-a.Z)/(b.Z-a.Z));}
            Vector2 pa=ToPixel(a,tanHalf,aspect,width,height),pb=ToPixel(b,tanHalf,aspect,width,height);
            // 画面を 1 画面分ずつ広げた矩形で切り、近接面の近くで巨大になる座標を描画へ渡しません。
            if(!Clip(ref pa,ref pb,-width,-height,2*width,2*height)){Break(result);return;}
            if(result.Count==0||float.IsNaN(result[result.Count-1].x)||(result[result.Count-1]-pa).sqrMagnitude>0.01f){
                Break(result);result.Add(pa);
            }
            result.Add(pb);
        }

        private static Vector2 ToPixel(Double3 view,double tanHalf,double aspect,float width,float height){
            double ndcX=view.X/view.Z/(tanHalf*aspect);
            double ndcY=view.Y/view.Z/tanHalf;
            return new Vector2((float)((ndcX*0.5+0.5)*width),(float)((0.5-ndcY*0.5)*height));
        }

        private static void Break(List<Vector2> result){
            if(result.Count>0&&!float.IsNaN(result[result.Count-1].x)){result.Add(new Vector2(float.NaN,float.NaN));}
        }

        /// <summary>Liang–Barsky の線分クリップ。</summary>
        internal static bool Clip(ref Vector2 a,ref Vector2 b,float minX,float minY,float maxX,float maxY){
            double t0=0,t1=1,dx=b.x-a.x,dy=b.y-a.y;
            if(!ClipEdge(-dx,a.x-minX,ref t0,ref t1)||!ClipEdge(dx,maxX-a.x,ref t0,ref t1)||
               !ClipEdge(-dy,a.y-minY,ref t0,ref t1)||!ClipEdge(dy,maxY-a.y,ref t0,ref t1)){return false;}
            Vector2 start=a;
            if(t1<1){b=new Vector2((float)(start.x+t1*dx),(float)(start.y+t1*dy));}
            if(t0>0){a=new Vector2((float)(start.x+t0*dx),(float)(start.y+t0*dy));}
            return true;
        }

        private static bool ClipEdge(double p,double q,ref double t0,ref double t1){
            if(p==0){return q>=0;}
            double r=q/p;
            if(p<0){if(r>t1){return false;}if(r>t0){t0=r;}}
            else{if(r<t0){return false;}if(r<t1){t1=r;}}
            return true;
        }
    }
}
