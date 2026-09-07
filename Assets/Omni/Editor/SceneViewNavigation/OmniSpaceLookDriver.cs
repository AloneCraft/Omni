using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity標準RMBクラッチを維持したまま、姿勢計算だけをカメラlocal軸基準へ置き換えます。
    /// </summary>
    /// <remarks>
    /// <para>
    /// MouseDown／MouseUp／Ignoreは消費しません。Unity標準のhotControl、MouseJumping、
    /// RMB+WASD、drag/click識別はそのまま機能します。
    /// </para>
    /// <para>
    /// 全てのMouseDragはduringSceneGuiで即座に消費し、ドラッグ開始Quaternionと累積deltaから
    /// 姿勢を再構成して同じフレーム内で適用します。以前は最初の1回だけUnity標準へ委ねていましたが、
    /// これはUnity標準のworld-up軸回転とOmniのlocal軸回転の計算式が1回目と2回目で切り替わるため、
    /// sceneView.rotationが不連続にジャンプし、座標軸表示のジッターとして視認される副作用があった
    /// ため撤廃しました。
    /// </para>
    /// <para>
    /// 単純右クリックのコンテキストメニュー誤発火は懸念していません。Unity 6000.5.10f1の
    /// UnityEditor.dllをILSpyで逆コンパイルして確認済みの事実として、クリック/ドラッグ判定は
    /// <c>SceneViewMotion.m_Drag</c>（private、<c>HandleMouseDrag</c>が呼ばれない限りtrueに
    /// ならない状態）を一切参照せず、<c>UnityEditor.ShortcutManagement.Trigger</c>が
    /// MouseDown位置からの物理移動量が6ピクセルを超えたかどうかだけで独自に判定しています。
    /// この判定は<c>EditorApplication.globalEventHandler</c>経由でduringSceneGuiより前に
    /// 完了するため、OmniがMouseDragをいつ・どう消費してもこの判定には影響しません。
    /// </para>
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

            if (!OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                Cancel(sceneView, "cancelled:overlay-hidden");
                return false;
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
                if (States.TryGetValue(sceneView, out DragState ignoredState) &&
                    ShouldCompleteOnIgnoreForTesting(
                        ignoredState.Active,
                        ignoredState.AppliedDragEventCount,
                        GUIUtility.hotControl))
                {
                    Complete(sceneView, "completed:event-ignore-after-drag");
                }
                else
                {
                    Cancel(sceneView, "cancelled:event-ignore");
                }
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
                    current.type,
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
                    state.InvertHorizontal,
                    state.InvertVertical,
                    out Quaternion rotation))
            {
                Cancel(sceneView, "cancelled:invalid-delta");
                return false;
            }

            bool applied = state.Orthographic
                ? SceneViewLogicalViewportController.TryApplyTrackballOrbitAroundTarget(
                    sceneView,
                    TrackballOrbitTargetMode.LogicalPivotFallback,
                    state.RotationOriginFocusPivot,
                    state.RotationOriginEye,
                    state.StartRotation,
                    state.StartPivotDistance,
                    rotation)
                : SceneViewLogicalViewportController.TryMoveLogicalCamera(
                    sceneView, state.RotationOriginEye, rotation);
            if (!applied)
            {
                Cancel(sceneView, "cancelled:apply-failed");
                return false;
            }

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

            current.Use();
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
        internal static void NotifyLogicalTranslation(
            SceneView sceneView, in LogicalVector3 logicalDelta)
        {
            if (sceneView == null ||
                logicalDelta == LogicalVector3.Zero ||
                !States.TryGetValue(sceneView, out DragState state) ||
                !state.Active)
            {
                return;
            }

            if (!TryRebaseForLogicalTranslation(
                    state.RotationOriginEye,
                    state.RotationOriginFocusPivot,
                    logicalDelta,
                    out LogicalPosition3 rebasedEye,
                    out LogicalPosition3 rebasedFocusPivot))
            {
                Cancel(sceneView, "cancelled:translation-rebase-failed");
                return;
            }

            // StartEyeはMouseDown時の診断証拠として不変に保ち、適用基準だけを移動します。
            state.RotationOriginEye = rebasedEye;
            state.RotationOriginFocusPivot = rebasedFocusPivot;
        }

        /// <summary>自由飛行差分をRMB回転のEye／Focus基準へ同じ量だけ加算します。</summary>
        internal static bool TryRebaseForLogicalTranslation(
            in LogicalPosition3 originEye,
            in LogicalPosition3 originFocusPivot,
            in LogicalVector3 logicalDelta,
            out LogicalPosition3 rebasedEye,
            out LogicalPosition3 rebasedFocusPivot)
        {
            rebasedEye = LogicalPosition3.Zero;
            rebasedFocusPivot = LogicalPosition3.Zero;
            return LogicalPosition3.TryAdd(originEye, logicalDelta, out rebasedEye) &&
                LogicalPosition3.TryAdd(
                    originFocusPivot, logicalDelta, out rebasedFocusPivot);
        }

        private static void Cancel(SceneView sceneView, string diagnostic)
        {
            if (sceneView != null && States.TryGetValue(sceneView, out DragState state))
            {
                state.Active = false;
                state.LastDiagnostic = diagnostic;
            }
        }

        /// <summary>直近の実RMB gestureで製品経路が受け取った入力と適用結果です。</summary>
        internal readonly struct SpaceLookDiagnostics
        {
            internal readonly bool Completed;
            internal readonly Quaternion StartRotation;
            internal readonly LogicalPosition3 StartEye;
            internal readonly LogicalPosition3 RotationOriginEye;
            internal readonly Vector2 CumulativeDelta;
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
                LogicalPosition3 startEye,
                LogicalPosition3 rotationOriginEye,
                Vector2 cumulativeDelta,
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

        /// <summary>
        /// Unity標準RMB clutchがMouseUpを消費し、解放後のIgnoreだけを公開する場合の
        /// 終了判定です。実際に姿勢を適用済みで、他GUI controlも所有していないgestureだけを
        /// 正常完了とし、未開始や競合中のIgnoreはCancelのままにします。
        /// </summary>
        internal static bool ShouldCompleteOnIgnoreForTesting(
            bool active,
            int appliedDragEventCount,
            int hotControl) =>
            active && appliedDragEventCount > 0 && hotControl == 0;

        internal static void ResetDiagnosticsForTesting(SceneView sceneView)
        {
            if (sceneView != null)
            {
                States.Remove(sceneView);
            }
        }

        private static bool TryBegin(SceneView sceneView, string source)
        {
            if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    sceneView, out LogicalPosition3 logicalEye) ||
                !SceneViewLogicalViewportController.TryGetViewportStateSnapshot(
                    sceneView,
                    out SceneViewLogicalViewportController.ViewportStateSnapshot snapshot))
            {
                return false;
            }

            if (!States.TryGetValue(sceneView, out DragState state))
            {
                state = new DragState();
                States.Add(sceneView, state);
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            state.Active = true;
            state.Completed = false;
            state.StartRotation = sceneView.rotation;
            state.StartEye = logicalEye;
            state.StartFocusPivot = snapshot.LogicalFocusPivot;
            state.RotationOriginEye = logicalEye;
            state.RotationOriginFocusPivot = snapshot.LogicalFocusPivot;
            state.StartPivotDistance = sceneView.cameraDistance;
            state.Orthographic = sceneView.camera.orthographic;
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

        private static void ClearAll()
        {
            States.Clear();
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private sealed class DragState
        {
            internal bool Active;
            internal bool Completed;
            internal Quaternion StartRotation;
            internal LogicalPosition3 StartEye;
            internal LogicalPosition3 StartFocusPivot;
            internal LogicalPosition3 RotationOriginEye;
            internal LogicalPosition3 RotationOriginFocusPivot;
            internal float StartPivotDistance;
            internal bool Orthographic;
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
