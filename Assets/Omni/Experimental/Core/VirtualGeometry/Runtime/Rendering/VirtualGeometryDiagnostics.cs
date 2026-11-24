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
        // 計測の切替(旧い方式との比較、kernel の時間の切り分け、ソフトウェアラスタの試作)は VirtualGeometryMeasurement にある(公開しない)。
        internal static double SoftwareRasterGpuMilliseconds=>PassGpu(softwareRaster);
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
