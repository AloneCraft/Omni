namespace Omni.Converter
{
    /// <summary>
    /// 配布物とプロジェクト固有の生成物を分離するための正規パスです。
    /// </summary>
    public static class OmniGeneratedAssetPaths
    {
        /// <summary>購入者のプロジェクト内でOmniが生成するRadial成果物のルートです。</summary>
        public const string UserDataRoot = "Assets/Radial";

        /// <summary>購入者のプロジェクト（<c>Assets/</c>）にある Shader／Shader Graph を変換した出力先です。</summary>
        public const string UserShaderRoot = UserDataRoot + "/User";

        /// <summary>
        /// パッケージ（<c>Packages/&lt;名前&gt;/…</c>）にあるものを変換した出力先です。URP などの Shader／Shader Graph と、
        /// パッケージ内の Material の変換物が、元と同じ相対パスで置かれます。
        /// </summary>
        public const string PackagesRoot = UserDataRoot + "/Packages";

        /// <summary>購入者の独自HLSL変換物の出力先です。</summary>
        public const string UserHlslRoot = UserDataRoot + "/Hlsl";

        /// <summary>
        /// 対数用の VFX の写しが使う Shader Graph の写しの出力先です。同じ Graph の Mesh 用の変換物（<see cref="UserShaderRoot"/>）とは
        /// 中身が違うので、場所を分けます。
        /// </summary>
        public const string VfxGraphRoot = UserDataRoot + "/VfxGraphs";

        /// <summary>再生成可能な変換、Bake、BRG、Shader出力のルートです。</summary>
        public const string GeneratedRoot = UserDataRoot;

        /// <summary>Unity AssetではないOmniのプロジェクト設定データのルートです。</summary>
        public const string ProjectSettingsRoot = "ProjectSettings/Omni";

        /// <summary>再生成時もGUIDを維持するためのプロジェクト固有マニフェストです。</summary>
        public const string GuidManifestPath = ProjectSettingsRoot + "/Generated.manifest.json";

        /// <summary>初回移行時だけ読み取る旧GUIDマニフェストです。書込み・削除は行いません。</summary>
        public const string LegacyGuidManifestPath = UserDataRoot + "/Generated.manifest.json";

        /// <summary>既存Materialを直接切り替えたときの復元情報です。</summary>
        public const string MaterialMappingPath = UserDataRoot + "/Mappings/MaterialShaderMappings.asset";

        /// <summary>読取専用のBuiltinRP Materialから作る管理Materialの保存先です。</summary>
        public const string ManagedBuiltInMaterialRoot = UserDataRoot + "/ManagedBuiltInMaterials";

        /// <summary>対応先がないShaderを可視化し、元参照へ復元するための管理Material保存先です。</summary>
        public const string ManagedDiagnosticMaterialRoot = UserDataRoot + "/DiagnosticMaterials";
    }
}
