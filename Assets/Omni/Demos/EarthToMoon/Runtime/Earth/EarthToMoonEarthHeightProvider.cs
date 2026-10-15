using System;
using System.Threading;
using Omni.PlanetSurface;
using global::VirtualGeometry.World;

namespace Omni.EarthToMoon{
    /// <summary>
    /// 地球の高さ正本(GEBCOの陸標高に島の上書き層を重ねたもの)を、VG(Virtual Geometry)の地形(PlanetHeightTerrainSource)の高さの供給元へつなぎます。
    /// 描く頂点と接地(歩行・カメラの拘束)が同じ値を使うので、描かれる面と接地の面は食い違いません。
    /// 高さの正本は内部にキャッシュを持ち、1つのインスタンスは複数のスレッドから同時には呼べないので、スレッドごとに別のインスタンス
    /// (同じ読み取り専用の標高データを共有)を工場から作り、PlanetHeightTerrainSourceがCellの頂点をワーカースレッドで作れるようにします
    /// (<see cref="EarthToMoonMoonHeightProvider"/>と同じ方式)。
    /// </summary>
    public sealed class EarthToMoonEarthHeightProvider:IThreadSafePlanetHeightProvider{
        private readonly ThreadLocal<IBandLimitedSurfaceHeightSource> local;
        private readonly double maximumAbsoluteHeightMeters;

        /// <param name="factory">高さ正本を作る工場。呼ぶたびに独立したインスタンスを返し、Unityのオブジェクトを触らないこと。</param>
        /// <param name="maximumAbsoluteHeightMeters">高さの絶対値の上界(m)。</param>
        public EarthToMoonEarthHeightProvider(Func<IBandLimitedSurfaceHeightSource> factory,double maximumAbsoluteHeightMeters){
            if(factory==null){throw new ArgumentNullException(nameof(factory));}
            this.maximumAbsoluteHeightMeters=maximumAbsoluteHeightMeters;
            this.local=new ThreadLocal<IBandLimitedSurfaceHeightSource>(()=>factory());
        }

        public double MaximumAbsoluteHeightMeters=>this.maximumAbsoluteHeightMeters;

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            return this.local.Value.SampleHeightMeters(new SurfaceVector(unitX,unitY,unitZ),spacingMeters);
        }
    }
}
