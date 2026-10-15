using System.Collections.Generic;
using Omni.Editor.Performance;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Scene Viewごとのポインター位置、最前面ホバー対象、Pan中の固定対象を保持します。
    /// </summary>
    /// <remarks>
    /// EarthToMoonを含むOmni管理Scene Viewの補助表示です。Selectionは変更せず、
    /// ポインター移動かカメラ投影の変更時だけGPU Pickingを更新します。
    /// ポインター移動は1回のEditor更新へまとめ、視点操作（Orbit／Dolly／RMB回転・飛行／Wheel）や
    /// Scene Viewの補間などで視点が連続して動く間は、更新も輪郭描画も止めて、
    /// 動きが止まった後に1回だけ更新します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSceneHover
    {
        private static readonly Dictionary<SceneView, HoverState> States = new();
        private static readonly List<SceneView> PendingScratch = new();
        private static bool s_RefreshSuppressedForDiagnostics;
        private static bool s_PumpRegistered;
        private static bool s_NavigationActiveForTesting;

        // 視点が連続して動いている間は、操作の種類を問わず（Scene Viewの補間、Unity標準操作を含む）
        // hover判定を止めます。連続とは、この間隔以内に視点が2回以上変わったことです。
        private const double CameraMotionWindowSeconds = 0.25d;

        // 視点の最後の変化からこの時間が経てば、動きが止まったとみなします。
        private const double CameraQuietSeconds = 0.12d;

        static OmniSceneHover()
        {
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
            EditorApplication.quitting += ClearAll;
            EditorApplication.focusChanged += OnEditorFocusChanged;
            EditorApplication.hierarchyChanged += InvalidateAll;
            ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
            EditorApplication.playModeStateChanged += _ => ResetDiagnosticOverrides();
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => InvalidateAll();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => InvalidateAll();
        }

        /// <summary>UI Toolkitで観測した最新ポインターを反映します。</summary>
        internal static void TrackPointer(
            SceneView sceneView,
            OmniViewState viewState,
            Vector2 guiPosition,
            bool overSceneCanvas)
        {
            if (sceneView == null)
            {
                return;
            }

            TrackPointerCount++;
            HoverState state = GetOrCreate(sceneView);
            state.PointerOverSceneCanvas = overSceneCanvas;
            state.PointerPosition = guiPosition;
            state.Invalidated = true;
            state.PointerChanged = true;
            if (!overSceneCanvas || viewState == null ||
                !OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                state.RefreshPending = false;
                if (!state.Pinned)
                {
                    SetTarget(sceneView, state, null, OmniPointerSurfaceStatus.Miss);
                }

                return;
            }

            if (!state.Pinned)
            {
                if (s_RefreshSuppressedForDiagnostics)
                {
                    SetTarget(sceneView, state, null, OmniPointerSurfaceStatus.Miss);
                    return;
                }

                // 1フレームに複数届くポインター移動ごとにGPU Pickingを走らせず、
                // 次のEditor更新で最新位置に対して1回だけ判定します。
                state.ViewState = viewState;
                state.RefreshPending = true;
                EnsurePump();
            }
        }

        /// <summary>中ドラッグ中は開始時に掴んだ対象へ輪郭を固定します。</summary>
        internal static void Pin(SceneView sceneView, GameObject target)
        {
            if (sceneView == null)
            {
                return;
            }

            HoverState state = GetOrCreate(sceneView);
            state.Pinned = true;
            SetTarget(
                sceneView,
                state,
                target,
                target != null ? OmniPointerSurfaceStatus.Hit : OmniPointerSurfaceStatus.Miss);
        }

        /// <summary>
        /// ドラッグ固定を解除し、次のRepaintで現在位置を再評価します。
        /// ドラッグ中はポインター移動がUI Toolkitから届かず、保持している位置が開始位置のまま残るため
        /// （UB-051）、終了位置が分かる場合は渡して、古い位置で再評価しないようにします。
        /// </summary>
        internal static void Unpin(SceneView sceneView, Vector2? endGuiPosition = null)
        {
            if (sceneView == null || !States.TryGetValue(sceneView, out HoverState state))
            {
                return;
            }

            state.Pinned = false;
            if (endGuiPosition.HasValue)
            {
                state.PointerPosition = endGuiPosition.Value;
                state.PointerOverSceneCanvas = true;
                state.PointerChanged = true;
            }

            state.Invalidated = true;
            sceneView.Repaint();
        }

        /// <summary>カメラ・投影変更後のRepaintで、静止ポインターの対象を更新します。</summary>
        internal static void RefreshIfNeeded(SceneView sceneView, OmniViewState viewState)
        {
            if (sceneView?.camera == null || viewState == null ||
                !States.TryGetValue(sceneView, out HoverState state) || state.Pinned ||
                !state.PointerOverSceneCanvas ||
                !OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                return;
            }

            CameraSignature signature = CameraSignature.Capture(sceneView, viewState);
            ObserveCameraMotion(state, in signature);
            bool cameraChanged = !signature.Equals(state.Signature);
            if (state.Invalidated || cameraChanged)
            {
                state.ViewState = viewState;
                if (IsNavigating(sceneView, viewState, state))
                {
                    // 視点操作中は判定を止めます。視点が動く間に対象を残すと、輪郭の
                    // IDマスクがフレームごとに描き直されるため、動いた時点で対象を外し、
                    // 操作が終わった後に1回だけ判定します。
                    if (cameraChanged)
                    {
                        SetTarget(sceneView, state, null, OmniPointerSurfaceStatus.Miss);
                    }

                    state.RefreshPending = true;
                    EnsurePump();
                    return;
                }

                OmniSceneViewPerformanceDiagnostics.RecordRefreshReason(
                    state.PointerChanged,
                    cameraChanged,
                    state.Invalidated);
                if (s_RefreshSuppressedForDiagnostics)
                {
                    SetTarget(sceneView, state, null, OmniPointerSurfaceStatus.Miss);
                    return;
                }
                Refresh(sceneView, viewState, state);
            }
        }

        /// <summary>
        /// 視点操作が進行中、または視点が連続して動いているかを返します。Panは対象を固定するため
        /// ここには含めません（<see cref="Pin"/>）。
        /// </summary>
        private static bool IsNavigating(
            SceneView sceneView,
            OmniViewState viewState,
            HoverState state)
        {
            return s_NavigationActiveForTesting ||
                OmniSceneNavigationGestureRouter.IsGestureActive(sceneView) ||
                OmniSceneNavigationGestureRouter.IsWheelBurstActive(sceneView) ||
                OmniSpaceLookDriver.IsActive(sceneView) ||
                (viewState != null && viewState.FlightWasFlying) ||
                IsCameraInMotion(state);
        }

        /// <summary>Repaintごとに視点の変化を観測し、連続して動いているかを記録します。</summary>
        private static void ObserveCameraMotion(HoverState state, in CameraSignature signature)
        {
            if (signature.Equals(state.Observed))
            {
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            state.CameraChangeStreak = now - state.LastCameraChangeTime <= CameraMotionWindowSeconds
                ? state.CameraChangeStreak + 1
                : 1;
            state.LastCameraChangeTime = now;
            state.Observed = signature;
        }

        private static bool IsCameraInMotion(HoverState state)
        {
            return state.CameraChangeStreak >= 2 &&
                EditorApplication.timeSinceStartup - state.LastCameraChangeTime < CameraQuietSeconds;
        }

        private static void EnsurePump()
        {
            if (!s_PumpRegistered)
            {
                s_PumpRegistered = true;
                EditorApplication.update += PumpPendingRefreshes;
            }
        }

        private static void ReleasePump()
        {
            if (s_PumpRegistered)
            {
                s_PumpRegistered = false;
                EditorApplication.update -= PumpPendingRefreshes;
            }
        }

        /// <summary>
        /// 保留中のhover判定をEditor更新ごとに最大1回実行します。視点操作中の保留は
        /// 操作が終わるまで持ち越し、終了後の最初の更新で1回だけ判定します。
        /// </summary>
        private static void PumpPendingRefreshes()
        {
            PendingScratch.Clear();
            foreach (KeyValuePair<SceneView, HoverState> pair in States)
            {
                if (pair.Value.RefreshPending)
                {
                    PendingScratch.Add(pair.Key);
                }
            }

            bool deferred = false;
            for (int i = 0; i < PendingScratch.Count; i++)
            {
                SceneView sceneView = PendingScratch[i];
                if (!States.TryGetValue(sceneView, out HoverState state))
                {
                    continue;
                }

                if (sceneView == null || sceneView.camera == null || state.Pinned ||
                    !state.PointerOverSceneCanvas || state.ViewState == null ||
                    s_RefreshSuppressedForDiagnostics ||
                    !OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
                {
                    state.RefreshPending = false;
                    continue;
                }

                if (IsNavigating(sceneView, state.ViewState, state))
                {
                    deferred = true;
                    continue;
                }

                OmniSceneViewPerformanceDiagnostics.RecordRefreshReason(
                    state.PointerChanged,
                    !CameraSignature.Capture(sceneView, state.ViewState).Equals(state.Signature),
                    state.Invalidated);
                Refresh(sceneView, state.ViewState, state);
            }

            PendingScratch.Clear();
            if (!deferred)
            {
                ReleasePump();
            }
        }

        /// <summary>
        /// 計測セッション中だけhover refreshを止め、Overlay自体の負荷と分離します。
        /// </summary>
        internal static bool SetRefreshSuppressedForDiagnostics(bool suppressed)
        {
            bool previous = s_RefreshSuppressedForDiagnostics;
            s_RefreshSuppressedForDiagnostics = suppressed;
            if (suppressed)
            {
                foreach (KeyValuePair<SceneView, HoverState> pair in States)
                {
                    if (!pair.Value.Pinned)
                    {
                        SetTarget(pair.Key, pair.Value, null, OmniPointerSurfaceStatus.Miss);
                    }
                }
            }
            return previous;
        }

        internal static bool IsRefreshSuppressedForDiagnostics =>
            s_RefreshSuppressedForDiagnostics;

        /// <summary>診断用に、UI Toolkitのポインター移動を受けた累計回数を返します（UB-051）。</summary>
        internal static int TrackPointerCount { get; private set; }

        /// <summary>診断用に、hover判定（GPU Picking）を実行した累計回数を返します。</summary>
        internal static int RefreshCount { get; private set; }

        /// <summary>
        /// 視点操作中のhover抑止を、実入力なしで検証するためだけに強制します。
        /// 実際の操作中判定（gesture／Wheel／RMB回転／自由飛行）は変更しません。
        /// </summary>
        internal static bool SetNavigationActiveForTesting(bool active)
        {
            bool previous = s_NavigationActiveForTesting;
            s_NavigationActiveForTesting = active;
            return previous;
        }

        /// <summary>現在描くべきホバー対象を返します。</summary>
        internal static bool TryGetTarget(SceneView sceneView, out GameObject target)
        {
            target = null;
            if (sceneView == null || !States.TryGetValue(sceneView, out HoverState state) ||
                state.Target == null)
            {
                return false;
            }

            target = state.Target;
            return true;
        }

        /// <summary>Scene View外またはUI上へ移動したときに輪郭を消します。</summary>
        internal static void Clear(SceneView sceneView)
        {
            if (sceneView == null || !States.TryGetValue(sceneView, out HoverState state))
            {
                return;
            }

            state.PointerOverSceneCanvas = false;
            state.Invalidated = true;
            state.RefreshPending = false;
            if (!state.Pinned)
            {
                SetTarget(sceneView, state, null, OmniPointerSurfaceStatus.Miss);
            }
        }

        /// <summary>破棄されたScene Viewの状態とGPU輪郭資源を解放します。</summary>
        internal static void Remove(SceneView sceneView)
        {
            if (sceneView == null)
            {
                return;
            }

            States.Remove(sceneView);
            Omni.Editor.Viewport.OmniHoverOutlineRenderer.ReleaseSceneView(sceneView);
        }

        private static void Refresh(
            SceneView sceneView,
            OmniViewState viewState,
            HoverState state)
        {
            OmniPointerSurfaceStatus status;
            GameObject target;
            RefreshCount++;
            using (OmniSceneViewPerformanceDiagnostics.HoverRefresh.Auto())
            {
                status = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                    sceneView, viewState, state.PointerPosition, out target);
            }
            OmniSceneViewPerformanceDiagnostics.RecordHoverResult(
                status == OmniPointerSurfaceStatus.Hit,
                status == OmniPointerSurfaceStatus.Unavailable);
            state.Signature = CameraSignature.Capture(sceneView, viewState);
            state.Invalidated = false;
            state.PointerChanged = false;
            state.RefreshPending = false;
            SetTarget(
                sceneView,
                state,
                status == OmniPointerSurfaceStatus.Hit ? target : null,
                status);
        }

        private static void SetTarget(
            SceneView sceneView,
            HoverState state,
            GameObject target,
            OmniPointerSurfaceStatus status)
        {
            bool changed = state.Target != target || state.Status != status;
            state.Target = target;
            state.Status = status;
            if (changed)
            {
                sceneView.Repaint();
            }
        }

        private static HoverState GetOrCreate(SceneView sceneView)
        {
            if (!States.TryGetValue(sceneView, out HoverState state))
            {
                state = new HoverState();
                States.Add(sceneView, state);
            }

            return state;
        }

        private static void InvalidateAll()
        {
            foreach (HoverState state in States.Values)
            {
                state.Invalidated = true;
            }
        }

        private static void OnObjectChangesPublished(ref ObjectChangeEventStream _)
        {
            InvalidateAll();
        }

        private static void OnEditorFocusChanged(bool focused)
        {
            if (!focused)
            {
                ClearAll();
            }
        }

        private static void ClearAll()
        {
            States.Clear();
            PendingScratch.Clear();
            ReleasePump();
            ResetDiagnosticOverrides();
        }

        private static void ResetDiagnosticOverrides()
        {
            s_RefreshSuppressedForDiagnostics = false;
            s_NavigationActiveForTesting = false;
        }

        private sealed class HoverState
        {
            internal Vector2 PointerPosition;
            internal bool PointerOverSceneCanvas;
            internal bool Pinned;
            internal bool Invalidated = true;
            internal bool PointerChanged;
            internal bool RefreshPending;
            internal OmniViewState ViewState;
            internal CameraSignature Observed;
            internal double LastCameraChangeTime = double.NegativeInfinity;
            internal int CameraChangeStreak;
            internal GameObject Target;
            internal OmniPointerSurfaceStatus Status = OmniPointerSurfaceStatus.Miss;
            internal CameraSignature Signature;
        }

        private readonly struct CameraSignature : System.IEquatable<CameraSignature>
        {
            private readonly Vector3 m_Position;
            private readonly Quaternion m_Rotation;
            private readonly Matrix4x4 m_Projection;
            private readonly int m_PixelWidth;
            private readonly int m_PixelHeight;
            private readonly Omni.Logical.Position3 m_ContextPivot;
            private readonly Vector3 m_ContextPhysicalPivot;
            private readonly bool m_Radial;
            private readonly bool m_ExploreFromSceneView;
            private readonly SceneViewWarpMode m_Mode;
            private readonly OmniMeshDisplayMode m_StandardDisplayMode;
            private readonly OmniMeshDisplayMode m_RadialDisplayMode;
            private readonly bool m_ConnectionWireEnabled;

            private CameraSignature(SceneView sceneView, OmniViewState state)
            {
                Camera camera = sceneView.camera;
                m_Position = camera.transform.position;
                m_Rotation = camera.transform.rotation;
                m_Projection = camera.projectionMatrix;
                m_PixelWidth = camera.pixelWidth;
                m_PixelHeight = camera.pixelHeight;
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(camera);
                m_ContextPivot = context.Pivot;
                m_ContextPhysicalPivot = context.PhysicalPivot;
                m_Radial = state != null && state.IsRadialSceneViewActive;
                m_ExploreFromSceneView = state != null && state.ExploreFromSceneView;
                m_Mode = state?.SceneViewMode ?? SceneViewWarpMode.Unity;
                m_StandardDisplayMode =
                    state?.StandardDisplayMode ?? OmniMeshDisplayMode.None;
                m_RadialDisplayMode =
                    state?.RadialDisplayMode ?? OmniMeshDisplayMode.None;
                m_ConnectionWireEnabled =
                    state != null && state.ConnectionWireEnabled;
            }

            internal static CameraSignature Capture(SceneView sceneView, OmniViewState state) =>
                sceneView?.camera != null ? new CameraSignature(sceneView, state) : default;

            public bool Equals(CameraSignature other)
            {
                return m_Position == other.m_Position &&
                    m_Rotation == other.m_Rotation &&
                    m_Projection == other.m_Projection &&
                    m_PixelWidth == other.m_PixelWidth &&
                    m_PixelHeight == other.m_PixelHeight &&
                    m_ContextPivot.Equals(other.m_ContextPivot) &&
                    m_ContextPhysicalPivot == other.m_ContextPhysicalPivot &&
                    m_Radial == other.m_Radial &&
                    m_ExploreFromSceneView == other.m_ExploreFromSceneView &&
                    m_Mode == other.m_Mode &&
                    m_StandardDisplayMode == other.m_StandardDisplayMode &&
                    m_RadialDisplayMode == other.m_RadialDisplayMode &&
                    m_ConnectionWireEnabled == other.m_ConnectionWireEnabled;
            }
        }
    }
}
