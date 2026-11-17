using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Omni.Verification.Reference;

namespace Omni.Verification
{
    /// <summary>Distance_FarSurfaceSeparation の Game View に固定条件の 3 列を表示します。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class DistanceComparisonPresentation : MonoBehaviour
    {
        public const int ColumnWidth = 360;
        public const int ColumnHeight = 480;
        public const GraphicsFormat DepthFormat = GraphicsFormat.D24_UNorm_S8_UInt;

        [SerializeField] private Camera m_Standard;
        [SerializeField] private Camera m_Logarithmic;
        [SerializeField] private OmniReferenceView m_Reference;
        [SerializeField] private RenderPipelineAsset m_Pipeline;
        [SerializeField] private string m_FarDistanceEnglish;
        [SerializeField] private string m_FarDistanceJapanese;

        internal Camera StandardCamera => m_Standard;
        internal Camera LogarithmicCamera => m_Logarithmic;
        internal OmniReferenceView ReferenceView => m_Reference;

        private static readonly Color Background = new Color32(12, 17, 27, 255);
        private static readonly Color Foreground = new Color32(233, 239, 247, 255);
        private static readonly Color Secondary = new Color32(167, 184, 205, 255);
        private static readonly Color Panel = new Color32(20, 29, 44, 255);
        private static readonly Color Accent = new Color32(126, 189, 246, 255);

        // Domain Reload の前に解放する一時的な参照なので、再コンパイル時にも復元させません。
        [System.NonSerialized] private Camera[] m_Cameras;
        [System.NonSerialized] private RenderTexture[] m_Targets;
        [System.NonSerialized] private RenderTexture[] m_PreviousTargets;
        private VisualElement m_Root;
        private Label m_ReferenceStatus;
        private bool m_DepthAvailable;
        private bool m_EditPipelineEntered;

        /// <summary>生成器から固定の 3 台のカメラと遠方の距離表示を設定します。</summary>
        public void Configure(Camera standard, Camera logarithmic, OmniReferenceView reference,
            RenderPipelineAsset pipeline, string farDistanceEnglish, string farDistanceJapanese)
        {
            m_Standard = standard;
            m_Logarithmic = logarithmic;
            m_Reference = reference;
            m_Pipeline = pipeline;
            m_FarDistanceEnglish = farDistanceEnglish;
            m_FarDistanceJapanese = farDistanceJapanese;
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update += RefreshReference;
            UnityEditor.EditorApplication.delayCall += SetSceneViewVisibility;
#endif
            EnsurePresentation();
        }

#if UNITY_EDITOR
        private void SetSceneViewVisibility()
        {
            if (!isActiveAndEnabled || UnityEditor.BuildPipeline.isBuildingPlayer || string.IsNullOrEmpty(gameObject.scene.path)) return;

            // Game View は標準列と CPU の板も使うため、Scene View 専用の表示状態で隠します。
            var visibility = UnityEditor.SceneVisibilityManager.instance;
            var standard = m_Standard != null ? m_Standard.GetComponentInParent<RadialComparisonColumn>() : null;
            if (standard != null && standard.Kind == RadialComparisonColumn.ColumnKind.Urp)
                visibility.Hide(standard.gameObject, true);

            if (m_Reference != null && m_Reference.Display != null)
                visibility.Hide(m_Reference.Display.gameObject, false);
        }
#endif

        private void LateUpdate() => RefreshReference();

        private void RefreshReference()
        {
            RefreshEditPipeline();
            EnsurePresentation();
            if (m_ReferenceStatus != null && m_Reference != null)
            {
                if (m_Reference.LastImage == null && m_Reference.LastNotes.StartsWith("見本を描けませんでした", System.StringComparison.Ordinal))
                    m_ReferenceStatus.text = Tr("CPU reference unavailable.", "CPU の見本を表示できません。");
                m_ReferenceStatus.style.display = m_Reference.LastImage == null ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void RefreshEditPipeline()
        {
            // Play 中は画面カメラの OmniVerificationPipelineScope が同じ資産を所有します。
            bool enter = !Application.isPlaying && m_Pipeline != null && SceneManager.GetActiveScene() == gameObject.scene;
            if (enter == m_EditPipelineEntered) return;
            m_EditPipelineEntered = enter;
            if (enter) OmniVerificationPipelineScope.Enter(m_Pipeline);
            else OmniVerificationPipelineScope.Exit();
        }

        private void EnsurePresentation()
        {
            if (!isActiveAndEnabled || m_Standard == null || m_Logarithmic == null || m_Reference == null) return;
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null || root == m_Root) return;
            m_Root = root;
            if (m_Targets == null) CreateTargets();
            BuildView(root);
        }

        private void CreateTargets()
        {
            m_DepthAvailable = SystemInfo.IsFormatSupported(DepthFormat, GraphicsFormatUsage.Render);
            m_Cameras = new[] { m_Standard, m_Logarithmic, m_Reference.GetComponent<Camera>() };
            m_Targets = new RenderTexture[m_Cameras.Length];
            m_PreviousTargets = new RenderTexture[m_Cameras.Length];
            for (int index = 0; index < m_Cameras.Length; index++)
            {
                Camera camera = m_Cameras[index];
                camera.GetUniversalAdditionalCameraData().SetRenderer(m_DepthAvailable ? 0 : -1);
                m_PreviousTargets[index] = camera.targetTexture;
                // 両方の GPU カメラを同じ深度形式に揃えて、Game View の設定に依存させません。
                var target = new RenderTexture(ColumnWidth, ColumnHeight, m_DepthAvailable ? 0 : 32,
                    RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    name = camera.name + " preview",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point,
                };
                if (m_DepthAvailable) target.depthStencilFormat = DepthFormat;
                target.Create();
                camera.targetTexture = target;
                m_Targets[index] = target;
            }
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= RefreshReference;
            UnityEditor.EditorApplication.delayCall -= SetSceneViewVisibility;
#endif
            if (m_EditPipelineEntered)
            {
                m_EditPipelineEntered = false;
                OmniVerificationPipelineScope.Exit();
            }
            m_Root?.Clear();
            m_Root = null;
            m_ReferenceStatus = null;
            if (m_Targets == null) return;
            for (int index = 0; index < m_Targets.Length; index++)
            {
                if (m_Cameras[index] != null && m_Cameras[index].targetTexture == m_Targets[index])
                    m_Cameras[index].targetTexture = m_PreviousTargets[index];
                if (Application.isPlaying) Destroy(m_Targets[index]);
                else DestroyImmediate(m_Targets[index]);
            }
            m_Targets = null;
            m_PreviousTargets = null;
            m_Cameras = null;
        }

        private void BuildView(VisualElement root)
        {
            root.Clear();
            root.style.flexGrow = 1;
            root.style.backgroundColor = Background;
            root.style.paddingTop = 21;
            root.style.paddingBottom = 18;
            root.style.paddingLeft = 26;
            root.style.paddingRight = 26;
            root.pickingMode = PickingMode.Ignore;

            root.Add(Text(Tr("Which surface stays in front at a distance?", "遠くでも、手前の面は手前に見える？"), 32, Foreground, true));
            Label guide = Text(Tr("Look for orange inside the distant blue surface. The closer pair is the control.",
                "上の青い面の内側に、奥の橙色が出ていないか見てください。下は近距離の対照です。"), 18, Secondary);
            guide.style.marginBottom = 16;
            root.Add(guide);

            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexGrow = 1;
            root.Add(row);
            string[] titles = { Tr("Standard Unity", "標準 Unity"), Tr("Omni Logarithmic", "Omni 対数"), Tr("CPU Reference", "CPU の見本") };
            for (int index = 0; index < titles.Length; index++)
            {
                var column = new VisualElement { pickingMode = PickingMode.Ignore };
                column.style.flexBasis = 0;
                column.style.flexGrow = 1;
                column.style.minWidth = 0;
                column.style.backgroundColor = Panel;
                if (index > 0) column.style.marginLeft = 12;
                Label title = Text(titles[index], 20, index == 1 ? Accent : Foreground, true);
                title.style.unityTextAlign = TextAnchor.MiddleCenter;
                title.style.height = 38;
                column.Add(title);
                var image = new Image { image = m_Targets[index], scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                image.style.flexGrow = 1;
                image.style.minHeight = 0;
                column.Add(image);
                if (index == 2)
                {
                    m_ReferenceStatus = Text(Tr("Preparing the reference…", "見本を用意しています…"), 16, Secondary);
                    m_ReferenceStatus.style.position = Position.Absolute;
                    m_ReferenceStatus.style.top = 64;
                    m_ReferenceStatus.style.left = 12;
                    column.Add(m_ReferenceStatus);
                }
                row.Add(column);
            }

            string distances = Tr(m_FarDistanceEnglish, m_FarDistanceJapanese);
            string format = m_DepthAvailable ? Tr("Both GPU views use 24-bit depth.", "標準と対数は同じ24ビット深度を使用。") :
                Tr("24-bit depth is unavailable on this device. The comparison uses its default depth format.",
                    "この環境では24ビット深度を利用できないため、既定の深度形式で表示しています。");
            Label footnote = Text(distances + "  ·  " + format, 15, Secondary);
            footnote.style.marginTop = 10;
            root.Add(footnote);
        }

        private static Label Text(string text, int size, Color color, bool bold = false)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = size;
            label.style.color = color;
            label.style.whiteSpace = WhiteSpace.Normal;
            if (bold) label.style.unityFontStyleAndWeight = FontStyle.Bold;
            return label;
        }

        private static string Tr(string english, string japanese) => OmniVerificationUiText.Tr(english, japanese);
    }
}
