using System.Collections.Generic;

namespace Omni.Verification.Editor
{
    // 開発環境だけの検証 Scene の主操作 Camera。配布パッケージには含めない。
    public static partial class OmniVerificationFlyCameraSceneInstaller
    {
        static partial void AddDevelopmentTargets(List<SceneCameraTarget> targets)
        {
            targets.Add(new(DecalVerificationSceneBuilder.DemoScenePath, DecalVerificationSceneBuilder.CameraName));
            targets.Add(new(LegacyFloorUvDemoBuilder.ScenePath, DecalVerificationSceneBuilder.CameraName));
            targets.Add(new(RenderingRegressionSceneBuilder.PerformanceScene, "Regression Camera"));
            targets.Add(new(LightingVerificationPaths.AdaptiveProbeVolumeScene, "Lighting Verification Camera"));
            targets.Add(new(LightingVerificationPaths.TerminalLightingScene, "Lighting Verification Camera"));
            targets.Add(new(LightingVerificationPaths.TerminalShadowIsolationScene, "Lighting Verification Camera"));
        }
    }
}
