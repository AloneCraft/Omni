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
            Assert.That(scalePath,Is.EqualTo("Assets/Omni/Development/Scenes/Scale/Scale.unity"));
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

        /// <summary>Galaxyの段階Sceneは短い安定名から一意に解決されます（S01-S05は直下、S06以降はGalaxyIntermediate配下）。</summary>
        [TestCase("S01", "S01_LogicalNear.unity")]
        [TestCase("S02", "S02_LogicalFarRadial.unity")]
        [TestCase("S03", "S03_BoundaryComposition.unity")]
        [TestCase("S04", "S04_CachedPopulation.unity")]
        [TestCase("S05", "S05_GalaxyRepresentativeBrg.unity")]
        [TestCase("S06", "GalaxyIntermediate/S06_ActualGalaxyAssets.unity")]
        [TestCase("S07", "GalaxyIntermediate/S07_DuplicateNameIslands.unity")]
        [TestCase("S08A", "GalaxyIntermediate/S08A_TransparentRingsOnly.unity")]
        [TestCase("S08B", "GalaxyIntermediate/S08B_AmbientFlatBaseline.unity")]
        [TestCase("S08Y", "GalaxyIntermediate/S08Y_GalaxyKeyLightFlat.unity")]
        [TestCase("S08Z", "GalaxyIntermediate/S08Z_GalaxyKeyLightSkyboxFlat.unity")]
        [TestCase("S08", "GalaxyIntermediate/S08_TransparentRingAndSkybox.unity")]
        [TestCase("S09A", "GalaxyIntermediate/S09A_GalaxyLineupOnly.unity")]
        [TestCase("S09B", "GalaxyIntermediate/S09B_GalaxyAllIslands.unity")]
        [TestCase("S09C", "GalaxyIntermediate/S09C_GalaxyCameraVolume.unity")]
        [TestCase("S09D", "GalaxyIntermediate/S09D_GalaxyCaptionCanvas.unity")]
        [TestCase("S09", "GalaxyIntermediate/S09_GalaxyHierarchyDirectorDisabled.unity")]
        [TestCase("S10", "GalaxyIntermediate/S10_GalaxyCloneDirectorEnabled.unity")]
        [TestCase("S10A", "GalaxyIntermediate/S10A_GalaxyDirectorCaptionNeverActivated.unity")]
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
