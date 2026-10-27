using System;

namespace Omni.Exploration{
    /// <summary>
    /// 画像・実形状のない固体小天体用の推定地表。局所方向だけで評価し、原点の巨大な絶対座標を入力しない。
    /// 実測DEM/実形状の代替を装わない。球面の継ぎ目を持たない3D value noiseを用いる。
    /// </summary>
    public sealed class ProceduralRadialSurface{
        public const int GeneratorVersion=1;
        private readonly double radius;
        private readonly ulong seed;
        public ProceduralRadialSurface(double radiusMeters,ulong seed){if(!(radiusMeters>0)||double.IsInfinity(radiusMeters)){throw new ArgumentOutOfRangeException(nameof(radiusMeters));}this.radius=radiusMeters;this.seed=seed;}
        public double MaximumAbsoluteHeightMeters=>this.radius*.08+Math.Min(.05,this.radius*.0001);
        public double RadiusAt(double x,double y,double z){
            double length=Math.Sqrt(x*x+y*y+z*z);
            if(!(length>0)||double.IsInfinity(length)){throw new ArgumentException("A finite non-zero local direction is required");}
            x/=length;y/=length;z/=length;
            // 大域形状は半径の8%以内、微細凹凸は最大5cm。いずれも推定値。
            double shape=0,amplitude=.5,frequency=2;
            for(int level=0;level<4;level++){shape+=amplitude*Noise(x*frequency,y*frequency,z*frequency,this.seed+(ulong)level*7919);frequency*=2;amplitude*=.5;}
            double detailScale=this.radius/Math.Max(.02,this.radius*1e-6);
            double detail=Noise(x*detailScale,y*detailScale,z*detailScale,this.seed^0x9e3779b97f4a7c15UL);
            return this.radius+this.radius*.08*shape+Math.Min(.05,this.radius*.0001)*detail;
        }
        private static double Smooth(double t)=>t*t*t*(t*(t*6-15)+10);
        private static double Lerp(double a,double b,double t)=>a+(b-a)*t;
        private static double Noise(double x,double y,double z,ulong seed){
            long ix=(long)Math.Floor(x),iy=(long)Math.Floor(y),iz=(long)Math.Floor(z);
            double fx=Smooth(x-ix),fy=Smooth(y-iy),fz=Smooth(z-iz);
            double a=Lerp(Lerp(Hash(ix,iy,iz,seed),Hash(ix+1,iy,iz,seed),fx),Lerp(Hash(ix,iy+1,iz,seed),Hash(ix+1,iy+1,iz,seed),fx),fy);
            double b=Lerp(Lerp(Hash(ix,iy,iz+1,seed),Hash(ix+1,iy,iz+1,seed),fx),Lerp(Hash(ix,iy+1,iz+1,seed),Hash(ix+1,iy+1,iz+1,seed),fx),fy);
            return Lerp(a,b,fz);
        }
        private static double Hash(long x,long y,long z,ulong seed){
            ulong h=unchecked(seed^(ulong)x*0x9e3779b185ebca87UL^(ulong)y*0xc2b2ae3d27d4eb4fUL^(ulong)z*0x165667b19e3779f9UL);
            h^=h>>30;h=unchecked(h*0xbf58476d1ce4e5b9UL);h^=h>>27;h=unchecked(h*0x94d049bb133111ebUL);h^=h>>31;
            return (h>>11)*(2.0/9007199254740992.0)-1;
        }
    }
}
