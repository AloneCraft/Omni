using System;
using System.Collections.Generic;
using M=Omni.Asteria.AsteriaCityMath;

namespace Omni.Asteria{
    /// <summary>建物の箱（中心 x・y、向き θ（度）、幅 W（線の向き）、奥行き D、下端 Z0、上端 Z1。m）。</summary>
    public readonly struct CityBox{
        public readonly double X,Y,Theta,W,D,Z0,Z1;
        public CityBox(double x,double y,double theta,double w,double d,double z0,double z1){
            this.X=x;this.Y=y;this.Theta=theta;this.W=w;this.D=d;this.Z0=z0;this.Z1=z1;
        }
    }

    public sealed class CityBuilding{
        public int Id=-1,Block=-1;
        public uint Key;
        public long Hood,District;
        /// <summary>型: tower・slab・court・stepcourt・block・terrace・civic・hall・campus・works。</summary>
        public string Type,Role,Facility;
        public int Era;
        public double Tone;
        public bool Active;
        public double X,Y,Theta,W,D,H;
        public bool HasPodium;
        public double PodiumW,PodiumD,PodiumH;
        public double Parcel,FloorTarget;
        public double Limit=double.PositiveInfinity;
    }

    /// <summary>
    /// 形状文法の終端（基準実装 grammar.py）: 建物の型を箱の集まりに展開し、細長比（FORM-1）と床の面積を求めます。
    /// 平面図・Blender の鳥瞰図・日照の判定・近景のメッシュが同じ展開を使います。
    /// </summary>
    public static class AsteriaCityGrammar{
        /// <summary>FORM-1: 細長比（高さ ÷ 足元の短辺）の上限。塔は 9、ほかは 7。</summary>
        public const double SlenderTower=9.0,SlenderDefault=7.0;

        public static double SlenderWidth(CityBuilding bd){
            double w=bd.W,d=bd.D;
            switch(bd.Type){
                case "slab":return Math.Min(w,0.45*d);
                case "terrace":return Math.Min(w,d/3);
                case "campus":return 0.4*Math.Min(w,d)/1.2;
                case "civic":return 0.7*Math.Min(w,d);
                default:return Math.Min(w,d);
            }
        }

        public static double MaxHeight(CityBuilding bd)=>(bd.Type=="tower"?SlenderTower:SlenderDefault)*SlenderWidth(bd);

        /// <summary>建物の高さ 1 m あたりの床の面積の和（展開を高さ 1,000 m、基壇 80 m で測る）。</summary>
        public static double FloorCoefficient(CityBuilding bd){
            var boxes=new List<CityBox>(8);
            Parts(bd,boxes,1000.0,bd.HasPodium?80.0:0.0);
            double total=0;
            foreach(CityBox b in boxes){total+=b.W*b.D*(b.Z1-b.Z0);}
            return total/1000.0;
        }

        public static double FloorArea(CityBuilding bd,double floorHeight){
            var boxes=new List<CityBox>(8);
            Parts(bd,boxes);
            double total=0;
            foreach(CityBox b in boxes){total+=b.W*b.D*(b.Z1-b.Z0);}
            return total/floorHeight;
        }

        public static void Parts(CityBuilding bd,List<CityBox> output)=>Parts(bd,output,bd.H,bd.PodiumH);

        /// <summary>建物の型を箱に展開して output へ足す（高さ h、基壇の高さ podiumH）。</summary>
        public static void Parts(CityBuilding bd,List<CityBox> output,double h,double podiumH){
            double x=bd.X,y=bd.Y,th=bd.Theta,w=bd.W,d=bd.D;
            double t=th*M.DegToRad;
            double ux=Math.Sin(t),uy=Math.Cos(t);
            double vx=-uy,vy=ux;
            void At(double a,double b,out double cx,out double cy){
                cx=x+ux*a+vx*b;
                cy=y+uy*a+vy*b;
            }
            switch(bd.Type){
                case "tower":
                    output.Add(new CityBox(x,y,th,bd.PodiumW,bd.PodiumD,0.0,podiumH));
                    output.Add(new CityBox(x,y,th,w,d,0.0,h));
                    break;
                case "court":
                case "stepcourt":{
                    // 南・北・西・東の棟。stepcourt は高さを 1.0・0.7・0.85・0.85 倍の段違いに
                    double bar=Math.Max(12.0,0.28*Math.Min(w,d));
                    double[] steps=bd.Type=="stepcourt"?new[]{1.0,0.7,0.85,0.85}:new[]{1.0,1.0,1.0,1.0};
                    var bars=new (double a,double b,double ww,double dd)[]{
                        (0,-(d-bar)/2,w,bar),(0,(d-bar)/2,w,bar),(-(w-bar)/2,0,bar,d-2*bar),((w-bar)/2,0,bar,d-2*bar),
                    };
                    for(int k=0;k<4;k++){
                        At(bars[k].a,bars[k].b,out double cx,out double cy);
                        output.Add(new CityBox(cx,cy,th,bars[k].ww,bars[k].dd,0.0,h*steps[k]));
                    }
                    break;
                }
                case "block":
                    // 塊の上に一回り小さい冠
                    output.Add(new CityBox(x,y,th,w,d,0.0,h*0.8));
                    output.Add(new CityBox(x,y,th,w*0.7,d*0.7,h*0.8,h));
                    break;
                case "terrace":
                    for(int k=0;k<3;k++){
                        double dd=d/3;
                        At(0,-d/2+dd*(k+0.5),out double cx,out double cy);
                        output.Add(new CityBox(cx,cy,th,w,dd,0.0,h*(1-k/3.0)));
                    }
                    break;
                case "campus":{
                    int[,] corners={{-1,-1},{1,-1},{-1,1},{1,1}};
                    for(int k=0;k<4;k++){
                        At(corners[k,0]*w*0.27,corners[k,1]*d*0.27,out double cx,out double cy);
                        double hh=h*(0.8+0.4*M.Unit(bd.Key,k,0xCA4,0));
                        output.Add(new CityBox(cx,cy,th,w*0.4,d*0.4,0.0,hh));
                    }
                    break;
                }
                case "civic":{
                    output.Add(new CityBox(x,y,th,w*0.7,d*0.7,0.0,h));
                    int[,] corners={{-1,-1},{1,-1},{-1,1},{1,1}};
                    for(int k=0;k<4;k++){
                        At(corners[k,0]*w*0.42,corners[k,1]*d*0.42,out double cx,out double cy);
                        // 角の小塔: 本体より上の部分は太さの 2.5 倍まで
                        output.Add(new CityBox(cx,cy,th,w*0.12,d*0.12,0.0,h+Math.Min(0.25*h,2.5*0.12*Math.Min(w,d))));
                    }
                    break;
                }
                case "slab":
                    output.Add(new CityBox(x,y,th,w,d*0.45,0.0,h));
                    break;
                default: // hall, works
                    output.Add(new CityBox(x,y,th,w,d,0.0,h));
                    break;
            }
        }

        /// <summary>箱の足元の 4 隅（平面座標）。</summary>
        public static void Corners(in CityBox b,CityPoint[] output){
            double t=b.Theta*M.DegToRad;
            double ux=Math.Sin(t),uy=Math.Cos(t);
            double vx=-uy,vy=ux;
            int k=0;
            foreach((int a,int c) in new[]{(-1,-1),(1,-1),(1,1),(-1,1)}){
                output[k++]=new CityPoint(b.X+ux*a*b.W/2+vx*c*b.D/2,b.Y+uy*a*b.W/2+vy*c*b.D/2);
            }
        }
    }
}
