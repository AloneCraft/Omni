using Unity.Mathematics;
namespace Omni.Moon{
    /// <summary>
    /// 周回の経由点の既定値。周回の Timeline のアセット(<c>Timeline/MoonOrbitTour.playable</c>)を最初に作るときだけ使う(MoonSceneBuilder)。
    /// 再生で使う経路の正本は、アセットのキーフレームのクリップのキー(<see cref="MoonOrbitTour.Route"/>)。ここを変えても、作ったアセットは変わらない。
    /// 高度は地面から(低い区間)または月の平均半径から(高い区間)。
    /// </summary>
    public static class MoonTourDefaults{
        /// <summary>月の局所の座標(Y が北極、経度 0 が +X、東が +Z)での、月から太陽への単位方向。Moon の Scene の太陽(主光源)の前方向はこの逆(MoonSceneBuilder)。
        /// 北緯 約 16 度・東経 約 36 度が真昼の点。経路はこの昼側に置く(夜側を通ると画面が真っ暗になる)。</summary>
        public static readonly double3 SunTowardMoon=math.normalize(new double3(0.78,0.28,0.56));

        public static readonly MoonWaypoint[] Waypoints={
            new MoonWaypoint("Global view",0,15,0,5.0e6,0,90),
            new MoonWaypoint("High orbit",16,20,90,3.0e6,0,78),
            new MoonWaypoint("Oblique pass",34,-25,60,8.0e5,45,60),
            new MoonWaypoint("Southern highlands",52,-50,40,2.0e5,90,48),
            new MoonWaypoint("Tycho approach",70,-43.0,-11.0,3.0e4,20,40),
            new MoonWaypoint("Descent",88,-43.3,-11.4,2.0e3,20,25),
            new MoonWaypoint("Low flight",104,-43.3,-11.4,30,20,10),
            new MoonWaypoint("Ground",118,-43.28,-11.38,2.0,20,6),
            // 足元まで(目の高さ 10 cm → 1 cm)。緯度・経度は動かさない(経路の速さは高度と連動しないので、水平に動くと 1 cm では地面が流れ去る)。
            new MoonWaypoint("Close",126,-43.28,-11.38,0.1,20,12),
            new MoonWaypoint("Crawl",136,-43.28,-11.38,0.01,20,10),
            // 1 cm で 10 秒: 向きとピッチを変えて視差を見せる。水平は約 10 cm だけゆっくり進む(1 度 ≈ 30 km なので 3e-6 度)。
            new MoonWaypoint("Crawl look",146,-43.280003,-11.379997,0.01,60,25),
            // まっすぐ上がる(水平を動かさないまま 20 m まで)。そのあとの Climb は 20 m から始まるので、水平の速さが出てもメッシュの外へ出ない。
            new MoonWaypoint("Rise",154,-43.280003,-11.379997,20,60,35),
            new MoonWaypoint("Climb",170,0.67,23.47,5.0e3,45,45),
            new MoonWaypoint("Far orbit",190,40,70,1.5e6,0,70),
            new MoonWaypoint("Global view",210,10,60,5.0e6,0,90),
        };
    }
}
