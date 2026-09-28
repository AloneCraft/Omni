using System;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni 0.1 はDOTS／Entities Graphicsのコンテンツを対数レンダリングへ切り替えず、
    /// SubSceneとRadialCameraを同じPlayer Buildへ含めないことを確認します。
    /// </summary>
    public sealed class OmniDotsRadialGuardTests
    {
        private const string RadialCameraScene =
            "Assets/Development/Samples/DotsRadial/Scenes/DotsRadialResearchBase.unity";
        private const string OtherScene =
            "Assets/Omni/Verification/Functions/Shaders/Modules/01_BakedLit.unity";

        private sealed class FakeDetector : OmniDotsRadialGuard.IDetector
        {
            internal int EntitiesGraphicsEntities;
            internal string SubScenePath = string.Empty;

            public int CountSubScenes(Scene scene) =>
                !string.IsNullOrEmpty(SubScenePath) &&
                string.Equals(scene.path, SubScenePath, StringComparison.Ordinal)
                    ? 1
                    : 0;

            public int CountEntitiesGraphicsEntities() => EntitiesGraphicsEntities;
        }

        private SceneSetup[] m_PreviousSceneSetup;
        private IDisposable m_Registration;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False,
                    "編集中のSceneを差し替えるテストではdirtyなSceneを保存せず保護します。");
            }

            m_PreviousSceneSetup = EditorSceneManager.GetSceneManagerSetup();
        }

        [TearDown]
        public void TearDown()
        {
            m_Registration?.Dispose();
            m_Registration = null;
            if (m_PreviousSceneSetup != null &&
                m_PreviousSceneSetup.Any(setup => !string.IsNullOrEmpty(setup.path)))
            {
                EditorSceneManager.RestoreSceneManagerSetup(m_PreviousSceneSetup);
            }
            else
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        [Test]
        public void LogarithmicSwitch_WithDotsContent_FailsBeforeCameraOrMaterialChanges()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Camera camera = new GameObject("Guard test camera").AddComponent<Camera>();
            m_Registration = OmniDotsRadialGuard.Register(
                new FakeDetector { EntitiesGraphicsEntities = 3 });

            RadialRenderingSwitch.RadialRenderingSwitchResult result =
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.FailedAt,
                Is.EqualTo(RadialRenderingSwitch.FailureStage.PreValidation));
            Assert.That(result.Reason, Does.Contain("3"));
            Assert.That(camera.GetComponent<RadialCamera>(), Is.Null,
                "DOTSコンテンツがあるときはRadialCameraを追加する前に止めます。");
        }

        [Test]
        public void LoadedSceneValidation_ReportsSubSceneAndEntitiesGraphicsEntities()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var detector = new FakeDetector();
            m_Registration = OmniDotsRadialGuard.Register(detector);
            Assert.That(OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(out string reason),
                Is.True, reason);

            detector.EntitiesGraphicsEntities = 2;
            Assert.That(OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(out reason),
                Is.False);
            Assert.That(reason, Does.Contain("2"));
        }

        [Test]
        public void BuildValidation_RejectsRadialCameraTogetherWithSubScene()
        {
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(RadialCameraScene), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(OtherScene), Is.Not.Null);
            var detector = new FakeDetector();
            m_Registration = OmniDotsRadialGuard.Register(detector);
            string[] scenes = { RadialCameraScene, OtherScene };

            Assert.That(OmniDotsRadialGuard.TryValidateBuildScenes(scenes, out string reason),
                Is.True, reason);

            detector.SubScenePath = OtherScene;
            Assert.That(OmniDotsRadialGuard.TryValidateBuildScenes(scenes, out reason),
                Is.False);
            Assert.That(reason, Does.Contain(RadialCameraScene));
            Assert.That(reason, Does.Contain(OtherScene));

            // RadialCameraを含まないBuildは、SubSceneがあっても対象外です。
            Assert.That(OmniDotsRadialGuard.TryValidateBuildScenes(
                    new[] { OtherScene }, out reason),
                Is.True, reason);
        }
    }
}
