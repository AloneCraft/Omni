using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.StreamingInspector.Editor{
    /// <summary>
    /// 試験台(StreamingInspector.unity)を batch で Play し、台本(<see cref="InspectorScenario"/>)を最後まで走らせて、結果と場面ごとの画像を残す。
    /// 結果は TestResults/Streaming/inspector/report.txt と *.png。終了コード 0 = 全段階が合格、2 = 不合格、3 = 時間切れ、4 = 準備できず。
    /// 入口: -executeMethod Omni.StreamingInspector.Editor.StreamingInspectorPlayCheck.RunCommandLine [-inspectorKeepCache] [-inspectorSource real]
    /// </summary>
    public static class StreamingInspectorPlayCheck{
        private const string ActiveKey="StreamingInspectorPlayCheck.Active";
        private const string PlayRequestedKey="StreamingInspectorPlayCheck.PlayRequested";
        private const string OutputFolder="TestResults/Streaming/inspector";
        private const double TotalTimeoutSeconds=1200;

        private static bool started;
        private static InspectorSetup setup;
        private static InspectorScenario scenario;
        private static InspectorHud hud;
        private static PanelSettings panel;
        private static RenderTexture target;
        private static double waitingSince=-1,startedAt;
        private static double nextHeartbeat;
        private static readonly StringBuilder report=new StringBuilder();
        private static string pendingCapture;
        private static int captureCount;
        private static int captureDelayFrames;

        public static void RunCommandLine(){
            try{
                if(!HasArgument("-inspectorKeepCache")){
                    string cache=Path.Combine(Application.persistentDataPath,"OmniStreaming","Inspector");
                    if(Directory.Exists(cache)){Directory.Delete(cache,true);}
                }
                Directory.CreateDirectory(OutputFolder);
                foreach(string old in Directory.GetFiles(OutputFolder)){File.Delete(old);}
                SessionState.SetBool(ActiveKey,true);
                SessionState.SetBool(PlayRequestedKey,false);
                Resume();
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static bool HasArgument(string name){
            foreach(string argument in Environment.GetCommandLineArgs()){if(argument==name){return true;}}
            return false;
        }

        private static string ArgumentValue(string name){
            string[] arguments=Environment.GetCommandLineArgs();
            for(int i=0;i+1<arguments.Length;i++){if(arguments[i]==name){return arguments[i+1];}}
            return null;
        }

        [InitializeOnLoadMethod]
        private static void Resume(){
            if(!SessionState.GetBool(ActiveKey,false)){return;}
            EditorApplication.update-=Tick;
            EditorApplication.update+=Tick;
        }

        private static void Heartbeat(string where){
            double now=EditorApplication.timeSinceStartup;
            if(now<nextHeartbeat){return;}
            nextHeartbeat=now+5.0;
            string step=scenario!=null?scenario.CurrentStep:"";
            string state=scenario!=null?("  running="+scenario.IsRunning+" finished="+scenario.IsFinished+" steps="+scenario.Steps.Count):"";
            if(setup!=null){state+="  setup["+setup.GetEntityId()+"] initialized="+setup.Initialized+" host="+(setup.Host!=null)+" options="+(setup.Options!=null)+" rebuilds="+setup.Rebuilds+" status="+setup.Status;}
            Debug.Log("[StreamingInspectorPlayCheck] "+where+"  frame="+Time.frameCount+"  step='"+step+"'"+state);
        }

        private static void Tick(){
            if(!EditorApplication.isPlaying){
                if(EditorApplication.isCompiling||EditorApplication.isUpdating){Heartbeat("compiling/updating");return;}
                if(!SessionState.GetBool(PlayRequestedKey,false)){
                    if(!File.Exists(StreamingInspectorSceneBuilder.ScenePath)){StreamingInspectorSceneBuilder.Build();}
                    EditorSceneManager.OpenScene(StreamingInspectorSceneBuilder.ScenePath,OpenSceneMode.Single);
                    SessionState.SetBool(PlayRequestedKey,true);
                    Debug.Log("[StreamingInspectorPlayCheck] scene opened; entering Play");
                    EditorApplication.isPlaying=true;
                }
                Heartbeat("not playing yet");
                return;
            }
            if(!started){
                if(waitingSince<0){waitingSince=EditorApplication.timeSinceStartup;}
                setup=UnityEngine.Object.FindFirstObjectByType<InspectorSetup>();
                scenario=UnityEngine.Object.FindFirstObjectByType<InspectorScenario>();
                hud=UnityEngine.Object.FindFirstObjectByType<InspectorHud>();
                Heartbeat("waiting for the scene objects  setup="+(setup!=null)+" initialized="+(setup!=null&&setup.Initialized));
                if(setup!=null&&!setup.Initialized&&EditorApplication.timeSinceStartup-waitingSince>2.0){setup.Initialize();}
                if(setup==null||scenario==null||hud==null||!setup.Initialized){
                    if(EditorApplication.timeSinceStartup-waitingSince>180){Finish(4,"the scene objects never became ready");}
                    return;
                }
                Begin();
                return;
            }
            Heartbeat("running");
            if(pendingCapture!=null){
                if(captureDelayFrames-->0){return;}
                Capture(pendingCapture);pendingCapture=null;
            }
            if(scenario.IsFinished){
                Capture("final");
                Finish(scenario.AllPassed?0:2,null);
                return;
            }
            if(EditorApplication.timeSinceStartup-startedAt>TotalTimeoutSeconds){Finish(3,"the script did not finish in "+TotalTimeoutSeconds+" s");}
        }

        private static void Begin(){
            started=true;
            startedAt=EditorApplication.timeSinceStartup;
            string source=ArgumentValue("-inspectorSource");
            if(source=="real"&&setup.Source!=InspectorSource.Real){setup.Restart(InspectorSource.Real,false);}
            // UI を RenderTexture へ描いて、画像として残す(batch に画面が無くても撮れる)。
            panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(StreamingInspectorSceneBuilder.PanelPath);
            target=new RenderTexture(1920,1080,0,RenderTextureFormat.ARGB32);
            target.Create();
            if(panel!=null){panel.targetTexture=target;panel.clearColor=true;panel.colorClearValue=new Color(0.01f,0.02f,0.02f,1f);}
            report.AppendLine("Streaming inspector play check  "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("source: "+setup.SourceDescription);
            report.AppendLine("graphics: "+SystemInfo.graphicsDeviceType+"  "+SystemInfo.graphicsDeviceName);
            scenario.SnapshotRequested+=OnSnapshot;
            scenario.StepFinished+=OnStepFinished;
            scenario.Run();
        }

        private static void OnSnapshot(string label){RequestCapture(label);}
        private static void OnStepFinished(ScenarioStep step){RequestCapture("end-"+step.Name.Replace(' ','-'));}

        private static void RequestCapture(string label){
            // 撮るのは次の Tick(UI がその frame の状態を描いた後)。
            if(pendingCapture!=null){Capture(pendingCapture);}
            pendingCapture=label;captureDelayFrames=2;
        }

        private static void Capture(string label){
            if(target==null){return;}
            var previous=RenderTexture.active;
            RenderTexture.active=target;
            var texture=new Texture2D(target.width,target.height,TextureFormat.RGBA32,false);
            texture.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
            texture.Apply();
            RenderTexture.active=previous;
            string file=Path.Combine(OutputFolder,(++captureCount).ToString("00")+"-"+label+".png");
            File.WriteAllBytes(file,ImageConversion.EncodeToPNG(texture));
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static void Finish(int code,string problem){
            try{
                if(problem!=null){report.AppendLine("PROBLEM: "+problem);}
                if(scenario!=null){
                    report.AppendLine();
                    report.AppendLine(scenario.IsFinished?(scenario.AllPassed?"RESULT: ALL STAGES PASSED":"RESULT: SOME STAGES FAILED"):"RESULT: NOT FINISHED");
                    report.Append(scenario.Report());
                }
                if(setup!=null&&setup.Host!=null){
                    var stats=setup.Host.GetStats();
                    report.AppendLine();
                    report.AppendLine("final stats: resident="+stats.Resident+" pending="+stats.Pending+" failed="+stats.Failed+" absent="+stats.Absent+" unavailable="+stats.Unavailable+
                        " requests="+stats.RequestsStarted+" (done "+stats.RequestsCompleted+", failed "+stats.RequestsFailed+", canceled "+stats.RequestsCanceled+", merged "+stats.Coalesced+")"+
                        " downloaded="+(stats.BytesReceived/1048576.0).ToString("0.00")+" MB storeHits="+stats.StoreHits+" evictions="+stats.Evictions+
                        " integrityFailures="+stats.IntegrityFailures+" decodeFailures="+stats.DecodeFailures);
                }
                File.WriteAllText(Path.Combine(OutputFolder,"report.txt"),report.ToString());
            }catch(Exception error){Debug.LogException(error);}
            if(panel!=null){panel.targetTexture=null;}
            if(target!=null){target.Release();target=null;}
            SessionState.SetBool(ActiveKey,false);
            EditorApplication.update-=Tick;
            Debug.Log("[StreamingInspectorPlayCheck] finished with exit code "+code);
            EditorApplication.Exit(code);
        }
    }
}
