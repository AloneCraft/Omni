using System.Linq;
using NUnit.Framework;
using Omni.Verification.Editor;
using UnityEditor;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 検証Scene固有の操作（旧 Tools/Omni/Verification メニュー）が、対象SceneのOverlay／Inspectorへ出ることを固定します。
    /// </summary>
    public sealed class OmniVerificationSceneActionsTests
    {
        private const string ModuleRoot = "Assets/Developer/Verification/Core/Fixtures/Shaders/StandardModules";

        [Test]
        public void Matches()
        {
            {
                //Scene pathは完全一致だけを対象にします
                var attribute = new OmniVerificationSceneActionAttribute(LightingVerificationPaths.LightmapScene, "Bake");
                Assert.That(attribute.Matches(LightingVerificationPaths.LightmapScene), Is.True);
                Assert.That(attribute.Matches(LightingVerificationPaths.ReflectionScene), Is.False);
                Assert.That(attribute.Matches(null), Is.False);
            }
            {
                //「/」で終わるフォルダは直下のSceneだけを対象にし、下位フォルダは含めません
                var attribute = new OmniVerificationSceneActionAttribute(ModuleRoot + "/", "Capture");
                Assert.That(attribute.Matches(ModuleRoot + "/01_BakedLit.unity"), Is.True);
                Assert.That(attribute.Matches(ModuleRoot + "/Nested/01_BakedLit.unity"), Is.False);
                Assert.That(attribute.Matches("Assets/Developer/Verification/Core/Fixtures/Shaders/EarthToMoonStandardComparison.unity"), Is.False);
            }
        }

        [Test]
        public void For_ExposesFormerVerificationMenusOnTheirScenes()
        {
            Assert.That(Labels(LightingVerificationPaths.LightmapScene),
                Is.EqualTo(new[] { "Bake Lightmaps", "Capture Lightmaps" }));
            Assert.That(Labels(LightingVerificationPaths.ReflectionScene),
                Is.EqualTo(new[] { "Bake Reflection Probes", "Capture Reflection Probes" }));
            Assert.That(Labels(LightingVerificationPaths.AdaptiveProbeVolumeScene),
                Is.EqualTo(new[]
                {
                    "Bake Legacy Light Probes",
                    "Bake Adaptive Probe Volumes",
                    "Capture Adaptive Probe Volumes",
                    "Capture Shared APV and Light Probe Comparison"
                }));
            Assert.That(Labels(LightingVerificationPaths.TerminalLightingScene),
                Is.EqualTo(new[] { "Capture Terminal Lighting Comparison", "Capture Terminal Lighting Inputs" }));
            Assert.That(Labels(ModuleRoot + "/01_BakedLit.unity"), Is.EqualTo(new[] { "Capture Module" }));
            Assert.That(Labels("Assets/Developer/Verification/Core/Fixtures/Shaders/Modules/90_UnsupportedShaderConversion.unity"),
                Is.EqualTo(new[] { "Capture Module" }));
            Assert.That(Labels(LightingVerificationPaths.RealtimeShadowScene), Is.Empty);
        }

        [Test]
        public void All_TargetExistingScenesOrFolders()
        {
            foreach (OmniVerificationSceneActions.SceneAction action in OmniVerificationSceneActions.All)
            {
                string path = action.Attribute.ScenePath;
                if (path.EndsWith("/"))
                {
                    Assert.That(AssetDatabase.IsValidFolder(path.TrimEnd('/')), Is.True, action.Label + ": " + path);
                }
                else
                {
                    Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), Is.Not.Null, action.Label + ": " + path);
                }
            }
        }

        private static string[] Labels(string scenePath)
        {
            return OmniVerificationSceneActions.For(scenePath).Select(action => action.Label).ToArray();
        }
    }
}
