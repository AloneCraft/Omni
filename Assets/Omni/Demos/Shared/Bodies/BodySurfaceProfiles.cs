using System;
using System.Collections.Generic;

namespace Omni.Demos.Bodies{
    /// <summary>
    /// 天体の表面の「見た目の正本」の値(実測より細かい凸凹と、岩の分布)。同じ天体はどのデモでも同じ値、違う天体は違うシードにする。
    /// 物理定数(半径・質量・軌道)は Core の天体カタログ(<c>CelestialCatalogAsset</c>)の正本で、ここには置かない。
    /// <para>
    /// 凸凹(細部・砂)は VG の増幅(<c>PlanetAmplifiedHeightProvider</c>)の値。細部の遮断波長は、そのデモの実データの細かさ(焼いた階層や格子の間隔)から決まるので、
    /// ここには置かない(実データより長い波を足すと、本物の起伏の上に偽の起伏を二重に足すため)。最短の波長も、どこまで細かく描くかというデモごとの品質の値で、ここには置かない
    /// (octave は短い方へ足すだけなので、共有する波長の範囲の凸凹は同じ)。
    /// </para>
    /// </summary>
    public sealed class BodySurfaceProfile{
        /// <summary>天体の識別子(天体カタログの名前と同じ綴り。例 "Moon")。</summary>
        public string BodyId{get;}
        /// <summary>細部: 遮断波長の octave の高さ(m)、Hurst 指数、シード。</summary>
        public double DetailAmplitudeMeters{get;}
        public double DetailHurst{get;}
        public uint DetailSeed{get;}
        /// <summary>砂: 遮断波長(m)、その高さ(m)、Hurst 指数、シード。</summary>
        public double RegolithWavelengthMeters{get;}
        public double RegolithAmplitudeMeters{get;}
        public double RegolithHurst{get;}
        public uint RegolithSeed{get;}
        /// <summary>岩の分布。岩を置かない天体は null。</summary>
        public BodyRockDistribution Rocks{get;}

        public BodySurfaceProfile(string bodyId,double detailAmplitudeMeters,double detailHurst,uint detailSeed,
            double regolithWavelengthMeters,double regolithAmplitudeMeters,double regolithHurst,uint regolithSeed,BodyRockDistribution rocks){
            if(string.IsNullOrWhiteSpace(bodyId)){throw new ArgumentException("天体の識別子が必要です。",nameof(bodyId));}
            if(!(detailAmplitudeMeters>=0)||!(detailHurst>0)||!(regolithWavelengthMeters>0)||!(regolithAmplitudeMeters>=0)||!(regolithHurst>0)){
                throw new ArgumentOutOfRangeException(nameof(detailAmplitudeMeters));
            }
            this.BodyId=bodyId;
            this.DetailAmplitudeMeters=detailAmplitudeMeters;this.DetailHurst=detailHurst;this.DetailSeed=detailSeed;
            this.RegolithWavelengthMeters=regolithWavelengthMeters;this.RegolithAmplitudeMeters=regolithAmplitudeMeters;this.RegolithHurst=regolithHurst;this.RegolithSeed=regolithSeed;
            this.Rocks=rocks;
        }
    }

    /// <summary>岩の分布(決まった区画ごとに 1 つまでの候補を置く。区画の大きさ・密度・直径の範囲・シード)。</summary>
    public sealed class BodyRockDistribution{
        public int Seed{get;}
        /// <summary>候補を置く区画の一辺(m)。</summary>
        public double CellSpanMeters{get;}
        /// <summary>1 平方メートルあたりの岩の数。</summary>
        public double DensityPerSquareMeter{get;}
        public double MinimumDiameterMeters{get;}
        public double MaximumDiameterMeters{get;}

        public BodyRockDistribution(int seed,double cellSpanMeters,double densityPerSquareMeter,double minimumDiameterMeters,double maximumDiameterMeters){
            if(!(cellSpanMeters>0)||!(densityPerSquareMeter>=0)||!(minimumDiameterMeters>0)||!(maximumDiameterMeters>=minimumDiameterMeters)){
                throw new ArgumentOutOfRangeException(nameof(cellSpanMeters));
            }
            this.Seed=seed;this.CellSpanMeters=cellSpanMeters;this.DensityPerSquareMeter=densityPerSquareMeter;
            this.MinimumDiameterMeters=minimumDiameterMeters;this.MaximumDiameterMeters=maximumDiameterMeters;
        }
    }

    /// <summary>複数のデモに出る天体の表面の値。値を写さず、ここを参照すること。</summary>
    public static class BodySurfaceProfiles{
        /// <summary>
        /// 月。凸凹は Moon デモ(2026-10-19 に CosmicScale の規則から写した値)、岩は EarthToMoon(2026-09-11 の月面の岩屑の分布)を正とする。
        /// Moon・SolarSystem・CosmicScale・EarthToMoon が使う。
        /// </summary>
        public static readonly BodySurfaceProfile Moon=new BodySurfaceProfile("Moon",
            detailAmplitudeMeters:30,detailHurst:0.87,detailSeed:20261019u,
            regolithWavelengthMeters:1.0,regolithAmplitudeMeters:0.05,regolithHurst:0.8,regolithSeed:71u,
            rocks:new BodyRockDistribution(seed:20260911,cellSpanMeters:4,densityPerSquareMeter:0.04,minimumDiameterMeters:0.04,maximumDiameterMeters:0.8));

        /// <summary>ここで定義した全ての天体。</summary>
        public static IReadOnlyList<BodySurfaceProfile> All{get;}=new[]{Moon};

        /// <summary>識別子から引く(大文字小文字を区別する)。無ければ false。</summary>
        public static bool TryGet(string bodyId,out BodySurfaceProfile profile){
            foreach(BodySurfaceProfile candidate in All){
                if(string.Equals(candidate.BodyId,bodyId,StringComparison.Ordinal)){profile=candidate;return true;}
            }
            profile=null;return false;
        }
    }
}
