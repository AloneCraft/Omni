using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.SceneManagement;
using Omni.Exploration;
using Omni.Editor.SceneViewNavigation;
using L=Omni.Logical;

namespace Omni.SolarSystem.Editor{
/// <summary>既存の表示中 Solar Overlay のUIからScene View移動と自然renderを有限時間で観測する。</summary>
public sealed class SolarSceneViewUiRenderProbe
{
    private string RunId,ExpectedViewId,ExpectedCameraId;
    private static SolarSceneViewUiRenderProbe active;
    private static string lastStatus="idle",lastOutput="";
    const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
    const string Marker="Omni.SceneViewErisUiRender.Active";
    SceneView view;Camera camera,main;SolarCatalogSceneViewHost overlay;IExplorationSession session;
    VisualElement panel;Scene scene;string output,rawBefore,rootsBefore,mainBefore,mainTransformBefore;
    string sceneSha,metaSha;bool dirtyBefore,live,ownedMove,baselineReady;int phase;double deadline,frameStartedAt;
    OmniSceneViewPose.Snapshot beforeFrame,arrivalPose;readonly List<ViewBefore> otherViews=new List<ViewBefore>();
    readonly Evidence evidence=new Evidence();
    sealed class ViewBefore{public SceneView view;public string cameraId;public OmniSceneViewPose.Snapshot pose;}
    [Serializable] sealed class Observation{
        public string phase,viewId,cameraId,hostStatus,hostFailure,rendererStatus,rendererFailure,eyeRaw,rotation;
        public int unityFrame,snapshotFrame;public bool cameraEnabled,cameraActive,moving;
    }
    [Serializable] sealed class Evidence{
        public string runId="",status="Running",reason="",cleanup="Unrun",project,output,viewId,cameraId,targetId;
        public int pid,targetRow=-1,uiSubmitCallbacks,uiSubmitTrickle,ownerEndCallbacks;
        public bool selectionDidNotMove,frameStarted,frameMoved,arrived,ownerCameraSubmitted;
        public bool sceneUnchanged,mainCameraUnchanged,otherViewsUnchanged,currentViewRetained;
        public string sceneShaBefore,sceneShaAfter,metaShaBefore,metaShaAfter,ownerEyeBefore,ownerEyeAfter;
        public string imageStatus="Unrun",imageReason="",imagePath="",imageSha="",cancelPath="None";
        public int imageWidth,imageHeight,imageFrame=-1;
        public string scope="API selection, UI Toolkit Space KeyDown/KeyUp dispatch activation and natural owner SceneView endCameraRendering; not OS input, ROI attribution, full GPU acceptance, or Player.";
        public List<Observation> observations=new List<Observation>();
    }
    /// <summary>guardとcallback登録だけを行い、進捗を同期で待たない。</summary>
    public static string Start(string runId,int expectedPid){
        Need(active==null,"probe already active");
        Need(System.Text.RegularExpressions.Regex.IsMatch(runId??"","^[A-Za-z0-9-]{1,64}$"),"invalid run ID");
        Need(System.Diagnostics.Process.GetCurrentProcess().Id==expectedPid,"Editor PID mismatch");
        var probe=new SolarSceneViewUiRenderProbe();probe.RunId=runId;probe.Prepare();return Status();
    }
    public static string Status()=>active!=null?active.evidence.status+" "+active.output:lastStatus+" "+lastOutput;
    public static string Cancel(){if(active!=null)active.Finish("Cancelled","explicit cancellation; current viewpoint retained");return Status();}
    private void Prepare(){
        try{
            evidence.runId=RunId;
            Need(string.IsNullOrEmpty(SessionState.GetString(Marker,"")),"another owned probe is active");
            Need(!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating,"Editor not idle");
            evidence.project=Path.GetFullPath(Path.GetDirectoryName(Application.dataPath));
            Need(string.Equals(evidence.project,@"G:\Unity\6.6\Omni",StringComparison.OrdinalIgnoreCase),"wrong project");
            scene=SceneManager.GetActiveScene();Need(SceneManager.sceneCount==1&&scene.IsValid()&&scene.isLoaded&&scene.path==ScenePath,"one saved SolarSystem Scene required");
            var owners=new List<(SceneView view,SolarCatalogSceneViewHost host)>();
            foreach(SceneView existing in SceneView.sceneViews){
                if(existing==null||existing.overlayCanvas==null)continue;
                foreach(var candidate in existing.overlayCanvas.overlays.OfType<SolarCatalogSceneViewHost>())
                    if(candidate.displayed&&candidate.PanelRoot?.panel!=null&&candidate.Session!=null&&candidate.SelectedNearCamera==existing.camera)owners.Add((existing,candidate));
            }
            Need(owners.Count==1,"one existing shown and attached Solar Overlay owner required");view=owners[0].view;overlay=owners[0].host;camera=view.camera;
            Need(camera!=null&&camera.cameraType==CameraType.SceneView&&camera.gameObject.activeInHierarchy,"active owner Scene camera required");
            ExpectedViewId=view.GetEntityId().ToString();ExpectedCameraId=camera.GetEntityId().ToString();panel=overlay.PanelRoot;session=overlay.Session;
            Need(!session.Moving,"existing navigation is moving");
            main=Camera.main;Need(main!=null&&main.gameObject.scene==scene,"Main Camera unavailable");
            mainBefore=EditorJsonUtility.ToJson(main);mainTransformBefore=EditorJsonUtility.ToJson(main.transform);
            dirtyBefore=scene.isDirty;rawBefore=RawScene();rootsBefore=Roots();sceneSha=Hash(ScenePath);metaSha=Hash(ScenePath+".meta");
            beforeFrame=Capture(view);evidence.ownerEyeBefore=EyeRaw(beforeFrame);
            foreach(SceneView other in SceneView.sceneViews){if(other==view)continue;Need(other!=null&&other.camera!=null,"other View unavailable");var pose=Capture(other);otherViews.Add(new ViewBefore{view=other,cameraId=other.camera.GetEntityId().ToString(),pose=pose});}
            evidence.pid=System.Diagnostics.Process.GetCurrentProcess().Id;evidence.viewId=ExpectedViewId;evidence.cameraId=ExpectedCameraId;
            output=Path.GetFullPath(Path.Combine(evidence.project,"TestResults/ChatConsolidation/20261026-163640/Execution02","SolarSceneViewUiRender-"+RunId));
            Need(!Directory.Exists(output)&&!File.Exists(output),"RunId output already exists");Directory.CreateDirectory(output);
            using(var claim=new FileStream(Path.Combine(output,"claim"),FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
            evidence.output=output;evidence.sceneShaBefore=sceneSha;evidence.metaShaBefore=metaSha;baselineReady=true;
            deadline=EditorApplication.timeSinceStartup+15;phase=0;live=true;active=this;lastOutput=output;SessionState.SetString(Marker,RunId);
            EditorApplication.update+=Update;RenderPipelineManager.endCameraRendering+=EndCamera;
            SceneView.duringSceneGui+=SceneGui;EditorSceneManager.sceneOpened+=SceneOpened;EditorSceneManager.sceneClosed+=SceneClosed;
            EditorSceneManager.activeSceneChangedInEditMode+=SceneChanged;EditorApplication.playModeStateChanged+=PlayChanged;
            AssemblyReloadEvents.beforeAssemblyReload+=Reload;EditorApplication.quitting+=Quit;EditorApplication.hierarchyChanged+=HierarchyChanged;
            panel.RegisterCallback<PointerDownEvent>(PanelPointer,TrickleDown.TrickleDown);panel.RegisterCallback<KeyDownEvent>(PanelKey,TrickleDown.TrickleDown);panel.RegisterCallback<WheelEvent>(PanelWheel,TrickleDown.TrickleDown);
            Save();
        }catch(Exception e){if(live)Finish("Unavailable",e.ToString());else{evidence.status="Unavailable";evidence.reason=e.ToString();}lastStatus="Unavailable";throw;}
    }
    static void Need(bool condition,string reason){if(!condition)throw new InvalidOperationException(reason);}
    static OmniSceneViewPose.Snapshot Capture(SceneView target){Need(OmniSceneViewPose.TryCapture(target,out var pose),"SceneView Logical pose unavailable");return pose;}
    static bool SamePose(in OmniSceneViewPose.Snapshot a,in OmniSceneViewPose.Snapshot b)=>a.Eye.Equals(b.Eye)&&a.Rotation.Equals(b.Rotation);
    static string RawScalar(in L.Scalar value)=>value.Raw.Limb0.ToString("X16")+":"+value.Raw.Limb1.ToString("X16")+":"+value.Raw.Limb2.ToString("X16");
    static string EyeRaw(in OmniSceneViewPose.Snapshot pose)=>RawScalar(pose.Eye.Value.X)+"/"+RawScalar(pose.Eye.Value.Y)+"/"+RawScalar(pose.Eye.Value.Z);
    static string Hash(string path){using(var stream=File.OpenRead(path))using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();}
    string RawScene()=>string.Join("\n",scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<L.Transform>(true)).Select(x=>x.GetEntityId()+" "+EditorJsonUtility.ToJson(x)).OrderBy(x=>x,StringComparer.Ordinal));
    string Roots()=>string.Join("\n",scene.GetRootGameObjects().Select(x=>x.GetEntityId().ToString()).OrderBy(x=>x,StringComparer.Ordinal));
    bool SameScene()=>scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount==1&&SceneManager.GetActiveScene()==scene;
    bool OwnerValid()=>SameScene()&&!EditorApplication.isPlayingOrWillChangePlaymode&&view!=null&&camera!=null&&view.GetEntityId().ToString()==ExpectedViewId&&view.camera==camera&&camera.GetEntityId().ToString()==ExpectedCameraId&&overlay!=null&&overlay.displayed&&ReferenceEquals(overlay.Session,session)&&ReferenceEquals(overlay.PanelRoot,panel)&&overlay.SelectedNearCamera==camera&&panel.panel!=null;
    // uiSubmitCallbacks は session Changed 数、uiSubmitTrickle は Space KeyDown の root 到達数。
    void Submit(Button button){Need(button!=null&&button.panel!=null&&button.enabledInHierarchy,"enabled UI button unavailable");int changed=0,trickle=0;Action notification=()=>changed++;EventCallback<KeyDownEvent> observed=e=>{if(e.target==button&&e.keyCode==KeyCode.Space)trickle++;};session.Changed+=notification;panel.RegisterCallback(observed,TrickleDown.TrickleDown);try{using(var evt=KeyDownEvent.GetPooled(Event.KeyboardEvent("space"))){evt.target=button;button.SendEvent(evt);}}finally{using(var evt=KeyUpEvent.GetPooled(Event.KeyboardEvent("space"))){evt.target=button;button.SendEvent(evt);}session.Changed-=notification;panel.UnregisterCallback(observed,TrickleDown.TrickleDown);}evidence.uiSubmitCallbacks+=changed;evidence.uiSubmitTrickle+=trickle;Need(changed==1&&trickle==1,"Space dispatch must reach root and notify session once");}
    void Observe(string label){var pose=Capture(view);evidence.observations.Add(new Observation{phase=label,viewId=ExpectedViewId,cameraId=ExpectedCameraId,hostStatus=overlay.SelectedNearStatus,hostFailure=overlay.SelectedNearFailure,rendererStatus=overlay.SelectedNearStatus,rendererFailure=overlay.SelectedNearFailure,snapshotFrame=overlay.SelectedNearSnapshotFrame,unityFrame=Time.frameCount,cameraEnabled=camera.enabled,cameraActive=camera.gameObject.activeInHierarchy,moving=session.Moving,eyeRaw=EyeRaw(pose),rotation=pose.Rotation.ToString()});}
    void Update(){if(!live)return;try{
        if(EditorApplication.timeSinceStartup>deadline){Finish("Unavailable","15 second deadline; owner natural render/arrival not established");return;}
        if(!OwnerValid()||EditorApplication.isCompiling||EditorApplication.isUpdating){Finish("Cancelled","owner/Scene/Editor generation changed");return;}
        if(phase==0){var query=panel.Q<TextField>("catalog-query");Need(query!=null,"query TextField unavailable");query.value="Eris";Need(session.Query=="Eris","query callback did not update session");Need(SamePose(beforeFrame,Capture(view)),"query changed owner pose");phase=1;Save();return;}
        if(phase==1){var targets=session.Page.Items.Where(t=>t.Name=="Eris"&&t.LegacyBody<0).ToArray();Need(targets.Length==1,"unique Eris query row unavailable");var target=targets[0];evidence.targetId=target.Id.Value;evidence.targetRow=target.MinorRow;Need(evidence.targetRow>=0,"Eris is not minor row");Need(session.Select(default)&&session.Select(target.Id),"API setup selection failed");Need(session.Current?.Id==target.Id,"API selection mismatch");evidence.selectionDidNotMove=SamePose(beforeFrame,Capture(view))&&!session.Moving;Need(evidence.selectionDidNotMove,"selection moved owner pose");Observe("selected-no-move");phase=2;Save();return;}
        if(phase==2){Need(SamePose(beforeFrame,Capture(view)),"selection moved before Frame command");Submit(panel.Q<Button>("catalog-target-"+evidence.targetId));evidence.frameStarted=session.Moving;Need(evidence.frameStarted&&SamePose(beforeFrame,Capture(view)),"Frame did not begin without synchronous pose write");ownedMove=true;frameStartedAt=EditorApplication.timeSinceStartup;Observe("frame-started");phase=3;Save();}
        else if(phase==3){var pose=Capture(view);if(!pose.Eye.Equals(beforeFrame.Eye))evidence.frameMoved=true;if(!session.Moving){Need(evidence.frameMoved&&EditorApplication.timeSinceStartup-frameStartedAt>=2.49,"Frame stopped before expected arrival");evidence.arrived=true;arrivalPose=pose;Observe("arrived");phase=4;Save();}}
        view.Repaint();
    }catch(Exception e){Finish("Failed",e.ToString());}}
    void EndCamera(ScriptableRenderContext context,Camera rendered){if(!live||rendered!=camera)return;try{if(!OwnerValid()){Finish("Cancelled","owner changed in natural render callback");return;}evidence.ownerEndCallbacks++;if(phase!=4)return;Need(SamePose(arrivalPose,Capture(view)),"owner changed after arrival");Observe("natural-owner-end");var last=evidence.observations[evidence.observations.Count-1];if(last.rendererStatus!="Submitted"||last.snapshotFrame!=Time.frameCount||last.hostFailure.Length!=0){Save();return;}evidence.ownerCameraSubmitted=true;CaptureExistingRt();Finish("Observed","");}catch(Exception e){Finish("Failed",e.ToString());}}
    void CaptureExistingRt(){var rt=camera.targetTexture;if(rt==null){evidence.imageStatus="Unavailable";evidence.imageReason="natural owner camera.targetTexture is null; no fallback";return;}if(!rt.IsCreated()||rt.width<=0||rt.height<=0||rt.width>8192||rt.height>8192){evidence.imageStatus="Unavailable";evidence.imageReason="existing RenderTexture unavailable or outside bounded readback dimensions";return;}var previous=RenderTexture.active;Texture2D image=null;try{RenderTexture.active=rt;image=new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false);image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);image.Apply(false,false);byte[] bytes=image.EncodeToPNG();var path=Path.Combine(output,"Eris-owner-sceneview.png");using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){file.Write(bytes,0,bytes.Length);}evidence.imagePath=path;evidence.imageSha=Hash(path);evidence.imageWidth=rt.width;evidence.imageHeight=rt.height;evidence.imageFrame=Time.frameCount;evidence.imageStatus="Captured";}catch(Exception e){evidence.imageStatus="Unavailable";evidence.imageReason=e.ToString();}finally{RenderTexture.active=previous;if(image!=null)UnityEngine.Object.DestroyImmediate(image);}}
    void Finish(string status,string reason){if(!live)return;live=false;OmniSceneViewPose.Snapshot poseAtCleanup=default;bool cleanupPoseCaptured=false;
        EditorApplication.update-=Update;RenderPipelineManager.endCameraRendering-=EndCamera;SceneView.duringSceneGui-=SceneGui;
        EditorSceneManager.sceneOpened-=SceneOpened;EditorSceneManager.sceneClosed-=SceneClosed;EditorSceneManager.activeSceneChangedInEditMode-=SceneChanged;
        EditorApplication.playModeStateChanged-=PlayChanged;AssemblyReloadEvents.beforeAssemblyReload-=Reload;EditorApplication.quitting-=Quit;EditorApplication.hierarchyChanged-=HierarchyChanged;
        try{if(OwnerValid()){poseAtCleanup=Capture(view);cleanupPoseCaptured=true;}if(panel!=null){panel.UnregisterCallback<PointerDownEvent>(PanelPointer,TrickleDown.TrickleDown);panel.UnregisterCallback<KeyDownEvent>(PanelKey,TrickleDown.TrickleDown);panel.UnregisterCallback<WheelEvent>(PanelWheel,TrickleDown.TrickleDown);}if(ownedMove&&OwnerValid()&&session.Moving){Need(session.Execute(ExplorationCommand.Cancel)&&!session.Moving,"same-owned-session Cancel failed");evidence.cancelPath="same-owned-session Cancel; current pose retained";}evidence.cleanup="Passed";}catch(Exception e){evidence.cleanup="Failed";status="Failed";reason+="; cleanup: "+e;}
        try{if(baselineReady&&SameScene()){evidence.sceneShaAfter=Hash(ScenePath);evidence.metaShaAfter=Hash(ScenePath+".meta");evidence.sceneUnchanged=scene.isDirty==dirtyBefore&&RawScene()==rawBefore&&Roots()==rootsBefore&&sceneSha==evidence.sceneShaAfter&&metaSha==evidence.metaShaAfter;evidence.mainCameraUnchanged=main!=null&&Camera.main==main&&EditorJsonUtility.ToJson(main)==mainBefore&&EditorJsonUtility.ToJson(main.transform)==mainTransformBefore;}
            evidence.otherViewsUnchanged=SameScene()&&!EditorApplication.isPlayingOrWillChangePlaymode&&otherViews.All(v=>v.view!=null&&v.view.camera!=null&&v.view.camera.GetEntityId().ToString()==v.cameraId&&SamePose(v.pose,Capture(v.view)))&&SceneView.sceneViews.Count==otherViews.Count+1;
            if(SameScene()&&!EditorApplication.isPlayingOrWillChangePlaymode&&view!=null&&view.camera==camera){var pose=Capture(view);evidence.ownerEyeAfter=EyeRaw(pose);evidence.currentViewRetained=cleanupPoseCaptured&&SamePose(poseAtCleanup,pose)&&(!evidence.arrived||SamePose(arrivalPose,pose));}
            if(status=="Observed"&&(!evidence.sceneUnchanged||!evidence.mainCameraUnchanged||!evidence.otherViewsUnchanged||!evidence.currentViewRetained)){status="Failed";reason+="; Scene/MainCamera/otherViews/currentPose invariant mismatch";}
        }catch(Exception e){status="Failed";reason+="; invariant compare: "+e;}
        evidence.status=status;evidence.reason=reason;if(evidence.imageStatus=="Unrun"){evidence.imageStatus="Unavailable";evidence.imageReason="same-owner submitted natural end render not established";}
        if(SessionState.GetString(Marker,"")==RunId)SessionState.EraseString(Marker);lastStatus=evidence.status;lastOutput=output;if(active==this)active=null;Save();
    }
    void Save(){if(output==null)return;File.WriteAllText(Path.Combine(output,"result.json"),JsonUtility.ToJson(evidence,true));}
    void UserCancel()=>Finish("Cancelled","user input; current viewpoint retained");
    void SceneGui(SceneView source){if(!live)return;var e=Event.current;if(e!=null&&(e.type==EventType.MouseDown||e.type==EventType.MouseDrag||e.type==EventType.ScrollWheel||e.type==EventType.KeyDown))UserCancel();}
    void PanelPointer(PointerDownEvent e)=>UserCancel();void PanelKey(KeyDownEvent e)=>UserCancel();void PanelWheel(WheelEvent e)=>UserCancel();
    void SceneOpened(Scene s,OpenSceneMode m)=>Finish("Cancelled","Scene opened");void SceneClosed(Scene s)=>Finish("Cancelled","Scene closed");void SceneChanged(Scene a,Scene b)=>Finish("Cancelled","active Scene changed");
    void PlayChanged(PlayModeStateChange s)=>Finish("Cancelled","Play state changed");void Reload()=>Finish("Cancelled","assembly reload");void Quit()=>Finish("Cancelled","Editor quit");void HierarchyChanged()=>Finish("Cancelled","hierarchy changed");
}

}
