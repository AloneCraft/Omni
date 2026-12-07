using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// 描かれた画像から、ボールと面の境目の高さを測る（「描画で測れる量」）。
    /// カメラはボールの中心を向く三人称（<see cref="PlaneThirdPerson"/>）で、画像の中央にボールがある。ボールの中心の列の近くで、ボールの上のほうの画素から下へたどり、
    /// ボールの画素（白・黒の模様と赤い線）から面の画素（面の色相に合う、彩度のある色）に替わる行を探す。その行を通る視線と、ボールの球（中心と半径は倍精度で既知）の交点が、
    /// 描かれた面がボールを隠し始める点で、その高さが「描画上の面の高さ」。ボールと面の交線は水平な円（面の高さの円）なので、列ごとの交点の高さを平均して画素の量子化を抑える。
    /// 放射状（対数）の歪みは視線の向きを変えないので、画素から視線への対応は通常のピンホールと同じ。
    /// ボールが描かれていない（中央の画素がボールの色でない）、面の色が見分けられない、境目が見つからないときは測れない（<see cref="Result.Valid"/> が false で理由つき）。
    /// </summary>
    public static class PlanePixelMeter{
        /// <summary>視線 origin + t·direction（t &gt; 0）と、ボールの表面の手前の交点。</summary>
        public delegate bool RayHit(double3 origin,double3 direction,out double3 hit);

        /// <summary>理想の球。</summary>
        public static RayHit SphereHit(double3 center,double radius)=>(double3 origin,double3 direction,out double3 hit)=>TryIntersectSphere(origin,direction,center,radius,out hit);

        /// <summary>
        /// 描かれるメッシュそのもの（頂点に scale を掛けて center へ置いた三角形）。球のメッシュは分割の弦で球の内側に入る（CosmicSphere で最大約 0.5 mm）ので、
        /// 0.1 mm 単位の測定にはメッシュの三角形で交点を求める。
        /// </summary>
        public static RayHit MeshHit(Vector3[] vertices,int[] triangles,double3 center,double scale)=>(double3 origin,double3 direction,out double3 hit)=>TryIntersectMesh(vertices,triangles,center,scale,origin,direction,out hit);

        /// <summary>視線とメッシュの三角形の、いちばん手前の交点（Möller–Trumbore、倍精度。両面）。</summary>
        public static bool TryIntersectMesh(Vector3[] vertices,int[] triangles,double3 center,double scale,double3 origin,double3 direction,out double3 hit){
            hit=default;
            double best=double.PositiveInfinity;
            for(int i=0;i+2<triangles.Length;i+=3){
                double3 a=center+new double3(vertices[triangles[i]].x,vertices[triangles[i]].y,vertices[triangles[i]].z)*scale;
                double3 b=center+new double3(vertices[triangles[i+1]].x,vertices[triangles[i+1]].y,vertices[triangles[i+1]].z)*scale;
                double3 c=center+new double3(vertices[triangles[i+2]].x,vertices[triangles[i+2]].y,vertices[triangles[i+2]].z)*scale;
                double3 e1=b-a,e2=c-a;
                double3 p=math.cross(direction,e2);
                double determinant=math.dot(e1,p);
                if(Math.Abs(determinant)<1e-18){continue;}
                double inverse=1.0/determinant;
                double3 t0=origin-a;
                double u=math.dot(t0,p)*inverse;
                if(u<0||u>1){continue;}
                double3 q=math.cross(t0,e1);
                double v=math.dot(direction,q)*inverse;
                if(v<0||u+v>1){continue;}
                double t=math.dot(e2,q)*inverse;
                if(t>1e-9&&t<best){best=t;}
            }
            if(double.IsPositiveInfinity(best)){return false;}
            hit=origin+direction*best;
            return true;
        }

        /// <summary>面の色の「面らしさ」の重み: 彩度 × 色相が面の色に合う度合い。ボール（白・黒・赤）は 0 に近い。</summary>
        public static float Planeness(Color32 color,float planeHueDegrees){
            Color.RGBToHSV(color,out float hue,out float saturation,out float value);
            if(value<0.06f){return 0f;}
            float difference=Mathf.Abs(Mathf.DeltaAngle(hue*360f,planeHueDegrees));
            float match=Mathf.Clamp01((50f-difference)/25f);
            return saturation*match;
        }

        public struct Result{
            public bool Valid;
            public string Reason;
            /// <summary>描画上の面の高さ（m。ワールドの y。指示した面の高さは 0）。</summary>
            public double BoundaryHeightMeters;
            /// <summary>境目を測れた列の数。</summary>
            public int Columns;
            /// <summary>画像の中で、面の色（色相が合い、彩度がある）の画素の割合（0〜1）。面が描かれているかの証拠。測定できなくても入る。</summary>
            public double PlaneFraction;
            /// <summary>ボールの中心の深さでの 1 画素の大きさ（m）。</summary>
            public double MetersPerPixel;
            /// <summary>境目の高さの列ごとのばらつき（標準偏差、m）。</summary>
            public double SpreadMeters;
            /// <summary>境目を見つけた列の数（測定を拒否した場合も入る。5 列未満なら 0）。</summary>
            public int BoundaryColumns;
            /// <summary>列ごとの境目の高さの、外れ値に強いばらつき（σ = 四分位範囲 ÷ 1.349。m）。測定を拒否した場合も入る。5 列未満なら 0。</summary>
            public double ScatterMeters;
        }

        /// <param name="pixels">下の行から順に並ぶ画素（<c>Texture2D.GetPixels32</c>）。</param>
        public static Result Measure(Color32[] pixels,int width,int height,double fovYDegrees,double3 cameraPosition,double yawDegrees,double pitchDegrees,double3 ballCenter,double ballRadius,float planeHueDegrees,RayHit surface=null){
            surface=surface??SphereHit(ballCenter,ballRadius);
            var result=new Result();
            if(pixels==null||pixels.Length!=width*height||width<16||height<16){result.Reason="画像の大きさが不正です。";return result;}
            result.PlaneFraction=PlaneFraction(pixels,planeHueDegrees);
            double3 forward=DemoLogical.Forward(yawDegrees,pitchDegrees);
            double3 right=DemoLogical.Right(yawDegrees);
            double3 up=math.cross(forward,right);
            double tanHalf=math.tan(fovYDegrees*math.PI_DBL/360.0);
            double aspect=(double)width/height;
            double3 relative=ballCenter-cameraPosition;
            double depth=math.dot(relative,forward);
            if(!(depth>ballRadius)){result.Reason="ボールが視点の前にありません。";return result;}
            result.MetersPerPixel=2*depth*tanHalf/height;
            // ボールの中心の画素と、球の半径の画素（小さい角の近似でよい。探索の範囲を決めるだけ）。
            double centerX=(math.dot(relative,right)/(depth*tanHalf*aspect)*0.5+0.5)*width;
            double centerY=(math.dot(relative,up)/(depth*tanHalf)*0.5+0.5)*height;
            double radiusPixels=ballRadius/depth/tanHalf*0.5*height;
            if(radiusPixels<8){result.Reason="ボールが小さすぎます（半径 "+radiusPixels.ToString("0.0")+" 画素）。";return result;}
            int middleColumn=(int)Math.Floor(centerX);
            int columnRange=(int)Math.Max(4,Math.Min(40,radiusPixels*0.15));
            int startRow=(int)Math.Floor(centerY+radiusPixels*0.6);
            int stopRow=(int)Math.Floor(centerY-radiusPixels*1.2);
            if(startRow>=height||stopRow<0||middleColumn-columnRange<0||middleColumn+columnRange>=width){result.Reason="ボールが画面の端にあります。";return result;}
            // 面の色の基準: 中央の列で、ボールの下の面の画素。
            float reference=ReferencePlaneness(pixels,width,height,middleColumn,(int)Math.Floor(centerY-radiusPixels*1.05),planeHueDegrees);
            if(reference<0.15f){
                result.Reason=result.PlaneFraction<0.02
                    ?"面が描かれていません（面の色の画素が画像の "+(result.PlaneFraction*100).ToString("0.0")+" %）。"
                    :"面の色が見分けられません（面らしさ "+reference.ToString("0.00")+"）。";
                return result;
            }
            float threshold=reference*0.5f;
            var heights=new List<double>();
            for(int column=middleColumn-columnRange;column<=middleColumn+columnRange;column++){
                if(Planeness(pixels[startRow*width+column],planeHueDegrees)>=threshold){continue;}
                int boundary=-1;
                for(int row=startRow-1;row>=Math.Max(stopRow,1);row--){
                    if(Planeness(pixels[row*width+column],planeHueDegrees)>=threshold&&Planeness(pixels[(row-1)*width+column],planeHueDegrees)>=threshold){boundary=row;break;}
                }
                if(boundary<0){continue;}
                // 境目は、最後のボールの画素（boundary + 1）と最初の面の画素（boundary）の間。
                double edgeRow=boundary+1.0;
                double ndcX=((column+0.5)/width)*2-1;
                double ndcY=(edgeRow/height)*2-1;
                double3 direction=math.normalize(forward+right*(ndcX*tanHalf*aspect)+up*(ndcY*tanHalf));
                if(surface(cameraPosition,direction,out double3 hit)){heights.Add(hit.y);}
            }
            if(heights.Count<5){result.Reason="ボールと面の境目を測れた列が少なすぎます（"+heights.Count+" 列）。";return result;}
            double median=Median(heights);
            // 列ごとの境目の高さのばらつき（外れ値に強い σ = 四分位範囲 ÷ 1.349）。測定を拒否したときも残す: 面の深度が揺れるほど大きい。
            {
                var sorted=new List<double>(heights);
                sorted.Sort();
                double low=sorted[sorted.Count/4],high=sorted[sorted.Count*3/4];
                result.ScatterMeters=(high-low)/1.349;
                result.BoundaryColumns=heights.Count;
            }
            double sum=0;int used=0;
            double tolerance=Math.Max(2*result.MetersPerPixel,1e-4);
            foreach(double value in heights){if(Math.Abs(value-median)<=tolerance){sum+=value;used++;}}
            // 交線が見えていれば、中央の列の境目の高さは面の高さで一定（量子化の誤差だけ）。見えていなければ、境目はボールの輪郭で、
            // 視線がほぼ接するので高さが列ごとに数 mm ばらつく。揃った列が少ない（6 割未満）なら、輪郭を測っているので拒否する。
            double silhouetteLow=ballCenter.y-ballRadius*Math.Cos((pitchDegrees+Math.Asin(ballRadius/math.length(relative))*180.0/Math.PI)*Math.PI/180.0);
            if(used<5||used<0.6*heights.Count){
                result.Reason="ボールと面の交線がボールの裏側に隠れているか、列ごとの境目の高さが揃いません（揃った列 "+used+" / "+heights.Count+"、輪郭の下端 "+((silhouetteLow-ballCenter.y+ballRadius)*1000).ToString("0.0")+" mm）。";
                return result;
            }
            double mean=sum/used;
            if(mean<silhouetteLow){
                result.Reason="境目の高さが輪郭の下端より低く、ボールの面に当たっていません。";
                return result;
            }
            double variance=0;
            foreach(double value in heights){if(Math.Abs(value-median)<=tolerance){variance+=(value-mean)*(value-mean);}}
            result.Valid=true;result.BoundaryHeightMeters=mean;result.Columns=used;result.SpreadMeters=Math.Sqrt(variance/used);
            return result;
        }

        /// <summary>画像の画素のうち、面の色（面らしさ 0.3 以上）の割合。4 画素おきに数える。</summary>
        public static double PlaneFraction(Color32[] pixels,float planeHueDegrees){
            int count=0,total=0;
            for(int i=0;i<pixels.Length;i+=4){
                total++;
                if(Planeness(pixels[i],planeHueDegrees)>=0.3f){count++;}
            }
            return total>0?(double)count/total:0;
        }

        private static float ReferencePlaneness(Color32[] pixels,int width,int height,int column,int fromRow,float planeHue){
            var values=new List<float>();
            for(int row=Math.Min(fromRow,height-1);row>=Math.Max(0,fromRow-24);row--){
                values.Add(Planeness(pixels[row*width+column],planeHue));
            }
            if(values.Count==0){return 0f;}
            values.Sort();
            // 格子の線（面の色と違う）が横切る行があっても、面の画素が多数なので、上位 4 分の 1 の値を基準にする。
            return values[values.Count*3/4];
        }

        private static double Median(List<double> values){
            var copy=new List<double>(values);
            copy.Sort();
            return copy[copy.Count/2];
        }

        /// <summary>視線 origin + t·direction（t &gt; 0）と球の、手前の交点。</summary>
        public static bool TryIntersectSphere(double3 origin,double3 direction,double3 center,double radius,out double3 hit){
            hit=default;
            double3 oc=origin-center;
            double b=math.dot(oc,direction);
            double c=math.dot(oc,oc)-radius*radius;
            double discriminant=b*b-c;
            if(discriminant<0){return false;}
            double t=-b-Math.Sqrt(discriminant);
            if(t<=0){return false;}
            hit=origin+direction*t;
            return true;
        }
    }
}
