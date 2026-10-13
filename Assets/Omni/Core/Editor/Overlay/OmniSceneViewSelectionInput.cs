using System;
using System.Collections.Generic;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>Scene Viewの左クリックをOmniが引き受ける表示経路です。</summary>
    internal enum PanelPickingRoute
    {
        None,
        SelfCentered,
        Comparison,
    }

    /// <summary>
    /// UI Toolkitパネルで確定し、GPU Pickingが利用できる次のSceneGUIへ渡す選択操作です。
    /// </summary>
    internal readonly struct PendingPanelPointerSelection
    {
        internal PendingPanelPointerSelection(
            Vector2 start,
            Vector2 end,
            EventModifiers modifiers,
            bool marquee,
            PanelPickingRoute route)
        {
            Start = start;
            End = end;
            Modifiers = modifiers;
            Marquee = marquee;
            Route = route;
        }

        internal Vector2 Start { get; }
        internal Vector2 End { get; }
        internal EventModifiers Modifiers { get; }
        internal bool Marquee { get; }
        internal PanelPickingRoute Route { get; }
    }

    /// <summary>
    /// 一つのPointerDownからMouseUpまでの座標、修飾キー、marquee判定と、
    /// 次のRepaintが一度だけ消費するpending操作を所有します。
    /// </summary>
    internal sealed class OmniSceneViewSelectionGestureState
    {
        private int m_PointerId = -1;
        private Vector2 m_Start;
        private Vector2 m_Current;
        private EventModifiers m_Modifiers;
        private bool m_MarqueeThresholdExceeded;
        private PanelPickingRoute m_Route;
        private bool m_HasPending;
        private PendingPanelPointerSelection m_Pending;

        /// <summary>現在PointerDownからMouseUpまでの操作を所有しているかを返します。</summary>
        internal bool OwnsPointer => m_PointerId >= 0 && m_Route != PanelPickingRoute.None;

        /// <summary>所有中のpointer IDです。非所有時は-1です。</summary>
        internal int PointerId => m_PointerId;

        /// <summary>所有中または確定待ちの表示経路です。</summary>
        internal PanelPickingRoute Route => OwnsPointer
            ? m_Route
            : (m_HasPending ? m_Pending.Route : PanelPickingRoute.None);

        /// <summary>開始座標です。Scene canvasのGUI point単位です。</summary>
        internal Vector2 Start => m_Start;

        /// <summary>最新座標です。Scene canvasのGUI point単位です。</summary>
        internal Vector2 Current => m_Current;

        /// <summary>最新の修飾キーです。</summary>
        internal EventModifiers Modifiers => m_Modifiers;

        /// <summary>指定pointer IDを現在の操作が所有しているかを返します。</summary>
        internal bool Owns(int pointerId) =>
            OwnsPointer && pointerId >= 0 && pointerId == m_PointerId;

        /// <summary>指定経路に、次のRepaintで消費すべき操作があるかを返します。</summary>
        internal bool HasPendingFor(PanelPickingRoute route) =>
            m_HasPending && m_Pending.Route == route;

        /// <summary>新しい左pointer操作を開始し、過去のpending操作を破棄します。</summary>
        internal void Begin(
            int pointerId,
            Vector2 start,
            EventModifiers modifiers,
            PanelPickingRoute route)
        {
            m_PointerId = pointerId;
            m_Start = start;
            m_Current = start;
            m_Modifiers = modifiers;
            m_MarqueeThresholdExceeded = false;
            m_Route = route;
            m_HasPending = false;
            m_Pending = default;
        }

        /// <summary>所有中pointerの最新座標と修飾キーを更新します。</summary>
        internal float Update(Vector2 current, EventModifiers modifiers)
        {
            m_Current = current;
            m_Modifiers = modifiers;
            float distance = Vector2.Distance(m_Start, m_Current);
            m_MarqueeThresholdExceeded |=
                distance > Omni.Logical.LinearReferenceMeshRenderer.MarqueeMinDragDistance;
            return distance;
        }

        /// <summary>
        /// MouseUpをpending操作へ変換し、active pointerだけを解放します。
        /// pendingは次のRepaintが取り出すまで保持します。
        /// </summary>
        internal bool Complete(Vector2 end, EventModifiers modifiers)
        {
            Update(end, modifiers);
            bool marquee = Omni.Logical.LinearReferenceMeshRenderer
                .ResolveSelfCenteredMarqueeForTesting(
                    m_MarqueeThresholdExceeded,
                    m_Start,
                    m_Current);
            m_Pending = new PendingPanelPointerSelection(
                m_Start,
                m_Current,
                m_Modifiers,
                marquee,
                m_Route);
            m_HasPending = true;
            ReleaseActive();
            return marquee;
        }

        /// <summary>所有中pointerから描くmarquee矩形を返します。</summary>
        internal bool TryGetActiveMarquee(out Rect rect)
        {
            rect = default;
            if (!OwnsPointer || !m_MarqueeThresholdExceeded)
            {
                return false;
            }

            rect = BuildRect(m_Start, m_Current);
            return true;
        }

        /// <summary>pending操作を一度だけ取り出します。</summary>
        internal bool TryTakePending(out PendingPanelPointerSelection pending)
        {
            pending = m_Pending;
            if (!m_HasPending)
            {
                return false;
            }

            m_HasPending = false;
            m_Pending = default;
            return true;
        }

        /// <summary>active pointerを解放し、必要ならpending操作も破棄します。</summary>
        internal void Cancel(bool clearPending)
        {
            ReleaseActive();
            if (clearPending)
            {
                m_HasPending = false;
                m_Pending = default;
            }
        }

        private void ReleaseActive()
        {
            m_PointerId = -1;
            m_MarqueeThresholdExceeded = false;
            m_Route = PanelPickingRoute.None;
        }

        private static Rect BuildRect(Vector2 start, Vector2 end)
        {
            return new Rect(
                Mathf.Min(start.x, end.x),
                Mathf.Min(start.y, end.y),
                Mathf.Abs(end.x - start.x),
                Mathf.Abs(end.y - start.y));
        }
    }

    /// <summary>
    /// SceneViewごとのUI Toolkit購読、pointer capture、gesture stateの寿命を所有します。
    /// GPU hit testと選択適用はLogicalLinearReferenceMeshRendererへ残します。
    /// </summary>
    internal static class OmniSceneViewSelectionInput
    {
        private static readonly Dictionary<SceneView, SceneViewPanelPointerRouter> s_Routers =
            new();

        /// <summary>SceneViewのpanelへ再利用routerを登録し、利用不能な経路を解除します。</summary>
        internal static void Ensure(SceneView sceneView, OmniViewState state)
        {
            if (sceneView == null)
            {
                return;
            }

            if (!s_Routers.TryGetValue(sceneView, out SceneViewPanelPointerRouter router))
            {
                router = new SceneViewPanelPointerRouter(sceneView);
                s_Routers.Add(sceneView, router);
            }

            router.EnsureRegistered();
            router.CancelIfModeUnavailable(state);
        }

        /// <summary>panel所有中のraw IMGUI drag/upを同じgestureへ合流します。</summary>
        internal static bool ObserveOwnedImguiEvent(
            SceneView sceneView,
            PanelPickingRoute route,
            Event currentEvent)
        {
            return sceneView != null &&
                s_Routers.TryGetValue(sceneView, out SceneViewPanelPointerRouter router) &&
                router.ObserveOwnedImguiEvent(currentEvent, route);
        }

        /// <summary>現在drag中のmarquee矩形を返します。</summary>
        internal static bool TryGetActiveMarquee(SceneView sceneView, out Rect rect)
        {
            rect = default;
            return sceneView != null &&
                s_Routers.TryGetValue(sceneView, out SceneViewPanelPointerRouter router) &&
                router.TryGetActiveMarquee(out rect);
        }

        /// <summary>次のRepaintが適用するpending操作を一度だけ取り出します。</summary>
        internal static bool TryTakePending(
            SceneView sceneView,
            out PendingPanelPointerSelection pending)
        {
            pending = default;
            return sceneView != null &&
                s_Routers.TryGetValue(sceneView, out SceneViewPanelPointerRouter router) &&
                router.TryTakePending(out pending);
        }

        /// <summary>すべてのpanel購読とpointer captureを解除します。</summary>
        internal static void DisposeAll()
        {
            foreach (KeyValuePair<SceneView, SceneViewPanelPointerRouter> pair in s_Routers)
            {
                pair.Value?.Dispose();
            }

            s_Routers.Clear();
        }

        private static void RemoveDetachedRouter(
            SceneView sceneView,
            SceneViewPanelPointerRouter router)
        {
            if (!ReferenceEquals(sceneView, null) &&
                s_Routers.TryGetValue(
                    sceneView,
                    out SceneViewPanelPointerRouter registered) &&
                ReferenceEquals(registered, router))
            {
                s_Routers.Remove(sceneView);
            }
        }

        private sealed class SceneViewPanelPointerRouter : IDisposable
        {
            private readonly SceneView m_SceneView;
            private readonly OmniSceneViewSelectionGestureState m_Gesture = new();
            private VisualElement m_PanelRoot;
            private IMGUIContainer m_CaptureTarget;

            internal SceneViewPanelPointerRouter(SceneView sceneView)
            {
                m_SceneView = sceneView;
            }

            internal bool ObserveOwnedImguiEvent(Event currentEvent, PanelPickingRoute route)
            {
                if (m_Gesture.HasPendingFor(route))
                {
                    return true;
                }

                if (!m_Gesture.OwnsPointer || m_Gesture.Route != route ||
                    currentEvent == null)
                {
                    return false;
                }

                EventType type = currentEvent.type == EventType.Used
                    ? currentEvent.rawType
                    : currentEvent.type;
                if (type == EventType.MouseDrag)
                {
                    float distance = m_Gesture.Update(
                        currentEvent.mousePosition,
                        currentEvent.modifiers);
                    Omni.Logical.LinearReferenceMeshRenderer.RecordPanelPointerDragDiagnostic(
                        m_Gesture.Current,
                        distance);
                    return true;
                }

                if (type == EventType.MouseUp && currentEvent.button == 0)
                {
                    int pointerId = m_Gesture.PointerId;
                    bool marquee = m_Gesture.Complete(
                        currentEvent.mousePosition,
                        currentEvent.modifiers);
                    Omni.Logical.LinearReferenceMeshRenderer.RecordPanelPointerUpDiagnostic(marquee);
                    ReleasePointerCapture(pointerId);
                    m_SceneView.Repaint();
                    return true;
                }

                if (type == EventType.Ignore)
                {
                    CancelActivePointer(clearPending: true);
                }

                return true;
            }

            internal bool TryGetActiveMarquee(out Rect rect) =>
                m_Gesture.TryGetActiveMarquee(out rect);

            internal bool TryTakePending(out PendingPanelPointerSelection pending) =>
                m_Gesture.TryTakePending(out pending);

            internal void EnsureRegistered()
            {
                VisualElement panelRoot = m_SceneView != null
                    ? m_SceneView.rootVisualElement.panel?.visualTree
                    : null;
                if (ReferenceEquals(panelRoot, m_PanelRoot))
                {
                    return;
                }

                Unregister();
                m_PanelRoot = panelRoot;
                if (m_PanelRoot == null)
                {
                    return;
                }

                RegisterCallbacks();
            }

            internal void CancelIfModeUnavailable(OmniViewState state)
            {
                PanelPickingRoute currentRoute =
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        m_SceneView,
                        state);
                bool activeRouteMatches =
                    !m_Gesture.OwnsPointer || currentRoute == m_Gesture.Route;
                bool pendingRouteMatches =
                    m_Gesture.Route == PanelPickingRoute.None ||
                    currentRoute == m_Gesture.Route;
                if (currentRoute == PanelPickingRoute.None ||
                    !activeRouteMatches ||
                    !pendingRouteMatches)
                {
                    CancelActivePointer(clearPending: true);
                }
            }

            public void Dispose()
            {
                Unregister();
                m_Gesture.Cancel(clearPending: true);
            }

            private void RegisterCallbacks()
            {
                m_PanelRoot.RegisterCallback<PointerDownEvent>(
                    OnPointerDown, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<PointerMoveEvent>(
                    OnPointerMove, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<PointerLeaveEvent>(OnPointerLeave);
                m_PanelRoot.RegisterCallback<PointerUpEvent>(
                    OnPointerUp, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<PointerCancelEvent>(
                    OnPointerCancel, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<PointerCaptureOutEvent>(
                    OnPointerCaptureOut, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
            }

            /// <summary>
            /// 軸ギズモ（Orientation Overlay）の中の左クリックかを返します。クリックするとUnityが
            /// 入力イベント無しで姿勢をアニメーションするため、監視へ知らせます（UB-010）。
            /// </summary>
            private bool IsOrientationGizmoClick(PointerDownEvent pointerEvent)
            {
                if (pointerEvent == null || pointerEvent.button != 0 || m_SceneView == null ||
                    !(pointerEvent.target is VisualElement target))
                {
                    return false;
                }

                if (m_SceneView.overlayCanvas == null)
                {
                    return false;
                }

                foreach (UnityEditor.Overlays.Overlay overlay in m_SceneView.overlayCanvas.overlays)
                {
                    if (overlay != null &&
                        string.Equals(overlay.id, "Orientation", StringComparison.Ordinal))
                    {
                        return overlay.displayed &&
                               IsDescendantOf(target, overlay.rootVisualElement);
                    }
                }

                return false;
            }

            private void OnPointerDown(PointerDownEvent pointerEvent)
            {
                if (IsOrientationGizmoClick(pointerEvent))
                {
                    Omni.Editor.Diagnostics.OmniInvariantMonitor
                        .NotifyOrientationGizmoAnimationStarted(m_SceneView);
                }

                UpdateHover(pointerEvent?.target as VisualElement, pointerEvent?.position ?? Vector2.zero);
                IMGUIContainer canvas = pointerEvent?.target as IMGUIContainer;
                bool targetIsSceneCanvas = canvas != null &&
                    IsDescendantOf(canvas, m_SceneView?.rootVisualElement);
                OmniViewState state = m_SceneView != null
                    ? OmniViewStateRegistry.GetOrCreate(m_SceneView)
                    : null;
                PanelPickingRoute route =
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingRoute(
                        m_SceneView,
                        state);
                Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPickingLayout(
                    m_SceneView,
                    route,
                    out int pickingControl,
                    out bool layoutMatches,
                    out bool cachedLayoutMatches,
                    out bool cachedCaptureEligible,
                    out int cachedNearestControl);
                bool alreadyOwned = m_Gesture.OwnsPointer ||
                    Omni.Logical.LinearReferenceMeshRenderer.IsPickingControlOwned(
                        route,
                        m_SceneView);
                int hotControl = GUIUtility.hotControl;
                int nearestControl =
                    Omni.Logical.LinearReferenceMeshRenderer.ResolvePanelPointerNearestForTesting(
                        cachedLayoutMatches,
                        cachedCaptureEligible,
                        cachedNearestControl,
                        HandleUtility.nearestControl);
                bool shouldCapture =
                    Omni.Logical.LinearReferenceMeshRenderer.ShouldCapturePanelPointerForTesting(
                        pointerEvent?.button ?? -1,
                        pointerEvent?.altKey ?? false,
                        targetIsSceneCanvas,
                        route != PanelPickingRoute.None,
                        layoutMatches,
                        alreadyOwned,
                        hotControl,
                        pickingControl,
                        nearestControl);
                Omni.Logical.LinearReferenceMeshRenderer.RecordPanelPointerEvaluationDiagnostic(
                    DescribeTarget(
                        pointerEvent?.target as VisualElement,
                        m_SceneView?.rootVisualElement),
                    targetIsSceneCanvas,
                    route != PanelPickingRoute.None,
                    layoutMatches,
                    alreadyOwned,
                    hotControl,
                    pickingControl,
                    nearestControl,
                    shouldCapture,
                    route);

                if (!shouldCapture)
                {
                    return;
                }

                m_CaptureTarget = canvas;
                Vector2 start = ToCanvasPosition(canvas, pointerEvent.position);
                m_Gesture.Begin(
                    pointerEvent.pointerId,
                    start,
                    BuildModifiers(pointerEvent),
                    route);
                m_CaptureTarget.CapturePointer(m_Gesture.PointerId);
                Omni.Logical.LinearReferenceMeshRenderer.RecordPanelPointerDownDiagnostic(start);

                Consume(pointerEvent);
            }

            private void OnPointerMove(PointerMoveEvent pointerEvent)
            {
                UpdateHover(pointerEvent?.target as VisualElement, pointerEvent?.position ?? Vector2.zero);
                if (!m_Gesture.Owns(pointerEvent?.pointerId ?? -1))
                {
                    return;
                }

                Vector2 current =
                    ToCanvasPosition(m_CaptureTarget, pointerEvent.position);
                float distance = m_Gesture.Update(
                    current,
                    BuildModifiers(pointerEvent));
                Omni.Logical.LinearReferenceMeshRenderer.RecordPanelPointerDragDiagnostic(
                    m_Gesture.Current,
                    distance);
                m_SceneView.Repaint();
                Consume(pointerEvent);
            }

            private void OnPointerUp(PointerUpEvent pointerEvent)
            {
                UpdateHover(pointerEvent?.target as VisualElement, pointerEvent?.position ?? Vector2.zero);
                if (!m_Gesture.Owns(pointerEvent?.pointerId ?? -1) ||
                    pointerEvent.button != 0)
                {
                    return;
                }

                int pointerId = m_Gesture.PointerId;
                Vector2 end = ToCanvasPosition(m_CaptureTarget, pointerEvent.position);
                bool marquee = m_Gesture.Complete(
                    end,
                    BuildModifiers(pointerEvent));
                Omni.Logical.LinearReferenceMeshRenderer.RecordPanelPointerUpDiagnostic(marquee);

                ReleasePointerCapture(pointerId);
                m_SceneView.Repaint();
                Consume(pointerEvent);
            }

            private void OnPointerCancel(PointerCancelEvent pointerEvent)
            {
                if (!m_Gesture.Owns(pointerEvent?.pointerId ?? -1))
                {
                    return;
                }

                CancelActivePointer(clearPending: true);
                Consume(pointerEvent);
            }

            private void OnPointerLeave(PointerLeaveEvent pointerEvent)
            {
                if (ReferenceEquals(pointerEvent?.target, m_PanelRoot))
                {
                    OmniSceneHover.Clear(m_SceneView);
                }
            }

            private void OnPointerCaptureOut(PointerCaptureOutEvent pointerEvent)
            {
                if (m_Gesture.OwnsPointer &&
                    pointerEvent != null &&
                    pointerEvent.pointerId == m_Gesture.PointerId)
                {
                    CancelActivePointer(clearPending: true);
                }
            }

            private void OnDetachFromPanel(DetachFromPanelEvent detachEvent)
            {
                // 子のラベル更新はパネル破棄ではありません。
                // 確定待ちのクリックはpanel root自体のdetach時だけ破棄します。
                if (!ReferenceEquals(detachEvent.target, m_PanelRoot))
                {
                    return;
                }

                CancelActivePointer(clearPending: true);
                OmniSceneHover.Remove(m_SceneView);
                m_PanelRoot = null;
                RemoveDetachedRouter(m_SceneView, this);
            }

            private void CancelActivePointer(bool clearPending)
            {
                int pointerId = m_Gesture.PointerId;
                m_Gesture.Cancel(clearPending);
                ReleasePointerCapture(pointerId);
            }

            private void ReleasePointerCapture(int pointerId)
            {
                IMGUIContainer target = m_CaptureTarget;
                m_CaptureTarget = null;
                if (target != null &&
                    pointerId >= 0 &&
                    target.HasPointerCapture(pointerId))
                {
                    target.ReleasePointer(pointerId);
                }
            }

            private void Unregister()
            {
                CancelActivePointer(clearPending: true);
                if (m_PanelRoot == null)
                {
                    return;
                }

                m_PanelRoot.UnregisterCallback<PointerDownEvent>(
                    OnPointerDown, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<PointerMoveEvent>(
                    OnPointerMove, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<PointerLeaveEvent>(OnPointerLeave);
                m_PanelRoot.UnregisterCallback<PointerUpEvent>(
                    OnPointerUp, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<PointerCancelEvent>(
                    OnPointerCancel, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<PointerCaptureOutEvent>(
                    OnPointerCaptureOut, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
                m_PanelRoot = null;
            }

            private void UpdateHover(VisualElement target, Vector2 panelPosition)
            {
                IMGUIContainer canvas = target as IMGUIContainer;
                bool targetIsSceneCanvas = canvas != null &&
                    IsDescendantOf(canvas, m_SceneView?.rootVisualElement);
                if (!targetIsSceneCanvas)
                {
                    OmniSceneHover.Clear(m_SceneView);
                    return;
                }

                OmniViewState state = m_SceneView != null
                    ? OmniViewStateRegistry.GetOrCreate(m_SceneView)
                    : null;
                OmniSceneHover.TrackPointer(
                    m_SceneView,
                    state,
                    ToCanvasPosition(canvas, panelPosition),
                    overSceneCanvas: true);
            }

            private static bool IsDescendantOf(
                VisualElement element,
                VisualElement expectedAncestor)
            {
                for (VisualElement current = element;
                     current != null;
                     current = current.parent)
                {
                    if (ReferenceEquals(current, expectedAncestor))
                    {
                        return true;
                    }
                }

                return false;
            }

            private static string DescribeTarget(
                VisualElement element,
                VisualElement sceneViewRoot)
            {
                if (element == null)
                {
                    return "<null>";
                }

                var parts = new List<string>(6);
                for (VisualElement current = element;
                     current != null && parts.Count < 6;
                     current = current.parent)
                {
                    parts.Add(
                        $"{current.GetType().Name}#{current.name ?? string.Empty}" +
                        (ReferenceEquals(current, sceneViewRoot)
                            ? "[SceneRoot]"
                            : string.Empty));
                }

                return string.Join(" <- ", parts);
            }

            private static Vector2 ToCanvasPosition(
                VisualElement canvas,
                Vector3 panelPosition)
            {
                return canvas != null
                    ? canvas.WorldToLocal(new Vector2(panelPosition.x, panelPosition.y))
                    : new Vector2(panelPosition.x, panelPosition.y);
            }

            private static EventModifiers BuildModifiers(IPointerEvent pointerEvent)
            {
                EventModifiers modifiers = EventModifiers.None;
                if (pointerEvent.shiftKey)
                {
                    modifiers |= EventModifiers.Shift;
                }

                if (pointerEvent.ctrlKey)
                {
                    modifiers |= EventModifiers.Control;
                }

                if (pointerEvent.commandKey)
                {
                    modifiers |= EventModifiers.Command;
                }

                if (pointerEvent.altKey)
                {
                    modifiers |= EventModifiers.Alt;
                }

                return modifiers;
            }

            private static void Consume(EventBase pointerEvent)
            {
                // Scene View本体のnative pickingへ入力が降りることだけを防ぎます。
                pointerEvent.StopPropagation();
                (pointerEvent.target as VisualElement)
                    ?.focusController
                    ?.IgnoreEvent(pointerEvent);
            }
        }
    }
}
