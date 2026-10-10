namespace Omni.Editor.State
{
    /// <summary>
    /// 「基準カメラ」がScene Viewカメラ自身のときに、対数ワープを掛けるかどうかです。
    /// </summary>
    public enum SceneViewWarpMode
    {
        /// <summary>Scene Viewカメラ自身を中心に対数ワープします（従来の既定動作）。</summary>
        Radial,

        /// <summary>ワープしません。標準のUnity描画です。</summary>
        Unity,
    }
}
