namespace Omni.Verification
{
    /// <summary>開発環境だけの検証 Scene と生成物の置き場です。配布パッケージには含めません。</summary>
    public static class DevelopmentVerificationPaths
    {
        public const string Root = "Assets/Developer/Verification/Integration";
        public const string Shared = Root + "/Shared";
        public const string RenderingCoverageFixtures = Root + "/Fixtures/RenderingCoverage";
        public const string Generated = Root + "/Generated";
    }
}
