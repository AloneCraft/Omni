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
    /// <summary>Solar catalog UI callback exercise候補。Scene/PanelSettingsの保存やPlay操作は行わず、明示commandでのみ実行する。</summary>
    internal static class SolarUiExerciseCandidate{
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private const string OutputPath="TestResults/ChatConsolidation/20261026-163640/Execution02/SolarUiExercise/ReviewedCandidate/current-run.json";
        private static SolarCatalogRuntimeHost s_Host;
        private static ulong s_SceneHandleRaw;
        private static bool s_SceneDirty;
        private static string s_Profile,s_Query,s_Scale,s_Selection;
        private static bool s_Saved;
        private static readonly List<StateData> s_States=new List<StateData>();

        [Serializable] private sealed class PoseData{public string sceneHandleRaw,cameraEntityIdHex;public string[] positionRaw3Hex,rotationRaw2Hex;}
        [Serializable] private sealed class ElementData{public string type,name,text;public float x,y,width,height,fontSize;public string backgroundRgba,colorRgba;}
        [Serializable] private sealed class StateData{
            public string command,profile,query,scale,selection,selectedBeforeBack,selectedAfterBack,status;public string[] selectionIds;public int pageOffset,pageSize,pageMatches,resultButtons,selectionActionCount;
            public bool ready,sceneDirtyBefore,sceneDirtyAfter,poseSame,backReturnedToFirst,queryInputFound,profileDropdownFound,scaleDropdownFound;
            public PoseData poseBefore,poseAfter;public List<ElementData> elements=new List<ElementData>();public string error;
        }
        [Serializable] private sealed class ResultData{public string baselineSha="27ce45848d14d47ed933a43ff6a1b878f8263a09";public string limitation="UI Toolkit value callbacks / in-process selection only; not OS input, Editor input, or Player input evidence.";public List<StateData> states=new List<StateData>();public StateData restore;}

        /// <summary>profile-all, query-mercury, scale-100/125/150, select-two-back, status, restoreの固定操作を提供する。</summary>
        internal static string Execute(string command){
            try{RequireReady();}
            catch(Exception e){s_States.Add(new StateData{command=command,status="Unavailable",error=e.GetType().Name+": "+e.Message});return Write();}
            try{
                switch(command){
                    case "solar-ui-exercise-profile-all":SaveIfNeeded();SetProfile("全件","All");if(s_Host.Session.Profile!=ExplorationProfile.Full)throw new InvalidOperationException("Profile callback did not select Full.");break;
                    case "solar-ui-exercise-query-mercury":SaveIfNeeded();SetQuery("水星");if(s_Host.Session.Query!="水星")throw new InvalidOperationException("Query callback did not apply the fixed query.");break;
                    case "solar-ui-exercise-scale-100":SaveIfNeeded();SetScale("100%");break;
                    case "solar-ui-exercise-select-two-back":SaveIfNeeded();ExerciseSelectionBack();break;
                    case "solar-ui-exercise-status":SaveIfNeeded();break;
                    case "solar-ui-exercise-restore":Restore();break;
                    default:throw new ArgumentException("Unknown Solar UI exercise command: "+command,nameof(command));
                }
                if(command!="solar-ui-exercise-restore"&&command!="solar-ui-exercise-select-two-back")Capture(command);
                return Write();
            }catch(Exception e){var d=new StateData{command=command,status="Failed",error=e.GetType().Name+": "+e.Message};s_States.Add(d);return Write();}
        }
        private static void RequireReady(){
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("Play mode required.");
            if(SceneManager.sceneCount!=1)throw new InvalidOperationException("Sole SolarSystem scene required.");
            Scene scene=SceneManager.GetActiveScene();if(scene.path!=ScenePath)throw new InvalidOperationException("Active scene must be SolarSystem.");
            var directors=UnityEngine.Object.FindObjectsByType<SolarSystemDirector>(FindObjectsInactive.Exclude);
            if(directors.Length!=1||!directors[0].Started)throw new InvalidOperationException("Exactly one started SolarSystemDirector required.");
            var hosts=UnityEngine.Object.FindObjectsByType<SolarCatalogRuntimeHost>(FindObjectsInactive.Exclude);
            if(hosts.Length!=1||hosts[0].Session==null||hosts[0].Root==null||hosts[0].Root.panel==null)throw new InvalidOperationException("Exactly one mounted SolarCatalogRuntimeHost with attached panel required; readiness is not settled.");
            SolarCatalogRuntimeHost foundHost=hosts[0];
            if(s_Saved&&(s_SceneHandleRaw!=scene.handle.GetRawData()||s_Host==null||foundHost!=s_Host||foundHost.Session==null))
                throw new InvalidOperationException("Exercise Scene or host identity changed; restore is unavailable.");
            s_Host=foundHost;
        }
        private static void SaveIfNeeded(){
            if(s_Saved)return;var root=s_Host.Root;
            var q=root.Q<TextField>("catalog-query");var p=root.Q<DropdownField>("catalog-profile");var z=root.Q<DropdownField>("catalog-scale");
            if(q==null||p==null)throw new InvalidOperationException("Expected query/profile UI elements were not found.");
            Rect layout=root.worldBound;if(!float.IsFinite(layout.x)||!float.IsFinite(layout.y)||!float.IsFinite(layout.width)||!float.IsFinite(layout.height)||layout.width<=0||layout.height<=0)throw new InvalidOperationException("UI layout has not settled.");
            s_Query=q.value;s_Profile=p.value;s_Scale=z?.value??"100%";s_Selection=s_Host.Session.Current?.Id.Value??string.Empty;
            s_SceneHandleRaw=SceneManager.GetActiveScene().handle.GetRawData();s_SceneDirty=SceneManager.GetActiveScene().isDirty;s_Saved=true;
        }
        private static void SetProfile(string ja,string en){var e=s_Host.Root.Q<DropdownField>("catalog-profile");e.value=FindChoice(e,ja,en);}
        private static void SetQuery(string value){var e=s_Host.Root.Q<TextField>("catalog-query");e.value=value;}
        private static void SetScale(string value){if(value!="100%")throw new InvalidOperationException("UI scale is fixed at 100%.");}
        private static string FindChoice(DropdownField e,string ja,string en){foreach(string value in e.choices)if(value==ja||value==en)return value;throw new InvalidOperationException("Dropdown choice not found: "+ja+" / "+en);}
        private static void ExerciseSelectionBack(){
            var session=s_Host.Session;var root=s_Host.Root;var before=CapturePose();
            SetProfile("全件","All");SetQuery(string.Empty);
            string original=session.Current?.Id.Value??string.Empty;
            var selectionIds=new List<string>(2);
            string first=FindVisibleTargetId(root,original,null);
            ClickTarget(root,first);
            if(session.Current?.Id.Value!=first)throw new InvalidOperationException("First target button callback did not select its target.");
            selectionIds.Add(first);
            string second=FindVisibleTargetId(root,original,first);
            ClickTarget(root,second);
            if(session.Current?.Id.Value!=second)throw new InvalidOperationException("Second target button callback did not select its target.");
            selectionIds.Add(second);
            if(!session.CanBack)throw new InvalidOperationException("Back history did not become available after two target selections.");
            var backButton=root.Q<Button>("catalog-command-back");if(backButton==null)throw new InvalidOperationException("Back button is unavailable.");
            Submit(backButton);
            bool back=session.Current?.Id.Value==first;var after=CapturePose();
            var data=new StateData{command="solar-ui-exercise-select-two-back",status=back&&Same(before,after)?"Observed":"Failed",profile=session.Profile.ToString(),query=SafeQuery(session.Query),scale=root.Q<DropdownField>("catalog-scale")?.value,selection=session.Current?.Id.Value??string.Empty,selectedBeforeBack=second,selectedAfterBack=session.Current?.Id.Value??string.Empty,selectionIds=selectionIds.ToArray(),selectionActionCount=selectionIds.Count,pageOffset=session.Page.Offset,pageSize=session.Page.PageSize,pageMatches=session.Page.TotalMatches,resultButtons=root.Query<Button>().ToList().FindAll(b=>b.name.StartsWith("catalog-target-",StringComparison.Ordinal)).Count,ready=root.panel!=null,poseBefore=before,poseAfter=after,poseSame=Same(before,after),backReturnedToFirst=back,sceneDirtyBefore=s_SceneDirty,sceneDirtyAfter=SceneManager.GetActiveScene().isDirty};
            AddElements(root,data);s_States.Add(data);
        }
        private static string FindVisibleTargetId(VisualElement root,string excludedA,string excludedB){
            foreach(Button button in root.Query<Button>().ToList()){
                if(!button.name.StartsWith("catalog-target-",StringComparison.Ordinal))continue;
                string id=button.name.Substring("catalog-target-".Length);
                if(id.Length>0&&id!=excludedA&&id!=excludedB)return id;
            }
            throw new InvalidOperationException("Two distinct visible target buttons are required for a deterministic Back exercise.");
        }
        private static void ClickTarget(VisualElement root,string id){
            Button button=root.Q<Button>("catalog-target-"+id);
            if(button==null)throw new InvalidOperationException("Target button disappeared before callback dispatch.");
            Submit(button);
        }
        private static void Submit(Button button){
            using(NavigationSubmitEvent evt=NavigationSubmitEvent.GetPooled(EventModifiers.None))button.SendEvent(evt);
        }
        private static void Capture(string command){
            var root=s_Host.Root;var session=s_Host.Session;var q=root.Q<TextField>("catalog-query");var p=root.Q<DropdownField>("catalog-profile");var z=root.Q<DropdownField>("catalog-scale");
            var d=new StateData{command=command,status="Observed",profile=session.Profile.ToString(),query=SafeQuery(session.Query),scale=z?.value,selection=session.Current?.Id.Value??string.Empty,
                pageOffset=session.Page.Offset,pageSize=session.Page.PageSize,pageMatches=session.Page.TotalMatches,resultButtons=root.Query<Button>().ToList().FindAll(b=>b.name.StartsWith("catalog-target-",StringComparison.Ordinal)).Count,
                ready=root.panel!=null,queryInputFound=q!=null,profileDropdownFound=p!=null,scaleDropdownFound=z!=null,sceneDirtyBefore=s_SceneDirty,sceneDirtyAfter=SceneManager.GetActiveScene().isDirty,poseBefore=CapturePose(),poseAfter=CapturePose()};
            AddElements(root,d);
            s_States.Add(d);
        }
        private static void AddElements(VisualElement root,StateData data){
            Add(root,data);
            foreach(VisualElement e in root.Query<VisualElement>().ToList())
                if(e.name=="catalog-query"||e.name=="catalog-profile"||e.name=="catalog-scale"||e.name.StartsWith("catalog-command-",StringComparison.Ordinal)||e.name.StartsWith("catalog-target-",StringComparison.Ordinal)||e.ClassListContains("unity-text-input"))Add(e,data);
        }
        private static string SafeQuery(string value)=>value=="水星"?value:"<length:"+(value?.Length??0)+">";
        private static string ElementText(VisualElement e){
            if(e is TextField field)return SafeQuery(field.value);
            if(e.name=="catalog-query"||e.ClassListContains("unity-text-input"))return "<input-text-redacted>";
            return e is Button b?b.text:e is DropdownField x?x.value:e is Label l?l.text:string.Empty;
        }
        private static void Add(VisualElement e,StateData d){var r=e.worldBound;Color c=e.resolvedStyle.backgroundColor;d.elements.Add(new ElementData{type=e.GetType().Name,name=e.name,text=ElementText(e),x=r.x,y=r.y,width=r.width,height=r.height,fontSize=e.resolvedStyle.fontSize,backgroundRgba=ColorUtility.ToHtmlStringRGBA(c),colorRgba=ColorUtility.ToHtmlStringRGBA(e.resolvedStyle.color)});}
        private static PoseData CapturePose(){
            var director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();Camera camera=director.RenderCamera;L.Transform pose=camera!=null?camera.GetComponent<L.Transform>():null;
            if(camera==null||pose==null||pose!=director.CameraPose)throw new InvalidOperationException("Director camera Logical Transform is unavailable.");
            L.Vector3 pos=pose.LocalPosition;L.Quaternion rot=pose.LocalRotation;
            return new PoseData{sceneHandleRaw=camera.gameObject.scene.handle.GetRawData().ToString(CultureInfo.InvariantCulture),cameraEntityIdHex=UnityEngine.EntityId.ToULong(camera.GetEntityId()).ToString("X16",CultureInfo.InvariantCulture),positionRaw3Hex=Raw(pos),rotationRaw2Hex=Raw(rot)};
        }
        private static string[] Raw(L.Vector3 v)=>new[]{Raw(v.X.Raw),Raw(v.Y.Raw),Raw(v.Z.Raw)};
        private static string[] Raw(L.Quaternion v)=>new[]{Raw(v.X.Raw),Raw(v.Y.Raw),Raw(v.Z.Raw),Raw(v.W.Raw)};
        private static string Raw(L.IntRaw v)=>string.Join(":",v.Limb0.ToString("X16",CultureInfo.InvariantCulture),v.Limb1.ToString("X16",CultureInfo.InvariantCulture),v.Limb2.ToString("X16",CultureInfo.InvariantCulture));
        private static string Raw(L.IntRaw128 v)=>string.Join(":",v.Limb0.ToString("X16",CultureInfo.InvariantCulture),v.Limb1.ToString("X16",CultureInfo.InvariantCulture));
        private static bool Same(PoseData a,PoseData b)=>a!=null&&b!=null&&a.sceneHandleRaw==b.sceneHandleRaw&&a.cameraEntityIdHex==b.cameraEntityIdHex&&Equal(a.positionRaw3Hex,b.positionRaw3Hex)&&Equal(a.rotationRaw2Hex,b.rotationRaw2Hex);
        private static bool Equal(string[] a,string[] b){if(a==null||b==null||a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
        private static void Restore(){
            if(!s_Saved)throw new InvalidOperationException("No exercise snapshot exists in this editor session.");
            if(SceneManager.GetActiveScene().handle.GetRawData()!=s_SceneHandleRaw)throw new InvalidOperationException("Scene identity changed; saved UI values were not applied.");
            SetProfile(s_Profile,s_Profile);SetQuery(s_Query);SetScale(s_Scale);
            if(!s_Host.Session.Select(string.IsNullOrEmpty(s_Selection)?default:new ExplorationTargetId(s_Selection)))throw new InvalidOperationException("Original selection could not be restored.");
            var d=new StateData{command="solar-ui-exercise-restore",status="Observed",profile=s_Host.Session.Profile.ToString(),query=SafeQuery(s_Host.Session.Query),scale="100%",sceneDirtyBefore=s_SceneDirty,sceneDirtyAfter=SceneManager.GetActiveScene().isDirty,poseBefore=CapturePose(),poseAfter=CapturePose()};d.poseSame=Same(d.poseBefore,d.poseAfter);s_Saved=false;s_States.Clear();s_States.Add(d);
        }
        private static string Write(){var result=new ResultData{states=new List<StateData>(s_States)};string json=JsonUtility.ToJson(result,true),path=Path.GetFullPath(OutputPath);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,json+Environment.NewLine,new System.Text.UTF8Encoding(false));return json+"\noutput="+path;}
    }
}









