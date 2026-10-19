using System;

namespace Omni.Moon{
    /// <summary>
    /// Moon デモの定数。月の大きさ、ストリーミングする層と階層、高さの量子化、VG の階層の上限、増幅(実データより細かい凸凹)の規則。
    /// 増幅の値は CosmicScale の月(CosmicMoonTerrain)と同じ規則(デモ間でコードを共有しないので、値だけ写した)。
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
        /// <summary>VG の階層の上限(1 quad ≈ 2.5 mm)と、目標の画素。</summary>
        public const int MaximumLevel=26;
        public const float TargetPixels=4f;
        /// <summary>実データの帯域より上の細部(増幅): 振幅(m)、Hurst 指数。遮断波長は焼いた階層の 2 quad。</summary>
        public const double DetailAmplitudeMeters=30,DetailHurst=0.87;
        /// <summary>砂の凸凹: 遮断波長(m)、その振幅(m)、Hurst 指数、最も短い波長(m)。</summary>
        public const double RegolithWavelengthMeters=1.0,RegolithAmplitudeMeters=0.05,RegolithHurst=0.8,MinimumWavelengthMeters=0.0026;
        public const uint DetailSeed=20261019u,RegolithSeed=71u;
        /// <summary>VG の Cell の pool と描画 slot(月の地形。EarthToMoon と同じ)。WebGPU では実行時に縮む。</summary>
        public const int PoolCapacity=3072,DrawSlots=2304;
        public const int FaceCount=6;

        /// <summary>
        /// 地面の POM(視差オクルージョンマッピング)。頂点が表せない細部を高さテクスチャ(<see cref="PomTextureSize"/> 画素、1 周期 <see cref="PomPeriodMeters"/> m)で足す。
        /// 深さ(最も高い所と最も深い所の差、m)、効く距離(開始〜終了、m。深さをこの間で 0 に落とす)、線形探索の最大層数(浅い視線ほど多く使う)、谷の暗さ(0〜1)。
        /// </summary>
        public const float PomDepthMeters=0.06f,PomFadeStartMeters=12f,PomFadeEndMeters=40f,PomCavity=0.5f;
        public const int PomSteps=128,PomTextureSize=1024;
        public const double PomPeriodMeters=2.048;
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
