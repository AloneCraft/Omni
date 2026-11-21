using NUnit.Framework;
using Omni.Editor.Performance;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// Build Settingsを変更しない性能計測Playerのシーン選択を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniPerformancePlayerBuilderTests{
        /// <summary>
        /// S00、EarthToMoon、Scale、Garden、Terminalだけが明示的なBuild Sceneとして解決されます。
        /// </summary>
        [Test]
        public void TryResolveScenePath_MapsOnlySupportedScenes(){
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "S00",out string s00Path),Is.True);
            Assert.That(
                s00Path,
                Is.EqualTo(
                    "Assets/Omni/Development/Tests/Fixtures/OmniInteractionStages/Scenes/"+
                    "S00_StandardPrimitive.unity"));
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "EarthToMoon",out string demoPath),Is.True);
            Assert.That(demoPath,Is.EqualTo("Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity"));
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "scale",out string scalePath),Is.True);
            Assert.That(scalePath,Is.EqualTo("Assets/Omni/Development/Verification/Fixtures/Geometry/Scale/Scale.unity"));
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "SATURN",out _),Is.False);
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "Terminal",out string terminalPath),Is.True);
            Assert.That(
                terminalPath,
                Is.EqualTo("Assets/Scenes/Terminal/TerminalScene.unity"));
            Assert.That(
                OmniPerformancePlayerBuilder.RequiresDx12BuildForTests("Terminal"),
                Is.True);
        }

        /// <summary>段階Sceneは短い安定名から一意に解決されます（S01-S05。S06以降はGalaxyと共に削除済み）。</summary>
        [TestCase("S01", "S01_LogicalNear.unity")]
        [TestCase("S02", "S02_LogicalFarRadial.unity")]
        [TestCase("S03", "S03_BoundaryComposition.unity")]
        [TestCase("S04", "S04_CachedPopulation.unity")]
        [TestCase("S05", "S05_GalaxyRepresentativeBrg.unity")]
        public void TryResolveScenePath_MapsInteractionStages(
            string sceneName,
            string relativePath){
            Assert.That(
                OmniPerformancePlayerBuilder.TryResolveScenePath(
                    sceneName,
                    out string scenePath),
                Is.True);
            Assert.That(
                scenePath,
                Is.EqualTo(
                    "Assets/Omni/Development/Tests/Fixtures/OmniInteractionStages/Scenes/"+relativePath));
        }
    }
}
