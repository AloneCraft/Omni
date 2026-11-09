using UnityEngine;
using UnityEngine.Rendering;
namespace VirtualizedGeometry{
    /// <summary>明示的に有効化した直前frameのmarker値。未取得のGPU時間はNaNとする。</summary>
    public static class VirtualGeometryDiagnostics{
        private static ProfilingSampler hzb,select,selectReset,draw,hzbDeferred,selectDeferred,drawDeferred,softwareRaster;private static bool enabled;
        internal static ProfilingSampler Hzb=>hzb??=Create("VG HZB");
        internal static ProfilingSampler Select=>select??=Create("VG Select");
        internal static ProfilingSampler SelectReset=>selectReset??=Create("VG Select Reset");
        internal static ProfilingSampler Draw=>draw??=Create("VG Draw");
        // 2 パスの遮蔽の 2 パス目(1 パス目の描画を含む深度から作る HZB、見えるかの判定、見えた cluster の描画)。
        internal static ProfilingSampler HzbDeferred=>hzbDeferred??=Create("VG HZB (second)");
        internal static ProfilingSampler SelectDeferred=>selectDeferred??=Create("VG Select (second)");
        internal static ProfilingSampler DrawDeferred=>drawDeferred??=Create("VG Draw (second)");
        internal static ProfilingSampler SoftwareRaster=>softwareRaster??=Create("VG SoftRaster");
        private static ProfilingSampler Create(string name){var sampler=new ProfilingSampler(name);sampler.enableRecording=enabled;return sampler;}
        /// <summary>直近のcameraで出した描画の項目数(供給元のdraw数の合計)。</summary>
        public static int LastDrawItems;
        /// <summary>直近の camera の記録の状況(Player の受入の確認用)。</summary>
        public static string LastRecordInfo="";
        /// <summary>直近の土星opt-in graphの選択記録数と、同じcutを消費したprepass/forward項目数。</summary>
        public static int LastPairedSelections,LastPairedPrepassDraws,LastPairedForwardDraws;
        // 明示的な撮影要求だけが使う永続RT。RenderGraph解放後のglobal textureを読み戻さない。
        internal static Camera MotionEvidenceCamera;
        internal static RTHandle MotionEvidenceTarget;
        internal static int LastPairedMotionDraws;
        /// <summary>直近の主光源の影で、描いた cascade の数、選択した項目の数、描画の項目の数。0 のままなら、影の pass が何も描いていない。</summary>
        public static int LastShadowCascades,LastShadowSelectItems,LastShadowDrawItems;
        /// <summary>影の段が最後に記録を打ち切った理由(記録できたときは空)。</summary>
        public static string LastShadowSkipReason="";
        /// <summary>影の描画 pass(raster)が実行された回数と、描いた draw の数(診断)。</summary>
        public static int ShadowBatchesExecuted,ShadowDrawsExecuted;
        /// <summary>計測用: 最粗の段をまとめて処理する kernel を使わず、段ごとの dispatch にする(前後の比較)。</summary>
        public static bool DisableTopLevelRefine;
        /// <summary>試作: group ごとに独立に細分化を判定する(Nanite と同じ方式。ヒステリシスなし、段ごとの dispatch なし)。streaming の整合は未対応なので、全 page 常駐のときだけ使う。</summary>
        public static bool IndependentCut=true;
        /// <summary>試作: 独立な判定にもヒステリシス(group 自身の前フレームの状態で閾値を ±10%)を使う。変換器が親の誤差を子の 1.25 倍以上にした asset だけで整合する。</summary>
        public static bool IndependentHysteresis=true;
        public static bool Enabled{get=>enabled;set{enabled=value;if(hzb!=null){hzb.enableRecording=value;}if(select!=null){select.enableRecording=value;}if(selectReset!=null){selectReset.enableRecording=value;}if(draw!=null){draw.enableRecording=value;}if(hzbDeferred!=null){hzbDeferred.enableRecording=value;}if(selectDeferred!=null){selectDeferred.enableRecording=value;}if(drawDeferred!=null){drawDeferred.enableRecording=value;}if(softwareRaster!=null){softwareRaster.enableRecording=value;}}}
        /// <summary>HZB生成・cull・描画のpassごとのGPU時間(ms)。未取得はNaN。passが複数ある描画では直近の値。</summary>
        public static double HzbGpuMilliseconds=>PassGpu(hzb);
        public static double SelectGpuMilliseconds=>PassGpu(select);
        /// <summary>階層選択の前に、material・node・page ごとの状態を 0 に戻す pass のGPU時間(ms)。</summary>
        public static double SelectResetGpuMilliseconds=>PassGpu(selectReset);
        public static double DrawGpuMilliseconds=>PassGpu(draw);
        public static double HzbDeferredGpuMilliseconds=>PassGpu(hzbDeferred);
        public static double SelectDeferredGpuMilliseconds=>PassGpu(selectDeferred);
        public static double DrawDeferredGpuMilliseconds=>PassGpu(drawDeferred);
        // 試作(R7): 可視 index の小さい三角形を compute でソフトウェアラスタする pass。計測専用で、描画には使わない(既定は無効)。
        /// <summary>true なら、HZB を従来の 1 段ずつの縮小で作る(4 段まとめる新方式との比較用。既定は false)。</summary>
        public static bool HzbLegacy;
        /// <summary>true なら、可視 index のコピーを従来の「全 cluster ぶんの group を起動する」方式で行う(一覧 + indirect dispatch の新方式との比較用。既定は false)。</summary>
        public static bool CopyAllClusters;
        /// <summary>計測専用: 冪等な kernel を RepeatCount 回続けて dispatch し、増えた時間からその kernel の時間を求める(1 = RefineGroups、2 = CopyIndices、3 = ScanRows と FinalizeRows)。出力の cluster は変わらない。</summary>
        public static int RepeatKernel,RepeatCount=1;
        public static bool SoftwareRasterEnabled;
        /// <summary>検証用: true の間に作る GPU page は、UV を詰めず float のまま(20 byte)にする。詰めた形との画像の比較に使う。</summary>
        public static bool ForceFloatUv;
        /// <summary>true(既定)なら、版 6 の streaming archive の page を、符号化したまま GPU の pool へ置く。false なら、復号して固定幅の頂点と index を別々の pool へ置く(比較用)。pool を作る時点の値が使われる。</summary>
        public static bool PackedGpuPool=true;
        /// <summary>true(既定)なら、独立な細分化の判定で、64 個の group を 1 つの chunk として、chunk の誤差の最大から細分化を望む group が無いと分かるものは、1 つずつ判定せずに戻る。false で全 group を判定する(比較用)。</summary>
        public static bool GroupChunkPrune=true;
        /// <summary>検証用: true の間に書く archive は、index を差分の形にしない(cluster 内の番号だけ)。差分の復号の時間の比較に使う。</summary>
        public static bool NoDeltaIndex;
        /// <summary>計測専用(R7、Nanite 方式): 1 = cluster 単位の group + 64 bit atomic のソフトウェアラスタ、2 = 画素の消去だけ(消去の時間を引くため)。0 なら従来の試作(1 三角形 1 thread、32 bit の 2 pass)。</summary>
        public static int SoftwareRasterClusterMode;
        /// <summary>計測専用: ソフトウェアラスタが受け持つ三角形の画面上の大きさの上限(画素。bbox の縦横)。これより大きい三角形は飛ばす(本来はハードウェアで描く)。</summary>
        public static int SoftwareRasterMaximumBox=32;
        /// <summary>true なら、ラスタの後に visibility buffer の resolve(三角形番号から重心座標と法線で陰影を付ける。1 項目・1 instance だけ)も出す(R6 の計測)。</summary>
        public static bool SoftwareRasterResolve;
        public static uint[] SoftwareRasterColors;
        public static double SoftwareRasterGpuMilliseconds=>PassGpu(softwareRaster);
        /// <summary>直近の読み戻し: [0] ラスタした三角形(深度と番号の 2 pass の合計)、[1] 大きすぎて飛ばした三角形、[2] 番号を書いた画素の延べ数。</summary>
        public static readonly uint[] SoftwareRasterStatistics=new uint[4];
        /// <summary>true にすると、次の frame で番号 buffer を読み戻し、覆った画素の数を SoftwareRasterCoveredPixels に入れる。</summary>
        public static bool SoftwareRasterCaptureRequested;
        public static int SoftwareRasterCoveredPixels,SoftwareRasterWidth,SoftwareRasterHeight;
        public static uint[] SoftwareRasterIds;
        private static double PassGpu(ProfilingSampler sampler){
            if(!enabled||sampler==null||sampler.gpuElapsedTime<=0){return double.NaN;}
            return sampler.gpuElapsedTime;
        }
        public static double CpuMilliseconds=>enabled?Hzb.cpuElapsedTime+Select.cpuElapsedTime+Draw.cpuElapsedTime+HzbDeferred.cpuElapsedTime+SelectDeferred.cpuElapsedTime+DrawDeferred.cpuElapsedTime:double.NaN;
        public static double GpuMilliseconds{get{
            if(!enabled){return double.NaN;}
            double total=Hzb.gpuElapsedTime+Select.gpuElapsedTime+Draw.gpuElapsedTime+HzbDeferred.gpuElapsedTime+SelectDeferred.gpuElapsedTime+DrawDeferred.gpuElapsedTime;
            return total>0?total:double.NaN;
        }}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void Reset(){enabled=false;hzb?.Dispose();select?.Dispose();selectReset?.Dispose();draw?.Dispose();hzbDeferred?.Dispose();selectDeferred?.Dispose();drawDeferred?.Dispose();softwareRaster?.Dispose();softwareRaster=null;hzb=null;select=null;selectReset=null;draw=null;hzbDeferred=null;selectDeferred=null;drawDeferred=null;}
    }
}
