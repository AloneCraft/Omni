using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// 恒等領域の4隅をドラッグして、<see cref="OmniViewState.OrthoIdentityHalfWidthFraction"/>・
    /// <see cref="OmniViewState.OrthoIdentityHalfHeightFraction"/>（ScaleView_Plan K節）を
    /// 対話的に調整するハンドルです。既存の矩形描画（<see cref="OrthoLogGridRenderer"/>）は
    /// <c>Handles</c> APIを使わないGLベースの設計（D-4節）のため、当たり判定・ドラッグも
    /// 自前で実装します。<c>HandleUtility.WorldToGUIPoint</c> / <c>GUIPointToWorldRay</c>と
    /// <c>GUIUtility.hotControl</c>という、Unity Editor拡張における標準的なドラッグハンドルの
    /// 実装パターンを使います。
    /// </summary>
    internal static class OrthoIdentityRegionHandle
    {
        private const float HitTestRadiusPixels = 8.0f;
        private const float MinHalfExtentFraction = 0.02f;
        private const float MaxHalfExtentFraction = 0.95f;

        private static int s_ControlId = -1;

        /// <summary>
        /// このイベントを処理し、消費した（呼び出し側がこれ以上処理すべきでない）ならtrueを返します。
        /// </summary>
        internal static bool HandleEvent(SceneView sceneView, OmniViewState state, Event evt)
        {
            switch (evt.type)
            {
                case EventType.MouseDown:
                    // ドラッグ開始のみ、対数グリッドが有効なときに限る。ドラッグの継続・終了
                    // （MouseDrag/MouseUp）は、途中でチェックボックスがOFFになっても
                    // 確実にドラッグ状態を終了できるよう、有効フラグを見ない。
                    return state.OrthoLogGridEnabled && HandleMouseDown(sceneView, state, evt);
                case EventType.MouseDrag:
                    return HandleMouseDrag(sceneView, state, evt);
                case EventType.MouseUp:
                    return HandleMouseUp(state, evt);
                default:
                    return false;
            }
        }

        private static bool HandleMouseDown(SceneView sceneView, OmniViewState state, Event evt)
        {
            // 左クリックのみ。AltはUnity標準のOrbit/Zoom/Pan修飾キーなので譲る。
            if (evt.button != 0 || evt.alt)
            {
                return false;
            }

            int cornerIndex = HitTestCorner(sceneView, state, evt.mousePosition);
            if (cornerIndex < 0)
            {
                return false;
            }

            if (s_ControlId < 0)
            {
                s_ControlId = GUIUtility.GetControlID(FocusType.Passive);
            }

            GUIUtility.hotControl = s_ControlId;
            state.OrthoDraggingCornerIndex = cornerIndex;
            evt.Use();
            return true;
        }

        private static bool HandleMouseDrag(SceneView sceneView, OmniViewState state, Event evt)
        {
            if (state.OrthoDraggingCornerIndex < 0 || GUIUtility.hotControl != s_ControlId)
            {
                return false;
            }

            Camera camera = sceneView.camera;
            if (camera == null)
            {
                return false;
            }

            Transform camT = camera.transform;
            Vector3 right = camT.right;
            Vector3 up = camT.up;
            Vector3 warpOrigin = OrthoWarpCameraSelection.ResolveWarpOrigin(camera, state);

            // Orthographicカメラのレイは常にカメラのForward方向で一定なので、originの
            // Right/Up成分をワープ原点（ScaleView_Plan P節）からの相対で取るだけで、
            // 平面交差計算なしに恒等領域と同じローカルXY（ワールド単位）が得られる（K-3節）。
            Vector3 rayOrigin = HandleUtility.GUIPointToWorldRay(evt.mousePosition).origin;
            float localX = Vector3.Dot(rayOrigin - warpOrigin, right);
            float localY = Vector3.Dot(rayOrigin - warpOrigin, up);

            float maxHw = camera.orthographicSize * camera.aspect * MaxHalfExtentFraction;
            float maxHh = camera.orthographicSize * MaxHalfExtentFraction;
            float minHalfExtent = camera.orthographicSize * MinHalfExtentFraction;

            float newHw = Mathf.Clamp(Mathf.Abs(localX), minHalfExtent, maxHw);
            float newHh = Mathf.Clamp(Mathf.Abs(localY), minHalfExtent, maxHh);

            state.OrthoIdentityHalfWidthFraction = newHw / (camera.orthographicSize * camera.aspect);
            state.OrthoIdentityHalfHeightFraction = newHh / camera.orthographicSize;

            sceneView.Repaint();
            evt.Use();
            return true;
        }

        private static bool HandleMouseUp(OmniViewState state, Event evt)
        {
            if (state.OrthoDraggingCornerIndex < 0)
            {
                return false;
            }

            state.OrthoDraggingCornerIndex = -1;
            if (GUIUtility.hotControl == s_ControlId)
            {
                GUIUtility.hotControl = 0;
            }

            evt.Use();
            return true;
        }

        /// <summary>
        /// Navigator Overlayが非表示になったとき、保持中の4隅ドラッグを確実に解放します。
        /// </summary>
        internal static void Cancel(OmniViewState state)
        {
            if (state != null)
            {
                state.OrthoDraggingCornerIndex = -1;
            }

            if (s_ControlId > 0 && GUIUtility.hotControl == s_ControlId)
            {
                GUIUtility.hotControl = 0;
            }
        }

        private static int HitTestCorner(SceneView sceneView, OmniViewState state, Vector2 mousePosition)
        {
            Camera camera = sceneView.camera;
            if (camera == null)
            {
                return -1;
            }

            Transform camT = camera.transform;
            OrthographicViewSettings settings = OrthoWarpCameraSelection.ResolveSceneViewSettings(camera, state);
            Vector3 warpOrigin = OrthoWarpCameraSelection.ResolveWarpOrigin(camera, state);

            OrthoLogGridRenderer.GetIdentityCorners(
                warpOrigin, camT.right, camT.up, settings,
                out Vector3 topLeft, out Vector3 topRight, out Vector3 bottomRight, out Vector3 bottomLeft);

            Vector3[] corners = { topLeft, topRight, bottomRight, bottomLeft };
            for (int i = 0; i < corners.Length; i++)
            {
                Vector2 guiPoint = HandleUtility.WorldToGUIPoint(corners[i]);
                if (Vector2.Distance(guiPoint, mousePosition) <= HitTestRadiusPixels)
                {
                    return i;
                }
            }

            return -1;
        }

    }
}
