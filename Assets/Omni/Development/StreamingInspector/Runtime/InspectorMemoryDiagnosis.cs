using System.Globalization;
using Omni.Streaming.Unity;
using UnityEngine;
using UnityEngine.Profiling;

namespace Omni.StreamingInspector{
    /// <summary>
    /// 待機中のネイティブメモリ増加(Web の 75 分測定で約 1.7 MB/分、Editor の D3D12 では 0)の原因を、Web のプレーヤー内で部品を順に止めて絞る(<c>?inspector-memdiag=1</c>)。
    /// 1 回目の結果(2026-10-20): 区間 1〜5(HUD・監視・host・スタックトレースを順に止めても)は同じ約 1.55 MB/分、画面とカメラを止めた区間だけ 0。描画に由来するので、2 回目は描画を分ける。
    /// 区間: 0 ウォームアップ(自動巡回)→ 1 全部あり → 2 カメラだけ停止 → 3 カメラあり・画面(UIDocument の GameObject)だけ停止 → 4 全部ありで目標 30 fps → 5 全部ありで制限なし(対照)。
    /// 10 秒ごとに <c>[InspectorMemDiag]</c> を 1 行出す(Profiler のネイティブ確保量)。区間ごとの傾きは Tools/Invoke-StreamingInspectorBrowser.mjs の結果から求める。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InspectorMemoryDiagnosis:MonoBehaviour{
        public const double WarmupSeconds=120,PhaseSeconds=150,SampleSeconds=10;
        private static readonly string[] PhaseNames={"warm-up","all on","camera off","camera on, UI off","all on, 30 fps","all on, uncapped"};
        private float startedAt=-1f,nextSample,toggleAt=-1f;
        private string mode="";
        private bool toggled,restored;
        private int applied=-1;
        private InspectorHud hud;
        private Camera camera; // 無効にしたカメラは Camera.main で見つからない(null)ので、参照を持っておく
        private InvariantMonitor monitor;
        private InterestDriver driver;
        private StreamingBehaviour streaming;

        private static double PhaseStart(int phase)=>phase==0?0:WarmupSeconds+(phase-1)*PhaseSeconds;

        private void Update(){
            InspectorSetup setup=this.GetComponent<InspectorSetup>();
            if(setup==null||!setup.Initialized){return;}
            if(this.startedAt<0f){
                this.startedAt=Time.realtimeSinceStartup;this.nextSample=0f;
                this.hud=FindFirstObjectByType<InspectorHud>();
                this.camera=Camera.main;
                this.monitor=this.GetComponent<InvariantMonitor>();
                this.driver=this.GetComponent<InterestDriver>();
                this.streaming=this.GetComponent<StreamingBehaviour>();
            }
            float elapsed=Time.realtimeSinceStartup-this.startedAt;
            // 単独の切替の試験(別々のページ読み込みで並列に走らせる): ?inspector-memdiag=camera|ui|uioff|control。uioff は画面を止めたまま(戻さない)。birp は画面を止めて、さらにレンダーパイプラインを標準(URP でない)へ実行時に切り替える。120 秒のウォームアップの後、camera は Camera を 2 秒だけ止め、
            // ui は画面(UIDocument の GameObject)を 2 秒だけ止めて戻し、control は何もしない。その後の増加が止まる(または傾きが変わる)かを見る。
            if(this.mode==""){this.mode=InspectorWebQuery.Get("inspector-memdiag")??"1";}
            if(this.mode=="camera"||this.mode=="ui"||this.mode=="uioff"||this.mode=="birp"||this.mode=="control"){
                int simple=elapsed<WarmupSeconds?0:1;
                if(simple==0&&this.driver!=null){this.driver.Tour=true;}
                if(simple==1){
                    if(!this.toggled){this.toggled=true;this.toggleAt=elapsed;if(this.driver!=null){this.driver.Tour=false;}
                        if(this.mode=="camera"&&this.camera!=null){this.camera.enabled=false;}
                        if((this.mode=="ui"||this.mode=="uioff"||this.mode=="birp")&&this.hud!=null){this.hud.gameObject.SetActive(false);}
                        if(this.mode=="birp"){UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline=null;QualitySettings.renderPipeline=null;if(this.camera!=null){this.camera.backgroundColor=Color.red;}Debug.Log("[InspectorMemDiag] render pipeline switched to the built-in one; background set to red (if the screen turns red the camera still renders)");}}
                    if(this.toggled&&!this.restored&&elapsed>=this.toggleAt+2f){this.restored=true;
                        if(this.mode=="camera"&&this.camera!=null){this.camera.enabled=true;}
                        if(this.mode=="ui"&&this.hud!=null){this.hud.gameObject.SetActive(true);}}
                }
                if(elapsed>=this.nextSample){
                    this.nextSample=elapsed+(float)SampleSeconds;
                    Debug.Log("[InspectorMemDiag] {\"t\":"+elapsed.ToString("F1",CultureInfo.InvariantCulture)+",\"phase\":"+simple+",\"name\":\""+this.mode+"\",\"nativeMB\":"+(Profiler.GetTotalAllocatedMemoryLong()/1048576.0).ToString("F2",CultureInfo.InvariantCulture)
                        +",\"monoMB\":"+(Profiler.GetMonoUsedSizeLong()/1048576.0).ToString("F2",CultureInfo.InvariantCulture)+",\"gcMB\":"+(System.GC.GetTotalMemory(false)/1048576.0).ToString("F2",CultureInfo.InvariantCulture)+"}");
                }
                return;
            }
            int phase=0;
            for(int i=0;i<PhaseNames.Length;i++){if(elapsed>=PhaseStart(i)){phase=i;}}
            if(phase!=this.applied){this.Apply(phase);this.applied=phase;}
            if(elapsed>=this.nextSample){
                this.nextSample=elapsed+(float)SampleSeconds;
                Debug.Log("[InspectorMemDiag] {\"t\":"+elapsed.ToString("F1",CultureInfo.InvariantCulture)+",\"phase\":"+phase+",\"name\":\""+PhaseNames[phase]+"\",\"nativeMB\":"+(Profiler.GetTotalAllocatedMemoryLong()/1048576.0).ToString("F2",CultureInfo.InvariantCulture)
                    +",\"monoMB\":"+(Profiler.GetMonoUsedSizeLong()/1048576.0).ToString("F2",CultureInfo.InvariantCulture)+",\"gcMB\":"+(System.GC.GetTotalMemory(false)/1048576.0).ToString("F2",CultureInfo.InvariantCulture)+"}");
            }
        }

        private void Apply(int phase){
            switch(phase){
                case 0:if(this.driver!=null){this.driver.Tour=true;}break;
                case 1:if(this.driver!=null){this.driver.Tour=false;}break;
                case 2:if(this.camera!=null){this.camera.enabled=false;}break;
                case 3:
                    if(this.camera!=null){this.camera.enabled=true;}
                    if(this.hud!=null){this.hud.gameObject.SetActive(false);}
                    break;
                case 4:
                    if(this.hud!=null){this.hud.gameObject.SetActive(true);}
                    Application.targetFrameRate=30;
                    break;
                case 5:Application.targetFrameRate=-1;break;
            }
        }
    }
}
