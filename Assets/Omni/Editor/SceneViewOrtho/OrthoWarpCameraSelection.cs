using UnityEngine;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// このScene ViewのOrthographic対数投影パラメータを解決する唯一の場所です。
    /// Orthographic対数投影はUnity Editor Scene View専用の編集支援機能でありゲーム実行時には
    /// 存在しないため、Perspective側の
    /// <c>Omni.Editor.SceneViewRadial.LogicalWarpCameraSelection</c>とは異なり
    /// 「ゲームカメラを基準にする」選択肢を持ちません。基準は常にScene Viewカメラ自身です
    /// （ScaleView_Plan B節・K節）。
    /// <para>
    /// パラメータ編集UIを持たない方針のため、恒等領域（Hw/Hh/Dz）はすべてカメラの
    /// <see cref="Camera.orthographicSize"/>と<see cref="Camera.aspect"/>から自動導出します
    /// （ScaleView_Plan C-2節）。
    /// </para>
    /// </summary>
    internal static class OrthoWarpCameraSelection
    {
        /// <summary>
        /// 指定したScene Viewカメラの、現在有効なOrthographic対数投影パラメータを解決します。
        /// 恒等領域は画面中央50%です。<see cref="Camera.orthographicSize"/>は既に
        /// 「画面の半分の高さ」（ワールド単位）を表すAPIのため、画面高さ全体の50%の
        /// 半分（中心から境界までの距離）は<c>orthographicSize * 0.5</c>になります。
        /// </summary>
        /// <param name="sceneViewCamera">対象Scene Viewのカメラ。</param>
        /// <returns>解決済みの設定。<paramref name="sceneViewCamera"/>がnullなら既定値。</returns>
        public static OrthographicViewSettings ResolveSceneViewSettings(Camera sceneViewCamera)
        {
            if (sceneViewCamera == null)
            {
                return OrthographicViewSettings.Default;
            }

            double halfHeight = sceneViewCamera.orthographicSize * 0.5;
            double halfWidth = halfHeight * sceneViewCamera.aspect;
            double halfDepth = halfHeight;

            return new OrthographicViewSettings(halfWidth, halfHeight, halfDepth);
        }
    }
}
