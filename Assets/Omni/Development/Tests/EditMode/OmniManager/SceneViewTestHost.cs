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
    }
}
