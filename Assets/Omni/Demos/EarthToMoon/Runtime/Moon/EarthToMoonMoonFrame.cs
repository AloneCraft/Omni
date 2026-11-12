using System;
using Omni.Demos.Bodies;
using Omni.Moon;
using global::VirtualGeometry.World;

namespace Omni.EarthToMoon{
    /// <summary>
    /// 月面の到着地点を原点とする平面座標(東・北)と、その上の EarthToMoon の決まり(造成面・実データ SLDEM の範囲)。
    /// 平面座標は shader の E2LunarCraterPlane と同じ式(月の中心から見た方向 × 到着地点の月面半径)で、近景の層(足跡・轍・小石)と造成面の重みに使う。
    /// 生成クレーターは月全体の共通部品(VG の PlanetCraterField。Moon・SolarSystem と同じ値)。ここでは造成面の重みと置かない範囲だけを決める。
    /// 月のローカル座標は VG の向き(+X が経度0・緯度0の到着地点、+Z が東経90度、+Y が北極。Moon デモのパックと同じ)。
    /// </summary>
    public static class EarthToMoonMoonFrame{
        /// <summary>月面座標の軸(月のローカル座標)。上は到着地点(0N/0E)、東は東経90度の向き、北は北極の向き。</summary>
        public static readonly PlanetDouble3 Up=new PlanetDouble3(1,0,0),East=new PlanetDouble3(0,0,1),North=new PlanetDouble3(0,1,0);
        /// <summary>平面座標を使う範囲(m)。</summary>
        public const double PlaneExtent=60000;
        /// <summary>方向のうち、到着地点の側だけで平面座標を使う(約8度、243km以内)。</summary>
        private const double MinimumUpDot=0.99;
        /// <summary>造成面(到着施設のパッド)の半幅(東・北)とフェザー(m)。shader の E2_LUNAR_PAD_* と同じ。</summary>
        public const double PadHalfEast=55,PadHalfNorth=45,PadFeather=20;
        /// <summary>実データ(SLDEM)の範囲の半幅とフェザー(m)。</summary>
        public const double RealHalfMeters=9500,RealFeatherMeters=1500;
        /// <summary>実データで分かる直径(m、SLDEM の約4画素)。実データの範囲には、この直径以上の生成クレーターを置かない。</summary>
        public const double RealCutoffDiameter=250;
        /// <summary>到着施設の周り(m)。直径32m以上のクレーターは、影響半径(2r)+この距離より施設に近い所に置かない(実際の着陸地点も大きなクレーターを避ける)。</summary>
        public const double FacilityClearMeters=100,FacilityClearDiameter=32;

        /// <summary>月のローカル方向から、平面座標(到着地点を原点とする東・北、m)を求める。範囲外なら false。</summary>
        public static bool TryGetPlane(PlanetDouble3 direction,double planeRadius,out double east,out double north){
            east=0;north=0;
            double length=direction.Length;
            if(!double.IsFinite(length)||length<=0){throw new ArgumentOutOfRangeException(nameof(direction));}
            double up=PlanetDouble3.Dot(direction,Up)/length;
            if(up<MinimumUpDot){return false;}
            east=planeRadius*PlanetDouble3.Dot(direction,East)/length;
            north=planeRadius*PlanetDouble3.Dot(direction,North)/length;
            if(Math.Abs(east)>PlaneExtent||Math.Abs(north)>PlaneExtent){return false;}
            return true;
        }

        /// <summary>矩形の内側で1、外側で0になる重み(shader の E2LunarRectWeight と同じ)。</summary>
        public static double RectWeight(double east,double north,double halfEast,double halfNorth,double feather){
            double t=Math.Clamp(Math.Min(halfEast-Math.Abs(east),halfNorth-Math.Abs(north))/feather,0.0,1.0);
            return t*t*(3.0-2.0*t);
        }

        /// <summary>生成クレーターの重み(造成面の上で0、shader の natural と同じ)。</summary>
        public static double NaturalWeight(PlanetDouble3 direction,double planeRadius){
            if(!TryGetPlane(direction,planeRadius,out double east,out double north)){return 1;}
            return 1.0-RectWeight(east,north,PadHalfEast,PadHalfNorth,PadFeather);
        }

        /// <summary>
        /// 月の生成クレーター(共通の値 BodySurfaceProfiles.Moon.Craters)に、EarthToMoon の置かない範囲を付けた場。
        /// 実データの範囲(矩形 ±(半幅 − フェザー/2) を覆う円)では実データで分かる大きさを置かず、到着施設の周りには大きなものを置かない。
        /// </summary>
        public static PlanetCraterField CreateCraterField(){
            double half=RealHalfMeters-0.5*RealFeatherMeters;
            return new PlanetCraterField(MoonDefinition.RadiusMeters,MoonCraterSettings,new[]{
                new PlanetCraterKeepOut(Up,half*Math.Sqrt(2),RealCutoffDiameter,true),
                new PlanetCraterKeepOut(Up,FacilityClearMeters,FacilityClearDiameter,true),
            });
        }

        /// <summary>月の共通の値のクレーターの分布(VG の値)。</summary>
        public static PlanetCraterSettings MoonCraterSettings{get{
            BodyCraterDistribution c=BodySurfaceProfiles.Moon.Craters;
            return new PlanetCraterSettings(c.Seed,c.Levels,c.SmallestDiameterMeters,c.EquilibriumLimitMeters);
        }}
    }
}
