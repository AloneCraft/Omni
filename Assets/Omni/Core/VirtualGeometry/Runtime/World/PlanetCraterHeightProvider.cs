using System;

namespace VirtualGeometry.World{
    /// <summary>
    /// 高さの層: 内側の高さに、生成クレーター(<see cref="PlanetCraterField"/>)の凹みを足す。地形メッシュ・接地・岩はこれを使う。
    /// 凹みはメッシュ間隔で帯域制限する(直径がメッシュ間隔の 6〜12 倍の間で入れていく)。細かいクレーターは shader の陰影だけ(PlanetCraters.hlsl)。
    /// 陰影は二重にしない: 頂点法線の高さ(<see cref="SampleShadingHeightMeters"/>)にはクレーターを入れない。
    /// 間隔 0(接地・岩)は最も細かいメッシュの間隔として扱い、接地と描かれる最も細かい地表を一致させる。
    /// </summary>
    public class PlanetCraterHeightProvider:IPlanetShadingHeightProvider{
        private readonly IPlanetHeightProvider inner;
        private readonly IPlanetShadingHeightProvider innerShading;
        private readonly PlanetCraterField field;
        private readonly double minimumSpacing;
        private readonly Func<PlanetDouble3,double> weight;
        private sealed class Safe:PlanetCraterHeightProvider,IThreadSafePlanetHeightProvider{
            public Safe(IPlanetHeightProvider inner,PlanetCraterField field,double minimumSpacing,Func<PlanetDouble3,double> weight):base(inner,field,minimumSpacing,weight){}
        }

        /// <summary>
        /// 内側が複数のスレッドから呼べるなら、同じく呼べる供給元を作る(weight も複数のスレッドから呼べること)。
        /// weight は単位方向ごとのクレーターの重み(0〜1、造成面などで 0)。null なら 1。shader では VGPlanetCraters の weight に同じ値を渡す。
        /// </summary>
        public static PlanetCraterHeightProvider Create(IPlanetHeightProvider inner,PlanetCraterField field,double minimumSpacingMeters,Func<PlanetDouble3,double> weight=null){
            bool safe=inner is IThreadSafePlanetHeightProvider&&(!(inner is PlanetAmplifiedHeightProvider amplified)||amplified.IsThreadSafe);
            return safe?new Safe(inner,field,minimumSpacingMeters,weight):new PlanetCraterHeightProvider(inner,field,minimumSpacingMeters,weight);
        }

        private PlanetCraterHeightProvider(IPlanetHeightProvider inner,PlanetCraterField field,double minimumSpacingMeters,Func<PlanetDouble3,double> weight){
            this.inner=inner??throw new ArgumentNullException(nameof(inner));
            this.field=field??throw new ArgumentNullException(nameof(field));
            if(!double.IsFinite(minimumSpacingMeters)||!(minimumSpacingMeters>0)){throw new ArgumentOutOfRangeException(nameof(minimumSpacingMeters));}
            this.innerShading=inner as IPlanetShadingHeightProvider;
            this.minimumSpacing=minimumSpacingMeters;
            this.weight=weight;
            this.MaximumAbsoluteHeightMeters=inner.MaximumAbsoluteHeightMeters+field.MaximumAbsoluteHeightMeters;
        }

        public IPlanetHeightProvider Inner=>this.inner;
        public PlanetCraterField Field=>this.field;
        public double MaximumAbsoluteHeightMeters{get;}

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double basis=this.inner.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
            if(!double.IsFinite(basis)){return basis;}
            return basis+this.SampleCraterHeightMeters(unitX,unitY,unitZ,spacingMeters);
        }

        /// <summary>頂点法線に使う、クレーターを含まない高さ。</summary>
        public double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            return this.innerShading!=null?this.innerShading.SampleShadingHeightMeters(unitX,unitY,unitZ,spacingMeters):
                this.inner.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
        }

        /// <summary>方向のクレーターの高さ(m)。間隔 0 は最も細かいメッシュの間隔として扱う。</summary>
        public double SampleCraterHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            if(!double.IsFinite(spacingMeters)||spacingMeters<0){throw new ArgumentOutOfRangeException(nameof(spacingMeters));}
            double w=this.weight!=null?this.weight(new PlanetDouble3(unitX,unitY,unitZ)):1;
            if(!(w>0)){return 0;}
            return w*this.field.FieldHeight(unitX,unitY,unitZ,Math.Max(spacingMeters,this.minimumSpacing));
        }
    }
}
