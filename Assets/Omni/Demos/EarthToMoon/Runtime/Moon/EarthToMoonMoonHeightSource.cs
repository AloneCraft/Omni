using System;
using global::VirtualGeometry.World;

namespace Omni.EarthToMoon{
    /// <summary>
    /// 月面の高さ正本に、生成クレーター(E3、EarthToMoonCraterField)の凹みを加えます(VGの高さの約束)。地形メッシュ、岩、歩行の接地、カメラの拘束はこれを使います。
    /// 凹みはメッシュ間隔に応じて帯域制限します(直径がメッシュ間隔の6〜12倍の間で入れていきます)。細かいクレーターはシェーダーの陰影だけです。
    /// 陰影は二重にしません: 頂点法線(<see cref="SampleShadingHeightMeters"/>)にはクレーターを入れず、シェーダー(E2LunarSurface.hlsl)が同じ形の勾配から画素ごとに1回だけ付けます。
    /// 間隔0(接地・岩)は最も細かいメッシュの間隔として扱い、接地と描画される最も細かい地表を一致させます。
    /// 月のローカル座標は VG の向き(+X が経度0・緯度0の到着地点、+Z が東経90度、+Y が北極。Moon デモのパックと同じ)です。
    /// 状態を持たないので、内側の正本も複数のスレッドから呼べるなら、同時に呼べます。
    /// </summary>
    public sealed class EarthToMoonMoonHeightSource:IPlanetShadingHeightProvider,IThreadSafePlanetHeightProvider{
        /// <summary>月面座標の軸(月のローカル座標)。上は到着地点(0N/0E)、東は東経90度の向き、北は北極の向きです。</summary>
        public static readonly PlanetDouble3 Up=new PlanetDouble3(1,0,0),East=new PlanetDouble3(0,0,1),North=new PlanetDouble3(0,1,0);
        /// <summary>方向のうち、到着地点の側だけで平面座標を使います(約8度、243km以内)。</summary>
        private const double MinimumUpDot=0.99;
        private readonly IPlanetHeightProvider inner;
        private readonly IPlanetShadingHeightProvider innerShading;
        private readonly double planeRadius,minimumSpacing;

        /// <param name="inner">クレーターを含まない月面の高さ正本(実データ・SLDEM・細部・地ならしを含む)。</param>
        /// <param name="planeRadius">到着地点の月面半径(m、平均半径+アンカー標高)。平面座標の尺度です。</param>
        /// <param name="minimumSpacingMeters">最も細かいメッシュの間隔(m)。間隔0の問い合わせに使います。</param>
        public EarthToMoonMoonHeightSource(IPlanetHeightProvider inner,double planeRadius,double minimumSpacingMeters){
            this.inner=inner??throw new ArgumentNullException(nameof(inner));
            if(!(inner is IThreadSafePlanetHeightProvider)){throw new ArgumentException("内側の正本は複数のスレッドから呼べる必要があります。",nameof(inner));}
            this.innerShading=inner as IPlanetShadingHeightProvider;
            if(!double.IsFinite(planeRadius)||planeRadius<=0){throw new ArgumentOutOfRangeException(nameof(planeRadius));}
            if(!double.IsFinite(minimumSpacingMeters)||minimumSpacingMeters<=0){throw new ArgumentOutOfRangeException(nameof(minimumSpacingMeters));}
            this.planeRadius=planeRadius;this.minimumSpacing=minimumSpacingMeters;
            this.MaximumAbsoluteHeightMeters=inner.MaximumAbsoluteHeightMeters+EarthToMoonCraterField.MaximumAbsoluteHeightMeters;
        }

        public double MaximumAbsoluteHeightMeters{get;}
        public IPlanetHeightProvider Inner=>this.inner;

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            return this.inner.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters)+this.SampleCraterHeightMeters(new PlanetDouble3(unitX,unitY,unitZ),spacingMeters);
        }

        /// <summary>頂点法線に使う、クレーターを含まない高さです。</summary>
        public double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            return this.innerShading!=null?this.innerShading.SampleShadingHeightMeters(unitX,unitY,unitZ,spacingMeters):
                this.inner.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
        }

        /// <summary>方向の生成クレーターの高さ(m)です。間隔0は最も細かいメッシュの間隔として扱います。</summary>
        public double SampleCraterHeightMeters(PlanetDouble3 direction,double spacingMeters){
            if(!double.IsFinite(spacingMeters)||spacingMeters<0){throw new ArgumentOutOfRangeException(nameof(spacingMeters));}
            if(!TryGetPlane(direction,this.planeRadius,out double east,out double north)){return 0;}
            return EarthToMoonCraterField.FieldHeight(east,north,Math.Max(spacingMeters,this.minimumSpacing));
        }

        /// <summary>月のローカル方向から、生成クレーターの平面座標(到着地点を原点とする東・北、m)を求めます。範囲外ならfalseです。</summary>
        public static bool TryGetPlane(PlanetDouble3 direction,double planeRadius,out double east,out double north){
            east=0;north=0;
            double length=direction.Length;
            if(!double.IsFinite(length)||length<=0){throw new ArgumentOutOfRangeException(nameof(direction));}
            double up=PlanetDouble3.Dot(direction,Up)/length;
            if(up<MinimumUpDot){return false;}
            east=planeRadius*PlanetDouble3.Dot(direction,East)/length;
            north=planeRadius*PlanetDouble3.Dot(direction,North)/length;
            if(Math.Abs(east)>EarthToMoonCraterField.PlaneExtent||Math.Abs(north)>EarthToMoonCraterField.PlaneExtent){return false;}
            return true;
        }
    }
}
