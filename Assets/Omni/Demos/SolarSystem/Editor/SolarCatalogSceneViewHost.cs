using System;
using Omni.Exploration;
using Omni.SolarSystem.Exploration;
using Omni.SolarSystem.Exploration.Ui;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Editor{
    /// <summary>各 Scene View の既存 Overlay に専用 session と移動器を接続する。</summary>
    [Overlay(typeof(SceneView),"Omni.SolarCatalog","Solar System",false)]
    public sealed class SolarCatalogSceneViewHost:Overlay{
        private ExplorationSession m_Session;
        private SolarCatalogView m_View;
        private SolarSceneViewNavigator m_Navigator;
        private SolarSceneViewMinorPosition m_MinorPosition;
        private SolarSelectedMinorRenderer m_MinorRenderer;
        private SolarSaturnRingRenderer m_RingRenderer;
        internal string RingNearStatus=>m_RingRenderer?.LastStatus??"Detached";
        internal string RingNearFailure=>m_RingRenderer?.LastFailure??"Detached";
        internal int RingNearCount=>m_RingRenderer?.LastSubmittedCount??0;
        internal int RingNearSnapshotFrame=>m_RingRenderer?.LastSnapshotFrame??-1;
        private SceneView m_RenderView;private Camera m_RenderCamera;private EntityId m_RenderViewId,m_RenderCameraId;
        private Scene m_RenderScene;private ExplorationTargetId m_RenderSelection;
        /// <summary>編集UI描画probeが自然callbackと同camera/frameを照合するための読み取り専用診断。</summary>
        internal Camera SelectedNearCamera=>this.m_RenderCamera;
        internal int SelectedNearSnapshotFrame=>this.m_MinorRenderer?.LastSnapshotFrame??-1;
        internal string SelectedNearStatus=>this.m_MinorRenderer?.LastStatus??"Detached";
        private string m_RenderInputFailure="";
        internal string SelectedNearFailure=>this.m_RenderInputFailure.Length>0?this.m_RenderInputFailure:this.m_MinorRenderer?.LastFailure??"Detached";
        private IVisualElementScheduledItem m_Poll;
        private VisualElement m_Root;
        private Scene m_LastScene;
        private SceneView m_LastView;
        private Camera m_LastCamera;
        private bool m_LastPlaying,m_Observed,m_Attached;
        private uint m_Revision,m_LastRevision;
        private readonly SolarCatalogViewState m_State=new SolarCatalogViewState();
        internal IExplorationSession Session=>this.m_Session;
        internal VisualElement PanelRoot=>this.m_Root;
        public override VisualElement CreatePanelContent(){
            this.StopWatching();
            var root=new VisualElement();this.m_Root=root;
            root.RegisterCallback<AttachToPanelEvent>(_=>{if(this.m_Root==root)this.StartWatching();});
            root.RegisterCallback<DetachFromPanelEvent>(_=>{if(this.m_Root==root)this.StopWatching();});
            return root;
        }
        private void StartWatching(){
            if(this.m_Attached)return;
            this.m_Attached=true;this.m_Observed=false;
            SceneView.duringSceneGui+=this.OnSceneGui;
            EditorSceneManager.sceneOpened+=this.OnSceneOpened;
            EditorSceneManager.sceneClosed+=this.OnSceneClosed;
            EditorSceneManager.activeSceneChangedInEditMode+=this.OnActiveSceneChanged;
            EditorApplication.playModeStateChanged+=this.OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload+=this.StopWatching;
            this.m_Poll=this.m_Root.schedule.Execute(this.Poll).Every(33);
            this.Poll();
        }
        private void Poll(){
            if(!this.m_Attached||this.m_Root==null)return;
            var view=containerWindow as SceneView;
            var camera=view!=null?view.camera:null;
            var scene=SceneManager.GetActiveScene();
            bool playing=EditorApplication.isPlayingOrWillChangePlaymode;
            if(!this.m_Observed||view!=this.m_LastView||camera!=this.m_LastCamera||scene!=this.m_LastScene||playing!=this.m_LastPlaying||this.m_Revision!=this.m_LastRevision){
                this.m_Observed=true;this.m_LastView=view;this.m_LastCamera=camera;
                this.m_LastScene=scene;this.m_LastPlaying=playing;this.m_LastRevision=this.m_Revision;
                this.Rebuild(view,camera,scene,playing);
            }
            this.m_Navigator?.Tick();this.m_Session?.RefreshNavigation();
        }
        private void Rebuild(SceneView view,Camera camera,Scene scene,bool playing){
            this.ReleaseSession();this.m_Root.Clear();
            if(view==null||camera==null||playing||!scene.IsValid()||!scene.isLoaded||scene.path!="Assets/Omni/Demos/SolarSystem/SolarSystem.unity"){
                this.m_Root.Add(new Label("SolarSystem の編集 Scene で利用できます。"));return;
            }
            TextAsset table=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Omni/Demos/SolarSystem/Data/MinorBodies.bytes");
            if(table==null){this.m_Root.Add(new Label("対象の一覧を読み込めませんでした。"));return;}
            try{
                var catalog=SolarExplorationCatalog.Create(table.bytes);
                this.m_Navigator=new SolarSceneViewNavigator(view,scene,catalog);
                this.m_Session=new ExplorationSession(catalog,this.m_Navigator);
                this.m_View=new SolarCatalogView(this.m_Session,this.m_State);
                this.m_View.CanLandTarget=target=>this.m_Navigator.CanBegin(target,ExplorationAction.Land);
                var columns=new VisualElement();columns.style.flexDirection=FlexDirection.Row;columns.style.flexWrap=Wrap.NoWrap;
                this.m_View.Root.style.height=600;columns.Add(this.m_View.Root);
                this.m_Root.Add(columns);
                this.m_MinorPosition=new SolarSceneViewMinorPosition(catalog,scene);
                this.m_RenderView=view;this.m_RenderCamera=camera;this.m_RenderScene=scene;
                this.m_RenderViewId=view.GetEntityId();this.m_RenderCameraId=camera.GetEntityId();
                // Core の camera packet 購読を先に成立させてから描画 callback を登録する。
                this.m_MinorRenderer=SolarSelectedMinorRenderer.ForSceneView(camera,this.WantsMinorPacket);
                this.m_RingRenderer=SolarSaturnRingRenderer.ForSceneView(camera,this.WantsRingPacket);
                this.m_Session.Changed+=this.OnSelectionChanged;
                RenderPipelineManager.beginCameraRendering+=this.OnBeginCameraRendering;
            }catch(Exception e){this.ReleaseSession();this.m_Root.Clear();this.m_Root.Add(new Label("探索 View unavailable: "+e.Message));}
        }
        private bool RenderOwnerValid()=>this.m_Attached&&!EditorApplication.isPlayingOrWillChangePlaymode&&
            this.m_RenderView!=null&&this.m_RenderCamera!=null&&containerWindow==this.m_RenderView&&
            this.m_RenderView.GetEntityId()==this.m_RenderViewId&&this.m_RenderCamera.GetEntityId()==this.m_RenderCameraId&&
            this.m_RenderView.camera==this.m_RenderCamera&&this.m_RenderScene.IsValid()&&this.m_RenderScene.isLoaded&&
            SceneManager.GetActiveScene()==this.m_RenderScene;
        private bool WantsMinorPacket(){
            var target=this.m_Session?.Current;
            return this.RenderOwnerValid()&&target!=null&&target.LegacyBody<0&&target.MinorRow>=0&&target.SurfaceEvidence==SurfaceEvidence.Procedural;
        }
        private bool WantsRingPacket()=>RenderOwnerValid()&&m_Navigator!=null;
        private void DrawSceneRing(Camera camera){
            if(!WantsRingPacket()){m_RingRenderer?.ClearRequest("Inactive");return;}
            if(!m_Navigator.RingInputs.TryCapture(out var input)){m_RingRenderer.ClearRequest(m_Navigator.RingInputs.LastFailure);return;}
            m_RingRenderer.TrySubmitSceneView(camera,input.Layer,input.Position(Omni.SolarSystem.Ephemeris.SolarBody.Saturn),
                input.BodyToWorld(Omni.SolarSystem.Ephemeris.SolarBody.Saturn),input.TtSeconds,input.Lighting,1);
        }
        private void OnSelectionChanged(){
            var id=this.m_Session?.Current?.Id??default;
            if(id!=this.m_RenderSelection){this.m_RenderSelection=id;this.m_MinorRenderer?.ClearTarget();}
            this.m_RenderView?.Repaint();
        }
        private void OnBeginCameraRendering(ScriptableRenderContext _,Camera camera){
            if(!this.RenderOwnerValid()||camera!=this.m_RenderCamera||camera.GetEntityId()!=this.m_RenderCameraId)return;
            this.DrawSceneRing(camera);
            var target=this.m_Session?.Current;
            if(target==null||target.LegacyBody>=0||target.MinorRow<0||target.SurfaceEvidence!=SurfaceEvidence.Procedural){this.m_MinorRenderer?.ClearTarget();return;}
            if(this.m_MinorPosition==null||!this.m_MinorPosition.TryRenderFrame(target,out var center,out double tt,out double albedo,out int layer,out var frame)){
                this.m_RenderInputFailure="SceneInputsUnavailable";this.m_MinorRenderer?.ClearTarget();return;
            }
            this.m_RenderInputFailure="";
            this.m_MinorRenderer?.TrySubmitSceneView(target,center,camera,tt,albedo,frame,layer);
        }
        private void OnSceneOpened(Scene _,OpenSceneMode __){this.ReleaseSession();this.m_Revision++;}
        private void OnSceneClosed(Scene _){this.ReleaseSession();this.m_Revision++;}
        private void OnActiveSceneChanged(Scene _,Scene __){this.ReleaseSession();this.m_Revision++;}
        private void OnPlayModeChanged(PlayModeStateChange _){this.ReleaseSession();this.m_Revision++;}
        private void OnSceneGui(SceneView view){this.m_Navigator?.OnSceneGui(view);}
        private void ReleaseSession(){
            RenderPipelineManager.beginCameraRendering-=this.OnBeginCameraRendering;
            if(this.m_Session!=null)this.m_Session.Changed-=this.OnSelectionChanged;
            this.m_RingRenderer?.Dispose();this.m_RingRenderer=null;
            this.m_MinorRenderer?.Dispose();this.m_MinorRenderer=null;this.m_MinorPosition=null;
            this.m_RenderView=null;this.m_RenderCamera=null;this.m_RenderScene=default;
            this.m_RenderViewId=EntityId.None;this.m_RenderCameraId=EntityId.None;this.m_RenderSelection=default;this.m_RenderInputFailure="";
            this.m_View?.Dispose();this.m_View=null;
            this.m_Session?.Dispose();this.m_Session=null;
            this.m_Navigator?.Dispose();this.m_Navigator=null;
        }
        private void StopWatching(){
            if(this.m_Attached){
                this.m_Attached=false;
                SceneView.duringSceneGui-=this.OnSceneGui;
                EditorSceneManager.sceneOpened-=this.OnSceneOpened;
                EditorSceneManager.sceneClosed-=this.OnSceneClosed;
                EditorSceneManager.activeSceneChangedInEditMode-=this.OnActiveSceneChanged;
                EditorApplication.playModeStateChanged-=this.OnPlayModeChanged;
                AssemblyReloadEvents.beforeAssemblyReload-=this.StopWatching;
            }
            this.m_Poll?.Pause();this.m_Poll=null;this.ReleaseSession();this.m_Observed=false;
        }
        public override void OnWillBeDestroyed(){this.StopWatching();this.m_Root=null;base.OnWillBeDestroyed();}
    }
}
