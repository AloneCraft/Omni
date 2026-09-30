namespace Omni.Verification
{
    /// <summary>開発環境だけの検証 Scene と生成物の置き場です。配布パッケージには含めません。</summary>
    public static class DevelopmentVerificationPaths
    {
        public const string Root = "Assets/Development/Verification";
        public const string Scenes = Root + "/Functions";
        public const string Generated = Root + "/Generated";
    }
}
