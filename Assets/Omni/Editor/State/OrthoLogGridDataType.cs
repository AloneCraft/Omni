namespace Omni.Editor.State
{
    /// <summary>
    /// Orthographic対数グリッド（<see cref="OmniViewState.OrthoLogGridEnabled"/>）の画面端が
    /// どのデータ型の表現可能な最大値・最小値に対応するかを選びます（ScaleView_Plan Q節）。
    /// </summary>
    public enum OrthoLogGridDataType
    {
        /// <summary>画面端が<c>float.MaxValue</c>に対応します。</summary>
        Float,

        /// <summary>画面端が<c>Omni.Core.LogicalScalar.MaxValue</c>に対応します。</summary>
        Logic,
    }
}
