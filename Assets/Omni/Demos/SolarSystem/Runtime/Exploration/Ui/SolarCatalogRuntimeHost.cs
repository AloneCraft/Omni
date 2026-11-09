using System;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Exploration.Ui{
    /// <summary>SolarSystem HUDの同じPanelRendererへ共通Viewをmountし、Playと編集時それぞれの操作へ接続する。</summary>
    [ExecuteAlways,DisallowMultipleComponent,RequireComponent(typeof(SolarSystemHud),typeof(PanelRenderer))]
    public sealed class SolarCatalogRuntimeHost:MonoBehaviour{
        [SerializeField]private TextAsset m_Table;
        [SerializeField]private SolarSystemDirector m_Director;
        private SolarSystemHud m_Hud;
        private SolarExplorationCatalog m_Catalog;
        private ExplorationSession m_Session;
        private IExplorationNavigator m_Navigator;
        private SolarCatalogView m_View;
        private readonly SolarCatalogViewState m_ViewState=new SolarCatalogViewState();
        private bool m_Playing;
        private int m_LastBody=int.MinValue,m_LastMinor=int.MinValue;
        private IVisualElementScheduledItem m_Poll;
        public IExplorationSession Session=>this.m_Session;
        public VisualElement Root=>this.m_View?.Root;
#if UNITY_EDITOR
        internal SolarGameViewEditNavigator EditNavigator=>this.m_Navigator as SolarGameViewEditNavigator;
        internal Button EditFocusedTargetButton=>this.m_View?.FocusedTargetButton;
#endif

        /// <summary>既存MinorBodies.bytesと同じPanelRendererのHUD/Directorを指定する。SceneBuilderが生成Sceneへ参照を保存する。</summary>
        public void Configure(TextAsset table,SolarSystemDirector director){
            if(table==null||director==null){throw new ArgumentNullException(table==null?nameof(table):nameof(director));}
            this.Release();this.m_Table=table;this.m_Director=director;this.Initialize();
        }
        private void OnEnable(){this.Initialize();}
        private void OnDisable(){this.Release();}
        private void Initialize(){
            if(!this.isActiveAndEnabled||this.m_Session!=null||this.m_Table==null||this.m_Director==null){return;}
            this.m_Hud=this.GetComponent<SolarSystemHud>();
            if(this.m_Hud==null||this.GetComponent<PanelRenderer>()==null){return;}
            this.m_Playing=Application.isPlaying;
            this.m_Catalog=SolarExplorationCatalog.Create(this.m_Table.bytes);
            this.m_Navigator=this.m_Playing?new SolarCatalogNavigator(this.m_Director,this.CaptureDirectorSelection,this.m_Catalog):null;
#if UNITY_EDITOR
            if(!this.m_Playing){this.m_Navigator=new SolarGameViewEditNavigator(this.m_Director);}
#endif
            this.m_Session=new ExplorationSession(this.m_Catalog,this.m_Navigator);
#if UNITY_EDITOR
            if(!this.m_Playing){this.EditNavigator?.BindCatalog(this.m_Catalog);this.EditNavigator?.BindSession(this.m_Session);}
#endif
            this.m_LastBody=int.MinValue;this.m_LastMinor=int.MinValue;
            this.m_Hud.CatalogRootChanged+=this.Attach;
            this.Attach();this.Poll();
        }
        private void Attach(){
            if(this.m_Session==null||this.m_Hud==null){return;}
            this.SetTextInputActive(false);
            this.m_Poll?.Pause();this.m_Poll=null;
            this.m_View?.Dispose();this.m_View=null;
            VisualElement mount=this.m_Hud.CatalogMountRoot;
            if(mount==null){return;}
            this.m_View=new SolarCatalogView(this.m_Session,this.m_ViewState);
            if(this.m_Navigator!=null)this.m_View.CanLandTarget=target=>this.m_Navigator.CanBegin(target,ExplorationAction.Land);
            this.m_View.TextInputFocusChanged+=this.SetTextInputActive;
            this.m_View.Root.style.position=Position.Absolute;this.m_View.Root.style.left=42;this.m_View.Root.style.top=190;
            this.m_View.Root.style.bottom=SolarSystemHud.FooterHeight+12;
            mount.Add(this.m_View.Root);this.m_Hud.SetCatalogPanelActive(true);
            this.FitLayout();
            this.m_Poll=this.m_View.Root.schedule.Execute(this.Poll).Every(100);
        }
        private void Update(){
            if(this.m_Session==null){this.Initialize();return;}
            if(this.m_Playing!=Application.isPlaying){this.Release();this.Initialize();}
        }
        private void Poll(){
            if(this.m_Session==null){return;}
            this.FitLayout();
            if(this.m_Playing&&this.m_Director!=null&&this.m_Director.Started){
                this.SetTextInputActive(this.m_View!=null&&this.m_View.TextInputFocused);
                int body=this.m_Director.SelectedBody.HasValue?(int)this.m_Director.SelectedBody.Value:-1;
                int minor=this.m_Director.MinorBodies?.Selected??-1;
                if(body!=this.m_LastBody||minor!=this.m_LastMinor){
                    this.m_LastBody=body;this.m_LastMinor=minor;
                    ExplorationTargetId id=body>=0?SolarExplorationCatalog.IdOf((SolarBody)body):minor>=0&&minor<this.m_Catalog.MinorTable.Count?this.m_Catalog.MinorId(minor):default;
                    this.m_Session.Select(id);
                }
            }
            bool landingFailed=this.m_Playing&&this.m_Director!=null&&this.m_Session.LastActivationAction==ExplorationAction.Land&&
                SolarCatalogNavigator.TryBody(this.m_Session.Current,out SolarBody target)&&this.m_Director.SelectedBody==target&&
                !string.IsNullOrEmpty(this.m_Director.LandingFailure);
            this.m_View?.SetLandingFailure(landingFailed);
            this.m_Session.RefreshNavigation();
        }
        /// <summary>非UI領域の左ドラッグで、現在選択した小天体の周回を開始する。</summary>
        public bool BeginSelectedMinorOrbit(){
            ExplorationTarget target=this.m_Session?.Current;
            return target!=null&&target.MinorRow>=0&&this.m_Director!=null&&this.m_Director.BeginCatalogMinorOrbit(this.m_Catalog,target);
        }
        private void CaptureDirectorSelection(){if(this.m_Director==null){return;}this.m_LastBody=this.m_Director.SelectedBody.HasValue?(int)this.m_Director.SelectedBody.Value:-1;this.m_LastMinor=this.m_Director.MinorBodies?.Selected??-1;}
        private void FitLayout(){
            if(this.m_View==null||this.m_Hud==null){return;}
            float width=this.m_Hud.CatalogMountRoot?.resolvedStyle.width??float.NaN;
            if(!float.IsFinite(width)||width<=0)width=1920;
            this.m_View.Root.style.maxWidth=Math.Min(380,Math.Max(160,width-84));
            this.m_View.Root.style.top=this.m_Hud.CatalogTopInset;
            this.m_View.Root.style.bottom=this.m_Hud.CatalogBottomInset;
        }
        private void SetTextInputActive(bool active){if(this.m_Director!=null){this.m_Director.SetCatalogTextInputActive(this,this.m_Playing&&active);}}
        private void Release(){
#if UNITY_EDITOR
            (this.m_Navigator as SolarGameViewEditNavigator)?.Dispose();
#endif
            this.m_Poll?.Pause();this.m_Poll=null;
            this.SetTextInputActive(false);
            if(this.m_Hud!=null){this.m_Hud.CatalogRootChanged-=this.Attach;this.m_Hud.SetCatalogPanelActive(false);}
            this.m_View?.Dispose();this.m_View=null;this.m_Session?.Dispose();this.m_Session=null;this.m_Navigator=null;this.m_Catalog=null;
        }
    }
}
