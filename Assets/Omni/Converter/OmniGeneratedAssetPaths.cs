namespace Omni.Converter
{
    /// <summary>
    /// 配布物とプロジェクト固有の生成物を分離するための正規パスです。
    /// </summary>
    public static class OmniGeneratedAssetPaths
    {
        public const string ProductStandardShaderRoot = "Assets/Omni/Generated/StandardUrp";

        /// <summary>標準URP ShaderとユーザーShaderが共有する同梱HLSLのルートです。</summary>
        public const string ProductStandardHlslRoot = ProductStandardShaderRoot + "/Hlsl";

        /// <summary>標準URP Shaderの実参照をPlayerへ保持するカタログです。</summary>
        public const string ProductShaderCatalogPath = "Assets/Omni/Generated/Resources/OmniShaderCatalog.asset";
        /// <summary>購入者のプロジェクト内で生成されるデータのルートです。</summary>
        public const string UserDataRoot = "Assets/OmniUserData";

        /// <summary>再生成可能な変換、Bake、BRG、Shader出力のルートです。</summary>
        public const string GeneratedRoot = UserDataRoot + "/Generated";

        /// <summary>再生成時もGUIDを維持するためのプロジェクト固有マニフェストです。</summary>
        public const string GuidManifestPath = UserDataRoot + "/Generated.manifest.json";

        /// <summary>既存Materialを直接切り替えたときの復元情報です。</summary>
        public const string MaterialMappingPath = UserDataRoot + "/Mappings/MaterialShaderMappings.asset";

        /// <summary>Omni本体と一緒に配布するVFX変換マニフェストです。</summary>
        public const string ProductVfxManifestPath =
            "Assets/Omni/Generated/VFX/RadialVfxManifest.json";
    }
}
