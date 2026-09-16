namespace Omni.Converter
{
    /// <summary>
    /// 配布物とプロジェクト固有の生成物を分離するための正規パスです。
    /// </summary>
    public static class OmniGeneratedAssetPaths
    {
        /// <summary>購入者のプロジェクト内で生成されるデータのルートです。</summary>
        public const string UserDataRoot = "Assets/OmniUserData";

        /// <summary>再生成可能な変換、Bake、BRG、Shader出力のルートです。</summary>
        public const string GeneratedRoot = UserDataRoot + "/Generated";

        /// <summary>再生成時もGUIDを維持するためのプロジェクト固有マニフェストです。</summary>
        public const string GuidManifestPath = UserDataRoot + "/Generated.manifest.json";

        /// <summary>Omni本体と一緒に配布するVFX変換マニフェストです。</summary>
        public const string ProductVfxManifestPath =
            "Assets/Omni/Generated/VFX/RadialVfxManifest.json";
    }
}
