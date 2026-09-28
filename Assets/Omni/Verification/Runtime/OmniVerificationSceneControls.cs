using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace Omni.Verification
{
    /// <summary>
    /// Functions検証Sceneの主Cameraへ付ける共通操作です。Play中は画面左上のパネルから、
    /// 対数（Radial）／標準描画の切替、物体の往復、MotionVectorsの表示、検証一覧への復帰を行います。
    /// Edit ModeではScene ViewのOverlayとInspectorが同じ <see cref="SetRadialEnabled"/> を使います。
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

        /// <summary>Editorの生成器がパネルへ設定する、Omni同梱のRuntimeテーマです。</summary>
        public const string DefaultThemePath = "Assets/Omni/Runtime/UI/UnityDefaultRuntimeTheme.tss";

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

        private static string s_ReturnScenePath;

        private GameObject m_UiObject;
        private PanelSettings m_PanelSettings;
        private Button m_RadialButton;
        private Button m_MotionButton;
        private Button m_MotionVectorsButton;
        private MotionInputPass m_MotionInputPass;
        private bool m_ShowingMotionVectors;
        private DebugFullScreenMode m_PreviousFullScreenMode;
        private int m_PreviousFullScreenPercent;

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
            this.m_PanelSettings.scaleMode = PanelScaleMode.ConstantPixelSize;

            this.m_UiObject = new GameObject("Omni Verification Scene Controls UI")
            {
                hideFlags = HideFlags.DontSave
            };
            this.m_UiObject.transform.SetParent(this.transform, false);
            UIDocument document = this.m_UiObject.AddComponent<UIDocument>();
            document.panelSettings = this.m_PanelSettings;
            VisualElement root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;

            VisualElement panel = new VisualElement
            {
                name = PanelName
            };
            panel.style.position = Position.Absolute;
            panel.style.left = 12;
            panel.style.top = 12;
            panel.style.flexDirection = FlexDirection.Column;
            root.Add(panel);

            Label title = new Label(this.gameObject.scene.name);
            title.style.color = Color.white;
            title.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.85f);
            title.style.paddingLeft = 8;
            title.style.paddingRight = 8;
            title.style.paddingTop = 4;
            title.style.paddingBottom = 4;
            title.style.fontSize = 13;
            panel.Add(title);

            this.m_RadialButton = CreateButton(RadialButtonName, () => this.SetRadialEnabled(!this.RadialEnabled));
            panel.Add(this.m_RadialButton);
            this.m_MotionButton = CreateButton(MotionButtonName, () => this.SetMotionPlaying(this.Motion == null || !this.Motion.Playing));
            panel.Add(this.m_MotionButton);
            this.m_MotionVectorsButton = CreateButton(MotionVectorsButtonName, () => this.SetMotionVectorsVisible(!this.m_ShowingMotionVectors));
            panel.Add(this.m_MotionVectorsButton);
            if (!string.IsNullOrEmpty(s_ReturnScenePath))
            {
                Button back = CreateButton(BackButtonName, () => this.ReturnToList());
                back.text = "Back to List";
                panel.Add(back);
            }

            this.UpdateButtons();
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
            button.style.paddingLeft = 12;
            button.style.paddingRight = 12;
            button.style.paddingTop = 6;
            button.style.paddingBottom = 6;
            button.style.fontSize = 14;
            // 実行時に作るPanelではテーマのButton装飾が効かず暗い背景で読めないため、RadialCameraToggleと同じく明示します。
            button.style.color = Color.white;
            button.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.85f);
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

            this.m_RadialButton = null;
            this.m_MotionButton = null;
            this.m_MotionVectorsButton = null;
        }

        private void UpdateButtons()
        {
            if (this.m_RadialButton != null)
            {
                bool hasRadial = this.RadialCamera != null;
                this.m_RadialButton.SetEnabled(hasRadial);
                if (!hasRadial)
                {
                    this.m_RadialButton.text = "Radial: none (standard only)";
                }
                else if (this.RadialEnabled)
                {
                    this.m_RadialButton.text = "Radial: ON";
                }
                else
                {
                    this.m_RadialButton.text = "Radial: OFF (standard)";
                }
            }

            if (this.m_MotionButton != null)
            {
                OmniVerificationMotion motion = this.Motion;
                bool hasMotion = motion != null && motion.HasTargets;
                this.m_MotionButton.SetEnabled(hasMotion);
                if (!hasMotion)
                {
                    this.m_MotionButton.text = "Motion: none";
                }
                else if (motion.Playing)
                {
                    this.m_MotionButton.text = "Motion: ON";
                }
                else
                {
                    this.m_MotionButton.text = "Motion: OFF";
                }
            }

            if (this.m_MotionVectorsButton != null)
            {
                this.m_MotionVectorsButton.SetEnabled(MotionVectorsDisplayAvailable);
                if (!MotionVectorsDisplayAvailable)
                {
                    this.m_MotionVectorsButton.text = "Motion Vectors: development build only";
                }
                else if (this.m_ShowingMotionVectors)
                {
                    this.m_MotionVectorsButton.text = "Motion Vectors: ON";
                }
                else
                {
                    this.m_MotionVectorsButton.text = "Motion Vectors: OFF";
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
