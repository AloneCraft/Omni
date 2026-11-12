using System;

namespace Omni.Moon{
    /// <summary>
    /// Moon デモの定数。月の大きさ、ストリーミングする層と階層、高さの量子化、VG の階層の上限、増幅(実データより細かい凸凹)の規則。
    /// 増幅の値とシードは、月を描く全てのデモで共通の正本(<see cref="Omni.Demos.Bodies.BodySurfaceProfiles.Moon"/>)を参照する。
    /// </summary>
    public static class MoonDefinition{
        /// <summary>月の平均半径(m)。LOLA の基準半径。</summary>
        public const double RadiusMeters=1737400;
        /// <summary>高さの層の ID(<see cref="Omni.Streaming.StreamKey.Layer"/>)。</summary>
        public const uint HeightLayer=1;
        /// <summary>色の層の ID。Cell ごとの画像タイル(BC1)を届ける。</summary>
        public const uint AlbedoLayer=2;
        /// <summary>色の pack に焼く最大の階層。元の LROC(4096×2048、約 2.7 km/画素)は階層 3 で等倍(Cell 128 画素 = 約 21.3 km/8)になり、階層 4 は 2 倍に拡大した画素。これより深い Cell は階層 4 のタイルを拡大して使う。</summary>
        public const int AlbedoMaximumLevel=4;
        /// <summary>色の元画像(LROC 4096×2048)の 1 画素(m)。色のゆらぎ(VG の PlanetNoiseColorSource)はこれより細かい帯域だけに足す。</summary>
        public const double AlbedoSourceMeters=2*Math.PI*RadiusMeters/4096;
        /// <summary>色のタイル: Cell を表す画素の数(1 辺)、外周の余白、全体(4 の倍数)。</summary>
        public const int AlbedoSize=128,AlbedoBorder=2,AlbedoTileSize=132;
        /// <summary>GPU に置く色のタイルの slice の数。</summary>
        public const int TileCacheSlices=768;
        /// <summary>pack に焼く最大の階層。階層 L の1 quad の弧長は R·(π/2)·2^-L/64(L4 で約 2.7 km)。元の LOLA(1.9 km/画素)に合わせた値で、これより細かい階層は増幅ノイズで作る。</summary>
        public const int PackMaximumLevel=4;
        /// <summary>高さの量子化の刻み(m)。int16 で ±16.4 km を表せる(月の高低差は約 20 km)。全 pack で共通。</summary>
        public const float HeightStepMeters=0.5f;
        /// <summary>月の標高の絶対値の上界(m)。</summary>
        public const double HeightMaximumMeters=11000;
        /// <summary>VG の階層の上限(L30 の 1 quad ≈ 0.04 mm。目の高さ 1 cm の 1 画素が約 0.0145 mm なので、L29〜L30 が要る。POM の座標系は階層 30 まで: <c>MoonPomMapping.TryCell</c>)と、目標の画素(1 quad の画面上の大きさがこれを超えると分割する)。</summary>
        public const int MaximumLevel=30;
        public const float TargetPixels=4f;
        /// <summary>カメラのアンチエイリアスの既定(none / fxaa / smaa)。他のデモと同じ SMAA。Web 版は URL の moon-aa で替えられる。</summary>
        public const string DefaultAntialiasing="smaa";
        /// <summary>
        /// 0 にすると、全ての Cell が原点を地表の高さまで持ち上げる(<see cref="VirtualGeometry.World.PlanetHeightTerrainSource.HeightShiftThreshold"/>)。目の高さ 1 cm(1 画素 0.0145 mm)では、
        /// 持ち上げない Cell の頂点の float の刻み 0.03〜0.06 mm が、画素の 2〜4 倍のちらつきになるため。
        /// </summary>
        public const float HeightShiftThresholdMeters=0f;
        /// <summary>この高度(m)より低い区間は、細かい Cell が追いつくまで周回の進みを遅くする(<see cref="MoonTourMath.PaceRate"/>)。</summary>
        public const double RefinementPaceAltitudeMeters=30;
        /// <summary>
        /// 実データの帯域より上の細部(増幅): 振幅(m)、Hurst 指数。遮断波長は焼いた階層の 2 quad。
        /// 細部・砂の値とシードは、月を描く全てのデモで共通の正本(<see cref="Omni.Demos.Bodies.BodySurfaceProfiles.Moon"/>)から読む。
        /// </summary>
        public static double DetailAmplitudeMeters=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.DetailAmplitudeMeters;
        public static double DetailHurst=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.DetailHurst;
        /// <summary>砂の凸凹: 遮断波長(m)、その振幅(m)、Hurst 指数。</summary>
        public static double RegolithWavelengthMeters=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithWavelengthMeters;
        public static double RegolithAmplitudeMeters=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithAmplitudeMeters;
        public static double RegolithHurst=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithHurst;
        /// <summary>細部の最も短い波長(m)。描く細かさの品質の値(デモごと)。</summary>
        public const double MinimumWavelengthMeters=0.0026;
        /// <summary>
        /// 砂の層だけの最短の波長(30 µm、16 octave。最後の octave が 30.5 µm、振幅 0.012 mm)。目の高さ 1 cm の 1 画素は 14.5 µm で、2 画素より細かい波長は見えないので、ここまで要る。
        /// 末尾に足すだけなので、既存の octave の値(波長 3.9 mm まで)は変わらない。細部の層(<see cref="MinimumWavelengthMeters"/>)は 2.6 mm のまま(mm 以下の振幅が 0.01 mm 以下で効かない)。
        /// </summary>
        public const double RegolithMinimumWavelengthMeters=3.0e-5;
        public static uint DetailSeed=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.DetailSeed;
        public static uint RegolithSeed=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithSeed;
        /// <summary>生成クレーターの分布(月の共通の値。VG の PlanetCraterField。EarthToMoon・SolarSystem と同じ)。</summary>
        public static global::VirtualGeometry.World.PlanetCraterSettings CraterSettings{get{
            var c=Omni.Demos.Bodies.BodySurfaceProfiles.Moon.Craters;
            return new global::VirtualGeometry.World.PlanetCraterSettings(c.Seed,c.Levels,c.SmallestDiameterMeters,c.EquilibriumLimitMeters);
        }}
        /// <summary>クレーターの凹みを入れる最も細かいメッシュの間隔(m)。間隔0の問い合わせ(接地)に使う。最も小さいクレーター(直径0.5m)も凹ませる細かさ。</summary>
        public const double CraterMinimumSpacingMeters=0.05;
        /// <summary>VG の Cell の pool と描画 slot(月の地形。EarthToMoon と同じ)。WebGPU では実行時に縮む。</summary>
        public const int PoolCapacity=3072,DrawSlots=2304;
        public const int FaceCount=6;

        /// <summary>
        /// 地面の POM(視差オクルージョンマッピング)。頂点が表せない細部を高さテクスチャ(<see cref="PomTextureSize"/> 画素、1 周期 <see cref="PomPeriodMeters"/> m)で足す。
        /// 深さ(最も高い所と最も深い所の差、m)、効く距離(開始〜終了、m。深さをこの間で 0 に落とす)、線形探索の最大層数(浅い視線ほど多く使う)、谷の暗さ(0〜1)。
        /// 深さ 3 cm は、アポロ 11 の足跡写真(NASA AS11-40-5878、目の高さ約 1.5 m で見下ろす)の土の部分の輝度のばらつき 0.25〜0.27・暗い画素 6〜7% に、
        /// 目の高さ 1.7 m の見下ろし(look60・down85)を合わせた値(6 cm では 0.39・17%、3 cm で 0.26・7%、2 cm で 0.22・4%。Editor、2026-10-23)。
        /// </summary>
        /// <summary>粗層の LOD の下限(ミップ 1 段 = 2 倍ぼかす)。粗層の mm 級の高さを均す。1.7 m の見下ろしで、基準に対して輝度のばらつき 0.24・暗い画素 6%(下限 0 で 0.26・7%)。</summary>
        public const float PomMinimumLod=2f;
        public const float PomDepthMeters=0.03f,PomFadeStartMeters=12f,PomFadeEndMeters=40f,PomCavity=0.5f;
        public const int PomSteps=128,PomTextureSize=1024;
        /// <summary>
        /// メッシュより細かい凹凸(形と同じ関数の、メッシュが落とした octave を画素の法線へ足す)で、評価する octave の重みの下限。
        /// 0.12 は波長 8 quad の octave(頂点の法線の弱めを補う分、重み約 0.1)を省く値。
        /// </summary>
        public const float DetailMinimumWeight=0.12f;
        /// <summary>
        /// POM の高さ場に足す、メッシュが落とした帯域のうち、評価する octave の振幅の下限を、画素の大きさ(地上の長さ)の倍率で。これ未満は視差として見えないので省く(陰影の法線には残る)。
        /// 視差は高さ ÷ tan(視線の仰角) に拡大される(仰角 5° で約 11 倍)ので、画素の 5% の高さでも浅い視線では 0.5 画素ずれる。
        /// (絶対値 0.5 mm にしていたころは、目の高さ 1 cm で追加した octave(振幅 0.012〜0.06 mm)が全て落ちた。)
        /// </summary>
        public const float PomResidualMinimumAmplitudePixels=0.05f;
        /// <summary>POM の変位に入れる帯域の最短の波長: 画素の大きさをこの倍率にして、その 2〜4 倍の波長で消す(4 なら画素の 8〜16 倍)。細かい変位は視差のずらしが画素ごとにばらつき筋になる。</summary>
        public const float PomResidualPixelScale=1f;
        public const double PomPeriodMeters=2.048;
        /// <summary>
        /// 粗層の高さテクスチャ(0〜1)の、実寸の山谷の差(m、<c>MoonPomHeightBuilder</c> が報告する peak-to-pit)。ディスプレースメントでは、この実寸で頂点を動かす
        /// (POM は深さ <see cref="PomDepthMeters"/> に縮めて凹ませる)。テクスチャを作り直したら合わせる。
        /// </summary>
        public const double PomPhysicalRangeMeters=0.0876;
        /// <summary>
        /// true で、粗層を POM でなく Cell の頂点の本物の高さにし、POM(細層・微層・自己影・谷の暗さ)は使わない(既定)。4 px の Cell では、POM を外しても見た目はほぼ同じで(1.7 m・1 cm の見下ろし)、
        /// 描画が約 30% 軽く、浅い視線の筋・輪の原因も消える(Docs/Plans/MoonDesign.md の「ディスプレースメントの実験」)。URL の moon-displace=0 / moon-pom=1、起動引数の -moonPomOnly(従来の POM のみ)/ -moonPomWithDisplacement(変位と POM)で替えられる。
        /// </summary>
        public const bool DisplacementDefault=true;
        /// <summary>ディスプレースメントの山谷の差(m)。POM と同じ 3 cm に揃えた値(実寸 <see cref="PomPhysicalRangeMeters"/> では、1.7 m でコントラストが強すぎ、5 cm で小石の縁が目の高さに近くなる)。</summary>
        public const double DisplacementRangeMeters=0.03;
        /// <summary>POM の座標(等角の立体射影、<see cref="MoonPomMapping"/>)の基準点。縮尺が <see cref="PomPeriodMeters"/> に合うのはここで、足元を見る着地点(周回の Ground)に置く。</summary>
        public const double PomChartLatitudeDegrees=-43.28,PomChartLongitudeDegrees=-11.38;
        /// <summary>
        /// 細層・微層(目の高さ 1 cm、1 画素 0.0145 mm で、粗層の 2 mm/テクセルが 130 倍に拡大されてぼけるのを補う)。周期は粗層(<see cref="PomPeriodMeters"/>)の整数分の 1
        /// (1/32 = 64 mm、1/512 = 4 mm)なので、座標は粗層の位相(double で wrap)に整数倍率を掛けて作れて、位相の桁落ちは粗層と同じ。
        /// 深さ(m): 細層の最深部、微層の最深部(shader の面から凹む量)。テクセルは細層 62.5 µm、微層 7.8 µm。
        /// </summary>
        public const double PomFinePeriodMeters=PomPeriodMeters/32.0,PomMicroPeriodMeters=PomPeriodMeters/512.0;
        public const int PomFineScale=32,PomMicroScale=512,PomFineTextureSize=1024,PomMicroTextureSize=512;
        /// 深さは、アポロ 11 の足跡写真の輝度のばらつき(0.25〜0.27)・暗い画素(6〜7%)に、目の高さ 1 cm・5 cm の見下ろしを合わせた値(細層 2 mm・微層 0.4 mm では 0.34・15% で、画素単位の黒い斑点が出た。
        /// 細層 1 mm・微層 0.1 mm で 1 cm: 0.28・10%、5 cm: 0.26・8%。Editor、2026-10-23)。
        public const float PomFineDepthMeters=0.001f,PomMicroDepthMeters=0.0001f;
        /// <summary>
        /// 細層・微層の効く目からの距離(m、開始〜終了で 0 へ落とす)。特徴(細層のクレーターの直径 4〜20 mm、微層の粒 0.2〜1 mm)が 1〜2 画素(≈ 距離 × 0.00145 × 1〜2)より小さくなる距離で消す。
        /// 粗層(12〜40 m)と違い、遠くで平均の凹み(深さ × 0.38)が残らないように、層ごとに 0 へ落とす。
        /// </summary>
        public const float PomFineFadeStartMeters=0.8f,PomFineFadeEndMeters=2.5f,PomMicroFadeStartMeters=0.05f,PomMicroFadeEndMeters=0.2f;
        /// <summary>細層・微層を追跡する層数(粗層の命中点の先を、浅い視線でも最大でこの層数で刻む)。</summary>
        public const int PomFineSteps=16;
        public const string PomFineHeightResource="MoonPomHeightFine",PomMicroHeightResource="MoonPomHeightMicro";

        /// <summary>高さテクスチャ(RHalf、<see cref="PomTextureSize"/> 画素の正方形、ミップ全段つきの生のバイト列。MoonPomHeightBuilder が作る)の Resources の名前。無ければ POM は無効。</summary>
        public const string PomHeightResource="MoonPomHeight";

        public static string AlbedoPackName(int face){
            if(face<0||face>=FaceCount){throw new ArgumentOutOfRangeException(nameof(face));}
            return "moon-albedo-f"+face+".otp";
        }

        public static string HeightPackName(int face){
            if(face<0||face>=FaceCount){throw new ArgumentOutOfRangeException(nameof(face));}
            return "moon-height-f"+face+".otp";
        }

        /// <summary>階層 level の1 quad の弧長(m)。</summary>
        public static double QuadArcMeters(int level)=>Math.PI*0.5*RadiusMeters*Math.Pow(2.0,-level)/64.0;

        /// <summary>出典の表示(HUD と Docs)。</summary>
        public const string Credits="Height: NASA LRO LOLA. Color: NASA LRO LROC (public domain).";
    }
}
