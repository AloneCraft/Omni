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
    /// <summary>実 Solar Scene の詳細天体に hidden Scene View から明示移動し、共有状態の不変を確認する有限 probe。</summary>
    public static class SolarSceneViewNavigationProbe{
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private const string OutputRoot="TestResults/SolarSceneViewNavigationProbe";
        private static string status="idle",runId,output,error;private static int pid,phase,waitUpdates;
        private static double deadline,moveTime;private static Scene scene;private static Camera main;
        private static string beforeRaw,beforeRoots,beforeScene,beforeMeta,beforeCamera,beforeCameraTransform;
        private static bool beforeDirty,baselineReady,outputOwned;
        private static readonly List<(SceneView view,bool captured,OmniSceneViewPose.Snapshot pose)> views=new List<(SceneView,bool,OmniSceneViewPose.Snapshot)>();
        private static SceneView hidden;private static SolarSceneViewNavigator navigator;private static ExplorationSession session;
        private static OmniSceneViewPose.Snapshot start,moved,cancelled;
        [Serializable] private sealed class Result{
            public string status,error,runId,scenePath,sceneShaBefore,sceneShaAfter,metaShaBefore,metaShaAfter;
            public int pid;public bool selectionUnchanged,moved,cancelHeld,disposeHeld,sceneUnchanged,mainCameraUnchanged,visibleViewsUnchanged,cleanup;
            public string scope="Hidden SceneView and direct ExplorationSession commands; not Overlay, OS input, real visible View navigation or GPU image.";
        }
        private static Result result;
        private static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        /// <summary>条件確認と update 登録のみを実行し、同期で進捗を待たない。</summary>
        public static string Start(string id,int expectedPid){
            Require(status!="running","probe already running");
            Require(Regex.IsMatch(id??"","^[A-Za-z0-9-]{1,64}$"),"invalid run ID");
            Require(Process.GetCurrentProcess().Id==expectedPid,"Editor PID mismatch");
            Require(!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating,"Editor not idle");
            string project=Path.GetFullPath(Path.GetDirectoryName(Application.dataPath));
            Require(string.Equals(project,@"G:\Unity\6.6\Omni",StringComparison.OrdinalIgnoreCase),"wrong project");
            var active=SceneManager.GetActiveScene();Require(SceneManager.sceneCount==1&&active.IsValid()&&active.isLoaded&&active.path==ScenePath&&!active.isDirty,"one clean SolarSystem Scene required");
            string path=Path.GetFullPath(Path.Combine(project,OutputRoot,id));Require(!Directory.Exists(path)&&!File.Exists(path),"run already exists");
            runId=id;pid=expectedPid;output=path;scene=active;deadline=EditorApplication.timeSinceStartup+10;phase=0;waitUpdates=0;baselineReady=false;outputOwned=false;error="";views.Clear();
            result=new Result{status="running",runId=id,pid=pid,scenePath=scene.path};status="running";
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
            var catalog=SolarExplorationCatalog.Create(table.bytes);
            Require(EditorApplication.timeSinceStartup<=deadline,"10 second deadline during catalog load");Identity();
            navigator=new SolarSceneViewNavigator(hidden,scene);session=new ExplorationSession(catalog,navigator);
            Require(session.Select(SolarExplorationCatalog.IdOf(SolarBody.Earth)),"Earth selection failed");
            Require(OmniSceneViewPose.TryCapture(hidden,out var selected)&&SamePose(start,selected),"selection moved camera");result.selectionUnchanged=true;
            Require(session.Execute(ExplorationCommand.Frame)&&session.Moving,"Frame did not begin");moveTime=EditorApplication.timeSinceStartup;phase=1;
        }
        private static void Update(){
            if(status!="running")return;
            try{
                Require(EditorApplication.timeSinceStartup<=deadline,"10 second deadline exceeded");Identity();
                if(phase==0){Prepare();return;}
                if(phase==1){
                    if(EditorApplication.timeSinceStartup-moveTime<0.20)return;
                    navigator.Tick();Require(session.Moving,"Frame stopped or completed before observation");
                    Require(OmniSceneViewPose.TryCapture(hidden,out moved)&&!moved.Eye.Equals(start.Eye),"Tick did not move hidden view");result.moved=true;
                    Require(session.Execute(ExplorationCommand.Cancel)&&!session.Moving,"Cancel failed");navigator.Tick();
                    Require(OmniSceneViewPose.TryCapture(hidden,out cancelled)&&SamePose(moved,cancelled),"Cancel did not retain pose");result.cancelHeld=true;
                    Require(session.Execute(ExplorationCommand.Frame)&&session.Moving,"second Frame did not begin");navigator.Dispose();navigator.Tick();
                    Require(!session.Moving&&OmniSceneViewPose.TryCapture(hidden,out var disposed)&&SamePose(cancelled,disposed),"Dispose did not stop movement");result.disposeHeld=true;
                    Release();phase=2;return;
                }
                if(phase==2&&++waitUpdates>=12)Finish("Passed","");
            }catch(Exception e){Finish("Failed",e.ToString());}
        }
        private static void Release(){session?.Dispose();session=null;navigator?.Dispose();navigator=null;if(hidden!=null)Object.DestroyImmediate(hidden);hidden=null;}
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
            if(requested=="Passed"&&(!baselineReady||!result.selectionUnchanged||!result.moved||!result.cancelHeld||!result.disposeHeld||!result.sceneUnchanged||!result.mainCameraUnchanged||!result.visibleViewsUnchanged||!result.cleanup)){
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
