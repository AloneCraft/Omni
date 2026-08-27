using NUnit.Framework;
using Omni.Editor.Performance;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// Build Settingsを変更しない性能計測Playerのシーン選択を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniPerformancePlayerBuilderTests{
        /// <summary>
        /// Galaxy、Scale、Saturnだけが明示的なBuild Sceneとして解決されます。
        /// </summary>
        [Test]
        public void TryResolveScenePath_MapsOnlySupportedScenes(){
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "Galaxy",out string galaxyPath),Is.True);
            Assert.That(galaxyPath,Is.EqualTo("Assets/Scenes/Galaxy/Galaxy.unity"));
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "scale",out string scalePath),Is.True);
            Assert.That(scalePath,Is.EqualTo("Assets/Scenes/Scale/Scale.unity"));
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "SATURN",out string saturnPath),Is.True);
            Assert.That(saturnPath,Is.EqualTo("Assets/Scenes/Saturn/Saturn.unity"));
            Assert.That(OmniPerformancePlayerBuilder.TryResolveScenePath(
                "Terminal",out _),Is.False);
        }
    }
}
