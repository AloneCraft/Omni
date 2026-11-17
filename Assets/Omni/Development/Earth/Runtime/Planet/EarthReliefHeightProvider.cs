using System;
using VirtualGeometry.World;

namespace Omni.Earth{
    /// <summary>
    /// 地球の地表の高さ: 標高の格子(海は 0)に、格子より短い波長の起伏を決定論で足す(<see cref="EarthErodedRelief"/>。急な所ほど細部を弱める重ね方)。
    /// 起伏の強さは、その場所の格子の標高で変える: 海と海岸(<see cref="EarthDefinition.ReliefCoastMeters"/> 未満)は 0、低い平地は
    /// <see cref="EarthDefinition.ReliefLowlandWeight"/>、山地(<see cref="EarthDefinition.ReliefMountainMeters"/> 以上)は 1。間はなめらかにつなぐ。
    /// 地表のメッシュ(VG)とカメラの接地が同じこの値を使う。同じ引数には常に同じ値を返し、複数のスレッドから呼べる。
    /// 限界: 元の格子が約 14 km なので、山や谷の形は実在の地形ではなく、それらしく作った形になる。
    /// </summary>
    public sealed class EarthReliefHeightProvider:IThreadSafePlanetHeightProvider,IEarthBasisHeight{
        private readonly IThreadSafePlanetHeightProvider basis;
        private readonly EarthErodedRelief detail;

        public EarthReliefHeightProvider(IThreadSafePlanetHeightProvider basis){
            this.basis=basis??throw new ArgumentNullException(nameof(basis));
            this.detail=new EarthErodedRelief(EarthDefinition.RadiusMeters,EarthDefinition.ReliefCutoffMeters,EarthDefinition.ReliefAmplitudeMeters,
                EarthDefinition.ReliefHurst,EarthDefinition.ReliefMinimumWavelengthMeters,EarthDefinition.ReliefSeed);
        }

        /// <summary>細部を足す前の高さ(標高の格子)。</summary>
        public IThreadSafePlanetHeightProvider Basis=>this.basis;
        public double BasisHeightMeters(double unitX,double unitY,double unitZ)=>this.basis.SampleHeightMeters(unitX,unitY,unitZ,0);
        public double WaterFraction(double unitX,double unitY,double unitZ)=>0;
        public double MaximumAbsoluteHeightMeters=>this.basis.MaximumAbsoluteHeightMeters+HighReliefScale*this.detail.MaximumMeters;

        /// <summary>格子の標高 h(m)での起伏の強さ(0〜1)。</summary>
        public static double Weight(double basisHeightMeters){
            double coast=Smooth(0,EarthDefinition.ReliefCoastMeters,basisHeightMeters);
            double mountain=Smooth(EarthDefinition.ReliefLowlandMeters,EarthDefinition.ReliefMountainMeters,basisHeightMeters);
            return coast*(EarthDefinition.ReliefLowlandWeight+(1-EarthDefinition.ReliefLowlandWeight)*mountain);
        }

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double h=this.basis.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
            double weight=Weight(h);
            if(weight<=0){return h;}
            this.BasisSlope(unitX,unitY,unitZ,out double sx,out double sy,out double sz);
            return h+this.detail.DetailMeters(unitX,unitY,unitZ,spacingMeters,weight*HighScale(h),sx,sy,sz);
        }

        /// <summary>
        /// 高い山地で起伏を大きくする倍率(1〜<see cref="HighReliefScale"/>)。格子(約 14 km)は山の谷と尾根を均してしまうので、
        /// 1 倍のままでは 7 km 前後の波が約 280 m しかなく、実在の山(谷から尾根まで約 1,000 m)より平らに見えた。
        /// 地域(アルプス)は実在の標高を使うので、この倍率は地域の外だけに掛かる。
        /// </summary>
        public static double HighScale(double basisHeightMeters)=>1+(HighReliefScale-1)*Smooth(HighReliefStartMeters,HighReliefFullMeters,basisHeightMeters);
        public const double HighReliefScale=2.5,HighReliefStartMeters=1500,HighReliefFullMeters=3000;

        /// <summary>
        /// 標高の格子の傾き(m/m、3 次元のベクトル)。格子 1 マス分離れた東西南北の 4 点の差で求める
        /// (隣の点だけで差を取ると、双一次補間の傾きがマスの境で跳び、細部の強さに格子の線が出る)。
        /// </summary>
        public void BasisSlope(double ux,double uy,double uz,out double sx,out double sy,out double sz){
            // 東 = 北極の軸 × 上。極の近くでは X 軸を使う
            double ex=uz,ey=0,ez=-ux;
            double length=Math.Sqrt(ex*ex+ez*ez);
            if(length<1e-6){ex=0;ey=-uz;ez=uy;length=Math.Sqrt(ey*ey+ez*ez);}
            ex/=length;ey/=length;ez/=length;
            double nx=uy*ez-uz*ey,ny=uz*ex-ux*ez,nz=ux*ey-uy*ex;
            const double meters=EarthDefinition.HeightTexelMeters;
            double angle=meters/EarthDefinition.RadiusMeters;
            double east=this.BasisAt(ux+ex*angle,uy+ey*angle,uz+ez*angle)-this.BasisAt(ux-ex*angle,uy-ey*angle,uz-ez*angle);
            double north=this.BasisAt(ux+nx*angle,uy+ny*angle,uz+nz*angle)-this.BasisAt(ux-nx*angle,uy-ny*angle,uz-nz*angle);
            double scale=0.5/meters;
            sx=(east*ex+north*nx)*scale;sy=(east*ey+north*ny)*scale;sz=(east*ez+north*nz)*scale;
        }

        private double BasisAt(double x,double y,double z){
            double inverse=1.0/Math.Sqrt(x*x+y*y+z*z);
            return this.basis.SampleHeightMeters(x*inverse,y*inverse,z*inverse,0);
        }

        private static double Smooth(double edge0,double edge1,double x){
            double t=Math.Clamp((x-edge0)/(edge1-edge0),0.0,1.0);
            return t*t*(3.0-2.0*t);
        }
    }
}
