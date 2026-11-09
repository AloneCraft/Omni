using NUnit.Framework;
using Omni.Editor.BatchRendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Play中のmanifest検証の契約です。Editモードの準備（ExitingEditMode）は、Playへ入る前に同じ検証を通して
    /// 結果を確定させるので、この検証が副作用を持たず、失敗理由を返すことが前提になります。
    /// </summary>
    public sealed class RadialSceneBrgPlayManifestTests
    {
        [TestCase(false, true, false, true)]
        [TestCase(false, false, false, false)]
        [TestCase(false, true, true, false)]
        [TestCase(true, true, false, false)]
        public void SceneProcessing_RecognizesOnlyEditorPlayContext(
            bool hasBuildReport, bool playRequested, bool buildInProgress, bool expected)
        {
            Assert.That(RadialBrgSceneManifestBuildProcessor.IsEditorPlaySceneProcessing(
                hasBuildReport, playRequested, buildInProgress), Is.EqualTo(expected));
        }

        [Test]
        public void SceneProcessing_RecognizesEnabledRadialCameraInProcessedScene()
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var owner = new GameObject("Processed Scene Camera");
                SceneManager.MoveGameObjectToScene(owner, scene);
                owner.AddComponent<Camera>();
                Assert.That(RadialBrgSceneManifestBuildProcessor.SceneContainsEnabledRadialCamera(scene), Is.False);

                var radial = owner.AddComponent<RadialCamera>();
                Assert.That(RadialBrgSceneManifestBuildProcessor.SceneContainsEnabledRadialCamera(scene), Is.True);

                radial.enabled = false;
                Assert.That(RadialBrgSceneManifestBuildProcessor.SceneContainsEnabledRadialCamera(scene), Is.False);
                radial.enabled = true;
                owner.SetActive(false);
                Assert.That(RadialBrgSceneManifestBuildProcessor.SceneContainsEnabledRadialCamera(scene), Is.False);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void ValidateLoadedPlayManifest_MissingManifestFailsWithReason()
        {
            bool valid = RadialSceneBrgEditorIntegration.TryValidateLoadedPlayManifest(null, out string reason);

            Assert.That(valid, Is.False);
            StringAssert.Contains("manifest is missing", reason);
        }
    }
}
