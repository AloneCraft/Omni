using System;
using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity 6000.5／6000.6のScene View飛行で、RMBより後にW/A/S/D/Q/Eを離したときの
    /// <c>SceneViewMotion.SetInputVector</c>例外を防ぎます。
    /// </summary>
    /// <remarks>
    /// UnityはRMBのクラッチ終了時に<c>CameraFlyModeContext.window</c>をnullへ戻しますが、
    /// その後に届く移動キーの<c>ShortcutStage.End</c>ではnull確認なしに
    /// <c>window.Repaint()</c>を呼びます。RMB MouseUp時点で移動入力が残っている場合だけ
    /// Scene View参照を一時的に維持し、最後の移動キーKeyUpをUnityが処理した後に
    /// 自分が維持した参照だけを解放します。Unity標準のShortcut割当や入力ベクトル自体は
    /// 通常の解放順では変更しません。操作所有View／Cameraが失われた場合だけ、Unityの
    /// コンテキスト終了処理で当該飛行を終了し、別Viewへの移動入力の持ち越しを防ぎます。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniCameraFlyModeContextGuard
    {
        private const BindingFlags StaticMembers =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags InstanceMembers =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static bool s_Resolved;
        private static FieldInfo s_CameraFlyModeContextField;
        private static PropertyInfo s_WindowProperty;
        private static PropertyInfo s_ContextActiveProperty;
        private static PropertyInfo s_ShortcutIntegrationInstanceProperty;
        private static PropertyInfo s_ControllerTriggerProperty;
        private static FieldInfo s_ActiveClutchesField;
        private static FieldInfo s_ActiveClutchContextField;
        private static EventInfo s_BeforeShortcutInvokedEvent;
        private static FieldInfo s_ShortcutArgumentsContextField;
        private static FieldInfo s_ShortcutArgumentsStageField;
        private static Delegate s_BeforeShortcutInvokedHandler;
        private static object s_SubscribedTrigger;
        private static SceneView s_ActiveSceneView;
        private static SceneView s_GuardedSceneView;
        private static SceneView s_GestureOwner;
        private static Camera s_GestureOwnerCamera;
        private static object s_GestureOwnerMotion;
        private static MethodInfo s_DeactivateClutchContext;
        private static MethodInfo s_CompleteMotion;
        private static MethodInfo s_ResetMotion;
        private static GuardPhase s_Phase;
        private static HeldFlyKeyMask s_HeldFlyKeys;
        private static bool s_ShortcutEndNeedsReconciliation;
        private static LeaseReason s_LeaseReason;
        private static int s_DeferredGeneration;
        private static bool s_UnsupportedWarningLogged;

        static OmniCameraFlyModeContextGuard()
        {
            SceneView.beforeSceneGui -= OnBeforeSceneGui;
            SceneView.beforeSceneGui += OnBeforeSceneGui;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            EditorApplication.quitting -= OnEditorQuitting;
            EditorApplication.quitting += OnEditorQuitting;
            EditorApplication.focusChanged -= OnEditorFocusChanged;
            EditorApplication.focusChanged += OnEditorFocusChanged;
            EditorApplication.update -= ReconcileContextLease;
            EditorApplication.update += ReconcileContextLease;
            EditorApplication.delayCall -= ResolveShortcutObserverAfterEditorInitialization;
            EditorApplication.delayCall += ResolveShortcutObserverAfterEditorInitialization;
        }

        /// <summary>
        /// Scene Viewへ届いた実入力とUnity標準Shortcutの反射状態を監視します。
        /// </summary>
        /// <param name="sceneView">現在OnGUIを処理しているScene View。nullなら何もしません。</param>
        private static void OnBeforeSceneGui(SceneView sceneView)
        {
            EndGestureIfOwnerWasLost();
            Event current = Event.current;
            if (sceneView == null || current == null)
            {
                return;
            }

            EventType eventType = current.type == EventType.Used
                ? current.rawType
                : current.type;

            if (eventType == EventType.MouseDown && current.button == 1)
            {
                // 新しいRMBクラッチはUnity自身が所有します。前回の補償所有権だけを破棄し、
                // このScene View専用のキーラッチを開始します。
                EnsureResolved();
                InvalidateDeferredActions();
                s_ActiveSceneView = sceneView;
                s_GestureOwner = sceneView;
                s_GestureOwnerCamera = sceneView.camera;
                s_GestureOwnerMotion = OmniNativeFlightStepBridge.TryRead(sceneView, out var motionSample)
                    ? motionSample.Motion : null;
                s_GuardedSceneView = null;
                s_HeldFlyKeys = HeldFlyKeyMask.None;
                s_ShortcutEndNeedsReconciliation = false;
                s_LeaseReason = LeaseReason.None;
                s_Phase = GuardPhase.Flying;
                return;
            }

            if (!ReferenceEquals(s_ActiveSceneView, sceneView) &&
                s_Phase != GuardPhase.Idle)
            {
                return;
            }

            if (eventType == EventType.KeyDown && TryGetFlyKeyMask(
                    current.keyCode, out HeldFlyKeyMask keyDownMask))
            {
                if (s_Phase != GuardPhase.Idle)
                {
                    s_HeldFlyKeys |= keyDownMask;
                }

                return;
            }

            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState =
                OmniSceneNavigationInputBridge.GetInputState(out _);
            if (ShouldKeepWindowAliveForTesting(
                    eventType,
                    current.button,
                    inputState,
                    s_HeldFlyKeys != HeldFlyKeyMask.None))
            {
                s_ActiveSceneView = sceneView;
                s_Phase = GuardPhase.AwaitingFinalKeyUp;
                TryKeepWindowAlive(sceneView);
                ScheduleRestoreAfterNativeMouseUp(sceneView);
                return;
            }

            if (eventType == EventType.MouseUp && current.button == 1)
            {
                ResetTrackingWithoutChangingUnityContext();
                return;
            }

            if (eventType == EventType.KeyUp && TryGetFlyKeyMask(
                    current.keyCode, out HeldFlyKeyMask keyUpMask))
            {
                s_HeldFlyKeys &= ~keyUpMask;
                if (ShouldScheduleReleaseAfterShortcutForTesting(
                        eventType,
                        current.keyCode,
                        s_Phase == GuardPhase.AwaitingFinalKeyUp,
                        s_HeldFlyKeys != HeldFlyKeyMask.None))
                {
                    ScheduleReleaseAfterNativeKeyUp(sceneView);
                }
            }
        }

        /// <summary>現在のUnity Editor内部契約を解決できるかを返します。</summary>
        internal static bool IsSupportedForTesting
        {
            get
            {
                EnsureResolved();
                return IsSupported;
            }
        }

        /// <summary>テスト用に現在の参照リース状態を返します。</summary>
        internal static CameraFlyModeContextGuardSnapshot GetSnapshotForTesting()
        {
            bool hasPendingFlyClutch = false;
            bool isCameraFlyContextActive = false;
            TryGetLeaseState(out hasPendingFlyClutch, out isCameraFlyContextActive);
            return new CameraFlyModeContextGuardSnapshot(
                IsSupported,
                s_Phase.ToString(),
                s_GuardedSceneView != null
                    ? EntityId.ToULong(s_GuardedSceneView.GetEntityId())
                    : 0UL,
                s_HeldFlyKeys != HeldFlyKeyMask.None,
                hasPendingFlyClutch,
                isCameraFlyContextActive,
                s_LeaseReason.ToString());
        }

        /// <summary>RMB解放後も移動キーが残る危険区間かを返します。</summary>
        internal static bool ShouldKeepWindowAliveForTesting(
            EventType eventType,
            int mouseButton,
            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState,
            bool hasLatchedFlyKey)
        {
            return eventType == EventType.MouseUp &&
                mouseButton == 1 &&
                (hasLatchedFlyKey ||
                 inputState == OmniSceneNavigationInputBridge.SceneNavigationInputState.Active);
        }

        /// <summary>Scene／フォーカス遷移後も参照リースが必要かを返します。</summary>
        internal static bool ShouldRetainLeaseForTesting(
            bool hasPendingUnityFlyClutch,
            bool isCameraFlyContextActive,
            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState,
            bool hasLatchedFlyKey,
            bool hasDeferredNativeInput)
        {
            return hasPendingUnityFlyClutch ||
                isCameraFlyContextActive ||
                inputState == OmniSceneNavigationInputBridge.SceneNavigationInputState.Active ||
                hasLatchedFlyKey ||
                hasDeferredNativeInput;
        }

        /// <summary>最後のScene View移動キー解放後に遅延解放を予約すべきかを返します。</summary>
        internal static bool ShouldScheduleReleaseAfterShortcutForTesting(
            EventType eventType,
            KeyCode keyCode,
            bool awaitingFinalKeyUp,
            bool hasLatchedFlyKey)
        {
            return eventType == EventType.KeyUp &&
                IsFlyKey(keyCode) &&
                awaitingFinalKeyUp &&
                !hasLatchedFlyKey;
        }

        private static bool IsFlyKey(KeyCode keyCode)
        {
            return keyCode == KeyCode.W ||
                keyCode == KeyCode.A ||
                keyCode == KeyCode.S ||
                keyCode == KeyCode.D ||
                keyCode == KeyCode.Q ||
                keyCode == KeyCode.E;
        }

        /// <summary>Unityの飛行入力として監視するキーかを返します。</summary>
        internal static bool IsFlyKeyForTesting(KeyCode keyCode)
        {
            return IsFlyKey(keyCode);
        }

        private static bool TryGetFlyKeyMask(
            KeyCode keyCode,
            out HeldFlyKeyMask mask)
        {
            mask = keyCode switch
            {
                KeyCode.W => HeldFlyKeyMask.Forward,
                KeyCode.A => HeldFlyKeyMask.Left,
                KeyCode.S => HeldFlyKeyMask.Backward,
                KeyCode.D => HeldFlyKeyMask.Right,
                KeyCode.Q => HeldFlyKeyMask.Down,
                KeyCode.E => HeldFlyKeyMask.Up,
                _ => HeldFlyKeyMask.None,
            };
            return mask != HeldFlyKeyMask.None;
        }

        private static void ScheduleRestoreAfterNativeMouseUp(SceneView sceneView)
        {
            int generation = ++s_DeferredGeneration;
            EditorApplication.delayCall += () =>
            {
                if (generation != s_DeferredGeneration ||
                    s_Phase != GuardPhase.AwaitingFinalKeyUp ||
                    sceneView == null ||
                    !ReferenceEquals(sceneView, s_ActiveSceneView))
                {
                    return;
                }

                // Unity 6.6ではbeforeSceneGui後にTemporaryFPSがwindowをnullへ戻す順序があるため、
                // ネイティブMouseUp処理の完了後にもう一度だけ補償参照を確定します。
                TryKeepWindowAlive(sceneView);
            };
        }

        private static void ScheduleReleaseAfterNativeKeyUp(SceneView sceneView)
        {
            int generation = ++s_DeferredGeneration;
            EditorApplication.delayCall += () =>
            {
                if (generation != s_DeferredGeneration ||
                    s_Phase != GuardPhase.AwaitingFinalKeyUp ||
                    sceneView == null ||
                    !ReferenceEquals(sceneView, s_ActiveSceneView))
                {
                    return;
                }

                TryReleaseLeaseWhenSafe(sceneView);
            };
        }

        /// <summary>
        /// Overlay非表示時にOmniの飛行を終了しつつ、Unityへ残る最後のKeyUpだけは安全に通します。
        /// </summary>
        internal static void PrepareForOverlayHidden(SceneView sceneView)
        {
            if (sceneView == null ||
                (!ReferenceEquals(sceneView, s_ActiveSceneView) &&
                 !ReferenceEquals(sceneView, s_GuardedSceneView)))
            {
                return;
            }

            PrepareForStateChange(sceneView);
        }

        /// <summary>
        /// Scene／Prefab Stage／Play Mode／フォーカス遷移で、Unityに残る飛行Shortcutの終了に
        /// 必要なScene View参照だけをリースします。
        /// </summary>
        internal static void PrepareForStateChange()
        {
            PrepareForStateChange(null);
        }

        private static void PrepareForStateChange(SceneView preferredSceneView)
        {
            InvalidateDeferredActions();
            if (!TryEvaluateRetention(out LeaseReason reason))
            {
                ReleaseGuardedWindowNow();
                return;
            }

            SceneView leaseSceneView = ResolveLiveSceneView(preferredSceneView);
            if (leaseSceneView == null)
            {
                // Shortcut状態には触れない。Scene Viewが再び利用可能になったとき、updateで再調停する。
                ResetTrackingWithoutChangingUnityContext();
                return;
            }

            s_ActiveSceneView = leaseSceneView;
            s_Phase = GuardPhase.AwaitingFinalKeyUp;
            s_LeaseReason = reason;
            TryKeepWindowAlive(leaseSceneView);
        }

        /// <summary>
        /// UnityがShortcutを実行する直前に、CameraFlyModeContextで動く飛行キーのEndだけを補償します。
        /// RMBクラッチや他ツールのShortcut状態は開始・終了・削除しません。
        /// </summary>
        private static void OnBeforeUnityShortcutInvoked(object unusedEntry, object shortcutArguments)
        {
            if (!TryGetContext(out object context) ||
                !IsCameraFlyContextEnd(shortcutArguments, context))
            {
                return;
            }

            // Focus reset can complete a shortcut without sending KeyUp to Scene GUI.
            // Do not clear the latch here: Unity has not executed End (or cleared its
            // clutch dictionary) yet. Reconcile only after returning to Editor update.
            s_ShortcutEndNeedsReconciliation = true;
            SceneView leaseSceneView = ResolveLiveSceneView(null);
            if (leaseSceneView == null)
            {
                return;
            }

            s_ActiveSceneView = leaseSceneView;
            s_Phase = GuardPhase.AwaitingFinalKeyUp;
            s_LeaseReason = LeaseReason.UnityFlyClutch;
            TryKeepWindowAlive(leaseSceneView);
        }

        private static bool IsCameraFlyContextEnd(object shortcutArguments, object context)
        {
            if (shortcutArguments == null ||
                s_ShortcutArgumentsContextField == null ||
                s_ShortcutArgumentsStageField == null)
            {
                return false;
            }

            try
            {
                object shortcutContext = s_ShortcutArgumentsContextField.GetValue(shortcutArguments);
                object stage = s_ShortcutArgumentsStageField.GetValue(shortcutArguments);
                return ReferenceEquals(shortcutContext, context)
                    && Convert.ToInt32(stage) == 1;
            }
            catch (Exception exception)
            {
                Disable(nameof(IsCameraFlyContextEnd), exception);
                return false;
            }
        }

        private static void TryReleaseLeaseWhenSafe(SceneView fallbackSceneView)
        {
            if (TryEvaluateRetention(out LeaseReason reason))
            {
                SceneView leaseSceneView = ResolveLiveSceneView(fallbackSceneView);
                if (leaseSceneView != null)
                {
                    s_ActiveSceneView = leaseSceneView;
                    s_Phase = GuardPhase.AwaitingFinalKeyUp;
                    s_LeaseReason = reason;
                    TryKeepWindowAlive(leaseSceneView);
                }

                return;
            }

            ReleaseGuardedWindowNow();
        }

        private static bool TryEvaluateRetention(out LeaseReason reason)
        {
            reason = LeaseReason.None;
            if (!TryGetLeaseState(out bool hasPendingUnityFlyClutch, out bool isCameraFlyContextActive))
            {
                return false;
            }

            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState =
                OmniSceneNavigationInputBridge.GetInputState(out _);
            if (!ShouldRetainLeaseForTesting(
                    hasPendingUnityFlyClutch,
                    isCameraFlyContextActive,
                    inputState,
                    s_HeldFlyKeys != HeldFlyKeyMask.None,
                    hasDeferredNativeInput: false))
            {
                return false;
            }

            if (hasPendingUnityFlyClutch)
            {
                reason = LeaseReason.UnityFlyClutch;
            }
            else if (isCameraFlyContextActive)
            {
                reason = LeaseReason.UnityFlyContext;
            }
            else if (s_HeldFlyKeys != HeldFlyKeyMask.None ||
                     inputState == OmniSceneNavigationInputBridge.SceneNavigationInputState.Active)
            {
                reason = LeaseReason.LocalInput;
            }
            else
            {
                reason = LeaseReason.DeferredNativeInput;
            }

            return true;
        }

        private static bool TryGetLeaseState(
            out bool hasPendingUnityFlyClutch,
            out bool isCameraFlyContextActive)
        {
            hasPendingUnityFlyClutch = false;
            isCameraFlyContextActive = false;
            if (!TryGetContext(out object context))
            {
                return false;
            }

            if (!TryGetTrigger(out object trigger))
            {
                return false;
            }

            return TryReadFlyClutchState(
                context,
                trigger,
                out hasPendingUnityFlyClutch,
                out isCameraFlyContextActive);
        }

        private static bool TryReadFlyClutchState(
            object context,
            object trigger,
            out bool hasPendingUnityFlyClutch,
            out bool isCameraFlyContextActive)
        {
            hasPendingUnityFlyClutch = false;
            isCameraFlyContextActive = false;
            try
            {
                isCameraFlyContextActive =
                    s_ContextActiveProperty.GetValue(context) is bool active && active;
                IDictionary activeClutches = s_ActiveClutchesField.GetValue(trigger) as IDictionary;
                if (activeClutches == null)
                {
                    Disable(nameof(TryReadFlyClutchState), null);
                    return false;
                }

                foreach (DictionaryEntry clutch in activeClutches)
                {
                    if (clutch.Key is not KeyCode keyCode || !IsFlyKey(keyCode))
                    {
                        continue;
                    }

                    object clutchContext = s_ActiveClutchContextField.GetValue(clutch.Value);
                    if (ReferenceEquals(clutchContext, context))
                    {
                        hasPendingUnityFlyClutch = true;
                        break;
                    }
                }

                return true;
            }
            catch (Exception exception)
            {
                Disable(nameof(TryReadFlyClutchState), exception);
                return false;
            }
        }

        private static void TryKeepWindowAlive(SceneView sceneView)
        {
            if (!TryGetContext(out object context))
            {
                return;
            }

            try
            {
                EditorWindow currentWindow = s_WindowProperty.GetValue(context) as EditorWindow;
                if (currentWindow != null && !ReferenceEquals(currentWindow, sceneView))
                {
                    // 別Scene Viewの新しいクラッチを横取りしません。
                    return;
                }

                if (currentWindow == null)
                {
                    s_WindowProperty.SetValue(context, sceneView);
                }

                s_GuardedSceneView = sceneView;
            }
            catch (Exception exception)
            {
                Disable(nameof(TryKeepWindowAlive), exception);
            }
        }

        private static void ReleaseGuardedWindowNow()
        {
            InvalidateDeferredActions();
            ClearGestureOwner();
            SceneView guardedSceneView = s_GuardedSceneView;
            s_ActiveSceneView = null;
            s_GuardedSceneView = null;
            s_HeldFlyKeys = HeldFlyKeyMask.None;
            s_ShortcutEndNeedsReconciliation = false;
            s_LeaseReason = LeaseReason.None;
            s_Phase = GuardPhase.Idle;
            if (guardedSceneView == null || !TryGetContext(out object context))
            {
                return;
            }

            try
            {
                if (ReferenceEquals(s_WindowProperty.GetValue(context), guardedSceneView))
                {
                    s_WindowProperty.SetValue(context, null);
                }
            }
            catch (Exception exception)
            {
                Disable(nameof(ReleaseGuardedWindowNow), exception);
            }
        }

        private static void ResetTrackingWithoutChangingUnityContext()
        {
            InvalidateDeferredActions();
            ClearGestureOwner();
            s_ActiveSceneView = null;
            s_GuardedSceneView = null;
            s_HeldFlyKeys = HeldFlyKeyMask.None;
            s_ShortcutEndNeedsReconciliation = false;
            s_LeaseReason = LeaseReason.None;
            s_Phase = GuardPhase.Idle;
        }

        private static void InvalidateDeferredActions()
        {
            unchecked
            {
                s_DeferredGeneration++;
            }
        }

        private static void OnEditorFocusChanged(bool focused)
        {
            if (!focused)
            {
                PrepareForStateChange();
            }
        }

        private static void ReconcileContextLease()
        {
            EndGestureIfOwnerWasLost();
            if (s_Phase == GuardPhase.Idle && s_GuardedSceneView == null)
            {
                return;
            }

            if (s_ShortcutEndNeedsReconciliation &&
                TryGetLeaseState(out bool pendingClutch, out bool contextActive) &&
                !pendingClutch && !contextActive &&
                OmniSceneNavigationInputBridge.GetInputState(out _) ==
                    OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle)
            {
                // Native End is the authority when no Scene GUI KeyUp arrives.
                // No shortcut, context, or navigation axis is changed by this reconciliation.
                s_HeldFlyKeys = HeldFlyKeyMask.None;
                s_ShortcutEndNeedsReconciliation = false;
            }

            if (!TryEvaluateRetention(out LeaseReason reason))
            {
                ReleaseGuardedWindowNow();
                return;
            }

            SceneView leaseSceneView = ResolveLiveSceneView(null);
            if (leaseSceneView == null)
            {
                return;
            }

            s_ActiveSceneView = leaseSceneView;
            s_Phase = GuardPhase.AwaitingFinalKeyUp;
            s_LeaseReason = reason;
            TryKeepWindowAlive(leaseSceneView);
        }

        private static void OnBeforeAssemblyReload()
        {
            ReleaseGuardedWindowNow();
            UnsubscribeShortcutObserver();
        }

        private static void OnEditorQuitting()
        {
            ReleaseGuardedWindowNow();
            UnsubscribeShortcutObserver();
        }

        private static SceneView ResolveLiveSceneView(SceneView preferredSceneView)
        {
            if (preferredSceneView != null)
            {
                return preferredSceneView;
            }

            if (s_ActiveSceneView != null)
            {
                return s_ActiveSceneView;
            }

            if (s_GuardedSceneView != null)
            {
                return s_GuardedSceneView;
            }

            if (SceneView.lastActiveSceneView != null)
            {
                return SceneView.lastActiveSceneView;
            }

            foreach (object candidate in SceneView.sceneViews)
            {
                if (candidate is SceneView sceneView && sceneView != null)
                {
                    return sceneView;
                }
            }

            return null;
        }

        private static void ClearGestureOwner()
        {
            s_GestureOwner = null;
            s_GestureOwnerCamera = null;
            s_GestureOwnerMotion = null;
        }

        /// <summary>失われたViewの入力を別Viewの飛行として継続せず、Unity自身のEndへ渡します。</summary>
        private static void EndGestureIfOwnerWasLost()
        {
            if (ReferenceEquals(s_GestureOwner, null) ||
                (s_GestureOwner != null && s_GestureOwnerCamera != null &&
                 s_GestureOwner.camera == s_GestureOwnerCamera))
            {
                return;
            }
            object motion = s_GestureOwnerMotion;
            SceneView owner = s_GestureOwner;
            ClearGestureOwner();
            if (!TryGetContext(out object context) || !TryGetTrigger(out object trigger))
            {
                return;
            }
            try
            {
                EditorWindow contextWindow = s_WindowProperty.GetValue(context) as EditorWindow;
                if (contextWindow != null && !ReferenceEquals(contextWindow, owner) &&
                    !ReferenceEquals(contextWindow, s_GuardedSceneView))
                {
                    // Unityが別Viewで新しい操作を始めた場合、その所有権は終了しません。
                    ResetTrackingWithoutChangingUnityContext();
                    return;
                }
                SceneView repaintTarget = ResolveLiveSceneView(null);
                if (repaintTarget == null)
                {
                    // 生存Viewがない時はRepaint用参照を捏造しません。
                    return;
                }
                TryKeepWindowAlive(repaintTarget);
                // 全ShortcutのResetではなく、CameraFlyModeContextのキーEndだけを実行します。
                s_DeactivateClutchContext.Invoke(trigger, new[] { context });
                if (motion != null)
                {
                    s_CompleteMotion.Invoke(motion, null);
                    s_ResetMotion.Invoke(motion, null);
                }
                ReleaseGuardedWindowNow();
            }
            catch (Exception exception)
            {
                Disable(nameof(EndGestureIfOwnerWasLost), exception);
            }
        }

        private static bool TryGetContext(out object context)
        {
            context = null;
            EnsureResolved();
            if (!IsSupported || s_CameraFlyModeContextField == null || s_WindowProperty == null)
            {
                return false;
            }

            try
            {
                context = s_CameraFlyModeContextField.GetValue(null);
                return context != null;
            }
            catch (Exception exception)
            {
                Disable(nameof(TryGetContext), exception);
                return false;
            }
        }

        private static bool TryGetTrigger(out object trigger)
        {
            trigger = null;
            if (s_ShortcutIntegrationInstanceProperty == null ||
                s_ControllerTriggerProperty == null)
            {
                return false;
            }

            try
            {
                object controller = s_ShortcutIntegrationInstanceProperty.GetValue(null);
                if (controller == null)
                {
                    return false;
                }

                trigger = s_ControllerTriggerProperty.GetValue(controller);
                return trigger != null;
            }
            catch (Exception exception)
            {
                Disable(nameof(TryGetTrigger), exception);
                return false;
            }
        }

        private static void EnsureResolved()
        {
            if (s_Resolved)
            {
                // domain reload直後はShortcutControllerが未生成の場合があります。
                // 型契約の解決済み状態を捨てず、後続のdelayCall／最初のScene GUIで購読だけ再試行します。
                if (!IsSupported && !s_UnsupportedWarningLogged)
                {
                    SubscribeShortcutObserver();
                }

                return;
            }

            s_Resolved = true;
            try
            {
                Assembly editorAssembly = typeof(SceneView).Assembly;
                Type motionType = editorAssembly.GetType("UnityEditor.SceneViewMotion", false);
                s_CompleteMotion = motionType?.GetMethod("CompleteSceneViewMotionTool", InstanceMembers);
                s_ResetMotion = motionType?.GetMethod("ResetMotion", InstanceMembers);
                s_CameraFlyModeContextField = motionType?.GetField(
                    "s_CameraFlyModeContext", StaticMembers);
                Type contextType = s_CameraFlyModeContextField?.FieldType;
                s_WindowProperty = contextType?.GetProperty("window", InstanceMembers);
                s_ContextActiveProperty = contextType?.GetProperty("active", InstanceMembers);

                Type shortcutIntegrationType = editorAssembly.GetType(
                    "UnityEditor.ShortcutManagement.ShortcutIntegration", false);
                s_ShortcutIntegrationInstanceProperty = shortcutIntegrationType?.GetProperty(
                    "instance", StaticMembers);
                Type controllerType = s_ShortcutIntegrationInstanceProperty?.PropertyType;
                s_ControllerTriggerProperty = controllerType?.GetProperty("trigger", InstanceMembers);
                Type triggerType = s_ControllerTriggerProperty?.PropertyType;
                s_DeactivateClutchContext = triggerType?.GetMethod("DeactivateClutchContext", InstanceMembers);
                s_ActiveClutchesField = triggerType?.GetField("m_ActiveClutches", InstanceMembers);
                Type activeClutchType = ResolveDictionaryValueType(s_ActiveClutchesField?.FieldType);
                s_ActiveClutchContextField = activeClutchType?.GetField("context", InstanceMembers);
                s_BeforeShortcutInvokedEvent = triggerType?.GetEvent(
                    "beforeShortcutInvoked", InstanceMembers);
                Type shortcutArgumentsType = ResolveShortcutArgumentsType(s_BeforeShortcutInvokedEvent);
                s_ShortcutArgumentsContextField = shortcutArgumentsType?.GetField(
                    "context", InstanceMembers);
                s_ShortcutArgumentsStageField = shortcutArgumentsType?.GetField(
                    "stage", InstanceMembers);

                if (s_CameraFlyModeContextField == null ||
                    s_DeactivateClutchContext == null || s_CompleteMotion == null || s_ResetMotion == null ||
                    s_WindowProperty == null ||
                    s_ContextActiveProperty == null ||
                    s_ShortcutIntegrationInstanceProperty == null ||
                    s_ControllerTriggerProperty == null ||
                    s_ActiveClutchesField == null ||
                    s_ActiveClutchContextField == null ||
                    s_BeforeShortcutInvokedEvent == null ||
                    s_ShortcutArgumentsContextField == null ||
                    s_ShortcutArgumentsStageField == null ||
                    !typeof(EditorWindow).IsAssignableFrom(s_WindowProperty.PropertyType) ||
                    !s_WindowProperty.CanRead ||
                    !s_WindowProperty.CanWrite)
                {
                    Disable(nameof(EnsureResolved), null);
                    return;
                }

                SubscribeShortcutObserver();
            }
            catch (Exception exception)
            {
                Disable(nameof(EnsureResolved), exception);
            }
        }

        /// <summary>
        /// UnityのShortcutController生成後に、飛行キーEndの直前フックを接続します。
        /// </summary>
        private static void ResolveShortcutObserverAfterEditorInitialization()
        {
            EditorApplication.delayCall -= ResolveShortcutObserverAfterEditorInitialization;
            EnsureResolved();
        }

        private static Type ResolveDictionaryValueType(Type dictionaryType)
        {
            Type[] arguments = dictionaryType?.GetGenericArguments();
            return arguments != null && arguments.Length == 2 ? arguments[1] : null;
        }

        private static Type ResolveShortcutArgumentsType(EventInfo shortcutEvent)
        {
            MethodInfo invoke = shortcutEvent?.EventHandlerType?.GetMethod("Invoke", InstanceMembers);
            ParameterInfo[] parameters = invoke?.GetParameters();
            return parameters != null && parameters.Length == 2 ? parameters[1].ParameterType : null;
        }

        private static void SubscribeShortcutObserver()
        {
            if (!TryGetTrigger(out object trigger))
            {
                return;
            }

            if (ReferenceEquals(s_SubscribedTrigger, trigger) &&
                s_BeforeShortcutInvokedHandler != null)
            {
                return;
            }

            UnsubscribeShortcutObserver();
            try
            {
                s_BeforeShortcutInvokedHandler = CreateShortcutInvocationHandler(
                    s_BeforeShortcutInvokedEvent.EventHandlerType);
                s_BeforeShortcutInvokedEvent.AddEventHandler(trigger, s_BeforeShortcutInvokedHandler);
                s_SubscribedTrigger = trigger;
            }
            catch (Exception exception)
            {
                Disable(nameof(SubscribeShortcutObserver), exception);
            }
        }

        private static Delegate CreateShortcutInvocationHandler(Type handlerType)
        {
            MethodInfo invoke = handlerType?.GetMethod("Invoke", InstanceMembers);
            ParameterInfo[] parameters = invoke?.GetParameters();
            if (invoke == null || parameters == null || parameters.Length != 2)
            {
                throw new InvalidOperationException(nameof(CreateShortcutInvocationHandler));
            }

            MethodInfo target = typeof(OmniCameraFlyModeContextGuard).GetMethod(
                nameof(OnBeforeUnityShortcutInvoked), StaticMembers);
            DynamicMethod bridge = new DynamicMethod(
                nameof(OnBeforeUnityShortcutInvoked),
                typeof(void),
                new[] { parameters[0].ParameterType, parameters[1].ParameterType },
                typeof(OmniCameraFlyModeContextGuard),
                true);
            ILGenerator il = bridge.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            if (parameters[0].ParameterType.IsValueType)
            {
                il.Emit(OpCodes.Box, parameters[0].ParameterType);
            }

            il.Emit(OpCodes.Ldarg_1);
            if (parameters[1].ParameterType.IsValueType)
            {
                il.Emit(OpCodes.Box, parameters[1].ParameterType);
            }

            il.Emit(OpCodes.Call, target);
            il.Emit(OpCodes.Ret);
            return bridge.CreateDelegate(handlerType);
        }

        private static void UnsubscribeShortcutObserver()
        {
            if (s_SubscribedTrigger == null ||
                s_BeforeShortcutInvokedEvent == null ||
                s_BeforeShortcutInvokedHandler == null)
            {
                return;
            }

            try
            {
                s_BeforeShortcutInvokedEvent.RemoveEventHandler(
                    s_SubscribedTrigger, s_BeforeShortcutInvokedHandler);
            }
            catch (Exception)
            {
                // Unity終了・Assembly Reload中は既にTriggerが破棄されている場合がある。
            }
            finally
            {
                s_SubscribedTrigger = null;
                s_BeforeShortcutInvokedHandler = null;
            }
        }

        private static bool IsSupported =>
            s_CameraFlyModeContextField != null &&
            s_WindowProperty != null &&
            s_ContextActiveProperty != null &&
            s_ShortcutIntegrationInstanceProperty != null &&
            s_ControllerTriggerProperty != null &&
            s_ActiveClutchesField != null &&
            s_ActiveClutchContextField != null &&
            s_BeforeShortcutInvokedEvent != null &&
            s_ShortcutArgumentsContextField != null &&
            s_ShortcutArgumentsStageField != null &&
            s_SubscribedTrigger != null &&
            s_BeforeShortcutInvokedHandler != null;

        private static void Disable(string reason, Exception exception)
        {
            UnsubscribeShortcutObserver();
            InvalidateDeferredActions();
            s_CameraFlyModeContextField = null;
            s_WindowProperty = null;
            s_ContextActiveProperty = null;
            s_ShortcutIntegrationInstanceProperty = null;
            s_ControllerTriggerProperty = null;
            s_ActiveClutchesField = null;
            s_ActiveClutchContextField = null;
            s_BeforeShortcutInvokedEvent = null;
            s_ShortcutArgumentsContextField = null;
            s_ShortcutArgumentsStageField = null;
            s_ActiveSceneView = null;
            s_GuardedSceneView = null;
            s_HeldFlyKeys = HeldFlyKeyMask.None;
            s_ShortcutEndNeedsReconciliation = false;
            s_LeaseReason = LeaseReason.None;
            s_Phase = GuardPhase.Idle;
            if (!s_UnsupportedWarningLogged)
            {
                s_UnsupportedWarningLogged = true;
                Debug.LogWarning(
                    $"Omni Scene View飛行Shortcut互換層を無効化しました。{reason} {exception?.GetType().Name}");
            }
        }

        /// <summary>テストとOverlay診断に渡す、現在の飛行コンテキスト補償状態です。</summary>
        internal readonly struct CameraFlyModeContextGuardSnapshot
        {
            internal CameraFlyModeContextGuardSnapshot(
                bool isSupported,
                string phase,
                ulong guardedSceneViewEntityId,
                bool hasLatchedFlyKey,
                bool hasPendingUnityFlyClutch,
                bool isCameraFlyContextActive,
                string leaseReason)
            {
                IsSupported = isSupported;
                Phase = phase;
                GuardedSceneViewEntityId = guardedSceneViewEntityId;
                HasLatchedFlyKey = hasLatchedFlyKey;
                HasPendingUnityFlyClutch = hasPendingUnityFlyClutch;
                IsCameraFlyContextActive = isCameraFlyContextActive;
                LeaseReason = leaseReason;
            }

            internal bool IsSupported { get; }
            internal string Phase { get; }
            internal ulong GuardedSceneViewEntityId { get; }
            internal bool HasLatchedFlyKey { get; }
            internal bool HasPendingUnityFlyClutch { get; }
            internal bool IsCameraFlyContextActive { get; }
            internal string LeaseReason { get; }
        }

        private enum LeaseReason
        {
            None,
            LocalInput,
            UnityFlyClutch,
            UnityFlyContext,
            DeferredNativeInput,
        }

        private enum GuardPhase
        {
            Idle,
            Flying,
            AwaitingFinalKeyUp,
        }

        [Flags]
        private enum HeldFlyKeyMask
        {
            None = 0,
            Forward = 1 << 0,
            Left = 1 << 1,
            Backward = 1 << 2,
            Right = 1 << 3,
            Down = 1 << 4,
            Up = 1 << 5,
        }
    }
}
