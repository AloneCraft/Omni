namespace Omni.Converter
{
    /// <summary>
    /// 配布物とプロジェクト固有の生成物を分離するための正規パスです。
    /// </summary>
    public static class OmniGeneratedAssetPaths
    {
        /// <summary>Omni開発者が製品へ同梱するRadial成果物のルートです。</summary>
        public const string ProductRadialRoot = "Assets/Omni/Radial";

        /// <summary>同梱する標準URP Shaderの生成先です。</summary>
        public const string ProductStandardShaderRoot = ProductRadialRoot + "/StandardUrp";

        /// <summary>標準URP ShaderとユーザーShaderが共有する同梱HLSLのルートです。</summary>
        public const string ProductStandardHlslRoot = ProductStandardShaderRoot + "/Hlsl";

        /// <summary>標準URP Shaderの実参照をPlayerへ保持するカタログです。</summary>
        public const string ProductShaderCatalogPath =
            ProductRadialRoot + "/Resources/OmniShaderCatalog.asset";
        /// <summary>購入者のプロジェクト内でOmniが生成するRadial成果物のルートです。</summary>
        public const string UserDataRoot = "Assets/Radial";

        /// <summary>再生成可能な変換、Bake、BRG、Shader出力のルートです。</summary>
        public const string GeneratedRoot = UserDataRoot;

        /// <summary>再生成時もGUIDを維持するためのプロジェクト固有マニフェストです。</summary>
        public const string GuidManifestPath = UserDataRoot + "/Generated.manifest.json";

        /// <summary>既存Materialを直接切り替えたときの復元情報です。</summary>
        public const string MaterialMappingPath = UserDataRoot + "/Mappings/MaterialShaderMappings.asset";

        /// <summary>Omni本体と一緒に配布するVFX変換マニフェストです。</summary>
        public const string ProductVfxManifestPath =
            ProductRadialRoot + "/VFX/RadialVfxManifest.json";
    }
}
