using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Saturn Manager タブの Scene 状態判定を検証します。</summary>
    public sealed class SaturnTabTests
    {
        [Test]
        public void ResolveSceneState_WhenSceneAssetIsMissing_ReturnsMissing()
        {
            SaturnSceneState state = SaturnTab.ResolveSceneState(sceneAssetExists: false, sceneIsLoaded: true);

            Assert.That(state, Is.EqualTo(SaturnSceneState.Missing));
        }

        [Test]
        public void ResolveSceneState_WhenSceneAssetExistsButIsNotLoaded_ReturnsSaved()
        {
            SaturnSceneState state = SaturnTab.ResolveSceneState(sceneAssetExists: true, sceneIsLoaded: false);

            Assert.That(state, Is.EqualTo(SaturnSceneState.Saved));
        }

        [Test]
        public void ResolveSceneState_WhenSceneAssetExistsAndIsLoaded_ReturnsLoaded()
        {
            SaturnSceneState state = SaturnTab.ResolveSceneState(sceneAssetExists: true, sceneIsLoaded: true);

            Assert.That(state, Is.EqualTo(SaturnSceneState.Loaded));
        }
    }
}
