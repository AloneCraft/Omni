namespace Omni.Verification
{
    // 開発環境だけの照明検証 Scene（Terminal の美術と APV）。配布パッケージには含めない。
    public static partial class LightingVerificationPaths
    {
        public const string DevelopmentRoot = DevelopmentVerificationPaths.Root + "/Fixtures/Lighting";
        public const string TerminalShadowIsolationScene =
            DevelopmentRoot + "/TerminalShadowIsolation.unity";
        public const string TerminalLightingScene =
            DevelopmentRoot + "/TerminalLightingRegression.unity";
        public const string AdaptiveProbeVolumeScene =
            DevelopmentRoot + "/AdaptiveProbeVolumes.unity";

        static partial void GetDevelopmentScene(LightingVerificationFeature feature, ref string path)
        {
            switch (feature)
            {
                case LightingVerificationFeature.AdaptiveProbeVolumes:
                    path = AdaptiveProbeVolumeScene;
                    break;
                case LightingVerificationFeature.TerminalLighting:
                    path = TerminalLightingScene;
                    break;
            }
        }
    }
}
