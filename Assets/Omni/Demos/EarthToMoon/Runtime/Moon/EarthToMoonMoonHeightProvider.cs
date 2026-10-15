using System;
using System.Threading;
using Omni.PlanetSurface;
using global::VirtualGeometry.World;

namespace Omni.EarthToMoon{
    /// <summary>
    /// 月面の高さ正本(EarthToMoonMoonHeightSource: 実測のLOLA・SLDEM、施設の造成、生成クレーター)を、VG(Virtual Geometry)の地形(PlanetHeightTerrainSource)の
    /// 高さの供給元へつなぎます。描く頂点、接地(歩行・カメラの拘束)、岩が同じ値を使うので、描かれる面と接地の面は食い違いません。
    /// 頂点の法線は、クレーターを含まない高さから求めます(クレーターの陰影は、シェーダーが同じ形の勾配から画素ごとに1回だけ付けるため)。
    /// 高さの正本は内部にキャッシュ(ConstrainedSurfaceEvaluatorの補正サンプル)を持ち、1つのインスタンスは複数のスレッドから同時には呼べません。
    /// そのためスレッドごとに別のインスタンス(同じ読み取り専用の標高データを共有)を工場から作り、<see cref="IThreadSafePlanetHeightProvider"/>として
    /// PlanetHeightTerrainSourceがCellの頂点をワーカースレッドで作れるようにします(1つのCellは約4500点の標高で、1スレッドでは約150 msかかる)。
    /// 同じ引数には、どのスレッドでも同じ値を返します。
    /// </summary>
    public sealed class EarthToMoonMoonHeightProvider:IPlanetShadingHeightProvider,IThreadSafePlanetHeightProvider{
        private sealed class Instance{
            public IProceduralSurfaceHeightSource Source;
            public ISurfaceShadingHeightSource Shading;
            public EarthToMoonMoonHeightSource Moon;
            // 直前の点で求めた、クレーターを含まない高さ。Cellの頂点を作る処理は、同じ点で高さと陰影用の高さを続けて問い合わせるので、
            // 内側の正本(実測・造成の層、コストの大半)を1回で済ませる。
            public bool HasInner;
            public double InnerX,InnerY,InnerZ,InnerSpacing,InnerHeight;
        }

        private readonly Func<IProceduralSurfaceHeightSource> factory;
        private readonly ThreadLocal<Instance> local;
        private readonly double maximumAbsoluteHeightMeters;

        /// <param name="factory">高さ正本を作る工場。呼ぶたびに独立したインスタンスを返し、Unityのオブジェクトを触らないこと(読み取り専用のデータは事前に取り出しておく)。</param>
        /// <param name="maximumAbsoluteHeightMeters">高さの絶対値の上界(m)。</param>
        public EarthToMoonMoonHeightProvider(Func<IProceduralSurfaceHeightSource> factory,double maximumAbsoluteHeightMeters){
            this.factory=factory??throw new ArgumentNullException(nameof(factory));
            this.maximumAbsoluteHeightMeters=maximumAbsoluteHeightMeters;
            this.local=new ThreadLocal<Instance>(()=>{
                IProceduralSurfaceHeightSource source=this.factory();
                return new Instance{Source=source,Shading=source as ISurfaceShadingHeightSource,Moon=source as EarthToMoonMoonHeightSource};
            });
        }

        public double MaximumAbsoluteHeightMeters=>this.maximumAbsoluteHeightMeters;

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            Instance instance=this.local.Value;
            var direction=new SurfaceVector(unitX,unitY,unitZ);
            if(instance.Moon==null){return instance.Source.SampleHeightMeters(direction,spacingMeters);}
            // 高さ = クレーターを含まない高さ + 生成クレーターの高さ。前者を覚えて、続く陰影用の高さの問い合わせへ使う。
            double inner=instance.Moon.SampleShadingHeightMeters(direction,spacingMeters);
            instance.HasInner=true;instance.InnerX=unitX;instance.InnerY=unitY;instance.InnerZ=unitZ;instance.InnerSpacing=spacingMeters;instance.InnerHeight=inner;
            return inner+instance.Moon.SampleCraterHeightMeters(direction,spacingMeters);
        }

        public double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            Instance instance=this.local.Value;
            if(instance.HasInner&&instance.InnerX==unitX&&instance.InnerY==unitY&&instance.InnerZ==unitZ&&instance.InnerSpacing==spacingMeters){return instance.InnerHeight;}
            var direction=new SurfaceVector(unitX,unitY,unitZ);
            if(instance.Shading!=null){return instance.Shading.SampleShadingHeightMeters(direction,spacingMeters);}
            return instance.Source.SampleHeightMeters(direction,spacingMeters);
        }
    }
}
