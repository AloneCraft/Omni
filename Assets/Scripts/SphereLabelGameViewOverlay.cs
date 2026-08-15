using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Play中のGame Viewへ、<see cref="CreateSphereRegistry"/>に登録された全球のラベルを描画します。
/// シーンに1個だけ配置すれば、分割画面の全カメラ分を一括で処理します。
/// </summary>
public sealed class SphereLabelGameViewOverlay : MonoBehaviour
{
    private static Camera[] s_CameraBuffer = new Camera[8];
    private readonly List<Camera> m_GameCameras = new();
    private GUIStyle m_Style;

    private void OnGUI()
    {
        // OnGUIはLayout/MouseMove等でも呼ばれますが、投影計算とGUI.Labelの発行は
        // Repaint時だけで十分です(明示的なRect指定のためLayoutパスに依存しません)。
        if (Event.current == null || Event.current.type != EventType.Repaint)
        {
            return;
        }

        CollectGameCameras();
        if (m_GameCameras.Count == 0)
        {
            return;
        }

        m_Style ??= CreateStyle();
        SphereLabelOverlayRenderer.DrawAll(m_GameCameras, ResolveDestinationRect, m_Style);
    }

    private void CollectGameCameras()
    {
        m_GameCameras.Clear();

        int count = Camera.allCamerasCount;
        if (s_CameraBuffer.Length < count)
        {
            s_CameraBuffer = new Camera[count];
        }

        count = Camera.GetAllCameras(s_CameraBuffer);
        for (int index = 0; index < count; index++)
        {
            Camera camera = s_CameraBuffer[index];
            if (camera != null && camera.isActiveAndEnabled && camera.cameraType == CameraType.Game)
            {
                m_GameCameras.Add(camera);
            }
        }
    }

    /// <summary>分割画面の各カメラのビューポート矩形を、GUI座標系(左上原点)へ変換します。</summary>
    private static Rect ResolveDestinationRect(Camera camera)
    {
        Rect pixelRect = camera.pixelRect;
        return new Rect(pixelRect.x, Screen.height - pixelRect.yMax, pixelRect.width, pixelRect.height);
    }

    private static GUIStyle CreateStyle()
    {
        return new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 12,
        };
    }
}
