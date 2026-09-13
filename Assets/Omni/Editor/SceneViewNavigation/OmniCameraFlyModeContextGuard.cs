using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity 6000.5のScene View飛行で、RMBより後にW/A/S/D/Q/Eを離したときの
    /// <c>SceneViewMotion.SetInputVector</c>例外を防ぎます。
    /// </summary>
    /// <remarks>
    /// UnityはRMBのクラッチ終了時に<c>CameraFlyModeContext.window</c>をnullへ戻しますが、
    /// その後に届く移動キーの<c>ShortcutStage.End</c>ではnull確認なしに
    /// <c>window.Repaint()</c>を呼びます。RMB MouseUp時点で移動入力が残っている場合だけ
    /// Scene View参照を一時的に維持し、最後の移動キーKeyUp後に自分が維持した参照だけを
    /// 解放します。Unity標準のShortcut割当や入力ベクトル自体は変更しません。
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
        private static SceneView s_GuardedSceneView;

        static OmniCameraFlyModeContextGuard()
        {
            SceneView.beforeSceneGui -= OnBeforeSceneGui;
            SceneView.beforeSceneGui += OnBeforeSceneGui;
            AssemblyReloadEvents.beforeAssemblyReload -= ReleaseGuardedWindow;
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseGuardedWindow;
            EditorApplication.quitting -= ReleaseGuardedWindow;
            EditorApplication.quitting += ReleaseGuardedWindow;
        }

        /// <summary>
        /// Scene Viewへ届いた実入力を、Unity標準Shortcut処理後の状態で監視します。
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
                // 新しいRMBクラッチはUnity自身が所有します。前回の補償所有権だけを破棄します。
                s_GuardedSceneView = null;
                return;
            }

            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState =
                OmniSceneNavigationInputBridge.GetInputState(out _);
            if (ShouldKeepWindowAliveForTesting(
                    eventType,
                    current.button,
                    inputState))
            {
                TryKeepWindowAlive(sceneView);
                return;
            }

            if (ShouldReleaseWindowForTesting(eventType, current.keyCode, inputState))
            {
                ReleaseGuardedWindow();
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
            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState)
        {
            return eventType == EventType.MouseUp &&
                mouseButton == 1 &&
                inputState == OmniSceneNavigationInputBridge.SceneNavigationInputState.Active;
        }

        /// <summary>最後のScene View移動キー解放後に補償参照を破棄すべきかを返します。</summary>
        internal static bool ShouldReleaseWindowForTesting(
            EventType eventType,
            KeyCode keyCode,
            OmniSceneNavigationInputBridge.SceneNavigationInputState inputState)
        {
            return eventType == EventType.KeyUp &&
                IsFlyKey(keyCode) &&
                inputState != OmniSceneNavigationInputBridge.SceneNavigationInputState.Active;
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
            SceneView guardedSceneView = s_GuardedSceneView;
            s_GuardedSceneView = null;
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
            s_CameraFlyModeContextField = null;
            s_WindowProperty = null;
            s_GuardedSceneView = null;
        }
    }
}
