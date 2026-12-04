namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// シェーダーソースの取得口です。
    /// <para>
    /// これを挟んでいる理由はテスト容易性です。この抽象より内側（レキサ・パーサ・
    /// include グラフ・パッチャ）は <c>UnityEditor</c> にも <c>UnityEngine</c> にも一切
    /// 依存しないため、Unity を起動せずに全件検証できます。実装は 2 つあり、
    /// Editor 用（AssetDatabase / PackageManager 経由）とヘッドレステスト用
    /// （素のファイルシステム）です。
    /// </para>
    /// </summary>
    internal interface IShaderFileSystem
    {
        /// <summary>論理パス（<c>Assets/...</c> / <c>Packages/&lt;name&gt;/...</c>）の実在を返します。</summary>
        bool Exists(string logicalPath);

        /// <summary>論理パスの内容を返します。読めなければ null。</summary>
        string ReadAllText(string logicalPath);

        /// <summary>
        /// Unity 組み込みの include（<c>UnityCG.cginc</c>・<c>HLSLSupport.cginc</c> 等）かどうか。
        /// <para>
        /// これらはエンジンの include パスで解決され、内容を読む必要がありません。
        /// 真を返すと閉包の探索がそこで打ち切られます。TextMeshPro のような
        /// ビルトインパイプライン方言のシェーダーが O(1) で決着するのはこの分岐のおかげです。
        /// </para>
        /// </summary>
        bool IsEngineInclude(string rawIncludePath);
    }
}
