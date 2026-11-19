using System;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>GPU生成用のfloat演算参照。中心のノイズ値を引かず、lattice境界で分けた値の差を積分する。</summary>
    public static class PlanetGpuNoiseDelta{
        public const float MaximumDisplacement=16;
        public const int MaximumSegments=52;
        private static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        private static float Fade(float t)=>t*t*t*(t*(t*6f-15f)+10f);
        private static float FadeDifference(float t,float d)=>d*(30f*t*t*(t-1f)*(t-1f)+d*(30f*t*(2f*t*t-3f*t+1f)+d*(60f*t*t-60f*t+10f+d*(30f*t-15f+6f*d))));
        private static float Next(float origin,float delta,int cell)=>delta>0?(cell+1-origin)/delta:delta<0?(cell-origin)/delta:2f;
        private static Vector3 Gradient(uint hash){
            uint k=hash%12,g=k>>2;float a=(k&1)!=0?-1:1,b=(k&2)!=0?-1:1;
            return new Vector3(g<2?a:0,g==0?b:g==2?a:0,g==0?0:b);
        }
        private static float Piece(long ix,long iy,long iz,uint seed,Vector3 t,Vector3 d,out float raw){
            float ux=Fade(t.x),uy=Fade(t.y),uz=Fade(t.z),dx=FadeDifference(t.x,d.x),dy=FadeDifference(t.y,d.y),dz=FadeDifference(t.z,d.z);
            raw=0;float change=0;
            for(int x=0;x<2;x++){for(int y=0;y<2;y++){for(int z=0;z<2;z++){
                Vector3 gradient=Gradient(PlanetGradientNoise.Hash(unchecked(ix+x),unchecked(iy+y),unchecked(iz+z),seed));
                float wx=x==0?1-ux:ux,wy=y==0?1-uy:uy,wz=z==0?1-uz:uz;
                float ax=x==0?-dx:dx,ay=y==0?-dy:dy,az=z==0?-dz:dz;
                float weight=(wx+ax)*(wy+ay)*(wz+az);
                float weightChange=ax*(wy+ay)*(wz+az)+wx*ay*(wz+az)+wx*wy*az;
                float dotted=gradient.x*(t.x-x)+gradient.y*(t.y-y)+gradient.z*(t.z-z);
                raw+=wx*wy*wz*dotted;
                change+=weight*(gradient.x*d.x+gradient.y*d.y+gradient.z*d.z)+weightChange*dotted;
            }}}
            return change;
        }
        internal static float ClampDifference(float raw,float change)=>raw>1?Math.Clamp(change+(raw-1),-2,0):raw< -1?Math.Clamp(change+(raw+1),0,2):Math.Clamp(change,-1-raw,1-raw);
        /// <summary>fractionは中心の箱内の端数。deltaはlattice単位で各軸±16以下。失敗時は差を公開しない。</summary>
        public static bool TryEvaluate(long ix,long iy,long iz,uint seed,Vector3 fraction,Vector3 delta,out float difference){
            difference=0;
            if(!Finite(fraction)||!Finite(delta)||fraction.x<0||fraction.x>=1||fraction.y<0||fraction.y>=1||fraction.z<0||fraction.z>=1||
                MathF.Abs(delta.x)>MaximumDisplacement||MathF.Abs(delta.y)>MaximumDisplacement||MathF.Abs(delta.z)>MaximumDisplacement){return false;}
            int cx=delta.x<0&&fraction.x==0?-1:0,cy=delta.y<0&&fraction.y==0?-1:0,cz=delta.z<0&&fraction.z==0?-1:0;
            float start=0,sum=0,rawOrigin=0;
            for(int segment=0;segment<MaximumSegments;segment++){
                float tx=Next(fraction.x,delta.x,cx),ty=Next(fraction.y,delta.y,cy),tz=Next(fraction.z,delta.z,cz);
                float end=MathF.Max(start,MathF.Min(1,MathF.Min(tx,MathF.Min(ty,tz))));
                var t=new Vector3(fraction.x+delta.x*start-cx,fraction.y+delta.y*start-cy,fraction.z+delta.z*start-cz);
                float scale=end-start;var d=new Vector3(delta.x*scale,delta.y*scale,delta.z*scale);
                sum+=Piece(unchecked(ix+cx),unchecked(iy+cy),unchecked(iz+cz),seed,t,d,out float raw);
                if(segment==0){rawOrigin=raw;}
                if(end>=1){float result=ClampDifference(rawOrigin,sum);if(!float.IsFinite(result)){return false;}difference=result;return true;}
                if(tx<=end){cx+=delta.x>0?1:-1;}if(ty<=end){cy+=delta.y>0?1:-1;}if(tz<=end){cz+=delta.z>0?1:-1;}
                start=end;
            }
            return false;
        }
    }
}
