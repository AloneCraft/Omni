using System;
using UnityEngine;

namespace ParallaxMeasure{
    /// <summary>視差の方式(<c>_PGMode</c>)。</summary>
    public enum ParallaxMode{
        /// <summary>面の座標をそのまま使う。</summary>
        Off=0,
        /// <summary>高さを1回だけ読んで座標をずらす(視差オフセット)。</summary>
        Single=1,
        /// <summary>層に分けて光線をたどる(Parallax Occlusion Mapping)。</summary>
        Pom=2,
    }

    /// <summary>視差の設定。シェーダーの <c>_PG*</c> と同じ。</summary>
    [Serializable]
    public struct ParallaxSettings{
        public ParallaxMode mode;
        /// <summary>高さ場全体の厚み(m)。</summary>
        public float heightScale;
        /// <summary>面(幾何の平面)が高さ場のどの高さ(0..1)にあるか。</summary>
        public float refLevel;
        /// <summary>目の仰角の sin の下限。これより低い視線では、ずれをこの値で打ち切る。</summary>
        public float minEyeUp;
        public int maxSteps;

        public static ParallaxSettings Default=>new ParallaxSettings{mode=ParallaxMode.Off,heightScale=0.026f,refLevel=0.5f,minEyeUp=0.02f,maxSteps=64};
        public ParallaxSettings With(ParallaxMode mode,float minEyeUp){var copy=this;copy.mode=mode;copy.minEyeUp=minEyeUp;return copy;}
    }

    /// <summary>
    /// <c>ParallaxGround.hlsl</c> の式の CPU 版。GPU の結果を検算する基準として使う(式を変えるときは両方を変える)。
    /// 単精度(float)で、シェーダーと同じ順序で計算する。
    /// </summary>
    public static class ParallaxMath{
        public const float MinSteps=8f;

        public static uint Hash(uint x,uint y){
            unchecked{
                uint h=x*374761393u+y*668265263u;
                h=(h^(h>>13))*1274126177u;
                return h^(h>>16);
            }
        }

        public static float Lattice(int x,int y){
            unchecked{return (Hash((uint)x,(uint)y)&0xFFFFFFu)/16777216f;}
        }

        public static float Noise(float px,float py){
            float ix=Mathf.Floor(px),iy=Mathf.Floor(py);
            float fx=px-ix,fy=py-iy;
            float ux=fx*fx*(3f-2f*fx),uy=fy*fy*(3f-2f*fy);
            int cx=(int)ix,cy=(int)iy;
            float a=Lattice(cx,cy),b=Lattice(cx+1,cy),c=Lattice(cx,cy+1),d=Lattice(cx+1,cy+1);
            return Mathf.LerpUnclamped(Mathf.LerpUnclamped(a,b,ux),Mathf.LerpUnclamped(c,d,ux),uy);
        }

        /// <summary>高さ場(0..1、平均およそ 0.5)。</summary>
        public static float Height01(Vector2 p){
            return (0.020f*Noise(p.x/3f,p.y/3f)+0.006f*Noise(p.x/0.6f+17.3f,p.y/0.6f+17.3f)+0.002f*Noise(p.x/0.12f+41.7f,p.y/0.12f+41.7f))/0.028f;
        }

        /// <summary>面の点 p から目への単位ベクトル v に対して、光線が高さ場に当たる座標。</summary>
        public static Vector2 SurfacePoint(Vector2 p,Vector3 v,in ParallaxSettings s){
            if(s.mode==ParallaxMode.Off){return p;}
            float vy=Mathf.Max(v.y,s.minEyeUp);
            Vector2 dir=new Vector2(v.x,v.z)/Mathf.Max(vy,1e-5f);
            if(s.mode==ParallaxMode.Single){
                return p+dir*((Height01(p)-s.refLevel)*s.heightScale);
            }
            float top=(1f-s.refLevel)*s.heightScale;
            float bottom=-s.refLevel*s.heightScale;
            int steps=Mathf.Max((int)Mathf.LerpUnclamped(s.maxSteps,MinSteps,Mathf.Clamp01(v.y)),1);
            float dy=(top-bottom)/steps;
            float prevY=top;
            float prevF=top-(Height01(p+dir*top)-s.refLevel)*s.heightScale;
            float hitY=bottom;
            bool found=false;
            for(int i=1;i<=steps;i++){
                float y=top-i*dy;
                float f=y-(Height01(p+dir*y)-s.refLevel)*s.heightScale;
                if(!found&&f<=0f){
                    float t=prevF/Mathf.Max(prevF-f,1e-9f);
                    hitY=Mathf.LerpUnclamped(prevY,y,t);
                    found=true;
                }
                prevY=y;prevF=f;
            }
            return p+dir*hitY;
        }

        /// <summary>視差で動いた座標 - 面の座標(m)。</summary>
        public static Vector2 Shift(Vector2 p,Vector3 v,in ParallaxSettings s)=>SurfacePoint(p,v,s)-p;
    }
}
