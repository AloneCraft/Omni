using System;
using VirtualGeometry.World;

namespace Omni.Earth{
    /// <summary>
    /// 地域の高さ(<see cref="EarthRegionalHeightProvider"/>)に、降りる場所の周りの侵食の結果(<see cref="EarthErosionPatch"/>)を混ぜる。
    /// 範囲の中は侵食の高さに、格子の間隔の 2 倍より短い波長の起伏だけを手続きで足す。範囲の縁から内側 <see cref="EarthErosionPatch.FeatherMeters"/> をかけて元の高さへ戻す。
    /// メッシュ・カメラの接地・木と岩の置き場所が、この同じ高さを使う(高さの正本)。同じ引数には常に同じ値を返し、複数のスレッドから呼べる。
    /// </summary>
    public sealed class EarthErodedHeightProvider:IThreadSafePlanetHeightProvider,IEarthBasisHeight{
        private readonly EarthRegionalHeightProvider regional;
        private readonly EarthErosionPatch patch;
        private readonly EarthErodedRelief detail;

        public EarthErodedHeightProvider(EarthRegionalHeightProvider regional,EarthErosionPatch patch){
            this.regional=regional??throw new ArgumentNullException(nameof(regional));
            this.patch=patch??throw new ArgumentNullException(nameof(patch));
            double cutoff=2*patch.CellMeters;
            double amplitude=EarthDefinition.ReliefAmplitudeMeters*Math.Pow(cutoff/EarthDefinition.ReliefCutoffMeters,EarthDefinition.ReliefHurst);
            this.detail=new EarthErodedRelief(EarthDefinition.RadiusMeters,cutoff,amplitude,EarthRegionalHeightProvider.RegionalHurst,
                EarthDefinition.ReliefMinimumWavelengthMeters,EarthDefinition.ReliefSeed^0x45524F44u);
            this.MaximumAbsoluteHeightMeters=Math.Max(regional.MaximumAbsoluteHeightMeters,patch.MaximumHeight+this.detail.MaximumMeters);
        }

        public EarthRegionalHeightProvider Regional=>this.regional;
        public EarthErosionPatch Patch=>this.patch;
        public double MaximumAbsoluteHeightMeters{get;}

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            EarthRegionMath.LatitudeLongitude(unitX,unitY,unitZ,out double latitude,out double longitude);
            double weight=this.patch.EdgeWeight(latitude,longitude);
            if(weight<=0){return this.regional.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);}
            double land=1.0-this.regional.WaterFraction(unitX,unitY,unitZ);
            double eroded=this.patch.SampleHeight(latitude,longitude,spacingMeters);
            double scale=land*EarthReliefHeightProvider.Weight(eroded);
            if(scale>0){eroded+=this.detail.DetailMeters(unitX,unitY,unitZ,spacingMeters,scale,0,0,0);}
            if(weight>=1){return eroded;}
            double outside=this.regional.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
            return outside+(eroded-outside)*weight;
        }

        public double BasisHeightMeters(double unitX,double unitY,double unitZ)=>this.regional.BasisHeightMeters(unitX,unitY,unitZ);
        public double WaterFraction(double unitX,double unitY,double unitZ)=>this.regional.WaterFraction(unitX,unitY,unitZ);
    }
}
