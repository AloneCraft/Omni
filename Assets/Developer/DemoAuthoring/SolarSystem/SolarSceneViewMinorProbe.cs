using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Omni;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Omni.SolarSystem.Editor{
    /// <summary>実 Solar Scene の小天体へ hidden Scene View から明示移動し、共有状態の不変を確認する有限 probe。</summary>
    public static class SolarSceneViewMinorProbe{
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private const string OutputRoot="TestResults/SolarSceneViewMinorProbe";
        private static string status="idle",runId,output,error;private static int pid,phase,waitUpdates;
        private static double deadline,moveTime;private static Scene scene;private static Camera main;
        private static string beforeRaw,beforeRoots,beforeScene,beforeMeta,beforeCamera,beforeCameraTransform;
        private static bool beforeDirty,baselineReady,outputOwned,arrivalMode;
        private static SolarSceneViewMinorPosition arrivalResolver;
        private static readonly List<(SceneView view,bool captured,OmniSceneViewPose.Snapshot pose)> views=new List<(SceneView,bool,OmniSceneViewPose.Snapshot)>();
        private static SceneView hidden;private static SolarSceneViewNavigator navigator;private static ExplorationSession session;
        private static OmniSceneViewPose.Snapshot start,moved,cancelled;
        private static ExplorationTarget[] targets;private static int caseIndex;private static Observation observation;
        [Serializable] private sealed class Observation{
            public string name,id,command,startEye,movedEye;public int row,parent;public double seconds;
            public double expectedDuration,expectedDistance,actualDistance,distanceError,tolerance;
            public bool selectionUnchanged,landUnavailable,began,moved,cancelHeld,arrived,distanceVerified,arrivalHeld;
        }
        [Serializable] private sealed class Result{
            public string status,error,runId,mode,scenePath,sceneShaBefore,sceneShaAfter,metaShaBefore,metaShaAfter;
            public int pid;public bool disposeHeld,sceneUnchanged,mainCameraUnchanged,visibleViewsUnchanged,cleanup;
            public List<Observation> observations=new List<Observation>();
            public string scope="Hidden SceneView and direct ExplorationSession commands; not Overlay, OS input, real visible View navigation or GPU image.";
        }
        private static Result result;
        private static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        /// <summary>条件確認と update 登録のみを実行し、同期で進捗を待たない。</summary>
        public static string Start(string id,int expectedPid)=>StartCore(id,expectedPid,false);
        /// <summary>同じ4対象の Frame / Approach 完走を検証する。</summary>
        public static string StartArrival(string id,int expectedPid)=>StartCore(id,expectedPid,true);
        private static string StartCore(string id,int expectedPid,bool arrival){
            Require(status!="running","probe already running");
            Require(Regex.IsMatch(id??"","^[A-Za-z0-9-]{1,64}$"),"invalid run ID");
            Require(Process.GetCurrentProcess().Id==expectedPid,"Editor PID mismatch");
            Require(!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating,"Editor not idle");
            string project=Path.GetFullPath(Path.GetDirectoryName(Application.dataPath));
            Require(string.Equals(project,@"G:\Unity\6.6\Omni",StringComparison.OrdinalIgnoreCase),"wrong project");
            var active=SceneManager.GetActiveScene();Require(SceneManager.sceneCount==1&&active.IsValid()&&active.isLoaded&&active.path==ScenePath&&!active.isDirty,"one clean SolarSystem Scene required");
            string path=Path.GetFullPath(Path.Combine(project,OutputRoot,id));Require(!Directory.Exists(path)&&!File.Exists(path),"run already exists");
            runId=id;pid=expectedPid;output=path;scene=active;deadline=EditorApplication.timeSinceStartup+(arrival?75:30);arrivalMode=arrival;phase=0;waitUpdates=0;baselineReady=false;outputOwned=false;error="";views.Clear();
            result=new Result{status="running",runId=id,pid=pid,scenePath=scene.path,mode=arrival?"arrival":"mid-cancel",scope=arrival?"Hidden SceneView arrival and Logical distance; not mid-cancel, Overlay, OS input, visible View navigation or GPU image.":"Hidden SceneView mid-cancel; not arrival, Overlay, OS input, visible View navigation or GPU image."};status="running";
            EditorApplication.update+=Update;AssemblyReloadEvents.beforeAssemblyReload+=OnReload;EditorApplication.quitting+=OnQuit;
            return Status();
        }
        /// <summary>現在状態のみを返す。probe の進行は update に限定する。</summary>
        public static string Status()=>status+" "+(output??"")+" "+(error??"");
        /// <summary>所有した hidden View だけを破棄して試験を中断する。</summary>
        public static string Cancel(){if(status=="running")Finish("Cancelled","explicit cancellation");return Status();}
        private static string Hash(string path){using var input=File.OpenRead(path);using var sha=SHA256.Create();return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");}
        private static string Raw(Scene s)=>string.Join("\n",s.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<Omni.Logical.Transform>(true))
            .Select(x=>x.GetEntityId()+" "+EditorJsonUtility.ToJson(x)).OrderBy(x=>x,StringComparer.Ordinal));
        private static string Roots(Scene s)=>string.Join("\n",s.GetRootGameObjects().Select(x=>x.GetEntityId().ToString()).OrderBy(x=>x,StringComparer.Ordinal));
        private static bool SamePose(in OmniSceneViewPose.Snapshot a,in OmniSceneViewPose.Snapshot b)=>a.Eye.Equals(b.Eye)&&a.Rotation.Equals(b.Rotation);
        private static void Identity(){
            Require(Process.GetCurrentProcess().Id==pid&&!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling,"Editor generation changed");
            Require(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount==1&&SceneManager.GetActiveScene()==scene,"Scene generation changed");
            if(baselineReady)Require(main!=null&&Camera.main==main&&main.gameObject.scene==scene,"Main Camera changed");
        }
        private static void Prepare(){
            Require(!Directory.Exists(output)&&!File.Exists(output),"run output already exists");
            Directory.CreateDirectory(output);
            using(var claim=new FileStream(Path.Combine(output,"claim"),FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
            outputOwned=true;
            Identity();main=Camera.main;Require(main!=null&&main.gameObject.scene==scene,"Solar Main Camera unavailable");
            var radial=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<RadialCamera>(true)).FirstOrDefault(x=>x!=null&&x.GetComponent<Camera>()!=null);
            Require(radial!=null,"Solar RadialCamera unavailable");
            beforeDirty=scene.isDirty;beforeRaw=Raw(scene);beforeRoots=Roots(scene);beforeScene=Hash(scene.path);beforeMeta=Hash(scene.path+".meta");
            beforeCamera=EditorJsonUtility.ToJson(main);beforeCameraTransform=EditorJsonUtility.ToJson(main.transform);
            foreach(SceneView view in SceneView.sceneViews){bool captured=OmniSceneViewPose.TryCapture(view,out var pose);views.Add((view,captured,pose));}
            Require(views.Any(item=>item.captured),"no existing SceneView pose to compare");baselineReady=true;
            hidden=ScriptableObject.CreateInstance<SceneView>();
            var state=OmniViewStateRegistry.GetOrCreate(hidden);state.WarpCameraOverride=radial.GetComponent<Camera>();state.ExploreFromSceneView=true;
            Require(OmniSceneViewPose.TryCapture(hidden,out var initial),"hidden view capture unavailable");
            Require(Omni.Logical.Scalar.TryFromDouble(1e12,out var x),"test x unavailable");
            Require(Omni.Logical.Scalar.TryFromDouble(25,out var y),"test y unavailable");
            Require(Omni.Logical.Scalar.TryFromDouble(-9,out var z),"test z unavailable");
            var far=new Omni.Logical.Position3(new Omni.Logical.Vector3(x,y,z));
            Require(OmniSceneViewPose.TryMove(initial,far,initial.Rotation)&&OmniSceneViewPose.TryCapture(hidden,out start),"hidden view positioning failed");
            TextAsset table=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Omni/Demos/SolarSystem/Data/MinorBodies.bytes");Require(table!=null,"catalog missing");
            var catalog=SolarExplorationCatalog.Create(table.bytes);activeCatalog=catalog;
            Require(EditorApplication.timeSinceStartup<=deadline,"deadline during catalog load");Identity();
            navigator=new SolarSceneViewNavigator(hidden,scene,catalog);session=new ExplorationSession(catalog,navigator);
            if(arrivalMode)arrivalResolver=new SolarSceneViewMinorPosition(catalog,scene);
            ExplorationTarget Find(string name)=>catalog.All.Single(t=>t.Name==name&&t.LegacyBody<0&&t.MinorRow>=0);
            targets=new[]{Find("Sedna"),Find("Eris"),Find("Nix"),Find("Phoebe")};
            Require(catalog.MinorTable[targets[0].MinorRow].Parent==-1&&catalog.MinorTable[targets[1].MinorRow].Parent==-1,"Sedna/Eris parent mismatch");
            int parent=catalog.MinorTable[targets[2].MinorRow].Parent;
            Require(parent>=SolarMinorBodyTable.MinorParentBase&&catalog.MinorId(parent-SolarMinorBodyTable.MinorParentBase)==SolarExplorationCatalog.IdOf(SolarBody.Pluto),"Nix parent mismatch");
            Require(catalog.MinorTable[targets[3].MinorRow].Parent==(int)SolarBody.Saturn,"Phoebe parent mismatch");
            caseIndex=0;phase=1;
        }
        private static void StartCase(){
            var target=targets[caseIndex/2];var command=caseIndex%2==0?ExplorationCommand.Frame:ExplorationCommand.Approach;
            Require(OmniSceneViewPose.TryCapture(hidden,out start),"start capture unavailable");
            Require(session.Select(target.Id),"selection failed: "+target.Name);
            Require(OmniSceneViewPose.TryCapture(hidden,out var selected)&&SamePose(start,selected),"selection moved camera: "+target.Name);
            Require(!session.CanExecute(ExplorationCommand.Land),"minor Land must be unavailable");
            observation=new Observation{name=target.Name,id=target.Id.Value,row=target.MinorRow,parent=targets[caseIndex/2].MinorRow<0?-999:catalogParent(target),command=command.ToString(),startEye=start.Eye.ToString(),selectionUnchanged=true,landUnavailable=true};
            result.observations.Add(observation);
            Require(session.CanExecute(command),"Begin unavailable: "+target.Name+" "+command);
            double requestedAt=EditorApplication.timeSinceStartup;
            Require(session.Execute(command)&&session.Moving,"Begin failed: "+target.Name+" "+command);
            observation.began=true;moveTime=arrivalMode?requestedAt:EditorApplication.timeSinceStartup;
            if(arrivalMode){observation.expectedDuration=command==ExplorationCommand.Frame?SolarMinorNavigation.FrameSeconds:SolarMinorNavigation.ApproachSeconds;
                observation.expectedDistance=command==ExplorationCommand.Frame?Math.Max(target.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(target.RadiusMeters)):SolarMinorNavigation.MinimumDistance(target.RadiusMeters);
                observation.tolerance=Math.Max(.01,observation.expectedDistance*1e-9);}
            phase=2;
        }
        private static SolarExplorationCatalog activeCatalog;
        private static int catalogParent(ExplorationTarget target)=>activeCatalog.MinorTable[target.MinorRow].Parent;
        private static void Update(){
            if(status!="running")return;
            try{
                Require(EditorApplication.timeSinceStartup<=deadline,"deadline exceeded");Identity();
                if(phase==0){Prepare();return;}
                if(phase==1){StartCase();return;}
                if(phase==2){
                    if(arrivalMode){TickArrival();return;}
                    if(EditorApplication.timeSinceStartup-moveTime<0.20)return;
                    navigator.Tick();Require(session.Moving,"movement stopped or completed before observation");
                    Require(OmniSceneViewPose.TryCapture(hidden,out moved)&&!moved.Eye.Equals(start.Eye),"Tick did not move: "+observation.name+" "+observation.command);
                    observation.moved=true;observation.movedEye=moved.Eye.ToString();observation.seconds=EditorApplication.timeSinceStartup-moveTime;
                    Require(session.Execute(ExplorationCommand.Cancel)&&!session.Moving,"Cancel failed");navigator.Tick();
                    Require(OmniSceneViewPose.TryCapture(hidden,out cancelled)&&SamePose(moved,cancelled),"Cancel did not retain pose");observation.cancelHeld=true;
                    if(++caseIndex<8){phase=1;return;}
                    Require(session.Execute(ExplorationCommand.Frame)&&session.Moving,"Frame before Dispose failed");
                    navigator.Dispose();navigator.Tick();
                    Require(!session.Moving&&OmniSceneViewPose.TryCapture(hidden,out var disposed)&&SamePose(cancelled,disposed),"Dispose did not stop movement");result.disposeHeld=true;
                    Release();phase=3;return;
                }
                if(phase==3&&++waitUpdates>=12)Finish("Passed","");
            }catch(Exception e){Finish("Failed",e.ToString());}
        }
        private static void TickArrival(){
            Require(session.Moving,"movement stopped before arrival tick: "+observation.name+" "+observation.command);
            navigator.Tick();
            Require(OmniSceneViewPose.TryCapture(hidden,out moved),"arrival pose unavailable");
            if(!moved.Eye.Equals(start.Eye))observation.moved=true;
            if(session.Moving)return;
            observation.seconds=EditorApplication.timeSinceStartup-moveTime;
            Require(observation.seconds>=observation.expectedDuration,"movement stopped before required duration: "+observation.name+" "+observation.command);
            Require(observation.moved,"arrival did not move eye");
            var target=targets[caseIndex/2];
            Require(arrivalResolver.TryPosition(target,out var center),"arrival target center unavailable");
            var delta=SolarSystemMath.Difference(moved.Eye.Value,center);
            Require(delta.IsFinite&&!double.IsInfinity(delta.Length),"arrival distance unavailable");
            observation.actualDistance=delta.Length;observation.distanceError=observation.actualDistance-observation.expectedDistance;
            Require(Math.Abs(observation.distanceError)<=observation.tolerance,"arrival distance outside tolerance: "+observation.name+" "+observation.command);
            observation.distanceVerified=true;observation.arrived=true;observation.movedEye=moved.Eye.ToString();
            navigator.Tick();Require(OmniSceneViewPose.TryCapture(hidden,out var held)&&SamePose(moved,held),"arrival pose did not remain unchanged");observation.arrivalHeld=true;
            if(++caseIndex<8){phase=1;return;}
            // Dispose は到達済み姿勢とは別に、進行中 Frame の停止を確認する。
            Require(session.Execute(ExplorationCommand.Frame)&&session.Moving,"Frame before Dispose failed");
            navigator.Dispose();navigator.Tick();Require(!session.Moving&&OmniSceneViewPose.TryCapture(hidden,out var disposed)&&SamePose(moved,disposed),"Dispose did not stop movement");
            result.disposeHeld=true;Release();phase=3;
        }
        private static void Release(){session?.Dispose();session=null;navigator?.Dispose();navigator=null;if(hidden!=null)Object.DestroyImmediate(hidden);hidden=null;activeCatalog=null;targets=null;arrivalResolver=null;}
        private static void Finish(string requested,string reason){
            if(status!="running")return;
            EditorApplication.update-=Update;AssemblyReloadEvents.beforeAssemblyReload-=OnReload;EditorApplication.quitting-=OnQuit;
            try{Release();result.cleanup=hidden==null&&session==null&&navigator==null;}
            catch(Exception e){result.cleanup=false;reason+="; cleanup: "+e;}
            try{
                if(baselineReady){
                    result.sceneShaBefore=beforeScene;result.metaShaBefore=beforeMeta;
                    bool sameScene=scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount==1&&SceneManager.GetActiveScene()==scene;
                    if(sameScene){result.sceneShaAfter=Hash(scene.path);result.metaShaAfter=Hash(scene.path+".meta");
                        result.sceneUnchanged=scene.isDirty==beforeDirty&&Raw(scene)==beforeRaw&&Roots(scene)==beforeRoots&&result.sceneShaAfter==beforeScene&&result.metaShaAfter==beforeMeta;
                        result.mainCameraUnchanged=main!=null&&Camera.main==main&&EditorJsonUtility.ToJson(main)==beforeCamera&&EditorJsonUtility.ToJson(main.transform)==beforeCameraTransform;}
                    bool sameViews=true;foreach(var before in views){if(before.view==null){sameViews=false;continue;}bool captured=OmniSceneViewPose.TryCapture(before.view,out var now);if(captured!=before.captured||captured&&!SamePose(before.pose,now))sameViews=false;}
                    result.visibleViewsUnchanged=sameViews;
                }
            }catch(Exception e){reason+="; compare: "+e;}
            if(requested=="Passed"&&(!baselineReady||result.observations.Count!=8||result.observations.Any(x=>!x.selectionUnchanged||!x.landUnavailable||!x.began||!x.moved||(arrivalMode?(!x.arrived||!x.distanceVerified||!x.arrivalHeld):!x.cancelHeld))||!result.disposeHeld||!result.sceneUnchanged||!result.mainCameraUnchanged||!result.visibleViewsUnchanged||!result.cleanup)){
                requested="Failed";reason+="; one or more acceptance checks failed";
            }
            status=requested;error=reason;result.status=status;result.error=error;
            try{if(outputOwned){using var file=new FileStream(Path.Combine(output,"result.json"),FileMode.CreateNew,FileAccess.Write,FileShare.Read);using var writer=new StreamWriter(file);writer.Write(JsonUtility.ToJson(result,true));}}
            catch(Exception e){status="Unavailable";error+="; result write: "+e;}
        }
        private static void OnReload()=>Finish("Unavailable","assembly reload during probe");
        private static void OnQuit()=>Finish("Unavailable","Editor quit during probe");
    }
}
