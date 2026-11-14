using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>整数の格子範囲と、Cell中心からの格子差で評価する高さの三次係数。定数項は基準高さからの差。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuCubicPatch{
        public const int Stride=80;
        public int MinI,MinJ,MaxIExclusive,MaxJExclusive;
        public Vector4 C0,C1,C2,C3;
        public bool Contains(int i,int j)=>i>=MinI&&i<MaxIExclusive&&j>=MinJ&&j<MaxJExclusive;
        public float Evaluate(float x,float y){
            float a=((C0.w*y+C0.z)*y+C0.y)*y+C0.x;
            float b=((C1.w*y+C1.z)*y+C1.y)*y+C1.x;
            float c=((C2.w*y+C2.z)*y+C2.y)*y+C2.x;
            float d=((C3.w*y+C3.z)*y+C3.y)*y+C3.x;
            return ((d*x+c)*x+b)*x+a;
        }
    }

    /// <summary>固定64 quad配列へ依存せず、量子化したsource格子からGPU用のimmutableな係数をコピーする。</summary>
    public static class PlanetGpuCubicHeight{
        private static readonly double[,] Basis={{0,1,0,0},{-.5,0,.5,0},{1,-2.5,2,-.5},{-.5,1.5,-1.5,.5}};
        private readonly struct Segment{
            public readonly int Start,End,Index;
            public Segment(int start,int end,int index){Start=start;End=end;Index=index;}
        }
        private static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        private static double Power(double value,int exponent)=>exponent==0?1:exponent==1?value:exponent==2?value*value:value*value*value;
        private static int Choose(int n,int k)=>k==0||k==n?1:n==3?3:2;
        private static Vector4 Row(ReadOnlySpan<double> values,int a)=>new Vector4((float)values[a*4],(float)values[a*4+1],(float)values[a*4+2],(float)values[a*4+3]);
        private static int Index(double position,int quads)=>(int)Math.Clamp(Math.Floor(position),-1,quads);
        private static int Segments(int n,double center,double step,int quads,int begin,int end,Span<Segment> result){
            int start=begin,last=Index(center+(begin-n*.5)*step,quads),count=0;
            for(int i=begin+1;i<end;i++){
                int current=Index(center+(i-n*.5)*step,quads);
                if(current!=last){result[count++]=new Segment(start,i,last);start=i;last=current;}
            }
            result[count++]=new Segment(start,end,last);return count;
        }
        /// <summary>haloを含む[-1,N+1]の全格子点を覆う。未対応・無効・patch予算超過ではfalseを返し、部分snapshotを公開しない。</summary>
        public static bool TryBuild(ReadOnlySpan<short> heights,int sourceSide,float quantizationStep,int n,double centerU,double centerV,double sourceStepPerQuad,
            double referenceHeight,int maximumPatches,out PlanetGpuCubicPatch[] patches){
            return TryBuildRegion(heights,sourceSide,quantizationStep,n,centerU,centerV,sourceStepPerQuad,referenceHeight,maximumPatches,-1,-1,n+2,n+2,out patches);
        }
        /// <summary>指定した整数矩形だけを覆う。隣tileの異なるclampを、主tileごとの矩形として維持する。</summary>
        public static bool TryBuildRegion(ReadOnlySpan<short> heights,int sourceSide,float quantizationStep,int n,double centerU,double centerV,double sourceStepPerQuad,
            double referenceHeight,int maximumPatches,int minI,int minJ,int maxIExclusive,int maxJExclusive,out PlanetGpuCubicPatch[] patches){
            patches=null;
            if(sourceSide<4||sourceSide>4096||heights.Length!=sourceSide*sourceSide||!(quantizationStep>0)||!float.IsFinite(quantizationStep)||
                (n!=8&&n!=16&&n!=64)||!(sourceStepPerQuad>0)||!Finite(sourceStepPerQuad)||!Finite(centerU)||!Finite(centerV)||!Finite(referenceHeight)||maximumPatches<1||
                minI< -1||minJ< -1||maxIExclusive>n+2||maxJExclusive>n+2||minI>=maxIExclusive||minJ>=maxJExclusive){return false;}
            int quads=sourceSide-3;
            if(centerU+(minI-n*.5)*sourceStepPerQuad< -1||centerU+(maxIExclusive-1-n*.5)*sourceStepPerQuad>quads+1||
                centerV+(minJ-n*.5)*sourceStepPerQuad< -1||centerV+(maxJExclusive-1-n*.5)*sourceStepPerQuad>quads+1){return false;}
            Span<Segment> columns=stackalloc Segment[n+3],rows=stackalloc Segment[n+3];
            int columnsCount=Segments(n,centerU,sourceStepPerQuad,quads,minI,maxIExclusive,columns),rowsCount=Segments(n,centerV,sourceStepPerQuad,quads,minJ,maxJExclusive,rows);
            if(columnsCount*rowsCount>maximumPatches){return false;}
            var result=new PlanetGpuCubicPatch[columnsCount*rowsCount];Span<double> coefficients=stackalloc double[16],translated=stackalloc double[16];int output=0;
            for(int row=0;row<rowsCount;row++){for(int column=0;column<columnsCount;column++){
                Segment u=columns[column],v=rows[row];coefficients.Clear();translated.Clear();
                for(int y=0;y<4;y++){for(int x=0;x<4;x++){
                    int sourceX=Math.Clamp(u.Index-1+x,-1,quads+1)+1,sourceY=Math.Clamp(v.Index-1+y,-1,quads+1)+1;
                    double h=heights[sourceY*sourceSide+sourceX]*(double)quantizationStep;
                    for(int b=0;b<4;b++){for(int a=0;a<4;a++){coefficients[a*4+b]+=h*Basis[a,x]*Basis[b,y];}}
                }}
                double fu=centerU-u.Index,fv=centerV-v.Index;
                for(int j=0;j<4;j++){for(int i=0;i<4;i++){
                    double value=0;
                    for(int b=j;b<4;b++){for(int a=i;a<4;a++){
                        value+=coefficients[a*4+b]*Choose(a,i)*Power(fu,a-i)*Choose(b,j)*Power(fv,b-j);
                    }}
                    value*=Power(sourceStepPerQuad,i)*Power(sourceStepPerQuad,j);
                    if(i==0&&j==0){value-=referenceHeight;}
                    if(!Finite(value)||!float.IsFinite((float)value)){return false;}translated[i*4+j]=value;
                }}
                result[output++]=new PlanetGpuCubicPatch{MinI=u.Start,MinJ=v.Start,MaxIExclusive=u.End,MaxJExclusive=v.End,C0=Row(translated,0),C1=Row(translated,1),C2=Row(translated,2),C3=Row(translated,3)};
            }}
            patches=result;return true;
        }
    }
}
