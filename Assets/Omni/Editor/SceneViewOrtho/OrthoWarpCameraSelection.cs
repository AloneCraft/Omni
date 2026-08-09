using Omni.Editor.State;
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
    /// 恒等領域（Hw/Hh）は既定でカメラの<see cref="Camera.orthographicSize"/>と
    /// <see cref="Camera.aspect"/>から自動導出しますが、<see cref="OmniViewState"/>に保持された
    /// 比率（四隅ドラッグ、ScaleView_Plan K節）で上書きできます。Dzは常に
    /// <see cref="Camera.orthographicSize"/>から自動導出します（K節の対象は画面上の2D矩形＝
    /// X/Yのみのため）。
    /// </para>
    /// </summary>
    internal static class OrthoWarpCameraSelection
    {
        /// <summary>
        /// 指定したScene Viewカメラの、現在有効なOrthographic対数投影パラメータを解決します。
        /// 恒等領域は既定で画面中央50%です。<see cref="Camera.orthographicSize"/>は既に
        /// 「画面の半分の高さ」（ワールド単位）を表すAPIのため、画面高さ全体の50%の
        /// 半分（中心から境界までの距離）は<c>orthographicSize * 0.5</c>になります。
        /// </summary>
        /// <param name="sceneViewCamera">対象Scene Viewのカメラ。</param>
        /// <param name="state">
        /// 恒等領域の半幅・半高の比率（<see cref="OmniViewState.OrthoIdentityHalfWidthFraction"/>・
        /// <see cref="OmniViewState.OrthoIdentityHalfHeightFraction"/>）を持つView状態。
        /// </param>
        /// <returns>解決済みの設定。<paramref name="sceneViewCamera"/>がnullなら既定値。</returns>
        public static OrthographicViewSettings ResolveSceneViewSettings(Camera sceneViewCamera, OmniViewState state)
        {
            if (sceneViewCamera == null)
            {
                return OrthographicViewSettings.Default;
            }

            double widthFraction = state?.OrthoIdentityHalfWidthFraction ?? OrthographicViewSettings.DefaultHalfExtentFraction;
            double heightFraction = state?.OrthoIdentityHalfHeightFraction ?? OrthographicViewSettings.DefaultHalfExtentFraction;

            double halfHeight = sceneViewCamera.orthographicSize * heightFraction;
            double halfWidth = sceneViewCamera.orthographicSize * sceneViewCamera.aspect * widthFraction;
            double halfDepth = sceneViewCamera.orthographicSize * 0.5;

            return new OrthographicViewSettings(halfWidth, halfHeight, halfDepth);
        }
    }
}
