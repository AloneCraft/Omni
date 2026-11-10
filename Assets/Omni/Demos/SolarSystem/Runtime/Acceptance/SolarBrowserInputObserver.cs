using System;
using System.Runtime.InteropServices;
using Omni;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using Omni.SolarSystem.Exploration.Ui;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Omni.SolarSystem{
    /// <summary>明示WebGL opt-inのみ。実入力を生成せず観測を既存jslibへ渡す。</summary>
    public sealed class SolarBrowserInputObserver:MonoBehaviour{
        [Serializable] sealed class RectData{public float x,y,width,height;public bool pick;}
        [Serializable] sealed class Snapshot{
            public string status="waiting",reason="",selection="",focus="",activation="",mode="",pose="",cameraId="",profile="",query="";
            public int frame,screenWidth,screenHeight,renderFrame=-1,spaceDown,spaceUp,arrowDown,mouseDown,mouseUp,mouseMove,mouseWheel,uiSpaceDown,uiArrowDown,sessionChanges;
            public double time,tt,dx,dy,dz,distance;public float fov,mouseX,mouseY;public bool paused,suppressed,moving,pointerOverUi,spacePressed,mousePressed;
            public string tourBody="",tourFailure="",tourOrder="";public int tourVisited;public bool tourRunning,tourButtonPresent,tourUiHidden;public RectData tourButton=new RectData();public double tourX,tourY,tourZ;public float tourQx,tourQy,tourQz,tourQw;
            public RectData catalogViewport=new RectData();public float catalogScrollOffset;
            public int matches,visibleRows,materializedButtons;public string firstVisibleId="",lastVisibleId="";public RectData profileControl=new RectData(),profileAllOption=new RectData(),profileRepresentativeOption=new RectData();
            public Vector2 map0,mapX,mapY,dragPanel,dragMidPanel,dragEndPanel;public bool dragPickFree,dragMidPickFree,dragEndPickFree;public float scrollOffset;public RectData earth=new RectData(),moon=new RectData(),resultsViewport=new RectData();
        }
        private SolarSystemDirector director;private SolarCatalogRuntimeHost host;private IExplorationSession sessionOwner;private Snapshot state=new Snapshot();private double next;private bool ready;private VisualElement root;private int renderFrame=-1;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void Launch(){
#if UNITY_WEBGL && !UNITY_EDITOR
            string url=Application.absoluteURL??"";
            if(SolarSystemDirector.FindArgumentValue("solar-browser-input-observe=",Array.Empty<string>(),url)!="1")return;
            var obj=new GameObject("SolarBrowserInputObserver");DontDestroyOnLoad(obj);obj.AddComponent<SolarBrowserInputObserver>();
#endif
        }
        private void Start(){
            if(!string.IsNullOrEmpty(SolarSystemDirector.FindArgumentValue("solar-acceptance=",Array.Empty<string>(),Application.absoluteURL))){state.status="unavailable";state.reason="solar-acceptance conflicts with normal input";Publish();enabled=false;return;}
            RenderPipelineManager.endCameraRendering+=OnRender;
        }
        private void OnRender(ScriptableRenderContext context,Camera camera){if(director!=null&&camera==director.RenderCamera)renderFrame=Time.frameCount;}
        private void OnKey(KeyDownEvent e){if(e.keyCode==KeyCode.Space)state.uiSpaceDown++;else if(e.keyCode==KeyCode.DownArrow)state.uiArrowDown++;}
        private void OnSessionChanged(){state.sessionChanges++;}
        private int lastTourVisited;private string tourOrder="";
        private void Update(){
            var keyboard=Keyboard.current;var mouse=Mouse.current;
            if(keyboard!=null){if(keyboard.spaceKey.wasPressedThisFrame)state.spaceDown++;if(keyboard.spaceKey.wasReleasedThisFrame)state.spaceUp++;if(keyboard.downArrowKey.wasPressedThisFrame)state.arrowDown++;state.spacePressed=keyboard.spaceKey.isPressed;}
            if(mouse!=null){if(mouse.leftButton.wasPressedThisFrame)state.mouseDown++;if(mouse.leftButton.wasReleasedThisFrame)state.mouseUp++;if(mouse.delta.ReadValue()!=Vector2.zero)state.mouseMove++;if(mouse.scroll.ReadValue()!=Vector2.zero)state.mouseWheel++;var pos=mouse.position.ReadValue();state.mouseX=pos.x;state.mouseY=pos.y;state.mousePressed=mouse.leftButton.isPressed;}
            if(!ready){
                director=FindAnyObjectByType<SolarSystemDirector>();host=FindAnyObjectByType<SolarCatalogRuntimeHost>();
                if(director!=null&&director.Started&&host!=null&&host.Session!=null&&host.Root?.panel!=null){
                    // setup only: freeze existing epoch; do not place camera/select/focus.
                    director.Clock.SetPaused(true);root=host.Root;sessionOwner=host.Session;sessionOwner.Changed+=OnSessionChanged;root.RegisterCallback<KeyDownEvent>(OnKey,TrickleDown.TrickleDown);ready=true;
                }
            }
            if(ready&&director!=null&&director.ExplorationVisited!=lastTourVisited){
                // 変化ごとに履歴を保持し、配信間隔の間の訪問も欠落させない。
                if(director.ExplorationVisited==0){tourOrder="";}else{tourOrder+=(tourOrder.Length==0?"":",")+director.ExplorationBody+":"+director.ExplorationVisited;}lastTourVisited=director.ExplorationVisited;
            }
            if(Time.realtimeSinceStartupAsDouble<next)return;next=Time.realtimeSinceStartupAsDouble+0.1;
            if(!ready){state.status="waiting";Publish();return;}
            if(host==null||host.Session!=sessionOwner||host.Root!=root||root.panel==null||director==null||director.RenderCamera==null){state.status="unavailable";state.reason="observer owner lost";Publish();enabled=false;return;}
            var session=host.Session;var panel=root.panel;var earth=root.Q<Button>("catalog-target-"+SolarExplorationCatalog.IdOf(SolarBody.Earth).Value);var moon=root.Q<Button>("catalog-target-"+SolarExplorationCatalog.IdOf(SolarBody.Moon).Value);
            RectData Bounds(VisualElement button){var result=new RectData();if(button==null||button.panel!=panel)return result;Rect r=button.worldBound;result.x=r.x;result.y=r.y;result.width=r.width;result.height=r.height;var pick=panel.Pick(r.center);result.pick=pick==button||pick!=null&&button.Contains(pick);return result;}
            var hud=FindAnyObjectByType<SolarSystemHud>();var tour=hud?.Root?.Q<Button>("solar-button.explorationTour");state.tourButton=new RectData();state.tourButtonPresent=tour!=null&&tour.panel==panel;state.tourUiHidden=hud?.CatalogMountRoot?.resolvedStyle.display==DisplayStyle.None;
            if(state.tourButtonPresent&&!state.tourUiHidden){var tr=tour.worldBound;var tp=panel.Pick(tr.center);state.tourButton=new RectData{x=tr.x,y=tr.y,width=tr.width,height=tr.height,pick=tp==tour||tp!=null&&tour.Contains(tp)};}
            state.tourRunning=director.ExplorationTourRunning;state.tourBody=director.ExplorationBody.ToString();state.tourVisited=director.ExplorationVisited;state.tourFailure=director.ExplorationFailure??"";state.tourOrder=tourOrder;
            var offset=SolarSystemMath.Difference(director.CameraController.Position,director.Position(SolarBody.Neptune));var q=director.CameraController.Rotation;
            state.tourX=offset.X;state.tourY=offset.Y;state.tourZ=offset.Z;state.tourQx=q.x;state.tourQy=q.y;state.tourQz=q.z;state.tourQw=q.w;
            state.frame=Time.frameCount;state.time=Time.realtimeSinceStartupAsDouble;state.screenWidth=Screen.width;state.screenHeight=Screen.height;state.earth=Bounds(earth);state.moon=Bounds(moon);
            var outer=root as ScrollView;state.catalogViewport=new RectData();
            if(outer!=null&&outer.panel==panel){Rect r=outer.contentViewport.worldBound;var pickedOuter=panel.Pick(r.center);state.catalogViewport=new RectData{x=r.x,y=r.y,width=r.width,height=r.height,pick=pickedOuter!=null&&(pickedOuter==outer||outer.Contains(pickedOuter))};state.catalogScrollOffset=outer.verticalScroller.value;}
            var results=root.Q<TreeView>("catalog-results")?.Q<ScrollView>();state.resultsViewport=new RectData();
            if(results!=null&&results.panel==panel){Rect vr=results.contentViewport.worldBound;var vp=panel.Pick(vr.center);state.resultsViewport=new RectData{x=vr.x,y=vr.y,width=vr.width,height=vr.height,pick=vp!=null&&(vp==results||results.Contains(vp))};state.scrollOffset=results.verticalScroller.value;}
            var list=root.Q<TreeView>("catalog-results");state.matches=session.Matches.Count;state.visibleRows=list?.itemsSource?.Count??0;state.materializedButtons=0;state.firstVisibleId="";state.lastVisibleId="";
            float firstY=float.PositiveInfinity,lastY=float.NegativeInfinity;
            if(list!=null)foreach(var button in list.Query<Button>().ToList()){
                if(!(button.name??"").StartsWith("catalog-target-",StringComparison.Ordinal))continue;
                state.materializedButtons++;var bounds=Bounds(button);if(!bounds.pick)continue;string id=button.name.Substring("catalog-target-".Length);
                if(bounds.y<firstY){firstY=bounds.y;state.firstVisibleId=id;}if(bounds.y>lastY){lastY=bounds.y;state.lastVisibleId=id;}
            }
            var profile=root.Q<DropdownField>("catalog-profile");state.profileControl=Bounds(profile);state.profileAllOption=new RectData();state.profileRepresentativeOption=new RectData();
            if(profile!=null)foreach(var label in panel.visualTree.Query<Label>().ToList()){
                if(profile.Contains(label))continue;
                if(label.text=="All"||label.text=="全件"){var bounds=Bounds(label.parent);if(bounds.pick)state.profileAllOption=bounds;}
                else if(label.text=="Highlights"||label.text=="代表"){var bounds=Bounds(label.parent);if(bounds.pick)state.profileRepresentativeOption=bounds;}
            }
            state.map0=RuntimePanelUtils.ScreenToPanel(panel,Vector2.zero);state.mapX=RuntimePanelUtils.ScreenToPanel(panel,new Vector2(Screen.width,0));state.mapY=RuntimePanelUtils.ScreenToPanel(panel,new Vector2(0,Screen.height));
            // 画面右寄りの候補は Pick で確認し、Node は全移動点を別途照合する。
            state.dragPanel=RuntimePanelUtils.ScreenToPanel(panel,new Vector2(Screen.width*.72f,Screen.height*.45f));state.dragMidPanel=RuntimePanelUtils.ScreenToPanel(panel,new Vector2(Screen.width*.72f+20,Screen.height*.45f+8));state.dragEndPanel=RuntimePanelUtils.ScreenToPanel(panel,new Vector2(Screen.width*.72f+40,Screen.height*.45f+16));var picked=panel.Pick(state.dragPanel);state.dragPickFree=picked==null||picked==panel.visualTree;var pickedMid=panel.Pick(state.dragMidPanel);state.dragMidPickFree=pickedMid==null||pickedMid==panel.visualTree;var pickedEnd=panel.Pick(state.dragEndPanel);state.dragEndPickFree=pickedEnd==null||pickedEnd==panel.visualTree;
            state.selection=session.Current?.Id.Value??"";state.focus=(panel.focusController.focusedElement as VisualElement)?.name??"";state.activation=session.LastActivationAction?.ToString()??"";state.profile=session.Profile.ToString();state.query=session.Query;
            state.paused=director.Clock.Paused;state.tt=director.Clock.TtSeconds;state.suppressed=director.InputSuppressed;state.moving=director.CatalogNavigationMoving;state.mode=director.CameraController.CurrentMode.ToString();state.pointerOverUi=director.PointerOverUi;
            state.fov=director.RenderCamera.fieldOfView;state.pose=JsonUtility.ToJson(director.CameraPose);state.cameraId=director.RenderCamera.GetEntityId().ToString();state.renderFrame=renderFrame;
            if(director.SelectedBody.HasValue){var v=SolarSystemMath.Difference(director.CameraPose.LocalPosition,director.Position(director.SelectedBody.Value));state.dx=v.X;state.dy=v.Y;state.dz=v.Z;state.distance=v.Length;}
            state.status="ready";Publish();
        }
        private void OnDestroy(){RenderPipelineManager.endCameraRendering-=OnRender;if(root!=null)root.UnregisterCallback<KeyDownEvent>(OnKey,TrickleDown.TrickleDown);if(sessionOwner!=null)sessionOwner.Changed-=OnSessionChanged;}
        private void Publish(){
#if UNITY_WEBGL && !UNITY_EDITOR
            string payload=Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(state)));SolarSystemPublishArtifact("browser-input-state.json",payload);
#endif
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]private static extern void SolarSystemPublishArtifact(string name,string base64Content);
#endif
    }
}


