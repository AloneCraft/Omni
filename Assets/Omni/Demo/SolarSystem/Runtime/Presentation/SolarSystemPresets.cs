using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    public enum SolarPresetKind{
        /// <summary>天体のまわりの配置（太陽を背にした位相角と仰角）。</summary>
        Orbit,
        /// <summary>ある天体（観測者）の近くから、別の天体を狭い視野で追って見る（地球から見た会合・通過・環の面の横切り）。</summary>
        LookFrom,
        /// <summary>惑星系の遠景（惑星と衛星の軌道全体）。</summary>
        SystemOverview,
        /// <summary>地球から海王星まで、惑星のまわりを回りながら離れていき、最後は太陽の上空から全体を見下ろす（<see cref="SolarSystemPullBack"/>）。</summary>
        PullBack,
        /// <summary>天体の表面の画像の 1 テクセルが画面の 1 画素を超えて拡大されない高さまで降りる（<see cref="SolarSystemApproach"/>）。Body が対象。</summary>
        Approach,
        /// <summary>
        /// 太陽の上空から領域を見下ろす（小惑星帯とトロヤ群、カイパーベルト）。<see cref="SolarPreset.DistanceInRadii"/> は太陽からの距離（天文単位）、
        /// PhaseDegrees は地球の方向からの方位角、ElevationDegrees は黄道面からの仰角、FovDegrees は縦の視野角（0 なら既定）。
        /// </summary>
        Region,
    }

    /// <summary>
    /// 名場面 1 件。時刻（UTC）・時間倍率・カメラの配置を決めます。文言は文言表の preset.&lt;Id&gt;.name / preset.&lt;Id&gt;.text。
    /// 日時は暦から探した最大の時刻（Tools/SolarSystemOffline の events）で、PresetValidity テストが暦で確かめます。
    /// </summary>
    public sealed class SolarPreset{
        public string Id{get;}
        public SolarPresetKind Kind{get;}
        public DateTime EpochUtc{get;}
        /// <summary>1 秒あたりのシミュレーション秒（0 で停止）。</summary>
        public double TimeScale{get;}
        /// <summary>Orbit: 対象の天体、LookFrom: 観測者の天体、SystemOverview: 惑星。</summary>
        public SolarBody Body{get;}
        /// <summary>LookFrom の見る先。</summary>
        public SolarBody Target{get;}
        public double DistanceInRadii{get;}
        public double PhaseDegrees{get;}
        public double ElevationDegrees{get;}
        /// <summary>0 以外なら縦の視野角（度）。LookFrom は 0.05〜1°。</summary>
        public double FovDegrees{get;}

        public SolarPreset(string id,SolarPresetKind kind,DateTime epochUtc,double timeScale,SolarBody body,SolarBody target,
            double distanceInRadii,double phaseDegrees,double elevationDegrees,double fovDegrees){
            this.Id=id;this.Kind=kind;this.EpochUtc=epochUtc;this.TimeScale=timeScale;this.Body=body;this.Target=target;
            this.DistanceInRadii=distanceInRadii;this.PhaseDegrees=phaseDegrees;this.ElevationDegrees=elevationDegrees;this.FovDegrees=fovDegrees;
        }

        public string NameId=>"preset."+this.Id+".name";
        public string TextId=>"preset."+this.Id+".text";
    }

    /// <summary>名場面の一覧。起動引数・URL クエリ solar-preset=&lt;Id&gt; で始めの 1 件を選べます。</summary>
    public static class SolarSystemPresets{
        public const string PresetArgument="solar-preset=";
        public const string TourArgument="solar-tour=";

        private static DateTime Utc(int y,int mo,int d,int h=0,int mi=0)=>new DateTime(y,mo,d,h,mi,0,DateTimeKind.Utc);

        public static IReadOnlyList<SolarPreset> All{get;}=Build();

        private static SolarPreset[] Build(){
            var none=SolarBody.Sun;
            return new[]{
                // 2027-08-02 10:07 UTC に皆既日食の最大。地球の昼面を月の影が横切る（1 秒 = 1 分）。
                new SolarPreset("Eclipse2027",SolarPresetKind.Orbit,Utc(2027,8,2,9,10),60,SolarBody.Earth,none,3,0,0,0),
                // 2028-12-31 16:52 UTC に皆既月食の最大。月が地球の本影に入り、赤銅色になる。
                new SolarPreset("LunarEclipse2028",SolarPresetKind.Orbit,Utc(2028,12,31,15,0),60,SolarBody.Moon,none,3,0,0,0),
                // 2026-10-03 21:22 UTC 前後にイオの影が木星の円盤の中心近くを通る。
                new SolarPreset("IoShadow2026",SolarPresetKind.Orbit,Utc(2026,10,3,19,40),60,SolarBody.Jupiter,none,2,0,0,0),
                // 環が大きく開いた 2017-10-15 の土星（南半球に環の影）。
                new SolarPreset("SaturnRings2017",SolarPresetKind.Orbit,Utc(2017,10,15),0,SolarBody.Saturn,none,6,30,-20,0),
                // 2025-03-23 に地球が土星の環の面を横切り、環が真横になる（地球から視野 0.05° で見る）。
                new SolarPreset("RingCrossing2025",SolarPresetKind.LookFrom,Utc(2025,3,23,6,0),0,SolarBody.Earth,SolarBody.Saturn,1.5,0,0,0.05),
                // 2020-12-22 04:33 UTC に木星と土星が地球から 0.1° まで近づく（視野 0.3°）。
                new SolarPreset("Conjunction2020",SolarPresetKind.LookFrom,Utc(2020,12,22,4,33),0,SolarBody.Earth,SolarBody.Jupiter,1.5,0,0,0.3),
                // 2003-08-27 09:55 UTC 前後に火星が地球に 5580 万 km まで近づく（視野 0.1°）。
                new SolarPreset("MarsApproach2003",SolarPresetKind.LookFrom,Utc(2003,8,27,9,55),0,SolarBody.Earth,SolarBody.Mars,1.5,0,0,0.1),
                // 2012-06-06 01:29 UTC 前後に金星が太陽面を通過する（視野 1°、1 秒 = 1 分）。
                new SolarPreset("VenusTransit2012",SolarPresetKind.LookFrom,Utc(2012,6,6,0,50),60,SolarBody.Earth,SolarBody.Sun,1.5,0,0,1.0),
                // 木星系・土星系（1 秒 = 10 分: 木星の自転 9.9 時間が約 1 分、イオの公転 1.77 日が約 4 分）、地球と月（1 秒 = 1 時間: 地球の自転が 24 秒、月の公転が 11 分）の遠景。1 日/秒だと地球の自転（360.9856°/日）が画面の更新と重なって止まって見えるので使わない。
                new SolarPreset("JupiterSystem",SolarPresetKind.SystemOverview,SolarSystemShots.DefaultEpochUtc,600,SolarBody.Jupiter,none,0,0,0,0),
                new SolarPreset("SaturnSystem",SolarPresetKind.SystemOverview,SolarSystemShots.DefaultEpochUtc,600,SolarBody.Saturn,none,0,0,0,0),
                new SolarPreset("EarthMoonSystem",SolarPresetKind.SystemOverview,SolarSystemShots.DefaultEpochUtc,3600,SolarBody.Earth,none,0,0,0,0),
                // 地球から海王星まで惑星のまわりを回りながら離れ、太陽の約 100 au 上空から小惑星帯とカイパーベルトを見下ろす（1 秒 = 1 時間、約 66 秒）。
                new SolarPreset("PullBack",SolarPresetKind.PullBack,SolarSystemShots.DefaultEpochUtc,3600,SolarBody.Earth,none,0,0,0,0),
                // 高解像度の表面の画像を使う天体へ、画像の 1 テクセルが画面の 1 画素に等しくなる高さまで降りる（実時間の倍率、約 16 秒）。
                // 太陽の上空から、小惑星帯・木星のトロヤ群（木星の軌道まで）と、カイパーベルト・冥王星の軌道を見下ろす（1 秒 = 1 か月、1 年）。
                new SolarPreset("AsteroidBelt",SolarPresetKind.Region,SolarSystemShots.DefaultEpochUtc,2629800,SolarBody.Sun,none,11,0,64,55),
                new SolarPreset("KuiperBelt",SolarPresetKind.Region,SolarSystemShots.DefaultEpochUtc,31557600,SolarBody.Sun,none,110,0,62,55),
                // 冥王星とカロン（冥王星の自転 6.39 日が約 2.5 分、1 秒 = 1 時間）。
                new SolarPreset("PlutoSystem",SolarPresetKind.SystemOverview,SolarSystemShots.DefaultEpochUtc,3600,SolarBody.Pluto,none,0,0,0,0),
                new SolarPreset("ApproachMars",SolarPresetKind.Approach,SolarSystemShots.DefaultEpochUtc,1,SolarBody.Mars,none,0,0,0,0),
                new SolarPreset("ApproachGanymede",SolarPresetKind.Approach,SolarSystemShots.DefaultEpochUtc,1,SolarBody.Ganymede,none,0,0,0,0),
            };
        }

        public static SolarPreset Find(string id){
            foreach(SolarPreset preset in All){if(string.Equals(preset.Id,id,StringComparison.OrdinalIgnoreCase)){return preset;}}
            return null;
        }
    }
}
