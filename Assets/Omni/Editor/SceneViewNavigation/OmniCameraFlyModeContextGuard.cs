using System;
using System.Reflection;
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
    /// 変更しません。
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
        private static SceneView s_ActiveSceneView;
        private static SceneView s_GuardedSceneView;
        private static GuardPhase s_Phase;
        private static HeldFlyKeyMask s_HeldFlyKeys;
        private static int s_DeferredGeneration;

        static OmniCameraFlyModeContextGuard()
        {
            SceneView.beforeSceneGui -= OnBeforeSceneGui;
            SceneView.beforeSceneGui += OnBeforeSceneGui;
            AssemblyReloadEvents.beforeAssemblyReload -= ReleaseGuardedWindow;
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseGuardedWindow;
            EditorApplication.quitting -= ReleaseGuardedWindow;
            EditorApplication.quitting += ReleaseGuardedWindow;
            EditorApplication.focusChanged -= OnEditorFocusChanged;
            EditorApplication.focusChanged += OnEditorFocusChanged;
            EditorApplication.update -= ReleaseDestroyedSceneView;
            EditorApplication.update += ReleaseDestroyedSceneView;
        }

        /// <summary>
        /// Scene Viewへ届いた実入力とUnity標準Shortcutの反射状態を監視します。
        /// </summary>
        /// <param name=\"sceneView\">現在OnGUIを処理しているScene View。nullなら何もしません。</param>
        private static void OnBeforeSceneGui(SceneView sceneView)
        {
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
                InvalidateDeferredActions();
                s_ActiveSceneView = sceneView;
                s_GuardedSceneView = null;
                s_HeldFlyKeys = HeldFlyKeyMask.None;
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
                return s_CameraFlyModeContextField != null && s_WindowProperty != null;
            }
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

                OmniSceneNavigationInputBridge.SceneNavigationInputState inputState =
                    OmniSceneNavigationInputBridge.GetInputState(out _);
                if (s_HeldFlyKeys != HeldFlyKeyMask.None ||
                    inputState == OmniSceneNavigationInputBridge.SceneNavigationInputState.Active)
                {
                    TryKeepWindowAlive(sceneView);
                    return;
                }

                ReleaseGuardedWindow();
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

            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState =
                OmniSceneNavigationInputBridge.GetInputState(out _);
            if (s_HeldFlyKeys != HeldFlyKeyMask.None ||
                inputState == OmniSceneNavigationInputBridge.SceneNavigationInputState.Active)
            {
                s_Phase = GuardPhase.AwaitingFinalKeyUp;
                TryKeepWindowAlive(sceneView);
                ScheduleRestoreAfterNativeMouseUp(sceneView);
                return;
            }

            ReleaseGuardedWindow();
        }

        /// <summary>フォーカス喪失やScene状態破棄で、補償参照と保留処理をすべて解除します。</summary>
        internal static void ReleaseForStateChange()
        {
            ReleaseGuardedWindow();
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
            catch (Exception)
            {
                Disable();
            }
        }

        private static void ReleaseGuardedWindow()
        {
            InvalidateDeferredActions();
            SceneView guardedSceneView = s_GuardedSceneView;
            s_ActiveSceneView = null;
            s_GuardedSceneView = null;
            s_HeldFlyKeys = HeldFlyKeyMask.None;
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
            catch (Exception)
            {
                Disable();
            }
        }

        private static void ResetTrackingWithoutChangingUnityContext()
        {
            InvalidateDeferredActions();
            s_ActiveSceneView = null;
            s_GuardedSceneView = null;
            s_HeldFlyKeys = HeldFlyKeyMask.None;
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
                ReleaseGuardedWindow();
            }
        }

        private static void ReleaseDestroyedSceneView()
        {
            // UnityEngine.Objectのnull判定により、閉じられたScene Viewもここで検出できます。
            // Overlayの再生成だけでは生存中のScene Viewなので、表示設定や状態は変更しません。
            if (s_Phase != GuardPhase.Idle && s_ActiveSceneView == null)
            {
                ReleaseGuardedWindow();
            }
        }

        private static bool TryGetContext(out object context)
        {
            context = null;
            EnsureResolved();
            if (s_CameraFlyModeContextField == null || s_WindowProperty == null)
            {
                return false;
            }

            try
            {
                context = s_CameraFlyModeContextField.GetValue(null);
                return context != null;
            }
            catch (Exception)
            {
                Disable();
                return false;
            }
        }

        private static void EnsureResolved()
        {
            if (s_Resolved)
            {
                return;
            }

            s_Resolved = true;
            Type motionType = typeof(SceneView).Assembly.GetType("UnityEditor.SceneViewMotion", false);
            s_CameraFlyModeContextField = motionType?.GetField(
                "s_CameraFlyModeContext", StaticMembers);
            Type contextType = s_CameraFlyModeContextField?.FieldType;
            s_WindowProperty = contextType?.GetProperty("window", InstanceMembers);
            if (s_CameraFlyModeContextField == null ||
                s_WindowProperty == null ||
                !typeof(EditorWindow).IsAssignableFrom(s_WindowProperty.PropertyType) ||
                !s_WindowProperty.CanRead ||
                !s_WindowProperty.CanWrite)
            {
                Disable();
            }
        }

        private static void Disable()
        {
            InvalidateDeferredActions();
            s_CameraFlyModeContextField = null;
            s_WindowProperty = null;
            s_ActiveSceneView = null;
            s_GuardedSceneView = null;
            s_HeldFlyKeys = HeldFlyKeyMask.None;
            s_Phase = GuardPhase.Idle;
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
