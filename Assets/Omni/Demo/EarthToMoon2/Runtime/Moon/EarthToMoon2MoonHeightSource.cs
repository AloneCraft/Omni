using System;
using Omni.PlanetSurface;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// 月面の高さ正本に、生成クレーター(E3、EarthToMoon2CraterField)の凹みを加えます。地形メッシュ、岩、歩行の接地、カメラの拘束はこれを使います。
    /// 凹みはメッシュ間隔に応じて帯域制限します(直径がメッシュ間隔の6〜12倍の間で入れていきます)。細かいクレーターはシェーダーの陰影だけです。
    /// 陰影は二重にしません: 頂点法線(ISurfaceShadingHeightSource)と法線atlas(SampleHeightBlend)にはクレーターを入れず、
    /// シェーダー(E2LunarSurface.hlsl)が同じ形の勾配から画素ごとに1回だけ付けます。
    /// 間隔0(接地・岩)は最も細かいメッシュの間隔として扱い、接地と描画される最も細かい地表を一致させます。
    /// </summary>
    public sealed class EarthToMoon2MoonHeightSource:IProceduralSurfaceHeightSource,ISurfaceShadingHeightSource{
        /// <summary>月面座標の軸(月のローカル座標)。上は到着地点、東は+X、北は上×東の向きです(EarthToMoon2MoonSurfaceの局所層と同じ)。</summary>
        public static readonly SurfaceVector Up=new SurfaceVector(0,1,0),East=new SurfaceVector(1,0,0),North=new SurfaceVector(0,0,1);
        /// <summary>方向のうち、到着地点の側だけで平面座標を使います(約8度、243km以内)。</summary>
        private const double MinimumUpDot=0.99;
        private readonly IProceduralSurfaceHeightSource inner;
        private readonly double planeRadius,minimumSpacing;

        /// <param name="inner">クレーターを含まない月面の高さ正本(実データの層と造成層を含む)。</param>
        /// <param name="planeRadius">到着地点の月面半径(m、平均半径+アンカー標高)。平面座標の尺度です。</param>
        /// <param name="minimumSpacingMeters">最も細かいメッシュの間隔(m)。間隔0の問い合わせに使います。</param>
        public EarthToMoon2MoonHeightSource(IProceduralSurfaceHeightSource inner,double planeRadius,double minimumSpacingMeters){
            this.inner=inner??throw new ArgumentNullException(nameof(inner));
            if(!double.IsFinite(planeRadius)||planeRadius<=0){throw new ArgumentOutOfRangeException(nameof(planeRadius));}
            if(!double.IsFinite(minimumSpacingMeters)||minimumSpacingMeters<=0){throw new ArgumentOutOfRangeException(nameof(minimumSpacingMeters));}
            this.planeRadius=planeRadius;this.minimumSpacing=minimumSpacingMeters;
            this.MaximumAbsoluteHeightMeters=inner.MaximumAbsoluteHeightMeters+EarthToMoon2CraterField.MaximumAbsoluteHeightMeters;
        }

        public double MaximumAbsoluteHeightMeters{get;}
        public ConstrainedSurfaceEvaluator NaturalSource=>this.inner.NaturalSource;
        public bool HasHeightOverrides=>this.inner.HasHeightOverrides;
        /// <summary>法線atlasと岩の除外が使う合成です。クレーターを含めません(陰影はシェーダーが付けます)。</summary>
        public SurfaceHeightBlend SampleHeightBlend(SurfaceVector direction)=>this.inner.SampleHeightBlend(direction);
        /// <summary>法線atlasはクレーターを含まないので、キャッシュの識別は内側と同じです。</summary>
        public SurfaceDerivedKey CreateDerivedKey(string sourceHash,SurfaceTileKey region,int resolution)=>this.inner.CreateDerivedKey(sourceHash,region,resolution);

        public double SampleHeightMeters(double unitX,double unitY,double unitZ)=>this.SampleHeightMeters(new SurfaceVector(unitX,unitY,unitZ),0);

        public double SampleHeightMeters(SurfaceVector direction,double spacingMeters){
            return this.inner.SampleHeightMeters(direction,spacingMeters)+this.SampleCraterHeightMeters(direction,spacingMeters);
        }

        /// <summary>頂点法線に使う、クレーターを含まない高さです。</summary>
        public double SampleShadingHeightMeters(SurfaceVector direction,double spacingMeters)=>this.inner.SampleHeightMeters(direction,spacingMeters);

        /// <summary>方向の生成クレーターの高さ(m)です。間隔0は最も細かいメッシュの間隔として扱います。</summary>
        public double SampleCraterHeightMeters(SurfaceVector direction,double spacingMeters){
            if(!double.IsFinite(spacingMeters)||spacingMeters<0){throw new ArgumentOutOfRangeException(nameof(spacingMeters));}
            if(!TryGetPlane(direction,this.planeRadius,out double east,out double north)){return 0;}
            return EarthToMoon2CraterField.FieldHeight(east,north,Math.Max(spacingMeters,this.minimumSpacing));
        }

        /// <summary>月のローカル方向から、生成クレーターの平面座標(到着地点を原点とする東・北、m)を求めます。範囲外ならfalseです。</summary>
        public static bool TryGetPlane(SurfaceVector direction,double planeRadius,out double east,out double north){
            east=0;north=0;
            double length=direction.Length;
            if(!double.IsFinite(length)||length<=0){throw new ArgumentOutOfRangeException(nameof(direction));}
            double up=Dot(direction,Up)/length;
            if(up<MinimumUpDot){return false;}
            east=planeRadius*Dot(direction,East)/length;
            north=planeRadius*Dot(direction,North)/length;
            if(Math.Abs(east)>EarthToMoon2CraterField.PlaneExtent||Math.Abs(north)>EarthToMoon2CraterField.PlaneExtent){return false;}
            return true;
        }

        private static double Dot(SurfaceVector a,SurfaceVector b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    }
}
