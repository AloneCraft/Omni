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
    [RequireComponent(typeof(PanelRenderer))]
    public sealed class DistanceComparisonPresentation : MonoBehaviour
    {
        public const int ColumnWidth = 360;
        public const int ColumnHeight = 480;
        public const GraphicsFormat DepthFormat = GraphicsFormat.D24_UNorm_S8_UInt;
        public const float LogarithmicCameraNear = 0.03f;
        public const float LogarithmicCameraFar = 100f;
        internal const int VirtualShadowSettleFrames = 64;

        [SerializeField] private Camera m_StandardTemplate;
        [SerializeField] private Camera m_LogarithmicTemplate;
        [SerializeField] private Camera m_Output;
        [SerializeField] private OmniReferenceView m_Reference;
        [SerializeField] private RenderPipelineAsset m_Pipeline;

        [NonSerialized] private Camera m_Standard;
        [NonSerialized] private Camera m_Logarithmic;
        [NonSerialized] private OmniComparisonSample m_Sample;
        [NonSerialized] private GraphSampleFullscreenPass m_FullscreenPass;
        private IDisposable m_StandardVirtualShadows;
        private IDisposable m_LogarithmicVirtualShadows;
        private static long s_LastGeneration;
        private long m_PreparedGeneration;
        private long m_PublishedGeneration;

        public Camera StandardCamera => m_Standard;
        public Camera LogarithmicCamera => m_Logarithmic;
        public OmniReferenceView ReferenceView => m_Reference;
        public OmniComparisonSample Sample => m_PublishedGeneration != 0 ? m_Sample : null;
        internal GraphicsFormat ComparisonDepthFormat => DepthFormat;

        /// <summary>比較カメラと UI の Image が観測時にそれぞれ参照していた描画先です。</summary>
        internal readonly struct DisplayedColumn
        {
            internal readonly Camera Camera;
            internal readonly RenderTexture CameraTarget;
            internal readonly Image Image;
            internal readonly Texture ImageTarget;
            internal readonly bool MatchesBinding;

            internal DisplayedColumn(Camera camera, RenderTexture expectedTarget, Image image, IPanel panel)
            {
                Camera = camera;
                CameraTarget = camera != null ? camera.targetTexture : null;
                Image = image;
                ImageTarget = image?.image;
                MatchesBinding = panel != null && image?.panel == panel && expectedTarget != null &&
                    expectedTarget.IsCreated() && CameraTarget == expectedTarget && ImageTarget == expectedTarget;
            }
        }

        /// <summary>公開中のサンプル、カメラ、表示パネル、3列の実参照を同じ時点で観測した値です。</summary>
        internal readonly struct DisplaySnapshot
        {
            internal readonly long Generation;
            internal readonly OmniComparisonSample Sample;
            internal readonly Camera OutputCamera;
            internal readonly PanelRenderer Panel;
            internal readonly VisualElement Root;
            internal readonly int PanelVersion;
            internal readonly DisplayedColumn Standard;
            internal readonly DisplayedColumn Logarithmic;
            internal readonly DisplayedColumn Reference;

            internal DisplaySnapshot(DistanceComparisonPresentation presentation)
            {
                Generation = presentation.m_PublishedGeneration;
                Sample = presentation.m_Sample;
                OutputCamera = presentation.m_Output;
                Panel = presentation.m_Panel;
                Root = presentation.m_Root;
                PanelVersion = presentation.m_PanelVersion;
                IPanel mountedPanel = Panel != null && Panel.enabled && Panel.gameObject.activeInHierarchy ? Root?.panel : null;
                Standard = presentation.ObserveColumn(0, mountedPanel);
                Logarithmic = presentation.ObserveColumn(1, mountedPanel);
                Reference = presentation.ObserveColumn(2, mountedPanel);
            }
        }

        /// <summary>公開中の表示を観測します。Image が欠けた場合にも、その状態を返します。</summary>
        internal bool TryGetDisplaySnapshot(out DisplaySnapshot snapshot)
        {
            if (m_PublishedGeneration == 0)
            {
                snapshot = default;
                return false;
            }
            snapshot = new DisplaySnapshot(this);
            return true;
        }

        private DisplayedColumn ObserveColumn(int index, IPanel panel) =>
            new(m_Cameras?[index], m_Targets?[index], m_Images?[index], panel);

        private static readonly Color Background = new Color32(12, 17, 27, 255);
        private static readonly Color Foreground = new Color32(233, 239, 247, 255);
        private static readonly Color Secondary = new Color32(167, 184, 205, 255);
        private static readonly Color Panel = new Color32(20, 29, 44, 255);
        private static readonly Color Accent = new Color32(126, 189, 246, 255);

        // Domain Reload の前に解放する一時的な参照なので、再コンパイル時にも復元させません。
        [System.NonSerialized] private Camera[] m_Cameras;
        [System.NonSerialized] private RenderTexture[] m_Targets;
        [System.NonSerialized] private RenderTexture[] m_PreviousTargets;
        private PanelRenderer m_Panel;
        private VisualElement m_Root;
        private int m_PanelVersion;
        private VisualElement m_View;
        private Image[] m_Images;
        private Label m_ReferenceStatus;
        private (bool Hdr, bool PostProcessing)? m_ReferenceCameraEffects;
        private readonly List<(Renderer Renderer, bool ForceOff)> m_ReferenceOnlyVisibility = new();
        private readonly List<(Renderer Renderer, int Index, Vector4 ScaleOffset)> m_BakedLightingRestore = new();
        private bool m_PipelineEntered;
#if UNITY_EDITOR
        [NonSerialized] private readonly List<GameObject> m_SceneViewExclusions = new List<GameObject>();
        [NonSerialized] private readonly List<GameObject> m_HiddenInSceneView = new List<GameObject>();
        private bool m_InitialEditorFramePending;
        private bool m_EditorPanelRepaintPending;
        private int m_EditorVirtualShadowFrames;
        private Vector2Int m_EditorPanelSize;
        private static readonly Type UiToolkitRuntime = typeof(PanelSettings).Assembly.GetType(
            "UnityEngine.UIElements.UIElementsRuntimeUtility");
        private static readonly Action UpdateEditorPanel = (Action)UiToolkitRuntime?.GetMethod("UpdatePanels")?.CreateDelegate(typeof(Action));
        private static readonly Action<bool> RepaintEditorPanel = (Action<bool>)UiToolkitRuntime?.GetMethod("RepaintPanels")?.CreateDelegate(typeof(Action<bool>));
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
            Publish(Prepare(sample, sampleMask, referenceMask));
        }

        /// <summary>3Cameras の次の世代を準備します。カメラと表示パネルは Publish で有効にします。</summary>
        internal long Prepare(OmniComparisonSample sample, ulong sampleMask, ulong referenceMask)
        {
            Unbind();
            if (sample == null) throw new ArgumentNullException(nameof(sample));
            m_Sample = sample;
            try
            {
                if (sample.InitialViewpoint == null || sample.StandardRoot == null || sample.LogarithmicRoot == null)
                    throw new InvalidOperationException("初期視点と標準・対数の対象ルートが必要です。");

                foreach (OmniComparisonSample.BakedLightingPair pair in sample.BakedLighting)
                {
                    Renderer receiver = pair.Logarithmic;
                    if (pair.Standard == null || receiver == null) continue;
                    m_BakedLightingRestore.Add((receiver, receiver.lightmapIndex, receiver.lightmapScaleOffset));
                }

                var near = (Omni.Logical.Scalar)sample.StandardNear;
                var far = (Omni.Logical.Scalar)sample.StandardFar;
                if (!near.TryToDouble(out double nearDistance) || !far.TryToDouble(out double farDistance) ||
                    nearDistance <= 0 || farDistance <= nearDistance || farDistance > float.MaxValue)
                    throw new InvalidOperationException("初期視点の Near/Far を確認してください。");
                var radialNear = (Omni.Logical.Scalar)sample.RadialNear;
                var radialFar = (Omni.Logical.Scalar)sample.RadialFar;
                if (radialNear <= Omni.Logical.Scalar.Zero || radialFar <= radialNear)
                    throw new InvalidOperationException("対数カメラの論理 Near/Far を確認してください。");

                m_Standard = CreateCamera(m_StandardTemplate, sample.StandardRoot, sampleMask);
                m_Logarithmic = CreateCamera(m_LogarithmicTemplate, sample.LogarithmicRoot, sampleMask);
                m_FullscreenPass = sample.GetComponent<GraphSampleFullscreenPass>();
                if (m_FullscreenPass != null) m_FullscreenPass.BindComparison(m_Standard, m_Logarithmic);
                m_Standard.nearClipPlane = (float)nearDistance;
                m_Standard.farClipPlane = (float)farDistance;
                m_Logarithmic.nearClipPlane = LogarithmicCameraNear;
                m_Logarithmic.farClipPlane = LogarithmicCameraFar;
                foreach (Camera camera in new[] { m_Standard, m_Logarithmic })
                {
                    camera.fieldOfView = sample.FieldOfView;
                    var data = camera.GetUniversalAdditionalCameraData();
                    data.renderShadows = sample.RenderShadows;
                    if (sample.UsePostProcessing)
                    {
                        camera.allowHDR = true;
                        data.renderPostProcessing = true;
                    }
                    if (sample.RequireDepthTexture) data.requiresDepthOption = CameraOverrideOption.On;
                }

                RadialCamera radial = m_Logarithmic.GetComponent<RadialCamera>();
                radial.nearClip = sample.RadialNear;
                radial.farClip = sample.RadialFar;
                var viewpoint = m_Logarithmic.GetComponent<Omni.Logical.Transform>();
                m_Logarithmic.gameObject.SetActive(true);
                viewpoint.LocalPosition = sample.InitialViewpoint.LocalPosition;
                viewpoint.LocalRotation = sample.InitialViewpoint.LocalRotation;
                viewpoint.SyncUnityTransform();
                radial.enabled = true;
                SynchronizeCameras();
                SynchronizeBakedLighting();
                m_Standard.gameObject.SetActive(true);

                Camera referenceCamera = m_Reference.GetComponent<Camera>();
                referenceCamera.overrideSceneCullingMask = referenceMask;
                var referenceData = referenceCamera.GetUniversalAdditionalCameraData();
                m_ReferenceCameraEffects = (referenceCamera.allowHDR, referenceData.renderPostProcessing);
                referenceCamera.allowHDR = sample.UseReferencePostProcessing;
                referenceData.renderPostProcessing = sample.UseReferencePostProcessing;
                m_Reference.Bind(m_Logarithmic, sample.LogarithmicRoot, sample.ReferenceMaterial,
                    sample.ReferenceProjectDecalColor, sample.ReferenceProbes, fullResolutionOnly: true,
                    displayPostProcessing: sample.UseReferencePostProcessing,
                    fullscreenMaterial: sample.ReferenceOnly.Count == 0 && m_FullscreenPass != null ? m_FullscreenPass.Material : null);
                foreach (Renderer renderer in sample.ReferenceOnly)
                {
                    if (renderer == null) continue;
                    m_ReferenceOnlyVisibility.Add((renderer, renderer.forceRenderingOff));
                    renderer.forceRenderingOff = true;
                }
                RenderPipelineAsset pipeline = sample.RenderPipeline != null ? sample.RenderPipeline : m_Pipeline;
                if (pipeline != null)
                {
                    OmniVerificationPipelineScope.Enter(pipeline);
                    m_PipelineEntered = true;
                }
                if (sample.VirtualShadows != null)
                {
                    m_StandardVirtualShadows = sample.VirtualShadows.RegisterComparisonCamera(m_Standard, sample.VirtualShadowLight);
                    m_LogarithmicVirtualShadows = sample.VirtualShadows.RegisterComparisonCamera(m_Logarithmic, sample.VirtualShadowLight);
                }

                if (!TryGetComponent(out m_Panel))
                    throw new InvalidOperationException("3Cameras.unity の PanelRenderer が見つかりません。");
                CreateTargets();

#if UNITY_EDITOR
                foreach (Transform child in sample.StandardRoot.GetComponentsInChildren<Transform>(true))
                    // 非表示の DecalProjector は URP が Game View ビットだけで扱うため、専用のシーンマスクから外れます。
                    if (!child.TryGetComponent<DecalProjector>(out _)) m_SceneViewExclusions.Add(child.gameObject);
                foreach (Renderer renderer in sample.ReferenceOnly)
                    if (renderer != null) m_SceneViewExclusions.Add(renderer.gameObject);
                m_SceneViewExclusions.Add(m_Reference.Display.gameObject);
                RestoreSceneViewExclusions();
                UnityEditor.SceneVisibilityManager.visibilityChanged += QueueSceneViewExclusions;
                m_EditorVirtualShadowFrames = sample.VirtualShadows == null ? 0 : VirtualShadowSettleFrames;
#endif
                RadialGlobalRenderSystem.MarkDirty();
                m_PreparedGeneration = ++s_LastGeneration;
                return m_PreparedGeneration;
            }
            catch
            {
                Unbind();
                throw;
            }
        }

        /// <summary>準備済みの世代を公開します。Edit Mode の初回は実際に3列を描いてから表示します。</summary>
        internal void Publish(long generation)
        {
            if (generation == 0 || m_PreparedGeneration != generation || m_PublishedGeneration != 0)
                throw new InvalidOperationException("公開できる比較表示の準備がありません。");
            try
            {
                m_Standard.enabled = true;
                m_Logarithmic.enabled = true;
                m_Cameras[2].enabled = true;
                m_Reference.enabled = true;
#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    RenderInitialEditorFrame();
                    m_EditorPanelRepaintPending = true;
                }
#endif
                m_PublishedGeneration = generation;
                if (m_Root != null) BuildView(m_Root);
                m_Output.enabled = true;
            }
            catch
            {
                Unbind();
                throw;
            }
        }

#if UNITY_EDITOR
        private void QueueSceneViewExclusions()
        {
            // Undo やシーン切替が可視性を更新し終わってから、比較が隠した対象だけを戻します。
            UnityEditor.EditorApplication.delayCall -= RestoreSceneViewExclusions;
            UnityEditor.EditorApplication.delayCall += RestoreSceneViewExclusions;
        }

        private void RestoreSceneViewExclusions()
        {
            var visibility = UnityEditor.SceneVisibilityManager.instance;
            List<GameObject> visible = null;
            foreach (GameObject target in m_SceneViewExclusions)
            {
                if (target != null && !visibility.IsHidden(target))
                {
                    (visible ??= new List<GameObject>()).Add(target);
                    if (!m_HiddenInSceneView.Contains(target)) m_HiddenInSceneView.Add(target);
                }
            }
            if (visible != null) visibility.Hide(visible.ToArray(), false);
        }
#endif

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
            if (TryGetComponent(out m_Panel)) m_Panel.RegisterUIReloadCallback(OnPanelReloaded);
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
            if (m_Panel != null) m_Panel.UnregisterUIReloadCallback(OnPanelReloaded);
            m_Panel = null;
            m_Root = null;
        }

        private void LateUpdate() => RefreshPresentation();

        private float m_MotionTime;
        private bool m_MotionChanged;

        private void RefreshPresentation()
        {
            if (Sample == null || m_Standard == null || m_Logarithmic == null) return;
            SynchronizeCameras();
            SynchronizeBakedLighting();
            if (m_MotionChanged && m_Sample.TryGetComponent<OmniComparisonMotion>(out var motion))
            {
                motion.SetComparisonTime(m_MotionTime);
                m_MotionChanged = false;
                if (Application.isPlaying)
                    m_Reference.RenderNow(ColumnWidth, ColumnHeight);
#if UNITY_EDITOR
                else
                    m_InitialEditorFramePending = true;
#endif
            }
#if UNITY_EDITOR
            if (!Application.isPlaying) RefreshEditorPreview();
#endif
            if (m_ReferenceStatus != null)
            {
                if (m_Reference.LastImage == null && m_Reference.LastNotes.StartsWith("見本を描けませんでした", StringComparison.Ordinal))
                    m_ReferenceStatus.text = Tr("CPU reference unavailable.", "CPU の見本を表示できません。");
                m_ReferenceStatus.style.display = m_Reference.LastImage == null ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

#if UNITY_EDITOR
        private void RefreshEditorPreview()
        {
            bool firstFrame = m_InitialEditorFramePending;
            if (firstFrame)
            {
                m_InitialEditorFramePending = false;
                RenderInitialEditorFrame();
            }
            else if (m_EditorVirtualShadowFrames > 0)
            {
                if (TryGetReadyVirtualShadowPages(out _, out _)) m_EditorVirtualShadowFrames = 0;
                else
                {
                    m_EditorVirtualShadowFrames--;
                    m_Standard.Render();
                    m_Logarithmic.Render();
                    UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                    UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                }
            }

            // Unity 6.6 の Edit Mode は、カメラを再描画しても UI Toolkit のパネルを更新しないことがあります。
            var size = new Vector2Int(m_Output.pixelWidth, m_Output.pixelHeight);
            if (!firstFrame && !m_EditorPanelRepaintPending && size == m_EditorPanelSize) return;
            m_EditorPanelRepaintPending = false;
            m_EditorPanelSize = size;
            UpdateEditorPanel?.Invoke();
            RepaintEditorPanel?.Invoke(false);
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        internal void RenderInitialEditorFrame()
        {
            // 最初のパネルは、シェーダーが使える状態で3列のターゲットを描いてから表示する。
            // 非同期のまま描くと未コンパイルのパスをスキップして、更新されないターゲットが残り得る。
            bool allowAsync = UnityEditor.ShaderUtil.allowAsyncCompilation;
            try
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = false;
                m_Standard.Render();
                m_Logarithmic.Render();
                m_Reference.RenderNow(ColumnWidth, ColumnHeight);
                m_Reference.GetComponent<Camera>().Render();
            }
            finally
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = allowAsync;
            }
        }
#endif

        /// <summary>比較カメラの VSM ページが両列で使える状態になったかを返します。</summary>
        internal bool TryGetReadyVirtualShadowPages(out int standardPages, out int logarithmicPages)
        {
            standardPages = 0;
            logarithmicPages = 0;
            var feature = m_Sample?.VirtualShadows;
            if (feature == null) return true;
            bool Check(Camera camera, out int pages)
            {
                bool recorded = feature.TryGetComparisonStatistics(camera, out OmniVirtualShadowStatistics statistics);
                pages = statistics.UsedPages;
                return recorded && statistics.HasCasterCulling && pages > 0 && statistics.PendingPages == 0;
            }
            bool standardReady = Check(m_Standard, out standardPages);
            bool logarithmicReady = Check(m_Logarithmic, out logarithmicPages);
            return standardReady && logarithmicReady;
        }

        private void SynchronizeBakedLighting()
        {
            // 加算ロードで Unity がライトマップのインデックスを組み替えても、同じ画像を参照します。
            foreach (OmniComparisonSample.BakedLightingPair pair in m_Sample.BakedLighting)
            {
                Renderer source = pair.Standard;
                Renderer receiver = pair.Logarithmic;
                if (source == null || receiver == null) continue;
                if (receiver.lightmapIndex != source.lightmapIndex) receiver.lightmapIndex = source.lightmapIndex;
                if (receiver.lightmapScaleOffset != source.lightmapScaleOffset) receiver.lightmapScaleOffset = source.lightmapScaleOffset;
            }
        }

        private void OnPanelReloaded(PanelRenderer panel, VisualElement root, int version)
        {
            if (m_Root == root && m_PanelVersion == version) return;
            ClearView();
            m_Root = root;
            m_PanelVersion = version;
            if (Sample == null || root == null) return;
            BuildView(root);
#if UNITY_EDITOR
            m_EditorPanelRepaintPending = !Application.isPlaying;
#endif
        }

        private void CreateTargets()
        {
            GraphicsFormat depth = ComparisonDepthFormat;
            if (!SystemInfo.IsFormatSupported(depth, GraphicsFormatUsage.Render))
                throw new InvalidOperationException("比較には24ビット深度＋8ビットステンシルが必要です。");
            m_Cameras = new[] { m_Standard, m_Logarithmic, m_Reference.GetComponent<Camera>() };
            m_Targets = new RenderTexture[m_Cameras.Length];
            m_PreviousTargets = new RenderTexture[m_Cameras.Length];
            for (int index = 0; index < m_Cameras.Length; index++)
            {
                Camera camera = m_Cameras[index];
                camera.GetUniversalAdditionalCameraData().SetRenderer(-1);
                m_PreviousTargets[index] = camera.targetTexture;
                // 両方の GPU カメラを同じ深度形式に揃えて、Game View の設定に依存させません。
                var target = new RenderTexture(ColumnWidth, ColumnHeight, 0,
                    RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    name = camera.name + " preview",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point,
                    depthStencilFormat = depth,
                };
                m_Targets[index] = target;
                if (!target.Create())
                    throw new InvalidOperationException($"比較カメラ {camera.name} の描画先を作成できません。");
                camera.targetTexture = target;
            }
        }

        /// <summary>一時カメラ、描画先、CPU 画像を解除し、共通シーンを待機状態に戻します。</summary>
        public void Unbind()
        {
            m_PreparedGeneration = 0;
            m_PublishedGeneration = 0;
            ClearView();
            if (m_FullscreenPass != null) m_FullscreenPass.BindComparison(null, null);
            m_FullscreenPass = null;
            foreach (var (renderer, index, scaleOffset) in m_BakedLightingRestore)
            {
                if (renderer == null) continue;
                renderer.lightmapIndex = index;
                renderer.lightmapScaleOffset = scaleOffset;
            }
            m_BakedLightingRestore.Clear();
            foreach (var (renderer, forceOff) in m_ReferenceOnlyVisibility)
                if (renderer != null) renderer.forceRenderingOff = forceOff;
            m_ReferenceOnlyVisibility.Clear();
            if (m_Sample == null && m_Standard == null && m_Logarithmic == null && !m_PipelineEntered) return;

#if UNITY_EDITOR
            m_InitialEditorFramePending = false;
            m_EditorPanelRepaintPending = false;
            m_EditorVirtualShadowFrames = 0;
            UnityEditor.SceneVisibilityManager.visibilityChanged -= QueueSceneViewExclusions;
            UnityEditor.EditorApplication.delayCall -= RestoreSceneViewExclusions;
            m_SceneViewExclusions.Clear();
            foreach (GameObject target in m_HiddenInSceneView)
            {
                if (target != null) UnityEditor.SceneVisibilityManager.instance.Show(target, false);
            }
            m_HiddenInSceneView.Clear();
#endif
            if (m_Sample != null && m_Sample.TryGetComponent<OmniComparisonMotion>(out var motion))
                motion.SetComparisonTime(0);
            m_Sample = null;
            m_MotionTime = 0;
            m_MotionChanged = false;
            if (m_Output != null) m_Output.enabled = false;
            if (m_Reference != null)
            {
                m_Reference.enabled = false;
                Camera referenceCamera = m_Reference.GetComponent<Camera>();
                referenceCamera.enabled = false;
                referenceCamera.overrideSceneCullingMask = 0;
                if (m_ReferenceCameraEffects is { } effects)
                {
                    referenceCamera.allowHDR = effects.Hdr;
                    referenceCamera.GetUniversalAdditionalCameraData().renderPostProcessing = effects.PostProcessing;
                    m_ReferenceCameraEffects = null;
                }
                m_Reference.Bind(null, null);
            }

            m_StandardVirtualShadows?.Dispose();
            m_LogarithmicVirtualShadows?.Dispose();
            m_StandardVirtualShadows = null;
            m_LogarithmicVirtualShadows = null;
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

        private void ClearView()
        {
            if (m_Images != null)
            {
                foreach (Image image in m_Images)
                    // 再生成済みの旧 Image は、パネルを外れた後にカスタムスタイルを参照できません。
                    if (image?.panel != null) image.image = null;
            }
            m_Images = null;
            m_View?.RemoveFromHierarchy();
            m_View = null;
            m_ReferenceStatus = null;
        }

        private void BuildView(VisualElement root)
        {
            root.Clear();
            m_View = new VisualElement { pickingMode = PickingMode.Ignore };
            root.Add(m_View);
            root = m_View;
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
            if (m_Sample.TryGetComponent<OmniComparisonMotion>(out _))
            {
                var time = new Slider(Tr("Time (s)", "時刻（秒）"), 0f, 1f)
                {
                    name = "comparison-motion-time",
                    showInputField = true
                };
                time.style.color = Foreground;
                time.style.marginBottom = 8;
                time.SetValueWithoutNotify(m_MotionTime);
                time.RegisterValueChangedCallback(change =>
                {
                    m_MotionTime = change.newValue;
                    m_MotionChanged = true;
#if UNITY_EDITOR
                    if (!Application.isPlaying) UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
#endif
                });
                root.Add(time);
            }

            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexGrow = 1;
            root.Add(row);
            string[] titles = { Tr("Standard Unity", "標準 Unity"), Tr("Omni Logarithmic", "Omni 対数"), Tr("CPU Reference", "CPU の見本") };
            m_Images = new Image[titles.Length];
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
                m_Images[index] = image;
                image.style.flexGrow = 1;
                image.style.minHeight = 0;
                column.Add(image);
                if (index == 2)
                {
                    m_ReferenceStatus = Text(Tr("Preparing the reference…", "見本を用意しています…"), 16, Secondary);
                    m_ReferenceStatus.style.display = m_Reference.LastImage == null ? DisplayStyle.Flex : DisplayStyle.None;
                    m_ReferenceStatus.style.position = Position.Absolute;
                    m_ReferenceStatus.style.top = 64;
                    m_ReferenceStatus.style.left = 12;
                    column.Add(m_ReferenceStatus);
                }
                row.Add(column);
            }

            string detail = m_Sample.Detail;
            int depthBits = GraphicsFormatUtility.GetDepthBits(DepthFormat);
            string format = Tr($"Both GPU views use {depthBits}-bit depth and 8-bit stencil.",
                $"標準と対数は同じ{depthBits}ビット深度＋8ビットステンシルを使用。");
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
