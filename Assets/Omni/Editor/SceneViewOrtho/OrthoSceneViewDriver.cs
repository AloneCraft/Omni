using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Orthographic Scene View専用描画（対数ワープ後シーンプレビュー、対数グリッド）の
    /// <see cref="SceneView.duringSceneGui"/>購読を一本化する窓口です。
    /// <para>
    /// <see cref="OrthoScenePreviewRenderer"/>（オブジェクトのワープ後コピー）と
    /// <see cref="OrthoLogGridRenderer"/>（グリッド線・中央矩形）がそれぞれ独自に
    /// <c>duringSceneGui</c>を購読すると、呼び出し順が静的コンストラクタの初期化順に依存して
    /// 不定になります。順序が逆だとグリッド（ZWrite Off）が先に描かれてしまい、後から描く
    /// オブジェクト（ZWrite On）に上書きされ、「隠れたグリッドを半透明表示する」設計
    /// （<see cref="OrthoLogGridRenderer"/>側の2パス深度テスト）が機能しなくなります。
    /// ここで①オブジェクト→②グリッドの順を明示的に固定します（ScaleView_Plan E-1b節）。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class OrthoSceneViewDriver
    {
        static OrthoSceneViewDriver()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            if (sceneView == null || sceneView.camera == null || !sceneView.camera.orthographic)
            {
                return;
            }

            // ①オブジェクトのワープ後コピーを先に描く（ZWrite On、深度を残す）。
            OrthoScenePreviewRenderer.Draw(sceneView);

            // ②グリッド・中央矩形を後に描く（ZWrite Off、2パスで深度テストしながら重ねる）。
            OrthoLogGridRenderer.Draw(sceneView);
        }
    }
}
