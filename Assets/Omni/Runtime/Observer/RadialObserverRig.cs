using System;
using System.Collections.Generic;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Observer
{
    /// <summary>
    /// <see cref="RadialCamera"/>が見ている「変形後の世界」を、別のカメラ（観察枠）から外側へ引いて見るためのRigです。
    /// <para>
    /// 観察枠のCameraには<see cref="RadialCamera"/>を付けません。<see cref="RadialGlobalWarpSourceRegistry"/>へ
    /// 「ワープ中心＝ソースのRadialCamera」「仮想論理視点＝Pivotがソース位置C、PhysicalPivotがこのRigの原点」と登録し、
    /// 比較表示と同じ契約（対象だけを<c>C+F(P-C)</c>へ圧縮し、視点Eは物理位置のまま）で描かせます。
    /// </para>
    /// <para>
    /// Rig配下は有限な描画空間です（原点がC）。LogicalTransformを付けないため、Cinemachineと同居できます。
    /// Rig自体は動かさず、Cへの追従はPivot（論理）側で行います。既定ではPlayモードだけで動作します。
    /// <see cref="RunInEditMode"/>をオンにしたRigだけ、Editモードでも登録と枠の表示を行います（オフのRigはEditモードで何も変えません）。
    /// </para>
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    [AddComponentMenu("Omni/Radial Observer Rig")]
    public sealed class RadialObserverRig : MonoBehaviour
    {
        [Tooltip("ワープ中心と曲線を借りるRadialCamera。未設定ならMainCamera、無ければシーン内の有効なRadialCameraを探します。")]
        [SerializeField] private RadialCamera m_Source;

        [Tooltip("Cからカメラまでの距離をRadialの尺度S（RadialSettings.RadialScale、1で固定）の何倍にするか。")]
        [SerializeField, Range(5f, 200f)] private float m_DistanceInScale = 40f;

        [SerializeField] private ObserverLayoutPreset m_Layout = ObserverLayoutPreset.OrbitWipe;
        [SerializeField] private ObserverCorner m_Corner = ObserverCorner.BottomRight;

        [Tooltip("OrbitWipeの周回枠の一辺（画面幅・高さに対する比）。")]
        [SerializeField, Range(0.05f, 1f)] private float m_OrbitWipeArea = 0.3f;

        [Tooltip("FixedGrid／Combinedが占めるブロックの一辺（画面幅・高さに対する比）。")]
        [SerializeField, Range(0.1f, 1f)] private float m_GridArea = 0.6f;

        [Tooltip("観察枠のCamera.depthの基準。主カメラより大きくします。")]
        [SerializeField] private float m_BaseDepth = 10f;

        [Tooltip("Observerカリングに通常の視錐台も含めます（Scene Viewの比較表示と同じ設定）。")]
        [SerializeField] private bool m_IncludeUnwarpedCullingVolume = true;

        [Tooltip("Editモード（Playしていないとき）でも観察枠を登録・表示します。オフならPlayモードだけで動作します。")]
        [SerializeField] private bool m_RunInEditMode;

        [Tooltip("全枠が共有する注視点。Rig直下の子です。")]
        [SerializeField] private global::UnityEngine.Transform m_Focus;

        [SerializeField] private RadialObserverSlot[] m_Slots = Array.Empty<RadialObserverSlot>();

        private readonly Rect[] m_Rects = new Rect[RadialObserverLayout.SlotCount];
        private readonly bool[] m_Visible = new bool[RadialObserverLayout.SlotCount];
        private Func<Camera, Omni.Logical.SceneViewRenderContext> m_ContextProvider;
        private RadialCamera m_ActiveSource;
        private RadialCamera m_RegisteredSource;
        private ObserverFrame m_Frame;
        private bool m_HasFrame;
        private float m_NextSourceSearchTime;
        private bool m_NoSourceWarningShown;
        private bool m_DisabledSourceWarningShown;
        private RadialCamera m_DisabledSource;
        private Vector3 m_FocusVelocity;
        private Vector3 m_FocusSmoothed;
        private bool m_HasFocusSmoothed;
        // 登録・枠の表示を始めているか（Editモードで動かさないRigは、OnDisableでも枠のCameraを変えない）。
        private bool m_Running;

        /// <summary>注視点（Rig原点＝Cに対する変形後の位置）の親Transformです。</summary>
        public global::UnityEngine.Transform Focus => m_Focus;

        /// <summary>ソースのRadialCameraが存在するが無効なとき、その参照です（それ以外はnull）。</summary>
        internal RadialCamera DisabledSource => m_DisabledSource;

        /// <summary>現在のソースRadialCameraです。見つからなければnull。</summary>
        public RadialCamera ActiveSource => m_ActiveSource;

        /// <summary>Cからカメラまでの距離をSの何倍にするかです。</summary>
        public float DistanceInScale
        {
            get => m_DistanceInScale;
            set => m_DistanceInScale = value;
        }

        /// <summary>Editモード（Playしていないとき）でも動作するかです。既定はオフ（Playモードだけ）。</summary>
        public bool RunInEditMode
        {
            get => m_RunInEditMode;
            set => m_RunInEditMode = value;
        }

        /// <summary>今動作すべきか（Playモード、または<see cref="RunInEditMode"/>がオン）。</summary>
        private bool ShouldRun => Application.isPlaying || m_RunInEditMode;

        public ObserverLayoutPreset Layout
        {
            get => m_Layout;
            set => m_Layout = value;
        }

        public ObserverCorner Corner
        {
            get => m_Corner;
            set => m_Corner = value;
        }

        /// <summary>直近のフレームで有効な枠取り結果を得られているかを返します。</summary>
        public bool TryGetFrame(out ObserverFrame frame)
        {
            frame = m_Frame;
            return m_HasFrame;
        }

        /// <summary>コードからRigを構成します（Prefab生成とテスト用）。</summary>
        public void Configure(
            global::UnityEngine.Transform focus, RadialObserverSlot[] slots, RadialCamera source = null)
        {
            m_Focus = focus;
            m_Slots = slots ?? Array.Empty<RadialObserverSlot>();
            m_Source = source;
        }

        private void OnEnable()
        {
            if (ShouldRun)
            {
                Begin();
            }
        }

        private void OnDisable()
        {
            End();
        }

        private void Update()
        {
            Tick();
        }

        /// <summary>
        /// 毎フレームの更新です。動作すべきでない間（EditモードでRunInEditModeがオフ）は何もしません。
        /// Editモードで設定をオンにすれば始め、オフにすれば登録を外して枠を消します。
        /// </summary>
        internal void Tick()
        {
            if (!ShouldRun)
            {
                End();
                return;
            }

            if (!m_Running)
            {
                Begin();
                return;
            }

            Refresh();
        }

        private void Begin()
        {
            m_Running = true;
            m_ContextProvider = ProvideContext;
            m_HasFrame = false;
            m_HasFocusSmoothed = false;
            m_NoSourceWarningShown = false;
            if (m_Focus == null)
            {
                Debug.LogError(
                    OmniL10n.Tr("[Omni] Radial Observer Rig '{0}' has no Focus transform.", name), this);
            }

            Refresh();
        }

        private void End()
        {
            if (!m_Running)
            {
                return;
            }

            m_Running = false;
            UnregisterAll();
            m_ActiveSource = null;
            m_RegisteredSource = null;
            m_HasFrame = false;
            m_ContextProvider = null;
            SetSlotsEnabled(false);
        }

        internal void Refresh()
        {
            m_ActiveSource = ResolveSource();
            if (m_ActiveSource != null)
            {
                m_DisabledSourceWarningShown = false;
                m_DisabledSource = null;
            }

            if (m_ActiveSource == null)
            {
                // ソースが無い間は観察枠を表示せず、登録も外す（観察カメラは標準描画へ戻る）。
                if (m_RegisteredSource != null)
                {
                    UnregisterAll();
                    m_RegisteredSource = null;
                }

                m_HasFrame = false;
                SetSlotsEnabled(false);
                return;
            }

            if (m_RegisteredSource != m_ActiveSource)
            {
                RegisterAll(m_ActiveSource);
                m_RegisteredSource = m_ActiveSource;
            }

            ApplyLayout();
            UpdateFrame();
        }

        private RadialCamera ResolveSource()
        {
            if (m_Source != null)
            {
                if (m_Source.enabled && m_Source.gameObject.activeInHierarchy)
                {
                    return m_Source;
                }

                ReportDisabledSource(m_Source);
                return null;
            }

            if (m_ActiveSource != null && m_ActiveSource.enabled &&
                m_ActiveSource.gameObject.activeInHierarchy)
            {
                return m_ActiveSource;
            }

            if (Time.unscaledTime < m_NextSourceSearchTime)
            {
                return null;
            }

            m_NextSourceSearchTime = Time.unscaledTime + 0.5f;
            Camera main = Camera.main;
            if (main != null && main.TryGetComponent(out RadialCamera onMain))
            {
                if (onMain.enabled)
                {
                    return onMain;
                }

                ReportDisabledSource(onMain);
                return null;
            }

            RadialCamera found = FindFirstObjectByType<RadialCamera>();
            if (found == null)
            {
                m_DisabledSource = null;
                if (!m_NoSourceWarningShown)
                {
                    m_NoSourceWarningShown = true;
                    Debug.LogWarning(
                        OmniL10n.Tr(
                            "[Omni] Radial Observer Rig '{0}' found no RadialCamera to observe.", name),
                        this);
                }

                return null;
            }

            if (found.enabled)
            {
                return found;
            }

            ReportDisabledSource(found);
            return null;
        }

        /// <summary>
        /// ソースのRadialCameraが存在するが無効なとき、枠が消える理由を利用者へ伝えます
        /// （Radial OFFの間は観察する変形後の世界が無いため、枠は表示しません）。
        /// </summary>
        private void ReportDisabledSource(RadialCamera source)
        {
            m_DisabledSource = source;
            if (m_DisabledSourceWarningShown)
            {
                return;
            }

            m_DisabledSourceWarningShown = true;
            Debug.LogWarning(
                OmniL10n.Tr(
                    "[Omni] RadialCamera on '{0}' is disabled, so Radial Observer Rig '{1}' shows nothing. " +
                    "Enable Radial (F8 / RadialCameraToggle) to observe the warped world.",
                    source.name, name),
                this);
        }

        private void OnGUI()
        {
            if (!m_Running || m_DisabledSource == null)
            {
                return;
            }

            GUI.Label(
                new Rect(Screen.width - 420f, Screen.height - 28f, 410f, 24f),
                OmniL10n.Tr("Radial is OFF - enable it (F8) to show the observer view."));
        }

        private void RegisterAll(RadialCamera source)
        {
            RadialWarpSource warpSource = RadialWarpSource.Observer(
                source, includeUnwarpedCullingVolume: m_IncludeUnwarpedCullingVolume);
            for (int i = 0; i < m_Slots.Length; i++)
            {
                Camera slotCamera = m_Slots[i] != null ? m_Slots[i].Camera : null;
                if (slotCamera != null && slotCamera.TryGetComponent(out RadialCamera _))
                {
                    // RadialCameraが付いた観察Cameraは、自身がワープ中心（Owner）になり観察が成立しない。
                    Debug.LogWarning(
                        OmniL10n.Tr(
                            "[Omni] Observer camera '{0}' has a RadialCamera and would become its own warp " +
                            "center. Remove it; the rig borrows the warp source through the registry.",
                            slotCamera.name),
                        slotCamera);
                    continue;
                }

                RadialGlobalWarpSourceRegistry.Register(slotCamera, in warpSource, m_ContextProvider);
            }
        }

        private void UnregisterAll()
        {
            for (int i = 0; i < m_Slots.Length; i++)
            {
                Camera slotCamera = m_Slots[i] != null ? m_Slots[i].Camera : null;
                RadialGlobalWarpSourceRegistry.Unregister(slotCamera);
            }
        }

        private void SetSlotsEnabled(bool enabledState)
        {
            for (int i = 0; i < m_Slots.Length; i++)
            {
                Camera slotCamera = m_Slots[i] != null ? m_Slots[i].Camera : null;
                if (slotCamera != null)
                {
                    slotCamera.enabled = enabledState;
                }
            }
        }

        private void ApplyLayout()
        {
            RadialObserverLayout.Compute(
                m_Layout, m_Corner, m_OrbitWipeArea, m_GridArea, m_Rects, m_Visible);
            for (int i = 0; i < m_Slots.Length; i++)
            {
                RadialObserverSlot slot = m_Slots[i];
                Camera slotCamera = slot != null ? slot.Camera : null;
                if (slotCamera == null)
                {
                    continue;
                }

                int index = slot.Index;
                bool visible = m_Visible[index];
                if (visible)
                {
                    slotCamera.rect = m_Rects[index];
                    slotCamera.depth = m_BaseDepth + index;
                }

                if (slotCamera.enabled != visible)
                {
                    slotCamera.enabled = visible;
                }
            }
        }

        private void UpdateFrame()
        {
            if (!Omni.Logical.RenderPose.TryResolve(
                    m_ActiveSource.transform, out Omni.Logical.RenderPose centerPose) ||
                !centerPose.TryGetPosition(out Omni.Logical.Position3 center))
            {
                m_HasFrame = false;
                return;
            }

            m_Frame = RadialObserverFraming.CreateFixedDistanceFrame(
                RadialSettings.RadialScale, m_DistanceInScale);

            m_HasFrame = true;

            if (m_Focus != null)
            {
                var focus = new Vector3(m_Frame.Focus.x, m_Frame.Focus.y, m_Frame.Focus.z);
                if (!m_HasFocusSmoothed)
                {
                    m_FocusSmoothed = focus;
                    m_FocusVelocity = Vector3.zero;
                    m_HasFocusSmoothed = true;
                }
                else
                {
                    m_FocusSmoothed = Vector3.SmoothDamp(
                        m_FocusSmoothed, focus, ref m_FocusVelocity, 0.4f, float.PositiveInfinity,
                        Time.unscaledDeltaTime);
                }

                m_Focus.localPosition = m_FocusSmoothed;
            }
        }

        /// <summary>
        /// 描画のたびに呼ばれる仮想論理視点です。Pivotは描画時点のソース位置C、PhysicalPivotはこのRigの原点です。
        /// 観察カメラのEyeは <c>C + (camera.position − rig.position)</c> になり、比較モードで視点は物理位置のまま保たれます。
        /// </summary>
        private Omni.Logical.SceneViewRenderContext ProvideContext(Camera camera)
        {
            RadialCamera source = m_ActiveSource;
            if (source == null ||
                !Omni.Logical.RenderPose.TryResolve(source.transform, out Omni.Logical.RenderPose pose) ||
                !pose.TryGetPosition(out Omni.Logical.Position3 center))
            {
                return Omni.Logical.SceneViewRenderContext.None;
            }

            return new Omni.Logical.SceneViewRenderContext(
                in center, transform.position, isComparisonMode: true);
        }
    }
}
