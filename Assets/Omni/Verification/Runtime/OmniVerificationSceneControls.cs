using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace Omni.Verification
{
    /// <summary>
    /// Functions検証Sceneの主Cameraへ付ける共通操作です。Play中は画面左端のパネルから、
    /// 対数（Radial）／標準描画の切替、物体の往復、MotionVectorsの表示、検証一覧への復帰を行います。
    /// Edit ModeではScene ViewのOverlayとInspectorが同じ <see cref="SetRadialEnabled"/> を使います。
    /// Sceneの説明文と比較列の見出しもここが持ち、Play中はパネルと画面上に、Edit ModeではScene Viewに出します
    /// （3D文字の資産を使わないため）。
    /// </summary>
    /// <remarks>
    /// MotionVectorsの表示はURPのRendering Debugger（<see cref="DebugFullScreenMode.MotionVector"/>）を
    /// 画面全体へ出します。URPはこの表示だけではMotionVectorsを作らないため、表示中はこのCameraへ
    /// Motion入力を要求する空のPassを積みます。Rendering DebuggerはEditorと開発ビルドにだけあります。
    /// </remarks>
    [AddComponentMenu("Omni/Verification/Verification Scene Controls")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class OmniVerificationSceneControls : MonoBehaviour
    {
        internal const string PanelName = "omni-verification-scene-controls";
        internal const string RadialButtonName = "omni-verification-radial";
        internal const string MotionButtonName = "omni-verification-motion";
        internal const string MotionVectorsButtonName = "omni-verification-motion-vectors";
        internal const string BackButtonName = "omni-verification-back";
        internal const string DescriptionLabelName = "omni-verification-description";
        internal const string ColumnLabelClassName = "omni-verification-column-label";
        internal const string BodyName = "omni-verification-body";
        internal const string CollapseButtonName = "omni-verification-collapse";
        internal const string RestoreButtonName = "omni-verification-restore";
        internal const string MotionVectorsLegendName = "omni-verification-motion-vectors-legend";

        /// <summary>パネルの幅です（1280x720基準の座標）。検証の対象を隠さないよう細い1列にします。</summary>
        public const float PanelWidth = 440f;

        /// <summary>列見出しを基準の物体から上へ離す距離（m）です。</summary>
        public const float ColumnLabelHeight = 1.6f;

        /// <summary>比較する列の見出しです。基準の物体の上に表示します。</summary>
        [System.Serializable]
        public struct ColumnLabel
        {
            [Tooltip("見出しの文字です。")]
            public string text;

            [Tooltip("見出しを出す位置の基準にする物体です。")]
            public Transform anchor;

            public ColumnLabel(string text, Transform anchor)
            {
                this.text = text;
                this.anchor = anchor;
            }
        }

        /// <summary>Editorの生成器がパネルへ設定する、Omni同梱のRuntimeテーマです。</summary>
        public static readonly string DefaultThemePath = OmniProductPaths.Combine("Runtime/UI/UnityDefaultRuntimeTheme.tss");

        [Tooltip("対数／標準を切り替えるRadialCameraです。空なら同じGameObjectのものを使います。")]
        [SerializeField]
        private RadialCamera m_RadialCamera;

        [Tooltip("「Motion」で往復させる対象です。空ならSceneから探します。")]
        [SerializeField]
        private OmniVerificationMotion m_Motion;

        [Tooltip("パネルのUI Toolkitテーマです。")]
        [SerializeField]
        private ThemeStyleSheet m_Theme;

        [Tooltip("他のUI Toolkit画面より手前に表示するための並び順です。")]
        [SerializeField]
        private int m_SortingOrder = 1001;

        [Tooltip("このSceneで何を確かめるかの説明です。")]
        [SerializeField, TextArea]
        private string m_Description = string.Empty;

        [Tooltip("比較する列の見出しです。")]
        [SerializeField]
        private ColumnLabel[] m_ColumnLabels = System.Array.Empty<ColumnLabel>();

        private static string s_ReturnScenePath;
        private static OmniVerificationSceneControls s_Active;

        /// <summary>パネルを作ったときに呼ばれます（描画回帰の欄を足すため）。</summary>
        public static event System.Action<OmniVerificationSceneControls> PanelCreated;

        /// <summary>Play中にパネルを出している共通操作です。無ければnullです。</summary>
        public static OmniVerificationSceneControls Active => s_Active != null && s_Active.m_Body != null ? s_Active : null;

        private VisualElement m_Panel;
        private ScrollView m_Body;
        private Button m_CollapseButton;
        private Button m_RestoreButton;
        private Label m_MotionVectorsLegend;
        private bool m_Collapsed;

        private GameObject m_UiObject;
        private PanelSettings m_PanelSettings;
        private Button m_RadialButton;
        private Button m_MotionButton;
        private Button m_MotionVectorsButton;
        private MotionInputPass m_MotionInputPass;
        private bool m_ShowingMotionVectors;
        private DebugFullScreenMode m_PreviousFullScreenMode;
        private int m_PreviousFullScreenPercent;
        private readonly List<Label> m_ColumnElements = new List<Label>();

        /// <summary>
        /// 検証一覧から開いたときに戻り先となるScene pathです。一覧を経由しないPlayでは空です。
        /// </summary>
        public static string ReturnScenePath
        {
            get => s_ReturnScenePath;
            set => s_ReturnScenePath = value;
        }

        /// <summary>切替対象のRadialCameraです。無ければnullです。</summary>
        public RadialCamera RadialCamera
        {
            get
            {
                if (this.m_RadialCamera == null)
                {
                    this.m_RadialCamera = this.GetComponent<RadialCamera>();
                }

                return this.m_RadialCamera;
            }
        }

        /// <summary>往復させる対象です。無ければnullです。</summary>
        public OmniVerificationMotion Motion
        {
            get
            {
                if (this.m_Motion == null)
                {
                    this.m_Motion = FindAnyObjectByType<OmniVerificationMotion>();
                }

                return this.m_Motion;
            }
        }

        /// <summary>対数描画が有効ならtrueです。</summary>
        public bool RadialEnabled
        {
            get
            {
                RadialCamera radialCamera = this.RadialCamera;
                return radialCamera != null && radialCamera.enabled;
            }
        }

        /// <summary>MotionVectorsを表示中ならtrueです。</summary>
        public bool ShowingMotionVectors => this.m_ShowingMotionVectors;

        /// <summary>このSceneで何を確かめるかの説明です。</summary>
        public string Description => this.m_Description;

        /// <summary>比較する列の見出しです。</summary>
        public IReadOnlyList<ColumnLabel> ColumnLabels => this.m_ColumnLabels;

        /// <summary>説明文と列見出しを設定します。表示中のパネルには次にパネルを作るときに反映します。</summary>
        public void ConfigureLabels(string description, ColumnLabel[] columns)
        {
            this.m_Description = description ?? string.Empty;
            this.m_ColumnLabels = columns ?? System.Array.Empty<ColumnLabel>();
        }

        /// <summary>列見出しを出すワールド位置です。基準の物体の上です。</summary>
        public static Vector3 ColumnLabelPosition(ColumnLabel column)
        {
            return column.anchor.position + Vector3.up * ColumnLabelHeight;
        }

        /// <summary>
        /// MotionVectorsを表示できる環境ならtrueです。URPのRendering DebuggerはEditorと開発ビルドにだけあります。
        /// </summary>
        public static bool MotionVectorsDisplayAvailable => Debug.isDebugBuild;

        /// <summary>
        /// 主Cameraへ自由飛行と共通操作を付け、同じCameraのRadialCameraと往復対象を配線します。
        /// 既存のComponentは再利用し、Inspectorで変えた値を上書きしません（参照だけを揃えます）。
        /// </summary>
        public static OmniVerificationSceneControls Install(Camera camera, OmniVerificationMotion motion, ThemeStyleSheet theme)
        {
            if (camera == null)
            {
                return null;
            }

            OmniVerificationFlyCamera.GetOrAdd(camera);
            if (!camera.TryGetComponent(out OmniVerificationSceneControls controls))
            {
                controls = camera.gameObject.AddComponent<OmniVerificationSceneControls>();
            }

            controls.Configure(camera.GetComponent<RadialCamera>(), motion, theme);
            return controls;
        }

        /// <summary>生成器が参照を設定します。</summary>
        public void Configure(RadialCamera radialCamera, OmniVerificationMotion motion, ThemeStyleSheet theme)
        {
            this.m_RadialCamera = radialCamera;
            this.m_Motion = motion;
            if (theme != null)
            {
                this.m_Theme = theme;
            }
        }

        /// <summary>対数描画（true）と標準描画（false）を切り替えます。RadialCameraが無ければfalseを返します。</summary>
        public bool SetRadialEnabled(bool enabled)
        {
            RadialCamera radialCamera = this.RadialCamera;
            if (radialCamera == null)
            {
                this.UpdateButtons();
                return false;
            }

            radialCamera.enabled = enabled;
            this.UpdateButtons();
            return true;
        }

        /// <summary>往復を開始または停止します。Play中で対象があるときだけ動きます。</summary>
        public bool SetMotionPlaying(bool playing)
        {
            OmniVerificationMotion motion = this.Motion;
            if (motion == null || !motion.HasTargets)
            {
                this.UpdateButtons();
                return false;
            }

            motion.SetPlaying(playing);
            this.UpdateButtons();
            return motion.Playing == playing;
        }

        /// <summary>MotionVectorsの画面全体表示を切り替えます。表示できない環境ではfalseを返します。</summary>
        public bool SetMotionVectorsVisible(bool visible)
        {
            if (visible == this.m_ShowingMotionVectors)
            {
                return true;
            }

            if (visible && !MotionVectorsDisplayAvailable)
            {
                this.UpdateButtons();
                return false;
            }

            DebugDisplaySettingsRendering rendering = UniversalRenderPipelineDebugDisplaySettings.Instance.renderingSettings;
            if (visible)
            {
                this.m_PreviousFullScreenMode = rendering.fullScreenDebugMode;
                this.m_PreviousFullScreenPercent = rendering.fullScreenDebugModeOutputSizeScreenPercent;
                rendering.fullScreenDebugMode = DebugFullScreenMode.MotionVector;
                rendering.fullScreenDebugModeOutputSizeScreenPercent = 100;
                this.m_MotionInputPass ??= new MotionInputPass();
                RenderPipelineManager.beginCameraRendering += this.OnBeginCameraRendering;
            }
            else
            {
                RenderPipelineManager.beginCameraRendering -= this.OnBeginCameraRendering;
                rendering.fullScreenDebugMode = this.m_PreviousFullScreenMode;
                rendering.fullScreenDebugModeOutputSizeScreenPercent = this.m_PreviousFullScreenPercent;
            }

            this.m_ShowingMotionVectors = visible;
            this.UpdateButtons();
            return true;
        }

        /// <summary>検証一覧のSceneへ戻ります。一覧を経由していなければfalseを返します。</summary>
        public bool ReturnToList()
        {
            if (string.IsNullOrEmpty(s_ReturnScenePath))
            {
                return false;
            }

            FunctionsVerificationLauncher.LoadScene(s_ReturnScenePath);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_ReturnScenePath = null;
            s_Active = null;
            PanelCreated = null;
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                this.CreatePanel();
            }
        }

        private void OnDisable()
        {
            this.SetMotionVectorsVisible(false);
            this.DestroyPanel();
        }

        private void LateUpdate()
        {
            if (this.m_ColumnElements.Count == 0)
            {
                return;
            }

            Camera camera = this.GetComponent<Camera>();
            IPanel panel = this.m_ColumnElements[0].panel;
            if (camera == null || panel == null)
            {
                return;
            }

            // 見出しは物体のTransform位置（Radialの写像前）から置きます。Radial表示では物体が少し
            // ずれて見えることがありますが、列の見出しとしては十分です。
            for (int index = 0; index < this.m_ColumnElements.Count; index++)
            {
                Label element = this.m_ColumnElements[index];
                ColumnLabel column = this.m_ColumnLabels[index];
                if (column.anchor == null)
                {
                    element.style.display = DisplayStyle.None;
                    continue;
                }

                Vector3 screen = camera.WorldToScreenPoint(ColumnLabelPosition(column));
                if (screen.z <= 0f)
                {
                    element.style.display = DisplayStyle.None;
                    continue;
                }

                Vector2 position = RuntimePanelUtils.ScreenToPanel(
                    panel, new Vector2(screen.x, Screen.height - screen.y));
                element.style.display = DisplayStyle.Flex;
                element.style.left = position.x - element.resolvedStyle.width * 0.5f;
                element.style.top = position.y - element.resolvedStyle.height;
            }
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera.gameObject != this.gameObject)
            {
                return;
            }

            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            if (data != null && data.scriptableRenderer != null)
            {
                data.scriptableRenderer.EnqueuePass(this.m_MotionInputPass);
            }
        }

        private void CreatePanel()
        {
            this.DestroyPanel();
            this.m_PanelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            this.m_PanelSettings.name = "Omni Verification Scene Controls Panel";
            this.m_PanelSettings.hideFlags = HideFlags.DontSave;
            this.m_PanelSettings.themeStyleSheet = this.m_Theme;
            this.m_PanelSettings.sortingOrder = this.m_SortingOrder;
            // 描画回帰パネルと同じ基準（1280x720）で画面の大きさに合わせて拡大し、大きな画面でも文字が小さくならないようにする。
            this.m_PanelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            this.m_PanelSettings.referenceResolution = new Vector2Int(1280, 720);

            this.m_UiObject = new GameObject("Omni Verification Scene Controls UI")
            {
                hideFlags = HideFlags.DontSave
            };
            this.m_UiObject.transform.SetParent(this.transform, false);
            UIDocument document = this.m_UiObject.AddComponent<UIDocument>();
            document.panelSettings = this.m_PanelSettings;
            VisualElement root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;

            // 検証の対象を隠さないよう、パネルは左端の縦1列にまとめる（描画回帰の欄もここへ入る）。
            // 上下いっぱいの枠は透明で、入力を素通しする。中身が入らなければ縦にスクロールする。
            VisualElement panel = new VisualElement
            {
                name = PanelName,
                pickingMode = PickingMode.Ignore
            };
            panel.style.position = Position.Absolute;
            panel.style.left = OmniVerificationUiVisibility.Margin;
            panel.style.top = OmniVerificationUiVisibility.Margin;
            panel.style.bottom = OmniVerificationUiVisibility.Margin;
            panel.style.width = PanelWidth;
            panel.style.flexDirection = FlexDirection.Column;
            root.Add(panel);
            this.m_Panel = panel;

            VisualElement header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.flexShrink = 0f;
            header.style.backgroundColor = OmniVerificationUiText.PanelColor;
            panel.Add(header);

            Label title = new Label(this.gameObject.scene.name);
            title.style.flexGrow = 1f;
            title.style.flexShrink = 1f;
            title.style.color = OmniVerificationUiText.TextColor;
            title.style.paddingLeft = 8;
            title.style.paddingRight = 8;
            title.style.paddingTop = 8;
            title.style.paddingBottom = 8;
            title.style.fontSize = OmniVerificationUiText.TitleFontSize;
            title.style.whiteSpace = WhiteSpace.Normal;
            title.style.unityTextAlign = TextAnchor.MiddleLeft;
            title.style.minHeight = OmniVerificationUiText.TitleFontSize + 18;
            header.Add(title);
            // Sceneの説明は常時は出さず、見出しにマウスを乗せたときに出す。
            OmniVerificationUiText.AttachHelp(title, string.IsNullOrEmpty(this.m_Description)
                ? OmniVerificationUiText.HideHint
                : this.m_Description + "\n\n" + OmniVerificationUiText.HideHint);

            this.m_CollapseButton = CreateButton(CollapseButtonName, () => this.SetCollapsed(!this.m_Collapsed));
            this.m_CollapseButton.style.marginTop = 0;
            this.m_CollapseButton.style.marginLeft = 4;
            this.m_CollapseButton.style.paddingLeft = 10;
            this.m_CollapseButton.style.paddingRight = 10;
            OmniVerificationUiText.AttachHelp(this.m_CollapseButton, OmniVerificationUiText.CollapseHelp);
            header.Add(this.m_CollapseButton);

            ScrollView body = new ScrollView(ScrollViewMode.Vertical)
            {
                name = BodyName
            };
            body.style.flexShrink = 1f;
            body.style.backgroundColor = OmniVerificationUiText.PanelColor;
            body.style.paddingLeft = 6;
            body.style.paddingRight = 6;
            body.style.paddingBottom = 6;
            panel.Add(body);
            this.m_Body = body;

            foreach (ColumnLabel column in this.m_ColumnLabels)
            {
                Label element = new Label(column.text);
                element.AddToClassList(ColumnLabelClassName);
                element.pickingMode = PickingMode.Ignore;
                element.style.position = Position.Absolute;
                element.style.color = Color.white;
                element.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.7f);
                element.style.paddingLeft = 6;
                element.style.paddingRight = 6;
                element.style.fontSize = OmniVerificationUiText.BaseFontSize;
                element.style.display = DisplayStyle.None;
                root.Add(element);
                this.m_ColumnElements.Add(element);
            }

            this.m_RadialButton = CreateButton(RadialButtonName, () => this.SetRadialEnabled(!this.RadialEnabled));
            OmniVerificationUiText.AttachHelp(this.m_RadialButton, OmniVerificationUiText.RadialHelp);
            body.Add(this.m_RadialButton);
            this.m_MotionButton = CreateButton(MotionButtonName, () => this.SetMotionPlaying(this.Motion == null || !this.Motion.Playing));
            OmniVerificationUiText.AttachHelp(this.m_MotionButton, OmniVerificationUiText.MotionHelp);
            body.Add(this.m_MotionButton);
            this.m_MotionVectorsButton = CreateButton(MotionVectorsButtonName, () => this.SetMotionVectorsVisible(!this.m_ShowingMotionVectors));
            OmniVerificationUiText.AttachHelp(this.m_MotionVectorsButton, OmniVerificationUiText.MotionVectorsHelp);
            body.Add(this.m_MotionVectorsButton);
            // 全面が黄色になるのは「動きが無い」正常な表示なので、表示中は色の意味を出す。
            this.m_MotionVectorsLegend = OmniVerificationUiText.CreateHelpLabel(OmniVerificationUiText.MotionVectorsLegend);
            this.m_MotionVectorsLegend.name = MotionVectorsLegendName;
            this.m_MotionVectorsLegend.style.marginTop = 4;
            body.Add(this.m_MotionVectorsLegend);
            if (!string.IsNullOrEmpty(s_ReturnScenePath))
            {
                Button back = CreateButton(BackButtonName, () => this.ReturnToList());
                back.text = OmniVerificationUiText.Tr("Back to List", "一覧へ戻る");
                OmniVerificationUiText.AttachHelp(back, OmniVerificationUiText.BackHelp);
                body.Add(back);
            }

            // Hキーや畳むボタンで隠したときに、もう一度出すための小さなボタン。
            this.m_RestoreButton = CreateButton(RestoreButtonName, () =>
            {
                OmniVerificationUiVisibility.SetHidden(false);
                this.SetCollapsed(false);
            });
            this.m_RestoreButton.text = OmniVerificationUiText.RestoreButton;
            this.m_RestoreButton.style.position = Position.Absolute;
            this.m_RestoreButton.style.left = OmniVerificationUiVisibility.Margin;
            this.m_RestoreButton.style.top = OmniVerificationUiVisibility.Margin;
            this.m_RestoreButton.style.marginTop = 0;
            OmniVerificationUiText.AttachHelp(this.m_RestoreButton, OmniVerificationUiText.RestoreHelp);
            root.Add(this.m_RestoreButton);

            OmniVerificationUiVisibility.Changed -= this.ApplyVisibility;
            OmniVerificationUiVisibility.Changed += this.ApplyVisibility;
            this.ApplyVisibility();
            this.UpdateButtons();
            s_Active = this;
            PanelCreated?.Invoke(this);
        }

        /// <summary>
        /// このパネルの本体へ欄を足して返します（描画回帰の操作など）。同じ1つのパネルに入るので、
        /// ドロップダウンの一覧が別のパネルの下に隠れることがありません。パネルが無ければnullです。
        /// </summary>
        public VisualElement AddSection()
        {
            if (this.m_Body == null)
            {
                return null;
            }

            var section = new VisualElement();
            section.style.marginTop = 10;
            section.style.paddingTop = 8;
            section.style.borderTopWidth = 1;
            section.style.borderTopColor = OmniVerificationUiText.BorderColor;
            this.m_Body.Add(section);
            return section;
        }

        /// <summary>パネルの本体を畳む（true）か開く（false）かを設定します。</summary>
        public void SetCollapsed(bool collapsed)
        {
            this.m_Collapsed = collapsed;
            this.ApplyVisibility();
        }

        private void ApplyVisibility()
        {
            bool hidden = OmniVerificationUiVisibility.Hidden;
            if (hidden || this.m_Collapsed)
            {
                // 隠した後に、開いていたドロップダウンの一覧やホバーの説明だけが残らないようにする。
                OmniVerificationUiText.ClosePopups(this.m_Panel);
            }

            if (this.m_Panel != null)
            {
                this.m_Panel.style.display = hidden || this.m_Collapsed ? DisplayStyle.None : DisplayStyle.Flex;
            }

            if (this.m_RestoreButton != null)
            {
                this.m_RestoreButton.style.display = hidden || this.m_Collapsed ? DisplayStyle.Flex : DisplayStyle.None;
            }

            foreach (Label element in this.m_ColumnElements)
            {
                element.visible = !hidden;
            }

            if (this.m_CollapseButton != null)
            {
                this.m_CollapseButton.text = "▲";
            }
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.hKey.wasPressedThisFrame)
            {
                OmniVerificationUiVisibility.Toggle();
            }
        }

        private static Button CreateButton(string name, System.Action clicked)
        {
            Button button = new Button(clicked)
            {
                name = name,
                focusable = false,
                tabIndex = -1
            };
            button.style.marginLeft = 0;
            button.style.marginRight = 0;
            button.style.marginTop = 4;
            button.style.paddingLeft = 16;
            button.style.paddingRight = 16;
            button.style.paddingTop = 9;
            button.style.paddingBottom = 9;
            button.style.fontSize = OmniVerificationUiText.BaseFontSize;
            // 実行時に作るPanelではテーマのButton装飾が効かず暗い背景で読めないため、RadialCameraToggleと同じく明示します。
            button.style.color = OmniVerificationUiText.TextColor;
            button.style.backgroundColor = OmniVerificationUiText.ControlColor;
            button.style.borderTopWidth = 1;
            button.style.borderBottomWidth = 1;
            button.style.borderLeftWidth = 1;
            button.style.borderRightWidth = 1;
            Color border = new Color(1f, 1f, 1f, 0.4f);
            button.style.borderTopColor = border;
            button.style.borderBottomColor = border;
            button.style.borderLeftColor = border;
            button.style.borderRightColor = border;
            button.style.borderTopLeftRadius = 4;
            button.style.borderTopRightRadius = 4;
            button.style.borderBottomLeftRadius = 4;
            button.style.borderBottomRightRadius = 4;
            return button;
        }

        private void DestroyPanel()
        {
            if (this.m_UiObject != null)
            {
                Destroy(this.m_UiObject);
                this.m_UiObject = null;
            }

            if (this.m_PanelSettings != null)
            {
                Destroy(this.m_PanelSettings);
                this.m_PanelSettings = null;
            }

            OmniVerificationUiVisibility.Changed -= this.ApplyVisibility;
            if (s_Active == this)
            {
                s_Active = null;
            }

            this.m_RadialButton = null;
            this.m_MotionButton = null;
            this.m_MotionVectorsButton = null;
            this.m_Panel = null;
            this.m_Body = null;
            this.m_CollapseButton = null;
            this.m_RestoreButton = null;
            this.m_MotionVectorsLegend = null;
            this.m_ColumnElements.Clear();
        }

        private void UpdateButtons()
        {
            if (this.m_RadialButton != null)
            {
                bool hasRadial = this.RadialCamera != null;
                this.m_RadialButton.SetEnabled(hasRadial);
                if (!hasRadial)
                {
                    this.m_RadialButton.text = OmniVerificationUiText.Tr(
                        "Radial: none (standard only)", "対数描画（Radial）: なし（標準のみ）");
                }
                else if (this.RadialEnabled)
                {
                    this.m_RadialButton.text = OmniVerificationUiText.Tr("Radial: ON", "対数描画（Radial）: ON");
                }
                else
                {
                    this.m_RadialButton.text = OmniVerificationUiText.Tr(
                        "Radial: OFF (standard)", "対数描画（Radial）: OFF（標準）");
                }
            }

            if (this.m_MotionButton != null)
            {
                OmniVerificationMotion motion = this.Motion;
                bool hasMotion = motion != null && motion.HasTargets;
                this.m_MotionButton.SetEnabled(hasMotion);
                if (!hasMotion)
                {
                    this.m_MotionButton.text = OmniVerificationUiText.Tr("Motion: none", "動き（Motion）: なし");
                }
                else if (motion.Playing)
                {
                    this.m_MotionButton.text = OmniVerificationUiText.Tr("Motion: ON", "動き（Motion）: ON");
                }
                else
                {
                    this.m_MotionButton.text = OmniVerificationUiText.Tr("Motion: OFF", "動き（Motion）: OFF");
                }
            }

            if (this.m_MotionVectorsLegend != null)
            {
                this.m_MotionVectorsLegend.style.display =
                    this.m_ShowingMotionVectors ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (this.m_MotionVectorsButton != null)
            {
                this.m_MotionVectorsButton.SetEnabled(MotionVectorsDisplayAvailable);
                if (!MotionVectorsDisplayAvailable)
                {
                    this.m_MotionVectorsButton.text = OmniVerificationUiText.Tr(
                        "Motion Vectors: development build only", "モーションベクトル表示: 開発ビルドのみ");
                }
                else if (this.m_ShowingMotionVectors)
                {
                    this.m_MotionVectorsButton.text = OmniVerificationUiText.Tr(
                        "Motion Vectors: ON", "モーションベクトル表示: ON");
                }
                else
                {
                    this.m_MotionVectorsButton.text = OmniVerificationUiText.Tr(
                        "Motion Vectors: OFF", "モーションベクトル表示: OFF");
                }
            }
        }

        internal string RadialButtonTextForTests
        {
            get
            {
                if (this.m_RadialButton == null)
                {
                    return null;
                }

                return this.m_RadialButton.text;
            }
        }

        /// <summary>URPへMotionVectorsの生成を要求するだけの空のPassです。</summary>
        private sealed class MotionInputPass : ScriptableRenderPass
        {
            public MotionInputPass()
            {
                this.renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
                this.ConfigureInput(ScriptableRenderPassInput.Motion);
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
            }
        }
    }
}
