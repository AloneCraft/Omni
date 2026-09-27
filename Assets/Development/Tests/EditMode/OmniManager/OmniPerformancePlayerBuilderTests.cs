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
                    "Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/"+
                    "S00_StandardPrimitive.unity"));
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "EarthToMoon",out string demoPath),Is.True);
            Assert.That(demoPath,Is.EqualTo("Assets/Omni/Demo/EarthToMoon/EarthToMoon.unity"));
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "scale",out string scalePath),Is.True);
            Assert.That(scalePath,Is.EqualTo("Assets/Development/Tests/Functions/Scale/Scale.unity"));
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

        /// <summary>Galaxyの主系列段階Sceneは短い安定名から一意に解決されます。</summary>
        [TestCase("S01", "S01_LogicalNear.unity")]
        [TestCase("S02", "S02_LogicalFarRadial.unity")]
        [TestCase("S03", "S03_BoundaryComposition.unity")]
        [TestCase("S04", "S04_CachedPopulation.unity")]
        [TestCase("S05", "S05_GalaxyRepresentativeBrg.unity")]
        public void TryResolveScenePath_MapsBaseInteractionStages(
            string sceneName,
            string fileName){
            Assert.That(
                OmniPerformancePlayerBuilder.TryResolveScenePath(
                    sceneName,
                    out string scenePath),
                Is.True);
            Assert.That(
                scenePath,
                Is.EqualTo(
                    "Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/"+fileName));
        }

        /// <summary>S06からS10の二分探索Sceneも短い安定名から一意に解決されます。</summary>
        [TestCase("S06", "S06_ActualGalaxyAssets.unity")]
        [TestCase("S07", "S07_DuplicateNameIslands.unity")]
        [TestCase("S08A", "S08A_TransparentRingsOnly.unity")]
        [TestCase("S08B", "S08B_AmbientFlatBaseline.unity")]
        [TestCase("S08Y", "S08Y_GalaxyKeyLightFlat.unity")]
        [TestCase("S08Z", "S08Z_GalaxyKeyLightSkyboxFlat.unity")]
        [TestCase("S08", "S08_TransparentRingAndSkybox.unity")]
        [TestCase("S09A", "S09A_GalaxyLineupOnly.unity")]
        [TestCase("S09B", "S09B_GalaxyAllIslands.unity")]
        [TestCase("S09C", "S09C_GalaxyCameraVolume.unity")]
        [TestCase("S09D", "S09D_GalaxyCaptionCanvas.unity")]
        [TestCase("S09", "S09_GalaxyHierarchyDirectorDisabled.unity")]
        [TestCase("S10", "S10_GalaxyCloneDirectorEnabled.unity")]
        [TestCase("S10A", "S10A_GalaxyDirectorCaptionNeverActivated.unity")]
        public void TryResolveScenePath_MapsGalaxyBisectionStages(
            string sceneName,
            string fileName){
            Assert.That(
                OmniPerformancePlayerBuilder.TryResolveScenePath(
                    sceneName,
                    out string scenePath),
                Is.True);
            Assert.That(
                scenePath,
                Is.EqualTo(
                    "Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/"+
                    "GalaxyIntermediate/"+fileName));
        }
    }
}
