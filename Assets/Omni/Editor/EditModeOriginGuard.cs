using Omni;
using UnityEditor;

namespace Omni.Editor
{
    /// <summary>
    /// Edit ModeではFloat Originリベースを行わないことをRuntime側へ通知します。
    /// Transformは通常Unity表示用の永続スナップショットであり、Scene View移動に応じて
    /// 書き換える対象ではありません。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>これは「未実装だから暫定的にOFF」ではなく、設計上の恒久的な決定です。</b>
    /// Edit Modeで遠方へ移動したときのfloat精度問題は、Scene Viewごとの固定小数点ピボット
    /// （<see cref="Omni.Editor.SceneViewLogical.SceneViewLogicalViewportController"/> の
    /// <c>ViewportState.LogicalPivot</c>）が既に解決しています。あちらは<b>シーンのオブジェクトを
    /// 一切動かさず</b>、ビュー単位で視点を固定小数点に保ち、<c>sceneView.pivot</c>だけを
    /// 安全域内へ引き戻す方式です。Originリベース（全ルートを物理的にシフトする）と目的が重複します。
    /// </para>
    /// <para>
    /// <b>仮に有効化する場合に必要なもの。</b><c>LogicalFloatOriginRebaseSystem</c> のクラス
    /// コメントにあるとおり、「保存直前・アセンブリリロード直前・Play Mode突入直前・Editor終了時の
    /// 4つの境界で<c>Origin</c>を0へ戻す」処理が前提になりますが、<b>その処理は未実装です</b>。
    /// これが無いまま<c>Origin != 0</c>で保存すると、ファイルには原点相対の座標が入る一方
    /// 次回起動時に<c>Origin</c>は0へ戻るため、素のTransformは正しい実座標を復元できなくなります。
    /// EditModeで安全領域ではTransformをそのまま使うため、Originリベースは不要です。
    /// EditModeで安全領域外に出るにはオブジェクトにLogicalTransformを付ける必要がある。
    /// PlayModeで安全領域外に出てTransformをそのまま使う場合、視点に
    ///     LogicalTransformを不使用
    ///         FloatOriginを使用
    ///             オブジェクト表示は崩れない。Transform座標精度は足りなくなる
    ///         FloatOriginを不使用
    ///             RadialCameraを使用
    ///                 Radialシェーダーマテリアルを使用
    ///                     オブジェクト表示は崩れない。
    ///                 Radialシェーダーマテリアルを不使用
    ///                     オブジェクト表示は正しく表示されない
    ///             RadialCameraを不使用
    ///                 Radialシェーダーマテリアルを使用
    ///                     オブジェクト表示は正しく表示されない
    ///                 Radialシェーダーマテリアルを不使用
    ///                     オブジェクト表示は崩れる
    ///     LogicalTransformを使用
    ///         RadialCameraを使用
    ///             Radialシェーダーマテリアルを使用
    ///                 オブジェクト表示は崩れない
    ///                 LogicalTransform座標精度は足りる
    ///             Radialシェーダーマテリアルを不使用
    ///                 オブジェクト表示は崩れる
    ///                 LogicalTransform座標精度は足りる
    ///         RadialCameraを不使用
    ///             オブジェクト表示は正しく表示されない
    ///                 LogicalTransform座標精度は足りる
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    internal static class EditModeOriginGuard
    {
        /// <summary>Editorの能動的なOriginリベースは常に無効です（理由はクラスのremarks参照）。</summary>
        internal static bool IsEnabled => false;

        static EditModeOriginGuard()
        {
            // RuntimeアセンブリはEditorアセンブリを参照できないため、フック越しに固定値を渡します。
            LogicalFloatOriginRebaseSystem.EditModeRebaseArmed = () => false;
        }
    }
}
