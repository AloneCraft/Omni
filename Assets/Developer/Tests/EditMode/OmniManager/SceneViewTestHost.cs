using UnityEditor;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// EditMode のバッチ実行では、Scene View が自動では開かれないため
    /// SceneView.lastActiveSceneView が null になります。Scene View を必要とするテストは、
    /// この入口で取得します。既に開いている Scene View があればそれを使い、無ければ開きます。
    /// </summary>
    internal static class SceneViewTestHost
    {
        public static SceneView AcquireLastActive()
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null)
            {
                view = EditorWindow.GetWindow<SceneView>();
            }

            return view;
        }

        /// <summary>
        /// バッチ実行には主画面が無いので最大化が効かず、既定の小さな窓では Omni の設定パネルが入力点を覆います。
        /// 覆われない大きさへ広げ、元の位置を返します。画面のある Editor では何もしません。
        /// </summary>
        public static UnityEngine.Rect EnsureOperableSize(SceneView view)
        {
            UnityEngine.Rect previous = view.position;
            if (UnityEngine.Application.isBatchMode)
                view.position = new UnityEngine.Rect(0f, 0f, 1800f, 1100f);
            return previous;
        }

        public static void RestoreSize(SceneView view, UnityEngine.Rect previous)
        {
            if (view != null && UnityEngine.Application.isBatchMode) view.position = previous;
        }
    }
}
