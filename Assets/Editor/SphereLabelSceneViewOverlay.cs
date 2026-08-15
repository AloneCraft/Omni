#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// EditorのSceneViewへ、<see cref="CreateSphereRegistry"/>に登録された全球のラベルを描画します。
/// </summary>
/// <remarks>
/// Game View側の<see cref="SphereLabelGameViewOverlay"/>と同じ<see cref="SphereLabelOverlayRenderer"/>
/// を呼ぶことで、投影ロジック(対数ワープ対応を含む)を共有します。SceneViewは分割画面の概念が
/// 無いため、描画先矩形は常にビュー全体になります。Play中もSceneViewの表示は止めません
/// (Game ViewとSceneViewを同時に開いていれば両方に出るのが自然なため)。
/// </remarks>
[InitializeOnLoad]
internal static class SphereLabelSceneViewOverlay
{
    private static readonly List<Camera> s_Cameras = new(1);
    private static GUIStyle s_Style;

    static SphereLabelSceneViewOverlay()
    {
        SceneView.duringSceneGui += OnSceneGui;
    }

    private static void OnSceneGui(SceneView sceneView)
    {
        // duringSceneGuiはLayout/MouseMove等でも発火します。ワープ元解決の副作用を避け、
        // かつ無駄な投影計算を避けるため、実描画が起きるRepaintイベントだけ処理します。
        Event current = Event.current;
        if (current == null || current.type != EventType.Repaint ||
            sceneView == null || sceneView.camera == null)
        {
            return;
        }

        s_Cameras.Clear();
        s_Cameras.Add(sceneView.camera);

        s_Style ??= CreateStyle();

        Handles.BeginGUI();
        SphereLabelOverlayRenderer.DrawAll(s_Cameras, ResolveDestinationRect, s_Style);
        Handles.EndGUI();
    }

    private static Rect ResolveDestinationRect(Camera camera)
    {
        return new Rect(0f, 0f, camera.pixelWidth, camera.pixelHeight);
    }

    private static GUIStyle CreateStyle()
    {
        return new GUIStyle(EditorStyles.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 12,
        };
    }
}
#endif
