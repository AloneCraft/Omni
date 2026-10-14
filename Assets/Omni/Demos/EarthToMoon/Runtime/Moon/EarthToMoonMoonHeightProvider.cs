using System;
using Omni.PlanetSurface;
using global::VirtualGeometry.World;

namespace Omni.EarthToMoon{
    /// <summary>
    /// 月面の高さ正本(EarthToMoonMoonHeightSource: 実測のLOLA・SLDEM、施設の造成、生成クレーター)を、VG(Virtual Geometry)の地形(PlanetHeightTerrainSource)の
    /// 高さの供給元へつなぎます。描く頂点、接地(歩行・カメラの拘束)、岩が同じ値を使うので、描かれる面と接地の面は食い違いません。
    /// 頂点の法線は、クレーターを含まない高さから求めます(クレーターの陰影は、シェーダーが同じ形の勾配から画素ごとに1回だけ付けるため)。
    /// 高さの正本は内部にキャッシュを持ち、複数のスレッドから同時には呼べません。そのため<see cref="IThreadSafePlanetHeightProvider"/>は実装せず、
    /// PlanetHeightTerrainSourceは main thread で、1フレームの予算内に頂点を作ります。
    /// </summary>
    public sealed class EarthToMoonMoonHeightProvider:IPlanetShadingHeightProvider{
        private readonly IProceduralSurfaceHeightSource source;
        private readonly ISurfaceShadingHeightSource shading;

        /// <param name="source">月面の高さ正本。陰影用の高さ(<see cref="ISurfaceShadingHeightSource"/>)を持たなければ、法線も形と同じ高さから求めます。</param>
        public EarthToMoonMoonHeightProvider(IProceduralSurfaceHeightSource source){
            this.source=source??throw new ArgumentNullException(nameof(source));
            this.shading=source as ISurfaceShadingHeightSource;
        }

        public double MaximumAbsoluteHeightMeters=>this.source.MaximumAbsoluteHeightMeters;

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            return this.source.SampleHeightMeters(new SurfaceVector(unitX,unitY,unitZ),spacingMeters);
        }

        public double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            var direction=new SurfaceVector(unitX,unitY,unitZ);
            if(this.shading!=null){return this.shading.SampleShadingHeightMeters(direction,spacingMeters);}
            return this.source.SampleHeightMeters(direction,spacingMeters);
        }
    }
}
