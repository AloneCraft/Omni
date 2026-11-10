// Candidate only: copy into the SolarSystem Editor assembly after review.
// This type has no Unity initialization attribute and performs no work until Execute is called.
using System;
using System.Collections.Generic;
using System.IO;
using Omni.Exploration;
using Omni.SolarSystem;
using Omni.SolarSystem.Exploration.Ui;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Editor{
    internal static class SolarUiMountProbeCandidate{
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private const string TablePath="Assets/Omni/Demos/SolarSystem/Data/MinorBodies.bytes";
        private const string OutputPath="TestResults/ChatConsolidation/20261026-163640/Execution02/SolarUiMountProbe/current-run.json";
        private static SolarCatalogRuntimeHost s_OwnedHost;
        private static EntityId s_HostInstanceId;
        private static ulong s_SceneHandle;
        private static bool s_DirtyBefore;

        [Serializable] private sealed class BoundsData{public float x,y,width,height;public bool finite;}
        [Serializable] private sealed class ElementData{
            public string type,name,text,font;public BoundsData worldBound;public float fontSize,minHeight;public bool fontSizeFinite,minHeightFinite;
        }
        [Serializable] private sealed class StatusData{
            public string command,scene,profile,query,selection,error;
            public string hostInstanceId;public ulong sceneHandle;public int pageOffset,pageSize,pageMatches;
            public bool playMode,ownsHost,sceneDirtyBefore,sceneDirtyAfter,sessionAvailable,panelRootAvailable,
                rootHasPanel,canBack,canForward,moving,inputGate,catalogInsetsFinite,overlapAvailable,overlapsHudTop,overlapsHudBottom;
            public BoundsData rootWorldBound;public float catalogTopInset,catalogBottomInset;
            public List<ElementData> elements=new List<ElementData>();
        }

        // SolarSystemAutomation.Execute の3つの固定commandからのみ呼ぶ。
        internal static string Execute(string command){
            switch(command){
                case "catalog-probe-mount":return Mount();
                case "catalog-probe-status":return Status();
                case "catalog-probe-unmount":return Unmount();
                default:throw new ArgumentException("Unknown Solar UI probe command: "+command,nameof(command));
            }
        }
        private static (SolarSystemDirector director,SolarSystemHud hud) RequireTarget(){
            if(!string.Equals(Path.GetFullPath(Path.GetDirectoryName(Application.dataPath)),@"G:\Unity\6.6\Omni",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("G checkout required.");
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("Play mode required.");
            Scene scene=SceneManager.GetActiveScene();
            if(scene.path!=ScenePath||SceneManager.sceneCount!=1)throw new InvalidOperationException("Active scene must be the sole SolarSystem scene.");
            SolarSystemDirector director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();
            if(director==null||!director.Started)throw new InvalidOperationException("Started SolarSystem Director not found.");
            SolarSystemHud hud=UnityEngine.Object.FindAnyObjectByType<SolarSystemHud>();
            if(hud==null||hud.GetComponent<PanelRenderer>()==null)throw new InvalidOperationException("Existing HUD with PanelRenderer is required.");
            return(director,hud);
        }
        private static string Mount(){
            var target=RequireTarget();
            SolarCatalogRuntimeHost existing=FindHostInScene(SceneManager.GetActiveScene());
            if(existing!=null)throw new InvalidOperationException("A SolarCatalogRuntimeHost already exists; it was left unchanged.");
            TextAsset table=AssetDatabase.LoadAssetAtPath<TextAsset>(TablePath);
            if(table==null)throw new FileNotFoundException("MinorBodies.bytes was not found at "+TablePath);
            Scene scene=SceneManager.GetActiveScene();
            s_SceneHandle=scene.handle.GetRawData();s_DirtyBefore=scene.isDirty;
            s_OwnedHost=target.hud.gameObject.AddComponent<SolarCatalogRuntimeHost>();
            s_HostInstanceId=s_OwnedHost.GetEntityId();
            try{s_OwnedHost.Configure(table,target.director);}
            catch{UnityEngine.Object.DestroyImmediate(s_OwnedHost);ClearOwner();throw;}
            return WriteStatus("catalog-probe-mount",null);
        }
        private static string Status(){
            RequireTarget();
            return WriteStatus("catalog-probe-status",null);
        }
        private static string Unmount(){
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("Play mode required to unmount the transient probe host.");
            if(s_OwnedHost==null||s_OwnedHost.GetEntityId()!=s_HostInstanceId)
                throw new InvalidOperationException("This probe does not own a live host instance.");
            Scene scene=SceneManager.GetActiveScene();
            if(scene.handle.GetRawData()!=s_SceneHandle)throw new InvalidOperationException("Active scene differs from the scene recorded at mount; host retained.");
            UnityEngine.Object.DestroyImmediate(s_OwnedHost);
            string result=WriteStatus("catalog-probe-unmount",null);
            ClearOwner();
            return result;
        }
        private static void ClearOwner(){s_OwnedHost=null;s_HostInstanceId=default;s_SceneHandle=0;s_DirtyBefore=false;}
        private static string WriteStatus(string command,string error){
            Scene scene=SceneManager.GetActiveScene();
            var data=new StatusData{command=command,scene=scene.path,sceneHandle=scene.handle.GetRawData(),playMode=EditorApplication.isPlaying,
                ownsHost=s_OwnedHost!=null&&s_OwnedHost.GetEntityId()==s_HostInstanceId,hostInstanceId=s_HostInstanceId.ToString(),
                sceneDirtyBefore=s_DirtyBefore,sceneDirtyAfter=scene.isDirty,error=error};
            SolarSystemDirector director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();
            if(director!=null)data.inputGate=director.CatalogTextInputActive;
            SolarSystemHud hud=UnityEngine.Object.FindAnyObjectByType<SolarSystemHud>();
            if(hud!=null){
                data.catalogTopInset=hud.CatalogTopInset;data.catalogBottomInset=hud.CatalogBottomInset;
                data.catalogInsetsFinite=float.IsFinite(data.catalogTopInset)&&float.IsFinite(data.catalogBottomInset);
            }
            SolarCatalogRuntimeHost host=data.ownsHost?s_OwnedHost:FindHostInScene(scene);
            IExplorationSession session=host!=null?host.Session:null;
            data.sessionAvailable=session!=null;
            if(host!=null){
                data.panelRootAvailable=host.Root!=null;data.rootHasPanel=host.Root!=null&&host.Root.panel!=null;
                if(host.Root!=null){
                    data.rootWorldBound=Bounds(host.Root.worldBound);AddElements(host.Root,data.elements);
                    if(host.Root.panel!=null&&data.catalogInsetsFinite){
                        Rect panelBounds=Bounds(host.Root.panel.visualTree.worldBound).finite?host.Root.panel.visualTree.worldBound:default;
                        Rect rootBounds=host.Root.worldBound;
                        if(panelBounds.width>0&&panelBounds.height>0){
                            data.overlapAvailable=data.rootWorldBound.finite;
                            data.overlapsHudTop=rootBounds.y<panelBounds.y+data.catalogTopInset;
                            data.overlapsHudBottom=rootBounds.yMax>panelBounds.yMax-data.catalogBottomInset;
                        }
                    }
                }
            }
            if(session!=null){
                data.profile=session.Profile.ToString();data.query=string.IsNullOrEmpty(session.Query)?string.Empty:"<"+session.Query.Length+" characters>";data.selection=session.Current?.Id.Value??string.Empty;
                data.pageOffset=session.Page.Offset;data.pageSize=session.Page.PageSize;data.pageMatches=session.Page.TotalMatches;
                data.canBack=session.CanBack;data.canForward=session.CanForward;data.moving=session.Moving;
                foreach(ExplorationCommand c in Enum.GetValues(typeof(ExplorationCommand)))
                    data.elements.Add(new ElementData{type="command-capability",name=c.ToString(),text=session.CanExecute(c).ToString()});
            }
            string json=JsonUtility.ToJson(data,true);string full=Path.GetFullPath(OutputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full));File.WriteAllText(full,json+Environment.NewLine);
            return json+"\noutput="+full;
        }
        private static float Number(float value)=>float.IsFinite(value)?value:0;
        private static BoundsData Bounds(Rect r)=>new BoundsData{x=Number(r.x),y=Number(r.y),width=Number(r.width),height=Number(r.height),
            finite=float.IsFinite(r.x)&&float.IsFinite(r.y)&&float.IsFinite(r.width)&&float.IsFinite(r.height)};
        private static SolarCatalogRuntimeHost FindHostInScene(Scene scene){
            foreach(SolarCatalogRuntimeHost host in UnityEngine.Object.FindObjectsByType<SolarCatalogRuntimeHost>(FindObjectsInactive.Include))
                if(host!=null&&host.gameObject.scene.handle.GetRawData()==scene.handle.GetRawData())return host;
            return null;
        }
        private static void AddElements(VisualElement root,List<ElementData> output){
            Add(root,output);
            foreach(Button e in root.Query<Button>().ToList())Add(e,output);
            foreach(TextField e in root.Query<TextField>().ToList())Add(e,output);
            foreach(Label e in root.Query<Label>().ToList())Add(e,output);
            foreach(DropdownField e in root.Query<DropdownField>().ToList())Add(e,output);
        }
        private static void Add(VisualElement e,List<ElementData> output){
            string text=e is Button b?b.text:e is Label l?l.text:e is DropdownField d?d.value:string.Empty;
            object font=e.resolvedStyle.unityFont;
            string fontName=font is Font unityFont?unityFont.name:font?.ToString()??string.Empty;
            output.Add(new ElementData{type=e.GetType().Name,name=e.name,text=text,font=fontName,
                fontSize=Number(e.resolvedStyle.fontSize),minHeight=Number(e.resolvedStyle.minHeight.value),fontSizeFinite=float.IsFinite(e.resolvedStyle.fontSize),minHeightFinite=e.resolvedStyle.minHeight.keyword==StyleKeyword.Undefined&&float.IsFinite(e.resolvedStyle.minHeight.value),worldBound=Bounds(e.worldBound)});
        }
    }
}
