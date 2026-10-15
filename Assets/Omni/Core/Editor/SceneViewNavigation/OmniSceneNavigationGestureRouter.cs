using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Diagnostics;
using Omni.Editor.Diagnostics;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewOrtho;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni.Localization;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>Omniが所有するScene Viewドラッグ操作の種類です。</summary>
    internal enum OmniNavigationGestureKind
    {
        None,
        Pan,
        Orbit,
        Dolly,
    }

    /// <summary>表示方式ごとにMouseDown時に固定するPan責務です。</summary>
    internal enum OmniNavigationPanPolicy
    {
        SelfCenteredLogical,
        LogOrthographic,
        /// <summary>基準カメラRを中心に写像する外部Observerの透視表示。表面点をカーソルへ1:1で追従させます。</summary>
        ObserverRadialPerspective,
        CameraRelativeNative,
        UnityNative,
    }

    /// <summary>
    /// MMB Pan中の実カーソル差分と、画面端折り返し後の仮想差分を保持します。
    /// </summary>
    internal struct OmniPointerDeltaState
    {
        internal Vector2 StartPosition;
        internal Vector2 PreviousPosition;
        internal Vector2 TotalDelta;
        internal float EventToGuiScale;
        internal bool HasEventToGuiScale;
        internal bool UsesVirtualDelta;

        /// <summary>MouseDown時のScene View GUI座標から追跡状態を作ります。</summary>
        internal OmniPointerDeltaState(Vector2 startPosition)
        {
            StartPosition = startPosition;
            PreviousPosition = startPosition;
            TotalDelta = Vector2.zero;
            EventToGuiScale = 1f;
            HasEventToGuiScale = false;
            UsesVirtualDelta = false;
        }
    }

    /// <summary>
    /// Omni Overlayが表示されているScene Viewだけで、Pan / Orbit / Dolly / Wheelを
    /// 共通Logicalアンカー基準へ統一する入力ルーターです。
    /// </summary>
    /// <remarks>
    /// RMBクラッチとWASDはUnity標準を維持し、RMB回転だけは
    /// <see cref="OmniSpaceLookDriver"/>が設定されたWorld／View回転基準で処理します。
    /// すべてのOmni操作は開始時にアンカーと姿勢を固定します。
    /// そのためドラッグ中のSelection変更、AltのKeyUp、カーソルのScene View外への移動では基準が飛びません。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSceneNavigationGestureRouter
    {
        private const float ViewportInteriorPixels = 1f;
        private const float MarkerRadiusPixels = 5f;

        private static readonly Dictionary<SceneView, RouterState> States = new();
        private static readonly Dictionary<SceneView, HashSet<string>> ReportedFailures = new();

        /// <summary>
        /// 実OS入力検証が、Routerによるcapture成立後の入力だけを観測する診断イベントです。
        /// </summary>
        internal static event Action<SceneView, OmniNavigationGestureKind, EventType>
            GestureInputObserved;

        static OmniSceneNavigationGestureRouter()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ClearAll;
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
            EditorApplication.quitting -= ClearAll;
            EditorApplication.quitting += ClearAll;
            EditorApplication.focusChanged -= OnEditorFocusChanged;
            EditorApplication.focusChanged += OnEditorFocusChanged;
        }

        /// <summary>Overlay表示状態を操作ゲートへ反映します。</summary>
        internal static void SetNavigatorOverlayVisible(SceneView sceneView, bool visible)
        {
            if (!SetNavigatorGateVisibleWithoutPersisting(sceneView, visible))
            {
                return;
            }

            // 操作ゲートだけを切り替えると、非表示を要求してもOverlayのVisualElementが
            // パネル上に残り、Scene canvasへのPickingを遮ります。公開Overlay APIの
            // displayedと同期して、falseではレイアウトとhit testingの両方から除外します。
            if (sceneView.TryGetOverlay(
                    OmniSceneOverlay.OverlayId,
                    out UnityEditor.Overlays.Overlay overlay) &&
                overlay.displayed != visible)
            {
                overlay.displayed = visible;
            }
        }

        /// <summary>
        /// 操作ゲートだけを閉じます。<see cref="UnityEditor.Overlays.Overlay.displayed"/>には
        /// 一切触れません。
        /// </summary>
        /// <remarks>
        /// Overlay自身が破棄される瞬間
        /// （<see cref="Omni.Editor.Overlay.OmniSceneOverlay.OnWillBeDestroyed"/>。ドメイン
        /// リロードやScene遷移のたびに発生）に<see cref="SetNavigatorOverlayVisible"/>を呼ぶと、
        /// Unityがウィンドウレイアウトへ永続化する<c>Overlay.displayed=false</c>を書いてしまいます。
        /// <see cref="Omni.Editor.State.OmniViewState.OverlayHidden"/>の唯一の書き手は
        /// <c>OmniSceneOverlay.OnCreated</c>で、次回Editor起動時にオーバーレイが非表示で
        /// 復元されると対数レンダリングが気付かれないまま恒久的にOFFへ落ちます
        /// （<c>RadialGlobalEditorDriver.ResolveDriver</c>が<c>OverlayHidden</c>を最優先で
        /// 見るため）。破棄時はナビゲーション操作ゲートを閉じるだけで十分で、表示状態の
        /// 永続化には関与しません。
        /// </remarks>
        internal static void CloseNavigatorGateWithoutPersisting(SceneView sceneView)
        {
            SetNavigatorGateVisibleWithoutPersisting(sceneView, visible: false);
        }

        /// <summary>
        /// Overlayの永続表示値には触れず、指定Scene ViewのOmni操作ゲートだけを同期します。
        /// </summary>
        internal static bool SetNavigatorGateVisibleWithoutPersisting(
            SceneView sceneView,
            bool visible)
        {
            return CloseOrOpenNavigatorGate(sceneView, visible);
        }

        private static bool CloseOrOpenNavigatorGate(SceneView sceneView, bool visible)
        {
            if (sceneView == null)
            {
                return false;
            }

            RouterState state = GetState(sceneView);
            if (!visible)
            {
                CancelGesture(
                    sceneView, state,
                    OmniL10n.Tr("Ended the operation because the overlay was hidden."));
                CancelSuppressedAltMiddle(state);
                OmniFreeFlightDriver.Cancel(sceneView, OmniViewStateRegistry.GetOrCreate(sceneView));
                OmniSpaceLookDriver.Cancel(sceneView);
                OmniCameraFlyModeContextGuard.PrepareForOverlayHidden(sceneView);
                OrthoIdentityRegionHandle.Cancel(OmniViewStateRegistry.GetOrCreate(sceneView));
                state.HasWheelAnchor = false;
                state.HasDeferredWheelAnchor = false;
                state.HasWheelSession = false;
            }

            state.OverlayVisible = visible;
            state.Diagnostic = visible
                ? OmniL10n.Tr("Navigator: ready")
                : OmniL10n.Tr("Navigator: overlay hidden (native navigation)");
            return true;
        }

        /// <summary>指定Scene ViewでOmni固有ナビゲーションを処理してよいか返します。</summary>
        internal static bool IsNavigatorOverlayVisible(SceneView sceneView)
        {
            return sceneView != null &&
                States.TryGetValue(sceneView, out RouterState state) &&
                state.OverlayVisible;
        }

        /// <summary>
        /// 進行中のPanが最後に処理したMouseDragのGUI総移動量を返します。Panが途中で取り消された
        /// （フォーカス喪失など）ことを、テストが姿勢の誤差と区別して検出するために使います。
        /// </summary>
        internal static bool TryGetActivePanPointerDeltaForTesting(
            SceneView sceneView,
            out Vector2 totalDelta)
        {
            totalDelta = default;
            if (sceneView == null ||
                !States.TryGetValue(sceneView, out RouterState state) ||
                state.Gesture == null ||
                state.Gesture.Kind != OmniNavigationGestureKind.Pan)
            {
                return false;
            }

            totalDelta = state.Gesture.Pointer.TotalDelta;
            return true;
        }

        /// <summary>Scene View回帰テスト向けに、表示proxyを含まないWheel状態を返します。</summary>
        internal static bool TryGetWheelStateForTesting(
            SceneView sceneView,
            out WheelStateSnapshot snapshot)
        {
            snapshot = default;
            if (sceneView == null ||
                !States.TryGetValue(sceneView, out RouterState state) ||
                !state.HasWheelSession)
            {
                return false;
            }

            snapshot = new WheelStateSnapshot(
                state.WheelTotalSteps,
                state.WheelAccumulator,
                state.WheelAtApproachLimit,
                state.WheelStartEye,
                state.WheelLastEye);
            return true;
        }

        /// <summary>
        /// Navigatorが論理正本を直接更新するジェスチャーを現在所有しているか返します。
        /// </summary>
        /// <remarks>
        /// この間の<see cref="Omni.Logical.SceneViewViewportController.PivotWritePath"/>は、操作経路ではなく
        /// Scene View物理proxyの表現方法です。安全域を跨いで切り替わっても、Routerは生の
        /// Unity pivot差分を吸収せず論理正本を直接更新するため、旧I5の「経路不変」監視は適用しません。
        /// </remarks>
        internal static bool IsGestureActive(SceneView sceneView)
        {
            return sceneView != null &&
                States.TryGetValue(sceneView, out RouterState state) &&
                state.Gesture != null;
        }

        /// <summary>
        /// Wheelの連続入力（burst）がまだ続いているか返します。最後のWheelから
        /// <see cref="OmniNavigationMath.WheelBurstMaximumIntervalSeconds"/>以内なら継続中です。
        /// </summary>
        /// <remarks>
        /// Wheelはgestureを持たず、終了を示すイベントもありません。視点が動き続ける間は
        /// hover更新を止めるための操作中判定として、アンカー表示と同じ時間窓を使います。
        /// </remarks>
        internal static bool IsWheelBurstActive(SceneView sceneView)
        {
            return sceneView != null &&
                States.TryGetValue(sceneView, out RouterState state) &&
                state.HasWheelAnchor &&
                EditorApplication.timeSinceStartup - state.LastWheelTime <=
                    OmniNavigationMath.WheelBurstMaximumIntervalSeconds;
        }

        /// <summary>
        /// 直近に完了したOrbitで実際に論理正本へ適用した差分Quaternionを返します。
        /// </summary>
        /// <remarks>
        /// Scene Viewの表示Quaternionをfloatで再合成せず、同じ高精度差分の共役で
        /// 正本を戻す必要がある診断・検証のための短命なView別状態です。次のOrbit開始時、
        /// View破棄時、Domain Reload時には無効化されます。
        /// </remarks>
        internal static bool TryGetLastCompletedOrbitRotation(
            SceneView sceneView, out Omni.Logical.Quaternion appliedRotation)
        {
            appliedRotation = Omni.Logical.Quaternion.Identity;
            if (sceneView == null ||
                !States.TryGetValue(sceneView, out RouterState state) ||
                !state.HasLastCompletedOrbitRotation)
            {
                return false;
            }

            appliedRotation = state.LastCompletedOrbitRotation;
            return true;
        }
        /// <summary>Overlay表示用の直近ナビゲーション診断を返します。</summary>
        internal static bool TryGetDiagnostics(SceneView sceneView, out string diagnostic)
        {
            diagnostic = string.Empty;
            if (sceneView != null &&
                States.TryGetValue(sceneView, out RouterState state) &&
                !string.IsNullOrEmpty(state.Diagnostic))
            {
                diagnostic = state.Diagnostic;
                return true;
            }

            return false;
        }

        /// <summary>テスト用に、指定Scene Viewの直近ナビゲーション診断を置き換えます。</summary>
        internal static void SetDiagnosticForTesting(SceneView sceneView, string diagnostic)
        {
            GetState(sceneView).Diagnostic = diagnostic;
        }

        /// <summary>テスト用に、指定Scene Viewのルーター状態を破棄します。</summary>
        internal static void RemoveStateForTesting(SceneView sceneView)
        {
            if (sceneView != null)
            {
                States.Remove(sceneView);
            }
        }

        /// <summary>Scene切替などで未完了ジェスチャーを安全に解放します。</summary>
        internal static void ResetAll()
        {
            OmniCameraFlyModeContextGuard.PrepareForStateChange();
            foreach (RouterState state in States.Values)
            {
                SceneView sceneView = state.SceneView;
                CancelGesture(
                    sceneView, state,
                    OmniL10n.Tr("Ended the operation due to a Scene View state change."));
                CancelSuppressedAltMiddle(state);
                if (sceneView != null)
                {
                    OrthoIdentityRegionHandle.Cancel(OmniViewStateRegistry.GetOrCreate(sceneView));
                    OmniFreeFlightDriver.Cancel(
                        sceneView, OmniViewStateRegistry.GetOrCreate(sceneView));
                    OmniSpaceLookDriver.Cancel(sceneView);
                }

                state.HasWheelAnchor = false;
                state.HasDeferredWheelAnchor = false;
                state.HasWheelSession = false;
                state.WheelAccumulator = 0d;
            }
        }

        /// <summary>現在のScene GUIイベントを統一ナビゲーションとして処理します。</summary>
        internal static bool TryHandleSceneGui(SceneView sceneView, OmniViewState viewState, bool capturePanOnly = false)
        {
            using var gestureScope = OmniPerformanceMarkers.SceneViewNavigationGesture.Auto();
            if (sceneView?.camera == null || viewState == null || Event.current == null)
            {
                return false;
            }

            // Layout/MouseDown/Dragで同じ順にIDを確保します。
            int controlId = GUIUtility.GetControlID("OmniNavigationGesture".GetHashCode(), FocusType.Passive);
            RouterState state = GetState(sceneView);
            Event current = Event.current;
            // before/duringの両callbackで毎イベント同じ順序のIDを確保します。
            // MMB PanとAlt+RMB DollyはMouseDown時に標準入力より先にcaptureします。
            if (capturePanOnly &&
                current.button != 2 &&
                !(current.button == 1 && current.alt) &&
                state.Gesture?.Kind != OmniNavigationGestureKind.Pan &&
                state.Gesture?.Kind != OmniNavigationGestureKind.Dolly &&
                !state.SuppressAltMiddleUntilMouseUp)
            {
                return false;
            }

            state.ControlId = controlId;
            if (!state.OverlayVisible)
            {
                CancelGesture(
                    sceneView, state,
                    OmniL10n.Tr("Ended the operation because the overlay was hidden."));
                CancelSuppressedAltMiddle(state);
                return false;
            }

            if (TryHandleSuppressedAltMiddle(sceneView, state, current))
            {
                return true;
            }

            if (current.type == EventType.Repaint)
            {
                DrawAnchorMarker(state);
            }

            if (state.Gesture != null)
            {
                try
                {
                    return HandleActiveGesture(sceneView, viewState, state, current);
                }
                catch (Exception exception)
                {
                    CancelGesture(
                        sceneView, state,
                        OmniL10n.Tr("Ended the operation after an input exception."));
                    Debug.LogException(exception);
                    if (current.type != EventType.Used)
                    {
                        current.Use();
                    }
                    return true;
                }
            }

            if (current.type == EventType.ScrollWheel)
            {
                // RMB自由飛行中のホイールは速度の変更に任せる（ズームにしない）。
                return ShouldFlightOwnWheel(
                        Omni.Logical.SceneViewViewportController.IsNativeFlying(sceneView),
                        OmniFreeFlightDriver.IsRmbHeld(sceneView))
                    ? false
                    : TryHandleWheel(sceneView, viewState, state, current);
            }

            if (current.type != EventType.MouseDown ||
                GUIUtility.hotControl != 0 ||
                !IsInsideViewport(sceneView.camera, current.mousePosition))
            {
                return false;
            }

            OmniNavigationGestureKind kind = ResolveGestureKind(current);
            if (kind == OmniNavigationGestureKind.Pan)
            {
                OmniNavigationPanPolicy panPolicy =
                    ResolvePanPolicy(sceneView, viewState);
                if (panPolicy == OmniNavigationPanPolicy.CameraRelativeNative ||
                    panPolicy == OmniNavigationPanPolicy.UnityNative)
                {
                    // Unity標準SceneViewのスクリーンXY Panへ委譲します。
                    return false;
                }
            }
            return kind != OmniNavigationGestureKind.None &&
                TryBeginGesture(sceneView, viewState, state, current, kind);
        }

        internal static OmniNavigationPanPolicy ResolvePanPolicy(
            SceneView sceneView,
            OmniViewState viewState)
        {
            if (sceneView?.camera == null || viewState == null)
            {
                return OmniNavigationPanPolicy.UnityNative;
            }

            if (viewState.IsRadialSceneViewActive && !viewState.ExploreFromSceneView)
            {
                // 外部Observerの透視は、写像空間で表面点をカーソルへ追従させます。
                // 正投影だけはUnity標準Panへ委譲します。
                return sceneView.camera.orthographic
                    ? OmniNavigationPanPolicy.CameraRelativeNative
                    : OmniNavigationPanPolicy.ObserverRadialPerspective;
            }

            if (OmniNavigationProjection.IsLogOrthographic(sceneView, viewState))
            {
                return OmniNavigationPanPolicy.LogOrthographic;
            }

            // Navigator表示中のMMBは標準表示でもLogical正本を直接動かします。
            // 表面までの奥行きから画面1:1の移動量を解き、Unityのpivot距離へ
            // 暗黙に置き換わることを防ぎます。
            return OmniNavigationPanPolicy.SelfCenteredLogical;
        }

        /// <summary>
        /// Omni Navigator表示中のAlt+MMBをMouseDownからMouseUpまで消費し、
        /// Unity標準Panにも選択Transformにも渡しません。
        /// </summary>
        private static bool TryHandleSuppressedAltMiddle(
            SceneView sceneView,
            RouterState state,
            Event current)
        {
            if (state.SuppressAltMiddleUntilMouseUp)
            {
                if (current.rawType == EventType.MouseUp && current.button == 2)
                {
                    CancelSuppressedAltMiddle(state);
                    if (current.type != EventType.Used)
                    {
                        current.Use();
                    }

                    sceneView.Repaint();
                    return true;
                }

                if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
                {
                    CancelSuppressedAltMiddle(state);
                    current.Use();
                    sceneView.Repaint();
                    return true;
                }

                if (current.type == EventType.Ignore &&
                    !UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                {
                    CancelSuppressedAltMiddle(state);
                    return false;
                }

                if ((current.rawType == EventType.MouseDown ||
                     current.rawType == EventType.MouseDrag) &&
                    current.button == 2)
                {
                    if (current.type != EventType.Used)
                    {
                        current.Use();
                    }

                    return true;
                }

                return false;
            }

            if (current.type != EventType.MouseDown ||
                current.button != 2 ||
                !current.alt ||
                GUIUtility.hotControl != 0 ||
                !IsInsideViewport(sceneView.camera, current.mousePosition))
            {
                return false;
            }

            state.SuppressAltMiddleUntilMouseUp = true;
            state.SuppressedAltMiddleControlId = state.ControlId;
            GUIUtility.hotControl = state.SuppressedAltMiddleControlId;
            state.Diagnostic = OmniL10n.Tr("Navigator: Alt+MMB disabled");
            current.Use();
            sceneView.Repaint();
            return true;
        }

        /// <summary>Alt+MMBの無効操作が保持する入力所有権を解放します。</summary>
        private static void CancelSuppressedAltMiddle(RouterState state)
        {
            if (state == null || !state.SuppressAltMiddleUntilMouseUp)
            {
                return;
            }

            if (state.SuppressedAltMiddleControlId > 0 &&
                GUIUtility.hotControl == state.SuppressedAltMiddleControlId)
            {
                GUIUtility.hotControl = 0;
            }

            state.SuppressAltMiddleUntilMouseUp = false;
            state.SuppressedAltMiddleControlId = 0;
        }

        private static bool TryBeginGesture(
            SceneView sceneView,
            OmniViewState viewState,
            RouterState state,
            Event current,
            OmniNavigationGestureKind kind)
        {
            OmniNavigationAnchor anchor;
            OmniPointerSurfaceStatus panSurfaceStatus = OmniPointerSurfaceStatus.Miss;
            bool deferToUnity = false;
            bool anchorResolved = kind == OmniNavigationGestureKind.Pan
                ? OmniNavigationAnchorResolver.TryResolvePan(
                    sceneView,
                    viewState,
                    current.mousePosition,
                    out anchor,
                    out panSurfaceStatus)
                : kind == OmniNavigationGestureKind.Orbit
                    ? OmniNavigationAnchorResolver.TryResolveOrbit(
                        sceneView, viewState, current.mousePosition,
                        out anchor, out deferToUnity)
                : OmniNavigationAnchorResolver.TryResolve(
                    sceneView, viewState, current.mousePosition,
                    out anchor, out deferToUnity);
            if (deferToUnity)
            {
                return false;
            }
            if (!anchorResolved ||
                !Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                    sceneView, out Omni.Logical.Position3 startEye))
            {
                ReportFailure(
                    sceneView,
                    state,
                    kind == OmniNavigationGestureKind.Pan &&
                    panSurfaceStatus == OmniPointerSurfaceStatus.Unavailable
                        ? "pointer-surface-unavailable"
                        : "anchor-resolution",
                    kind == OmniNavigationGestureKind.Pan &&
                    panSurfaceStatus == OmniPointerSurfaceStatus.Unavailable
                        ? OmniL10n.Tr("Pointer surface picking is unavailable for this frame.")
                        : OmniL10n.Tr("Could not resolve the anchor or logical camera position."),
                    OmniL10n.Tr("Return the projection to a valid position and try again."));
                return false;
            }

            Camera camera = sceneView.camera;
            Camera effectiveWarpCamera =
                Omni.Logical.WarpCameraSelection.Resolve(viewState);
            float pixelsPerPoint = Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f);
            var gesture = new Gesture
            {
                Kind = kind,
                Button = current.button,
                ControlId = state.ControlId,
                Anchor = anchor,
                StartMousePosition =
                    kind == OmniNavigationGestureKind.Pan ||
                    kind == OmniNavigationGestureKind.Dolly
                    ? current.mousePosition
                    : ClampToViewport(camera, current.mousePosition),
                StartRotation = NormalizeRotation(sceneView.rotation),
                StartEye = startEye,
                StartPivotDistance = sceneView.cameraDistance,
                StartOrthographicSize = camera.orthographicSize,
                ExpectedOrthographicSize = camera.orthographicSize,
                Orthographic = camera.orthographic,
                PixelWidth = camera.pixelWidth,
                PixelHeight = camera.pixelHeight,
                PointerViewportWidth =
                    camera.pixelWidth / pixelsPerPoint,
                PointerViewportHeight =
                    camera.pixelHeight / pixelsPerPoint,
                StartPixelsPerPoint = pixelsPerPoint,
                StartPanCameraPosition = camera.transform.position,
                StartPanCameraRight = camera.transform.right,
                StartPanCameraUp = camera.transform.up,
                StartPanCameraForward = camera.transform.forward,
                StartPanAspect = camera.aspect,
                StartPanFieldOfView = camera.fieldOfView,
                StartProjectionMatrix = camera.projectionMatrix,
                Curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(viewState),
                Radial = camera.orthographic
                    ? OmniNavigationProjection.IsLogOrthographic(sceneView, viewState)
                    : viewState.IsRadialSceneViewActive,
                Observer = viewState.IsRadialSceneViewActive &&
                    !viewState.ExploreFromSceneView,
                StartWarpCamera = effectiveWarpCamera,
                StartSceneViewMode = viewState.SceneViewMode,
                StartExploreFromSceneView = viewState.ExploreFromSceneView,
                StartViewSize = sceneView.size,
                Pointer = new OmniPointerDeltaState(current.mousePosition),
            };
            gesture.SelfCenteredRadialPerspective =
                gesture.Radial && !gesture.Orthographic &&
                viewState.ExploreFromSceneView;
            if (kind == OmniNavigationGestureKind.Pan &&
                gesture.Observer && !gesture.Orthographic)
            {
                // 外部Observerの写像中心は開始時のRで固定し、MouseDragごとに読み直しません。
                gesture.HasObserverCenter =
                    Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                        viewState, sceneView,
                        Omni.Logical.SceneViewRenderContext.None,
                        out gesture.ObserverCenter);
            }

            if (camera.orthographic &&
                OmniOrthoNavigationFrame.TryCreate(sceneView, viewState, out OmniOrthoNavigationFrame frame))
            {
                gesture.HasOrthoLogFrame = true;
                gesture.OrthoLogFrame = frame;
            }

            bool ready = kind switch
            {
                OmniNavigationGestureKind.Pan => TryBeginPan(gesture),
                OmniNavigationGestureKind.Orbit => TryBeginOrbit(sceneView, gesture),
                OmniNavigationGestureKind.Dolly => true,
                _ => false,
            };
            if (!ready)
            {
                ReportFailure(
                    sceneView, state, "gesture-begin",
                    OmniL10n.Tr("Could not set up the projection plane at the start."),
                    OmniL10n.Tr("Bring the target into view and try again."));
                return false;
            }

            if (kind == OmniNavigationGestureKind.Orbit)
            {
                state.HasLastCompletedOrbitRotation = false;
                state.LastCompletedOrbitRotation = Omni.Logical.Quaternion.Identity;
            }

            state.Gesture = gesture;
            if (kind == OmniNavigationGestureKind.Pan)
            {
                OmniSceneHover.Pin(sceneView, anchor.Target as GameObject);
            }
            GUIUtility.hotControl = gesture.ControlId;
            if (UsesRelativePointerCapture(kind))
            {
                // OSカーソルを画面端で折り返し、Scene View外へ向かうドラッグでも
                // Event.deltaを受け続けます。Complete/Cancelで必ず0へ戻します。
                EditorGUIUtility.SetWantsMouseJumping(1);
                gesture.CapturesRelativePointer = true;
            }
            GestureInputObserved?.Invoke(sceneView, kind, EventType.MouseDown);
            SetDiagnostic(state, kind, anchor, OmniL10n.Tr("started"));
            current.Use();
            sceneView.Repaint();
            return true;
        }

        internal static bool UsesRelativePointerCapture(
            OmniNavigationGestureKind kind)
        {
            return kind == OmniNavigationGestureKind.Pan ||
                kind == OmniNavigationGestureKind.Dolly;
        }

        private static bool TryBeginPan(Gesture gesture)
        {
            if (gesture.HasOrthoLogFrame)
            {
                // 対数正投影は選択アンカーの開始GUI座標からEyeを直接解くため、
                // 押下地点の逆投影可否をジェスチャー開始条件にしません。
                return true;
            }

            if (!TryCreateStartPanRay(gesture, gesture.StartMousePosition, out Ray ray))
            {
                return false;
            }
            gesture.PanPlane = new Plane(
                gesture.StartPanCameraForward, gesture.Anchor.DisplayPosition);
            if (!gesture.PanPlane.Raycast(ray, out float distance) ||
                !float.IsFinite(distance))
            {
                return false;
            }

            gesture.StartPanPhysicalPoint = ray.GetPoint(distance);
            return IsFinite(gesture.StartPanPhysicalPoint);
        }

        /// <summary>ジェスチャー開始時に固定したカメラ投影でPan用レイを作ります。</summary>
        private static bool TryCreateStartPanRay(
            Gesture gesture,
            Vector2 guiPosition,
            out Ray ray)
        {
            // Event.mousePosition は GUI ポイント、Camera.pixelWidth/Height は描画ピクセルです。
            // ジェスチャー開始時の倍率で統一し、表示倍率が 1 以外でも表面点と
            // カーソルの描画ピクセル移動量を一致させます。
            Vector2 pixelPosition = guiPosition * gesture.StartPixelsPerPoint;
            return OmniNavigationMath.TryCreatePanRay(
                pixelPosition,
                gesture.PixelWidth,
                gesture.PixelHeight,
                gesture.StartPanCameraPosition,
                gesture.StartPanCameraRight,
                gesture.StartPanCameraUp,
                gesture.StartPanCameraForward,
                gesture.Orthographic,
                gesture.StartOrthographicSize,
                gesture.StartPanAspect,
                gesture.StartPanFieldOfView,
                out ray);
        }

        private static bool TryBeginOrbit(SceneView sceneView, Gesture gesture)
        {
            gesture.OrbitPresentation = Omni.Logical.SceneViewViewportController.CaptureOrbitPresentation(
                sceneView, gesture.Anchor.Position, gesture.StartEye);
            gesture.TrackballCenter = gesture.Anchor.GuiPosition;
            return OmniNavigationMath.TryProjectTrackballPoint(
                gesture.StartMousePosition,
                gesture.TrackballCenter,
                sceneView.camera.pixelWidth,
                sceneView.camera.pixelHeight,
                out gesture.StartTrackballVector);
        }

        private static bool HandleActiveGesture(
            SceneView sceneView,
            OmniViewState viewState,
            RouterState state,
            Event current)
        {
            Gesture gesture = state.Gesture;
            if (gesture == null)
            {
                return false;
            }

            if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
            {
                if (gesture.Kind == OmniNavigationGestureKind.Orbit && gesture.OrbitPresentation.Enabled)
                {
                    // Escapeだけは開始時の連続位置へ復元し、capture喪失時は確定済み姿勢を維持します。
                    sceneView.size = gesture.StartViewSize;
                    Omni.Logical.SceneViewViewportController.TryApplyTrackballOrbitAroundTarget(
                        sceneView, TrackballOrbitTargetMode.ActiveSelection, gesture.Anchor.Position,
                        gesture.StartEye, gesture.StartRotation, gesture.StartPivotDistance,
                        gesture.StartRotation, gesture.OrbitPresentation, out _);
                }
                CancelGesture(sceneView, state, OmniL10n.Tr("Canceled the operation with Escape."));
                current.Use();
                return true;
            }

            if (current.type == EventType.Ignore && !UnityEditorInternal.InternalEditorUtility.isApplicationActive)
            {
                CancelGesture(
                    sceneView, state,
                    OmniL10n.Tr("Ended the operation because input focus was lost."));
                return false;
            }

            if (!IsGestureStillValid(sceneView, gesture))
            {
                ReportFailure(
                    sceneView, state, "gesture-invalidated",
                    OmniL10n.Tr("The target, projection mode, or viewport changed during the operation."),
                    OmniL10n.Tr("Kept the last confirmed pose and ended the operation."));
                CancelGesture(sceneView, state, OmniL10n.Tr("Ended because the target changed."));
                return false;
            }

            // MouseUpはcapture喪失後でも最優先で完了させ、mouse jumpingを確実に戻します。
            if (current.rawType == EventType.MouseUp && current.button == gesture.Button)
            {
                CompleteGesture(sceneView, state, current.mousePosition);
                if (current.type != EventType.Used) current.Use();
                return true;
            }
            if (GUIUtility.hotControl != gesture.ControlId)
            {
                ReportFailure(
                    sceneView, state, "hot-control-lost",
                    OmniL10n.Tr("Another Scene View handle took input ownership."),
                    OmniL10n.Tr("Kept the last confirmed pose and ended the operation."));
                CancelGesture(sceneView, state, OmniL10n.Tr("Ended because input ownership was lost."));
                return false;
            }
            if (current.type == EventType.MouseUp && current.button == gesture.Button)
            {
                CompleteGesture(sceneView, state, current.mousePosition);
                current.Use();
                return true;
            }

            if (current.type != EventType.MouseDrag)
            {
                // Altを離してもMouseDown時にラッチした操作を継続する。
                return true;
            }

            Vector2 currentMouse;
            if (gesture.Kind == OmniNavigationGestureKind.Pan)
            {
                Vector2 totalPointerDelta = ResolveCapturedPointerDelta(
                    ref gesture.Pointer,
                    current.mousePosition,
                    current.delta,
                    gesture.PointerViewportWidth,
                    gesture.PointerViewportHeight);
                currentMouse = gesture.StartMousePosition + totalPointerDelta;
            }
            else if (gesture.Kind == OmniNavigationGestureKind.Dolly)
            {
                // Alt+RMBは開始点以外の絶対座標を参照しません。Scene View外や
                // OSカーソル折返し後も、capture中の相対deltaを同じ操作量へ累積します。
                Vector2 totalPointerDelta = ResolveRelativePointerDelta(
                    ref gesture.Pointer, current.delta);
                currentMouse = gesture.StartMousePosition + totalPointerDelta;
            }
            else
            {
                currentMouse = ClampToViewport(sceneView.camera, current.mousePosition);
            }
            bool success = gesture.Kind switch
            {
                OmniNavigationGestureKind.Pan => TryApplyPan(sceneView, viewState, gesture, currentMouse),
                OmniNavigationGestureKind.Orbit => TryApplyOrbit(
                    sceneView, viewState, gesture, currentMouse),
                OmniNavigationGestureKind.Dolly => TryApplyDolly(sceneView, gesture, currentMouse),
                _ => false,
            };
            if (!success)
            {
                ReportFailure(
                    sceneView, state, "gesture-projection",
                    OmniL10n.Tr("Logical projection or unprojection failed."),
                    OmniL10n.Tr("Kept the last confirmed pose and ended the operation."));
                CancelGesture(
                    sceneView, state,
                    OmniL10n.Tr("Ended the operation due to a projection failure."));
                current.Use();
                return true;
            }

            if (gesture.Orthographic)
            {
                gesture.ExpectedOrthographicSize = sceneView.camera.orthographicSize;
            }

            // OmniのPan／Orbitは物理Pivotではなくアンカーを基準に論理Eyeを直接書き換えます。
            // 不変条件監視の移動上界がアンカーまでの距離を旋回半径として使えるよう伝えます。
            if (Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 gestureEye) &&
                Omni.Logical.Position3.TryDifference(
                    gestureEye, gesture.Anchor.Position, out Omni.Logical.Vector3 toAnchor) &&
                Omni.Logical.Vector3.TryLength(toAnchor, out Omni.Logical.Scalar anchorRadius))
            {
                OmniInvariantMonitor.NotifyGestureFrameApplied(sceneView, anchorRadius);
            }

            string phase = OmniL10n.Tr("dragging");
            if (gesture.Kind == OmniNavigationGestureKind.Orbit && gesture.Observer)
            {
                phase += OmniL10n.Tr("; logical radius preserved; external observer screen drift allowed");
            }
            SetDiagnostic(state, gesture.Kind, gesture.Anchor, phase);
            GestureInputObserved?.Invoke(
                sceneView, gesture.Kind, EventType.MouseDrag);
            current.Use();
            sceneView.Repaint();
            return true;
        }

        private static bool TryApplyPan(
            SceneView sceneView,
            OmniViewState viewState,
            Gesture gesture,
            Vector2 currentMouse)
        {
            if (!TryResolvePanDestination(
                    sceneView, viewState, gesture, currentMouse,
                    out Omni.Logical.Position3 desiredEye))
            {
                return false;
            }

            Omni.Logical.Position3 finalEye = desiredEye;
            // 自己中心Radialと外部Observerは、写像空間で表示平面を保つ解を直接得ています。
            // 論理空間の平面へ拘束すると、遠方で表面点がカーソルから外れます。
            bool solvedInMappedSpace =
                gesture.SelfCenteredRadialPerspective ||
                (gesture.Observer && !gesture.Orthographic);
            if (!gesture.HasOrthoLogFrame &&
                !solvedInMappedSpace &&
                !OmniNavigationMath.TryConstrainPanToPlane(
                    gesture.StartEye,
                    desiredEye,
                    gesture.StartPanCameraForward,
                    out finalEye))
            {
                return false;
            }

            // currentMouseは開始点からの総移動量なので、直前フレームへ加算してはいけません。
            // 開始時の論理Eyeから絶対位置を再構成すれば、MouseDragの分割回数に関係なく同じ位置になる。
            sceneView.size = gesture.StartViewSize;
            return Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    sceneView,
                    finalEye,
                    gesture.StartRotation,
                    preferObserverWarped: ShouldPreferObserverWarped(sceneView));
        }

        /// <summary>開始時の投影から、総ドラッグ量に対応する通常PanのEyeを解きます。</summary>
        private static bool TryResolvePanDestination(
            SceneView sceneView,
            OmniViewState viewState,
            Gesture gesture,
            Vector2 currentMouse,
            out Omni.Logical.Position3 desiredEye)
        {
            desiredEye = gesture.StartEye;
            if (gesture.HasOrthoLogFrame)
            {
                // 押下地点ではなく選択アンカー自身へマウス総差分を加えます。
                Vector2 desiredAnchorGui =
                    gesture.Anchor.GuiPosition +
                    (currentMouse - gesture.StartMousePosition);
                return gesture.OrthoLogFrame.TryResolveEyeForTargetAtGui(
                    gesture.Anchor.Position,
                    desiredAnchorGui,
                    gesture.Anchor.MappedDepth,
                    gesture.StartEye,
                    out desiredEye);
            }

            if (gesture.SelfCenteredRadialPerspective)
            {
                Vector2 desiredGui =
                    gesture.Anchor.GuiPosition +
                    ((currentMouse - gesture.StartMousePosition) *
                     gesture.StartPixelsPerPoint);
                return OmniNavigationMath.TryResolveSelfCenteredRadialPerspectivePanDestination(
                    gesture.StartEye,
                    gesture.Anchor.Position,
                    gesture.StartPanCameraRight,
                    gesture.StartPanCameraUp,
                    gesture.StartPanCameraForward,
                    gesture.StartProjectionMatrix,
                    desiredGui,
                    gesture.PixelWidth,
                    gesture.PixelHeight,
                    out desiredEye);
            }

            if (!TryCreateStartPanRay(gesture, currentMouse, out Ray ray) ||
                !gesture.PanPlane.Raycast(ray, out float distance) ||
                !float.IsFinite(distance))
            {
                return false;
            }

            Vector3 physicalDelta = gesture.StartPanPhysicalPoint - ray.GetPoint(distance);
            return TryResolvePerspectivePanDestination(
                sceneView, viewState, gesture, physicalDelta, out desiredEye);
        }

        /// <summary>
        /// MMB Panの表示空間差分を、開始時の論理Eyeを基準とした絶対位置へ戻します。
        /// </summary>
        /// <remarks>
        /// 外部ObserverのRadial表示では、物理カメラ位置が <c>R_phys + map(Eye - R)</c> なので、
        /// 開始Eyeの写像値へ画面平面の総移動量を一度だけ加えて逆写像します。
        /// 自己中心Radial Perspectiveは方向保存を使う論理平面の直接解法へ先に分岐するため、
        /// この経路には入りません。
        /// </remarks>
        private static bool TryResolvePerspectivePanDestination(
            SceneView sceneView,
            OmniViewState viewState,
            Gesture gesture,
            Vector3 physicalDelta,
            out Omni.Logical.Position3 desiredEye)
        {
            desiredEye = Omni.Logical.Position3.Zero;
            if (!IsFinite(physicalDelta))
            {
                return false;
            }

            if (gesture.Orthographic || !gesture.Radial)
            {
                return TryToVector(physicalDelta, out Omni.Logical.Vector3 logicalDelta) &&
                    OmniNavigationMath.TryResolveAbsolutePanDestination(
                        gesture.StartEye, logicalDelta, out desiredEye);
            }

            if (gesture.Observer)
            {
                // 表面点はカメラ相対の写像空間で動きます。アンカーではなくEye自身を、
                // 基準カメラRを中心に写像してから総移動量を加えます（TryResolveObserverModeGizmoPivotと同じ規約）。
                return gesture.HasObserverCenter &&
                    OmniNavigationMath.TryResolveObserverPanDestination(
                        gesture.Curve, gesture.ObserverCenter, gesture.StartEye,
                        physicalDelta, out desiredEye);
            }

            var curve = gesture.Curve;
            if (!Omni.Logical.Position3.TryDifference(
                    gesture.Anchor.Position, gesture.StartEye, out Omni.Logical.Vector3 anchorRelative) ||
                !OmniNavigationMath.TryResolveRadialPanRelative(
                    curve, anchorRelative, -physicalDelta,
                    out Omni.Logical.Vector3 resolvedAnchorRelative) ||
                !Omni.Logical.Vector3.TryNegate(
                    resolvedAnchorRelative, out Omni.Logical.Vector3 inverseRelative))
            {
                return false;
            }

            return Omni.Logical.Position3.TryAdd(
                gesture.Anchor.Position, inverseRelative, out desiredEye);
        }

        private static bool TryApplyOrbit(
            SceneView sceneView,
            OmniViewState viewState,
            Gesture gesture,
            Vector2 currentMouse)
        {
            if (!OmniNavigationMath.TryProjectTrackballPoint(
                    currentMouse,
                    gesture.TrackballCenter,
                    gesture.PixelWidth,
                    gesture.PixelHeight,
                    out Vector3 currentVector) ||
                !OmniNavigationMath.TryBuildTrackballRotation(
                    gesture.StartTrackballVector,
                    currentVector,
                    out Quaternion deltaRotation,
                    out Vector3 _,
                    out float _))
            {
                return false;
            }

            Quaternion rotation = NormalizeRotation(gesture.StartRotation * deltaRotation);
            TrackballOrbitTargetMode targetMode =
                gesture.Anchor.Source == OmniNavigationAnchorSource.ActiveSelection
                    ? TrackballOrbitTargetMode.ActiveSelection
                    : TrackballOrbitTargetMode.PivotFallback;
            if (!Omni.Logical.SceneViewViewportController.TryApplyTrackballOrbitAroundTarget(
                    sceneView,
                    targetMode,
                    gesture.Anchor.Position,
                    gesture.StartEye,
                    gesture.StartRotation,
                    gesture.StartPivotDistance,
                    rotation,
                    gesture.OrbitPresentation,
                    out Omni.Logical.Quaternion appliedRotation))
            {
                return false;
            }

            gesture.LastAppliedOrbitRotation = appliedRotation;
            gesture.HasLastAppliedOrbitRotation = true;
            // 標準・対数Orthoは、投影後に必要な平面補正だけを行いアンカーを1px以内に戻す。
            if (sceneView.camera.orthographic &&
                !TryCorrectOrthographicAnchor(sceneView, viewState, gesture.Anchor))
            {
                return false;
            }
            return true;
        }

        private static bool TryApplyDolly(
            SceneView sceneView,
            Gesture gesture,
            Vector2 currentMouse)
        {
            if (!OmniNavigationMath.TryResolveDominantDollySteps(
                    currentMouse - gesture.StartMousePosition,
                    out double steps))
            {
                return false;
            }

            if (!gesture.Orthographic)
            {
                return TryApplyPerspectiveApproach(
                    sceneView,
                    gesture.Anchor,
                    gesture.StartEye,
                    gesture.StartRotation,
                    steps);
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            return state != null && TryApplyOrthographicZoom(
                sceneView,
                state,
                gesture.Anchor,
                gesture.StartEye,
                gesture.StartOrthographicSize,
                gesture.HasOrthoLogFrame,
                gesture.OrthoLogFrame,
                steps);
        }

        private static bool TryHandleWheel(
            SceneView sceneView,
            OmniViewState viewState,
            RouterState state,
            Event current)
        {
            if (OmniApproachDriver.ResolveNavigationTarget(
                    sceneView, Selection.activeObject, out _) ==
                OmniNavigationSelectionTargetResolution.DeferToUnity)
            {
                ClearWheelSession(state);
                return false;
            }

            double now = EditorApplication.timeSinceStartup;
            OmniNavigationAnchor anchor;
            bool continuingWheelBurst = false;
            if (state.HasDeferredWheelAnchor && IsAnchorUsable(state.DeferredWheelAnchor))
            {
                anchor = state.DeferredWheelAnchor;
                state.HasDeferredWheelAnchor = false;
            }
            else if (state.HasWheelAnchor &&
                state.HasWheelSession &&
                state.WheelOrthographic == sceneView.camera.orthographic &&
                OmniNavigationMath.IsSameWheelBurst(
                    now - state.LastWheelTime,
                    state.LastWheelMouse,
                    current.mousePosition) &&
                IsAnchorUsable(state.WheelAnchor))
            {
                anchor = state.WheelAnchor;
                continuingWheelBurst = true;
            }
            else if (!OmniNavigationAnchorResolver.TryResolveWheel(
                         sceneView, viewState, current.mousePosition,
                         out anchor, out bool deferToUnity))
            {
                if (deferToUnity)
                {
                    ClearWheelSession(state);
                    return false;
                }

                ReportFailure(
                    sceneView, state, "wheel-anchor",
                    OmniL10n.Tr("Could not resolve the anchor for the wheel."),
                    OmniL10n.Tr("Return the projection to a valid position and try again."));
                return false;
            }

            if (!continuingWheelBurst &&
                CanContinueLogicalWheelSession(sceneView, state, anchor))
            {
                anchor = state.WheelAnchor;
                continuingWheelBurst = true;
            }

            if (!continuingWheelBurst)
            {
                state.WheelAccumulator = 0d;
                state.WheelTotalSteps = 0d;
                state.WheelAtApproachLimit = false;
                if (!Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                        sceneView, out state.WheelStartEye))
                {
                    return false;
                }

                state.WheelStartRotation = sceneView.rotation;
                state.WheelStartOrthographicSize = sceneView.camera.orthographicSize;
                state.WheelLastEye = state.WheelStartEye;
                state.WheelLastOrthographicSize = state.WheelStartOrthographicSize;
                state.WheelOrthographic = sceneView.camera.orthographic;
                state.HasWheelSession = true;
                state.WheelApproachAnchor = ResolveWheelApproachAnchor(
                    anchor,
                    state.WheelStartEye,
                    ResolveWheelPointerDirection(current.mousePosition),
                    PointerDirectionMatchesLogical(sceneView, viewState),
                    ResolveWheelNearClipClearance(sceneView));
                state.WheelApproachAnchor = ResolveSelectionSurfaceWheelAnchor(
                    state.WheelApproachAnchor,
                    state.WheelStartEye,
                    ResolveWheelNearClipClearance(sceneView));
                if (PointerDirectionMatchesLogical(sceneView, viewState))
                {
                    state.WheelApproachAnchor = ResolveStandardWheelApproachAnchor(
                        state.WheelApproachAnchor,
                        state.WheelStartEye,
                        ResolveWheelPointerDirection(current.mousePosition));
                }
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            double accumulatedWheel = ResolveWheelAccumulatorAtApproachLimit(
                state.WheelAccumulator - current.delta.y,
                state.WheelAtApproachLimit);

            int steps = OmniNavigationMath.ResolveScrollSteps(
                accumulatedWheel,
                settings.NavigationScrollStepThreshold,
                settings.NavigationScrollStepMaxPerEvent,
                out double remaining);
            state.WheelAccumulator = remaining;
            state.WheelAnchor = anchor;
            state.HasWheelAnchor = true;
            state.LastWheelMouse = current.mousePosition;
            state.LastWheelTime = now;

            if (steps == 0)
            {
                LogPerspectiveWheelDiagnostic(
                    sceneView,
                    current.delta.y,
                    steps,
                    state.WheelTotalSteps,
                    state.WheelTotalSteps,
                    state.WheelAccumulator,
                    state.WheelStartEye,
                    state.WheelLastEye,
                state.WheelLastEye,
                state.WheelLastEye,
                state.WheelAtApproachLimit,
                anchor,
                skippedPlateauSteps: 0);
                SetDiagnostic(
                    state, OmniNavigationGestureKind.None, anchor, OmniL10n.Tr("wheel accumulating"));
                current.Use();
                return true;
            }

            bool success;
            OmniApproachFailureReason wheelFailureReason =
                OmniApproachFailureReason.None;
            double previousTotalSteps = state.WheelTotalSteps;
            Omni.Logical.Position3 previousEye = state.WheelLastEye;
            PerspectiveWheelResolution perspectiveResolution = default;
            double requestedTotalSteps = state.WheelTotalSteps + steps;
            if (sceneView.camera.orthographic)
            {
                state.WheelAtApproachLimit = false;
                state.WheelTotalSteps = requestedTotalSteps;
                bool hasFrame = OmniOrthoNavigationFrame.TryCreate(
                    sceneView, viewState, out OmniOrthoNavigationFrame frame);
                success =
                    state.HasWheelSession &&
                    TryApplyOrthographicZoom(
                        sceneView,
                        viewState,
                        anchor,
                        state.WheelStartEye,
                        state.WheelStartOrthographicSize,
                        hasFrame,
                        frame,
                        requestedTotalSteps);
            }
            else
            {
                double effectiveTotalSteps = state.WheelTotalSteps;
                success =
                    state.HasWheelSession &&
                    TryApplyPerspectiveWheelSteps(
                        sceneView,
                        state.WheelApproachAnchor,
                        state.WheelStartEye,
                        state.WheelStartRotation,
                        state.WheelTotalSteps,
                        state.WheelLastEye,
                        steps,
                        out perspectiveResolution,
                        out wheelFailureReason);
                if (success)
                {
                    effectiveTotalSteps = perspectiveResolution.TotalSteps;
                    state.WheelTotalSteps = effectiveTotalSteps;
                    state.WheelAtApproachLimit = perspectiveResolution.AtApproachLimit;
                    if (state.WheelAtApproachLimit && steps > 0)
                    {
                        state.WheelAccumulator = 0d;
                    }
                }
            }

            if (!success)
            {
                string failureType =
                    wheelFailureReason == OmniApproachFailureReason.PresentationCommitFailure
                        ? "wheel-presentation"
                        : "wheel-projection";
                string failureDetail =
                    wheelFailureReason == OmniApproachFailureReason.PresentationCommitFailure
                        ? OmniL10n.Tr("Scene View presentation of the wheel movement failed.")
                        : OmniL10n.Tr("Logical projection of the wheel movement failed.");
                string failureContext =
                    $" Reason={wheelFailureReason}; direction={Math.Sign(steps)}; " +
                    $"steps={state.WheelTotalSteps}+{steps}; eye={state.WheelLastEye}; " +
                    $"anchor={anchor.Position}; diameter={anchor.Diameter}.";
                ReportFailure(
                    sceneView, state, failureType,
                    failureDetail + failureContext,
                    OmniL10n.Tr(
                        "Kept the last confirmed pose and fell back to Unity's standard operation."));
                return false;
            }

            if (!Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                    sceneView, out state.WheelLastEye))
            {
                state.HasWheelSession = false;
            }
            state.WheelLastOrthographicSize = sceneView.camera.orthographicSize;

            LogPerspectiveWheelDiagnostic(
                sceneView,
                current.delta.y,
                steps,
                previousTotalSteps,
                state.WheelTotalSteps,
                state.WheelAccumulator,
                state.WheelStartEye,
                previousEye,
                perspectiveResolution.CandidateEye,
                state.WheelLastEye,
                state.WheelAtApproachLimit,
                anchor,
                perspectiveResolution.SkippedPlateauSteps);

            SetDiagnostic(state, OmniNavigationGestureKind.None, anchor, OmniL10n.Tr("wheel"));
            OmniApproachDriver.ShowWheelApproachHud(sceneView, viewState);
            current.Use();
            sceneView.Repaint();
            return true;
        }

        private static void ClearWheelSession(RouterState state)
        {
            if (state == null)
            {
                return;
            }

            state.HasWheelAnchor = false;
            state.HasDeferredWheelAnchor = false;
            state.HasWheelSession = false;
            state.WheelAccumulator = 0d;
            state.WheelTotalSteps = 0d;
            state.WheelAtApproachLimit = false;
        }

        /// <summary>
        /// 物理Wheelノッチを、5%曲線上の次に異なるLogical eyeへ解決して適用します。
        /// </summary>
        private static bool TryApplyPerspectiveWheelSteps(
            SceneView sceneView,
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            Quaternion rotation,
            double currentTotalSteps,
            in Omni.Logical.Position3 currentEye,
            int inputSteps,
            out PerspectiveWheelResolution resolution,
            out OmniApproachFailureReason failureReason)
        {
            resolution = default;
            failureReason = OmniApproachFailureReason.None;
            if (!TryResolveDistinctPerspectiveWheelSteps(
                    anchor,
                    startEye,
                    rotation,
                    currentTotalSteps,
                    currentEye,
                    inputSteps,
                    out resolution))
            {
                failureReason = resolution.FailureReason != OmniApproachFailureReason.None
                    ? resolution.FailureReason
                    : OmniApproachFailureReason.DistanceResolutionFailure;
                return false;
            }

            if (!resolution.Moved)
            {
                return true;
            }

            if (!Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    sceneView,
                    resolution.Eye,
                    rotation,
                    preferObserverWarped: ShouldPreferObserverWarped(sceneView)))
            {
                failureReason = OmniApproachFailureReason.PresentationCommitFailure;
                return false;
            }

            OmniInvariantMonitor.NotifyApproachFrameApplied(
                sceneView, "perspective approach");
            return true;
        }

        /// <summary>
        /// Wheel以外のPerspective接近操作を、開始Logical eyeから直接適用します。
        /// </summary>
        /// <remarks>
        /// 下限での無効入力を累積段数から除く飽和はWheel固有の入力契約です。
        /// Alt+RMB Dollyは、このメソッドで従来どおり開始状態と現在deltaから解きます。
        /// </remarks>
        private static bool TryApplyPerspectiveApproach(
            SceneView sceneView,
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            Quaternion rotation,
            double steps)
        {
            OmniApproachResolution resolution = ResolvePerspectiveApproachEye(
                anchor, startEye, rotation, steps);
            if (!resolution.Succeeded ||
                !Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    sceneView,
                    resolution.Eye,
                    rotation,
                    preferObserverWarped: ShouldPreferObserverWarped(sceneView)))
            {
                return false;
            }

            OmniInvariantMonitor.NotifyApproachFrameApplied(
                sceneView, "perspective dolly");
            return true;
        }

        /// <summary>
        /// 表示状態を読まず、各物理Wheelノッチを次の異なるLogical eyeへ解決します。
        /// </summary>
        internal static bool TryResolveDistinctPerspectiveWheelSteps(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            Quaternion rotation,
            double currentTotalSteps,
            in Omni.Logical.Position3 currentEye,
            int inputSteps,
            out PerspectiveWheelResolution resolution)
        {
            resolution = new PerspectiveWheelResolution(
                currentTotalSteps,
                currentEye,
                currentEye,
                moved: false,
                atApproachLimit: false,
                skippedPlateauSteps: 0,
                failureReason: OmniApproachFailureReason.None);
            if (!double.IsFinite(currentTotalSteps) ||
                currentTotalSteps < int.MinValue ||
                currentTotalSteps > int.MaxValue ||
                Math.Truncate(currentTotalSteps) != currentTotalSteps)
            {
                resolution = resolution.WithFailure(
                    OmniApproachFailureReason.InvalidInput);
                return false;
            }

            if (inputSteps == 0)
            {
                return true;
            }

            int direction = Math.Sign(inputSteps);
            int count = (int)Math.Min(int.MaxValue, Math.Abs((long)inputSteps));
            double totalSteps = currentTotalSteps;
            Omni.Logical.Position3 eye = currentEye;
            Omni.Logical.Position3 candidateEye = currentEye;
            int skippedPlateauSteps = 0;
            bool atApproachLimit = false;
            for (int index = 0; index < count; index++)
            {
                if (!TryResolveNextDistinctPerspectiveWheelStep(
                        anchor,
                        startEye,
                        rotation,
                        totalSteps,
                        eye,
                        direction,
                        out double nextTotalSteps,
                        out Omni.Logical.Position3 nextEye,
                        out candidateEye,
                        out bool nextAtApproachLimit,
                        out int skipped,
                        out OmniApproachFailureReason failureReason))
                {
                    resolution = resolution.WithFailure(
                        failureReason != OmniApproachFailureReason.None
                            ? failureReason
                            : OmniApproachFailureReason.DistanceResolutionFailure);
                    return false;
                }

                skippedPlateauSteps += skipped;
                atApproachLimit = nextAtApproachLimit;
                if (nextEye == eye)
                {
                    break;
                }

                totalSteps = nextTotalSteps;
                eye = nextEye;
                if (direction > 0 && atApproachLimit)
                {
                    break;
                }
            }

            resolution = new PerspectiveWheelResolution(
                totalSteps,
                eye,
                candidateEye,
                eye != currentEye,
                atApproachLimit,
                skippedPlateauSteps,
                OmniApproachFailureReason.None);
            return true;
        }

        /// <summary>
        /// 表現可能な接近下限では、奥方向の未満入力を後の離脱入力へ持ち越しません。
        /// </summary>
        internal static double ResolveWheelAccumulatorAtApproachLimit(
            double accumulatedWheel,
            bool atApproachLimit)
        {
            return atApproachLimit && accumulatedWheel > 0d
                ? 0d
                : accumulatedWheel;
        }

        /// <summary>
        /// 曲線段数を同方向へ探索し、現在eyeと異なる最も近い段数を返します。
        /// </summary>
        private static bool TryResolveNextDistinctPerspectiveWheelStep(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            Quaternion rotation,
            double currentTotalSteps,
            in Omni.Logical.Position3 currentEye,
            int direction,
            out double nextTotalSteps,
            out Omni.Logical.Position3 nextEye,
            out Omni.Logical.Position3 candidateEye,
            out bool atApproachLimit,
            out int skippedPlateauSteps,
            out OmniApproachFailureReason failureReason)
        {
            nextTotalSteps = currentTotalSteps;
            nextEye = currentEye;
            candidateEye = currentEye;
            atApproachLimit = false;
            skippedPlateauSteps = 0;
            failureReason = OmniApproachFailureReason.None;
            if ((direction != -1 && direction != 1) ||
                !TryOffsetWheelCurveSteps(
                    currentTotalSteps, direction, 1, out double directSteps))
            {
                failureReason = OmniApproachFailureReason.InvalidInput;
                return false;
            }

            OmniApproachResolution direct = ResolvePerspectiveApproachEye(
                anchor, startEye, rotation, directSteps);
            candidateEye = direct.Eye;
            if (!direct.Succeeded)
            {
                failureReason = direct.FailureReason;
                return false;
            }

            if (direct.Status == OmniApproachResolutionStatus.BlockedAtRetreatLimit)
            {
                return true;
            }

            bool directAtSurfaceMinimum =
                direct.ReachedMinimum ||
                direct.Status == OmniApproachResolutionStatus.BlockedAtApproachLimit;
            if (candidateEye != currentEye)
            {
                nextTotalSteps = directSteps;
                nextEye = candidateEye;
                if (direction > 0 &&
                    !TryResolveEffectiveApproachLimit(
                        anchor,
                        startEye,
                        rotation,
                        directSteps,
                        candidateEye,
                        directAtSurfaceMinimum,
                        out atApproachLimit,
                        out failureReason))
                {
                    return false;
                }
                return true;
            }

            if (direction > 0 && directAtSurfaceMinimum)
            {
                atApproachLimit = true;
                return true;
            }

            int lowerSameOffset = 1;
            int upperOffset = 2;
            while (true)
            {
                if (!TryOffsetWheelCurveSteps(
                        currentTotalSteps,
                        direction,
                        upperOffset,
                        out double probeSteps))
                {
                    failureReason = OmniApproachFailureReason.InvalidInput;
                    return false;
                }

                OmniApproachResolution probe = ResolvePerspectiveApproachEye(
                    anchor, startEye, rotation, probeSteps);
                if (!probe.Succeeded)
                {
                    failureReason = probe.FailureReason;
                    return false;
                }

                Omni.Logical.Position3 probeEye = probe.Eye;
                if (probe.Status == OmniApproachResolutionStatus.BlockedAtRetreatLimit)
                {
                    return true;
                }

                bool probeAtSurfaceMinimum =
                    probe.ReachedMinimum ||
                    probe.Status == OmniApproachResolutionStatus.BlockedAtApproachLimit;
                if (probeEye != currentEye)
                {
                    candidateEye = probeEye;
                    break;
                }

                if (direction > 0 && probeAtSurfaceMinimum)
                {
                    candidateEye = probeEye;
                    atApproachLimit = true;
                    return true;
                }

                if (upperOffset == int.MaxValue)
                {
                    failureReason = OmniApproachFailureReason.DistanceResolutionFailure;
                    return false;
                }

                lowerSameOffset = upperOffset;
                upperOffset = upperOffset > int.MaxValue / 2
                    ? int.MaxValue
                    : upperOffset * 2;
            }

            int lowerOffset = lowerSameOffset + 1;
            while (lowerOffset < upperOffset)
            {
                int middleOffset = lowerOffset + ((upperOffset - lowerOffset) / 2);
                if (!TryOffsetWheelCurveSteps(
                        currentTotalSteps,
                        direction,
                        middleOffset,
                        out double middleSteps))
                {
                    failureReason = OmniApproachFailureReason.InvalidInput;
                    return false;
                }

                OmniApproachResolution middle = ResolvePerspectiveApproachEye(
                    anchor, startEye, rotation, middleSteps);
                if (!middle.Succeeded)
                {
                    failureReason = middle.FailureReason;
                    return false;
                }

                Omni.Logical.Position3 middleEye = middle.Eye;
                if (middleEye == currentEye)
                {
                    lowerOffset = middleOffset + 1;
                }
                else
                {
                    upperOffset = middleOffset;
                }
            }

            if (!TryOffsetWheelCurveSteps(
                    currentTotalSteps,
                    direction,
                    lowerOffset,
                    out nextTotalSteps))
            {
                failureReason = OmniApproachFailureReason.InvalidInput;
                return false;
            }

            OmniApproachResolution final = ResolvePerspectiveApproachEye(
                anchor, startEye, rotation, nextTotalSteps);
            if (!final.Succeeded)
            {
                failureReason = final.FailureReason;
                return false;
            }

            if (final.Status == OmniApproachResolutionStatus.BlockedAtRetreatLimit)
            {
                nextTotalSteps = currentTotalSteps;
                nextEye = currentEye;
                candidateEye = currentEye;
                return true;
            }

            nextEye = final.Eye;
            bool finalAtSurfaceMinimum =
                final.ReachedMinimum ||
                final.Status == OmniApproachResolutionStatus.BlockedAtApproachLimit;
            candidateEye = nextEye;
            if (direction > 0 &&
                !TryResolveEffectiveApproachLimit(
                    anchor,
                    startEye,
                    rotation,
                    nextTotalSteps,
                    nextEye,
                    finalAtSurfaceMinimum,
                    out atApproachLimit,
                    out failureReason))
            {
                return false;
            }
            skippedPlateauSteps = lowerOffset - 1;
            return nextEye != currentEye;
        }

        /// <summary>
        /// 現在eyeより接近側の5%曲線を調べ、表面距離下限まで最終eyeが変わらない場合だけ
        /// 現在位置を表現可能なLogical eye下限と判定します。
        /// </summary>
        private static bool TryResolveEffectiveApproachLimit(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            Quaternion rotation,
            double currentTotalSteps,
            in Omni.Logical.Position3 currentEye,
            bool alreadyAtSurfaceMinimum,
            out bool atApproachLimit,
            out OmniApproachFailureReason failureReason)
        {
            atApproachLimit = alreadyAtSurfaceMinimum;
            failureReason = OmniApproachFailureReason.None;
            if (alreadyAtSurfaceMinimum)
            {
                return true;
            }

            int probeOffset = 1;
            while (true)
            {
                if (!TryOffsetWheelCurveSteps(
                        currentTotalSteps,
                        direction: 1,
                        probeOffset,
                        out double probeSteps))
                {
                    failureReason = OmniApproachFailureReason.InvalidInput;
                    return false;
                }

                OmniApproachResolution probe = ResolvePerspectiveApproachEye(
                    anchor, startEye, rotation, probeSteps);
                if (!probe.Succeeded)
                {
                    failureReason = probe.FailureReason;
                    return false;
                }

                Omni.Logical.Position3 probeEye = probe.Eye;
                bool probeAtSurfaceMinimum =
                    probe.ReachedMinimum ||
                    probe.Status == OmniApproachResolutionStatus.BlockedAtApproachLimit;
                if (probeEye != currentEye)
                {
                    return true;
                }

                if (probeAtSurfaceMinimum)
                {
                    atApproachLimit = true;
                    return true;
                }

                if (probeOffset == int.MaxValue)
                {
                    failureReason = OmniApproachFailureReason.DistanceResolutionFailure;
                    return false;
                }

                probeOffset = probeOffset > int.MaxValue / 2
                    ? int.MaxValue
                    : probeOffset * 2;
            }
        }

        private static bool TryOffsetWheelCurveSteps(
            double currentTotalSteps,
            int direction,
            int offset,
            out double result)
        {
            result = currentTotalSteps + ((double)direction * offset);
            return offset > 0 &&
                double.IsFinite(result) &&
                result >= int.MinValue &&
                result <= int.MaxValue;
        }

        /// <summary>
        /// 固定アンカー・開始eye・開始回転からPerspective WheelのLogical eyeだけを解きます。
        /// </summary>
        /// <summary>
        /// ホイールの接近に使うアンカーを返します。
        /// </summary>
        /// <remarks>
        /// 元のアンカー（対象の中心と外接球の直径）はOrbit・表示・セッション継続の比較に使うため変えません。
        /// </remarks>
        internal static OmniNavigationAnchor ResolveWheelApproachAnchor(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            Vector3 pointerDirection,
            bool pointerDirectionMatchesLogical,
            in Omni.Logical.Scalar nearClipClearance)
        {
            // カーソル下の対象へは、外接球ではなく実際に当たった面の点へ近づきます（UB-049）。
            // 当たらない・向きが論理空間と一致しない・選択やPivotのアンカーは、今の外接球のままです。
            GameObject gameObjectTarget = anchor.Target as GameObject;
            if (anchor.Source != OmniNavigationAnchorSource.PointerHit ||
                !anchor.HasTarget ||
                gameObjectTarget == null ||
                !pointerDirectionMatchesLogical ||
                !OmniApproachDriver.TryResolvePointerSurfacePoint(
                    gameObjectTarget, startEye, pointerDirection,
                    out Omni.Logical.Position3 surfacePoint))
            {
                return anchor;
            }

            // 当たった面そのものへ近づくと、固定のNear面より面が近くなり表面が切り取られます。
            // 当たった点をNear面の余白を半径とする小さな球として扱い、その球の表面へ近づけます。
            // 余白より近いときは接近が止まり、離れる操作は対象の内側からの後退と同じ経路で外へ出ます。
            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    nearClipClearance, 1, out Omni.Logical.Scalar clearanceDiameter))
            {
                return anchor;
            }

            return new OmniNavigationAnchor(
                anchor.Source,
                surfacePoint,
                clearanceDiameter,
                anchor.DisplayPosition,
                anchor.GuiPosition,
                anchor.MappedDepth,
                anchor.Target);
        }

        /// <summary>
        /// 何も選択していないときのホイール接近点を、Unity標準と同じ「カーソルのレイ上の、Pivotと同じ距離の点」へ
        /// 置き換えます。標準はsizeを一定割合で増減しつつ、カーソル下のその点が動かないようPivotをずらします。
        /// Pivotのアンカー以外はそのまま返します。
        /// </summary>
        /// <summary>
        /// 選択対象へのホイール接近を、外接球ではなく「目から対象中心への線上で最初に当たるメッシュ面」で
        /// 止めるアンカーへ置き換えます。当たった点をNear面の余白を半径とする小球として扱うので、
        /// 面の手前で止まり通り抜けません（カーソル下の面へ近づくUB-049と同じ形）。
        /// 当たらない・目が対象の内側にいる・頂点数が多すぎるときは、元のアンカー（外接球）のままです。
        /// </summary>
        internal static OmniNavigationAnchor ResolveSelectionSurfaceWheelAnchor(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            in Omni.Logical.Scalar clearance)
        {
            if (anchor.Source != OmniNavigationAnchorSource.ActiveSelection ||
                !(anchor.Target is GameObject target) ||
                !Omni.Logical.Position3.TryDifference(anchor.Position, startEye, out Omni.Logical.Vector3 toCentre) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(clearance, 1, out Omni.Logical.Scalar clearanceDiameter))
            {
                return anchor;
            }

            // 目が外接球の内側にいるとき（表面までの距離が0以下）、外接球の表面へは近づけない。
            // 面が取れない場合は、対象の中心を点のアンカーにして中心へ接近できるようにする
            // （そうしないと、何ノッチ回しても前進だけが無反応になる）。
            bool insideSphere = Omni.Logical.Vector3.TryLength(toCentre, out Omni.Logical.Scalar centreDistance) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(centreDistance, 1, out Omni.Logical.Scalar doubledCentre) &&
                !(doubledCentre > anchor.Diameter);
            OmniNavigationAnchor insideAnchor = insideSphere
                ? new OmniNavigationAnchor(
                    anchor.Source, anchor.Position, Omni.Logical.Scalar.Zero,
                    anchor.DisplayPosition, anchor.GuiPosition, anchor.MappedDepth, anchor.Target)
                : anchor;

            if (!OmniApproachDriver.TryUnitDirection(toCentre, out Vector3 direction) ||
                OmniApproachDriver.TryResolveSurfaceHit(
                    target, startEye, direction, out float hitDistance, out _) !=
                OmniApproachDriver.SurfaceHitStatus.FrontHit)
            {
                return insideAnchor;
            }

            Vector3 offset = direction.normalized * hitDistance;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(offset.x, offset.y, offset.z), out Omni.Logical.Vector3 logicalOffset) ||
                !Omni.Logical.Position3.TryAdd(startEye, logicalOffset, out Omni.Logical.Position3 surfacePoint))
            {
                return anchor;
            }

            return new OmniNavigationAnchor(
                anchor.Source,
                surfacePoint,
                clearanceDiameter,
                anchor.DisplayPosition,
                anchor.GuiPosition,
                anchor.MappedDepth,
                anchor.Target);
        }

        /// <summary>
        /// ホイールを飛行の速度変更へ譲るかを返します。Unityが標準飛行（FPS）にしてマウスがScene View上のとき、
        /// またはScene ViewがRMB保持を観測しているときです。<c>mouseOverWindow</c>はフォーカス直後に古い値になり、
        /// <c>viewTool</c>のFPS切替はRMB押下より後になることがあるため、RMB保持だけでも譲ります
        /// （そうしないとRMB押下直後のホイールがズームとして消費され、速度が変わらない）。
        /// </summary>
        internal static bool ShouldFlightOwnWheel(bool nativeFlying, bool rmbHeld)
        {
            return nativeFlying || rmbHeld;
        }

        internal static OmniNavigationAnchor ResolveStandardWheelApproachAnchor(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            Vector3 pointerDirection)
        {
            if (anchor.Source != OmniNavigationAnchorSource.Pivot ||
                !float.IsFinite(pointerDirection.x) || !float.IsFinite(pointerDirection.y) ||
                !float.IsFinite(pointerDirection.z) || pointerDirection.sqrMagnitude <= 1e-12f)
            {
                return anchor;
            }

            Vector3 direction = pointerDirection.normalized;
            if (!Omni.Logical.Position3.TryDifference(
                    anchor.Position, startEye, out Omni.Logical.Vector3 toPivot) ||
                !Omni.Logical.Vector3.TryLength(toPivot, out Omni.Logical.Scalar distance) ||
                !(distance > Omni.Logical.Scalar.Zero) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(direction.x, direction.y, direction.z),
                    out Omni.Logical.Vector3 logicalDirection) ||
                !Omni.Logical.Vector3.TryScale(
                    logicalDirection, distance, out Omni.Logical.Vector3 offset) ||
                !Omni.Logical.Position3.TryAdd(
                    startEye, offset, out Omni.Logical.Position3 point))
            {
                return anchor;
            }

            return new OmniNavigationAnchor(
                anchor.Source,
                point,
                anchor.Diameter,
                anchor.DisplayPosition,
                anchor.GuiPosition,
                anchor.MappedDepth,
                anchor.Target);
        }

        // 当たった面への接近点をNear面の手前に保つ余白です。Fの近距離表示と同じ比を使います（UB-049）。
        // 限界は、このScene Viewの論理Near（<see cref="OmniViewState.NearClip"/>）です。固定の物理Near（約1cm）
        // から余白を決めると、mm級の部品へ表面の直前まで近づけないため、論理Nearを小さくすれば
        // その分だけ近づけます（自動Nearの有効・無効には依存しません）。論理Nearが使えないときだけ、
        // 従来の固定Nearへ戻します。
        internal static Omni.Logical.Scalar ResolveWheelNearClipClearance(SceneView sceneView)
        {
            OmniViewState viewState = sceneView != null ? OmniViewStateRegistry.GetOrCreate(sceneView) : null;
            if (viewState != null &&
                viewState.NearClip > Omni.Logical.Scalar.Zero &&
                Omni.Logical.Scalar.TryFromFloat(
                    Omni.Logical.SceneViewViewportController.NearFrameMinimumNearClipClearanceRatio,
                    out Omni.Logical.Scalar ratio) &&
                Omni.Logical.Scalar.TryMultiply(viewState.NearClip, ratio, out Omni.Logical.Scalar logicalClearance) &&
                logicalClearance > Omni.Logical.Scalar.Zero)
            {
                return logicalClearance;
            }

            float near = OmniEditorSettings.instance.StandardSceneViewNearClip;
            if (Omni.Logical.SceneViewViewportController.UsesVirtualViewport(sceneView))
            {
                near = Omni.Logical.SceneViewViewportController.RadialFixedCameraNearClip;
            }

            if (!float.IsFinite(near) ||
                !(near > 0f) ||
                !Omni.Logical.Scalar.TryFromFloat(
                    near * Omni.Logical.SceneViewViewportController.NearFrameMinimumNearClipClearanceRatio,
                    out Omni.Logical.Scalar clearance))
            {
                return Omni.Logical.Scalar.Zero;
            }

            return clearance;
        }

        private static Vector3 ResolveWheelPointerDirection(Vector2 mousePosition)
        {
            return HandleUtility.GUIPointToWorldRay(mousePosition).direction;
        }

        // 標準描画と自己中心Radialでは、Scene Viewのレイの向きが論理空間の向きと一致します。
        // 基準カメラのRadialと正投影では一致しないため、当たった面への接近を使いません。
        private static bool PointerDirectionMatchesLogical(SceneView sceneView, OmniViewState viewState)
        {
            return sceneView?.camera != null &&
                !sceneView.camera.orthographic &&
                viewState != null &&
                (!viewState.IsRadialSceneViewActive || viewState.ExploreFromSceneView);
        }

        private static OmniApproachResolution ResolvePerspectiveApproachEye(
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            Quaternion rotation,
            double steps)
        {
            if (!TryToVector(
                    rotation * Vector3.back,
                    out Omni.Logical.Vector3 fallbackFocusToEye))
            {
                return new OmniApproachResolution(
                    OmniApproachResolutionStatus.NumericFailure,
                    OmniApproachFailureReason.InvalidAxis,
                    startEye,
                    reachedMinimum: false);
            }

            return OmniApproachDriver.ResolveAnchoredApproachEye(
                anchor,
                startEye,
                fallbackFocusToEye,
                steps);
        }

        private static void LogPerspectiveWheelDiagnostic(
            SceneView sceneView,
            float deltaY,
            int inputSteps,
            double previousTotalSteps,
            double totalSteps,
            double accumulator,
            in Omni.Logical.Position3 startEye,
            in Omni.Logical.Position3 previousEye,
            in Omni.Logical.Position3 candidateEye,
            in Omni.Logical.Position3 confirmedEye,
            bool atApproachLimit,
            in OmniNavigationAnchor anchor,
            int skippedPlateauSteps)
        {
            if (sceneView == null ||
                sceneView.camera == null ||
                sceneView.camera.orthographic ||
                !OmniEditorSettings.instance.LogViewportReconstruction)
            {
                return;
            }

            string doubledSurfaceMinimum =
                OmniApproachDriver.TryResolveMinimumDoubledSurfaceDistance(
                    anchor, startEye, out Omni.Logical.Scalar minimum)
                    ? minimum.ToString()
                    : "<unresolved>";
            Debug.LogFormat(
                LogType.Log,
                LogOption.NoStacktrace,
                null,
                "[Omni] Wheel: deltaY={0:G9} inputSteps={1} total={2:G17}->{3:G17} " +
                "accumulator={4:G17} startEye={5} previousEye={6} candidateEye={7} " +
                "confirmedEye={8} doubledSurfaceMinimum={9} atApproachLimit={10} " +
                "skippedPlateauSteps={11}",
                deltaY,
                inputSteps,
                previousTotalSteps,
                totalSteps,
                accumulator,
                startEye,
                previousEye,
                candidateEye,
                confirmedEye,
                doubledSurfaceMinimum,
                atApproachLimit,
                skippedPlateauSteps);
        }

        private static bool CanContinueLogicalWheelSession(
            SceneView sceneView,
            RouterState state,
            in OmniNavigationAnchor resolvedAnchor)
        {
            if (!state.HasWheelSession || !state.HasWheelAnchor ||
                state.WheelOrthographic != sceneView.camera.orthographic ||
                sceneView.rotation != state.WheelStartRotation ||
                !IsSameLogicalAnchor(state.WheelAnchor, resolvedAnchor) ||
                !Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                    sceneView, out Omni.Logical.Position3 currentEye) ||
                currentEye != state.WheelLastEye)
            {
                return false;
            }

            return !state.WheelOrthographic ||
                sceneView.camera.orthographicSize == state.WheelLastOrthographicSize;
        }

        private static bool IsSameLogicalAnchor(
            in OmniNavigationAnchor left,
            in OmniNavigationAnchor right)
        {
            if (left.TargetWasResolved || right.TargetWasResolved)
            {
                return left.TargetWasResolved && right.TargetWasResolved &&
                    left.Target == right.Target &&
                    left.Position == right.Position &&
                    left.Diameter == right.Diameter;
            }

            return left.Source == right.Source &&
                left.Position == right.Position &&
                left.Diameter == right.Diameter;
        }

        private static bool TryApplyOrthographicZoom(
            SceneView sceneView,
            OmniViewState viewState,
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            float startSize,
            bool hasOrthoLogFrame,
            in OmniOrthoNavigationFrame orthoLogFrame,
            double steps)
        {
            Camera camera = sceneView?.camera;
            float ratio = OmniNavigationMath.ResolveWheelApproachStepRatio(anchor.Source);
            if (camera == null || !camera.orthographic ||
                !float.IsFinite(startSize) || !(startSize > 0f) ||
                !float.IsFinite(ratio) || !(ratio > 0f) || ratio == 1f ||
                !double.IsFinite(steps))
            {
                return false;
            }

            double candidate = startSize * Math.Pow(ratio, -steps);
            if (!double.IsFinite(candidate) || !(candidate > 0d) || candidate > float.MaxValue)
            {
                return false;
            }

            float newSize = Mathf.Max(1e-6f, (float)candidate);
            float oldSize = sceneView.size;
            float oldCameraDistance = sceneView.cameraDistance;
            float oldDepthOffset = viewState.OrthoWarpDepthOffset;
            bool oldDepthInitialized = viewState.OrthoWarpDepthOffsetInitialized;
            float oldLastDistance = viewState.OrthoWarpLastCameraDistance;
            bool oldLastOrtho = viewState.OrthoWarpLastWasOrthographic;
            sceneView.size = newSize;

            bool success = hasOrthoLogFrame
                ? TryApplyLogOrthographicZoom(
                    sceneView,
                    viewState,
                    anchor,
                    orthoLogFrame,
                    oldDepthOffset,
                    sceneView.cameraDistance - oldCameraDistance)
                : TryApplyStandardOrthographicZoom(
                    sceneView,
                    anchor,
                    startEye,
                    startSize,
                    newSize);
            if (!success)
            {
                sceneView.size = oldSize;
                viewState.OrthoWarpDepthOffset = oldDepthOffset;
                viewState.OrthoWarpDepthOffsetInitialized = oldDepthInitialized;
                viewState.OrthoWarpLastCameraDistance = oldLastDistance;
                viewState.OrthoWarpLastWasOrthographic = oldLastOrtho;
                return false;
            }

            OrthoSceneViewDriver.NotifyNavigationZoom(sceneView, viewState);
            OmniInvariantMonitor.NotifyApproachFrameApplied(
                sceneView, "orthographic approach");
            return true;
        }

        private static bool TryApplyStandardOrthographicZoom(
            SceneView sceneView,
            in OmniNavigationAnchor anchor,
            in Omni.Logical.Position3 startEye,
            float startSize,
            float newSize)
        {
            Camera camera = sceneView.camera;
            if (camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return false;
            }

            float x = ((anchor.GuiPosition.x / camera.pixelWidth) - 0.5f) * 2f;
            float y = (0.5f - (anchor.GuiPosition.y / camera.pixelHeight)) * 2f;
            Vector3 physicalDelta =
                (camera.transform.right * (x * (startSize - newSize) * camera.aspect)) +
                (camera.transform.up * (y * (startSize - newSize)));
            return TryToVector(physicalDelta, out Omni.Logical.Vector3 logicalDelta) &&
                Omni.Logical.Position3.TryAdd(startEye, logicalDelta, out Omni.Logical.Position3 desiredEye) &&
                Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    sceneView,
                    desiredEye,
                    sceneView.rotation,
                    preferObserverWarped: ShouldPreferObserverWarped(sceneView));
        }

        private static bool TryApplyLogOrthographicZoom(
            SceneView sceneView,
            OmniViewState viewState,
            in OmniNavigationAnchor anchor,
            in OmniOrthoNavigationFrame frame,
            float oldDepthOffset,
            float distanceDelta)
        {
            Camera camera = sceneView.camera;
            if (!float.IsFinite(distanceDelta) || camera.pixelWidth <= 0 || camera.pixelHeight <= 0 ||
                !Omni.Logical.Scalar.TryFromFloat(
                    oldDepthOffset + distanceDelta, out Omni.Logical.Scalar depthOffset) ||
                !OrthoWarpCameraSelection.ResolveSceneViewSettings(
                        camera,
                        viewState).TryUnmap(
                    new Vector3(
                        ((anchor.GuiPosition.x / camera.pixelWidth) - 0.5f) *
                            2f * camera.orthographicSize * camera.aspect,
                        (0.5f - (anchor.GuiPosition.y / camera.pixelHeight)) *
                            2f * camera.orthographicSize,
                        anchor.MappedDepth),
                    out Omni.Logical.Vector3 desiredTargetLocal) ||
                !frame.TryResolveOriginForTarget(
                    anchor.Position,
                    desiredTargetLocal,
                    out Omni.Logical.Position3 desiredOrigin) ||
                !Omni.Logical.Vector3.TryScale(
                    frame.PreciseForward, depthOffset, out Omni.Logical.Vector3 depthVector) ||
                !Omni.Logical.Vector3.TryNegate(depthVector, out Omni.Logical.Vector3 inverseDepth) ||
                !Omni.Logical.Position3.TryAdd(
                    desiredOrigin, inverseDepth, out Omni.Logical.Position3 desiredEye))
            {
                return false;
            }

            viewState.OrthoWarpDepthOffset = oldDepthOffset + distanceDelta;
            viewState.OrthoWarpDepthOffsetInitialized = true;
            viewState.OrthoWarpLastCameraDistance = sceneView.cameraDistance;
            viewState.OrthoWarpLastWasOrthographic = true;
            return Omni.Logical.SceneViewViewportController.TryMoveCamera(
                sceneView,
                desiredEye,
                sceneView.rotation,
                preferObserverWarped: ShouldPreferObserverWarped(sceneView));
        }

        private static bool TryCorrectOrthographicAnchor(
            SceneView sceneView,
            OmniViewState viewState,
            in OmniNavigationAnchor anchor)
        {
            if (!OmniNavigationProjection.TryProject(
                    sceneView,
                    viewState,
                    anchor.Position,
                    out Vector3 _,
                    out Vector2 currentGui,
                    out float mappedDepth))
            {
                return false;
            }

            Vector2 error = anchor.GuiPosition - currentGui;
            if (error.sqrMagnitude <= 1f)
            {
                return true;
            }

            if (OmniNavigationProjection.IsLogOrthographic(sceneView, viewState) &&
                OmniOrthoNavigationFrame.TryCreate(
                    sceneView, viewState, out OmniOrthoNavigationFrame frame))
            {
                return frame.TryUnprojectGuiAtMappedDepth(
                        anchor.GuiPosition,
                        mappedDepth,
                        out Omni.Logical.Position3 desiredScreenPoint) &&
                    Omni.Logical.Position3.TryDifference(
                        anchor.Position,
                        desiredScreenPoint,
                        out Omni.Logical.Vector3 logicalDelta) &&
                    Omni.Logical.SceneViewViewportController.TryTranslateCamera(
                        sceneView, logicalDelta,
                        preferObserverWarped: ShouldPreferObserverWarped(sceneView));
            }

            Camera camera = sceneView.camera;
            if (camera.pixelWidth <= 0 || camera.pixelHeight <= 0)
            {
                return false;
            }

            Vector3 physicalDelta =
                (-camera.transform.right *
                    (error.x / camera.pixelWidth * 2f * camera.orthographicSize * camera.aspect)) +
                (camera.transform.up *
                    (error.y / camera.pixelHeight * 2f * camera.orthographicSize));
            return TryToVector(physicalDelta, out Omni.Logical.Vector3 standardDelta) &&
                Omni.Logical.SceneViewViewportController.TryTranslateCamera(
                    sceneView, standardDelta,
                    preferObserverWarped: ShouldPreferObserverWarped(sceneView));
        }

        /// <summary>
        /// MMB Panに使うGUI総移動量を更新します。表示中の実カーソル座標を正本とし、
        /// 画面端折り返し後だけ校正済みEvent.deltaで仮想位置を継続します。
        /// </summary>
        private static Vector2 ResolveCapturedPointerDelta(
            ref OmniPointerDeltaState state,
            Vector2 currentMousePosition,
            Vector2 eventDelta,
            float viewportWidth,
            float viewportHeight)
        {
            if (!IsFinite(currentMousePosition) ||
                !float.IsFinite(viewportWidth) ||
                !float.IsFinite(viewportHeight) ||
                viewportWidth <= 0f ||
                viewportHeight <= 0f)
            {
                return state.TotalDelta;
            }

            Vector2 absoluteStep = currentMousePosition - state.PreviousPosition;
            bool wrapped =
                Mathf.Abs(absoluteStep.x) > viewportWidth * 0.5f ||
                Mathf.Abs(absoluteStep.y) > viewportHeight * 0.5f;
            if (!state.UsesVirtualDelta &&
                !wrapped)
            {
                // カーソルが見えている間はOS/Unityの加速を含む実GUI座標だけを使います。
                // MouseJumping中にEvent.deltaが約2倍で届いても、対象が先行しません。
                state.TotalDelta = currentMousePosition - state.StartPosition;
                float eventLengthSquared = eventDelta.sqrMagnitude;
                if (IsFinite(eventDelta) &&
                    eventLengthSquared > Mathf.Epsilon &&
                    Vector2.Dot(absoluteStep, eventDelta) > 0f)
                {
                    float scale =
                        Vector2.Dot(absoluteStep, eventDelta) / eventLengthSquared;
                    if (float.IsFinite(scale) && scale > 0f)
                    {
                        state.EventToGuiScale = scale;
                        state.HasEventToGuiScale = true;
                    }
                }
            }
            else
            {
                // 折り返し後の絶対mousePositionは反対端へ飛ぶため、その不連続は捨てます。
                // 以後は直前までの実GUI移動から校正した倍率で仮想カーソルを継続します。
                state.UsesVirtualDelta = true;
                if (IsFinite(eventDelta))
                {
                    float scale = state.HasEventToGuiScale
                        ? state.EventToGuiScale
                        : 1f;
                    state.TotalDelta += eventDelta * scale;
                }
            }

            state.PreviousPosition = currentMousePosition;
            return state.TotalDelta;
        }

        /// <summary>
        /// Alt+RMB Dolly用に、絶対カーソル座標へ依存せずイベントdeltaだけを累積します。
        /// </summary>
        private static Vector2 ResolveRelativePointerDelta(
            ref OmniPointerDeltaState state,
            Vector2 eventDelta)
        {
            if (IsFinite(eventDelta))
            {
                state.TotalDelta += eventDelta;
            }

            return state.TotalDelta;
        }

        /// <summary>MMB Panのポインター追跡をEditModeテストへ公開します。</summary>
        internal static Vector2 ResolvePanPointerDeltaForTesting(
            ref OmniPointerDeltaState state,
            Vector2 currentMousePosition,
            Vector2 eventDelta,
            float viewportWidth,
            float viewportHeight)
        {
            return ResolveCapturedPointerDelta(
                ref state,
                currentMousePosition,
                eventDelta,
                viewportWidth,
                viewportHeight);
        }

        internal static Vector2 ResolveDollyPointerDeltaForTesting(
            ref OmniPointerDeltaState state,
            Vector2 eventDelta)
        {
            return ResolveRelativePointerDelta(ref state, eventDelta);
        }

        private static bool IsInsideViewport(
            Vector2 position,
            float viewportWidth,
            float viewportHeight)
        {
            return IsFinite(position) &&
                float.IsFinite(viewportWidth) &&
                float.IsFinite(viewportHeight) &&
                viewportWidth > 0f &&
                viewportHeight > 0f &&
                position.x >= 0f &&
                position.x <= viewportWidth &&
                position.y >= 0f &&
                position.y <= viewportHeight;
        }
        private static OmniNavigationGestureKind ResolveGestureKind(Event current)
        {
            return ResolveGestureKind(current.button, current.alt);
        }

        /// <summary>入力種別のMouseDown時ラッチを単体テストへ公開します。</summary>
        internal static OmniNavigationGestureKind ResolveGestureKindForTesting(
            int button,
            bool alt)
        {
            return ResolveGestureKind(button, alt);
        }

        /// <summary>ボタンとAlt状態から、MouseDown時に固定する操作種別を返します。</summary>
        private static OmniNavigationGestureKind ResolveGestureKind(int button, bool alt)
        {
            if (button == 2)
            {
                return alt
                    ? OmniNavigationGestureKind.None
                    : OmniNavigationGestureKind.Pan;
            }

            if (!alt)
            {
                return OmniNavigationGestureKind.None;
            }

            return button switch
            {
                0 => OmniNavigationGestureKind.Orbit,
                1 => OmniNavigationGestureKind.Dolly,
                _ => OmniNavigationGestureKind.None,
            };
        }

        private static bool IsGestureStillValid(SceneView sceneView, Gesture gesture)
        {
            Camera camera = sceneView?.camera;
            OmniViewState currentState = sceneView != null
                ? OmniViewStateRegistry.GetOrCreate(sceneView)
                : null;
            return camera != null &&
                currentState != null &&
                camera.orthographic == gesture.Orthographic &&
                currentState.SceneViewMode == gesture.StartSceneViewMode &&
                currentState.ExploreFromSceneView == gesture.StartExploreFromSceneView &&
                camera.pixelWidth == gesture.PixelWidth &&
                camera.pixelHeight == gesture.PixelHeight &&
                Mathf.Approximately(
                    Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f),
                    gesture.StartPixelsPerPoint) &&
                Mathf.Approximately(camera.fieldOfView, gesture.StartPanFieldOfView) &&
                Mathf.Approximately(camera.aspect, gesture.StartPanAspect) &&
                ReferenceEquals(
                    Omni.Logical.WarpCameraSelection.Resolve(
                        currentState),
                    gesture.StartWarpCamera) &&
                (gesture.Kind == OmniNavigationGestureKind.Orbit ||
                 Quaternion.Angle(sceneView.rotation, gesture.StartRotation) <= 0.001f) &&
                (!gesture.Orthographic || Mathf.Approximately(camera.orthographicSize, gesture.ExpectedOrthographicSize)) &&
                (!gesture.Anchor.HasTarget || gesture.Anchor.Target != null);
        }

        private static bool IsAnchorUsable(in OmniNavigationAnchor anchor)
        {
            return !anchor.HasTarget || anchor.Target != null;
        }

        private static void CompleteGesture(
            SceneView sceneView,
            RouterState state,
            Vector2 endMousePosition)
        {
            Gesture gesture = state.Gesture;
            if (gesture != null &&
                (gesture.Kind == OmniNavigationGestureKind.Orbit ||
                 gesture.Kind == OmniNavigationGestureKind.Dolly))
            {
                // Orbit/Dolly直後のWheelは、カーソル下ではなく同じLogicalアンカーを使う。
                state.DeferredWheelAnchor = gesture.Anchor;
                state.HasDeferredWheelAnchor = true;
            }

            if (gesture != null &&
                gesture.Kind == OmniNavigationGestureKind.Orbit &&
                gesture.HasLastAppliedOrbitRotation)
            {
                state.LastCompletedOrbitRotation = gesture.LastAppliedOrbitRotation;
                state.HasLastCompletedOrbitRotation = true;
            }


            ReleaseHotControl(gesture);
            if (gesture != null)
            {
                SetDiagnostic(state, gesture.Kind, gesture.Anchor, OmniL10n.Tr("completed"));
            }

            state.Gesture = null;
            if (gesture != null && gesture.Kind == OmniNavigationGestureKind.Pan)
            {
                OmniSceneHover.Unpin(sceneView, endMousePosition);
            }
            RepaintSceneView(sceneView);
        }

        private static void CancelGesture(SceneView sceneView, RouterState state, string reason)
        {
            if (state?.Gesture == null)
            {
                return;
            }

            Gesture gesture = state.Gesture;
            ReleaseHotControl(gesture);
            state.Gesture = null;
            if (gesture.Kind == OmniNavigationGestureKind.Pan)
            {
                OmniSceneHover.Unpin(sceneView);
            }
            state.Diagnostic = OmniL10n.Tr("Navigator: {0}", reason);
            RepaintSceneView(sceneView);
        }

        private static void ReleaseHotControl(Gesture gesture)
        {
            if (gesture != null && gesture.CapturesRelativePointer)
            {
                EditorGUIUtility.SetWantsMouseJumping(0);
            }
            if (gesture != null &&
                gesture.ControlId > 0 &&
                GUIUtility.hotControl == gesture.ControlId)
            {
                GUIUtility.hotControl = 0;
            }
        }

        private static void DrawAnchorMarker(RouterState state)
        {
            OmniNavigationAnchor anchor;
            if (state.Gesture != null)
            {
                anchor = state.Gesture.Anchor;
            }
            else if (state.HasWheelAnchor &&
                EditorApplication.timeSinceStartup - state.LastWheelTime <=
                    OmniNavigationMath.WheelBurstMaximumIntervalSeconds)
            {
                anchor = state.WheelAnchor;
            }
            else
            {
                return;
            }

            if (!IsFinite(anchor.GuiPosition))
            {
                return;
            }

            Color color = anchor.Source switch
            {
                OmniNavigationAnchorSource.ActiveSelection => new Color(0f, 0.9f, 1f, 0.95f),
                OmniNavigationAnchorSource.PointerHit => new Color(1f, 0.86f, 0.1f, 0.95f),
                _ => new Color(1f, 1f, 1f, 0.92f),
            };

            Handles.BeginGUI();
            Color previous = Handles.color;
            Handles.color = color;
            Handles.DrawWireDisc(
                new Vector3(anchor.GuiPosition.x, anchor.GuiPosition.y, 0f),
                Vector3.forward,
                MarkerRadiusPixels);
            Handles.color = previous;
            Handles.EndGUI();
        }

        private static void RepaintSceneView(SceneView sceneView)
        {
            if (sceneView != null)
            {
                sceneView.Repaint();
            }
        }

        private static RouterState GetState(SceneView sceneView)
        {
            if (!States.TryGetValue(sceneView, out RouterState state))
            {
                state = new RouterState
                {
                    SceneView = sceneView,
                    LastWheelTime = double.NegativeInfinity,
                    Diagnostic = OmniL10n.Tr("Navigator: overlay hidden (native navigation)"),
                };
                States.Add(sceneView, state);
            }
            else
            {
                state.SceneView = sceneView;
            }

            return state;
        }

        private static void SetDiagnostic(
            RouterState state,
            OmniNavigationGestureKind kind,
            in OmniNavigationAnchor anchor,
            string phase)
        {
            string operation = kind == OmniNavigationGestureKind.None
                ? OmniL10n.Tr("Wheel")
                : kind.ToString();
            state.Diagnostic = OmniL10n.Tr(
                "Navigator: {0}: {1} ({2})", operation, DescribeAnchor(anchor), phase);
        }

        private static string DescribeAnchor(in OmniNavigationAnchor anchor)
        {
            string targetName = anchor.Target != null ? anchor.Target.name : string.Empty;
            return anchor.Source switch
            {
                OmniNavigationAnchorSource.ActiveSelection =>
                    OmniL10n.Tr("active selection {0}", targetName),
                OmniNavigationAnchorSource.PointerHit =>
                    OmniL10n.Tr("pointer hit {0}", targetName),
                _ => OmniL10n.Tr("logical pivot"),
            };
        }

        private static void ReportFailure(
            SceneView sceneView,
            RouterState state,
            string type,
            string detail,
            string mitigation)
        {
            state.Diagnostic = OmniL10n.Tr("Navigator: {0} {1}", detail, mitigation);
            if (sceneView == null)
            {
                return;
            }

            if (!ReportedFailures.TryGetValue(sceneView, out HashSet<string> types))
            {
                types = new HashSet<string>();
                ReportedFailures.Add(sceneView, types);
            }

            if (types.Add(type))
            {
                Debug.LogWarning(
                    "[Omni] Scene View navigation " + type + ": " + detail +
                    " Mitigation: " + mitigation);
            }
        }

        private static bool TryToVector(Vector3 value, out Omni.Logical.Vector3 logical)
        {
            logical = Omni.Logical.Vector3.Zero;
            return IsFinite(value) &&
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(value.x, value.y, value.z), out logical);
        }

        /// <summary>
        /// 外部Observerを基準にしたRadial表示だけ、カメラの物理ピボットを先にWarpします。
        /// 自己中心または通常表示で強制すると、Native経路を飛ばして原点へピン留めするため、
        /// この条件は呼び出し元ごとに統一して判定します。
        /// </summary>
        private static bool ShouldPreferObserverWarped(SceneView sceneView)
        {
            OmniViewState viewState = sceneView != null
                ? OmniViewStateRegistry.GetOrCreate(sceneView)
                : null;
            return viewState != null && viewState.IsRadialSceneViewActive &&
                !viewState.ExploreFromSceneView;
        }

        private static Vector2 ClampToViewport(Camera camera, Vector2 value)
        {
            float width = Mathf.Max(1f, camera != null ? camera.pixelWidth : 1f);
            float height = Mathf.Max(1f, camera != null ? camera.pixelHeight : 1f);
            float minX = Mathf.Min(ViewportInteriorPixels, width * 0.5f);
            float minY = Mathf.Min(ViewportInteriorPixels, height * 0.5f);
            return new Vector2(
                Mathf.Clamp(value.x, minX, Mathf.Max(minX, width - ViewportInteriorPixels)),
                Mathf.Clamp(value.y, minY, Mathf.Max(minY, height - ViewportInteriorPixels)));
        }

        private static bool IsInsideViewport(Camera camera, Vector2 value)
        {
            return camera != null && IsFinite(value) &&
                value.x >= 0f && value.x <= camera.pixelWidth &&
                value.y >= 0f && value.y <= camera.pixelHeight;
        }

        private static Quaternion NormalizeRotation(Quaternion value)
        {
            float magnitude = Mathf.Sqrt(
                (value.x * value.x) + (value.y * value.y) +
                (value.z * value.z) + (value.w * value.w));
            return float.IsFinite(magnitude) && magnitude > Mathf.Epsilon
                ? new Quaternion(
                    value.x / magnitude,
                    value.y / magnitude,
                    value.z / magnitude,
                    value.w / magnitude)
                : Quaternion.identity;
        }

        private static void OnEditorFocusChanged(bool focused)
        {
            if (!focused)
            {
                ResetAll();
            }
        }

        private static void ClearAll()
        {
            ResetAll();
            States.Clear();
            ReportedFailures.Clear();
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private sealed class RouterState
        {
            internal SceneView SceneView;
            internal int ControlId;
            internal bool OverlayVisible;
            internal Gesture Gesture;
            internal double WheelAccumulator;
            internal bool HasWheelAnchor;
            internal OmniNavigationAnchor WheelAnchor;
            internal Vector2 LastWheelMouse;
            internal double LastWheelTime;
            internal bool HasWheelSession;
            internal bool WheelOrthographic;
            internal Omni.Logical.Position3 WheelStartEye;
            internal Quaternion WheelStartRotation;
            internal float WheelStartOrthographicSize;
            internal Omni.Logical.Position3 WheelLastEye;
            internal float WheelLastOrthographicSize;
            internal double WheelTotalSteps;
            internal bool WheelAtApproachLimit;
            internal bool HasDeferredWheelAnchor;
            internal OmniNavigationAnchor DeferredWheelAnchor;
            internal OmniNavigationAnchor WheelApproachAnchor;
            internal bool HasLastCompletedOrbitRotation;
            internal Omni.Logical.Quaternion LastCompletedOrbitRotation;
            internal bool SuppressAltMiddleUntilMouseUp;
            internal int SuppressedAltMiddleControlId;
            internal string Diagnostic;
        }

        /// <summary>1回のWheelイベント後に確定したLogicalナビゲーション結果です。</summary>
        internal readonly struct PerspectiveWheelResolution
        {
            internal readonly double TotalSteps;
            internal readonly Omni.Logical.Position3 Eye;
            internal readonly Omni.Logical.Position3 CandidateEye;
            internal readonly bool Moved;
            internal readonly bool AtApproachLimit;
            internal readonly int SkippedPlateauSteps;
            internal readonly OmniApproachFailureReason FailureReason;

            internal PerspectiveWheelResolution(
                double totalSteps,
                in Omni.Logical.Position3 eye,
                in Omni.Logical.Position3 candidateEye,
                bool moved,
                bool atApproachLimit,
                int skippedPlateauSteps,
                OmniApproachFailureReason failureReason)
            {
                TotalSteps = totalSteps;
                Eye = eye;
                CandidateEye = candidateEye;
                Moved = moved;
                AtApproachLimit = atApproachLimit;
                SkippedPlateauSteps = skippedPlateauSteps;
                FailureReason = failureReason;
            }

            internal PerspectiveWheelResolution WithFailure(
                OmniApproachFailureReason failureReason)
            {
                return new PerspectiveWheelResolution(
                    TotalSteps,
                    Eye,
                    CandidateEye,
                    Moved,
                    AtApproachLimit,
                    SkippedPlateauSteps,
                    failureReason);
            }
        }

        /// <summary>テストがWheelのLogical正本と入力accumulatorを検証する読取専用値です。</summary>
        internal readonly struct WheelStateSnapshot
        {
            internal readonly double TotalSteps;
            internal readonly double Accumulator;
            internal readonly bool AtApproachLimit;
            internal readonly Omni.Logical.Position3 StartEye;
            internal readonly Omni.Logical.Position3 LastEye;

            internal WheelStateSnapshot(
                double totalSteps,
                double accumulator,
                bool atApproachLimit,
                in Omni.Logical.Position3 startEye,
                in Omni.Logical.Position3 lastEye)
            {
                TotalSteps = totalSteps;
                Accumulator = accumulator;
                AtApproachLimit = atApproachLimit;
                StartEye = startEye;
                LastEye = lastEye;
            }
        }

        private sealed class Gesture
        {
            internal OmniNavigationGestureKind Kind;
            internal int Button;
            internal int ControlId;
            internal OmniNavigationAnchor Anchor;
            internal Vector2 StartMousePosition;
            internal OmniPointerDeltaState Pointer;
            internal bool CapturesRelativePointer;
            internal Quaternion StartRotation;
            internal Omni.Logical.Position3 StartEye;
            internal float StartPivotDistance;
            internal float StartViewSize;
            internal RadialSettings Curve;
            internal bool Radial;
            internal bool Observer;
            /// <summary>ジェスチャー開始時の基準カメラR（外部Observerの写像中心）です。</summary>
            internal Omni.Logical.Position3 ObserverCenter;
            internal bool HasObserverCenter;
            internal bool SelfCenteredRadialPerspective;
            internal Camera StartWarpCamera;
            internal SceneViewWarpMode StartSceneViewMode;
            internal bool StartExploreFromSceneView;
            internal float StartOrthographicSize;
            internal float ExpectedOrthographicSize;
            internal bool Orthographic;
            internal int PixelWidth;
            internal int PixelHeight;
            internal float PointerViewportWidth;
            internal float PointerViewportHeight;
            internal float StartPixelsPerPoint;
            internal Vector3 StartPanCameraPosition;
            internal Vector3 StartPanCameraRight;
            internal Vector3 StartPanCameraUp;
            internal Vector3 StartPanCameraForward;
            internal float StartPanAspect;
            internal float StartPanFieldOfView;
            internal Matrix4x4 StartProjectionMatrix;
            internal bool HasOrthoLogFrame;
            internal OmniOrthoNavigationFrame OrthoLogFrame;
            internal Plane PanPlane;
            internal Vector3 StartPanPhysicalPoint;
            internal Vector2 TrackballCenter;
            internal Vector3 StartTrackballVector;
            internal Omni.Logical.SceneViewViewportController.OrbitPresentationState OrbitPresentation;
            internal bool HasLastAppliedOrbitRotation;
            internal Omni.Logical.Quaternion LastAppliedOrbitRotation;
        }
    }
}
