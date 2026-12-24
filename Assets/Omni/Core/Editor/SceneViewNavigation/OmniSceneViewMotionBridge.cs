using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// 視線と飛行をOmniが動かすとき、Unityの標準処理が行っていた後始末を、公開APIだけで行います。
    /// </summary>
    /// <remarks>
    /// Scene Viewが選択物を追いかける状態（Shift+F）は公開されていません。その状態を作るコマンドを見て覚え、
    /// 公開の<c>FrameSelected(lockView: false)</c>で解除します。この関数は視点も動かすので、すぐ元へ戻します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSceneViewMotionBridge
    {
        private const string FrameSelectedWithLockCommandName = "FrameSelectedWithLock";
        private static readonly HashSet<SceneView> s_LockedViews = new();

        static OmniSceneViewMotionBridge()
        {
            Selection.selectionChanged += () =>
            {
                // 別の物を選ぶと、Unityが自分で追従をやめる。
                if (Selection.activeObject != null) s_LockedViews.Clear();
            };
        }

        /// <summary>選択物を追いかける状態を作るコマンドを覚えます。</summary>
        internal static void Observe(SceneView sceneView, Event current)
        {
            if (current != null && current.type == EventType.ExecuteCommand &&
                current.commandName == FrameSelectedWithLockCommandName)
            {
                s_LockedViews.Add(sceneView);
            }
        }

        /// <summary>選択物を追いかける状態を解除します。視点は変えません。</summary>
        internal static void ReleaseLock(SceneView sceneView)
        {
            if (!s_LockedViews.Remove(sceneView)) return;
            Vector3 pivot = sceneView.pivot;
            Quaternion rotation = sceneView.rotation;
            float size = sceneView.size;
            bool orthographic = sceneView.orthographic;
            sceneView.FrameSelected(lockView: false, instant: true);
            sceneView.LookAt(pivot, rotation, size, orthographic, instant: true);
        }

        /// <summary>隅の方位の表示を、今の向きに合わせます。</summary>
        internal static void RefreshOrientationGizmo(SceneView sceneView)
        {
            // 今と同じ値を渡すので視点は動かない。この関数だけが、方位の表示も更新する。
            sceneView.LookAt(sceneView.pivot, sceneView.rotation);
        }
    }
}
