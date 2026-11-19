using System;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.SolarSystem.Editor{
    /// <summary>SolarSystemの共有Editor用撮影。Temp/SolarLiveの要求だけを受け、終了時に元のシーンへ戻す。</summary>
    [InitializeOnLoad]
    public static class SolarSystemLiveCheck{
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private static int Width=>s_Request!=null&&s_Request.width>0?Math.Clamp(s_Request.width,320,1920):1280;
        private static int Height=>s_Request!=null&&s_Request.height>0?Math.Clamp(s_Request.height,180,1080):720;
        private static int RecordingRate=>s_Request!=null&&s_Request.frameRate>0?Math.Clamp(s_Request.frameRate,10,60):30;
        private const double StepTimeoutSeconds=60,TotalTimeoutSeconds=1200;
        private static readonly DateTime Epoch=new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc);

        // 高度: 正なら地面からのメートル、負なら赤道半径の倍数(−4 = 4R)。見下ろし角(度、90 = 真下)。
        private static readonly (string Name,double Altitude,double Pitch)[] Steps={
            ("far-12R",-12,90),("orbit-4R",-4,90),("orbit-2R",-2,90),("orbit-0.3R",-0.3,60),
            ("alt-50km",50000,30),("alt-5km",5000,20),("alt-500m",500,15),("alt-50m",50,12),("alt-5m",5,10),("ground-2m",2,8),
        };

        private static string OutputFolder=>s_Output;
        private static readonly StringBuilder s_Report=new StringBuilder();
        private static int s_Step;
        private static bool s_Started,s_Placed;
        private static int s_StableFrames;
        private static double s_StepStart,s_TotalStart,s_WaitingSince=-1;
        private static RenderTexture s_Target;
        private static SolarSystemDirector s_Director;
        private static SolarSurfaceController s_Surface;
        private static bool s_PreviousPrewarmEnabled;
        private static VirtualGeometry.World.PlanetCpuBuildBackend s_PreviousTerrainBackend;
        private static bool s_PreviousAsyncFrames,s_PreviousAsyncIo;
        private static bool s_PreviousPreparedSampling,s_PreviousVisibleScheduling,s_PreviousLocalHeightBounds;
        private static bool s_PreviousProgressive;
        private static string s_PreviousPrewarmCacheRoot;
        private static SolarSystemShading s_Shading;
        private static SolarSystemExposure s_Exposure;


        [Serializable] private sealed class Request{public string id,action,body,output,cacheRoot,terrainBackend;public double profileSeconds,cpuCaptureStart=2;public bool disablePrewarm,disablePreparedSampling,disableVisibleScheduling,disableLocalHeightBounds,disableAsyncFrames,progressive,cpuCapture,streamingTrace,disableAsyncIo;public bool video=true;public int width,height,frameRate;}
        [Serializable] private sealed class Completion{public string id,body,reason;public int exitCode,videoFrames,nativeOwners;public long nativePayloadBytes,terrainWorkerRequests,localIoBytes;public int localIoWorkers;public bool sceneRestored;}
        [Serializable] private sealed class SceneRecord{public string path;public bool loaded,active;}
        [Serializable] private sealed class Recovery{public string id,body,output;public SceneRecord[] scenes;public string[] selection;public int captureRate,frames;public ulong keptSceneHandle;}
        [Serializable] private sealed class BatchPreparation{public Request request;public SceneRecord[] scenes;public long deadline;public bool leavingPlay;}
        private const string RecoveryKey="SolarLive.Recovery";
        private const string BatchPreparationKey="SolarLive.BatchPreparation";
        private static string Root=>Path.GetFullPath(Path.Combine(Application.dataPath,".."));
        private static string Inbox=>Path.Combine(Root,"Temp/SolarLive");
        private static string RequestPath=>Path.Combine(Inbox,"request.json");
        private static Request s_Request;
        private static string s_Output;
        private static bool s_Active,s_Cleaning,s_Entered;
        private static SceneSetup[] s_PreviousScenes;
        private static GlobalObjectId[] s_PreviousSelection;
        private static SolarExplorationProfiler s_Profile;
        private static bool s_BatchOwned;
        private static Scene s_KeptUntitled,s_PlayScene;
        private static GameObject[] s_HiddenRoots;
        private static bool[] s_RootWasActive;
        private static bool s_CpuCaptureStarted,s_CpuCapturePending;
        private static string s_CpuCaptureSaved;
        private static double s_NextSharedGc;
        private static int s_BatchRenderedFrame=-1;
        private static readonly RenderPipeline.StandardRequest s_BatchRenderRequest=new RenderPipeline.StandardRequest();
        private static bool IsProfile=>s_Request!=null&&s_Request.action=="exploration-profile";
        // 画像と同じrender完了時点の診断。位置/速度とLOD変化を別々に照合する。
        private static readonly StringBuilder s_Motion=new StringBuilder();
        private static readonly FrameTiming[] s_Timings=new FrameTiming[1];
        private static Omni.Logical.Vector3 s_PreviousPosition;
        private static Quaternion s_PreviousRotation;
        private static double s_PreviousReal;
        private static bool s_HasPrevious;
        private static int s_Code,s_PreviousCaptureRate,s_LastFrame=-1,s_VideoFrames;
        private static string s_Reason;
        private static double s_Begin,s_PollAt;
        private static Texture2D s_VideoTexture;
        private static RenderTexture s_PreviousTarget;
        private static SolarBody Body=SolarBody.Moon;
        private static double CurrentTimeoutSeconds=>IsProfile?TotalTimeoutSeconds:s_Exploration?7200:TotalTimeoutSeconds;
        private static bool s_Exploration,s_Manual;private static int s_LastVisited;
        private static string Argument(string name){
            string[] args=Environment.GetCommandLineArgs();
            for(int i=0;i<args.Length-1;i++)if(args[i]==name)return args[i+1];
            return null;
        }

        /// <summary>
        /// この呼出しで所有するbatch Editorだけで、画像保存なしの自然時間計測を開始する。
        /// -solarProfileOutput は空の TestResults/SolarSystem 配下、-solarProfileBody は All または惑星名。
        /// 共有Editorの要求受付では終了処理を有効にしない。
        /// </summary>
        public static void StartBatchProfile(){
            if(!Application.isBatchMode)throw new InvalidOperationException("Batch profile requires a batch-owned Editor.");
            s_BatchOwned=true;
            EditorApplication.delayCall+=()=>{
                try{
                    if(File.Exists(Path.Combine(Inbox,"active.json"))||File.Exists(RequestPath))throw new InvalidOperationException("Another SolarLive request exists.");
                    bool capture=Argument("-solarCapture")=="true";
                    var request=new Request{id="profile-"+Guid.NewGuid().ToString("N"),action=capture?"exploration-check":"exploration-profile",body=Argument("-solarProfileBody")??"All",output=Argument("-solarProfileOutput"),video=capture,width=capture?1920:0,height=capture?1080:0,frameRate=capture?15:0,
                        cpuCapture=Argument("-solarCpuCapture")=="true",cpuCaptureStart=double.TryParse(Argument("-solarCpuCaptureStart"),NumberStyles.Float,CultureInfo.InvariantCulture,out double captureStart)?captureStart:2,disableAsyncIo=Argument("-solarLocalIo")=="sync",streamingTrace=Argument("-solarStreamingTrace")=="true",terrainBackend=Argument("-solarTerrainBackend")??"legacy",cacheRoot=Argument("-solarCacheRoot"),progressive=Argument("-solarMotionPolicy")=="progressive",
                        disableLocalHeightBounds=Argument("-solarHeightBounds")!="local",disablePreparedSampling=Argument("-solarHeightSampling")=="legacy",disableVisibleScheduling=Argument("-solarGenerationScheduling")=="legacy",
                        profileSeconds=double.TryParse(Argument("-solarProfileSeconds"),NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds)?Math.Max(0,seconds):0};
                    var scenes=EditorSceneManager.GetSceneManagerSetup();
                    for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Unsaved scene prevents batch preparation.");
                    var preparation=new BatchPreparation{request=request,scenes=new SceneRecord[scenes.Length],deadline=DateTime.UtcNow.AddMinutes(2).Ticks};
                    for(int i=0;i<scenes.Length;i++)preparation.scenes[i]=new SceneRecord{path=scenes[i].path,loaded=scenes[i].isLoaded,active=scenes[i].isActive};
                    SessionState.SetString(BatchPreparationKey,JsonUtility.ToJson(preparation));
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                    EditorApplication.isPlaying=true;
                }catch(Exception error){Debug.LogException(error);EditorApplication.Exit(3);}
            };
        }

        static SolarSystemLiveCheck(){
            if(AssetDatabase.IsAssetImportWorkerProcess()){return;}
            s_BatchOwned=Application.isBatchMode&&Argument("-executeMethod")==typeof(SolarSystemLiveCheck).FullName+".StartBatchProfile";
            Directory.CreateDirectory(Inbox);
            File.WriteAllText(Path.Combine(Inbox,"ready.txt"),"SolarLive ready; no Refresh calls; "+DateTime.UtcNow.ToString("O")+"; "+Application.unityVersion+"; "+Root+"; editorLogPath="+Application.consoleLogPath);
            EditorApplication.update+=Poll;
            AssemblyReloadEvents.beforeAssemblyReload+=BeforeReload;
            string saved=SessionState.GetString(RecoveryKey,string.Empty);
            if(!string.IsNullOrEmpty(saved)){
                try{
                    var old=JsonUtility.FromJson<Recovery>(saved);
                    s_Request=new Request{id=old.id,body=old.body,output=old.output};s_Output=old.output;Body=(SolarBody)Enum.Parse(typeof(SolarBody),old.body);
                    s_PreviousScenes=new SceneSetup[old.scenes.Length];
                    for(int i=0;i<old.scenes.Length;i++)s_PreviousScenes[i]=new SceneSetup{path=old.scenes[i].path,isLoaded=old.scenes[i].loaded,isActive=old.scenes[i].active};
                    s_PreviousSelection=new GlobalObjectId[old.selection.Length];for(int i=0;i<old.selection.Length;i++)GlobalObjectId.TryParse(old.selection[i],out s_PreviousSelection[i]);
                    s_PreviousCaptureRate=old.captureRate;s_VideoFrames=old.frames;s_Active=true;s_Cleaning=true;s_Code=3;s_Reason="assembly reload interrupted live verification";
                    if(old.keptSceneHandle!=0){for(int i=0;i<SceneManager.sceneCount;i++){var scene=SceneManager.GetSceneAt(i);if(scene.handle.GetRawData()==old.keptSceneHandle)s_KeptUntitled=scene;}s_PlayScene=SceneManager.GetSceneByPath(ScenePath);}
                    Time.captureFramerate=s_PreviousCaptureRate;if(EditorApplication.isPlayingOrWillChangePlaymode)EditorApplication.isPlaying=false;
                }catch(Exception error){Debug.LogError("[SolarLive] recovery unavailable: "+error);SessionState.EraseString(RecoveryKey);}
            }
        }

        private static void Poll(){
            if(s_BatchOwned&&!string.IsNullOrEmpty(SessionState.GetString(BatchPreparationKey,string.Empty))){PollBatchPreparation();return;}
            if(s_Cleaning){CompleteCleanup();return;}
            if(s_Active){
                try{
                    if(File.Exists(Path.Combine(Inbox,"cancel.txt"))){
                        string owner=File.ReadAllText(Path.Combine(Inbox,"cancel.txt"),Encoding.UTF8).Trim();
                        if(owner==s_Request.id){Finish(4,"cancelled by owner");return;}
                        if(s_Manual&&owner=="finish:"+s_Request.id){Finish(0,"manual input check finished by owner");return;}
                    }
                    if(EditorApplication.isPlaying){s_Entered=true;}
                    if(s_Entered&&!EditorApplication.isPlaying){Finish(4,"Play was stopped");return;}
                    CheckSharedOwnedGc();
                    if(EditorApplication.timeSinceStartup-s_Begin>CurrentTimeoutSeconds){Finish(2,"total timeout");return;}
                    if(IsProfile&&s_Profile!=null&&Time.realtimeSinceStartupAsDouble-s_Profile.LastRecordRealSeconds>30){Finish(2,"profile unavailable: Game Camera produced no rendered frame for 30 seconds");return;}
                    Step();
                    if(s_BatchOwned&&s_Active&&!s_Cleaning&&s_Started&&Application.isPlaying&&s_Target!=null&&s_BatchRenderedFrame!=Time.frameCount){
                        s_BatchRenderedFrame=Time.frameCount;s_BatchRenderRequest.destination=s_Target;
                        RenderPipeline.SubmitRenderRequest(s_Director.RenderCamera,s_BatchRenderRequest);
                    }
                }catch(Exception error){Debug.LogException(error);Finish(3,error.ToString());}
                return;
            }
            if(EditorApplication.timeSinceStartup<s_PollAt)return;
            s_PollAt=EditorApplication.timeSinceStartup+0.25;
            if(!File.Exists(RequestPath))return;
            Request request=null;
            try{
                request=JsonUtility.FromJson<Request>(File.ReadAllText(RequestPath,Encoding.UTF8));
                File.Move(RequestPath,Path.Combine(Inbox,"request-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")+".json"));
                if(request==null||string.IsNullOrEmpty(request.id))throw new InvalidOperationException("request id required");
                if(!System.Text.RegularExpressions.Regex.IsMatch(request.id,"^[A-Za-z0-9-]+$"))throw new InvalidOperationException("invalid request id");
                if(request.action=="prepare-exploration"){PrepareExploration(request);return;}
                if(request.action=="editmode"){RunEditMode(request);return;}
                if(request.action!="play-check"&&request.action!="exploration-check"&&request.action!="exploration-profile"&&request.action!="manual-check")throw new InvalidOperationException("unknown action");
                Start(request);
            }catch(Exception error){
                Directory.CreateDirectory(Inbox);
                File.WriteAllText(Path.Combine(Inbox,"rejected.json"),JsonUtility.ToJson(new Completion{id=request?.id,exitCode=3,reason=error.ToString()},true));
                Debug.LogError("[SolarLive] request rejected: "+error.Message);
            }
        }

        // 初回Playの同期再コンパイルは、要求受付前の所有空シーンで完了させる。
        // 実計測を開始した後のReloadは通常の中断・復元経路へ進む。
        private static void PollBatchPreparation(){
            try{
                var preparation=JsonUtility.FromJson<BatchPreparation>(SessionState.GetString(BatchPreparationKey,string.Empty));
                if(DateTime.UtcNow.Ticks>preparation.deadline)throw new TimeoutException("Batch preparation did not finish within two minutes.");
                if(EditorApplication.isCompiling||EditorApplication.isUpdating)return;
                if(!preparation.leavingPlay){
                    if(!EditorApplication.isPlaying)return;
                    preparation.leavingPlay=true;SessionState.SetString(BatchPreparationKey,JsonUtility.ToJson(preparation));
                    EditorApplication.isPlaying=false;return;
                }
                if(EditorApplication.isPlayingOrWillChangePlaymode)return;
                var scenes=new SceneSetup[preparation.scenes.Length];
                for(int i=0;i<scenes.Length;i++)scenes[i]=new SceneSetup{path=preparation.scenes[i].path,isLoaded=preparation.scenes[i].loaded,isActive=preparation.scenes[i].active};
                if(scenes.Length>0)EditorSceneManager.RestoreSceneManagerSetup(scenes);
                SessionState.EraseString(BatchPreparationKey);
                if(File.Exists(RequestPath)||File.Exists(Path.Combine(Inbox,"active.json")))throw new InvalidOperationException("Another SolarLive request arrived during batch preparation.");
                Start(preparation.request);
            }catch(Exception error){SessionState.EraseString(BatchPreparationKey);Debug.LogException(error);EditorApplication.Exit(3);}
        }
        private static void CheckSharedOwnedGc(){
            double now=EditorApplication.timeSinceStartup;
            if(s_BatchOwned||!EditorApplication.isPlaying||now<s_NextSharedGc||!SolarProcessMemory.TryReadSystemLoad(out uint before)||before<80)return;
            s_NextSharedGc=now+30;
            long managedBefore=GC.GetTotalMemory(false);int countBefore=GC.CollectionCount(GC.MaxGeneration);
            var clock=System.Diagnostics.Stopwatch.StartNew();GC.Collect(GC.MaxGeneration,GCCollectionMode.Forced,true);clock.Stop();
            long managedAfter=GC.GetTotalMemory(false);SolarProcessMemory.TryReadSystemLoad(out uint after);
            string path=Path.Combine(s_Output,"gc-shared.csv");
            if(!File.Exists(path))File.WriteAllText(path,"utc,durationSeconds,systemBefore,systemAfter,managedBefore,managedAfter,collectionBefore,collectionAfter\n");
            File.AppendAllText(path,string.Join(",",DateTime.UtcNow.ToString("O"),clock.Elapsed.TotalSeconds.ToString("R",CultureInfo.InvariantCulture),before,after,managedBefore,managedAfter,countBefore,GC.CollectionCount(GC.MaxGeneration))+"\n");
        }

        /// <summary>撮影後の同じEditorでSolarSystemとデモSceneの回帰を実行し、XMLを保存します。</summary>
        private sealed class TestResults : UnityEditor.TestTools.TestRunner.Api.ICallbacks{
            internal string Path;internal UnityEditor.TestTools.TestRunner.Api.ITestResultAdaptor Result;
            public void RunStarted(UnityEditor.TestTools.TestRunner.Api.ITestAdaptor test){}
            public void TestStarted(UnityEditor.TestTools.TestRunner.Api.ITestAdaptor test){}
            public void TestFinished(UnityEditor.TestTools.TestRunner.Api.ITestResultAdaptor test){}
            public void RunFinished(UnityEditor.TestTools.TestRunner.Api.ITestResultAdaptor result){Result=result;UnityEditor.TestTools.TestRunner.Api.TestRunnerApi.SaveResultToFile(result,Path);}
        }
        private static void RunEditMode(Request request){
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)throw new InvalidOperationException("Editor busy");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("unsaved scene");
            string output=Path.GetFullPath(request.output??string.Empty);
            if(!output.StartsWith(Path.GetFullPath(Path.Combine(Root,"TestResults/SolarSystem"))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("invalid test output");
            if(Directory.Exists(output)&&Directory.GetFileSystemEntries(output).Length!=0)throw new InvalidOperationException("output is not empty");
            Directory.CreateDirectory(output);
            var previous=EditorSceneManager.GetSceneManagerSetup();
            var api=ScriptableObject.CreateInstance<UnityEditor.TestTools.TestRunner.Api.TestRunnerApi>();
            var callback=new TestResults{Path=Path.Combine(output,"results.xml")};
            var complete=new Completion{id=request.id,body="regression",exitCode=3,reason="test did not finish"};
            api.RegisterCallbacks(callback);
            try{
                api.Execute(new UnityEditor.TestTools.TestRunner.Api.ExecutionSettings(new UnityEditor.TestTools.TestRunner.Api.Filter{testMode=UnityEditor.TestTools.TestRunner.Api.TestMode.EditMode,assemblyNames=new[]{"Omni.Demo.Tests"},testNames=new[]{"Omni.SolarSystem","Omni.DemoScenes"}}){runSynchronously=true});
                var r=callback.Result;
                if(r!=null){complete.exitCode=r.FailCount==0&&r.PassCount>0&&r.SkipCount==0?0:1;complete.reason=r.ResultState+" pass="+r.PassCount+" fail="+r.FailCount+" skip="+r.SkipCount;}
            }catch(Exception error){complete.reason=error.ToString();}
            finally{
                api.UnregisterCallbacks(callback);UnityEngine.Object.DestroyImmediate(api);
                bool dirty=false;for(int i=0;i<SceneManager.sceneCount;i++)dirty|=SceneManager.GetSceneAt(i).isDirty;
                if(!dirty){EditorSceneManager.RestoreSceneManagerSetup(previous);complete.sceneRestored=true;}
                else{complete.exitCode=3;complete.reason+="; unsaved scene prevents restoration";}
                string json=JsonUtility.ToJson(complete,true);File.WriteAllText(Path.Combine(output,"complete.json"),json);File.WriteAllText(Path.Combine(Inbox,"complete-"+request.id+".json"),json);
                Debug.Log("[SolarLive] tests "+json);
            }
        }

        // 利用者が許可したSolarSystemだけを配線し、元Scene構成へ戻す。
        private static void PrepareExploration(Request request){
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)throw new InvalidOperationException("Editor busy");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("unsaved scene");
            var previous=EditorSceneManager.GetSceneManagerSetup();
            try{
                AssetDatabase.ImportAsset("Assets/Omni/Demos/SolarSystem/Shaders/SolarTerrainLit.shader",ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset("Assets/Omni/Demos/SolarSystem/Shaders/SolarTerrainLit.vgshader",ImportAssetOptions.ForceUpdate);
                // 近景輪郭の分割不足をSolarSystem専用メッシュだけで改善する。GUIDは保持する。
                var sphere=AssetDatabase.LoadAssetAtPath<Mesh>(SolarSystemSceneBuilder.SphereMeshPath);
                int expected=(SolarSystemSceneBuilder.SphereLongitudeSegments+1)*(SolarSystemSceneBuilder.SphereLatitudeSegments+1);
                if(sphere!=null&&sphere.vertexCount!=expected){
                    var refined=SolarSystemMeshBuilder.CreateSphere(SolarSystemSceneBuilder.SphereLongitudeSegments,SolarSystemSceneBuilder.SphereLatitudeSegments,sphere.name);
                    EditorUtility.CopySerialized(refined,sphere);UnityEngine.Object.DestroyImmediate(refined);
                    EditorUtility.SetDirty(sphere);AssetDatabase.SaveAssetIfDirty(sphere);
                }
                var scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
                var surface=UnityEngine.Object.FindAnyObjectByType<SolarSurfaceController>();
                var data=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Omni/Demos/Shared/Earth/Data/earth-gebco08-2880x1440-meters.bytes");
                if(surface==null||data==null)throw new InvalidOperationException("Earth source or surface missing");
                surface.ConfigureEarthHeights(data);EditorUtility.SetDirty(surface);EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            }finally{EditorSceneManager.RestoreSceneManagerSetup(previous);}
            File.WriteAllText(Path.Combine(Inbox,"complete-"+request.id+".json"),"{\"exitCode\":0,\"sceneRestored\":true}");
        }

        private static void Start(Request request){
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)throw new InvalidOperationException("Editor busy");
            if(!EditorSettings.enterPlayModeOptionsEnabled||(EditorSettings.enterPlayModeOptions&EnterPlayModeOptions.DisableDomainReload)==0)throw new InvalidOperationException("DisableDomainReload is required; settings are not changed");
            if(File.Exists(Path.Combine(Root,"Temp/OmniOpenEditorAutomation/active-test-request.txt")))throw new InvalidOperationException("another test request is active");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("unsaved scene; nothing saved or discarded");
            s_Exploration=request.action=="exploration-check"||request.action=="exploration-profile";s_Manual=request.action=="manual-check";s_LastVisited=0;
            if(request.action=="exploration-profile"&&Time.captureFramerate!=0)throw new InvalidOperationException("Natural-time profiling requires captureFramerate=0; settings are not changed.");
            SolarBody body=request.body=="All"?SolarBody.Mercury:(SolarBody)Enum.Parse(typeof(SolarBody),request.body,true);
            if(!s_Exploration&&!s_Manual&&body!=SolarBody.Moon&&body!=SolarBody.Mercury&&body!=SolarBody.Mars)throw new InvalidOperationException("unsupported body");
            string output=Path.GetFullPath(request.output??string.Empty);
            string allowed=Path.GetFullPath(Path.Combine(Root,"TestResults/SolarSystem"))+Path.DirectorySeparatorChar;
            if(!output.StartsWith(allowed,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("output must be under TestResults/SolarSystem");
            if(Directory.Exists(output)&&Directory.GetFileSystemEntries(output).Length!=0)throw new InvalidOperationException("output is not empty");
            s_PreviousScenes=EditorSceneManager.GetSceneManagerSetup();
            var originalScene=SceneManager.GetActiveScene();s_KeptUntitled=default;s_PlayScene=default;s_HiddenRoots=null;s_RootWasActive=null;
            if(!s_BatchOwned&&originalScene.IsValid()&&originalScene.isLoaded&&string.IsNullOrEmpty(originalScene.path)){
                if(SceneManager.sceneCount!=1)throw new InvalidOperationException("Mixed untitled scenes are preserved; verification requires a single untitled scene or saved scene setup.");
                s_KeptUntitled=originalScene;
            }
            s_CpuCaptureStarted=false;s_CpuCapturePending=false;s_CpuCaptureSaved=null;
            s_PreviousSelection=new GlobalObjectId[Selection.objects.Length];
            for(int i=0;i<s_PreviousSelection.Length;i++)s_PreviousSelection[i]=GlobalObjectId.GetGlobalObjectIdSlow(Selection.objects[i]);
            s_PreviousCaptureRate=Time.captureFramerate;
            s_Request=request;s_Output=output;Body=body;
            s_Active=true;s_Cleaning=false;s_Entered=false;s_Started=false;s_Placed=false;s_LandingBegun=false;
            s_Step=0;s_StableFrames=0;s_LandingIndex=0;s_WaitingSince=-1;s_VideoFrames=0;s_LastFrame=-1;s_Report.Clear();s_Motion.Clear();s_HasPrevious=false;
            s_Motion.AppendLine("capture,frame,realSeconds,simulationDt,progress,stepMeters,rotationDegrees,altitude,settled,pending,notReady,drawn,xRaw,yRaw,zRaw,body,stage,visited,qx,qy,qz,qw,wallFrameSeconds,cpuFrameMs,gpuFrameMs,navigationReady,droppedClusters,describeFailed,dustActive,dustReady,dustAlive,dustOpacity");
            s_Director=null;s_Surface=null;s_Shading=null;s_Exposure=null;s_Target=null;s_PreviousTarget=null;s_Profile=null;
            s_Begin=EditorApplication.timeSinceStartup;
            Directory.CreateDirectory(output);
            if(request.video)Directory.CreateDirectory(Path.Combine(output,"video"));
            File.WriteAllText(Path.Combine(Inbox,"active.json"),JsonUtility.ToJson(request,true));
            if(File.Exists(Path.Combine(Inbox,"cancel.txt")))File.Delete(Path.Combine(Inbox,"cancel.txt"));
            try{
                s_PlayScene=EditorSceneManager.OpenScene(ScenePath,s_KeptUntitled.IsValid()?OpenSceneMode.Additive:OpenSceneMode.Single);
                if(s_KeptUntitled.IsValid())SceneManager.SetActiveScene(s_PlayScene);
                RenderPipelineManager.endCameraRendering+=RecordFrame;
                EditorApplication.isPlaying=true;
                Debug.Log("[SolarLive] started "+body+" -> "+output);
            }catch(Exception error){Finish(3,error.ToString());}
        }

        // 実際に描画した着陸フレームだけを記録。固定姿勢の検証画像とは混同しない。
        private static void RecordFrame(ScriptableRenderContext context,Camera camera){
            if(s_Active&&!s_Cleaning&&IsProfile&&s_LandingBegun&&s_Director!=null&&camera==s_Director.RenderCamera&&s_LastFrame!=Time.frameCount){
                s_LastFrame=Time.frameCount;
                try{
                    bool stalled=s_Profile.Record(s_Director,s_Surface,camera);
                    if(!s_Director.ExplorationRunning){int expected=s_Request.body=="All"?8:1;Finish(s_Director.ExplorationVisited==expected&&s_Director.ExplorationFailure==null?0:2,s_Director.ExplorationFailure??"exploration finished");}
                    else if(stalled)Finish(2,"profile stalled for 30 seconds without path progress or improvement in required resources");
                    else if(s_Request.profileSeconds>0&&s_Profile.ElapsedRealSeconds>=s_Request.profileSeconds)Finish(4,"bounded diagnostic duration reached");
                }
                catch(Exception error){Finish(3,"profile: "+error);}
                return;
            }
            if(!s_Active||s_Cleaning||s_Request==null||!s_Request.video||!s_LandingBegun||s_Director==null||camera!=s_Director.RenderCamera||s_Target==null||s_LastFrame==Time.frameCount)return;
            try{
                s_LastFrame=Time.frameCount;
                if(s_VideoTexture==null){s_VideoTexture=new Texture2D(Width,Height,TextureFormat.RGB24,false);Time.captureFramerate=RecordingRate;}
                RenderTexture previous=RenderTexture.active;
                try{RenderTexture.active=s_Target;s_VideoTexture.ReadPixels(new Rect(0,0,Width,Height),0,0);s_VideoTexture.Apply(false);}
                finally{RenderTexture.active=previous;}
                File.WriteAllBytes(Path.Combine(s_Output,"video","frame-"+s_VideoFrames.ToString("000000",CultureInfo.InvariantCulture)+(s_Exploration?".jpg":".png")),s_Exploration?s_VideoTexture.EncodeToJPG(94):s_VideoTexture.EncodeToPNG());
                if(s_Exploration){Body=s_Director.ExplorationBody;}
                var controller=s_Director.CameraController;
                var position=controller.Position;var rotation=controller.Rotation;
                double now=Time.realtimeSinceStartupAsDouble;
                double step=s_HasPrevious?SolarSystemMath.Difference(position,s_PreviousPosition).Length:0;
                double angle=s_HasPrevious?Quaternion.Angle(rotation,s_PreviousRotation):0;
                var offset=SolarSystemMath.Difference(position,s_Director.Position(Body));
                double altitude=controller.AltitudeAbove(Body,offset,s_Director);
                uint timings=0;
                if(FrameTimingManager.IsFeatureEnabled()){FrameTimingManager.CaptureFrameTimings();timings=FrameTimingManager.GetLatestTimings(1,s_Timings);}
                var dust=s_Surface.GetComponent<SolarMarsDust>();var particles=dust!=null?dust.Particles:null;
                s_Motion.AppendFormat(CultureInfo.InvariantCulture,"{0},{1},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R},{8},{9},{10},{11},\"{12}\",\"{13}\",\"{14}\",{15},{16},{17},{18:R},{19:R},{20:R},{21:R},{22:R},{23:R},{24:R},{25},{26},{27},{28},{29},{30},{31:R}\n",
                    s_VideoFrames,Time.frameCount,now,s_Director.CameraDeltaSeconds,(s_Exploration?s_Director.ExplorationProgressSeconds:s_Director.LandingElapsedSeconds),step,angle,altitude,s_Surface.Settled,
                    s_Surface.Terrain.PendingGeneration,s_Surface.Terrain.LastNotReadyCells,s_Surface.Terrain.LastDrawnCells,
                    position.X,position.Y,position.Z,Body,s_Exploration?s_Director.ExplorationStage:"Landing",s_Director.ExplorationVisited,rotation.x,rotation.y,rotation.z,rotation.w,s_HasPrevious?now-s_PreviousReal:0,timings>0?s_Timings[0].cpuFrameTime:-1,timings>0?s_Timings[0].gpuFrameTime:-1,s_Surface.NavigationReady,s_Surface.Terrain.DroppedClusters,s_Surface.Terrain.LastDescribeFailedCells,dust!=null&&dust.Active,particles!=null&&particles.Ready,particles!=null&&particles.Effect!=null?particles.Effect.aliveParticleCount:0,particles!=null?particles.Opacity:0);
                s_PreviousPosition=position;s_PreviousRotation=rotation;s_PreviousReal=now;s_HasPrevious=true;
                s_VideoFrames++;
                if(s_VideoFrames%300==0){File.WriteAllText(Path.Combine(s_Output,"motion.partial.csv"),s_Motion.ToString(),new UTF8Encoding(false));}
            }catch(Exception error){Finish(3,"video: "+error);}
        }

        private static void Finish(int code,string reason){
            if(!s_Active||s_Cleaning)return;
            s_Code=code;s_Reason=reason;s_Cleaning=true;
            if(s_CpuCapturePending)Omni.Editor.Performance.OmniProfilerCaptureSession.AbortActiveCapture(out _);
            if(s_Profile!=null){
                try{s_Profile.Complete(code,reason,s_Director!=null?s_Director.ExplorationVisited:0);}
                catch(Exception error){Debug.LogException(error);s_Code=3;s_Reason+="; profile write failed";}
                s_Profile=null;
            }
            if(s_Manual&&s_Director!=null){
                s_Report.AppendLine("Manual input: anyInputSeen="+s_Director.AnyInputSeen+" selected="+s_Director.SelectedBody+" target="+s_Director.CameraController.Target+" mode="+s_Director.CameraController.CurrentMode);
            }
            s_Report.AppendLine();s_Report.AppendLine("result: "+reason+" (exit "+code+")");
            try{File.WriteAllText(Path.Combine(s_Output,"report.txt"),s_Report.ToString(),new UTF8Encoding(false));File.WriteAllText(Path.Combine(s_Output,"motion.csv"),s_Motion.ToString(),new UTF8Encoding(false));}
            catch(Exception error){Debug.LogException(error);s_Code=3;s_Reason+="; report write failed";}
            RenderPipelineManager.endCameraRendering-=RecordFrame;
            if((!IsProfile||s_BatchOwned)&&s_Director!=null&&s_Director.RenderCamera!=null)s_Director.RenderCamera.targetTexture=s_PreviousTarget;
            if(!IsProfile)Time.captureFramerate=s_PreviousCaptureRate;
            if(s_Started&&s_Surface!=null){SolarSurfaceStreaming.UseAsyncLocalIo=s_PreviousAsyncIo;s_Surface.ProgressiveExplorationEnabled=s_PreviousProgressive;s_Surface.PrewarmEnabled=s_PreviousPrewarmEnabled;s_Surface.PrewarmCacheRoot=s_PreviousPrewarmCacheRoot;if(s_Surface.Terrain!=null){s_Surface.Terrain.CpuBuildBackend=s_PreviousTerrainBackend;s_Surface.Terrain.UseAsyncFramePreparation=s_PreviousAsyncFrames;s_Surface.Terrain.UsePreparedSampling=s_PreviousPreparedSampling;s_Surface.Terrain.VisibleGenerationFirst=s_PreviousVisibleScheduling;s_Surface.Terrain.UseLocalHeightBounds=s_PreviousLocalHeightBounds;}}
            if(s_HiddenRoots!=null)for(int i=0;i<s_HiddenRoots.Length;i++)if(s_HiddenRoots[i]!=null)s_HiddenRoots[i].SetActive(s_RootWasActive[i]);
            if(EditorApplication.isPlayingOrWillChangePlaymode)EditorApplication.isPlaying=false;
        }

        private static void CompleteCleanup(){
            if(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)return;
            if(VirtualGeometry.World.PlanetHeightTerrainSource.ActiveWorkerRequests!=0||Omni.Streaming.LocalIoDispatcher.ActiveWorkers!=0||Omni.Streaming.LocalIoDispatcher.ReservedBytes!=0)return;
            bool restored=false;
            try{
                if(s_Target!=null){s_Target.Release();UnityEngine.Object.DestroyImmediate(s_Target);s_Target=null;}
                if(s_VideoTexture!=null){UnityEngine.Object.DestroyImmediate(s_VideoTexture);s_VideoTexture=null;}
                bool dirty=false;for(int i=0;i<SceneManager.sceneCount;i++)dirty|=SceneManager.GetSceneAt(i).isDirty;
                if(dirty){s_Code=3;s_Reason+="; unsaved scene prevents restoration; no discard or save performed";}
                else{
                    bool hasSavedScene=false;foreach(var scene in s_PreviousScenes)hasSavedScene|=scene.isLoaded&&!string.IsNullOrEmpty(scene.path);
                    if(s_KeptUntitled.IsValid()&&s_KeptUntitled.isLoaded){
                        if(s_PlayScene.IsValid()&&s_PlayScene.isLoaded)EditorSceneManager.CloseScene(s_PlayScene,true);
                        SceneManager.SetActiveScene(s_KeptUntitled);
                    }
                    else if(s_BatchOwned&&!hasSavedScene)EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                    else EditorSceneManager.RestoreSceneManagerSetup(s_PreviousScenes);
                    restored=true;
                    var selection=new UnityEngine.Object[s_PreviousSelection.Length];
                    for(int i=0;i<selection.Length;i++)selection[i]=GlobalObjectId.GlobalObjectIdentifierToObjectSlow(s_PreviousSelection[i]);
                    Selection.objects=selection;
                }
                if(s_CpuCaptureSaved!=null)Omni.Editor.Performance.OmniProfilerCaptureExporter.ExportCapture(s_CpuCaptureSaved,Path.Combine(s_Output,"cpu-export"));
            }catch(Exception error){s_Code=3;s_Reason+="; cleanup: "+error;Debug.LogException(error);}
            finally{
                var completed=new Completion{id=s_Request?.id,body=Body.ToString(),reason=s_Reason,exitCode=s_Code,videoFrames=s_VideoFrames,sceneRestored=restored,nativeOwners=VirtualGeometry.World.PlanetCellNativeBuild.OwnerCount,nativePayloadBytes=VirtualGeometry.World.PlanetCellNativeBuild.AllocatedBytes,terrainWorkerRequests=VirtualGeometry.World.PlanetHeightTerrainSource.ActiveWorkerRequests,localIoWorkers=Omni.Streaming.LocalIoDispatcher.ActiveWorkers,localIoBytes=Omni.Streaming.LocalIoDispatcher.ReservedBytes};
                string json=JsonUtility.ToJson(completed,true);
                s_Active=false;s_Cleaning=false;SessionState.EraseString(RecoveryKey);
                try{
                    File.WriteAllText(Path.Combine(s_Output,"complete.json"),json);
                    File.WriteAllText(Path.Combine(Inbox,"complete-"+s_Request.id+".json"),json);
                    if(File.Exists(Path.Combine(Inbox,"active.json")))File.Delete(Path.Combine(Inbox,"active.json"));
                }catch(Exception error){Debug.LogError("[SolarLive] completion write failed: "+error);}
                Debug.Log("[SolarLive] completed "+json);
                if(s_BatchOwned){s_BatchOwned=false;EditorApplication.Exit(s_Code);}
            }
        }

        private static void BeforeReload(){
            if(!s_Active)return;
            Finish(3,"assembly reload interrupted the live check");
            if(s_Target!=null){s_Target.Release();UnityEngine.Object.DestroyImmediate(s_Target);s_Target=null;}
            if(s_VideoTexture!=null){UnityEngine.Object.DestroyImmediate(s_VideoTexture);s_VideoTexture=null;}
            // 予期しないコンパイルは結果へ明示し、自動でPlayへ戻らない。
            var recovery=new Recovery{id=s_Request.id,body=Body.ToString(),output=s_Output,captureRate=s_PreviousCaptureRate,frames=s_VideoFrames,keptSceneHandle=s_KeptUntitled.IsValid()?s_KeptUntitled.handle.GetRawData():0,scenes=new SceneRecord[s_PreviousScenes.Length],selection=new string[s_PreviousSelection.Length]};
            for(int i=0;i<recovery.scenes.Length;i++)recovery.scenes[i]=new SceneRecord{path=s_PreviousScenes[i].path,loaded=s_PreviousScenes[i].isLoaded,active=s_PreviousScenes[i].isActive};
            for(int i=0;i<recovery.selection.Length;i++)recovery.selection[i]=s_PreviousSelection[i].ToString();
            SessionState.SetString(RecoveryKey,JsonUtility.ToJson(recovery));
        }
        private static void Step(){
            if(!EditorApplication.isPlaying){return;}
            if(!s_Started){
                // 未保存の利用者Sceneを破棄せず保持し、診断中のCamera/Lightだけを重複描画から外す。
                if(s_KeptUntitled.IsValid()&&s_HiddenRoots==null){s_HiddenRoots=s_KeptUntitled.GetRootGameObjects();s_RootWasActive=new bool[s_HiddenRoots.Length];for(int i=0;i<s_HiddenRoots.Length;i++){s_RootWasActive[i]=s_HiddenRoots[i].activeSelf;s_HiddenRoots[i].SetActive(false);}}
                if(s_WaitingSince<0){s_WaitingSince=EditorApplication.timeSinceStartup;}
                s_Director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();
                s_Surface=UnityEngine.Object.FindAnyObjectByType<SolarSurfaceController>();
                s_Shading=UnityEngine.Object.FindAnyObjectByType<SolarSystemShading>();
                s_Exposure=UnityEngine.Object.FindAnyObjectByType<SolarSystemExposure>();
                // Play に入るときにスクリプトが再コンパイルされると(ドメインの再読み込みを切った Play)、Director の暦・時計(保存されない値)が失われたまま
                // Started だけが残る。その状態なら Play を出て入り直す(2 回目は再コンパイルが起きない)。
                if(s_Director!=null&&s_Director.Started&&(s_Director.Simulation==null||s_Director.Clock==null)){
                    Finish(3,"the director lost its runtime state; no automatic re-entry");return;
                }
                if(s_Director==null||!s_Director.Started||s_Surface==null||s_Shading==null){
                    if(EditorApplication.timeSinceStartup-s_WaitingSince>120){Finish(3,"the scene objects never became ready (director="+(s_Director!=null)+" surface="+(s_Surface!=null)+" shading="+(s_Shading!=null)+")");}
                    return;
                }
                s_Director.InputSuppressed=!s_Manual;
                s_PreviousAsyncIo=SolarSurfaceStreaming.UseAsyncLocalIo;SolarSurfaceStreaming.UseAsyncLocalIo=!s_Request.disableAsyncIo;
                s_PreviousPrewarmEnabled=s_Surface.PrewarmEnabled;s_PreviousPrewarmCacheRoot=s_Surface.PrewarmCacheRoot;
                s_PreviousProgressive=s_Surface.ProgressiveExplorationEnabled;s_Surface.ProgressiveExplorationEnabled=s_Request.progressive;
                s_Surface.PrewarmEnabled=!s_Request.disablePrewarm;s_Surface.PrewarmCacheRoot=s_Request.cacheRoot;
                if(s_Surface.Terrain!=null){s_PreviousTerrainBackend=s_Surface.Terrain.CpuBuildBackend;s_PreviousAsyncFrames=s_Surface.Terrain.UseAsyncFramePreparation;s_PreviousPreparedSampling=s_Surface.Terrain.UsePreparedSampling;s_PreviousVisibleScheduling=s_Surface.Terrain.VisibleGenerationFirst;s_PreviousLocalHeightBounds=s_Surface.Terrain.UseLocalHeightBounds;s_Surface.Terrain.UseAsyncFramePreparation=!s_Request.disableAsyncFrames;s_Surface.Terrain.UseLocalHeightBounds=!s_Request.disableLocalHeightBounds;s_Surface.Terrain.VisibleGenerationFirst=!s_Request.disableVisibleScheduling;s_Surface.Terrain.UsePreparedSampling=!s_Request.disablePreparedSampling;if(s_Request.terrainBackend!="default")s_Surface.Terrain.CpuBuildBackend=s_Request.terrainBackend=="jobs"?VirtualGeometry.World.PlanetCpuBuildBackend.Jobs:s_Request.terrainBackend=="jobs-managed"?VirtualGeometry.World.PlanetCpuBuildBackend.JobsManaged:VirtualGeometry.World.PlanetCpuBuildBackend.Legacy;}
                while(s_Surface.Prewarm.Events.TryDequeue(out _)){}
                s_Director.SetEpoch(Epoch);
                s_Director.Clock.SetPaused(true);
                Camera camera=s_Director.RenderCamera;
                s_PreviousTarget=camera.targetTexture;
                if(!s_Manual&&!IsProfile){s_Target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32){name="SurfacePlayCheck"};camera.targetTexture=s_Target;}
                if(IsProfile&&s_BatchOwned){s_Target=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32){name="SolarOwnedBatchProfile"};camera.targetTexture=s_Target;}
                s_Report.AppendLine("Solar surface play check  "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture));
                s_Report.AppendLine("graphics: "+SystemInfo.graphicsDeviceType+"  "+SystemInfo.graphicsDeviceName+"  epoch "+Epoch.ToString("O",CultureInfo.InvariantCulture));
                s_Started=true;s_TotalStart=EditorApplication.timeSinceStartup;s_Step=0;s_Placed=false;
                return;
            }
            if(EditorApplication.timeSinceStartup-s_TotalStart>CurrentTimeoutSeconds){Finish(2,"total timeout");return;}
            if(s_Manual){return;}
            if(s_Exploration){
                if(!s_LandingBegun){
                    if(!IsProfile)Time.captureFramerate=RecordingRate;
                    s_Director.LabelsVisible=false;s_Director.OrbitsVisible=false;s_Director.MinorBodiesVisible=false;
                    if(IsProfile&&s_Request.streamingTrace)SolarStreamingTrace.Start();
                    if(s_Request.body=="All"){s_Director.BeginExplorationTour();}else{s_Director.ExplorePlanet(Body);}
                    if(IsProfile)s_Profile=new SolarExplorationProfiler(s_Output,s_Request.id,s_Request.body,s_Director.RenderCamera);
                    s_LandingBegun=true;
                }
                if(!IsProfile&&s_Director.ExplorationRunning&&s_Director.ExplorationStage=="Observe"&&s_Director.ExplorationProgressSeconds>SolarSystemDirector.ExplorationObservationSeconds*.5&&s_LastVisited==s_Director.ExplorationVisited){
                    Body=s_Director.ExplorationBody;Capture((Body+"-near",0,0),EditorApplication.timeSinceStartup-s_TotalStart,false);s_Step++;s_LastVisited++;
                }
                if(IsProfile&&s_Request.cpuCapture&&!s_CpuCaptureStarted&&s_Director.ExplorationStage=="Descend"&&s_Director.ExplorationProgressSeconds>=s_Request.cpuCaptureStart){
                    s_CpuCaptureStarted=true;s_CpuCapturePending=true;string capturePath=Path.Combine(s_Output,"near-cpu.data");
                    Omni.Editor.Performance.OmniProfilerCaptureSession.BeginPlayModeCpuOnly(capturePath,1,16,(success,message)=>{s_CpuCapturePending=false;if(success)s_CpuCaptureSaved=capturePath;File.WriteAllText(Path.Combine(s_Output,"near-cpu-status.txt"),success+" "+message);});
                }
                if(!s_Director.ExplorationRunning){
                    int expected=s_Request.body=="All"?8:1;
                    s_Report.AppendLine("Exploration visited="+s_Director.ExplorationVisited+" expected="+expected+" failure="+s_Director.ExplorationFailure);
                    Finish(s_Director.ExplorationVisited==expected&&s_Director.ExplorationFailure==null?0:2,"exploration finished");
                }
                return;
            }
            if(s_Step>=Steps.Length){
                // 着陸の入口（BeginLanding）: 軌道の遠くから呼び、降りる途中と着いた後を撮る。
                if(!LandingStep()){return;}
                Finish(0,"done");return;
            }
            if(!s_Placed){
                Place(Steps[s_Step]);
                s_Placed=true;s_StableFrames=0;s_StepStart=EditorApplication.timeSinceStartup;
                return;
            }
            // 時計を止めているので天体は動かないが、地表の地面の高さが届くと最低高度が変わる。低い段階は毎フレーム置き直す。
            if(Steps[s_Step].Altitude>0){Place(Steps[s_Step]);}
            var terrain=s_Surface.Terrain;
            bool settled=true;
            if(s_Surface.State!=SolarSurfaceState.Far&&terrain!=null&&terrain.isActiveAndEnabled){
                settled=terrain.PendingGeneration==0&&terrain.LastNotReadyCells==0&&terrain.CellsInFlight==0;
            }
            // 10R より近い段階は地形だけを描く状態(Near)まで待つ。遠い段階(12R)はメッシュ球のまま。
            bool expectNear=Steps[s_Step].Altitude>-10;
            if(expectNear&&s_Surface.State!=SolarSurfaceState.Near){settled=false;}
            s_StableFrames=settled?s_StableFrames+1:0;
            double waited=EditorApplication.timeSinceStartup-s_StepStart;
            bool timeout=waited>StepTimeoutSeconds;
            if((s_StableFrames>=10&&waited>1.5)||timeout){
                Capture(Steps[s_Step],waited,timeout);
                s_Step++;s_Placed=false;
            }
        }

        // 着陸の確認の撮影時刻（着陸の進み。SolarSystemDirector.LandingElapsedSeconds）。地形が追いつくまで進みが止まるので、実時間ではなく進みで撮る。
        private static readonly double[] LandingTimes={3,8,SolarSystemDirector.LandingSeconds-0.05};
        private static bool s_LandingBegun;
        private static double s_LandingStartReal;
        private static int s_LandingIndex;

        // true = 着陸の確認が終わった。
        private static bool LandingStep(){
            double now=EditorApplication.timeSinceStartup;
            if(!s_LandingBegun){
                // 太陽の遠景から月へ飛び、着陸する（入口は HUD の「着陸」ボタンと同じ BeginLanding）。
                s_Director.CameraController.PlaceRelative(SolarBody.Earth,new Double3(0,0,-4*s_Director.Radius(SolarBody.Earth)),s_Director);
                if(!s_Director.CanLand(Body)){Finish(3,"the body cannot be landed on (no surface probe)");return false;}
                // 着陸の地点を指定して(-surfaceLandingLat/-surfaceLandingLon、度)、地点・仰角・露出の切り分けに使う。無ければ DaysideDirection(HUD と同じ)。
                string landingLat=Argument("-surfaceLandingLat"),landingLon=Argument("-surfaceLandingLon");
                if(!string.IsNullOrEmpty(landingLat)&&!string.IsNullOrEmpty(landingLon)){
                    s_Director.BeginLanding(Body,double.Parse(landingLat,CultureInfo.InvariantCulture),double.Parse(landingLon,CultureInfo.InvariantCulture));
                }else{s_Director.BeginLanding(Body);}
                s_LandingBegun=true;s_LandingStartReal=now;s_LandingIndex=0;
                s_Report.AppendLine();s_Report.AppendLine("[landing] BeginLanding("+Body+") from 4 radii; landing seconds="+SolarSystemDirector.LandingSeconds.ToString("0",CultureInfo.InvariantCulture));
                return false;
            }
            double elapsed=s_Director.LandingElapsedSeconds;
            if(now-s_LandingStartReal>StepTimeoutSeconds*4){Finish(2,"landing timeout (progress "+elapsed.ToString("0.0",CultureInfo.InvariantCulture)+" s)");return false;}
            if(s_LandingIndex<LandingTimes.Length&&elapsed>=LandingTimes[s_LandingIndex]){
                var name="landing-t"+LandingTimes[s_LandingIndex].ToString("0",CultureInfo.InvariantCulture);
                Capture((name,0,0),now-s_LandingStartReal,false);
                s_Step++;s_LandingIndex++;
            }
            if(s_LandingIndex>=LandingTimes.Length){
                // 最後の撮影は着陸の終わりの直前。着陸が終わる（Director が降下を外す）まで待ってから判定する。
                if(s_Director.LandingBody.HasValue){return false;}
                SolarSystemCameraController camera=s_Director.CameraController;
                Double3 offset=SolarSystemMath.Difference(camera.Position,s_Director.Position(Body));
                double altitude=camera.AltitudeAbove(Body,offset,s_Director);
                bool landed=!s_Director.LandingBody.HasValue&&altitude<s_Surface.EyeHeightMeters+3&&altitude>s_Surface.EyeHeightMeters-0.5;
                s_Report.AppendLine("[landing] final altitude(ground)="+altitude.ToString("0.###",CultureInfo.InvariantCulture)+" m  landed="+landed+"  state="+s_Surface.State);
                if(!landed){Finish(2,"the landing did not end at eye height on the ground");return false;}
                return true;
            }
            return false;
        }

        // 段階の姿勢: 太陽高度 約 35° の地点の真上(高い段階は天体の中心を見る、低い段階は地平線の少し下を見る)。
        private static void Place((string Name,double Altitude,double Pitch) step){
            SolarBody body=Body;
            Vector4 sun=s_Shading.Data.Sun[(int)body];
            Double3 sunLocal=new Double3(sun.x,sun.y,sun.z).Normalized;
            Double3 side=Double3.Cross(sunLocal,new Double3(0,1,0));
            if(side.Length<1e-6){side=new Double3(1,0,0);}
            side=side.Normalized;
            // 太陽の方向から 55° 傾けた地点(太陽高度 35°)。
            double tilt=55*Math.PI/180;
            Double3 up=(sunLocal*Math.Cos(tilt)+Double3.Cross(side,sunLocal).Normalized*Math.Sin(tilt)).Normalized;
            Double3 east=Double3.Cross(new Double3(0,1,0),up);
            if(east.Length<1e-6){east=new Double3(1,0,0);}
            east=east.Normalized;
            double pitch=step.Pitch*Math.PI/180;
            Double3 forward=(east*Math.Cos(pitch)-up*Math.Sin(pitch)).Normalized;
            Double3 cameraUp=(up*Math.Cos(pitch)+east*Math.Sin(pitch)).Normalized;
            double radius=s_Director.Radius(body);
            double altitude=step.Altitude>0?step.Altitude:-step.Altitude*radius;
            s_Director.CameraController.PlaceOnSurface(body,up,altitude,forward,cameraUp,s_Director);
        }

        private static void Capture((string Name,double Altitude,double Pitch) step,double waited,bool timeout){
            RenderTexture previous=RenderTexture.active;
            RenderTexture.active=s_Target;
            var texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false);
            texture.ReadPixels(new Rect(0,0,Width,Height),0,0);texture.Apply();
            RenderTexture.active=previous;
            Color32[] pixels=texture.GetPixels32();
            int lit=0,magenta=0;double luminance=0;
            foreach(Color32 p in pixels){
                if(p.r>200&&p.b>200&&p.g<40){magenta++;continue;}
                int sum=p.r+p.g+p.b;
                if(sum>=24){lit++;luminance+=0.2126*p.r+0.7152*p.g+0.0722*p.b;}
            }
            // 手前の地面の帯(画面の下 5%〜40%。ReadPixels は下の行から)の輝度の平均と、赤・緑・青の平均(暗さの原因を地点の色・照明・露出に切り分ける)。
            double groundLuminance=0,groundRed=0,groundGreen=0,groundBlue=0;int groundCount=0;
            for(int y=(int)(Height*0.05);y<(int)(Height*0.40);y++){
                for(int x=0;x<Width;x++){
                    Color32 p=pixels[y*Width+x];
                    groundLuminance+=0.2126*p.r+0.7152*p.g+0.0722*p.b;groundRed+=p.r;groundGreen+=p.g;groundBlue+=p.b;groundCount++;
                }
            }
            string file=Path.Combine(OutputFolder,"step-"+s_Step.ToString("00",CultureInfo.InvariantCulture)+"-"+step.Name+".png");
            File.WriteAllBytes(file,texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            var terrain=s_Surface.Terrain;
            SolarSystemCameraController camera=s_Director.CameraController;
            Double3 offset=SolarSystemMath.Difference(camera.Position,s_Director.Position(Body));
            double altitude=camera.AltitudeAbove(Body,offset,s_Director);
            s_Report.AppendLine();
            s_Report.AppendLine("[step "+s_Step+"] "+step.Name+"  waited="+waited.ToString("0.0",CultureInfo.InvariantCulture)+" s"+(timeout?"  TIMEOUT":""));
            s_Report.AppendLine("  surface: state="+s_Surface.State+" body="+(s_Surface.ActiveBody?.ToString()??"-")+" failure="+(s_Surface.Failure??"none")+
                "  altitude(ground)="+altitude.ToString("0.###",CultureInfo.InvariantCulture)+" m  locked="+camera.BodyLocked);
            if(terrain!=null&&terrain.isActiveAndEnabled){
                s_Report.AppendLine("  terrain: drawn="+terrain.LastDrawnCells+" notReady="+terrain.LastNotReadyCells+" pending="+terrain.PendingGeneration+" inFlight="+terrain.CellsInFlight+
                    " built="+terrain.BuiltCells+" fromHeightSource="+terrain.CellsFromHeightSource+" failed="+terrain.FailedCells+" pool="+terrain.UsedSlots+"/"+terrain.PoolCapacity+
                    " starved="+terrain.StarvedRequests+" levels="+terrain.DescribeSelectedLevels());
            }
            // 足元の緯度経度(天体固定)、太陽高度、視線と太陽の水平方位の差、露出(実・目標)、太陽の放射照度、AlbedoFor が選ぶ反射率。
            try{
                Matrix3 toWorld=s_Director.BodyToWorld(Body);
                Double3 upLocal=(toWorld.Transposed*offset).Normalized;
                Vector4 sun4=s_Shading.Data.Sun[(int)Body];
                Double3 sunLocal=new Double3(sun4.x,sun4.y,sun4.z).Normalized;
                Vector3 forwardWorld=s_Director.RenderCamera.transform.forward;
                Double3 forwardLocal=toWorld.Transposed*new Double3(forwardWorld.x,forwardWorld.y,forwardWorld.z);
                double sunSin=Math.Max(-1,Math.Min(1,Double3.Dot(upLocal,sunLocal)));
                Double3 sunHorizontal=sunLocal-upLocal*sunSin;
                Double3 forwardHorizontal=forwardLocal-upLocal*Double3.Dot(forwardLocal,upLocal);
                double azimuth=double.NaN;
                if(sunHorizontal.Length>1e-9&&forwardHorizontal.Length>1e-9){azimuth=Math.Acos(Math.Max(-1,Math.Min(1,Double3.Dot(sunHorizontal.Normalized,forwardHorizontal.Normalized))))*180/Math.PI;}
                double radius=s_Director.Radius(Body);
                float albedoUsed=SolarSystemExposure.AlbedoFor(Body,(offset.Length-radius)/radius,camera.Surface);
                s_Report.AppendLine("  lighting: lat="+(Math.Asin(upLocal.Y)*180/Math.PI).ToString("0.00",CultureInfo.InvariantCulture)+" lon="+(Math.Atan2(upLocal.Z,upLocal.X)*180/Math.PI).ToString("0.00",CultureInfo.InvariantCulture)+
                    " sunElevation="+(Math.Asin(sunSin)*180/Math.PI).ToString("0.0",CultureInfo.InvariantCulture)+" sunAzimuthFromView="+azimuth.ToString("0",CultureInfo.InvariantCulture)+
                    " ev(current/target)="+(s_Exposure!=null?s_Exposure.CurrentEv.ToString("0.00",CultureInfo.InvariantCulture)+"/"+s_Exposure.TargetEv.ToString("0.00",CultureInfo.InvariantCulture):"-")+
                    " irradiance="+sun4.w.ToString("0.000",CultureInfo.InvariantCulture)+" albedoUsedForExposure="+albedoUsed.ToString("0.000",CultureInfo.InvariantCulture));
                s_Report.AppendLine("  groundBand: meanLuminance="+(groundCount>0?groundLuminance/groundCount:0).ToString("0.0",CultureInfo.InvariantCulture)+
                    " rgb=("+(groundCount>0?groundRed/groundCount:0).ToString("0",CultureInfo.InvariantCulture)+","+(groundCount>0?groundGreen/groundCount:0).ToString("0",CultureInfo.InvariantCulture)+","+(groundCount>0?groundBlue/groundCount:0).ToString("0",CultureInfo.InvariantCulture)+")");
            }catch(Exception error){s_Report.AppendLine("  lighting: (not available: "+error.GetType().Name+")");}
            s_Report.AppendLine("  image: lit="+(100.0*lit/pixels.Length).ToString("0.0",CultureInfo.InvariantCulture)+"%  magenta="+(100.0*magenta/pixels.Length).ToString("0.00",CultureInfo.InvariantCulture)+
                "%  meanLuminance(lit)="+(lit>0?luminance/lit:0).ToString("0.0",CultureInfo.InvariantCulture)+"  -> "+file);
            Debug.Log("[SurfacePlayCheck] step "+s_Step+" "+step.Name+" state="+s_Surface.State+" lit="+(100.0*lit/pixels.Length).ToString("0.0",CultureInfo.InvariantCulture)+"%");
        }

    }
}
