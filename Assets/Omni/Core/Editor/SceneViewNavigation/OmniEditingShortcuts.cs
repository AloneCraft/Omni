using Omni.Editor.State;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>Unity標準の割当を優先するScene View補助操作。初期キーは未割当です。</summary>
    internal static class OmniEditingShortcuts
    {
        internal const string Prefix = "Omni/Editing/";

        // 編集中の文字列やマウスジェスチャーへ割り込まない共通ガードです。
        internal static bool CanNavigate(SceneView view, bool allowRotationLocked = false) => view != null &&
            ReferenceEquals(EditorWindow.focusedWindow, view) && !EditorGUIUtility.editingTextField &&
            GUIUtility.hotControl == 0 && !Omni.Logical.SceneViewViewportController.IsNativeFlying(view) &&
            (allowRotationLocked || (!view.in2DMode && !view.isRotationLocked)) &&
            !IsTextInputFocused(view) &&
            OmniViewStateRegistry.GetOrCreate(view).IsSelfCenteredRadialSceneViewActive;

        internal static bool IsTextInputFocused(SceneView view)
        {
            var focused = view?.rootVisualElement?.focusController?.focusedElement as VisualElement;
            for (var element = focused; element != null; element = element.parent)
                if (element is TextElement || element.ClassListContains("unity-base-text-field")) return true;
            return false;
        }

        internal static bool Execute(SceneView view, string action)
        {
            if (view == null || !OmniViewStateRegistry.GetOrCreate(view).IsSelfCenteredRadialSceneViewActive)
                return false;
            // 設定元カメラへ絶対同期している間は視点が固定されるため、補助キー・ボタンも受け付けません。
            if (OmniViewStateRegistry.GetOrCreate(view).IsSourceSyncLocked)
                return false;
            switch (action)
            {
                case "Focus": return Omni.Logical.SceneViewViewportController.FocusSelection(view);
                case "Projection": return Omni.Logical.SceneViewViewportController.ToggleEditingProjection(view);
                case "Closer": return Omni.Logical.SceneViewViewportController.StepEditingDistance(view, true);
                case "Further": return Omni.Logical.SceneViewViewportController.StepEditingDistance(view, false);
                case "Restore": return Omni.Logical.SceneViewViewportController.RestoreEditingView(view);
            }
            if (view.in2DMode || view.isRotationLocked) return false;
            Quaternion rotation = action switch
            {
                "Front" => Quaternion.identity,
                "Back" => Quaternion.Euler(0, 180, 0),
                "Right" => Quaternion.Euler(0, -90, 0),
                "Left" => Quaternion.Euler(0, 90, 0),
                "Top" => Quaternion.Euler(90, 0, 0),
                "Bottom" => Quaternion.Euler(-90, 0, 0),
                "OrbitLeft" => Quaternion.AngleAxis(-15, Vector3.up) * view.rotation,
                "OrbitRight" => Quaternion.AngleAxis(15, Vector3.up) * view.rotation,
                "OrbitUp" => view.rotation * Quaternion.AngleAxis(-15, Vector3.right),
                "OrbitDown" => view.rotation * Quaternion.AngleAxis(15, Vector3.right),
                _ => default,
            };
            if (rotation.Equals(default(Quaternion))) return false;
            return Omni.Logical.SceneViewViewportController.RotateEditingView(view, rotation);
        }

        private static void Invoke(ShortcutArguments args, string action)
        {
            var view = args.context as SceneView;
            if (CanNavigate(view, action == "Closer" || action == "Further")) Execute(view, action);
        }

        // 軸方向切替や投影切替のキーはUnityに任せます。
        // 補助操作だけを公開し、既存プロファイルの複製・切替・書換えは行いません。
        [Shortcut(Prefix + "OrbitLeft", typeof(SceneView))]
        private static void OrbitLeft(ShortcutArguments args) => Invoke(args, "OrbitLeft");
        [Shortcut(Prefix + "OrbitRight", typeof(SceneView))]
        private static void OrbitRight(ShortcutArguments args) => Invoke(args, "OrbitRight");
        [Shortcut(Prefix + "OrbitUp", typeof(SceneView))]
        private static void OrbitUp(ShortcutArguments args) => Invoke(args, "OrbitUp");
        [Shortcut(Prefix + "OrbitDown", typeof(SceneView))]
        private static void OrbitDown(ShortcutArguments args) => Invoke(args, "OrbitDown");
        [Shortcut(Prefix + "Closer", typeof(SceneView))]
        private static void Closer(ShortcutArguments args) => Invoke(args, "Closer");
        [Shortcut(Prefix + "Further", typeof(SceneView))]
        private static void Further(ShortcutArguments args) => Invoke(args, "Further");
        [Shortcut(Prefix + "Restore", typeof(SceneView))]
        private static void Restore(ShortcutArguments args) => Invoke(args, "Restore");
    }
}
