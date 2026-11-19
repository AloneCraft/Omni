using System;
using Omni.Moon;
using UnityEngine;
using global::VirtualGeometry.World;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon の月の高さの組み立て(デモ共通の月 <see cref="MoonSurface"/> へ差し込む <see cref="IMoonSurfaceHeights"/>)。
    /// 月全体の標高(pack)に、到着地点の高解像度の実測(SLDEM)、細部と砂の凸凹(月の共通の値)、SLDEM の範囲で SLDEM が表せる長い波を引く処理(PlanetDetailBandSuppression)、
    /// 基地の地ならし、生成クレーター(EarthToMoon の置かない範囲付き)を重ねます。岩は地ならしの上には置きません。
    /// 月の Prefab(Demos/Shared/Moon/Moon.prefab)の写しの MoonRoot に、EarthToMoonSceneBuilder が足します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonMoonHeights:MonoBehaviour,IMoonSurfaceHeights{
        /// <summary>SLDEM 局所グリッドの一辺の画素数と、1 度あたりの画素数です。</summary>
        private const int RegionalSize=344,RegionalPixelsPerDegree=512;
        [SerializeField]private TextAsset m_RegionalHeight;
        [SerializeField]private string m_RegionalDataHash;
        private float[] m_Regional;

        /// <summary>月の基準半径(m)。</summary>
        public static double RadiusMeters=>MoonDefinition.RadiusMeters;
        /// <summary>生成クレーターの凹みを形状へ入れる、最も細かいメッシュ間隔(m)。共通の月と同じ値です。</summary>
        public const double MinimumMeshSpacingMeters=MoonSurface.MinimumMeshSpacingMeters;
        /// <summary>SLDEM(局所の実測標高)を使う範囲の半幅とフェザー(m)。344x344 の格子(±10.15 km)の内側です。生成クレーターの大きさの分担(EarthToMoonMoonFrame)と同じ値です。</summary>
        public const double RegionalHalfMeters=EarthToMoonMoonFrame.RealHalfMeters,RegionalFeatherMeters=EarthToMoonMoonFrame.RealFeatherMeters;
        /// <summary>SLDEM が表せる最短の波長(m、格子の間隔の 2 倍)。SLDEM の範囲では、これより長い波の手続きの細部を足しません。</summary>
        public static double RegionalResolvedWavelengthMeters=>2*RadiusMeters*Math.PI/180/RegionalPixelsPerDegree;

        /// <summary>EarthToMoonSceneBuilder から、到着地点の SLDEM を設定します。</summary>
        /// <param name="regionalHeight">0N/0E の SLDEM 344x344 float32 メートル。</param>
        /// <param name="regionalDataHash">regionalHeight の sha256。</param>
        public void Configure(TextAsset regionalHeight,string regionalDataHash){
            this.m_RegionalHeight=regionalHeight;this.m_RegionalDataHash=regionalDataHash;this.m_Regional=null;
        }

        public PlanetCraterHeightProvider CreateHeights(IPlanetHeightProvider basis,out Func<PlanetDouble3,double> rockWeight){
            if(this.m_RegionalHeight==null||string.IsNullOrWhiteSpace(this.m_RegionalDataHash)){
                throw new InvalidOperationException("[EarthToMoon] 月の SLDEM の参照が不足しています。EarthToMoonSceneBuilder を実行してください。");
            }
            this.m_Regional??=this.m_RegionalHeight.GetData<float>().ToArray();
            PlanetCraterHeightProvider heights=CreateHeightSource(basis,this.m_Regional,this.m_RegionalDataHash,out PlanetLayeredHeightProvider grading);
            // 岩は重ね書きの層の岩を置く重み(地ならしでは 0)を使う。
            rockWeight=d=>grading.SampleHeightBlend(d.X,d.Y,d.Z).ScatterWeight;
            return heights;
        }

        /// <summary>
        /// 月面の高さの正本を組み立てます。basis は月全体の標高(pack。VG の向き)で、複数のスレッドから呼べること。
        /// 重ねる順: SLDEM(低周波の置き換え) → 細部・砂(月の共通の値とシード) → SLDEM の範囲で長い波を引く → 地ならし → 生成クレーター。
        /// </summary>
        /// <param name="regional">0N/0E の SLDEM(344×344、行は北から南、列は西から東の float32 メートル)。</param>
        /// <param name="grading">地ならしの層まで(クレーターを含まない)。岩を置く重みに使います。</param>
        public static PlanetCraterHeightProvider CreateHeightSource(IPlanetHeightProvider basis,float[] regional,string regionalDataHash,out PlanetLayeredHeightProvider grading){
            if(basis==null){throw new ArgumentNullException(nameof(basis));}
            if(regional==null||regional.Length!=RegionalSize*RegionalSize){throw new ArgumentException("SLDEMの寸法が不正です。");}
            if(string.IsNullOrWhiteSpace(regionalDataHash)){throw new ArgumentException("SLDEMの内容hashが必要です。");}
            double radius=RadiusMeters;
            double Regional(double east,double north){
                double column=(RegionalSize-1)*0.5+east/radius*180/Math.PI*RegionalPixelsPerDegree,row=(RegionalSize-1)*0.5-north/radius*180/Math.PI*RegionalPixelsPerDegree;
                column=Math.Clamp(column,0,RegionalSize-1);row=Math.Clamp(row,0,RegionalSize-1);
                int x0=(int)Math.Floor(column),y0=(int)Math.Floor(row),x1=Math.Min(x0+1,RegionalSize-1),y1=Math.Min(y0+1,RegionalSize-1);
                double u=column-x0,v=row-y0;
                double a=regional[y0*RegionalSize+x0]*(1-u)+regional[y0*RegionalSize+x1]*u;
                double b=regional[y1*RegionalSize+x0]*(1-u)+regional[y1*RegionalSize+x1]*u;
                return a*(1-v)+b*v;
            }
            // SLDEM は格子のほぼ全体(±9.5km)を使い、直径250m以上の実際のクレーターを凹みとして見せます(それより小さいものは生成クレーター)。
            var sldem=new PlanetLocalHeightOverride(radius,EarthToMoonMoonFrame.Up,EarthToMoonMoonFrame.East,
                RegionalHalfMeters,RegionalHalfMeters,RegionalFeatherMeters,Regional,20000,"sldem-grid344-ppd512-v1|"+regionalDataHash,false,RegionalResolvedWavelengthMeters);
            var measured=new PlanetLayeredHeightProvider(basis,sldem);
            // 細部と砂(月を描くデモで共通の手順と値)。砂の最短の波長は細部と同じ 2.6 mm(Moon デモほど足元へ寄らない)。
            var regolith=MoonHeightLayers.AddDetail(measured,MoonDefinition.MinimumWavelengthMeters,out _);
            var natural=new PlanetDetailBandSuppression(regolith,sldem);
            // 施設造成だけが最後に細部も平坦化します(基地の面は到着地点の実測標高)。
            var pad=new PlanetLocalHeightOverride(radius,EarthToMoonMoonFrame.Up,EarthToMoonMoonFrame.East,
                EarthToMoonMoonFrame.PadHalfEast,EarthToMoonMoonFrame.PadHalfNorth,EarthToMoonMoonFrame.PadFeather,
                (x,z)=>EarthToMoonRideModel.MoonAnchorElevation,20000,FormattableString.Invariant($"arrival-grade-v1|{EarthToMoonRideModel.MoonAnchorElevation:R}"),true);
            grading=new PlanetLayeredHeightProvider(natural,pad);
            // 平面座標の尺度は、シェーダーへ渡す到着地点の月面半径(EarthToMoonIslandShadingの_E2MoonUp.w)と同じです。
            double planeRadius=EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)+EarthToMoonRideModel.MoonAnchorElevation;
            // 生成クレーター(月全体の共通部品)。造成面の上では重み 0(shader の natural と同じ)。
            return PlanetCraterHeightProvider.Create(grading,EarthToMoonMoonFrame.CreateCraterField(),MinimumMeshSpacingMeters,
                d=>EarthToMoonMoonFrame.NaturalWeight(d,planeRadius));
        }
    }
}
