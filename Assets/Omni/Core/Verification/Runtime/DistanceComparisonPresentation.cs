using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using Omni.Verification.Reference;

namespace Omni.Verification
{
    /// <summary>3Cameras の画面に、接続中のサンプルを標準・対数・CPU の3列で表示します。</summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class DistanceComparisonPresentation : MonoBehaviour
    {
        public const int ColumnWidth = 360;
        public const int ColumnHeight = 480;
        public const GraphicsFormat DepthFormat = GraphicsFormat.D24_UNorm_S8_UInt;

        [SerializeField] private Camera m_StandardTemplate;
        [SerializeField] private Camera m_LogarithmicTemplate;
        [SerializeField] private Camera m_Output;
        [SerializeField] private OmniReferenceView m_Reference;
        [SerializeField] private RenderPipelineAsset m_Pipeline;

        [NonSerialized] private Camera m_Standard;
        [NonSerialized] private Camera m_Logarithmic;
        [NonSerialized] private OmniComparisonSample m_Sample;

        public Camera StandardCamera => m_Standard;
        public Camera LogarithmicCamera => m_Logarithmic;
        public OmniReferenceView ReferenceView => m_Reference;
        public OmniComparisonSample Sample => m_Sample;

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
        private bool m_PipelineEntered;
#if UNITY_EDITOR
        [NonSerialized] private readonly List<GameObject> m_HiddenInSceneView = new List<GameObject>();
#endif

        /// <summary>生成器が 3Cameras 内のカメラと描画設定を配線します。</summary>
        public void Configure(Camera standardTemplate, Camera logarithmicTemplate, Camera output,
            OmniReferenceView reference, RenderPipelineAsset pipeline)
        {
            m_StandardTemplate = standardTemplate;
            m_LogarithmicTemplate = logarithmicTemplate;
            m_Output = output;
            m_Reference = reference;
            m_Pipeline = pipeline;
        }

        /// <summary>読み込み済みのサンプルに、3列の実カメラと表示を接続します。</summary>
        public void Bind(OmniComparisonSample sample, ulong sampleMask, ulong referenceMask)
        {
            Unbind();
            m_Sample = sample;
            try
            {
                if (sample.InitialViewpoint == null || sample.StandardRoot == null || sample.LogarithmicRoot == null)
                    throw new InvalidOperationException("初期視点と標準・対数の対象ルートが必要です。");

                var near = (Omni.Logical.Scalar)sample.Near;
                var far = (Omni.Logical.Scalar)sample.Far;
                if (!near.TryToDouble(out double nearDistance) || !far.TryToDouble(out double farDistance) ||
                    nearDistance <= 0 || farDistance <= nearDistance || farDistance > float.MaxValue)
                    throw new InvalidOperationException("初期視点の Near/Far を確認してください。");

                m_Standard = CreateCamera(m_StandardTemplate, sample.StandardRoot, sampleMask);
                m_Logarithmic = CreateCamera(m_LogarithmicTemplate, sample.LogarithmicRoot, sampleMask);
                foreach (Camera camera in new[] { m_Standard, m_Logarithmic })
                {
                    camera.fieldOfView = sample.FieldOfView;
                    camera.nearClipPlane = (float)nearDistance;
                    camera.farClipPlane = (float)farDistance;
                }

                RadialCamera radial = m_Logarithmic.GetComponent<RadialCamera>();
                radial.nearClip = sample.Near;
                radial.farClip = sample.Far;
                var viewpoint = m_Logarithmic.GetComponent<Omni.Logical.Transform>();
                m_Logarithmic.gameObject.SetActive(true);
                viewpoint.LocalPosition = sample.InitialViewpoint.LocalPosition;
                viewpoint.LocalRotation = sample.InitialViewpoint.LocalRotation;
                viewpoint.SyncUnityTransform();
                radial.enabled = true;
                SynchronizeCameras();
                m_Standard.gameObject.SetActive(true);

                m_Reference.GetComponent<Camera>().overrideSceneCullingMask = referenceMask;
                m_Reference.Bind(m_Logarithmic, sample.LogarithmicRoot);
                if (m_Pipeline != null)
                {
                    OmniVerificationPipelineScope.Enter(m_Pipeline);
                    m_PipelineEntered = true;
                }

                GetComponent<UIDocument>().enabled = true;
                EnsurePresentation();
                m_Standard.enabled = true;
                m_Logarithmic.enabled = true;
                m_Reference.GetComponent<Camera>().enabled = true;
                m_Reference.enabled = true;
                m_Output.enabled = true;

#if UNITY_EDITOR
                var visibility = UnityEditor.SceneVisibilityManager.instance;
                foreach (Transform child in sample.StandardRoot.GetComponentsInChildren<Transform>(true))
                    if (!visibility.IsHidden(child.gameObject)) m_HiddenInSceneView.Add(child.gameObject);
                if (!visibility.IsHidden(m_Reference.Display.gameObject))
                    m_HiddenInSceneView.Add(m_Reference.Display.gameObject);
                foreach (GameObject target in m_HiddenInSceneView) visibility.Hide(target, false);
#endif
                RadialGlobalRenderSystem.MarkDirty();
            }
            catch
            {
                Unbind();
                throw;
            }
        }

        private static Camera CreateCamera(Camera template, Transform parent, ulong sceneMask)
        {
            Camera camera = Instantiate(template, parent, false);
            camera.gameObject.name = template.gameObject.name;
            camera.gameObject.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
            camera.overrideSceneCullingMask = sceneMask;
            camera.enabled = false;
            return camera;
        }

        private void SynchronizeCameras()
        {
            var logical = m_Logarithmic.GetComponent<Omni.Logical.Transform>();
            if (logical.LocalPosition.TryToFloat3(out Unity.Mathematics.float3 position) &&
                logical.LocalRotation.TryToFloat4(out float x, out float y, out float z, out float w))
                m_Standard.transform.SetLocalPositionAndRotation(position, new Quaternion(x, y, z, w));
            m_Standard.fieldOfView = m_Logarithmic.fieldOfView;
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update += RefreshPresentation;
#endif
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= RefreshPresentation;
#endif
            Unbind();
        }

        private void LateUpdate() => RefreshPresentation();

        private void RefreshPresentation()
        {
            if (m_Sample == null || m_Standard == null || m_Logarithmic == null) return;
            SynchronizeCameras();
            EnsurePresentation();
            if (m_ReferenceStatus != null)
            {
                if (m_Reference.LastImage == null && m_Reference.LastNotes.StartsWith("見本を描けませんでした", StringComparison.Ordinal))
                    m_ReferenceStatus.text = Tr("CPU reference unavailable.", "CPU の見本を表示できません。");
                m_ReferenceStatus.style.display = m_Reference.LastImage == null ? DisplayStyle.Flex : DisplayStyle.None;
            }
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

        /// <summary>一時カメラ、描画先、CPU 画像を解除し、共通シーンを待機状態に戻します。</summary>
        public void Unbind()
        {
            if (m_Sample == null && m_Standard == null && m_Logarithmic == null && !m_PipelineEntered) return;

#if UNITY_EDITOR
            foreach (GameObject target in m_HiddenInSceneView)
            {
                if (target != null) UnityEditor.SceneVisibilityManager.instance.Show(target, false);
            }
            m_HiddenInSceneView.Clear();
#endif
            m_Sample = null;
            if (m_Output != null) m_Output.enabled = false;
            if (m_Reference != null)
            {
                m_Reference.enabled = false;
                Camera referenceCamera = m_Reference.GetComponent<Camera>();
                referenceCamera.enabled = false;
                referenceCamera.overrideSceneCullingMask = 0;
                m_Reference.Bind(null, null);
            }

            m_Root?.Clear();
            m_Root = null;
            m_ReferenceStatus = null;
            GetComponent<UIDocument>().enabled = false;
            if (m_Targets != null)
            {
                for (int index = 0; index < m_Targets.Length; index++)
                {
                    if (m_Cameras[index] != null && m_Cameras[index].targetTexture == m_Targets[index])
                        m_Cameras[index].targetTexture = m_PreviousTargets[index];
                    DestroyTemporary(m_Targets[index]);
                }
                m_Targets = null;
                m_PreviousTargets = null;
                m_Cameras = null;
            }

            if (m_Standard != null)
            {
                m_Standard.gameObject.SetActive(false);
                DestroyTemporary(m_Standard.gameObject);
            }
            if (m_Logarithmic != null)
            {
                m_Logarithmic.gameObject.SetActive(false);
                DestroyTemporary(m_Logarithmic.gameObject);
            }
            m_Standard = null;
            m_Logarithmic = null;
            if (m_PipelineEntered)
            {
                m_PipelineEntered = false;
                OmniVerificationPipelineScope.Exit();
            }
        }

        private static void DestroyTemporary(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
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

            root.Add(Text(m_Sample.Title, 32, Foreground, true));
            Label guide = Text(m_Sample.Guide, 18, Secondary);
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

            string detail = m_Sample.Detail;
            string format = m_DepthAvailable ? Tr("Both GPU views use 24-bit depth.", "標準と対数は同じ24ビット深度を使用。") :
                Tr("24-bit depth is unavailable on this device. The comparison uses its default depth format.",
                    "この環境では24ビット深度を利用できないため、既定の深度形式で表示しています。");
            Label footnote = Text(detail + "  ·  " + format, 15, Secondary);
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
