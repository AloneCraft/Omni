namespace VirtualizedGeometry{
    /// <summary>
    /// 計測台（Development の MeshBench）だけが書く切替。旧い方式との比較と、kernel ごとの時間の切り分けに使う。
    /// 既定値のままなら、製品の動作は変わらない。利用者向けの API ではないので公開しない（InternalsVisibleTo の計測・テストのアセンブリだけが書く）。
    /// ソフトウェアラスタの試作（R6・R7）の pass と compute は、scripting define <c>OMNI_VG_PROTOTYPES</c> があるときだけ組み込まれる（<see cref="SoftwareRasterAvailable"/>）。
    /// </summary>
    internal static class VirtualGeometryMeasurement{
        /// <summary>細分化の方式を、Feature の設定（<see cref="VirtualGeometryRenderFeature.RefineMode"/>）より優先して上書きする。null なら Feature の設定。</summary>
        public static VirtualGeometryRefineMode? RefineModeOverride;
        /// <summary>最粗の段をまとめて処理する kernel を使わず、段ごとの dispatch にする（Chained のときの前後の比較）。</summary>
        public static bool DisableTopLevelRefine;
        /// <summary>HZB を従来の 1 段ずつの縮小で作る（4 段まとめる方式との比較）。</summary>
        public static bool HzbLegacy;
        /// <summary>可視 index のコピーを、全 cluster ぶんの group を起動する従来の方式で行う（一覧 + indirect dispatch の方式との比較）。</summary>
        public static bool CopyAllClusters;
        /// <summary>冪等な kernel を RepeatCount 回続けて dispatch し、増えた時間からその kernel の時間を求める（1 = RefineGroups、2 = CopyIndices、3 = ScanRows と FinalizeRows）。出力の cluster は変わらない。</summary>
        public static int RepeatKernel,RepeatCount=1;
        /// <summary>検証用: true の間に作る GPU page は、UV を詰めず float のまま(20 byte)にする。詰めた形との画像の比較に使う。</summary>
        public static bool ForceFloatUv;
        /// <summary>true(既定)なら、版 6 の streaming archive の page を、符号化したまま GPU の pool へ置く。false なら、復号して固定幅の頂点と index を別々の pool へ置く(比較用)。pool を作る時点の値が使われる。</summary>
        public static bool PackedGpuPool=true;
        /// <summary>true(既定)なら、独立な細分化の判定で、64 個の group を 1 つの chunk として、chunk の誤差の最大から細分化を望む group が無いと分かるものは、1 つずつ判定せずに戻る。false で全 group を判定する(比較用)。</summary>
        public static bool GroupChunkPrune=true;
        /// <summary>検証用: true の間に書く archive は、index を差分の形にしない(cluster 内の番号だけ)。差分の復号の時間の比較に使う。</summary>
        public static bool NoDeltaIndex;

        /// <summary>ソフトウェアラスタの試作が組み込まれているか（scripting define <c>OMNI_VG_PROTOTYPES</c>）。</summary>
#if OMNI_VG_PROTOTYPES
        public const bool SoftwareRasterAvailable=true;
#else
        public const bool SoftwareRasterAvailable=false;
#endif
        /// <summary>試作（R7）: 可視 index の小さい三角形を compute でソフトウェアラスタする pass を、不透明の段の最後に出す。画面には何も書かない。</summary>
        public static bool SoftwareRasterEnabled;
        /// <summary>試作（R7、Nanite 方式）: 1 = cluster 単位の group + 64 bit atomic、2 = 画素の消去だけ（消去の時間を引くため）。0 = 1 三角形 1 thread、32 bit の 2 pass。</summary>
        public static int SoftwareRasterClusterMode;
        /// <summary>ソフトウェアラスタが受け持つ三角形の画面上の大きさの上限（画素。bbox の縦横）。これより大きい三角形は飛ばす。</summary>
        public static int SoftwareRasterMaximumBox=32;
        /// <summary>true なら、ラスタの後に visibility buffer の resolve（R6）も出す（1 項目・1 instance だけ）。</summary>
        public static bool SoftwareRasterResolve;
        /// <summary>true にすると、次の frame で番号 buffer を読み戻す。</summary>
        public static bool SoftwareRasterCaptureRequested;
        /// <summary>直近の読み戻し: [0] ラスタした三角形、[1] 大きすぎて飛ばした三角形、[2] 番号を書いた画素の延べ数。</summary>
        public static readonly uint[] SoftwareRasterStatistics=new uint[4];
        public static uint[] SoftwareRasterColors,SoftwareRasterIds;
        public static int SoftwareRasterCoveredPixels,SoftwareRasterWidth,SoftwareRasterHeight;
        /// <summary>ソフトウェアラスタの pass の GPU 時間（ms）。組み込まれていないか、未取得なら NaN。</summary>
        public static double SoftwareRasterGpuMilliseconds=>VirtualGeometryDiagnostics.SoftwareRasterGpuMilliseconds;
    }
}
