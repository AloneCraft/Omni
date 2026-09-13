using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity標準RMBクラッチを維持したまま、姿勢計算を選択済みの回転基準へ置き換えます。
    /// </summary>
    /// <remarks>
    /// 押下と解放はUnity標準RMBクラッチへ渡し、姿勢は開始時の軸と累積deltaから求めます。
    /// 所有済みドラッグはhotControlとMouseJumpingでビュー外へ継続します。
    /// 移動を検出したら、Unityの保留中のScene View/Menuだけを解除します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSpaceLookDriver
    {
        private static readonly Dictionary<SceneView, DragState> States = new();

        /// <summary>
        /// フォーカス遷移直後のMouseDown取りこぼしを調査する一時診断ログのon/offです。
        /// 既定offで製品挙動に影響しません。原因確定後に削除します。
        /// </summary>
        internal static bool s_EnableFocusDiagnosticsForTesting;

        static OmniSpaceLookDriver()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ClearAll;
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
            EditorApplication.quitting -= ClearAll;
            EditorApplication.quitting += ClearAll;
            EditorApplication.focusChanged -= OnEditorFocusChanged;
            EditorApplication.focusChanged += OnEditorFocusChanged;
        }

        /// <summary>Unity標準処理より前にRMB gestureのMouseDownだけを記録します。</summary>
        /// <remarks>
        /// ここでEventを消費するとUnityはMouseDownを観測できず、hotControlやMouseJumpingの
        /// 初期化が行われないため、姿勢の適用はduringSceneGuiへ分離します。
        /// </remarks>
        internal static void ObserveBeforeSceneGui(SceneView sceneView, OmniViewState viewState)
        {
            Event current = Event.current;
            if (sceneView?.camera == null || viewState == null || current == null)
            {
                return;
            }

            if (!OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                Cancel(sceneView, "cancelled:overlay-hidden");
                return;
            }

            if (States.TryGetValue(sceneView, out DragState observed))
            {
                if (current.rawType == EventType.MouseUp && current.button == 1)
                    Complete(sceneView);
                if (current.rawType == EventType.MouseDown) observed.SuppressContextMenu = false;
                if (observed.Active && current.rawType == EventType.MouseDrag &&
                    current.button == 1 && current.delta.sqrMagnitude > 0f)
                {
                    observed.SuppressContextMenu = true;
                    OmniSceneMenuShortcut.CancelPendingMenu(sceneView);
                }
                if (current.type == EventType.ContextClick && observed.SuppressContextMenu)
                {
                    current.Use();
                    return;
                }
            }
            if (!IsMouseDownObservedForTesting(current.type, current.rawType))
            {
                return;
            }

            bool ownedBySceneView = IsPointerEventOwnedBySceneViewForTesting(
                EventType.MouseDown,
                current.button,
                current.alt,
                current.mousePosition,
                sceneView.camera.pixelWidth,
                sceneView.camera.pixelHeight);
            bool rotationEligible = IsRotationEligible(sceneView);
            if (s_EnableFocusDiagnosticsForTesting)
            {
                Debug.Log(
                    "[OmniSpaceLookDriver][DIAG] observe-mousedown " +
                    $"focusedWindow={(EditorWindow.focusedWindow != null ? EditorWindow.focusedWindow.GetType().Name : "<none>")} " +
                    $"mouseOverIsSceneView={ReferenceEquals(SceneView.mouseOverWindow, sceneView)} " +
                    $"viewTool={Tools.viewTool} button={current.button} alt={current.alt} " +
                    $"ownedBySceneView={ownedBySceneView} rotationEligible={rotationEligible}");
            }

            if (!ownedBySceneView || !rotationEligible)
            {
                return;
            }

            _ = TryBegin(sceneView, "observed-before-scenegui");
        }

        /// <summary>
        /// 現在のScene GUIイベントがOmni宇宙空間RMB Lookなら、姿勢を確定・適用します。
        /// </summary>
        /// <returns>MouseDragを所有し、姿勢を確定適用してEventを消費した場合だけtrueです。</returns>
        internal static bool TryHandleSceneGui(SceneView sceneView, OmniViewState viewState)
        {
            Event current = Event.current;
            if (sceneView?.camera == null || viewState == null || current == null)
            {
                return false;
            }

            int inputControlId = GUIUtility.GetControlID("OmniSpaceLook".GetHashCode(), FocusType.Passive);

            if (!OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                Cancel(sceneView, "cancelled:overlay-hidden");
                return false;
            }

            if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
            {
                Cancel(sceneView, "cancelled:escape");
                return false; // native clutchにもEscapeを渡してMouseJumpingを解除します。
            }
            if (current.type == EventType.ContextClick && ShouldSuppressContextMenu(sceneView))
            {
                current.Use();
                return true;
            }
            bool rightMouseUp =
                (current.type == EventType.MouseUp || current.rawType == EventType.MouseUp) &&
                current.button == 1;
            if (rightMouseUp)
            {
                Complete(sceneView);
                return false;
            }

            if (current.type == EventType.Ignore)
            {
                // ビュー外への移動でもIgnoreが来ます。解放はraw MouseUpで確定します。
                if (ShouldCancelOnIgnoreForTesting(UnityEditorInternal.InternalEditorUtility.isApplicationActive))
                    Cancel(sceneView, "cancelled:application-focus-lost");
                return false;
            }

            if (IsMouseDownObservedForTesting(current.type, current.rawType) &&
                IsPointerEventOwnedBySceneViewForTesting(
                    EventType.MouseDown,
                    current.button,
                    current.alt,
                    current.mousePosition,
                    sceneView.camera.pixelWidth,
                    sceneView.camera.pixelHeight) &&
                IsRotationEligible(sceneView) &&
                TryBegin(sceneView, "relatched-during-scenegui"))
            {
                return false;
            }

            bool hasLatchedGesture =
                States.TryGetValue(sceneView, out DragState state) && state.Active;
            if (!ShouldRoutePointerEventForTesting(
                    hasLatchedGesture,
                    current.type == EventType.Used ? current.rawType : current.type,
                    current.button,
                    current.alt,
                    current.mousePosition,
                    sceneView.camera.pixelWidth,
                    sceneView.camera.pixelHeight))
            {
                return false;
            }

            if (!IsRotationEligible(sceneView))
            {
                Cancel(sceneView, "cancelled:ineligible");
                return false;
            }

            if (!ShouldHandleDragForTesting(hasLatchedGesture, Tools.viewTool))
            {
                return false;
            }

            if (!hasLatchedGesture)
            {
                if (s_EnableFocusDiagnosticsForTesting)
                {
                    Debug.Log(
                        "[OmniSpaceLookDriver][DIAG] recovery-path triggered " +
                        $"viewTool={Tools.viewTool} rotation={sceneView.rotation.eulerAngles} " +
                        $"mouseOverIsSceneView={ReferenceEquals(SceneView.mouseOverWindow, sceneView)}");
                }
                if (!TryBegin(sceneView, "recovery-after-viewtool-fps"))
                {
                    return false;
                }

                state = States[sceneView];
            }

            // UnityはMouseJumpingや入力境界の都合で、delta=0のMouseDragを配送することがあります。
            // これは回転を変えないため、論理カメラの再構築・Repaintを発生させず標準処理へ戻します。
            if (current.delta == Vector2.zero)
            {
                state.LastDiagnostic = "observed:zero-delta-drag";
                return false;
            }

            Vector2 nextCumulativeDelta = state.CumulativeDelta + current.delta;
            if (!IsFinite(nextCumulativeDelta) ||
                !OmniNavigationMath.TryResolveSpaceLookRotation(
                    state.StartRotation,
                    nextCumulativeDelta,
                    state.RotationBasis,
                    state.InvertHorizontal,
                    state.InvertVertical,
                    out Quaternion rotation))
            {
                Cancel(sceneView, "cancelled:invalid-delta");
                return false;
            }

            bool applied = state.Orthographic
                ? Omni.Logical.SceneViewViewportController.TryApplyTrackballOrbitAroundTarget(
                    sceneView,
                    TrackballOrbitTargetMode.PivotFallback,
                    state.RotationOriginFocusPivot,
                    state.RotationOriginEye,
                    state.StartRotation,
                    state.StartPivotDistance,
                    rotation)
                : Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    sceneView, state.RotationOriginEye, rotation);
            if (!applied)
            {
                Cancel(sceneView, "cancelled:apply-failed");
                return false;
            }

            // このMouseDragはOmniが消費するため、native側だけに無限ドラッグ設定を任せません。
            if (GUIUtility.hotControl == 0)
            {
                GUIUtility.hotControl = inputControlId;
                state.OwnedControlId = inputControlId;
            }
            EditorGUIUtility.SetWantsMouseJumping(1);
            state.WantsMouseJumping = true;
            state.CumulativeDelta = nextCumulativeDelta;
            state.AppliedDragEventCount++;
            state.LastAppliedRotation = rotation;
            state.HasLastAppliedRotation = true;
            state.LastDiagnostic = "applied:immediate-during-scene-gui";

            if (!state.Orthographic)
            {
                OmniSceneViewMotionBridge.TryClearViewLockedToObject(sceneView);
            }
            OmniSceneViewMotionBridge.TryUpdateOrientationGizmos(sceneView);

            if (current.type != EventType.Used) current.Use();
            return true;
        }

        /// <summary>指定Scene Viewの未完了RMB Lookを破棄します。</summary>
        internal static void Cancel(SceneView sceneView)
        {
            Cancel(sceneView, "cancelled:external");
        }

        /// <summary>
        /// 同じRMB gesture中に自由飛行が確定したとき、遅延回転の位置基準へその並進を合成します。
        /// </summary>
        internal static void NotifyTranslation(
            SceneView sceneView, in Omni.Logical.Vector3 logicalDelta)
        {
            if (sceneView == null ||
                logicalDelta == Omni.Logical.Vector3.Zero ||
                !States.TryGetValue(sceneView, out DragState state) ||
                !state.Active)
            {
                return;
            }

            if (!TryRebaseForTranslation(
                    state.RotationOriginEye,
                    state.RotationOriginFocusPivot,
                    logicalDelta,
                    out Omni.Logical.Position3 rebasedEye,
                    out Omni.Logical.Position3 rebasedFocusPivot))
            {
                Cancel(sceneView, "cancelled:translation-rebase-failed");
                return;
            }

            // StartEyeはMouseDown時の診断証拠として不変に保ち、適用基準だけを移動します。
            state.RotationOriginEye = rebasedEye;
            state.RotationOriginFocusPivot = rebasedFocusPivot;
        }

        /// <summary>自由飛行差分をRMB回転のEye／Focus基準へ同じ量だけ加算します。</summary>
        internal static bool TryRebaseForTranslation(
            in Omni.Logical.Position3 originEye,
            in Omni.Logical.Position3 originFocusPivot,
            in Omni.Logical.Vector3 logicalDelta,
            out Omni.Logical.Position3 rebasedEye,
            out Omni.Logical.Position3 rebasedFocusPivot)
        {
            rebasedEye = Omni.Logical.Position3.Zero;
            rebasedFocusPivot = Omni.Logical.Position3.Zero;
            return Omni.Logical.Position3.TryAdd(originEye, logicalDelta, out rebasedEye) &&
                Omni.Logical.Position3.TryAdd(
                    originFocusPivot, logicalDelta, out rebasedFocusPivot);
        }

        private static void Cancel(SceneView sceneView, string diagnostic)
        {
            if (sceneView != null && States.TryGetValue(sceneView, out DragState state))
            {
                ReleaseMouseJumping(state);
                state.Active = false;
                state.SuppressContextMenu = false;
                state.LastDiagnostic = diagnostic;
            }
        }

        /// <summary>直近の実RMB gestureで製品経路が受け取った入力と適用結果です。</summary>
        internal readonly struct SpaceLookDiagnostics
        {
            internal readonly bool Completed;
            internal readonly Quaternion StartRotation;
            internal readonly Omni.Logical.Position3 StartEye;
            internal readonly Omni.Logical.Position3 RotationOriginEye;
            internal readonly Vector2 CumulativeDelta;
            internal readonly OmniLookRotationBasis RotationBasis;
            internal readonly int AppliedDragEventCount;
            internal readonly Quaternion LastAppliedRotation;
            internal readonly bool HasLastAppliedRotation;
            internal readonly string Diagnostic;
            internal readonly string BeginSource;
            internal readonly string BeginFocusedWindowName;
            internal readonly bool BeginMouseOverIsSceneView;
            internal readonly ViewTool BeginViewTool;

            internal SpaceLookDiagnostics(
                bool completed,
                Quaternion startRotation,
                Omni.Logical.Position3 startEye,
                Omni.Logical.Position3 rotationOriginEye,
                Vector2 cumulativeDelta,
                OmniLookRotationBasis rotationBasis,
                int appliedDragEventCount,
                Quaternion lastAppliedRotation,
                bool hasLastAppliedRotation,
                string diagnostic,
                string beginSource,
                string beginFocusedWindowName,
                bool beginMouseOverIsSceneView,
                ViewTool beginViewTool)
            {
                Completed = completed;
                StartRotation = startRotation;
                StartEye = startEye;
                RotationOriginEye = rotationOriginEye;
                CumulativeDelta = cumulativeDelta;
                RotationBasis = rotationBasis;
                AppliedDragEventCount = appliedDragEventCount;
                LastAppliedRotation = lastAppliedRotation;
                HasLastAppliedRotation = hasLastAppliedRotation;
                Diagnostic = diagnostic;
                BeginSource = beginSource;
                BeginFocusedWindowName = beginFocusedWindowName;
                BeginMouseOverIsSceneView = beginMouseOverIsSceneView;
                BeginViewTool = beginViewTool;
            }
        }

        internal static bool TryGetLastDiagnostics(
            SceneView sceneView,
            out SpaceLookDiagnostics diagnostics)
        {
            diagnostics = default;
            if (sceneView == null || !States.TryGetValue(sceneView, out DragState state))
            {
                return false;
            }

            diagnostics = new SpaceLookDiagnostics(
                state.Completed,
                state.StartRotation,
                state.StartEye,
                state.RotationOriginEye,
                state.CumulativeDelta,
                state.RotationBasis,
                state.AppliedDragEventCount,
                state.LastAppliedRotation,
                state.HasLastAppliedRotation,
                state.LastDiagnostic,
                state.BeginSource,
                state.BeginFocusedWindowName,
                state.BeginMouseOverIsSceneView,
                state.BeginViewTool);
            return true;
        }

        internal static bool IsRotationEligibleForTesting(
            bool in2DMode,
            bool rotationLocked) =>
            !in2DMode && !rotationLocked;

        /// <summary>
        /// Scene View以外へフォーカスがある状態からのRMB押下は、Unity内部のフォーカス確立
        /// 処理がtypeだけをUsed等へ書き換えることが実機検証で確認されています。rawTypeは
        /// 元のMouseDownを保持したままなので、typeが書き換わっていてもMouseDownの取りこぼし
        /// にはなりません。
        /// </summary>
        internal static bool IsMouseDownObservedForTesting(
            EventType type,
            EventType rawType) =>
            type == EventType.MouseDown || rawType == EventType.MouseDown;

        /// <summary>
        /// 現在のOnSceneGUIへ配送されたRMBイベントが、このScene Viewのカメラ領域内かを判定します。
        /// SceneView.mouseOverWindowはScene切替直後に旧Viewを指すため、入力所有権には使いません。
        /// </summary>
        internal static bool IsPointerEventOwnedBySceneViewForTesting(
            EventType eventType,
            int button,
            bool alt,
            Vector2 mousePosition,
            int pixelWidth,
            int pixelHeight)
        {
            bool rightPointerEvent =
                eventType == EventType.MouseDown || eventType == EventType.MouseDrag;
            return rightPointerEvent && button == 1 && !alt &&
                pixelWidth > 0 && pixelHeight > 0 &&
                float.IsFinite(mousePosition.x) && float.IsFinite(mousePosition.y) &&
                mousePosition.x >= 0.0f && mousePosition.x < pixelWidth &&
                mousePosition.y >= 0.0f && mousePosition.y < pixelHeight;
        }

        internal static bool ShouldRoutePointerEventForTesting(
            bool hasLatchedGesture,
            EventType eventType,
            int button,
            bool alt,
            Vector2 mousePosition,
            int pixelWidth,
            int pixelHeight)
        {
            // MouseDown時点でScene Viewが所有したRMB clutchは、Unity標準と同じく
            // MouseUpまでcaptureを維持します。MouseJumpingや大きな物理マウス移動で
            // cursor座標が一時的にviewport外へ出ても、同じMouseDragを捨てません。
            if (hasLatchedGesture)
            {
                return eventType == EventType.MouseDrag && button == 1 && !alt;
            }

            return IsPointerEventOwnedBySceneViewForTesting(
                eventType,
                button,
                alt,
                mousePosition,
                pixelWidth,
                pixelHeight);
        }

        /// <summary>
        /// MouseDownで所有済みのgestureは、Unity標準clutchがTools.viewToolをFPSへ
        /// 反映するより先に最初のMouseDragが届いても継続します。MouseDownを取り逃した
        /// 復旧経路だけは、UnityがFPS操作だと確定した場合に限定します。
        /// </summary>
        internal static bool ShouldHandleDragForTesting(
            bool hasLatchedGesture,
            ViewTool viewTool) =>
            hasLatchedGesture || viewTool == ViewTool.FPS;

        /// <summary>ビュー退出だけでは終了せず、実際のアプリフォーカス喪失だけで解除します。</summary>
        internal static bool ShouldCancelOnIgnoreForTesting(bool applicationActive) => !applicationActive;

        internal static void ResetDiagnosticsForTesting(SceneView sceneView)
        {
            if (sceneView != null && States.TryGetValue(sceneView, out DragState state))
            {
                ReleaseMouseJumping(state);
                sceneView.rootVisualElement.UnregisterCallback<ContextualMenuPopulateEvent>(
                    OnContextMenu, TrickleDown.TrickleDown);
                States.Remove(sceneView);
            }
        }

        private static bool TryBegin(SceneView sceneView, string source)
        {
            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 logicalEye) ||
                !Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out Omni.Logical.SceneViewViewportController.ViewportStateSnapshot snapshot))
            {
                return false;
            }

            if (!States.TryGetValue(sceneView, out DragState state))
            {
                state = new DragState();
                States.Add(sceneView, state);
                sceneView.rootVisualElement.RegisterCallback<ContextualMenuPopulateEvent>(
                    OnContextMenu, TrickleDown.TrickleDown);
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            state.SuppressContextMenu = false;
            state.Active = true;
            state.Completed = false;
            state.StartRotation = sceneView.rotation;
            state.StartEye = logicalEye;
            state.StartFocusPivot = snapshot.FocusPivot;
            state.RotationOriginEye = logicalEye;
            state.RotationOriginFocusPivot = snapshot.FocusPivot;
            state.StartPivotDistance = sceneView.cameraDistance;
            state.Orthographic = sceneView.camera.orthographic;
            state.RotationBasis = settings.LookRotationBasis;
            state.InvertHorizontal = settings.LookInvertHorizontal;
            state.InvertVertical = settings.LookInvertVertical;
            state.CumulativeDelta = Vector2.zero;
            state.AppliedDragEventCount = 0;
            state.LastAppliedRotation = Quaternion.identity;
            state.HasLastAppliedRotation = false;
            state.LastDiagnostic = "active";
            state.BeginSource = source;
            state.BeginFocusedWindowName = EditorWindow.focusedWindow != null
                ? EditorWindow.focusedWindow.GetType().Name
                : "<none>";
            state.BeginMouseOverIsSceneView = ReferenceEquals(SceneView.mouseOverWindow, sceneView);
            state.BeginViewTool = Tools.viewTool;
            if (s_EnableFocusDiagnosticsForTesting)
            {
                Debug.Log(
                    $"[OmniSpaceLookDriver][DIAG] begin source={source} " +
                    $"focusedWindow={state.BeginFocusedWindowName} " +
                    $"mouseOverIsSceneView={state.BeginMouseOverIsSceneView} " +
                    $"viewTool={state.BeginViewTool} rotation={state.StartRotation.eulerAngles} " +
                    $"eye={logicalEye}");
            }
            return true;
        }

        private static void Complete(SceneView sceneView)
        {
            Complete(sceneView, "completed:mouse-up");
        }

        private static void Complete(SceneView sceneView, string diagnostic)
        {
            if (sceneView != null && States.TryGetValue(sceneView, out DragState state))
            {
                ReleaseMouseJumping(state);
                state.Active = false;
                state.Completed = true;
                state.LastDiagnostic = diagnostic;
            }
        }

        private static bool IsRotationEligible(SceneView sceneView) =>
            sceneView != null &&
            IsRotationEligibleForTesting(
                sceneView.in2DMode,
                sceneView.isRotationLocked);

        private static void OnEditorFocusChanged(bool focused)
        {
            if (!focused)
            {
                ClearAll();
            }
        }

        /// <summary>UI Toolkit側のメニューも同じRMB履歴で抑止します。次の押下で解除します。</summary>
        private static void OnContextMenu(ContextualMenuPopulateEvent evt)
        {
            foreach (var pair in States)
                if (pair.Key != null && ReferenceEquals(evt.currentTarget, pair.Key.rootVisualElement) &&
                    pair.Value.SuppressContextMenu)
                {
                    evt.menu.MenuItems().Clear();
                    evt.StopImmediatePropagation();
                    return;
                }
        }

        private static void ClearAll()
        {
            foreach (var pair in States)
                if (pair.Key != null)
                    pair.Key.rootVisualElement.UnregisterCallback<ContextualMenuPopulateEvent>(
                        OnContextMenu, TrickleDown.TrickleDown);
            foreach (var state in States.Values) ReleaseMouseJumping(state);
            States.Clear();
        }

        private static void ReleaseMouseJumping(DragState state)
        {
            if (state.OwnedControlId != 0 && GUIUtility.hotControl == state.OwnedControlId)
                GUIUtility.hotControl = 0;
            state.OwnedControlId = 0;
            if (!state.WantsMouseJumping) return;
            state.WantsMouseJumping = false;
            EditorGUIUtility.SetWantsMouseJumping(0);
        }

        internal static bool ShouldSuppressContextMenu(SceneView sceneView) =>
            sceneView != null && States.TryGetValue(sceneView, out DragState state) && state.SuppressContextMenu;

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private sealed class DragState
        {
            internal int OwnedControlId;
            internal bool WantsMouseJumping;
            internal bool SuppressContextMenu;
            internal bool Active;
            internal bool Completed;
            internal Quaternion StartRotation;
            internal Omni.Logical.Position3 StartEye;
            internal Omni.Logical.Position3 StartFocusPivot;
            internal Omni.Logical.Position3 RotationOriginEye;
            internal Omni.Logical.Position3 RotationOriginFocusPivot;
            internal float StartPivotDistance;
            internal bool Orthographic;
            internal OmniLookRotationBasis RotationBasis;
            internal bool InvertHorizontal;
            internal bool InvertVertical;
            internal Vector2 CumulativeDelta;
            internal int AppliedDragEventCount;
            internal Quaternion LastAppliedRotation;
            internal bool HasLastAppliedRotation;
            internal string LastDiagnostic;
            internal string BeginSource;
            internal string BeginFocusedWindowName;
            internal bool BeginMouseOverIsSceneView;
            internal ViewTool BeginViewTool;
        }
    }
}
