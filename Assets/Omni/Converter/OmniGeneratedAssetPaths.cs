namespace Omni.Converter
{
    /// <summary>
    /// 配布物とプロジェクト固有の生成物を分離するための正規パスです。
    /// </summary>
    public static class OmniGeneratedAssetPaths
    {
        /// <summary>Omni開発者が製品へ同梱するRadial成果物のルートです。</summary>
        public const string ProductRadialRoot = "Assets/Omni/Radial";

        /// <summary>同梱するURP派生Shader／Shader Graphの生成先です。</summary>
        public const string ProductUniversalRenderPipelineRoot =
            ProductRadialRoot + "/Universal Render Pipeline";

        /// <summary>製品変換で内容を変更した同梱HLSLのルートです。</summary>
        public const string ProductHlslRoot = ProductRadialRoot + "/Hlsl";

        /// <summary>標準URP Shaderの実参照をPlayerへ保持するカタログです。</summary>
        public const string ProductShaderCatalogPath =
            ProductRadialRoot + "/Resources/OmniShaderCatalog.asset";
        /// <summary>購入者のプロジェクト内でOmniが生成するRadial成果物のルートです。</summary>
        public const string UserDataRoot = "Assets/Radial";

        /// <summary>購入者が変換したShader／Shader Graphの出力先です。</summary>
        public const string UserShaderRoot = UserDataRoot + "/User";

        /// <summary>購入者の独自HLSL変換物の出力先です。</summary>
        public const string UserHlslRoot = UserDataRoot + "/Hlsl";

        // 旧名は移行期間中のソース互換だけに残す。新規コードは所有者を明示する名前を使う。
        [System.Obsolete("Use ProductUniversalRenderPipelineRoot.")]
        public const string ProductStandardShaderRoot = ProductUniversalRenderPipelineRoot;

        [System.Obsolete("Use ProductHlslRoot.")]
        public const string ProductStandardHlslRoot = ProductHlslRoot;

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

        /// <summary>Omni本体と一緒に配布するVFX変換マニフェストです。</summary>
        public const string ProductVfxManifestPath =
            ProductRadialRoot + "/VFX/RadialVfxManifest.json";
    }
}
