using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;

namespace Omni.StreamingInspector.Editor{
    /// <summary>
    /// 待機中のネイティブメモリ増加(Web の 75 分測定で約 1.7 MB/分)の原因を、部品を順に止めて増加率(MB/分)を比べて絞る。
    /// 試験台(StreamingInspector.unity)を batch で Play し、区間ごとに部品を止めながら Profiler.GetTotalAllocatedMemoryLong を 5 秒ごとに記録する。
    /// 区間: 0 ウォームアップ(自動巡回で全部を触る)→ 1 全部あり → 2 HUD 停止 → 3 + 監視停止 → 4 + 画面(UIDocument)の GameObject 停止 → 5 + host を進める部品停止 → 6 全部あり(対照)。
    /// 結果は TestResults/Streaming/memory-probe/report.txt(区間ごとの MB/分)。起動: -executeMethod Omni.StreamingInspector.Editor.StreamingInspectorMemoryProbe.RunCommandLine
    /// </summary>
    public static class StreamingInspectorMemoryProbe{
        private const string ActiveKey="StreamingInspectorMemoryProbe.Active";
        private const string PlayRequestedKey="StreamingInspectorMemoryProbe.PlayRequested";
        private const string OutputFolder="TestResults/Streaming/memory-probe";
        private const double WarmupSeconds=120,PhaseSeconds=150,SampleSeconds=5;
        private static readonly string[] PhaseNames={"warm-up (tour on)","all on","HUD component off","+ monitor off","+ HUD GameObject off","+ streaming behaviour off","all on again (control)"};

        private static double playStartedAt=-1,nextSample;
        private static int appliedPhase=-1;
        private static readonly List<double[]> samples=new List<double[]>(); // time, phase, native MB, mono MB, reserved MB
        private static InspectorHud hud;
        private static InvariantMonitor monitor;
        private static InterestDriver driver;
        private static Omni.Streaming.Unity.StreamingBehaviour streaming;

        public static void RunCommandLine(){
            try{
                Directory.CreateDirectory(OutputFolder);
                SessionState.SetBool(ActiveKey,true);
                SessionState.SetBool(PlayRequestedKey,false);
                Resume();
            }catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
        }

        [InitializeOnLoadMethod]
        private static void Resume(){
            if(!SessionState.GetBool(ActiveKey,false)){return;}
            EditorApplication.update-=Tick;
            EditorApplication.update+=Tick;
        }

        private static double PhaseStart(int phase)=>phase==0?0:WarmupSeconds+(phase-1)*PhaseSeconds;
        private static double TotalSeconds=>WarmupSeconds+6*PhaseSeconds;

        private static void Tick(){
            if(!EditorApplication.isPlaying){
                if(EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
                if(!SessionState.GetBool(PlayRequestedKey,false)){
                    if(!File.Exists(StreamingInspectorSceneBuilder.ScenePath)){StreamingInspectorSceneBuilder.Build();}
                    EditorSceneManager.OpenScene(StreamingInspectorSceneBuilder.ScenePath,OpenSceneMode.Single);
                    SessionState.SetBool(PlayRequestedKey,true);
                    EditorApplication.isPlaying=true;
                }
                return;
            }
            var setup=UnityEngine.Object.FindFirstObjectByType<InspectorSetup>();
            if(setup==null||!setup.Initialized){return;}
            if(playStartedAt<0){
                playStartedAt=EditorApplication.timeSinceStartup;nextSample=0;
                hud=UnityEngine.Object.FindFirstObjectByType<InspectorHud>();
                monitor=UnityEngine.Object.FindFirstObjectByType<InvariantMonitor>();
                driver=UnityEngine.Object.FindFirstObjectByType<InterestDriver>();
                streaming=setup.GetComponent<Omni.Streaming.Unity.StreamingBehaviour>();
                Debug.Log("[MemoryProbe] started");
            }
            double elapsed=EditorApplication.timeSinceStartup-playStartedAt;
            int phase=0;
            for(int i=0;i<PhaseNames.Length;i++){if(elapsed>=PhaseStart(i)){phase=i;}}
            if(phase!=appliedPhase){Apply(phase);appliedPhase=phase;}
            if(elapsed>=nextSample){
                nextSample=elapsed+SampleSeconds;
                samples.Add(new double[]{elapsed,phase,Profiler.GetTotalAllocatedMemoryLong()/1048576.0,Profiler.GetMonoUsedSizeLong()/1048576.0,Profiler.GetTotalReservedMemoryLong()/1048576.0});
            }
            if(elapsed>=TotalSeconds){Finish();}
        }

        private static void Apply(int phase){
            Debug.Log("[MemoryProbe] phase "+phase+": "+PhaseNames[phase]);
            switch(phase){
                case 0:if(driver!=null){driver.Tour=true;}break;
                case 1:if(driver!=null){driver.Tour=false;}break;
                case 2:if(hud!=null){hud.enabled=false;}break;
                case 3:if(monitor!=null){monitor.enabled=false;}break;
                case 4:if(hud!=null){hud.gameObject.SetActive(false);}break;
                case 5:if(streaming!=null){streaming.enabled=false;}break;
                case 6:
                    if(hud!=null){hud.gameObject.SetActive(true);hud.enabled=true;}
                    if(monitor!=null){monitor.enabled=true;}
                    if(streaming!=null){streaming.enabled=true;}
                    break;
            }
        }

        private static void Finish(){
            var report=new StringBuilder();
            report.AppendLine("Streaming inspector memory probe  "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("native = Profiler.GetTotalAllocatedMemoryLong, mono = GetMonoUsedSizeLong. Slope is a least-squares fit over the second half of each phase (the first half lets the change settle).");
            for(int phase=1;phase<PhaseNames.Length;phase++){
                double from=PhaseStart(phase)+PhaseSeconds/2,to=PhaseStart(phase)+PhaseSeconds;
                var points=samples.FindAll(s=>s[0]>=from&&s[0]<to);
                report.AppendLine(phase+" "+PhaseNames[phase].PadRight(30)+" native "+SlopePerMinute(points,2).ToString("0.00")+" MB/min   mono "+SlopePerMinute(points,3).ToString("0.00")+" MB/min   ("+points.Count+" samples)");
            }
            report.AppendLine();
            report.AppendLine("t(s),phase,nativeMB,monoMB,reservedMB");
            foreach(double[] s in samples){report.AppendLine(s[0].ToString("0")+","+s[1].ToString("0")+","+s[2].ToString("0.00")+","+s[3].ToString("0.00")+","+s[4].ToString("0.00"));}
            File.WriteAllText(Path.Combine(OutputFolder,"report.txt"),report.ToString());
            SessionState.SetBool(ActiveKey,false);
            EditorApplication.update-=Tick;
            Debug.Log("[MemoryProbe] finished");
            EditorApplication.Exit(0);
        }

        private static double SlopePerMinute(List<double[]> points,int column){
            if(points.Count<3){return double.NaN;}
            double n=points.Count,sx=0,sy=0,sxx=0,sxy=0;
            foreach(double[] p in points){sx+=p[0];sy+=p[column];sxx+=p[0]*p[0];sxy+=p[0]*p[column];}
            double denominator=n*sxx-sx*sx;
            return denominator==0?double.NaN:(n*sxy-sx*sy)/denominator*60.0;
        }
    }
}
