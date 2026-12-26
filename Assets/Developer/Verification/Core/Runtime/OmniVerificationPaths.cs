namespace Omni.Verification
{
    /// <summary>検証用の共通資産（Scene、Material、Shader など）の置き場です。製品（Assets/Omni/Core）の外にあり、配布物には入りません。</summary>
    public static class OmniVerificationPaths
    {
        public const string Root = "Assets/Developer/Verification/Core";

        /// <summary>置き場からの相対パス（<c>Fixtures/Depth</c> など）を資産パスにします。</summary>
        public static string Combine(string relativePath) =>
            string.IsNullOrEmpty(relativePath) ? Root : Root + "/" + relativePath.TrimStart('/');
    }
}
