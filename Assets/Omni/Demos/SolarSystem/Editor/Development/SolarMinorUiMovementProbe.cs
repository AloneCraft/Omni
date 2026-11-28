// コンパイル前候補。共有Assets/Editorへ未適用。UI Toolkit dispatchであり実OS入力試験ではない。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using Omni.SolarSystem.Exploration.Ui;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using L=Omni.Logical;

namespace Omni.SolarSystem.Editor{
    /// <summary>保存済みSolarSceneの所有Playで共通UIから実Logical Camera移動までを有限時間で観測するEditor host。</summary>
    [InitializeOnLoad]
    public static class SolarMinorUiMovementProbe{
        const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        const string Stage="TestResults/ChatConsolidation/20261026-163640/Execution02/SolarMinorUiMovementProbe";
        const string StateKey="SolarMinorUiMovementProbe.State",OutputKey="SolarMinorUiMovementProbe.Output";
        const double PhaseSeconds=30;
        static Result result;static string output;static double deadline;static int lastFrame=-1,renderedFrame=-1,stable;
        static SolarSystemDirector director;static SolarCatalogRuntimeHost host;static IExplorationSession session;static VisualElement root;
        static SolarExplorationCatalog catalog;static SolarMinorNavigation navigation;static Camera camera;static L.Transform cameraPose;
        static ExplorationTarget sedna,eris;static string expectedSelection,poseBefore,moveStartPose,cancelPose;
        static SolarMinorBodySystem causalOwner;static bool causalLeaseHeld;
        static bool historyDuringMove;static int halfSecond=-1;
        [Serializable] sealed class Observation{
            public string phase,selection,navigationId,cameraId,poseRaw,button,limitations;
            public int frame,row,callbacks,rootTrickle;public bool active,moving,canLand,descriptorCanLand;
            public double elapsed,duration,distance,expectedDistance,distanceError,angleDegrees;
        }
        [Serializable] sealed class CaptureRecord{
            public string name,id,file,sha256,poseRaw,causalPhase,ownerId,cameraState;public int toggleFrame;public bool masked;public int row,width,height,expectedWidth,expectedHeight,requestFrame,requestCameraRenderedFrame,latestCameraRenderedFrame,completedFrame;
            public double ttSeconds,distance;public bool requestIssued,captured;public bool nearSubmitted;public int nearFrame=-1,nearSnapshotFrame=-1;public string nearCamera,nearFailure;
        }
        [Serializable] sealed class Result{
            public string status="Running",phase="entering",error="",project,sceneGeneration,hostId,cameraId,sednaId,erisId;
            public string rawBefore,rawAfter,sceneShaBefore,sceneShaAfter,metaShaBefore,metaShaAfter,settingsShaBefore,settingsShaAfter;
            public string originalRuntimeQuery,originalRuntimeProfile,restoreMode="OwnedPlayExitSceneReload";
            public string mode="default",captureTargetId="",captureMoveStartPose="",capturePoseBefore="";
            public string causalOwnerId="",causalToken="",causalPose="",causalStep="",causalCameraState="",maskCleanup="Unrun";
            public int causalRow=-1,causalToggleFrame=-1,causalWidth,causalHeight;public double causalTt;public bool causalMasked;
            public string probeSourceHash,bodySystemSourceHash,pointShaderSourceHash;
            public long pendingLength=-1,pendingWriteTicks;public int pendingStable;
            public List<CaptureRecord> captures=new List<CaptureRecord>();
            public bool dirtyBefore,dirtyAfter,playOptionsEnabledBefore,changedSceneReload,playObserved,optionsRestored;
            public int pid,playOptionsBefore,playOptionsDuring;public double deadline;
            public string cleanup="Unrun",selection="Unrun",history="Unrun",frame="Unrun",approach="Unrun",cancel="Unrun";
            public List<Observation> observations=new List<Observation>();
            public string evidence="API selection/history/cancel; UI Toolkit Space KeyDown/KeyUp dispatch target activation + Logical Camera pose; OS input, input focus, View link and GPU image are separate gates.";
        }
        static SolarMinorUiMovementProbe(){EditorApplication.update+=Tick;EditorApplication.quitting+=OnQuit;AssemblyReloadEvents.beforeAssemblyReload+=BeforeReload;}
        static string State{get=>SessionState.GetString(StateKey,"");set=>SessionState.SetString(StateKey,value);}
        /// <summary>保存済み結果だけを返し、ログcallbackや状態getterから試験を進めない。</summary>
        public static string Status()=>string.IsNullOrEmpty(State)?"idle "+SessionState.GetString(OutputKey,""):State+" "+SessionState.GetString(OutputKey,"");
        public static string Start(string runId,int expectedPid)=>StartCore(runId,expectedPid,"default");
        /// <summary>所有 Play 内の自然 Game View を診断用 PNG に記録する。</summary>
        public static string StartCapture(string runId,int expectedPid)=>StartCore(runId,expectedPid,"capture");
        /// <summary>同じ所有Play/TT/poseで A1/A2/B/A3 を保存する。PNG receiptはGPU合格ではない。</summary>
        public static string StartCausalCapture(string runId,int expectedPid)=>StartCore(runId,expectedPid,"causal");
        static bool CaptureMode=>result!=null&&(result.mode=="capture"||result.mode=="causal");
        static string StartCore(string runId,int expectedPid,string mode){
            Require(string.IsNullOrEmpty(State),"probe already active");Require(Regex.IsMatch(runId??"","^[A-Za-z0-9-]{1,64}$"),"invalid run id");
            Require(Process.GetCurrentProcess().Id==expectedPid,"Editor PID mismatch");Require(!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating,"Editor not idle");
            string project=Path.GetFullPath(Path.GetDirectoryName(Application.dataPath));Require(string.Equals(project,@"G:\Unity\6.6\Omni",StringComparison.OrdinalIgnoreCase),"wrong project");
            Scene scene=SceneManager.GetActiveScene();Require(SceneManager.sceneCount==1&&scene.path==ScenePath&&!scene.isDirty,"one clean saved SolarSystem scene required");
            output=Path.Combine(project,Stage,"runs",runId);Require(!Directory.Exists(output)&&!File.Exists(output),"run already exists");Directory.CreateDirectory(output);
            result=new Result{pid=expectedPid,project=project,dirtyBefore=scene.isDirty,rawBefore=RawScene(),sceneShaBefore=Hash(ScenePath),metaShaBefore=Hash(ScenePath+".meta"),settingsShaBefore=Hash("ProjectSettings/EditorSettings.asset")};
            if(mode!="default"){result.mode=mode;result.evidence="Diagnostic ScreenCapture only; target presence, geometry, OS input and GPU correctness are not established.";}
            result.probeSourceHash=Hash("Assets/Omni/Demos/SolarSystem/Editor/SolarMinorUiMovementProbe.cs");
            result.bodySystemSourceHash=Hash("Assets/Omni/Demos/SolarSystem/Runtime/Presentation/SolarMinorBodySystem.cs");
            result.pointShaderSourceHash=Hash("Assets/Omni/Demos/SolarSystem/Shaders/SolarMinorBodyPoints.shader");
            result.playOptionsEnabledBefore=EditorSettings.enterPlayModeOptionsEnabled;result.playOptionsBefore=(int)EditorSettings.enterPlayModeOptions;
            result.playOptionsDuring=result.playOptionsBefore&~(int)EnterPlayModeOptions.DisableSceneReload;result.changedSceneReload=result.playOptionsEnabledBefore&&result.playOptionsDuring!=result.playOptionsBefore;
            File.WriteAllText(Path.Combine(output,"raw-before.txt"),result.rawBefore);File.Copy("ProjectSettings/EditorSettings.asset",Path.Combine(output,"EditorSettings-before.asset"),false);
            SessionState.SetString(OutputKey,output);SetPhase("entering");
            lastFrame=-1;renderedFrame=-1;stable=0;historyDuringMove=false;halfSecond=-1;
            try{if(result.changedSceneReload)EditorSettings.enterPlayModeOptions=(EnterPlayModeOptions)result.playOptionsDuring;
                Require(!EditorSettings.enterPlayModeOptionsEnabled||(EditorSettings.enterPlayModeOptions&EnterPlayModeOptions.DisableSceneReload)==0,"scene reload lease failed");EditorApplication.isPlaying=true;}
            catch(Exception e){result.status="Failed";result.error=e.ToString();BeginExit();}
            return Status();
        }
        /// <summary>所有Playだけを取り消す。異なるScene世代へは停止操作を送らない。</summary>
        public static string Cancel(){Resume();if(result!=null&&!string.IsNullOrEmpty(State)){result.status="Cancelled";result.error="explicit cancellation";BeginExit();}return Status();}
        /// <summary>外部停止後/終了timeout後の復元を明示的に再確認する固定command。</summary>
        public static string Cleanup(){Resume();Require(result!=null&&!string.IsNullOrEmpty(State),"no owned run");BeginExit();return Status();}
        static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        static string Hash(string path){using(var stream=File.OpenRead(path))using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();}
        static string RawScene(){return string.Join("\n",UnityEngine.Object.FindObjectsByType<L.Transform>(FindObjectsInactive.Include).Where(t=>t.gameObject.scene.IsValid()&&t.gameObject.scene.path==ScenePath).Select(t=>GlobalObjectId.GetGlobalObjectIdSlow(t)+" "+EditorJsonUtility.ToJson(t)).OrderBy(s=>s,StringComparer.Ordinal));}
        static void Save(){if(result!=null&&output!=null){result.deadline=deadline;File.WriteAllText(Path.Combine(output,"progress.json"),JsonUtility.ToJson(result,true));}}
        static void SetPhase(string phase){State=phase;result.phase=phase;deadline=EditorApplication.timeSinceStartup+PhaseSeconds;Save();}
        static void Resume(){if(result!=null)return;output=SessionState.GetString(OutputKey,"");if(string.IsNullOrEmpty(output))return;string path=Path.Combine(output,"progress.json");if(File.Exists(path)){result=JsonUtility.FromJson<Result>(File.ReadAllText(path));deadline=result.deadline;}}
        static bool nearSubmitted;static int nearFrame=-1,nearSnapshotFrame=-1;static string nearCamera,nearFailure;
        static void RenderEnded(ScriptableRenderContext context,Camera rendered){
            if(rendered!=camera)return;renderedFrame=Time.frameCount;
            if(CaptureMode&&director!=null&&director.MinorBodies!=null){
                var minor=director.MinorBodies;nearSubmitted=minor.SelectedNearSubmitted;nearFrame=minor.SelectedNearFrame;
                nearSnapshotFrame=minor.SelectedNearSnapshotFrame;nearCamera=minor.SelectedNearCamera;nearFailure=minor.SelectedNearFailure;
            }
        }
        static void Detach(){RenderPipelineManager.endCameraRendering-=RenderEnded;}
        static bool SameOwnedScene()=>SceneManager.sceneCount==1&&SceneManager.GetActiveScene().path==ScenePath&&SceneManager.GetActiveScene().handle.GetRawData().ToString(CultureInfo.InvariantCulture)==result.sceneGeneration;
        static void Identity(){
            Require(Process.GetCurrentProcess().Id==result.pid&&EditorApplication.isPlaying&&SameOwnedScene(),"owned Play/Scene generation lost");
            Require(director!=null&&host!=null&&host.GetEntityId().ToString()==result.hostId&&ReferenceEquals(host.Session,session)&&ReferenceEquals(host.Root,root)&&root.panel!=null,"host/session/View generation lost");
            Require(camera!=null&&director.RenderCamera==camera&&camera.GetEntityId().ToString()==result.cameraId&&cameraPose==director.CameraPose,"render camera generation lost");
            Require(string.IsNullOrEmpty(director.CatalogMinorNavigationFailure),"minor navigation failed: "+director.CatalogMinorNavigationFailure);
        }
        static T Field<T>(object value,string name){var field=value?.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic);Require(field!=null,"missing private field "+name);object found=field.GetValue(value);Require(found is T,"unavailable field "+name);return (T)found;}
        static string RawPose(){Require(cameraPose!=null,"camera pose unavailable");return EditorJsonUtility.ToJson(cameraPose);}
        static string CurrentId()=>session.Current?.Id.Value??"";
        static Button Button(string name){var b=root.Q<Button>(name);Require(b!=null&&b.panel!=null&&b.enabledInHierarchy,"button unavailable: "+name);return b;}
        static void Submit(Button button,string expectedId=null){
            Identity();string raw=RawPose();int changed=0,trickle=0;
            EventCallback<KeyDownEvent> observe=evt=>{if(evt.target==button&&evt.keyCode==KeyCode.Space)trickle++;};Action notification=()=>changed++;
            root.RegisterCallback(observe,TrickleDown.TrickleDown);session.Changed+=notification;
            try{using(var evt=KeyDownEvent.GetPooled(Event.KeyboardEvent("space"))){evt.target=button;button.SendEvent(evt);}}
            finally{using(var evt=KeyUpEvent.GetPooled(Event.KeyboardEvent("space"))){evt.target=button;button.SendEvent(evt);}root.UnregisterCallback(observe,TrickleDown.TrickleDown);session.Changed-=notification;}
            Require(changed==1&&trickle==1,"Space dispatch must reach root and notify session once: "+button.name);
            // callbacks は session Changed 数、rootTrickle は Space KeyDown の到達数。
            result.observations.Add(new Observation{phase=State,button=button.name,callbacks=changed,rootTrickle=trickle,selection=CurrentId(),frame=Time.frameCount,poseRaw=RawPose()});
            if(expectedId!=null)Require(CurrentId()==expectedId,"unexpected UI selection after Button callback");
            // 同期イベント自体でcameraを飛ばさない。自然Updateによる移動は別frameで観測する。
            Require(RawPose()==raw,"UI event changed camera raw pose synchronously");Save();
        }
        static void Query(string text){var field=root.Q<TextField>("catalog-query");Require(field!=null&&field.panel!=null,"query field unavailable");field.value=text;Require(session.Query==text,"TextField value callback did not update query");}
        static ExplorationTarget Find(string name){var rows=session.Page.Items.Where(t=>Regex.IsMatch(t.Name,"(?<![A-Za-z])"+Regex.Escape(name)+"(?![A-Za-z])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)).ToArray();Require(rows.Length==1,"unique canonical name row in query page required: "+name);var target=rows[0];Require(target.MinorRow>=0&&target.LegacyBody<0&&catalog.MinorId(target.MinorRow)==target.Id&&SolarMinorPositionResolver.MatchesRenderedTable(catalog,target,director.MinorBodies.Table),"canonical SMB/render row mismatch");return target;}
        static void Availability(){
            Require(session.Current?.Id==sedna.Id&&!session.CanExecute(ExplorationCommand.Land),"minor CanLand must be false");
            // descriptor の将来能力と現在の navigator による Land 実行可否は別の契約。
            Require(root.Q<Button>("catalog-command-land")==null,"legacy Land button must be absent");
            string expected=SolarSystemStrings.Language==SolarLanguage.Japanese?"地表への降下・着陸は未対応です。":"Surface descent and landing are unavailable.";
            Require(root.Query<Label>().ToList().Any(label=>label.text!=null&&label.text.Contains(expected)),"unavailable surface label missing");
        }
        static Observation Sample(double expected=0){
            Require(SolarMinorPositionResolver.MatchesRenderedTable(catalog,sedna,director.MinorBodies.Table),"render row changed");
            Require(SolarMinorPositionResolver.TryPosition(catalog,sedna,director.Clock.TtSeconds,director.Position,out var center),"minor center unavailable");
            // 巨大absolute位置をdoubleへ落とさず、Logical差分を取ってから相対offsetだけを変換する。
            var relative=SolarSystemMath.Difference(cameraPose.LocalPosition,center);Require(relative.IsFinite&&relative.Length>0,"relative camera offset invalid");
            Require(cameraPose.LocalPosition.Equals(director.CameraController.Position),"actual camera pose did not receive Controller position");
            Require(cameraPose.LocalRotation.TryToFloat4(out float qx,out float qy,out float qz,out float qw),"actual Logical camera rotation unavailable");
            var f=new Quaternion(qx,qy,qz,qw)*Vector3.forward;var forward=new Double3(f.x,f.y,f.z).Normalized;
            double angle=Math.Acos(Math.Clamp(Double3.Dot(forward,-relative.Normalized),-1,1))*180/Math.PI;
            var o=new Observation{phase=State,frame=Time.frameCount,cameraId=camera.GetEntityId().ToString(),selection=CurrentId(),navigationId=navigation.TargetId.Value,row=director.CatalogMinorNavigationRow,active=director.CatalogMinorNavigationActive,moving=director.CatalogNavigationMoving,elapsed=Field<double>(navigation,"elapsed"),duration=Field<double>(navigation,"duration"),distance=relative.Length,expectedDistance=expected,distanceError=expected>0?relative.Length-expected:0,angleDegrees=angle,poseRaw=RawPose(),canLand=session.CanExecute(ExplorationCommand.Land),descriptorCanLand=sedna.CanLand};
            result.observations.Add(o);Save();return o;
        }
        static void BeginMove(ExplorationCommand command,string phase){Availability();Require(command==ExplorationCommand.Frame||command==ExplorationCommand.Approach,"unexpected activation action");moveStartPose=RawPose();if(CaptureMode){result.captureMoveStartPose=moveStartPose;result.captureTargetId=sedna.Id.Value;}Submit(Button("catalog-target-"+sedna.Id.Value),sedna.Id.Value);Require(session.LastActivationAction==(command==ExplorationCommand.Frame?ExplorationAction.Frame:ExplorationAction.Approach),"unexpected activation cycle action");Require(navigation.Active&&navigation.TargetId==sedna.Id&&director.CatalogMinorNavigationRow==sedna.MinorRow,"UI command did not reach correct runtime minor driver");halfSecond=-1;SetPhase(phase);Sample();}
        static bool Arrived(double expected,double duration){
            Require(navigation.Active&&navigation.TargetId==sedna.Id&&director.CatalogMinorNavigationRow==sedna.MinorRow,"active movement target changed");
            double elapsed=Field<double>(navigation,"elapsed");if((int)(elapsed*2)!=halfSecond||!navigation.Moving){halfSecond=(int)(elapsed*2);Sample();}
            if(navigation.Moving)return false;
            var o=Sample(expected);Require(o.duration==duration&&o.elapsed==duration,"wrong movement duration");if(State!="frame-cycle")Require(RawPose()!=moveStartPose,"actual camera did not move");
            Require(Math.Abs(o.distanceError)<=Math.Max(.02,expected*1e-8)&&o.angleDegrees<=.1,"camera endpoint distance/aim mismatch");return true;
        }
        static void HistoryDuringFrame(){
            string id=navigation.TargetId.Value;int row=director.CatalogMinorNavigationRow;string raw=RawPose();double elapsed=Field<double>(navigation,"elapsed");
            Require(session.Select(eris.Id)&&session.Execute(ExplorationCommand.Back)&&CurrentId()==sedna.Id.Value&&session.Execute(ExplorationCommand.Forward)&&CurrentId()==eris.Id.Value&&session.Execute(ExplorationCommand.Back)&&CurrentId()==sedna.Id.Value,"API history setup failed");
            Require(navigation.Active&&navigation.Moving&&navigation.TargetId.Value==id&&director.CatalogMinorNavigationRow==row&&Field<double>(navigation,"elapsed")==elapsed&&RawPose()==raw,"selection/history altered active movement");result.history="Observed";
        }
        // capture mode はDomain Reload後も保存したIDと所有世代を照合し、同期中の変更はしない。
        static void ResumeCaptureBindings(){
            if(!CaptureMode||!result.playObserved||director!=null)return;
            Require(result.mode!="causal","causal bindings lost after reload; reacquisition prohibited");
            Require(EditorApplication.isPlaying&&SameOwnedScene(),"capture owner Scene unavailable after reload");
            var directors=UnityEngine.Object.FindObjectsByType<SolarSystemDirector>(FindObjectsInactive.Exclude);
            var hosts=UnityEngine.Object.FindObjectsByType<SolarCatalogRuntimeHost>(FindObjectsInactive.Exclude);
            Require(directors.Length==1&&hosts.Length==1,"capture owner unavailable after reload");
            director=directors[0];host=hosts[0];session=host.Session;root=host.Root;
            Require(director.gameObject.scene==SceneManager.GetActiveScene()&&host.gameObject.scene==SceneManager.GetActiveScene()&&
                host.GetEntityId().ToString()==result.hostId&&session!=null&&root?.panel!=null,"capture host generation changed");
            catalog=Field<SolarExplorationCatalog>(host,"m_Catalog");navigation=Field<SolarMinorNavigation>(director,"m_CatalogMinorNavigation");
            var bound=Field<IExplorationNavigator>(session,"navigator");
            Require(bound is SolarCatalogNavigator&&ReferenceEquals(Field<SolarSystemDirector>(bound,"director"),director)&&ReferenceEquals(Field<SolarExplorationCatalog>(bound,"catalog"),catalog),"capture session binding changed");
            camera=director.RenderCamera;cameraPose=director.CameraPose;
            Require(director.Started&&director.InputSuppressed&&camera!=null&&camera.GetEntityId().ToString()==result.cameraId&&cameraPose!=null&&director.Clock!=null&&director.Clock.Paused,"capture camera or frozen clock changed");
            if(!string.IsNullOrEmpty(result.sednaId))sedna=catalog.Get(new ExplorationTargetId(result.sednaId));
            if(!string.IsNullOrEmpty(result.erisId))eris=catalog.Get(new ExplorationTargetId(result.erisId));
            if(!string.IsNullOrEmpty(result.captureTargetId)&&result.captureTargetId==result.erisId)sedna=eris;
            moveStartPose=result.captureMoveStartPose;poseBefore=result.capturePoseBefore;historyDuringMove=result.history=="Observed";
            Detach();RenderPipelineManager.endCameraRendering+=RenderEnded;lastFrame=-1;renderedFrame=-1;
        }
        static void CaptureUnavailable(string reason){result.status="Unavailable";result.error=reason;BeginExit();}
        static void QueueCapture(ExplorationTarget target,string phase){
            if(Application.isBatchMode||SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null||camera.targetTexture!=null||Screen.width<=0||Screen.height<=0){CaptureUnavailable("natural Game View ScreenCapture unavailable");return;}
            Identity();Require(target!=null&&CurrentId()==target.Id.Value&&navigation.TargetId==target.Id&&navigation.Row==target.MinorRow,"capture target changed");
            string path=Path.Combine(output,target.Name+(result.mode=="causal"?"-"+result.causalStep:"")+"-gameview.png");Require(!File.Exists(path),"capture file already exists");
            var sample=Sample(Math.Max(target.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(target.RadiusMeters)));
            var shot=new CaptureRecord{name=target.Name,id=target.Id.Value,row=target.MinorRow,file=path,poseRaw=RawPose(),ttSeconds=director.Clock.TtSeconds,distance=sample.distance,
                causalPhase=result.causalStep,ownerId=result.causalOwnerId,cameraState=result.causalCameraState,toggleFrame=result.causalToggleFrame,masked=result.causalMasked,expectedWidth=Screen.width,expectedHeight=Screen.height,requestFrame=Time.frameCount,requestCameraRenderedFrame=renderedFrame,nearSubmitted=nearSubmitted,nearFrame=nearFrame,nearSnapshotFrame=nearSnapshotFrame,nearCamera=nearCamera,nearFailure=nearFailure};
            result.captures.Add(shot);result.pendingLength=-1;result.pendingWriteTicks=0;result.pendingStable=0;SetPhase(phase);
            try{ScreenCapture.CaptureScreenshot(path);shot.requestIssued=true;Save();}
            catch(Exception e){CaptureUnavailable("ScreenCapture request unavailable: "+e.Message);}
        }
        static bool PollCapture(){
            Require(result.captures!=null&&result.captures.Count>0,"missing capture state");var shot=result.captures[result.captures.Count-1];
            if(!shot.requestIssued){CaptureUnavailable("ScreenCapture request not confirmed after reload");return false;}
            if(result.mode=="causal"){
                ValidateCausal();
                Require(nearFrame==renderedFrame&&nearCamera==result.cameraId&&
                    (result.causalMasked?!nearSubmitted&&nearFailure=="CausalMasked":nearSubmitted&&nearSnapshotFrame==renderedFrame),"causal render state changed during PNG receipt wait");
            }
            Require(CurrentId()==shot.id&&navigation.TargetId.Value==shot.id&&navigation.Row==shot.row&&RawPose()==shot.poseRaw&&director.Clock.Paused,"capture target or pose changed");
            if(camera.targetTexture!=null||Screen.width!=shot.expectedWidth||Screen.height!=shot.expectedHeight){CaptureUnavailable("natural Game View target or dimensions changed");return false;}
            if(renderedFrame<=shot.requestFrame||!File.Exists(shot.file))return false;
            try{
                var info=new FileInfo(shot.file);if(info.Length<=0)return false;
                long write=info.LastWriteTimeUtc.Ticks;
                result.pendingStable=info.Length==result.pendingLength&&write==result.pendingWriteTicks?result.pendingStable+1:0;
                result.pendingLength=info.Length;result.pendingWriteTicks=write;Save();if(result.pendingStable<2)return false;
                byte[] bytes=File.ReadAllBytes(shot.file);
                if(bytes.Length<8||bytes[0]!=137||bytes[1]!=80||bytes[2]!=78||bytes[3]!=71){CaptureUnavailable("ScreenCapture output is not PNG");return false;}
                var image=new Texture2D(2,2,TextureFormat.RGBA32,false);
                try{if(!image.LoadImage(bytes)||image.width!=shot.expectedWidth||image.height!=shot.expectedHeight){CaptureUnavailable("ScreenCapture PNG dimensions unavailable");return false;}
                    shot.width=image.width;shot.height=image.height;}
                finally{UnityEngine.Object.DestroyImmediate(image);}
                using(var sha=SHA256.Create())shot.sha256=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                shot.latestCameraRenderedFrame=renderedFrame;shot.completedFrame=Time.frameCount;shot.captured=true;Save();return true;
            }catch(IOException){return false;}
            catch(Exception e){CaptureUnavailable("ScreenCapture read unavailable: "+e.Message);return false;}
        }
        [Serializable] sealed class CameraEvidence{
            public Vector3 position;public Quaternion rotation;public Rect pixelRect;
            public float fieldOfView,aspect,nearClip,farClip,orthographicSize;public bool orthographic;public int cullingMask,targetDisplay;
        }
        static string CausalCameraState()=>JsonUtility.ToJson(new CameraEvidence{position=camera.transform.position,rotation=camera.transform.rotation,
            pixelRect=camera.pixelRect,fieldOfView=camera.fieldOfView,aspect=camera.aspect,nearClip=camera.nearClipPlane,farClip=camera.farClipPlane,
            orthographic=camera.orthographic,orthographicSize=camera.orthographicSize,cullingMask=camera.cullingMask,targetDisplay=camera.targetDisplay});
        // reflectionは固定のEditor限定診断入口だけ。別ownerの状態を復元しない。
        static bool CausalCall(int action){
            if(causalOwner==null)return false;
            var method=typeof(SolarMinorBodySystem).GetMethod("CausalMaskLease",BindingFlags.Instance|BindingFlags.NonPublic);
            Require(method!=null,"Editor causal lease unavailable");
            return (bool)method.Invoke(causalOwner,new object[]{result.causalToken,ulong.Parse(result.sceneGeneration,CultureInfo.InvariantCulture),result.cameraId,result.causalRow,action});
        }
        static void BeginCausal(ExplorationTarget target){
            Require(!causalLeaseHeld&&director.MinorBodies!=null&&nearSubmitted&&nearFrame==renderedFrame&&nearSnapshotFrame==renderedFrame&&nearCamera==result.cameraId,"near Submitted same-camera evidence required");
            causalOwner=director.MinorBodies;result.causalOwnerId=causalOwner.GetEntityId().ToString();result.causalRow=target.MinorRow;
            result.causalToken=Guid.NewGuid().ToString("N");result.causalPose=RawPose();result.causalTt=director.Clock.TtSeconds;result.causalCameraState=CausalCameraState();
            result.causalWidth=Screen.width;result.causalHeight=Screen.height;result.causalMasked=false;result.causalStep="A1";
            Require(CausalCall(0),"causal lease refused");causalLeaseHeld=true;result.maskCleanup="Held";
            result.causalToggleFrame=Time.frameCount;SetPhase("causal-observe");
        }
        static void ValidateCausal(){
            Require(causalLeaseHeld&&causalOwner!=null&&director.MinorBodies==causalOwner&&causalOwner.GetEntityId().ToString()==result.causalOwnerId&&
                causalOwner.Selected==result.causalRow&&CurrentId()==sedna.Id.Value&&navigation.TargetId==sedna.Id&&navigation.Row==result.causalRow&&
                !navigation.Moving&&director.InputSuppressed&&director.MinorBodiesVisible&&!director.CompareActive&&director.Clock.Paused&&director.Clock.TtSeconds==result.causalTt&&RawPose()==result.causalPose&&
                camera.targetTexture==null&&Screen.width==result.causalWidth&&Screen.height==result.causalHeight&&CausalCameraState()==result.causalCameraState,"causal owner/target/TT/pose/dimensions changed");
            Require(CausalCall(4),"causal lease identity lost");
        }
        static void AdvanceCausal(){
            ValidateCausal();
            if(result.causalStep=="A3"){
                ReleaseCausal();Require(result.maskCleanup=="Released","causal mask cleanup unavailable");
                if(sedna.Id.Value==result.sednaId){Query("Eris");SetPhase("capture-eris-select");}
                else{result.status="Observed";BeginExit();}return;
            }
            result.causalStep=result.causalStep=="A1"?"A2":result.causalStep=="A2"?"B":"A3";
            result.causalMasked=result.causalStep=="B";
            Require(CausalCall(result.causalMasked?1:2),"causal toggle refused");
            result.causalToggleFrame=Time.frameCount;SetPhase("causal-observe");
        }
        static void ReleaseCausal(){
            if(!causalLeaseHeld)return;
            try{result.maskCleanup=causalOwner==null?"OwnerDestroyed":CausalCall(3)?"Released":"OwnerChangedUnavailable";}
            catch(Exception e){result.maskCleanup="Unavailable: "+e.Message;}
            finally{causalLeaseHeld=false;causalOwner=null;Save();}
        }
        static void BeforeReload(){
            if(result==null||result.mode!="causal"||!result.playObserved||State=="exiting")return;
            result.status="Unavailable";result.error="unexpected Domain Reload during causal capture";ReleaseCausal();BeginExit();
        }
        static void Tick(){
            if(string.IsNullOrEmpty(State))return;Resume();if(result==null){State="cleanup-blocked";return;}
            try{
                if(State=="cleanup-blocked")return;
                if(State=="exiting"){
                    if(EditorApplication.isPlayingOrWillChangePlaymode){if(EditorApplication.timeSinceStartup>deadline){result.status="Failed";result.cleanup="Unavailable";result.error+="; owned Play exit deadline";RestoreOptions();State="cleanup-blocked";Save();}return;}
                    Finish();return;
                }
                if(EditorApplication.timeSinceStartup>deadline&&CaptureMode&&(State=="capture-sedna-wait"||State=="capture-eris-wait")){CaptureUnavailable("natural ScreenCapture timed out");return;}
                Require(EditorApplication.timeSinceStartup<=deadline,"phase deadline: "+State);
                if(result.playObserved&&EditorApplication.isPaused){result.status="Unavailable";result.error="Editor paused before observation completed";BeginExit();return;}
                if(State=="entering"){
                    if(!EditorApplication.isPlaying)return;Require(SceneManager.sceneCount==1&&SceneManager.GetActiveScene().path==ScenePath,"owned Play opened wrong Scene");
                    if(!result.playObserved){result.playObserved=true;result.sceneGeneration=SceneManager.GetActiveScene().handle.GetRawData().ToString(CultureInfo.InvariantCulture);Save();}
                    var directors=UnityEngine.Object.FindObjectsByType<SolarSystemDirector>(FindObjectsInactive.Exclude);var hosts=UnityEngine.Object.FindObjectsByType<SolarCatalogRuntimeHost>(FindObjectsInactive.Exclude);
                    if(directors.Length!=1||!directors[0].Started||hosts.Length!=1||hosts[0].Session==null||hosts[0].Root?.panel==null)return;
                    Require(directors[0].gameObject.scene==SceneManager.GetActiveScene()&&hosts[0].gameObject.scene==SceneManager.GetActiveScene(),"stored Director/Host must belong to the owned Scene");
                    director=directors[0];host=hosts[0];session=host.Session;root=host.Root;catalog=Field<SolarExplorationCatalog>(host,"m_Catalog");navigation=Field<SolarMinorNavigation>(director,"m_CatalogMinorNavigation");
                    var navigator=Field<IExplorationNavigator>(session,"navigator");Require(navigator is SolarCatalogNavigator&&ReferenceEquals(Field<SolarSystemDirector>(navigator,"director"),director)&&ReferenceEquals(Field<SolarExplorationCatalog>(navigator,"catalog"),catalog),"session Navigator is not bound to this Director/catalog");
                    camera=director.RenderCamera;cameraPose=director.CameraPose;Require(camera!=null&&cameraPose!=null&&camera.isActiveAndEnabled&&camera.gameObject.scene==SceneManager.GetActiveScene(),"active render camera in owned Scene required");
                    Require(!director.CatalogNavigationMoving&&Time.captureFramerate==0,"initial camera must not be moving/capture-time overridden");
                    result.hostId=host.GetEntityId().ToString();result.cameraId=camera.GetEntityId().ToString();result.originalRuntimeProfile=session.Profile.ToString();result.originalRuntimeQuery=session.Query;
                    director.InputSuppressed=true;director.Clock.SetPaused(true);RenderPipelineManager.endCameraRendering+=RenderEnded;stable=0;poseBefore=RawPose();if(CaptureMode)result.capturePoseBefore=poseBefore;SetPhase("stationary");return;
                }
                try{ResumeCaptureBindings();}catch(Exception e){if(CaptureMode){CaptureUnavailable("capture rebind unavailable: "+e.Message);return;}throw;}
                Identity();if(result.mode=="causal"&&causalLeaseHeld)ValidateCausal();if(Time.frameCount==lastFrame||renderedFrame!=Time.frameCount)return;lastFrame=Time.frameCount;
                switch(State){
                    case "stationary":Require(RawPose()==poseBefore,"initial camera moves without UI command");if(++stable<2)return;
                        var profile=root.Q<DropdownField>("catalog-profile");Require(profile!=null&&profile.panel!=null,"profile dropdown unavailable");profile.value=profile.choices[(int)ExplorationProfile.Full];Require(session.Profile==ExplorationProfile.Full,"profile callback did not select Full");Query("Sedna");SetPhase("query-sedna");break;
                    case "query-sedna":sedna=Find("Sedna");result.sednaId=sedna.Id.Value;poseBefore=RawPose();if(CaptureMode)result.capturePoseBefore=poseBefore;Require(session.Select(default)&&session.Select(sedna.Id),"API selection failed");SetPhase("selected-sedna");break;
                    case "selected-sedna":Require(CurrentId()==sedna.Id.Value&&RawPose()==poseBefore&&!navigation.Active,"select changed raw pose/movement");Availability();result.selection="Observed";Query("Eris");SetPhase("query-eris");break;
                    case "query-eris":eris=Find("Eris");result.erisId=eris.Id.Value;Require(session.Select(eris.Id),"API selection failed");SetPhase("selected-eris");break;
                    case "selected-eris":Require(RawPose()==poseBefore&&!navigation.Active,"second select moved camera");Require(session.Execute(ExplorationCommand.Back)&&session.Execute(ExplorationCommand.Forward)&&session.Execute(ExplorationCommand.Back),"API history failed");Require(RawPose()==poseBefore&&!navigation.Active,"API history moved camera");Query("Sedna");BeginMove(ExplorationCommand.Frame,"frame");break;
                    case "frame":if(!historyDuringMove&&Field<double>(navigation,"elapsed")>=.5&&navigation.Moving){HistoryDuringFrame();historyDuringMove=true;}
                        if(Arrived(Math.Max(sedna.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(sedna.RadiusMeters)),SolarMinorNavigation.FrameSeconds)){Require(historyDuringMove,"active-motion history was not observed");result.frame="Observed";if(result.mode=="causal")BeginCausal(sedna);else if(CaptureMode)QueueCapture(sedna,"capture-sedna-wait");else { Query("Sedna"); BeginMove(ExplorationCommand.Frame,"frame-cycle"); }}break;
                    case "frame-cycle":if(Arrived(Math.Max(sedna.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(sedna.RadiusMeters)),SolarMinorNavigation.FrameSeconds))BeginMove(ExplorationCommand.Approach,"approach");break;
                    case "causal-observe":
                        ValidateCausal();
                        // toggle済みframeより後の、同Gamecamera end callback観測を先に確定する。
                        if(renderedFrame<=result.causalToggleFrame||nearFrame!=renderedFrame||nearCamera!=result.cameraId)break;
                        Require(result.causalMasked?!nearSubmitted&&nearFailure=="CausalMasked":nearSubmitted&&nearSnapshotFrame==renderedFrame,"causal camera state mismatch");
                        QueueCapture(sedna,"causal-png-wait");break;
                    case "causal-png-wait":if(PollCapture())AdvanceCausal();break;
                    case "capture-sedna-wait":if(PollCapture()){Query("Eris");SetPhase("capture-eris-select");}break;
                    case "capture-eris-select":Require(eris!=null&&Find("Eris").Id==eris.Id,"Eris target changed");Require(session.Select(default)&&session.Select(eris.Id),"API selection failed");sedna=eris;BeginMove(ExplorationCommand.Frame,"capture-eris-frame");break;
                    case "capture-eris-frame":if(Arrived(Math.Max(sedna.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(sedna.RadiusMeters)),SolarMinorNavigation.FrameSeconds)){if(result.mode=="causal")BeginCausal(sedna);else QueueCapture(sedna,"capture-eris-wait");}break;
                    case "capture-eris-wait":if(PollCapture()){result.status="Observed";BeginExit();}break;
                    case "approach":if(Arrived(SolarMinorNavigation.MinimumDistance(sedna.RadiusMeters),SolarMinorNavigation.ApproachSeconds)){result.approach="Observed";BeginMove(ExplorationCommand.Frame,"reframe");}break;
                    case "reframe":if(Arrived(Math.Max(sedna.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(sedna.RadiusMeters)),SolarMinorNavigation.FrameSeconds))BeginMove(ExplorationCommand.Approach,"cancel-midway");break;
                    case "cancel-midway":if(Field<double>(navigation,"elapsed")<1)return;Require(navigation.Moving&&RawPose()!=moveStartPose,"midway movement unavailable");cancelPose=RawPose();Require(session.Execute(ExplorationCommand.Cancel),"API Cancel failed");Require(!navigation.Active&&!director.CatalogNavigationMoving&&RawPose()==cancelPose,"Cancel changed raw pose or kept moving");Sample();stable=0;SetPhase("cancel-hold");break;
                    case "cancel-hold":Require(RawPose()==cancelPose&&!navigation.Active&&!director.CatalogNavigationMoving,"camera moved after Cancel");if(++stable>=3){result.cancel="Observed";result.status="Observed";BeginExit();}break;
                    default:throw new InvalidOperationException("unexpected phase/generation: "+State);
                }
            }catch(Exception e){result.status=result.mode=="causal"?"Unavailable":"Failed";result.error=e.ToString();if(State=="exiting"){RestoreOptions();State="cleanup-blocked";Save();}else BeginExit();}
        }
        static void BeginExit(){
            ReleaseCausal();Detach();if(EditorApplication.isPlaying){if(!result.playObserved||!SameOwnedScene()){result.status=result.mode=="causal"?"Unavailable":"Failed";result.cleanup="Unavailable";result.error+="; unknown Play generation preserved";RestoreOptions();State="cleanup-blocked";Save();return;}}
            SetPhase("exiting");if(EditorApplication.isPlayingOrWillChangePlaymode)EditorApplication.isPlaying=false;
        }
        static void Finish(){
            RestoreOptions();
            result.dirtyAfter=SceneManager.GetActiveScene().isDirty;result.rawAfter=RawScene();File.WriteAllText(Path.Combine(output,"raw-after.txt"),result.rawAfter);
            result.sceneShaAfter=Hash(ScenePath);result.metaShaAfter=Hash(ScenePath+".meta");result.settingsShaAfter=Hash("ProjectSettings/EditorSettings.asset");
            bool restored=SceneManager.sceneCount==1&&SceneManager.GetActiveScene().path==ScenePath&&result.dirtyAfter==result.dirtyBefore&&result.rawBefore==result.rawAfter&&result.sceneShaBefore==result.sceneShaAfter&&result.metaShaBefore==result.metaShaAfter&&result.optionsRestored&&result.settingsShaBefore==result.settingsShaAfter;
            result.cleanup=restored?"Passed":"Failed";if(!restored){result.status="Failed";result.error+="; raw/Scene/dirty/EditorSettings restore mismatch";}
            if(restored&&result.mode=="causal"&&result.maskCleanup!="Unrun"&&result.maskCleanup!="Released"&&result.maskCleanup!="OwnerDestroyed"){
                result.cleanup="Unavailable";if(result.status!="Failed")result.status="Unavailable";result.error+="; causal mask cleanup receipt unavailable";
            }
            if(restored&&result.status=="Observed"&&CaptureMode&&result.captures.Count==(result.mode=="causal"?8:2)&&result.captures.All(x=>x.captured)&& (result.mode!="causal"||result.maskCleanup=="Released"))result.status="Captured";
            if(restored&&result.status=="Observed"&&!CaptureMode&&result.selection=="Observed"&&result.history=="Observed"&&result.frame=="Observed"&&result.approach=="Observed"&&result.cancel=="Observed")result.status="Passed";
            result.phase="finished";File.WriteAllText(Path.Combine(output,"result.json"),JsonUtility.ToJson(result,true));State="";result=null;
        }
        static void RestoreOptions(){
            bool enabledSame=EditorSettings.enterPlayModeOptionsEnabled==result.playOptionsEnabledBefore;int options=(int)EditorSettings.enterPlayModeOptions;
            if(result.changedSceneReload&&enabledSame&&options==result.playOptionsDuring)EditorSettings.enterPlayModeOptions=(EnterPlayModeOptions)result.playOptionsBefore;
            result.optionsRestored=EditorSettings.enterPlayModeOptionsEnabled==result.playOptionsEnabledBefore&&(int)EditorSettings.enterPlayModeOptions==result.playOptionsBefore;
        }
        static void OnQuit(){Resume();if(result!=null&&!string.IsNullOrEmpty(State)){ReleaseCausal();Detach();RestoreOptions();result.status="Unavailable";result.cleanup="Unavailable";result.error+="; Editor quit before cleanup receipt";Save();}}
    }
}
