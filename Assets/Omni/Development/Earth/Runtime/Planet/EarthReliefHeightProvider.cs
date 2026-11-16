using System;
using VirtualGeometry.World;

namespace Omni.Earth{
    /// <summary>
    /// 地球の地表の高さ: 標高の格子(海は 0)に、格子より短い波長の起伏を決定論で足す(月と同じ <see cref="PlanetAmplifiedHeightProvider"/> の細部の項)。
    /// 起伏の強さは、その場所の格子の標高で変える: 海と海岸(<see cref="EarthDefinition.ReliefCoastMeters"/> 未満)は 0、低い平地は
    /// <see cref="EarthDefinition.ReliefLowlandWeight"/>、山地(<see cref="EarthDefinition.ReliefMountainMeters"/> 以上)は 1。間はなめらかにつなぐ。
    /// 地表のメッシュ(VG)とカメラの接地が同じこの値を使う。同じ引数には常に同じ値を返し、複数のスレッドから呼べる。
    /// 限界: 元の格子が約 14 km なので、山や谷の形は実在の地形ではなく、それらしく作った形になる。
    /// </summary>
    public sealed class EarthReliefHeightProvider:IThreadSafePlanetHeightProvider{
        private readonly IThreadSafePlanetHeightProvider basis;
        private readonly PlanetAmplifiedHeightProvider detail;

        public EarthReliefHeightProvider(IThreadSafePlanetHeightProvider basis){
            this.basis=basis??throw new ArgumentNullException(nameof(basis));
            this.detail=new PlanetAmplifiedHeightProvider(basis,EarthDefinition.RadiusMeters,EarthDefinition.ReliefCutoffMeters,EarthDefinition.ReliefAmplitudeMeters,
                EarthDefinition.ReliefHurst,EarthDefinition.ReliefMinimumWavelengthMeters,EarthDefinition.ReliefSeed);
        }

        /// <summary>細部を足す前の高さ(標高の格子)。</summary>
        public IThreadSafePlanetHeightProvider Basis=>this.basis;
        public double MaximumAbsoluteHeightMeters=>this.basis.MaximumAbsoluteHeightMeters+this.detail.DetailMaximumMeters;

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
            return h+weight*this.detail.DetailMeters(unitX,unitY,unitZ,spacingMeters);
        }

        private static double Smooth(double edge0,double edge1,double x){
            double t=Math.Clamp((x-edge0)/(edge1-edge0),0.0,1.0);
            return t*t*(3.0-2.0*t);
        }
    }
}
