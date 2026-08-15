using System;
using System.Collections.Generic;
using Omni.Overlay;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// <see cref="CreateSphereRegistry"/>に登録された全ての球について、指定カメラ群への
/// ラベル描画を行う共有ループです。Game View(<see cref="MonoBehaviour.OnGUI"/>)と
/// SceneView(<c>SceneView.duringSceneGui</c>)の両方から同じロジックを呼びます。
/// </summary>
/// <remarks>
/// ループの外側を「カメラ」ではなく「球」にしているのは、分割画面で同じ球が複数の
/// ビューポートに同時に映る場合、映っている全てのカメラへ描画する必要があるためです。
/// </remarks>
public static class SphereLabelOverlayRenderer
{
    /// <summary>
    /// 登録済みの全球について、<paramref name="cameras"/>のうち実際に映っているカメラへラベルを描画します。
    /// </summary>
    /// <param name="cameras">投影を試みるカメラの一覧。</param>
    /// <param name="destinationRectResolver">カメラごとの描画先矩形(GUI座標系)を返す関数。</param>
    /// <param name="style">ラベルの描画スタイル。</param>
    public static void DrawAll(
        IReadOnlyList<Camera> cameras, Func<Camera, Rect> destinationRectResolver, GUIStyle style)
    {
        if (cameras == null || cameras.Count == 0 || destinationRectResolver == null || style == null)
        {
            return;
        }

        IReadOnlyList<CreateSphereBehaviour> roots = CreateSphereRegistry.Roots;
        for (int rootIndex = 0; rootIndex < roots.Count; rootIndex++)
        {
            CreateSphereBehaviour root = roots[rootIndex];
            if (root == null)
            {
                continue;
            }

            DrawRoot(root.Labels, cameras, destinationRectResolver, style);
        }
    }

    private static void DrawRoot(
        IReadOnlyList<SphereLabelEntry> labels,
        IReadOnlyList<Camera> cameras,
        Func<Camera, Rect> destinationRectResolver,
        GUIStyle style)
    {
        for (int labelIndex = 0; labelIndex < labels.Count; labelIndex++)
        {
            SphereLabelEntry entry = labels[labelIndex];
            if (entry.Sphere == null ||
                !SphereRenderPosition.TryGetRenderPosition(entry.Sphere, out double3 world))
            {
                continue;
            }

            for (int cameraIndex = 0; cameraIndex < cameras.Count; cameraIndex++)
            {
                DrawIfVisible(cameras[cameraIndex], world, entry.Text, destinationRectResolver, style);
            }
        }
    }

    private static void DrawIfVisible(
        Camera camera,
        double3 world,
        string text,
        Func<Camera, Rect> destinationRectResolver,
        GUIStyle style)
    {
        if (camera == null ||
            !ScreenLabelProjector.TryProject(camera, world, out ScreenProjection projection) ||
            !projection.Visible)
        {
            return;
        }

        Rect destination = destinationRectResolver(camera);
        Vector2 point = ScreenLabelProjector.ToGuiPoint(projection.Viewport01, destination);
        var content = new GUIContent(text);
        Vector2 size = style.CalcSize(content);
        var labelRect = new Rect(point.x - size.x * 0.5f, point.y - size.y * 0.5f, size.x, size.y);
        GUI.Label(labelRect, content, style);
    }
}
