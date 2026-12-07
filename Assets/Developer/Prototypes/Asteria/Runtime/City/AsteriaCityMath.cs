using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>都市の平面座標の点（m。スパイアの東・北を軸にした心射図法）。</summary>
    public readonly struct CityPoint:IEquatable<CityPoint>{
        public readonly double X,Y;
        public CityPoint(double x,double y){this.X=x;this.Y=y;}
        public bool Equals(CityPoint other)=>this.X==other.X&&this.Y==other.Y;
        public override bool Equals(object obj)=>obj is CityPoint p&&this.Equals(p);
        public override int GetHashCode()=>HashCode.Combine(this.X,this.Y);
    }

    /// <summary>
    /// 都市の生成の数値の部品（基準実装 仕様/Asteria/city/common.py と同じ式）。
    /// 参照値と末尾の桁まで一致させるため、Python の演算の意味（浮動小数の // と %、round の偶数丸め、math.hypot を使わない長さ）をそのまま写します。
    /// </summary>
    public static class AsteriaCityMath{
        public const double DegToRad=Math.PI/180.0;
        public const double RadToDeg=180.0/Math.PI;

        /// <summary>長さ √(dx² + dy²)（common.hyp）。</summary>
        public static double Hyp(double dx,double dy)=>Math.Sqrt(dx*dx+dy*dy);

        /// <summary>Python の浮動小数の a % b（結果は b と同じ符号）。</summary>
        public static double PyMod(double a,double b){
            double m=a%b;
            if(m!=0&&((b<0)!=(m<0))){m+=b;}
            return m;
        }

        /// <summary>Python の浮動小数の a // b（CPython の _float_div_mod と同じ手順）。</summary>
        public static double PyFloorDiv(double a,double b){
            double mod=a%b;
            double div=(a-mod)/b;
            if(mod!=0){
                if((b<0)!=(mod<0)){div-=1.0;}
            }
            if(div!=0){
                double floor=Math.Floor(div);
                if(div-floor>0.5){floor+=1.0;}
                return floor;
            }
            return 0.0;
        }

        /// <summary>Python の int(a // b)。</summary>
        public static int FloorDivInt(double a,double b)=>(int)PyFloorDiv(a,b);

        /// <summary>Python の round(x)（偶数への丸め）を整数で。</summary>
        public static long PyRound(double x)=>(long)Math.Round(x,MidpointRounding.ToEven);

        /// <summary>方位（北から時計回りの度）の単位ベクトル（東, 北）。</summary>
        public static void BearingVector(double degrees,out double x,out double y){
            double r=degrees*DegToRad;
            x=Math.Sin(r);
            y=Math.Cos(r);
        }

        /// <summary>向き (dx, dy) の方位（度、0〜360）。</summary>
        public static double BearingOf(double dx,double dy)=>PyMod(Math.Atan2(dx,dy)*RadToDeg,360.0);

        /// <summary>2 つの方位の差の大きさ（度）。</summary>
        public static double AngleDiff(double a,double b)=>Math.Abs(PyMod(a-b+180.0,360.0)-180.0);

        /// <summary>点から線分 a-b までの距離と、線分の上の位置 t [0,1]。</summary>
        public static double SegDistance(double px,double py,double ax,double ay,double bx,double by,out double t){
            double dx=bx-ax,dy=by-ay;
            double ll=dx*dx+dy*dy;
            t=ll==0?0.0:Math.Max(0.0,Math.Min(1.0,((px-ax)*dx+(py-ay)*dy)/ll));
            double qx=ax+t*dx,qy=ay+t*dy;
            return Hyp(px-qx,py-qy);
        }

        public static double SegDistance(double px,double py,double ax,double ay,double bx,double by)=>SegDistance(px,py,ax,ay,bx,by,out _);

        /// <summary>線分 a-b と c-d の交点（無ければ false）。</summary>
        public static bool SegIntersection(CityPoint a,CityPoint b,CityPoint c,CityPoint d,out CityPoint p){
            double x1=a.X,y1=a.Y,x2=b.X,y2=b.Y,x3=c.X,y3=c.Y,x4=d.X,y4=d.Y;
            double den=(x1-x2)*(y3-y4)-(y1-y2)*(x3-x4);
            p=default;
            if(Math.Abs(den)<1e-12){return false;}
            double t=((x1-x3)*(y3-y4)-(y1-y3)*(x3-x4))/den;
            double u=-((x1-x2)*(y1-y3)-(y1-y2)*(x1-x3))/den;
            if(0<=t&&t<=1&&0<=u&&u<=1){
                p=new CityPoint(x1+t*(x2-x1),y1+t*(y2-y1));
                return true;
            }
            return false;
        }

        public static double PolylineLength(IReadOnlyList<CityPoint> pts){
            double total=0;
            for(int i=0;i+1<pts.Count;i++){total+=Hyp(pts[i+1].X-pts[i].X,pts[i+1].Y-pts[i].Y);}
            return total;
        }

        /// <summary>折れ線を step ごとの点に並べ直す（端点を含む）。</summary>
        public static List<CityPoint> Resample(IReadOnlyList<CityPoint> pts,double step){
            var output=new List<CityPoint>{pts[0]};
            double carry=0.0;
            for(int i=0;i+1<pts.Count;i++){
                CityPoint a=pts[i],b=pts[i+1];
                double seg=Hyp(b.X-a.X,b.Y-a.Y);
                if(seg==0){continue;}
                double d=step-carry;
                while(d<=seg){
                    double t=d/seg;
                    output.Add(new CityPoint(a.X+t*(b.X-a.X),a.Y+t*(b.Y-a.Y)));
                    d+=step;
                }
                carry=seg-(d-step);
            }
            if(!output[output.Count-1].Equals(pts[pts.Count-1])){output.Add(pts[pts.Count-1]);}
            return output;
        }

        /// <summary>整数の鍵を 1 つの 32 bit の鍵にまとめる（common.key。鍵は 4 つまで、足りない分は 0）。</summary>
        public static uint Key(long a,long b=0,long c=0,long d=0)=>AsteriaHash.Hash4(unchecked((uint)a),unchecked((uint)b),unchecked((uint)c),unchecked((uint)d));

        /// <summary>整数の鍵から [0,1) の値（common.unit）。</summary>
        public static double Unit(long a,long b=0,long c=0,long d=0)=>AsteriaHash.Unit(Key(a,b,c,d));
    }

    /// <summary>平面の正方の格子（common.Grid）。原点 (X0, Y0) は左下の角、行 j は y の増える向き。</summary>
    public sealed class CityGrid{
        public readonly double X0,Y0,Cell;
        public readonly int Nx,Ny;

        public CityGrid(double x0,double y0,double cell,int nx,int ny){
            this.X0=x0;this.Y0=y0;this.Cell=cell;this.Nx=nx;this.Ny=ny;
        }

        public static CityGrid Around(double cx,double cy,double size,double cell){
            int n=(int)Math.Ceiling(size/cell);
            return new CityGrid(cx-n*cell/2,cy-n*cell/2,cell,n,n);
        }

        public double X1=>this.X0+this.Nx*this.Cell;
        public double Y1=>this.Y0+this.Ny*this.Cell;

        public void Center(int i,int j,out double x,out double y){
            x=this.X0+(i+0.5)*this.Cell;
            y=this.Y0+(j+0.5)*this.Cell;
        }

        /// <summary>点の升（math.floor の割り算。範囲の外なら false）。</summary>
        public bool TryIndex(double x,double y,out int i,out int j){
            i=(int)Math.Floor((x-this.X0)/this.Cell);
            j=(int)Math.Floor((y-this.Y0)/this.Cell);
            return 0<=i&&i<this.Nx&&0<=j&&j<this.Ny;
        }
    }

    /// <summary>
    /// 格子の上の最短路の優先度つき待ち行列（Python の heapq に (距離, i, j, 持ち主) の組を入れたのと同じ順で取り出す）。
    /// </summary>
    internal sealed class CityHeap{
        private struct Item{
            public double D;public int I,J;public long Owner;
        }
        private Item[] items=new Item[1024];
        private int count;

        public int Count=>this.count;

        private static bool Less(in Item a,in Item b){
            if(a.D!=b.D){return a.D<b.D;}
            if(a.I!=b.I){return a.I<b.I;}
            if(a.J!=b.J){return a.J<b.J;}
            return a.Owner<b.Owner;
        }

        public void Push(double d,int i,int j,long owner){
            if(this.count==this.items.Length){Array.Resize(ref this.items,this.items.Length*2);}
            int k=this.count++;
            this.items[k]=new Item{D=d,I=i,J=j,Owner=owner};
            while(k>0){
                int parent=(k-1)>>1;
                if(!Less(this.items[k],this.items[parent])){break;}
                (this.items[k],this.items[parent])=(this.items[parent],this.items[k]);
                k=parent;
            }
        }

        public void Pop(out double d,out int i,out int j,out long owner){
            Item top=this.items[0];
            d=top.D;i=top.I;j=top.J;owner=top.Owner;
            this.items[0]=this.items[--this.count];
            int k=0;
            while(true){
                int l=2*k+1,r=l+1,m=k;
                if(l<this.count&&Less(this.items[l],this.items[m])){m=l;}
                if(r<this.count&&Less(this.items[r],this.items[m])){m=r;}
                if(m==k){break;}
                (this.items[k],this.items[m])=(this.items[m],this.items[k]);
                k=m;
            }
        }
    }
}
