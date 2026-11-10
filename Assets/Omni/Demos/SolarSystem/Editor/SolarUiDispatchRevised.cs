using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Omni.Exploration;
using Omni.Logical;
using Omni.SolarSystem;
using Omni.SolarSystem.Exploration.Ui;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using L=Omni.Logical;

namespace Omni.SolarSystem.Editor{
    /// <summary>NavigationSubmitの配送とButton actionを分離観測する、一時的な明示command専用候補。</summary>
    internal static class SolarUiDispatchRevised{
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private const string OutputPath="TestResults/ChatConsolidation/20261026-163640/Execution02/SolarUiDispatchRevised/current-run.json";
        private static ProbeData s_Probe;
        private static SolarCatalogRuntimeHost s_Host;
        private static Button s_ObservedButton;
        private static VisualElement s_ObservedRoot;
        private static EventCallback<NavigationSubmitEvent> s_RootTrickleCallback,s_TrickleCallback,s_BubbleCallback;
        private static Action<EventBase> s_ClickedCallback;

        [Serializable] private sealed class PoseData{public string sceneHandleRaw,cameraEntityIdHex;public string[] positionRaw3Hex,rotationRaw2Hex;}
        [Serializable] private sealed class DispatchData{
            public string phase,targetId,sessionBefore,sessionImmediate,sessionAtNextCommand,clickedEventType,status;
            public int navigationTrickleCount,navigationBubbleCount,clickableCallbackCount,sendFrame,lastObservedFrame,statusPollCount;
            public int rootNavigationTrickleCount;public string rootEventTargetType,rootEventTargetName;
            public bool rootSawExpectedTarget,buttonAttached,buttonEnabled,sendReturned,selectionMatchesAtNextCommand;
            public List<int> observedFrames=new List<int>();public List<string> observedSelections=new List<string>();
        }
        [Serializable] private sealed class ResultData{
            public string baselineSha="27ce45848d14d47ed933a43ff6a1b878f8263a09";
            public string limitation="Pooled NavigationSubmitEvent / UI Toolkit Button callback instrumentation only. Not OS, Editor physical input, or Player input evidence.";
            public string phase,hostEntityId,hostName,originalSelection,firstSelection,secondSelection,restoreMode,error;
            public int selectionActionCount;
            public bool sceneDirtyBefore,sceneDirtyAfter,poseUnchanged;
            public PoseData poseBefore,poseAfter;
            public List<DispatchData> dispatches=new List<DispatchData>();
        }
        private sealed class ProbeData{public ResultData Result;public ulong SceneHandleRaw;public EntityId HostEntityId;public string HostName;public IExplorationSession Session;public string ExpectedId;public DispatchData Pending;}

        /// <summary>begin, status, next, back, status, restore の固定commandを受け取る。</summary>
        internal static string Execute(string command){
            bool fixtureReady=false;
            try{
                RequireTarget(command=="solar-ui-dispatch-begin");
                fixtureReady=true;
                switch(command){
                    case "solar-ui-dispatch-begin":Begin();break;
                    case "solar-ui-dispatch-status":CompletePending();break;
                    case "solar-ui-dispatch-next":DispatchNext();break;
                    case "solar-ui-dispatch-back":DispatchBack();break;
                    case "solar-ui-dispatch-restore":RestoreSelection();break;
                    default:throw new ArgumentException("Unknown dispatch review command: "+command,nameof(command));
                }
                return Write();
            }catch(Exception e){
                string failureStatus=fixtureReady?"Failed":"Unavailable";
                if(s_Probe==null)s_Probe=new ProbeData{Result=new ResultData{phase=failureStatus,sceneDirtyBefore=SceneManager.GetActiveScene().isDirty}};
                s_Probe.Result.phase=failureStatus;s_Probe.Result.error=e.GetType().Name+": "+e.Message;
                if(s_Probe.Pending!=null){s_Probe.Pending.status=failureStatus;if(!s_Probe.Result.dispatches.Contains(s_Probe.Pending))s_Probe.Result.dispatches.Add(s_Probe.Pending);s_Probe.Pending=null;}
                CleanupObserver();return Write();
            }
        }
        private static void RequireTarget(bool allowFreshBegin){
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("Play mode required.");
            if(SceneManager.sceneCount!=1)throw new InvalidOperationException("Sole SolarSystem scene required.");
            Scene scene=SceneManager.GetActiveScene();if(scene.path!=ScenePath)throw new InvalidOperationException("Active scene must be SolarSystem.");
            var directors=UnityEngine.Object.FindObjectsByType<SolarSystemDirector>(FindObjectsInactive.Exclude);
            if(directors.Length!=1||!directors[0].Started)throw new InvalidOperationException("Exactly one started SolarSystemDirector required.");
            var hosts=UnityEngine.Object.FindObjectsByType<SolarCatalogRuntimeHost>(FindObjectsInactive.Exclude);
            if(hosts.Length!=1||hosts[0].Session==null||hosts[0].Root==null||hosts[0].Root.panel==null)throw new InvalidOperationException("Exactly one attached SolarCatalogRuntimeHost required.");
            bool startingFresh=allowFreshBegin&&(s_Probe==null||s_Probe.Result.phase=="Unavailable"||s_Probe.Result.phase=="restored");
            if(s_Probe!=null&&!startingFresh&&(scene.handle.GetRawData()!=s_Probe.SceneHandleRaw||hosts[0].GetEntityId()!=s_Probe.HostEntityId||hosts[0].name!=s_Probe.HostName||hosts[0]!=s_Host||hosts[0].Session!=s_Probe.Session))
                throw new InvalidOperationException("Scene, host, or session identity changed during the probe.");
            s_Host=hosts[0];
        }
        private static ResultData NewResult(){
            Scene scene=SceneManager.GetActiveScene();var session=s_Host?.Session;
            return new ResultData{phase="Ready",hostEntityId=s_Host!=null?s_Host.GetEntityId().ToString():string.Empty,hostName=s_Host!=null?s_Host.name:string.Empty,
                originalSelection=session?.Current?.Id.Value??string.Empty,sceneDirtyBefore=scene.isDirty,sceneDirtyAfter=scene.isDirty,poseBefore=CapturePose()};
        }
        private static void Begin(){
            if(s_Probe!=null&&s_Probe.Result.phase!="Unavailable"&&s_Probe.Result.phase!="restored")throw new InvalidOperationException("A dispatch review is already active; run restore first.");
            if(s_Host.Session.Page.Items.Count<2)throw new InvalidOperationException("At least two visible target rows are required; profile/query were not changed.");
            var result=NewResult();s_Probe=new ProbeData{Result=result,SceneHandleRaw=SceneManager.GetActiveScene().handle.GetRawData(),HostEntityId=s_Host.GetEntityId(),HostName=s_Host.name,Session=s_Host.Session};
            string current=s_Probe.Session.Current?.Id.Value??string.Empty;
            Button first=FindTarget(s_Host.Root,current,null);
            if(first==null)throw new InvalidOperationException("No visible target distinct from the current selection.");
            result.firstSelection=TargetId(first);s_Probe.ExpectedId=result.firstSelection;
            ArmAndSend(first,"first");result.phase="first-pending";
        }
        private static void DispatchNext(){
            RequireActive("first-observed");
            if(s_Probe.Pending!=null)throw new InvalidOperationException("Read status for the pending first dispatch before continuing.");
            if(s_Probe.Result.dispatches.Count==0||s_Probe.Result.dispatches[0].status!="Observed")throw new InvalidOperationException("First selection was not observed; second dispatch refused.");
            Button second=FindTarget(s_Host.Root,s_Probe.Result.originalSelection,s_Probe.Result.firstSelection);
            if(second==null)throw new InvalidOperationException("No second distinct visible target is available.");
            s_Probe.Result.secondSelection=TargetId(second);s_Probe.ExpectedId=s_Probe.Result.secondSelection;
            ArmAndSend(second,"second");s_Probe.Result.phase="second-pending";
        }
        private static void DispatchBack(){
            RequireActive("second-observed");
            if(s_Probe.Pending!=null||s_Probe.Result.dispatches.Count<2||s_Probe.Result.dispatches[1].status!="Observed")throw new InvalidOperationException("Second selection was not observed; Back dispatch refused.");
            if(!s_Probe.Session.CanBack)throw new InvalidOperationException("Session Back is unavailable after the two observed selections.");
            Button back=s_Host.Root.Q<Button>("catalog-command-back");if(back==null)throw new InvalidOperationException("Back button is missing.");
            s_Probe.ExpectedId=s_Probe.Result.firstSelection;ArmAndSend(back,"back");s_Probe.Result.phase="back-pending";
        }
        private static void CompletePending(){
            if(s_Probe==null||s_Probe.Pending==null)throw new InvalidOperationException("No pending dispatch is available to observe.");
            DispatchData d=s_Probe.Pending;d.sessionAtNextCommand=s_Probe.Session.Current?.Id.Value??string.Empty;
            d.selectionMatchesAtNextCommand=d.sessionAtNextCommand==d.targetId;
            d.statusPollCount++;d.lastObservedFrame=Time.frameCount;d.observedFrames.Add(d.lastObservedFrame);d.observedSelections.Add(d.sessionAtNextCommand);
            if(d.selectionMatchesAtNextCommand)d.status="Observed";
            else if(Time.frameCount-d.sendFrame<3&&d.statusPollCount<6)d.status="Pending";
            else d.status=Time.frameCount-d.sendFrame>=3?"Failed":"Unavailable";
            if(d.status=="Pending")return;
            if(d.selectionMatchesAtNextCommand&&(d.phase=="first"||d.phase=="second"))s_Probe.Result.selectionActionCount++;
            s_Probe.Pending=null;CleanupObserver();
            if(d.phase=="first")s_Probe.Result.phase=d.status=="Observed"?"first-observed":"first-failed";
            else if(d.phase=="second")s_Probe.Result.phase=d.status=="Observed"?"second-observed":"second-failed";
            else if(d.phase=="back"){
                s_Probe.Result.poseAfter=CapturePose();s_Probe.Result.poseUnchanged=Same(s_Probe.Result.poseBefore,s_Probe.Result.poseAfter);
                s_Probe.Result.sceneDirtyAfter=SceneManager.GetActiveScene().isDirty;
                s_Probe.Result.phase=d.status=="Observed"&&s_Probe.Result.poseUnchanged?"back-observed":"back-failed";
            }
        }
        private static void ArmAndSend(Button button,string phase){
            if(button==null||button.panel==null)throw new InvalidOperationException("Target button is detached from its panel.");
            if(s_Probe.Pending!=null)throw new InvalidOperationException("Another event observation is pending.");
            var d=new DispatchData{phase=phase,targetId=phase=="back"?s_Probe.ExpectedId:TargetId(button),sessionBefore=s_Probe.Session.Current?.Id.Value??string.Empty,
                buttonAttached=button.panel!=null,buttonEnabled=button.enabledInHierarchy,sendFrame=Time.frameCount,lastObservedFrame=Time.frameCount};
            s_Probe.Pending=d;s_ObservedButton=button;s_ObservedRoot=s_Host.Root;
            s_RootTrickleCallback=evt=>{d.rootNavigationTrickleCount++;VisualElement target=evt.target as VisualElement;d.rootEventTargetType=target?.GetType().Name??string.Empty;d.rootEventTargetName=target?.name??string.Empty;d.rootSawExpectedTarget=target==button;};
            s_TrickleCallback=evt=>{if(evt.target==button)d.navigationTrickleCount++;};
            s_BubbleCallback=evt=>{if(evt.target==button)d.navigationBubbleCount++;};
            s_ClickedCallback=evt=>{d.clickableCallbackCount++;d.clickedEventType=evt?.GetType().Name??string.Empty;};
            s_ObservedRoot.RegisterCallback(s_RootTrickleCallback,TrickleDown.TrickleDown);
            button.RegisterCallback(s_TrickleCallback,TrickleDown.TrickleDown);button.RegisterCallback(s_BubbleCallback);button.clickable.clickedWithEventInfo+=s_ClickedCallback;
            using(NavigationSubmitEvent evt=NavigationSubmitEvent.GetPooled(EventModifiers.None)){evt.target=button;button.SendEvent(evt);}
            d.sendReturned=true;d.sessionImmediate=s_Probe.Session.Current?.Id.Value??string.Empty;s_Probe.Result.dispatches.Add(d);
        }
        private static void RestoreSelection(){
            if(s_Probe==null)throw new InvalidOperationException("No active dispatch review to restore.");
            if(s_Probe.Pending!=null)throw new InvalidOperationException("Observe the pending event before restore.");
            string before=s_Probe.Session.Current?.Id.Value??string.Empty;
            bool restored=s_Probe.Session.Select(string.IsNullOrEmpty(s_Probe.Result.originalSelection)?default:new ExplorationTargetId(s_Probe.Result.originalSelection));
            s_Probe.Result.restoreMode="Direct Session.Select used only for cleanup; it is not UI callback evidence.";
            s_Probe.Result.phase=restored&&(s_Probe.Session.Current?.Id.Value??string.Empty)==s_Probe.Result.originalSelection?"restored":"restore-failed";
            s_Probe.Result.sceneDirtyAfter=SceneManager.GetActiveScene().isDirty;s_Probe.Result.poseAfter=CapturePose();s_Probe.Result.poseUnchanged=Same(s_Probe.Result.poseBefore,s_Probe.Result.poseAfter);
            s_Probe.Result.dispatches.Add(new DispatchData{phase="restore",sessionBefore=before,sessionAtNextCommand=s_Probe.Session.Current?.Id.Value??string.Empty,status=restored?"CleanupOnly":"Failed"});
            CleanupObserver();
        }
        private static Button FindTarget(VisualElement root,string excludeA,string excludeB){
            foreach(Button button in root.Query<Button>().ToList())if(button.name.StartsWith("catalog-target-",StringComparison.Ordinal)){
                string id=TargetId(button);if(id.Length>0&&id!=excludeA&&id!=excludeB)return button;
            }
            return null;
        }
        private static string TargetId(Button button)=>button.name.Substring("catalog-target-".Length);
        private static void RequireActive(string expectedPhase){if(s_Probe==null||s_Probe.Result.phase!=expectedPhase)throw new InvalidOperationException("Expected phase "+expectedPhase+".");}
        private static void CleanupObserver(){
            if(s_ObservedRoot!=null&&s_RootTrickleCallback!=null)s_ObservedRoot.UnregisterCallback(s_RootTrickleCallback,TrickleDown.TrickleDown);
            if(s_ObservedButton!=null){
                if(s_TrickleCallback!=null)s_ObservedButton.UnregisterCallback(s_TrickleCallback,TrickleDown.TrickleDown);
                if(s_BubbleCallback!=null)s_ObservedButton.UnregisterCallback(s_BubbleCallback);
                if(s_ClickedCallback!=null&&s_ObservedButton.clickable!=null)s_ObservedButton.clickable.clickedWithEventInfo-=s_ClickedCallback;
            }
            s_ObservedRoot=null;s_ObservedButton=null;s_RootTrickleCallback=null;s_TrickleCallback=null;s_BubbleCallback=null;s_ClickedCallback=null;
        }
        private static PoseData CapturePose(){
            var director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();Camera camera=director!=null?director.RenderCamera:null;L.Transform pose=camera!=null?camera.GetComponent<L.Transform>():null;
            if(camera==null||pose==null||pose!=director.CameraPose)throw new InvalidOperationException("Director camera Logical Transform is unavailable.");
            L.Vector3 p=pose.LocalPosition;L.Quaternion r=pose.LocalRotation;
            return new PoseData{sceneHandleRaw=camera.gameObject.scene.handle.GetRawData().ToString(CultureInfo.InvariantCulture),cameraEntityIdHex=UnityEngine.EntityId.ToULong(camera.GetEntityId()).ToString("X16",CultureInfo.InvariantCulture),positionRaw3Hex=Raw(p),rotationRaw2Hex=Raw(r)};
        }
        private static string[] Raw(L.Vector3 v)=>new[]{Raw(v.X.Raw),Raw(v.Y.Raw),Raw(v.Z.Raw)};
        private static string[] Raw(L.Quaternion v)=>new[]{Raw(v.X.Raw),Raw(v.Y.Raw),Raw(v.Z.Raw),Raw(v.W.Raw)};
        private static string Raw(L.IntRaw v)=>string.Join(":",v.Limb0.ToString("X16",CultureInfo.InvariantCulture),v.Limb1.ToString("X16",CultureInfo.InvariantCulture),v.Limb2.ToString("X16",CultureInfo.InvariantCulture));
        private static string Raw(L.IntRaw128 v)=>string.Join(":",v.Limb0.ToString("X16",CultureInfo.InvariantCulture),v.Limb1.ToString("X16",CultureInfo.InvariantCulture));
        private static bool Same(PoseData a,PoseData b)=>a!=null&&b!=null&&a.sceneHandleRaw==b.sceneHandleRaw&&a.cameraEntityIdHex==b.cameraEntityIdHex&&Equal(a.positionRaw3Hex,b.positionRaw3Hex)&&Equal(a.rotationRaw2Hex,b.rotationRaw2Hex);
        private static bool Equal(string[] a,string[] b){if(a==null||b==null||a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
        private static string Write(){
            if(s_Probe==null)s_Probe=new ProbeData{Result=NewResult()};
            Scene scene=SceneManager.GetActiveScene();s_Probe.Result.sceneDirtyAfter=scene.isDirty;
            string path=Path.GetFullPath(OutputPath);Directory.CreateDirectory(Path.GetDirectoryName(path));string json=JsonUtility.ToJson(s_Probe.Result,true);
            File.WriteAllText(path,json+Environment.NewLine,new System.Text.UTF8Encoding(false));return json+"\noutput="+path;
        }
    }
}
