using System.Collections.Generic;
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
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSceneHover
    {
        private static readonly Dictionary<SceneView, HoverState> States = new();

        static OmniSceneHover()
        {
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
            EditorApplication.quitting += ClearAll;
            EditorApplication.focusChanged += OnEditorFocusChanged;
            EditorApplication.hierarchyChanged += InvalidateAll;
            ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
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

            HoverState state = GetOrCreate(sceneView);
            state.PointerOverSceneCanvas = overSceneCanvas;
            state.PointerPosition = guiPosition;
            state.Invalidated = true;
            if (!overSceneCanvas || viewState == null ||
                !OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                if (!state.Pinned)
                {
                    SetTarget(sceneView, state, null, OmniPointerSurfaceStatus.Miss);
                }

                return;
            }

            if (!state.Pinned)
            {
                Refresh(sceneView, viewState, state);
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

        /// <summary>ドラッグ固定を解除し、次のRepaintで現在位置を再評価します。</summary>
        internal static void Unpin(SceneView sceneView)
        {
            if (sceneView == null || !States.TryGetValue(sceneView, out HoverState state))
            {
                return;
            }

            state.Pinned = false;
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
            if (state.Invalidated || !signature.Equals(state.Signature))
            {
                Refresh(sceneView, viewState, state);
            }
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
            OmniPointerSurfaceStatus status = OmniPointerSurfaceResolver.TryResolveTarget(
                sceneView, viewState, state.PointerPosition, out GameObject target);
            state.Signature = CameraSignature.Capture(sceneView, viewState);
            state.Invalidated = false;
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
        }

        private sealed class HoverState
        {
            internal Vector2 PointerPosition;
            internal bool PointerOverSceneCanvas;
            internal bool Pinned;
            internal bool Invalidated = true;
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
