using System;
using System.Collections.Generic;
using UnityEngine;

namespace ParallaxMeasure{
    /// <summary>目からの距離の帯ごとの測定値。</summary>
    [Serializable]
    public struct BandStats{
        public float near;
        public float far;
        public int count;
        /// <summary>面の上の1画素の大きさの中央値(cm。視線方向に伸びた辺)。</summary>
        public float footprintCm;
        /// <summary>視差で動いた座標の大きさ(cm)。</summary>
        public float shiftMeanCm;
        public float shiftP95Cm;
        public float shiftMaxCm;
        /// <summary>シェードした絵(0〜255)の、2枚の差の平均。差分を取らなかったときは 0。</summary>
        public float diffMean;
        /// <summary>差が 8 を超えた画素の割合。</summary>
        public float diffOver8;
        public int diffCount;
    }

    /// <summary>GPU の結果の読み取り配列(RGBA float の並び)から数値を求める。GPU を使わないので EditMode テストで直接検証できる。</summary>
    public static class ParallaxStats{
        public static readonly float[] DefaultEdges={0.2f,0.5f,1f,2f,4f,8f,16f,32f,64f};

        /// <summary>
        /// geom: Analytic パスの _PGOutput = 1 の出力(x, y = 視差で動いた座標 - 面の座標 xz、z = 目から面の交点までの距離、w = 1 で面)。
        /// a, b: 比べる2枚の絵(camera の描画。null なら差分は取らない)。ReadPixels の並び(y = 0 が下)。
        /// </summary>
        public static BandStats[] Summarize(float[] geom,ViewPose pose,Color32[] a,Color32[] b,float[] edges){
            int w=pose.width,h=pose.height;
            int bands=edges.Length-1;
            var shifts=new List<float>[bands];
            var foot=new List<float>[bands];
            var diffSum=new double[bands];
            var diffOver=new int[bands];
            var diffN=new int[bands];
            for(int i=0;i<bands;i++){shifts[i]=new List<float>();foot[i]=new List<float>();}
            bool diff=a!=null&&b!=null;
            for(int y=0;y<h;y++){
                for(int x=0;x<w;x++){
                    int i=(y*w+x)*4;
                    if(geom[i+3]<0.5f){continue;}
                    int band=BandOf(geom[i+2],edges);
                    if(band<0){continue;}
                    shifts[band].Add(Mathf.Sqrt(geom[i]*geom[i]+geom[i+1]*geom[i+1])*100f);
                    Vector3 d=pose.PixelDirection(x,y);
                    foot[band].Add(geom[i+2]*pose.PixelAngle/Mathf.Max(-d.y,0.05f)*100f);
                    if(diff&&Interior(geom,w,h,x,y)){
                        int k=y*w+x;
                        float delta=(Mathf.Abs(a[k].r-b[k].r)+Mathf.Abs(a[k].g-b[k].g)+Mathf.Abs(a[k].b-b[k].b))/3f;
                        diffSum[band]+=delta;
                        if(delta>8f){diffOver[band]++;}
                        diffN[band]++;
                    }
                }
            }
            var result=new BandStats[bands];
            for(int i=0;i<bands;i++){
                var s=shifts[i];
                var r=new BandStats{near=edges[i],far=edges[i+1],count=s.Count,diffCount=diffN[i]};
                if(s.Count>0){
                    s.Sort();
                    double sum=0;
                    foreach(float v in s){sum+=v;}
                    r.shiftMeanCm=(float)(sum/s.Count);
                    r.shiftP95Cm=s[Mathf.Min(s.Count-1,(int)(s.Count*0.95f))];
                    r.shiftMaxCm=s[s.Count-1];
                    foot[i].Sort();
                    r.footprintCm=foot[i][foot[i].Count/2];
                }
                if(diffN[i]>0){r.diffMean=(float)(diffSum[i]/diffN[i]);r.diffOver8=(float)diffOver[i]/diffN[i];}
                result[i]=r;
            }
            return result;
        }

        public static int BandOf(float distance,float[] edges){
            for(int i=0;i<edges.Length-1;i++){
                if(distance>=edges[i]&&distance<edges[i+1]){return i;}
            }
            return -1;
        }

        /// <summary>画素とその上下左右がすべて面なら true(面の縁・地平線の画素を差分から外す)。</summary>
        public static bool Interior(float[] geom,int w,int h,int x,int y){
            if(x<=0||y<=0||x>=w-1||y>=h-1){return false;}
            return geom[((y*w)+x-1)*4+3]>0.5f&&geom[((y*w)+x+1)*4+3]>0.5f&&geom[(((y-1)*w)+x)*4+3]>0.5f&&geom[(((y+1)*w)+x)*4+3]>0.5f;
        }

        /// <summary>GPU の視差の大きさと CPU の基準(<see cref="ParallaxMath"/>)の食い違い(mm)。stride 画素おきに調べる。</summary>
        public static (int count,float medianMm,float p99Mm,float maxMm) OracleError(float[] geom,ViewPose pose,float planeY,in ParallaxSettings settings,int stride){
            var errors=new List<float>();
            int w=pose.width,h=pose.height;
            for(int y=0;y<h;y+=stride){
                for(int x=0;x<w;x+=stride){
                    int i=(y*w+x)*4;
                    if(geom[i+3]<0.5f){continue;}
                    if(!pose.GroundHit(x,y,planeY,out Vector3 p,out _)){continue;}
                    Vector3 v=(pose.position-p).normalized;
                    Vector2 expected=ParallaxMath.Shift(new Vector2(p.x,p.z),v,settings);
                    float ex=geom[i]-expected.x,ez=geom[i+1]-expected.y;
                    errors.Add(Mathf.Sqrt(ex*ex+ez*ez)*1000f);
                }
            }
            if(errors.Count==0){return (0,0,0,0);}
            errors.Sort();
            return (errors.Count,errors[errors.Count/2],errors[Mathf.Min(errors.Count-1,(int)(errors.Count*0.99f))],errors[errors.Count-1]);
        }

        /// <summary>
        /// 目を動かしたとき、面の同じ点で視差のずれがどれだけ変わるか(cm)。視点 A の各画素の面の点 P を視点 B に映し、B の幾何出力を双線形で読んで、
        /// |S_A(P) - S_B(P)| を A の距離の帯ごとに集める。方式が Off なら 0 になる(面に貼った模様は目を動かしても面の上で動かない)。
        /// </summary>
        public static BandStats[] ViewpointMotion(float[] geomA,ViewPose poseA,float[] geomB,ViewPose poseB,float planeY,float[] edges){
            int w=poseA.width,h=poseA.height;
            int bands=edges.Length-1;
            var lists=new List<float>[bands];
            for(int i=0;i<bands;i++){lists[i]=new List<float>();}
            for(int y=0;y<h;y++){
                for(int x=0;x<w;x++){
                    int i=(y*w+x)*4;
                    if(geomA[i+3]<0.5f){continue;}
                    int band=BandOf(geomA[i+2],edges);
                    if(band<0){continue;}
                    if(!poseA.GroundHit(x,y,planeY,out Vector3 p,out _)){continue;}
                    if(!poseB.Project(p,out float px,out float py)){continue;}
                    if(!SampleShift(geomB,poseB.width,poseB.height,px,py,out Vector2 sb)){continue;}
                    Vector2 sa=new Vector2(geomA[i],geomA[i+1]);
                    lists[band].Add((sa-sb).magnitude*100f);
                }
            }
            var result=new BandStats[bands];
            for(int i=0;i<bands;i++){
                var s=lists[i];
                var r=new BandStats{near=edges[i],far=edges[i+1],count=s.Count};
                if(s.Count>0){
                    s.Sort();
                    double sum=0;
                    foreach(float v in s){sum+=v;}
                    r.shiftMeanCm=(float)(sum/s.Count);
                    r.shiftP95Cm=s[Mathf.Min(s.Count-1,(int)(s.Count*0.95f))];
                    r.shiftMaxCm=s[s.Count-1];
                }
                result[i]=r;
            }
            return result;
        }

        static bool SampleShift(float[] geom,int w,int h,float px,float py,out Vector2 shift){
            shift=default;
            int x0=Mathf.FloorToInt(px),y0=Mathf.FloorToInt(py);
            if(x0<0||y0<0||x0+1>=w||y0+1>=h){return false;}
            float fx=px-x0,fy=py-y0;
            Vector2 sum=Vector2.zero;
            for(int j=0;j<2;j++){
                for(int k=0;k<2;k++){
                    int i=((y0+j)*w+(x0+k))*4;
                    if(geom[i+3]<0.5f){return false;}
                    float wt=(k==0?1f-fx:fx)*(j==0?1f-fy:fy);
                    sum+=new Vector2(geom[i],geom[i+1])*wt;
                }
            }
            shift=sum;
            return true;
        }
    }
}
