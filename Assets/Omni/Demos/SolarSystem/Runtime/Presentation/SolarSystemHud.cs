using System;
using System.Collections.Generic;
using System.Globalization;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem.unity の HUD（"SolarSystem HUD" の PanelRenderer）。UTC 日時・時間倍率・追従中の天体と高度・FPS、右の情報パネル（選択した天体）、
    /// 左の天体ツリー、下中央の時間操作、右上の設定・探索・ヘルプメニュー、
    /// 天体名ラベル、軌道線、F3 の技術情報オーバーレイを表示します。
    /// 文字はすべて <see cref="SolarSystemStrings"/>（日英）を通し、フォントは言語に合わせて <see cref="SolarSystemFonts"/> が選びます。
    /// 実寸では遠くの天体は画素より小さいので、ラベルと点のマーカーで位置を示します（画面上の半径が大きい天体はマーカーを出しません）。
    /// 衛星のラベル・マーカーは親から 28 画素以上離れたとき、または惑星系を追従しているときだけ、衛星の軌道線は見かけの半径が 12 画素以上のときだけ出します。
    /// </summary>
    // 編集中（Play していない時）も静的な UI を組みます。値（時刻・追従・FPS）と操作は Play 中だけ動きます（CosmicScaleHud と同じ形）。
    [ExecuteAlways,RequireComponent(typeof(PanelRenderer))]
    public sealed class SolarSystemHud:MonoBehaviour{
        [SerializeField]private SolarSystemDirector m_Director;
        private VisualElement m_Root,m_LabelLayer,m_OrbitLayer,m_Bottom,m_PresetRow,m_Panel,m_PanelRows,m_Tech,m_Ui,m_Scene;
        /// <summary>左の天体ツリー（外枠と、その中の一覧）。一覧は惑星の開閉と追従中の惑星系で作り直します。</summary>
        private VisualElement m_Tree,m_TopBlock;
        private ScrollView m_TreeList;
        /// <summary>開いている惑星（衛星の行を出す）。言語の切り替えで HUD を作り直しても保ちます。</summary>
        private readonly HashSet<SolarBody> m_TreeOpen=new HashSet<SolarBody>();
        /// <summary>直前にツリーで自動的に開いた惑星系（選択・追従が惑星系を変えたときだけ開き直す）。</summary>
        private SolarBody? m_TreeAnchor;
        /// <summary>点で描く小天体のボタン（名前と、ボタン）。選択の強調に使います。</summary>
        private readonly List<(string name,Button button)> m_MinorButtons=new List<(string,Button)>();
        private Label m_SceneTitle,m_SceneText;
        private readonly List<Button> m_PresetButtons=new List<Button>();
        /// <summary>メニュー内の名場面一覧の開閉状態。言語の切り替えでも保ちます。</summary>
        private bool m_PresetsOpen;
        private readonly Dictionary<string,Button> m_NamedButtons=new Dictionary<string,Button>();
        // 計測: 2 天体の表面を結ぶ線（画面の画素）と、距離の表示。
        private VisualElement m_MeasureLayer,m_MeasurePanel;
        private Label m_MeasureTitle,m_MeasureText;
        private Vector2 m_MeasureStart,m_MeasureEnd;
        private bool m_MeasureLine;
        private static readonly Color MeasureColor=new Color(1f,0.85f,0.4f,0.95f);
        private readonly List<Vector2>[] m_OrbitLines=new List<Vector2>[SolarBodies.Count];
        private static readonly Color OrbitColor=new Color(0.4f,0.88f,0.86f,0.38f);
        private static readonly Color MoonOrbitColor=new Color(0.75f,0.8f,0.85f,0.3f);
        private Label m_Time,m_Scale,m_Status,m_Fps,m_Warning,m_PanelTitle,m_PanelKind,m_TechText;
        private Button m_PauseButton,m_MenuButton,m_ExplorationTourButton;
        private VisualElement m_MenuShield,m_MenuButtons;
        private ScrollView m_MenuPanel;
        private readonly VisualElement[] m_MenuPanels=new VisualElement[3];
        private int m_MenuSection=-1;
        private bool m_MenuOpen;
        private int m_MenuDismissFrame=-1;
        private Toggle m_LabelsToggle,m_OrbitsToggle,m_MusicToggle;
        private bool m_TourRecordingHidden,m_TourInputReleaseGate;
        private Omni.OmniHudTooltip m_Tooltip;
        private DropdownField m_LanguageDropdown,m_TextureDropdown;
        private static readonly string[] TextureLevelIds={"texture.level0","texture.level1","texture.level2","texture.level3"};
        private readonly VisualElement[] m_Markers=new VisualElement[SolarBodies.Count];
        private readonly Label[] m_Names=new Label[SolarBodies.Count];
        private readonly Button[] m_BodyButtons=new Button[SolarBodies.Count];
        private readonly SolarSystemLabelPlacement[] m_Placements=new SolarSystemLabelPlacement[SolarBodies.Count];
        private double m_NextUpdate,m_NextPanelUpdate;
        private float m_SmoothedFrameSeconds;
        private bool m_Built,m_LanguageResolved,m_EditLanguageResolved;
#if UNITY_EDITOR
        private bool m_EditTechVisible;
        private bool m_EditLabelsVisible=true,m_EditOrbitsVisible=true;
        private bool m_EditTextureChanged,m_EditLanguageChanged;
        private int m_EditOriginalTexture,m_EditLastTexture;
        private SolarLanguage m_EditOriginalLanguage;
#endif
        private static readonly Color Accent=new Color(0.4f,0.88f,0.86f);
        private static readonly Color MinorLabelColor=new Color(0.55f,0.68f,0.78f,0.9f);
        private static readonly Color ButtonColor=new Color(0.08f,0.16f,0.2f);
        private static readonly Color SelectedColor=new Color(0.14f,0.42f,0.46f);
        /// <summary>画面上の半径がこの画素数を超えた天体はマーカーを出さず、ラベルだけを円板の上へ置きます。</summary>
        public const float MarkerHideRadiusPixels=20;
        /// <summary>名前を出す小天体（準惑星と名高い小惑星・TNO）。ラベルの文言は文言表の ID、行は小天体の表の名前で引きます（無い名前は飛ばす）。</summary>
        private static readonly (string name,string id)[] MinorLabelEntries={
            ("Eris","minor.Eris"),("Haumea","minor.Haumea"),("Makemake","minor.Makemake"),("Gonggong","minor.Gonggong"),("Quaoar","minor.Quaoar"),
            ("Orcus","minor.Orcus"),("Sedna","minor.Sedna"),("Arrokoth","minor.Arrokoth"),("Vesta","minor.Vesta"),("Pallas","minor.Pallas"),
            ("Hygiea","minor.Hygiea"),("Juno","minor.Juno"),("Eros","minor.Eros"),("Hektor","minor.Hektor"),
        };
        private readonly VisualElement[] m_MinorMarkers=new VisualElement[MinorLabelEntries.Length];
        private readonly Label[] m_MinorNames=new Label[MinorLabelEntries.Length];
        private readonly int[] m_MinorRows=new int[MinorLabelEntries.Length];
        private bool m_MinorRowsResolved;
        /// <summary>画面上で親の天体から離れる距離（画素）。衛星のラベルを出す最小の距離です。</summary>
        public const float SatelliteLabelMinimumSeparationPixels=28;
        /// <summary>衛星の軌道線を描く、軌道の見かけの半径（画素）の下限。これより小さいと親の円板の中に潰れます。</summary>
        public const float SatelliteOrbitMinimumRadiusPixels=12;
        /// <summary>左の天体ツリーの左端と幅（画素）。F3 の技術情報はこの右に置きます。</summary>
        private const float TreeLeft=42,TreeWidth=380;
        /// <summary>EarthToMoonHudLayoutと同じ固定ピクセル寸法。ウィンドウ幅不足で文字や操作領域を縮めない。</summary>
        public const int MinimumFontSize=18;
        public const float ButtonHeight=38,FooterHeight=112,PresetsHeight=56;
        /// <summary>天体ツリーの開閉の印のボタンの幅、印と名前の間の空き、それを合わせた名前の左の位置（画素）。</summary>
        private const float ToggleWidth=24,SlotWidth=30,NameIndent=SlotWidth,SatelliteNameIndent=48;
        /// <summary>天体ツリーのボタンの幅（惑星・衛星・点）。惑星の行は衛星の数の表示も並ぶので、少し狭くします。</summary>
        private const float TreeBodyWidth=130,SatelliteBodyWidth=124;
        /// <summary>天体ツリーの開閉の印（惑星の行の左）。</summary>
        private const string ExpandMark="+",CollapseMark="-";

        public void Configure(SolarSystemDirector director){this.m_Director=director;this.m_Built=false;this.Build();}
        private bool m_CatalogPanelActive;
        public event Action CatalogRootChanged;
        public VisualElement CatalogMountRoot=>this.m_Ui;
        /// <summary>名場面と計測欄を含む、現在の上部UIの下端。</summary>
        public float CatalogTopInset{get{float value=this.m_TopBlock?.layout.yMax??float.NaN;return float.IsFinite(value)&&value>0?value+12:190;}}
        /// <summary>下中央の時間操作バーを避けるための余白を含む高さ。</summary>
        public float CatalogBottomInset{get{float value=this.m_Bottom?.layout.height??float.NaN;return float.IsFinite(value)&&value>0?value+24:FooterHeight+24;}}
        /// <summary>共通catalog hostのmount中だけ、旧ツリー/情報パネルを隠す。SceneやCameraは変更しない。</summary>
        public void SetCatalogPanelActive(bool active){
            this.m_CatalogPanelActive=active;
            if(this.m_Tree!=null){this.m_Tree.style.display=active?DisplayStyle.None:DisplayStyle.Flex;}
            if(this.m_Panel!=null){
                if(active){this.m_Panel.style.display=DisplayStyle.None;}
                else if(this.m_Director!=null&&this.m_Director.Started){this.UpdatePanel(UnityEngine.Time.realtimeSinceStartupAsDouble);}
            }
        }
        /// <summary>HUD のルート要素（受入・テストが要素を調べるため）。</summary>
        public VisualElement Root=>this.m_Root;

        /// <summary>SolarSystem HUD の操作部品（内部の入力要素を含む）にキーボードフォーカスがある間、視点・時間のショートカットを抑止します。</summary>
        public bool KeyboardInputActive{
            get{
                if(this.m_Renderer==null||!this.m_Renderer.enabled||this.m_Root?.panel==null){return false;}
                VisualElement focused=this.m_Root?.panel?.focusController?.focusedElement as VisualElement;
                if(focused==null||!this.m_Root.Contains(focused)){return false;}
                // Dropdown を開く field とその内部要素も対象にし、別 HUD のフォーカスは所有しません。
                for(VisualElement element=focused;element!=null&&element!=this.m_Root;element=element.parent){
                    if(element is Button||element is TextField||element is DropdownField||element is Toggle||element is BaseVerticalCollectionView){return true;}
                }
                return false;
            }
        }


        private PanelRenderer m_Renderer;
        private VisualElement m_ObservedRoot;
        private int m_UIVersion=-1;
        private void OnEnable(){
            this.m_Renderer=this.GetComponent<PanelRenderer>();
            this.m_Built=false;
            this.m_Renderer.RegisterUIReloadCallback(this.OnUIReload);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged+=this.OnEditPlayModeChanged;
#endif
        }
        private void OnDisable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnEditPlayModeChanged;
            this.RestoreEditSettings();
#endif
            if(this.m_Renderer!=null){this.m_Renderer.UnregisterUIReloadCallback(this.OnUIReload);}
            this.UnobserveRoot();
            this.ReleaseRoot();
        }
#if UNITY_EDITOR
        private void OnEditPlayModeChanged(UnityEditor.PlayModeStateChange state){
            if(state==UnityEditor.PlayModeStateChange.ExitingEditMode){this.RestoreEditSettings();this.m_EditLabelsVisible=true;this.m_EditOrbitsVisible=true;this.m_EditTechVisible=false;}
        }
        private void RestoreEditSettings(){
            if(this.m_EditTextureChanged&&QualitySettings.globalTextureMipmapLimit==this.m_EditLastTexture)QualitySettings.globalTextureMipmapLimit=this.m_EditOriginalTexture;
            if(this.m_EditLanguageChanged)SolarSystemStrings.Language=this.m_EditOriginalLanguage;
            this.m_EditTextureChanged=false;this.m_EditLanguageChanged=false;
        }
#endif
        /// <summary>SolarSystem HUD の現在のルートだけへ構築する。初期接続と Live Reload は同じ経路を通す。</summary>
        private void OnUIReload(PanelRenderer renderer,VisualElement root,int version){
            if(this.m_Root==root&&this.m_UIVersion==version&&this.m_Built){return;}
            this.ReleaseRoot(false);
            this.UnobserveRoot();
            this.m_Root=root;this.m_UIVersion=version;
            this.m_ObservedRoot=root;
            this.m_ObservedRoot.RegisterCallback<AttachToPanelEvent>(this.OnRootAttached);
            this.m_Root.RegisterCallback<DetachFromPanelEvent>(this.OnRootDetached);
            this.m_Built=false;this.Build();
        }
        private void UnobserveRoot(){
            if(this.m_ObservedRoot==null){return;}
            this.m_ObservedRoot.UnregisterCallback<AttachToPanelEvent>(this.OnRootAttached);
            this.m_ObservedRoot.UnregisterCallback<DetachFromPanelEvent>(this.OnRootDetached);
            this.m_ObservedRoot=null;
        }
        /// <summary>内容を保持した再接続では UI リロード通知が来ないため、ルート自身の接続通知で復元する。</summary>
        private void OnRootAttached(AttachToPanelEvent evt){
            if(evt.target!=this.m_ObservedRoot||!this.isActiveAndEnabled){return;}
            this.m_Root=this.m_ObservedRoot;this.m_Built=false;this.Build();
        }
        private void OnRootDetached(DetachFromPanelEvent evt){
            if(evt.target==this.m_ObservedRoot){this.ReleaseRoot(false);}
        }
        private void ReleaseRoot(bool clear=true){
            if(this.m_Root!=null&&this.m_Root.panel!=null){
                this.m_Tooltip?.Detach();
                this.m_Bottom?.UnregisterCallback<GeometryChangedEvent>(this.OnBottomGeometryChanged);
                this.m_TopBlock?.UnregisterCallback<GeometryChangedEvent>(this.OnTopGeometryChanged);
                this.m_Root.UnregisterCallback<KeyDownEvent>(this.OnMenuKeyDown,TrickleDown.TrickleDown);
                this.m_Root.UnregisterCallback<NavigationCancelEvent>(this.OnMenuCancel,TrickleDown.TrickleDown);
                if(clear){this.m_Root.Clear();}
            }
            this.m_Tooltip=null;this.m_Root=null;this.m_Ui=null;this.m_Built=false;this.CatalogRootChanged?.Invoke();
        }

        /// <summary>言語を切り替えて HUD を作り直します（フォントも切り替わります）。</summary>
        public void SetLanguage(SolarLanguage language){
            this.m_EditLanguageResolved=true;
            if(language==SolarLanguage.Japanese&&!SolarSystemFonts.JapaneseAvailable){language=SolarLanguage.English;}
            SolarSystemStrings.Language=language;
            this.m_Built=false;this.Build();
        }

        private void Build(){
            if(!this.isActiveAndEnabled||this.m_Root==null||this.m_Director==null){return;}
            bool menuOpen=this.m_MenuOpen;int menuSection=this.m_MenuSection;
            this.m_Tooltip?.Detach();this.m_Tooltip=null;
            // 編集中は Update が動かないので、言語はここで決めます（再生中の起動時の決め方と同じ規則。引数は再生中だけ読みます）。
            if(!Application.isPlaying&&!this.m_EditLanguageResolved){this.m_EditLanguageResolved=true;SolarSystemStrings.Language=SolarSystemStrings.Resolve(null,Omni.Localization.OmniL10n.IsJapaneseEnvironment(),SolarSystemFonts.JapaneseAvailable);}
            this.m_Root.Clear();this.m_Root.pickingMode=PickingMode.Ignore;
            this.m_Root.UnregisterCallback<KeyDownEvent>(this.OnMenuKeyDown,TrickleDown.TrickleDown);
            this.m_Root.RegisterCallback<KeyDownEvent>(this.OnMenuKeyDown,TrickleDown.TrickleDown);
            this.m_Root.UnregisterCallback<NavigationCancelEvent>(this.OnMenuCancel,TrickleDown.TrickleDown);
            this.m_Root.RegisterCallback<NavigationCancelEvent>(this.OnMenuCancel,TrickleDown.TrickleDown);
            var uiTheme=Resources.Load<StyleSheet>("SolarSystem/SolarSystemUi");
            if(uiTheme!=null&&!this.m_Root.styleSheets.Contains(uiTheme)){this.m_Root.styleSheets.Add(uiTheme);}
            this.m_Root.AddToClassList("solar-system-ui");
            this.m_Tooltip=Omni.OmniHudTooltip.Attach(this.m_Root,fontSize:MinimumFontSize);
            this.m_Root.style.unityFontDefinition=SolarSystemFonts.DefinitionFor(SolarSystemStrings.Language);
            this.m_Root.style.color=new Color(0.9f,0.94f,0.97f);
            this.m_OrbitLayer=Layer();this.m_Root.Add(this.m_OrbitLayer);
            for(int i=0;i<this.m_OrbitLines.Length;i++){this.m_OrbitLines[i]=new List<Vector2>();}
            this.m_OrbitLayer.generateVisualContent+=this.DrawOrbits;
            this.m_MeasureLayer=Layer();this.m_Root.Add(this.m_MeasureLayer);
            this.m_MeasureLayer.generateVisualContent+=this.DrawMeasure;
            this.m_LabelLayer=Layer();this.m_LabelLayer.name="solar-body-labels";this.m_LabelLayer.style.display=DisplayStyle.None;this.m_Root.Add(this.m_LabelLayer);
            foreach(SolarBody body in SolarBodies.All){
                var marker=new VisualElement{pickingMode=PickingMode.Ignore};
                marker.style.position=Position.Absolute;marker.style.width=10;marker.style.height=10;
                SetBorder(marker,1.5f,Accent);SetRadius(marker,5);
                var name=Text(SolarSystemStrings.BodyName(body),13);name.style.position=Position.Absolute;name.style.color=Accent;
                marker.style.display=DisplayStyle.None;name.style.display=DisplayStyle.None;
                this.m_LabelLayer.Add(marker);this.m_LabelLayer.Add(name);
                this.m_Markers[(int)body]=marker;this.m_Names[(int)body]=name;
            }
            for(int i=0;i<MinorLabelEntries.Length;i++){
                var marker=new VisualElement{pickingMode=PickingMode.Ignore};
                marker.style.position=Position.Absolute;marker.style.width=6;marker.style.height=6;
                SetBorder(marker,1f,MinorLabelColor);SetRadius(marker,3);
                var label=Text(SolarSystemStrings.Get(MinorLabelEntries[i].id),12);label.style.position=Position.Absolute;label.style.color=MinorLabelColor;
                this.m_LabelLayer.Add(marker);this.m_LabelLayer.Add(label);
                this.m_MinorMarkers[i]=marker;this.m_MinorNames[i]=label;
                marker.style.display=DisplayStyle.None;label.style.display=DisplayStyle.None;
            }
            // 撮影用に H で隠す UI（ラベルと軌道線は別に切り替える）。
            this.m_Ui=new VisualElement{pickingMode=PickingMode.Ignore};
            this.m_Ui.style.position=Position.Absolute;this.m_Ui.style.left=0;this.m_Ui.style.top=0;this.m_Ui.style.right=0;this.m_Ui.style.bottom=0;
            this.m_Root.Add(this.m_Ui);
            this.BuildTop();this.BuildPanel();this.BuildTech();this.BuildBottom();this.BuildTree();this.BuildMenu();
            this.SyncControls();
            this.m_Built=true;
            this.m_TreeAnchor=null;
            this.RefreshBodyButtons();
            if(!Application.isPlaying){this.ShowEditStatus();}
            this.SetCatalogPanelActive(this.m_CatalogPanelActive);this.CatalogRootChanged?.Invoke();
            if(menuOpen&&menuSection>=0){this.ShowMenuSection(menuSection);}
        }

        private static VisualElement Layer(){
            var layer=new VisualElement{pickingMode=PickingMode.Ignore};
            layer.style.position=Position.Absolute;layer.style.left=0;layer.style.top=0;layer.style.right=0;layer.style.bottom=0;
            return layer;
        }

        private void BuildTop(){
            VisualElement top=new VisualElement{pickingMode=PickingMode.Ignore};
            top.style.position=Position.Absolute;top.style.left=42;top.style.right=498;top.style.top=30;this.m_Ui.Add(top);
            this.m_TopBlock=top;
            // 上のブロックの高さが変わったら天体ツリーを合わせる（Update が止まる編集中も）。
            top.RegisterCallback<GeometryChangedEvent>(this.OnTopGeometryChanged);
            Label brand=Text(SolarSystemStrings.Get("app.brand"),16);brand.name="solar-brand";brand.style.color=Accent;top.Add(brand);
            // 名場面の見出しと説明（流している間だけ出す）。
            this.m_Scene=new VisualElement{pickingMode=PickingMode.Ignore};this.m_Scene.style.marginTop=14;this.m_Scene.style.maxWidth=520;this.m_Scene.style.display=DisplayStyle.None;
            this.m_SceneTitle=Text("",20);this.m_SceneTitle.style.color=Accent;this.m_Scene.Add(this.m_SceneTitle);
            this.m_SceneText=Text("",14);this.m_SceneText.style.whiteSpace=WhiteSpace.Normal;this.m_Scene.Add(this.m_SceneText);
            top.Add(this.m_Scene);
            // 計測の結果（計測中だけ出す）。
            this.m_MeasurePanel=new VisualElement{pickingMode=PickingMode.Ignore};this.m_MeasurePanel.style.marginTop=14;this.m_MeasurePanel.style.display=DisplayStyle.None;
            this.m_MeasureTitle=Text("",20);this.m_MeasureTitle.style.color=MeasureColor;this.m_MeasurePanel.Add(this.m_MeasureTitle);
            this.m_MeasureText=Text("",14);this.m_MeasureText.style.whiteSpace=WhiteSpace.Normal;this.m_MeasurePanel.Add(this.m_MeasureText);
            top.Add(this.m_MeasurePanel);
            VisualElement right=new VisualElement{pickingMode=PickingMode.Ignore};
            right.style.position=Position.Absolute;right.style.right=42;right.style.top=90;right.style.width=440;right.style.alignItems=Align.FlexEnd;this.m_Ui.Add(right);
            this.m_Time=Text("",18);
            this.m_Scale=Text("",18);this.m_Scale.style.color=Accent;
            this.m_Status=Text("",13);this.m_Status.style.unityTextAlign=TextAnchor.UpperRight;this.m_Status.style.whiteSpace=WhiteSpace.Normal;
            this.m_Fps=Text("",12);this.m_Fps.style.marginTop=6;
            this.m_Warning=Text("",14);this.m_Warning.style.color=new Color(1f,0.45f,0.35f);this.m_Warning.style.marginTop=6;
            // 範囲外の警告のほか、URP Forward で一括描画を止めている説明も出す（長いので折り返す）。
            this.m_Warning.style.whiteSpace=WhiteSpace.Normal;this.m_Warning.style.maxWidth=420;this.m_Warning.style.unityTextAlign=TextAnchor.UpperRight;right.Add(this.m_Warning);
        }

        /// <summary>右の情報パネル（選択した天体）。ポインタを覆うので、パネルの上ではクリックと視点操作を止めます。</summary>
        private void BuildPanel(){
            this.m_Panel=new VisualElement();
            this.m_Panel.style.position=Position.Absolute;this.m_Panel.style.right=42;this.m_Panel.style.top=190;this.m_Panel.style.width=440;
            this.m_Panel.style.bottom=FooterHeight+12;this.m_Panel.style.overflow=Overflow.Hidden;this.m_Panel.style.flexShrink=0;
            this.m_Panel.style.paddingLeft=14;this.m_Panel.style.paddingRight=14;this.m_Panel.style.paddingTop=10;this.m_Panel.style.paddingBottom=12;
            this.m_Panel.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.88f);SetRadius(this.m_Panel,6);
            this.m_Panel.style.display=DisplayStyle.None;
            this.m_PanelTitle=Text("",24);this.m_Panel.Add(this.m_PanelTitle);
            this.m_PanelKind=Text("",13);this.m_PanelKind.style.color=Accent;this.m_Panel.Add(this.m_PanelKind);
            var details=new ScrollView(ScrollViewMode.Vertical);details.style.flexGrow=1;details.style.flexShrink=1;details.style.flexBasis=0;details.style.minHeight=0;
            this.m_Panel.Add(details);
            this.m_PanelRows=new VisualElement{pickingMode=PickingMode.Ignore};this.m_PanelRows.style.marginTop=8;details.Add(this.m_PanelRows);
            VisualElement primary=Row();primary.style.flexWrap=Wrap.NoWrap;primary.style.flexShrink=0;primary.style.marginTop=10;this.m_Panel.Add(primary);
            this.m_NamedButtons["explorePlanet"]=this.AddButton(primary,"探索",()=>{var s=this.m_Director.SelectedBody;if(s.HasValue&&s.Value>=SolarBody.Mercury&&s.Value<=SolarBody.Neptune&&s.Value!=SolarBody.Moon){this.m_Director.ExplorePlanet(s.Value);}},84);
            this.AddButton(primary,SolarSystemStrings.Get("panel.close"),()=>this.m_Director.Select(null),72);
            var actions=new ScrollView(ScrollViewMode.Horizontal){verticalScrollerVisibility=ScrollerVisibility.Hidden};
            actions.style.height=64;actions.style.minHeight=64;actions.style.maxHeight=64;actions.style.flexShrink=0;this.m_Panel.Add(actions);
            VisualElement buttons=Row();buttons.style.flexWrap=Wrap.NoWrap;buttons.style.flexShrink=0;actions.Add(buttons);
            this.AddButton(buttons,SolarSystemStrings.Get("panel.orbitView"),()=>{
                SolarBody? s=this.m_Director.SelectedBody;if(!s.HasValue){return;}
                this.m_Director.ShowOverview(SolarBodies.IsSatellite(s.Value)?SolarBodies.Parent(s.Value):s.Value);
            },112);
            this.AddButton(buttons,SolarSystemStrings.Get("panel.systemView"),()=>{if(this.m_Director.SelectedBody.HasValue){this.m_Director.ShowSystemOverview(this.m_Director.SelectedBody.Value);}},124);
            this.m_Ui.Add(this.m_Panel);
        }

        /// <summary>F3 の技術情報オーバーレイ。Omni の価値（巨大な座標を精度を落とさず描く）をそのまま見せます。</summary>
        private void BuildTech(){
            this.m_Tech=new VisualElement{pickingMode=PickingMode.Ignore};
            this.m_Tech.style.position=Position.Absolute;this.m_Tech.style.left=TreeLeft+TreeWidth+16;this.m_Tech.style.top=190;
            this.m_Tech.style.paddingLeft=12;this.m_Tech.style.paddingRight=12;this.m_Tech.style.paddingTop=8;this.m_Tech.style.paddingBottom=8;
            this.m_Tech.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.8f);SetRadius(this.m_Tech,6);this.m_Tech.style.display=DisplayStyle.None;
            Label title=Text(SolarSystemStrings.Get("tech.title"),13);title.style.color=Accent;this.m_Tech.Add(title);
            this.m_TechText=Text("",13);this.m_TechText.style.whiteSpace=WhiteSpace.Normal;this.m_Tech.Add(this.m_TechText);
            this.m_Ui.Add(this.m_Tech);
        }

        /// <summary>固定ピクセルの時間操作を下中央へ配置する。</summary>
        private void BuildBottom(){
            this.m_Bottom=new VisualElement{name="solar-time-bar",pickingMode=PickingMode.Ignore};
            var bottom=this.m_Bottom;bottom.style.position=Position.Absolute;bottom.style.bottom=12;bottom.style.left=12;bottom.style.right=12;bottom.style.height=FooterHeight;bottom.style.flexDirection=FlexDirection.Row;bottom.style.justifyContent=Justify.SpaceBetween;this.m_Ui.Add(bottom);
            var card=new VisualElement();card.style.width=660;card.style.maxWidth=new Length(50,LengthUnit.Percent);card.style.backgroundColor=new Color(.015f,.025f,.04f,.92f);card.style.paddingTop=8;card.style.paddingBottom=8;SetRadius(card,8);bottom.Add(card);
            var clock=Row();clock.style.justifyContent=Justify.Center;clock.style.flexWrap=Wrap.Wrap;this.m_Time.name="solar-clock";this.m_Scale.style.marginLeft=12;clock.Add(this.m_Time);clock.Add(this.m_Scale);card.Add(clock);
            var scroll=new ScrollView(ScrollViewMode.Horizontal){name="solar-time-controls",verticalScrollerVisibility=ScrollerVisibility.Hidden};scroll.style.height=60;scroll.style.flexShrink=0;card.Add(scroll);
            var controls=Row();controls.style.flexWrap=Wrap.NoWrap;controls.style.justifyContent=Justify.Center;scroll.Add(controls);
            this.AddButton(controls,SolarSystemStrings.Get("time.slower"),()=>this.m_Director.Clock.Slower(),96);
            this.m_PauseButton=this.AddButton(controls,SolarSystemStrings.Get("time.pause"),()=>this.m_Director.Clock.TogglePause(),80);
            this.AddButton(controls,SolarSystemStrings.Get("time.faster"),()=>this.m_Director.Clock.Faster(),96);
            this.AddButton(controls,SolarSystemStrings.Get("time.reverse"),()=>this.m_Director.Clock.ToggleReverse(),80);
            this.AddButton(controls,SolarSystemStrings.Get("time.now"),()=>this.m_Director.SetEpoch(DateTime.UtcNow),64);

            var exploreScroll=new ScrollView(ScrollViewMode.Horizontal){name="solar-explore-controls",verticalScrollerVisibility=ScrollerVisibility.Hidden,horizontalScrollerVisibility=ScrollerVisibility.Hidden};exploreScroll.style.width=720;exploreScroll.style.maxWidth=new Length(50,LengthUnit.Percent);exploreScroll.style.height=60;exploreScroll.style.alignSelf=Align.FlexEnd;exploreScroll.style.backgroundColor=new Color(.015f,.025f,.04f,.92f);bottom.Add(exploreScroll);
            var explore=Row();explore.style.flexWrap=Wrap.NoWrap;exploreScroll.Add(explore);
            var techButton=this.AddButton(explore,SolarSystemStrings.Get("toggle.tech"),()=>{
#if UNITY_EDITOR
                if(!Application.isPlaying){this.m_EditTechVisible=!this.m_EditTechVisible;this.UpdateTech();return;}
#endif
                this.m_Director.TechVisible=!this.m_Director.TechVisible;
            },90);
#if UNITY_EDITOR
            if(!Application.isPlaying)techButton.SetEnabled(true);
#endif
            this.m_NamedButtons["measure"]=this.AddButton(explore,SolarSystemStrings.Get("toggle.measure"),()=>{if(this.m_Director.MeasureActive){this.m_Director.CancelMeasure();}else{this.m_Director.BeginMeasure();}},75);
            this.m_NamedButtons["compare"]=this.AddButton(explore,SolarSystemStrings.Get("toggle.compare"),()=>{
#if UNITY_EDITOR
                if(!Application.isPlaying){this.GetComponent<Omni.SolarSystem.Exploration.Ui.SolarCatalogRuntimeHost>()?.EditNavigator?.CycleCompare();return;}
#endif
                this.m_Director.CycleCompare();
            },90);
#if UNITY_EDITOR
            if(!Application.isPlaying)this.m_NamedButtons["compare"].SetEnabled(true);
#endif
            this.m_NamedButtons["presets"]=this.AddButton(explore,SolarSystemStrings.Get("preset.title"),()=>{
                this.m_PresetsOpen=!this.m_PresetsOpen;this.m_PresetRow.style.display=this.m_PresetsOpen?DisplayStyle.Flex:DisplayStyle.None;
            },90);
            this.m_ExplorationTourButton=this.AddButton(explore,SolarSystemStrings.Get("toggle.explorationTour"),()=>{
                if(this.m_Director.ExplorationTourRunning){this.m_Director.StopExploration();return;}
                this.m_Director.BeginExplorationTour();
                this.m_TourRecordingHidden=true;this.m_TourInputReleaseGate=true;
                (this.m_Root.panel?.focusController?.focusedElement as VisualElement)?.Blur();
                this.ApplyRecordingVisibility();
            },90);
            this.m_ExplorationTourButton.name="solar-button.explorationTour";
            var presets=new ScrollView(ScrollViewMode.Vertical);presets.style.position=Position.Absolute;presets.style.right=12;presets.style.bottom=FooterHeight+24;presets.style.width=260;presets.style.height=300;presets.style.backgroundColor=ButtonColor;
            this.m_PresetRow=presets;this.m_PresetRow.style.flexShrink=0;
            this.m_PresetRow.style.display=this.m_PresetsOpen?DisplayStyle.Flex:DisplayStyle.None;this.m_Ui.Add(this.m_PresetRow);
            Label presetTitle=Text(SolarSystemStrings.Get("preset.title"),12);presetTitle.style.width=150;this.m_PresetRow.Add(presetTitle);
            this.m_PresetButtons.Clear();
            foreach(SolarPreset preset in SolarSystemPresets.All){
                SolarPreset captured=preset;
                Button presetButton=this.AddButton(this.m_PresetRow,SolarSystemStrings.Get(preset.NameId),()=>this.m_Director.ApplyPreset(captured),176);
                presetButton.tooltip=SolarSystemStrings.Get("tip.preset.apply");
                this.m_PresetButtons.Add(presetButton);
            }

            this.m_Tech.Add(this.m_Status);this.m_Tech.Add(this.m_Fps);
            bottom.RegisterCallback<GeometryChangedEvent>(this.OnBottomGeometryChanged);
        }
        /// <summary>旧 UI の遅延レイアウト通知を、再接続後のルートへ適用しない。</summary>
        private void OnBottomGeometryChanged(GeometryChangedEvent evt){
            if(evt.target!=this.m_Bottom||this.m_Root?.panel==null||this.m_Director==null){return;}
            float height=this.m_Root.layout.height;this.m_Director.BottomOccludedFraction=height>0?(FooterHeight+12)/height:0;
        }
        private void OnTopGeometryChanged(GeometryChangedEvent evt){
            if(evt.target==this.m_TopBlock&&this.m_Root?.panel!=null){this.UpdateTreeLayout();}
        }
        /// <summary>設定とヘルプを右上へまとめ、背景クリックを天体操作へ渡さない。</summary>
        private void BuildMenu(){
            this.m_MenuShield=Layer();this.m_MenuShield.name="solar-menu-overlay";this.m_MenuShield.pickingMode=PickingMode.Position;this.m_MenuShield.style.display=DisplayStyle.None;this.m_Ui.Add(this.m_MenuShield);
            this.m_MenuShield.RegisterCallback<PointerDownEvent>(evt=>{if(evt.target==this.m_MenuShield)this.SetMenuOpen(false);evt.StopPropagation();});
            var menu=new ScrollView(ScrollViewMode.Vertical){name="solar-menu",horizontalScrollerVisibility=ScrollerVisibility.Hidden};
            this.m_MenuPanel=menu;menu.style.position=Position.Absolute;menu.style.right=42;menu.style.top=86;menu.style.width=340;menu.style.maxWidth=new Length(100,LengthUnit.Percent);menu.style.maxHeight=new Length(65,LengthUnit.Percent);
            menu.style.backgroundColor=new Color(.015f,.025f,.04f,.98f);menu.style.paddingLeft=16;menu.style.paddingRight=16;menu.style.paddingTop=12;menu.style.paddingBottom=12;SetRadius(menu,8);this.m_MenuShield.Add(menu);
            menu.RegisterCallback<PointerDownEvent>(evt=>evt.StopPropagation());menu.RegisterCallback<PointerUpEvent>(evt=>evt.StopPropagation());menu.RegisterCallback<WheelEvent>(evt=>evt.StopPropagation());
            menu.contentContainer.style.width=new Length(100,LengthUnit.Percent);var controls=new VisualElement();controls.style.width=new Length(100,LengthUnit.Percent);controls.style.flexDirection=FlexDirection.Column;menu.Add(controls);this.m_MenuPanels[0]=controls;
            this.m_LabelsToggle=this.AddStateToggle(controls,"toggle.labels",this.m_Director.LabelsVisible,value=>this.SetLabelsVisible(value),120);
            this.m_OrbitsToggle=this.AddStateToggle(controls,"toggle.orbits",this.m_Director.OrbitsVisible,value=>this.SetOrbitsVisible(value),150);
            this.m_MusicToggle=this.AddStateToggle(controls,"toggle.music",!this.m_Director.MusicMuted,value=>this.m_Director.MusicMuted=!value,110);
#if UNITY_EDITOR
            if(!Application.isPlaying){
                this.m_LabelsToggle.SetEnabled(true);this.m_OrbitsToggle.SetEnabled(true);
                this.m_LabelsToggle.SetValueWithoutNotify(this.m_EditLabelsVisible);this.m_OrbitsToggle.SetValueWithoutNotify(this.m_EditOrbitsVisible);
            }
#endif
            var languages=new List<string>{SolarSystemStrings.Get("language.english"),SolarSystemStrings.Get("language.japanese")};
            this.m_LanguageDropdown=new DropdownField(SolarSystemStrings.Get("setting.language"),languages,(int)SolarSystemStrings.Language){name="solar-language",tooltip=SolarSystemStrings.Get("tip.toggle.language")};
            this.StyleField(this.m_LanguageDropdown,260);controls.Add(this.m_LanguageDropdown);
#if UNITY_EDITOR
            if(!Application.isPlaying)this.m_LanguageDropdown.SetEnabled(true);
#endif
            this.m_LanguageDropdown.RegisterValueChangedCallback(e=>{
                int index=this.m_LanguageDropdown.choices.IndexOf(e.newValue);
                if(index>=0){
#if UNITY_EDITOR
                    if(!Application.isPlaying&&!this.m_EditLanguageChanged){this.m_EditOriginalLanguage=SolarSystemStrings.Language;this.m_EditLanguageChanged=true;}
#endif
                    this.SetLanguage((SolarLanguage)index);
                }
            });
            var qualities=new List<string>();foreach(string id in TextureLevelIds){qualities.Add(SolarSystemStrings.Get(id));}
            this.m_TextureDropdown=new DropdownField(SolarSystemStrings.Get("setting.texture"),qualities,this.m_Director.TextureQuality){name="solar-texture-quality",tooltip=SolarSystemStrings.Get("tip.toggle.texture")};
            this.StyleField(this.m_TextureDropdown,260);controls.Add(this.m_TextureDropdown);
#if UNITY_EDITOR
            if(!Application.isPlaying)this.m_TextureDropdown.SetEnabled(true);
#endif
            this.m_TextureDropdown.RegisterValueChangedCallback(e=>{
                int index=this.m_TextureDropdown.choices.IndexOf(e.newValue);
                if(index>=0){
#if UNITY_EDITOR
                    if(!Application.isPlaying){
                        if(!this.m_EditTextureChanged){this.m_EditOriginalTexture=QualitySettings.globalTextureMipmapLimit;this.m_EditTextureChanged=true;}
                        this.m_EditLastTexture=index;QualitySettings.globalTextureMipmapLimit=index;UnityEditor.EditorApplication.QueuePlayerLoopUpdate();return;
                    }
#endif
                    this.m_Director.TextureQuality=index;
                }
            });
            var guide=new VisualElement{name="solar-guide"};guide.style.width=new Length(100,LengthUnit.Percent);guide.style.display=DisplayStyle.None;menu.Add(guide);this.m_MenuPanels[1]=guide;
            foreach(string id in new[]{"guide.select","guide.camera","guide.time","guide.display"}){var text=Text(SolarSystemStrings.Get(id),18);text.style.whiteSpace=WhiteSpace.Normal;text.style.width=new Length(100,LengthUnit.Percent);text.style.marginBottom=10;guide.Add(text);}
            var about=new VisualElement{name="solar-about"};about.style.width=new Length(100,LengthUnit.Percent);about.style.display=DisplayStyle.None;menu.Add(about);this.m_MenuPanels[2]=about;
            var credit=Text(SolarSystemStrings.Get("app.credit"),18);credit.style.whiteSpace=WhiteSpace.Normal;credit.style.width=new Length(100,LengthUnit.Percent);about.Add(credit);
            this.m_MenuButtons=Row();this.m_MenuButtons.name="solar-menu-buttons";this.m_MenuButtons.style.position=Position.Absolute;this.m_MenuButtons.style.right=42;this.m_MenuButtons.style.top=30;this.m_MenuButtons.style.flexWrap=Wrap.NoWrap;this.m_Ui.Add(this.m_MenuButtons);
            for(int index=0;index<3;index++){
                int section=index;string title=index==0?SolarSystemStrings.Get("menu.display"):index==1?SolarSystemStrings.Get("menu.controls"):"about";
                var button=new Button(()=>this.ShowMenuSection(section)){text=title,name=index==0?"solar-menu-button":index==1?"solar-controls-button":"solar-about-button",tooltip=title};
                button.style.width=88;button.style.height=44;button.style.backgroundColor=ButtonColor;button.style.color=Color.white;button.style.fontSize=MinimumFontSize;
                button.RegisterCallback<NavigationSubmitEvent>(evt=>{this.ShowMenuSection(section);evt.StopImmediatePropagation();},TrickleDown.TrickleDown);
                this.m_MenuButtons.Add(button);if(index==0)this.m_MenuButton=button;
            }
            this.m_MenuOpen=false;this.m_MenuSection=-1;
        }
        private void ShowMenuSection(int section){
            if(this.m_MenuOpen&&this.m_MenuSection==section){this.SetMenuOpen(false);return;}
            this.m_MenuPanel.style.height=section==0?240:section==1?500:160;
            this.m_MenuSection=section;for(int i=0;i<this.m_MenuPanels.Length;i++)this.m_MenuPanels[i].style.display=i==section?DisplayStyle.Flex:DisplayStyle.None;
            this.SetMenuOpen(true);
        }
        private void SetMenuOpen(bool open){
            this.m_MenuOpen=open;this.m_MenuShield.style.display=open?DisplayStyle.Flex:DisplayStyle.None;
            // 共通カタログはBuild後にmountされるため、開くたびに背景も含めて最前面へ移す。
            if(open){this.m_MenuShield.BringToFront();this.m_MenuButtons.BringToFront();}
            if(!open){this.m_MenuDismissFrame=Time.frameCount;this.m_MenuButton.Focus();}
        }
        private void OnMenuKeyDown(KeyDownEvent evt){
            if(this.m_MenuOpen&&evt.keyCode==KeyCode.Escape){this.SetMenuOpen(false);evt.StopImmediatePropagation();}
        }
        private void OnMenuCancel(NavigationCancelEvent evt){
            if(this.m_MenuOpen){this.SetMenuOpen(false);evt.StopImmediatePropagation();}
        }
        /// <summary>入力採取前にEscを消費し、天体選択解除との同時発生を防ぐ。</summary>
        internal bool HandleMenuInput(){
            if(this.m_TourRecordingHidden||this.m_TourInputReleaseGate){
                Keyboard keyboard=Keyboard.current;Mouse mouse=Mouse.current;
                bool held=keyboard?.anyKey.isPressed==true||mouse!=null&&(mouse.leftButton.isPressed||mouse.rightButton.isPressed||mouse.middleButton.isPressed||mouse.forwardButton.isPressed||mouse.backButton.isPressed);
                bool pressed=keyboard?.anyKey.wasPressedThisFrame==true||mouse!=null&&(mouse.leftButton.wasPressedThisFrame||mouse.rightButton.wasPressedThisFrame||mouse.middleButton.wasPressedThisFrame||mouse.forwardButton.wasPressedThisFrame||mouse.backButton.wasPressedThisFrame);
                // 開始入力と復帰入力は解放まで遮断し、移動・選択・時間操作へ伝えない。
                if(this.m_TourInputReleaseGate){if(!held)this.m_TourInputReleaseGate=false;return true;}
                if(this.m_TourRecordingHidden&&pressed){this.m_TourRecordingHidden=false;this.m_TourInputReleaseGate=true;this.ApplyRecordingVisibility();}
                return true;
            }
            if(this.m_Director.UiHidden&&this.m_MenuOpen)this.SetMenuOpen(false);
            bool block=this.m_MenuOpen||this.m_MenuDismissFrame==Time.frameCount;
            if(this.m_MenuOpen&&Keyboard.current?.escapeKey.wasPressedThisFrame==true)this.SetMenuOpen(false);
            return block;
        }

        /// <summary>左の天体ツリーの外枠を作ります。一覧は <see cref="RebuildTree"/> が入れます。</summary>
        private void BuildTree(){
            this.m_Tree=new VisualElement();
            this.m_Tree.style.position=Position.Absolute;this.m_Tree.style.left=TreeLeft;this.m_Tree.style.top=190;this.m_Tree.style.bottom=200;
            this.m_Tree.style.width=TreeWidth;
            this.m_Tree.style.paddingLeft=10;this.m_Tree.style.paddingRight=10;this.m_Tree.style.paddingTop=8;this.m_Tree.style.paddingBottom=8;
            this.m_Tree.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.85f);SetRadius(this.m_Tree,6);
            Label title=Text(SolarSystemStrings.Get("tree.title"),16);title.style.color=Accent;this.m_Tree.Add(title);
            this.m_TreeList=new ScrollView(ScrollViewMode.Vertical);
            this.m_TreeList.style.flexGrow=1;
            this.m_Tree.Add(this.m_TreeList);
            this.m_Ui.Add(this.m_Tree);
        }

        /// <summary>編集中の表示: 時刻・倍率・状態・FPS は値が無いので、固定の文言にします（静的な UI だけを出します）。</summary>
        private void ShowEditStatus(){
            this.m_Time.text=EmptyValue;
            this.m_Scale.text="";
            this.m_Status.text=SolarSystemStrings.Get("status.edit");
            this.m_Fps.text="";
        }

        /// <summary>値が無いときの表示（時刻など）。</summary>
        private const string EmptyValue="—";

        /// <summary>天体ツリーは上のブロック（題名・名場面・計測）の下から、下のバーの上まで。上のブロックの高さは名場面の有無で変わります。</summary>
        private void UpdateTreeLayout(){
            if(this.m_Tree==null||this.m_TopBlock==null){return;}
            float yMax=this.m_TopBlock.layout.yMax;
            if(yMax>0&&float.IsFinite(yMax)){this.m_Tree.style.top=yMax+12;}
        }

        /// <summary>天体ツリーの一覧を作り直します（惑星の開閉・追従中の惑星系が変わったとき）。</summary>
        private void RebuildTree(){
            if(this.m_TreeList==null){return;}
            VisualElement list=this.m_TreeList.contentContainer;
            list.Clear();
            Array.Clear(this.m_BodyButtons,0,this.m_BodyButtons.Length);
            this.m_MinorButtons.Clear();
            VisualElement sunRow=TreeRow(0);sunRow.Add(ToggleSlot());this.AddTreeBodyButton(sunRow,SolarBody.Sun,TreeBodyWidth);list.Add(sunRow);
            list.Add(GroupTitle("tree.inner"));
            foreach(SolarBody planet in SolarSystemTree.Inner){this.AddPlanetNode(list,planet);}
            list.Add(GroupTitle("tree.outer"));
            foreach(SolarBody planet in SolarSystemTree.Outer){this.AddPlanetNode(list,planet);}
            list.Add(GroupTitle("tree.dwarf"));
            foreach(SolarBody dwarf in SolarSystemTree.Dwarfs){this.AddPlanetNode(list,dwarf);}
            foreach(string name in SolarSystemTree.DwarfPoints){this.AddPointNode(list,name,NameIndent);}
        }

        /// <summary>惑星の行（開閉・名前・衛星の数）と、開いているときは衛星の行を入れます。</summary>
        private void AddPlanetNode(VisualElement list,SolarBody planet){
            var satellites=SolarBodies.SatellitesOf(planet);
            bool expandable=satellites.Count>0||HasPointMoons(planet);
            VisualElement row=TreeRow(0);
            if(expandable){this.AddToggle(row,planet);}else{row.Add(ToggleSlot());}
            this.AddTreeBodyButton(row,planet,TreeBodyWidth);
            if(SolarSystemTree.MoonCount(planet)>0){row.Add(CountLabel(SolarSystemStrings.Format("tree.moonCount",SolarSystemTree.MoonCount(planet))));}
            else if(!expandable){row.Add(CountLabel(SolarSystemStrings.Get("tree.noMoons")));}
            list.Add(row);
            if(!expandable||!this.m_TreeOpen.Contains(planet)){return;}
            foreach(SolarBody satellite in satellites){this.AddSatelliteNode(list,satellite);}
            foreach((SolarBody parent,string name) in SolarSystemTree.PointMoons){
                if(parent==planet){this.AddPointNode(list,name,SatelliteNameIndent);}
            }
        }

        /// <summary>衛星の行と、補足説明（あれば）。</summary>
        private void AddSatelliteNode(VisualElement list,SolarBody satellite){
            VisualElement row=TreeRow(SatelliteNameIndent-SlotWidth);
            row.Add(ToggleSlot());
            this.AddTreeBodyButton(row,satellite,SatelliteBodyWidth);
            list.Add(row);
            string note=SolarSystemTree.NoteId(satellite);
            if(note!=null){list.Add(TreeNote(SolarSystemStrings.Get(note),SatelliteNameIndent));}
        }

        /// <summary>点で描く小天体の行と、「点で表示」の補足。nameIndent は名前の左端（画素）。</summary>
        private void AddPointNode(VisualElement list,string name,float nameIndent){
            VisualElement row=TreeRow(nameIndent-SlotWidth);
            row.Add(ToggleSlot());
            this.AddPointButton(row,name,SatelliteBodyWidth);
            list.Add(row);
            list.Add(TreeNote(SolarSystemStrings.Get("tree.pointOnly"),nameIndent));
        }

        /// <summary>開閉の印のボタン。押すと、その惑星の衛星の行を開き閉じします。</summary>
        private void AddToggle(VisualElement row,SolarBody planet){
            bool open=this.m_TreeOpen.Contains(planet);
            this.AddButton(row,open?CollapseMark:ExpandMark,()=>{
                if(!this.m_TreeOpen.Remove(planet)){this.m_TreeOpen.Add(planet);}
                this.RebuildTree();
            },ToggleWidth);
        }

        /// <summary>詳しく描く天体のボタン。選択だけを変え、移動は明示ボタンから開始する。</summary>
        private Button AddTreeBodyButton(VisualElement row,SolarBody body,float width){
            SolarBody captured=body;
            Button button=this.AddButton(row,SolarSystemStrings.BodyName(body),()=>this.m_Director.Select(captured),width);
            this.m_BodyButtons[(int)body]=button;
            return button;
        }

        /// <summary>点で描く小天体のボタン。選択だけを変えて情報パネルを出す。</summary>
        private Button AddPointButton(VisualElement row,string name,float width){
            string captured=name;
            string id="minor."+name;
            Button button=this.AddButton(row,SolarSystemStrings.Get(id),()=>this.m_Director.SelectMinorBodyOnly(captured),width);
            button.style.color=MinorLabelColor;
            this.m_MinorButtons.Add((name,button));
            return button;
        }

        private static bool HasPointMoons(SolarBody planet){
            foreach((SolarBody parent,string _) in SolarSystemTree.PointMoons){if(parent==planet){return true;}}
            return false;
        }

        /// <summary>選択中（無ければ追従中）の惑星系を、天体ツリーで開きます（惑星系が変わったときだけ一覧を作り直します）。</summary>
        private void RefreshTree(){
            SolarBody? selected=this.m_Director.SelectedBody;
            SolarBody anchor=selected??this.m_Director.CameraController.Target;
            SolarBody planet=SolarBodies.IsSatellite(anchor)?SolarBodies.Parent(anchor):anchor;
            if(this.m_TreeAnchor==planet){return;}
            this.m_TreeAnchor=planet;
            if(SolarBodies.SatellitesOf(planet).Count>0||HasPointMoons(planet)){this.m_TreeOpen.Add(planet);}
            this.RebuildTree();
        }

        private static VisualElement TreeRow(float indent){
            var row=new VisualElement();
            row.style.flexDirection=FlexDirection.Row;row.style.alignItems=Align.Center;row.style.marginLeft=indent;row.style.marginTop=3;row.style.flexShrink=0;
            return row;
        }

        /// <summary>開閉の印と同じ幅の空き（衛星を持たない天体の名前の位置を揃える）。</summary>
        private static VisualElement ToggleSlot(){
            var slot=new VisualElement();slot.style.width=ToggleWidth;slot.style.marginRight=SlotWidth-ToggleWidth;
            return slot;
        }

        private static Label CountLabel(string value){
            Label label=Text(value,11);label.style.marginLeft=6;label.style.color=MinorLabelColor;
            return label;
        }

        private static Label GroupTitle(string id){
            Label label=Text(SolarSystemStrings.Get(id),12);label.style.color=Accent;label.style.marginTop=10;
            return label;
        }

        private static Label TreeNote(string value,float indent){
            Label label=Text(value,11);label.style.whiteSpace=WhiteSpace.Normal;label.style.color=MinorLabelColor;
            label.style.marginLeft=indent;label.style.marginTop=0;label.style.width=TreeWidth-20-indent;
            return label;
        }

        /// <summary>流している名場面の見出しと説明、一覧のボタンの強調。</summary>
        private void UpdateScene(){
            SolarPreset active=this.m_Director.ActivePreset;
            SolarCompareSet compare=this.m_Director.CompareSet;
            if(this.m_Scene!=null){
                this.m_Scene.style.display=active!=null||compare!=null?DisplayStyle.Flex:DisplayStyle.None;
                if(active!=null){this.m_SceneTitle.text=SolarSystemStrings.Get(active.NameId);this.m_SceneText.text=SolarSystemStrings.Get(active.TextId);}
                if(compare!=null){
                    this.m_SceneTitle.text=SolarSystemStrings.Get("compare.title")+"  /  "+SolarSystemStrings.Get(compare.NameId);
                    this.m_SceneText.text=SolarSystemStrings.Get(compare.TextId)+"\n"+SolarSystemStrings.Get("compare.exit");
                }
            }
            for(int i=0;i<this.m_PresetButtons.Count;i++){
                this.m_PresetButtons[i].style.backgroundColor=active!=null&&SolarSystemPresets.All[i]==active?SelectedColor:ButtonColor;
            }
        }

        /// <summary>選択中の天体のボタンを強調します。</summary>
        private void RefreshBodyButtons(){
            if(!this.m_Built){return;}
            this.RefreshTree();
            SolarBody? selected=this.m_Director.SelectedBody;
            for(int i=0;i<this.m_BodyButtons.Length;i++){
                Button button=this.m_BodyButtons[i];
                if(button!=null){button.style.backgroundColor=selected.HasValue&&(int)selected.Value==i?SelectedColor:ButtonColor;}
            }
            // 点で描く小天体は、情報パネルに出ている天体（選択中の小天体）を強調します。
            SolarMinorBodySystem minor=this.m_Director.MinorBodies;
            string minorName=minor!=null&&minor.Selected>=0&&minor.Selected<minor.Count?minor.Table[minor.Selected].Name:null;
            foreach(var entry in this.m_MinorButtons){entry.button.style.backgroundColor=entry.name==minorName?SelectedColor:ButtonColor;}
        }

        // 1280 幅（WebGPU の受入解像度）では1行に収まらないので折り返します。
        private static VisualElement Row(){var row=new VisualElement();row.style.flexDirection=FlexDirection.Row;row.style.flexWrap=Wrap.Wrap;row.style.alignItems=Align.Center;return row;}
        private static Label Text(string value,int size){var label=new Label(value);label.style.fontSize=Math.Max(MinimumFontSize,size);label.style.flexShrink=0;label.pickingMode=PickingMode.Ignore;label.style.whiteSpace=WhiteSpace.NoWrap;return label;}
        private Button AddButton(VisualElement row,string title,Action action,float width){
            // 編集中は操作を無効にします（天体の移動などは Director が Play 中にしか動けないため）。
            var button=new Button(action){text=title,tooltip=SolarSystemStrings.TooltipFor(title)};button.focusable=true;button.tabIndex=0;button.SetEnabled(Application.isPlaying);
            float fixedWidth=width<=ToggleWidth?width:Mathf.Ceil(width*1.35f);
            button.style.width=fixedWidth;button.style.minWidth=fixedWidth;button.style.maxWidth=fixedWidth;
            button.style.height=ButtonHeight;button.style.minHeight=ButtonHeight;button.style.maxHeight=ButtonHeight;
            button.style.flexGrow=0;button.style.flexShrink=0;button.style.whiteSpace=WhiteSpace.NoWrap;
            button.style.marginRight=6;button.style.fontSize=MinimumFontSize;
            button.style.backgroundColor=ButtonColor;button.style.color=Color.white;
            row.Add(button);return button;
        }
        /// <summary>現在値を表す HUD のチェック欄。初期化と外部状態の同期では操作イベントを発火させません。</summary>
        private Toggle AddStateToggle(VisualElement row,string id,bool value,Action<bool> changed,float width){
            string title=SolarSystemStrings.Get(id);
            var toggle=new Toggle(title){name="solar-"+id,tooltip=SolarSystemStrings.TooltipFor(title)};
            toggle.SetValueWithoutNotify(value);this.StyleField(toggle,width);row.Add(toggle);
            toggle.RegisterValueChangedCallback(e=>changed(e.newValue));return toggle;
        }

        private void StyleField(VisualElement field,float width){
            field.SetEnabled(Application.isPlaying);field.style.width=width;field.style.minWidth=width;field.style.maxWidth=width;
            field.style.height=ButtonHeight;field.style.minHeight=ButtonHeight;field.style.maxHeight=ButtonHeight;
            field.style.flexGrow=0;field.style.flexShrink=0;field.style.marginRight=12;field.style.fontSize=MinimumFontSize;
            Label label=field.Q<Label>();if(label!=null){label.style.minWidth=0;label.style.fontSize=MinimumFontSize;label.style.flexShrink=0;}
        }

        private void SetLabelsVisible(bool value){
#if UNITY_EDITOR
            if(!Application.isPlaying){this.m_EditLabelsVisible=value;UnityEditor.EditorApplication.QueuePlayerLoopUpdate();return;}
#endif
            this.m_Director.LabelsVisible=value;
        }
        private void SetOrbitsVisible(bool value){
#if UNITY_EDITOR
            if(!Application.isPlaying){this.m_EditOrbitsVisible=value;UnityEditor.EditorApplication.QueuePlayerLoopUpdate();return;}
#endif
            this.m_Director.OrbitsVisible=value;
        }

        /// <summary>キー・ツアー完了・外部設定から変化した状態を、再入やツアー再開なしで UI に反映します。</summary>
        private void SyncControls(){
            this.m_LabelsToggle?.SetValueWithoutNotify(this.m_Director.LabelsVisible);
            this.m_OrbitsToggle?.SetValueWithoutNotify(this.m_Director.OrbitsVisible);
#if UNITY_EDITOR
            if(!Application.isPlaying){this.m_LabelsToggle?.SetValueWithoutNotify(this.m_EditLabelsVisible);this.m_OrbitsToggle?.SetValueWithoutNotify(this.m_EditOrbitsVisible);}
#endif
            this.m_MusicToggle?.SetValueWithoutNotify(!this.m_Director.MusicMuted);
            if(this.m_ExplorationTourButton!=null){this.m_ExplorationTourButton.text=SolarSystemStrings.Get(this.m_Director.ExplorationTourRunning?"tour.stop":"toggle.explorationTour");}
            if(this.m_LanguageDropdown!=null){this.m_LanguageDropdown.SetValueWithoutNotify(this.m_LanguageDropdown.choices[(int)SolarSystemStrings.Language]);}
            if(this.m_TextureDropdown!=null){this.m_TextureDropdown.SetValueWithoutNotify(this.m_TextureDropdown.choices[this.m_Director.TextureQuality]);}
        }

        private static void SetBorder(VisualElement element,float width,Color color){
            element.style.borderLeftWidth=width;element.style.borderRightWidth=width;element.style.borderTopWidth=width;element.style.borderBottomWidth=width;
            element.style.borderLeftColor=color;element.style.borderRightColor=color;element.style.borderTopColor=color;element.style.borderBottomColor=color;
        }
        private static void SetRadius(VisualElement element,float radius){
            element.style.borderTopLeftRadius=radius;element.style.borderTopRightRadius=radius;element.style.borderBottomLeftRadius=radius;element.style.borderBottomRightRadius=radius;
        }

        /// <summary>録画中だけ各表示レイヤーを隠し、個別設定と H の状態は変更しない。</summary>
        private void ApplyRecordingVisibility(){
            if(this.m_Ui!=null)this.m_Ui.style.display=this.m_Director.UiHidden||this.m_TourRecordingHidden?DisplayStyle.None:DisplayStyle.Flex;
            if(this.m_MeasureLayer!=null)this.m_MeasureLayer.style.display=this.m_TourRecordingHidden?DisplayStyle.None:DisplayStyle.Flex;
            if(this.m_Tooltip!=null)this.m_Tooltip.Label.style.display=this.m_TourRecordingHidden?DisplayStyle.None:DisplayStyle.Flex;
            if(this.m_TourRecordingHidden){
                if(this.m_LabelLayer!=null)this.m_LabelLayer.style.display=DisplayStyle.None;
                if(this.m_OrbitLayer!=null)this.m_OrbitLayer.style.display=DisplayStyle.None;
            }
        }

        private void Update(){
            if(this.m_Director==null){return;}
            if(!this.m_Director.Started){
#if UNITY_EDITOR
                if(!Application.isPlaying&&this.m_EditTechVisible&&this.m_Tech!=null)this.UpdateTech();
#endif
                return;
            }
            if(!this.m_LanguageResolved){
                // 起動時の言語: solar-lang=ja|en、無ければ OS の言語（日本語のフォントが無い環境では英語）。
                this.m_LanguageResolved=true;
                SolarSystemStrings.Language=SolarSystemStrings.Resolve(
                    SolarSystemDirector.FindArgumentValue(SolarSystemStrings.LanguageArgument,Environment.GetCommandLineArgs(),Application.absoluteURL),
                    Omni.Localization.OmniL10n.IsJapaneseEnvironment(),SolarSystemFonts.JapaneseAvailable);
                this.m_Built=false;
            }
            if(this.m_Root==null||this.m_Root.childCount==0||!this.m_Built){this.Build();if(this.m_Root==null){return;}}
            this.SyncControls();
            if(this.m_TourRecordingHidden&&!this.m_Director.ExplorationTourRunning){this.m_TourRecordingHidden=false;}
            this.ApplyRecordingVisibility();
            float delta=UnityEngine.Time.unscaledDeltaTime;
            if(delta>0&&float.IsFinite(delta)){this.m_SmoothedFrameSeconds=this.m_SmoothedFrameSeconds<=0?delta:Mathf.Lerp(this.m_SmoothedFrameSeconds,delta,1-Mathf.Exp(-delta/0.5f));}
            this.UpdateMeasure();
            double now=UnityEngine.Time.realtimeSinceStartupAsDouble;
            if(now<this.m_NextUpdate){return;}
            this.m_NextUpdate=now+0.1;
            SolarSystemClock clock=this.m_Director.Clock;
            this.m_Time.text=clock.Utc.ToString("yyyy-MM-dd  HH:mm:ss 'UTC'",CultureInfo.InvariantCulture);
            this.m_Scale.text=SolarSystemStrings.Format("time.scale",ScaleText(clock.ScaleLabel));
            this.m_PauseButton.text=SolarSystemStrings.Get(clock.Paused?"time.play":"time.pause");
            SolarSystemCameraController camera=this.m_Director.CameraController;
            double altitude=camera.SurfaceAltitude(camera.Position,this.m_Director,out SolarBody nearest);
            string mode=camera.CurrentMode switch{
                SolarSystemCameraController.Mode.Follow=>SolarSystemStrings.Format("mode.follow",SolarSystemStrings.BodyName(camera.Target)),
                SolarSystemCameraController.Mode.Travel=>SolarSystemStrings.Format("mode.travel",SolarSystemStrings.BodyName(camera.Target)),
                _=>SolarSystemStrings.Get("mode.free"),
            };
            this.m_Status.text=mode+"\n"+SolarSystemStrings.Format("status.nearest",SolarSystemStrings.BodyName(nearest),FormatDistance(altitude))+"\n"
                +SolarSystemStrings.Format("status.speed",FormatDistance(camera.LastSpeed))+"\n"
                +SolarSystemStrings.Format("status.sunlight",SolarSystemStrings.BodyName(this.m_Director.Lighting.Target),
                    (this.m_Director.Lighting.TargetDistance/PlanetEphemeris.AstronomicalUnitMeters).ToString("0.000",CultureInfo.InvariantCulture));
            this.m_Fps.text=this.m_SmoothedFrameSeconds>0?SolarSystemStrings.Format("status.fps",(1/this.m_SmoothedFrameSeconds).ToString("0.0",CultureInfo.InvariantCulture),(this.m_SmoothedFrameSeconds*1000).ToString("0.0",CultureInfo.InvariantCulture)):"";
            this.m_Warning.text=camera.Surface is ISolarSurfaceMotion motion&&!string.IsNullOrEmpty(motion.MotionStatus)?SolarSystemStrings.Get(motion.MotionStatus)
                :!string.IsNullOrEmpty(this.m_Director.ExplorationFailure)?SolarSystemStrings.Get("tour.failed")
                :clock.RangeLimited?SolarSystemStrings.Get("warn.range")
                :Omni.BatchRendering.OmniForwardLightingNotice.IsActive?Omni.BatchRendering.OmniForwardLightingNotice.Text(SolarSystemStrings.Language==SolarLanguage.Japanese):"";
            this.RefreshBodyButtons();
            this.UpdateScene();
            this.UpdateTreeLayout();
            this.UpdatePanel(now);
            this.UpdateTech();
        }

        /// <summary>時間倍率の表示（"-" は逆行の印）。</summary>
        public static string ScaleText(string label){
            bool reverse=label.StartsWith("-",StringComparison.Ordinal);
            string key="scale."+(reverse?label.Substring(1):label);
            return (reverse?"-":"")+(SolarSystemStrings.Contains(key)?SolarSystemStrings.Get(key):label);
        }

        private void UpdatePanel(double now){
            if(this.m_CatalogPanelActive){this.m_Panel.style.display=DisplayStyle.None;return;}
            SolarBody? selected=this.m_Director.SelectedBody;
            SolarMinorBodySystem minor=this.m_Director.MinorBodies;
            if(!selected.HasValue&&minor!=null&&minor.Selected>=0){this.UpdateMinorPanel(now,minor);return;}
            if(!selected.HasValue){this.m_Panel.style.display=DisplayStyle.None;return;}
            this.m_Panel.style.display=DisplayStyle.Flex;
            if(now<this.m_NextPanelUpdate){return;}
            this.m_NextPanelUpdate=now+0.25;
            SolarBody body=selected.Value;
            SolarBodyInfo info=SolarSystemBodyInfo.Compute(body,this.m_Director.Clock.TtSeconds,SolarSystemSimulation.MoonMassFractionFromCatalog());
            this.m_PanelTitle.text=SolarSystemStrings.BodyName(body);
            this.m_PanelKind.text=SolarSystemStrings.Get(body==SolarBody.Sun?"panel.kind.star":SolarBodies.IsSatellite(body)?"panel.kind.moon":SolarBodies.IsDwarf(body)?"panel.kind.dwarf":"panel.kind.planet");
            this.m_PanelRows.Clear();
            this.AddRow("panel.mass",SolarSystemStrings.Format("unit.kg",info.MassKg.ToString("0.000e+0",CultureInfo.InvariantCulture)));
            this.AddRow("panel.radius",FormatKilometres(info.MeanRadiusMeters));
            this.AddRow("panel.density",SolarSystemStrings.Format("unit.density",(info.DensityKgPerM3/1000).ToString("0.00",CultureInfo.InvariantCulture)));
            this.AddRow("panel.gravity",SolarSystemStrings.Format("unit.gravity",info.SurfaceGravity.ToString("0.00",CultureInfo.InvariantCulture)));
            this.AddRow("panel.escape",SolarSystemStrings.Format("unit.kms",(info.EscapeVelocity/1000).ToString("0.00",CultureInfo.InvariantCulture)));
            string rotation=FormatDays(info.RotationPeriodDays);
            this.AddRow("panel.rotation",info.Retrograde?SolarSystemStrings.Format("panel.rotation.retrograde",rotation):rotation);
            if(info.HasOrbit){
                this.AddRow("panel.orbit",SolarSystemStrings.Format("panel.orbit.line",FormatDistance(info.SemiMajorAxisMeters),info.Eccentricity.ToString("0.0000",CultureInfo.InvariantCulture),
                    info.InclinationDegrees.ToString("0.0",CultureInfo.InvariantCulture),FormatDays(info.OrbitalPeriodDays)));
                this.AddRow("panel.orbit.plane",SolarSystemStrings.Get(info.ReferencePlaneKey));
                this.AddRow(info.OrbitCenter==SolarBody.Sun?"panel.distance.sun":"panel.distance.parent",FormatDistance(info.DistanceToCenterMeters),
                    info.OrbitCenter==SolarBody.Sun?null:SolarSystemStrings.BodyName(info.OrbitCenter));
                this.AddRow("panel.speed",SolarSystemStrings.Format("unit.kms",(info.SpeedMetersPerSecond/1000).ToString("0.00",CultureInfo.InvariantCulture)));
            }
            this.AddRow("panel.model",SolarSystemStrings.Get(info.ModelKey));
            string error=SolarSystemStrings.Get("panel.error.none");
            if(!double.IsNaN(info.ErrorKm)){
                error=double.IsNaN(info.ErrorArcsec)?SolarSystemStrings.Format("panel.error.km",info.ErrorKm.ToString("#,0",CultureInfo.InvariantCulture))
                    :SolarSystemStrings.Format("panel.error.angle",info.ErrorArcsec.ToString("0.#",CultureInfo.InvariantCulture),info.ErrorKm.ToString("#,0",CultureInfo.InvariantCulture));
            }
            this.AddRow("panel.error",error);
        }

        /// <summary>小天体の種類の文言 ID（添字は SolarMinorBodyKind）。</summary>
        private static readonly string[] MinorKindIds={"panel.kind.minor.0","panel.kind.minor.1","panel.kind.minor.2","panel.kind.minor.3",
            "panel.kind.minor.4","panel.kind.minor.5","panel.kind.minor.6","panel.kind.minor.7"};

        /// <summary>小天体（全衛星・準惑星・小惑星・TNO）の情報。物理量は表にあるものだけで、位置は概算（要素と誤差の説明つき）。</summary>
        private void UpdateMinorPanel(double now,SolarMinorBodySystem minor){
            this.m_Panel.style.display=DisplayStyle.Flex;
            if(now<this.m_NextPanelUpdate){return;}
            this.m_NextPanelUpdate=now+0.25;
            SolarMinorBodyTable.Row row=minor.Table[minor.Selected];
            double t=this.m_Director.Clock.TtSeconds;
            this.m_PanelTitle.text=row.Name;
            this.m_PanelKind.text=SolarSystemStrings.Get(MinorKindIds[Math.Min((int)row.Kind,MinorKindIds.Length-1)]);
            this.m_PanelRows.Clear();
            string radius=FormatKilometres(row.Radius);
            this.AddRow("panel.radius",row.HasEstimatedRadius?SolarSystemStrings.Format("panel.estimated",radius):radius);
            if(row.AbsoluteMagnitude<90){this.AddRow("panel.magnitude",row.AbsoluteMagnitude.ToString("0.0#",CultureInfo.InvariantCulture));}
            double period=2*Math.PI/row.MeanMotion/86400;
            this.AddRow("panel.orbit",SolarSystemStrings.Format("panel.orbit.line",FormatDistance(row.SemiMajorAxis),row.Eccentricity.ToString("0.0000",CultureInfo.InvariantCulture),
                (row.Inclination*180/Math.PI).ToString("0.0",CultureInfo.InvariantCulture),FormatDays(period)));
            Double3 position=minor.HeliocentricPosition(minor.Selected,t);
            if(row.IsMoon){
                Double3 local=SolarMinorBodyTable.Position(row,t);
                string parent=row.Parent<SolarMinorBodyTable.MinorParentBase?SolarSystemStrings.BodyName((SolarBody)row.Parent):minor.Table[row.Parent-SolarMinorBodyTable.MinorParentBase].Name;
                this.AddRow("panel.distance.parent",FormatDistance(local.Length),parent);
            }else{
                this.AddRow("panel.distance.sun",FormatDistance(position.Length));
            }
            this.AddRow("panel.distance.camera",FormatDistance((position-SolarSystemMath.Read(this.m_Director.CameraController.Position)).Length));
            this.AddRow("panel.model",SolarSystemStrings.Get(row.IsMoon?"model.minorMoon":"model.minorBody"));
            this.AddRow("panel.error",SolarSystemStrings.Get(row.IsMoon?"panel.error.minorMoon":"panel.error.minorBody"));
        }

        private void AddRow(string labelId,string value,string labelArgument=null){
            VisualElement row=new VisualElement{pickingMode=PickingMode.Ignore};row.style.flexDirection=FlexDirection.Row;row.style.marginTop=2;
            Label label=Text(labelArgument!=null?SolarSystemStrings.Format(labelId,labelArgument):SolarSystemStrings.Get(labelId),12);
            label.style.width=120;label.style.color=new Color(0.62f,0.72f,0.78f);label.style.whiteSpace=WhiteSpace.Normal;
            Label text=Text(value,12);text.style.whiteSpace=WhiteSpace.Normal;text.style.flexShrink=1;text.style.width=224;
            row.Add(label);row.Add(text);this.m_PanelRows.Add(row);
        }

        private void UpdateTech(){
            bool show=this.m_Director.TechVisible;
#if UNITY_EDITOR
            if(!Application.isPlaying)show=this.m_EditTechVisible;
#endif
            this.m_Tech.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
            if(!show){return;}
            double distance;
#if UNITY_EDITOR
            if(!Application.isPlaying){
                var navigator=this.GetComponent<Omni.SolarSystem.Exploration.Ui.SolarCatalogRuntimeHost>()?.EditNavigator;
                if(navigator==null||this.m_Director.CameraPose==null||!navigator.TryPosition(SolarBody.Sun,out var sun)){this.m_Tech.style.display=DisplayStyle.None;return;}
                distance=SolarSystemMath.Difference(this.m_Director.CameraPose.LocalPosition,sun).Length;
            }else
#endif
            {distance=SolarSystemMath.Difference(this.m_Director.CameraController.Position,this.m_Director.Position(SolarBody.Sun)).Length;}
            // float32 のカメラ座標の刻み（太陽原点、半ユニット）: 2^(floor(log2 d) − 23) の半分。
            double spacing=distance>0?Math.Pow(2,Math.Floor(Math.Log(distance,2))-23):0;
            string brg=Omni.BatchRendering.RadialSceneBatchRendererService.BackendState.ToString()+" ("+Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount+")";
            this.m_TechText.text=SolarSystemStrings.Format("tech.float32",FormatDistance(spacing/2))+"\n"
                +SolarSystemStrings.Format("tech.logical","1.26e-29 m")+"\n"
                +SolarSystemStrings.Format("tech.sunDistance",FormatDistance(distance))+"\n"
                +SolarSystemStrings.Format("tech.brg",brg)+"\n"
                +SolarSystemStrings.Format("tech.frame",(this.m_SmoothedFrameSeconds*1000).ToString("0.0",CultureInfo.InvariantCulture));
        }

        private void LateUpdate(){
            if(this.m_LabelLayer==null){return;}
            if(this.m_Root?.panel==null){return;}
            if(this.m_Director==null||!this.m_Director.Started){
#if UNITY_EDITOR
                if(!Application.isPlaying&&this.m_Director!=null){this.UpdateEditGraphics();return;}
#endif
                if(this.m_LabelLayer!=null){this.m_LabelLayer.style.display=DisplayStyle.None;}return;
            }
            this.UpdatePointerOverUi();
            this.UpdateOrbits();
            bool show=this.m_Director.LabelsVisible&&!this.m_TourRecordingHidden;
            this.m_LabelLayer.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
            if(!show){return;}
            Camera camera=this.m_Director.RenderCamera;
            if(camera==null){this.m_LabelLayer.style.display=DisplayStyle.None;return;}
            SolarSystemLabelProjection.Project(this.m_Director.CameraController.Position,this.m_Director.CameraController.Rotation,
                camera.fieldOfView,camera.pixelWidth,camera.pixelHeight,this.m_Director,this.m_Placements);
            Rect pixelRect=camera.pixelRect;
            foreach(SolarBody body in SolarBodies.All){
                int i=(int)body;
                SolarSystemLabelPlacement placement=this.m_Placements[i];
                VisualElement marker=this.m_Markers[i];Label name=this.m_Names[i];
                if(!placement.Visible||!float.IsFinite(placement.X)||!float.IsFinite(placement.Y)||(SolarBodies.IsSatellite(body)&&!this.SatelliteLabelVisible(body))){marker.style.display=DisplayStyle.None;name.style.display=DisplayStyle.None;continue;}
                Vector2 screen=new Vector2(placement.X+pixelRect.x,placement.Y+(Screen.height-pixelRect.yMax));
                Vector2 panel=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,screen);
                bool large=placement.RadiusPixels>MarkerHideRadiusPixels;
                marker.style.display=large?DisplayStyle.None:DisplayStyle.Flex;
                marker.style.left=panel.x-5;marker.style.top=panel.y-5;
                name.style.display=DisplayStyle.Flex;
                float offset=large?Mathf.Min(placement.RadiusPixels,Screen.height)+8:9;
                name.style.left=panel.x+(large?-24:9);name.style.top=panel.y-(large?offset+16:offset+2);
            }
            this.UpdateMinorLabels(camera,pixelRect);
        }

#if UNITY_EDITOR
        /// <summary>シーン上の現在姿勢からラベルと軌道の編集プレビューを描く。</summary>
        private void UpdateEditGraphics(){
            var nav=this.GetComponent<Omni.SolarSystem.Exploration.Ui.SolarCatalogRuntimeHost>()?.EditNavigator;
            Camera camera=this.m_Director.RenderCamera;
            if(nav==null||!nav.HasAllBodies()||camera==null||this.m_Director.CameraPose==null){this.m_LabelLayer.style.display=DisplayStyle.None;this.m_OrbitLayer.style.display=DisplayStyle.None;return;}
            var position=this.m_Director.CameraPose.LocalPosition;var rotation=SolarSystemMath.UnityRotation(this.m_Director.CameraPose.LocalRotation);
            float width=camera.pixelWidth,height=camera.pixelHeight;if(width<=0||height<=0)return;
            Rect pixels=camera.pixelRect;
            this.m_LabelLayer.style.display=this.m_EditLabelsVisible&&!nav.CompareActive?DisplayStyle.Flex:DisplayStyle.None;
            if(this.m_EditLabelsVisible&&!nav.CompareActive){
                SolarSystemLabelProjection.Project(position,rotation,camera.fieldOfView,width,height,nav,this.m_Placements);
                foreach(SolarBody body in SolarBodies.All){
                    int i=(int)body;var placement=this.m_Placements[i];var marker=this.m_Markers[i];var name=this.m_Names[i];
                    bool visible=placement.Visible&&float.IsFinite(placement.X)&&float.IsFinite(placement.Y);
                    if(visible&&SolarBodies.IsSatellite(body)){
                        var owner=this.m_Placements[(int)SolarBodies.Parent(body)];
                        if(owner.Visible&&Vector2.Distance(new Vector2(placement.X,placement.Y),new Vector2(owner.X,owner.Y))<SatelliteLabelMinimumSeparationPixels)visible=false;
                    }
                    if(!visible){marker.style.display=DisplayStyle.None;name.style.display=DisplayStyle.None;continue;}
                    Vector2 screen=new Vector2(placement.X+pixels.x,placement.Y+(Screen.height-pixels.yMax));
                    Vector2 panel=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,screen);bool large=placement.RadiusPixels>MarkerHideRadiusPixels;
                    marker.style.display=large?DisplayStyle.None:DisplayStyle.Flex;marker.style.left=panel.x-5;marker.style.top=panel.y-5;
                    name.style.display=DisplayStyle.Flex;float offset=large?Mathf.Min(placement.RadiusPixels,Screen.height)+8:9;
                    name.style.left=panel.x+(large?-24:9);name.style.top=panel.y-(large?offset+16:offset+2);
                }
            }
            this.m_OrbitLayer.style.display=this.m_EditOrbitsVisible&&!nav.CompareActive?DisplayStyle.Flex:DisplayStyle.None;
            if(!this.m_EditOrbitsVisible||nav.CompareActive)return;
            double tt=SolarTime.UtcToTtSeconds(SolarSystemShots.DefaultEpochUtc);
            foreach(SolarBody body in SolarBodies.All){
                var line=this.m_OrbitLines[(int)body];if(body==SolarBody.Sun){line.Clear();continue;}
                SolarBody center=SolarBodies.IsSatellite(body)?SolarBodies.Parent(body):SolarBody.Sun;var orbit=SolarSystemEphemeris.Orbit(body,tt);
                if(SolarBodies.IsSatellite(body)){
                    double d=SolarSystemMath.Difference(nav.Position(center),position).Length;
                    double radiusPixels=orbit.SemiMajorAxis/Math.Max(d,1)/Math.Tan(camera.fieldOfView*Math.PI/360.0)*height*.5;
                    if(!(radiusPixels>=SatelliteOrbitMinimumRadiusPixels)){line.Clear();continue;}
                }
                SolarSystemOrbitProjection.Project(position,rotation,camera.fieldOfView,width,height,nav,nav.Position(center),orbit,line);
            }
            Vector2 origin=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixels.x,Screen.height-pixels.yMax));
            Vector2 unit=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixels.x+1000,Screen.height-pixels.yMax+1000))-origin;
            this.m_PixelToPanelScale=unit/1000f;this.m_PixelToPanelOrigin=origin;this.m_OrbitLayer.MarkDirtyRepaint();
        }
#endif

        /// <summary>名前を出す小天体のラベル（惑星の名前より控えめな色）。画面の外・カメラの後ろ・大きさ比較の間は出しません。</summary>
        private void UpdateMinorLabels(Camera camera,Rect pixelRect){
            SolarMinorBodySystem minor=this.m_Director.MinorBodies;
            bool available=minor!=null&&minor.Table!=null&&!this.m_Director.CompareActive&&this.m_Director.MinorBodiesVisible;
            if(available&&!this.m_MinorRowsResolved){
                for(int i=0;i<MinorLabelEntries.Length;i++){this.m_MinorRows[i]=minor.Find(MinorLabelEntries[i].name);}
                this.m_MinorRowsResolved=true;
            }
            for(int i=0;i<MinorLabelEntries.Length;i++){
                VisualElement marker=this.m_MinorMarkers[i];Label label=this.m_MinorNames[i];
                bool shown=false;
                if(available&&this.m_MinorRows[i]>=0&&minor.TryScreenPoint(this.m_MinorRows[i],this.m_Director.CameraController.Position,this.m_Director.CameraController.Rotation,
                    camera.fieldOfView,camera.pixelWidth,camera.pixelHeight,out double x,out double y)){
                    Vector2 screen=new Vector2((float)x+pixelRect.x,(float)y+(Screen.height-pixelRect.yMax));
                    Vector2 panel=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,screen);
                    marker.style.left=panel.x-3;marker.style.top=panel.y-3;
                    label.style.left=panel.x+7;label.style.top=panel.y-9;
                    shown=true;
                }
                marker.style.display=shown?DisplayStyle.Flex:DisplayStyle.None;label.style.display=shown?DisplayStyle.Flex:DisplayStyle.None;
            }
        }

        /// <summary>ポインタが UI（パネル・ボタン）の上にあるかを Director へ伝えます（視点操作・クリック・ホイールを止める）。</summary>
        public void UpdatePointerOverUi(){
            if(this.m_Director==null){return;}
            if(!this.isActiveAndEnabled||this.m_Renderer==null||!this.m_Renderer.enabled||this.m_Root?.panel==null){this.m_Director.PointerOverUi=false;return;}
            Mouse mouse=Mouse.current;
            if(mouse==null){this.m_Director.PointerOverUi=false;return;}
            Vector2 position=mouse.position.ReadValue();
            Vector2 panelPosition=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(position.x,Screen.height-position.y));
            VisualElement picked=this.m_Root.panel.Pick(panelPosition);
            this.m_Director.PointerOverUi=!this.m_Director.UiHidden&&!this.m_TourRecordingHidden&&picked!=null&&picked!=this.m_Root;
        }

        /// <summary>
        /// 衛星のラベルとマーカーは、親から <see cref="SatelliteLabelMinimumSeparationPixels"/> 以上離れたとき、
        /// または惑星系（親・その衛星）を追従・移動しているときだけ出します。
        /// </summary>
        private bool SatelliteLabelVisible(SolarBody body){
            SolarBody parent=SolarBodies.Parent(body);
            SolarSystemCameraController camera=this.m_Director.CameraController;
            if(camera.CurrentMode!=SolarSystemCameraController.Mode.Free){
                SolarBody target=camera.Target;
                if(target==parent||target==body||(SolarBodies.IsSatellite(target)&&SolarBodies.Parent(target)==parent)){return true;}
            }
            SolarSystemLabelPlacement child=this.m_Placements[(int)body],owner=this.m_Placements[(int)parent];
            if(!owner.Visible){return true;}
            return Mathf.Sqrt((child.X-owner.X)*(child.X-owner.X)+(child.Y-owner.Y)*(child.Y-owner.Y))>=SatelliteLabelMinimumSeparationPixels;
        }

        private void UpdateOrbits(){
            bool show=this.m_Director.OrbitsVisible&&!this.m_Director.CompareActive&&!this.m_TourRecordingHidden;
            this.m_OrbitLayer.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
            Camera camera=this.m_Director.RenderCamera;
            if(!show||camera==null){return;}
            double tt=this.m_Director.Clock.TtSeconds;
            foreach(SolarBody body in SolarBodies.All){
                List<Vector2> line=this.m_OrbitLines[(int)body];
                if(body==SolarBody.Sun){line.Clear();continue;}
                SolarBody center=SolarBodies.IsSatellite(body)?SolarBodies.Parent(body):SolarBody.Sun;
                OrbitEllipse orbit=SolarSystemEphemeris.Orbit(body,tt);
                if(SolarBodies.IsSatellite(body)){
                    // 軌道の見かけの半径が小さいと親の円板の中に潰れるので描かない。
                    double distanceToParent=SolarSystemMath.Difference(this.m_Director.Position(center),this.m_Director.CameraController.Position).Length;
                    double tanHalf=Math.Tan(camera.fieldOfView*Math.PI/360.0);
                    double radiusPixels=orbit.SemiMajorAxis/Math.Max(distanceToParent,1)/tanHalf*camera.pixelHeight*0.5;
                    if(!(radiusPixels>=SatelliteOrbitMinimumRadiusPixels)){line.Clear();continue;}
                }
                SolarSystemOrbitProjection.Project(this.m_Director.CameraController.Position,this.m_Director.CameraController.Rotation,
                    camera.fieldOfView,camera.pixelWidth,camera.pixelHeight,this.m_Director,this.m_Director.Position(center),orbit,line);
            }
            // 画素 → パネル座標はアフィンなので、2 点の変換から係数を求めて全点に使います。
            Rect pixelRect=camera.pixelRect;
            Vector2 origin=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixelRect.x,Screen.height-pixelRect.yMax));
            Vector2 unit=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixelRect.x+1000,Screen.height-pixelRect.yMax+1000))-origin;
            this.m_PixelToPanelScale=unit/1000f;this.m_PixelToPanelOrigin=origin;
            this.m_OrbitLayer.MarkDirtyRepaint();
        }

        private Vector2 m_PixelToPanelScale=Vector2.one,m_PixelToPanelOrigin;

        private void DrawOrbits(MeshGenerationContext context){
            Painter2D painter=context.painter2D;
            painter.lineWidth=1.2f;painter.lineJoin=LineJoin.Round;
            foreach(SolarBody body in SolarBodies.All){
                List<Vector2> line=this.m_OrbitLines[(int)body];
                if(line==null||line.Count<2){continue;}
                painter.strokeColor=SolarBodies.IsSatellite(body)?MoonOrbitColor:OrbitColor;
                painter.BeginPath();
                bool open=false;
                foreach(Vector2 point in line){
                    if(float.IsNaN(point.x)){open=false;continue;}
                    Vector2 panel=this.m_PixelToPanelOrigin+Vector2.Scale(point,this.m_PixelToPanelScale);
                    if(open){painter.LineTo(panel);}else{painter.MoveTo(panel);open=true;}
                }
                painter.Stroke();
            }
        }

        /// <summary>
        /// 主なボタンの中心の位置（Game の描画領域の左上を原点とする画素）。実入力の検証（Tools/Invoke-SolarSystemEditorInput.ps1）が、
        /// 状態で変わるボタンの行の位置を知るために使います。形式: "screen=<幅>x<高さ> <名前>=<x>,<y> ..."。まだ配置されていないボタンは出しません。
        /// </summary>
        public string DescribeButtons(){
            Camera camera=this.m_Director!=null?this.m_Director.RenderCamera:null;
            if(this.m_Root==null||this.m_Root.panel==null||camera==null){return "";}
            Rect pixelRect=camera.pixelRect;
            Vector2 origin=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixelRect.x,Screen.height-pixelRect.yMax));
            Vector2 unit=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixelRect.x+1000,Screen.height-pixelRect.yMax+1000))-origin;
            Vector2 scale=unit/1000f;
            var text=new System.Text.StringBuilder(FormattableString.Invariant($"screen={Screen.width}x{Screen.height}"));
            text.Append(FormattableString.Invariant($" hudRoot={this.m_Root.layout.width:0}x{this.m_Root.layout.height:0} clockFont={this.m_Time.resolvedStyle.fontSize:0} footerHeight={this.m_Bottom.layout.height:0}"));
            Button sample=this.m_BodyButtons[(int)SolarBody.Earth];
            if(sample!=null){text.Append(FormattableString.Invariant($" planetFont={sample.resolvedStyle.fontSize:0} planetButton={sample.layout.width:0}x{sample.layout.height:0}"));}
            var entries=new List<KeyValuePair<string,Button>>(this.m_NamedButtons);
            entries.Add(new KeyValuePair<string,Button>("mars",this.m_BodyButtons[(int)SolarBody.Mars]));
            entries.Add(new KeyValuePair<string,Button>("earth",this.m_BodyButtons[(int)SolarBody.Earth]));
            foreach(KeyValuePair<string,Button> entry in entries){
                Button button=entry.Value;
                if(button==null||float.IsNaN(button.worldBound.center.x)||button.worldBound.width<=0){continue;}
                Vector2 center=button.worldBound.center;
                text.Append(FormattableString.Invariant($" {entry.Key}={(center.x-origin.x)/scale.x:0},{(center.y-origin.y)/scale.y:0}"));
            }
            return text.ToString();
        }

        /// <summary>計測の線と結果。天体の位置・カメラは毎フレーム動くので、線は毎フレーム投影し直します。</summary>
        private void UpdateMeasure(){
            if(this.m_MeasurePanel==null){return;}
            bool active=this.m_Director.MeasureActive;
            this.m_MeasurePanel.style.display=active?DisplayStyle.Flex:DisplayStyle.None;
            this.m_MeasureLine=false;
            if(active){
                this.m_MeasureTitle.text=SolarSystemStrings.Get("measure.title");
                SolarBody? a=this.m_Director.MeasureA,b=this.m_Director.MeasureB;
                string text;
                if(!a.HasValue){text=SolarSystemStrings.Get("measure.pickFirst");}
                else if(!b.HasValue){text=SolarSystemStrings.BodyName(a.Value)+"\n"+SolarSystemStrings.Get("measure.pickSecond");}
                else{
                    SolarMeasurement m=SolarSystemMeasure.Compute(this.m_Director,a.Value,b.Value);
                    text=SolarSystemStrings.Format("measure.between",SolarSystemStrings.BodyName(a.Value),SolarSystemStrings.BodyName(b.Value))+"\n"
                        +SolarSystemStrings.Get("measure.center")+"  "+FormatMeasureDistance(m.CenterDistanceMeters)+"\n"
                        +SolarSystemStrings.Get("measure.surface")+"  "+FormatMeasureDistance(m.SurfaceDistanceMeters)+"\n"
                        +SolarSystemStrings.Get("measure.light")+"  "+FormatLightTime(m.LightSeconds);
                    Camera camera=this.m_Director.RenderCamera;
                    if(camera!=null&&SolarSystemMeasure.ProjectSegment(this.m_Director.CameraController.Position,this.m_Director.CameraController.Rotation,
                        camera.fieldOfView,camera.pixelWidth,camera.pixelHeight,this.m_Director,a.Value,b.Value,out Vector2 start,out Vector2 end)){
                        Rect pixelRect=camera.pixelRect;
                        Vector2 origin=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixelRect.x,Screen.height-pixelRect.yMax));
                        Vector2 unit=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixelRect.x+1000,Screen.height-pixelRect.yMax+1000))-origin;
                        Vector2 scale=unit/1000f;
                        this.m_MeasureStart=origin+Vector2.Scale(start,scale);this.m_MeasureEnd=origin+Vector2.Scale(end,scale);
                        this.m_MeasureLine=true;
                    }
                }
                this.m_MeasureText.text=text+"\n"+SolarSystemStrings.Get("measure.exit");
            }
            this.m_MeasureLayer.MarkDirtyRepaint();
        }

        private void DrawMeasure(MeshGenerationContext context){
            if(!this.m_MeasureLine){return;}
            Painter2D painter=context.painter2D;
            painter.lineWidth=2f;painter.lineCap=LineCap.Round;painter.strokeColor=MeasureColor;
            painter.BeginPath();painter.MoveTo(this.m_MeasureStart);painter.LineTo(this.m_MeasureEnd);painter.Stroke();
            // 両端の目印（小さな円）。
            foreach(Vector2 end in new[]{this.m_MeasureStart,this.m_MeasureEnd}){
                painter.BeginPath();painter.Arc(end,5f,0f,360f);painter.Stroke();
            }
        }

        /// <summary>計測の距離: km（桁区切り）、0.01 au 以上は au も添える。</summary>
        public static string FormatMeasureDistance(double meters){
            if(double.IsNaN(meters)||double.IsInfinity(meters)){return "--";}
            string km=(meters/1000).ToString("#,0",CultureInfo.InvariantCulture)+" km";
            if(Math.Abs(meters)>=0.01*PlanetEphemeris.AstronomicalUnitMeters){km+="  ("+(meters/PlanetEphemeris.AstronomicalUnitMeters).ToString("0.0000",CultureInfo.InvariantCulture)+" au)";}
            return km;
        }

        /// <summary>光の到達時間（ミリ秒・秒・分・時間・日）を文言表の単位で表します。</summary>
        public static string FormatLightTime(double seconds)=>SolarSystemMeasure.FormatLightTime(seconds,unit=>{
            string id="unit.light"+unit;
            // 数値を含む書式の {0} を除いた単位だけを取り出す。
            return SolarSystemStrings.Get(id).Replace("{0}","").Trim();
        });

        public static string FormatDistance(double meters){
            if(double.IsNaN(meters)||double.IsInfinity(meters)){return "--";}
            double absolute=Math.Abs(meters);
            if(absolute>=0.1*PlanetEphemeris.AstronomicalUnitMeters){return (meters/PlanetEphemeris.AstronomicalUnitMeters).ToString("0.000",CultureInfo.InvariantCulture)+" au";}
            if(absolute>=1e6){return (meters/1000).ToString("#,0",CultureInfo.InvariantCulture)+" km";}
            if(absolute>=1000){return (meters/1000).ToString("0.0",CultureInfo.InvariantCulture)+" km";}
            return meters.ToString("0",CultureInfo.InvariantCulture)+" m";
        }

        public static string FormatKilometres(double meters)=>(meters/1000).ToString("#,0.#",CultureInfo.InvariantCulture)+" km";

        /// <summary>日数を、1 日未満は時間、1 年以上は年で表します。</summary>
        public static string FormatDays(double days){
            if(double.IsNaN(days)||double.IsInfinity(days)){return "--";}
            if(days<1){return (days*24).ToString("0.00",CultureInfo.InvariantCulture)+" h";}
            if(days>=730){return (days/365.25).ToString("0.00",CultureInfo.InvariantCulture)+" yr";}
            return SolarSystemStrings.Format("unit.day",days.ToString("0.00",CultureInfo.InvariantCulture));
        }
    }
}
