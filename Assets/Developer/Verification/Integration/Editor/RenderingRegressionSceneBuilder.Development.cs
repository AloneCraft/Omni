using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.VFX;

namespace Omni.Verification.Editor
{
    // 開発環境だけの性能計測 Scene（Omni_Performance）。配布パッケージには含めない。
    public static partial class RenderingRegressionSceneBuilder
    {
        public const string PerformanceScene =
            PerformanceFolder + "/Omni_Performance.unity";
        private const string PerformanceFolder = DevelopmentVerificationPaths.Root + "/Fixtures/Performance";

        static partial void BuildDevelopmentScenes(
            PanelSettings panel,
            GameObject fixture,
            Material ecsMaterial,
            VisualEffectAsset[] vfxAssets)
        {
            EnsureFolder(PerformanceFolder);
            BuildStandaloneScene(PerformanceScene, "Omni Performance", panel, fixture,
                includeEcs: true, ecsMaterial: ecsMaterial, includeVfx: true, vfxAssets: vfxAssets);
        }
    }
}
