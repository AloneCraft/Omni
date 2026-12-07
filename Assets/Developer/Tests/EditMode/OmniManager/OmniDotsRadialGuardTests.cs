using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni 0.1 はDOTS／Entities Graphicsのコンテンツを対数レンダリングへ切り替えず、
    /// SubSceneとRadialCameraを同じPlayer Buildへ含めないことを確認します（利用者の環境）。
    /// 開発環境の許可（DevelopmentDocs/Plans/DotsRadialDevelopmentSwitch.md）がある間は、拒否の代わりに警告を返します。
    /// 既定のテストは許可を一時的に無効にして、利用者の環境の挙動を検証します。
    /// </summary>
    public sealed class OmniDotsRadialGuardTests
    {
        private const string RadialCameraScene =
            "Assets/Omni/Experimental/Demos/Dots/DotsRadialResearchBase.unity";
        // RadialCameraを含まないScene。01_BakedLitは有効なRadialCameraを持つので、「RadialCameraを含まない
        // BuildはSubSceneがあっても対象外」を確かめる側には使えない。
        private const string OtherScene =
            "Assets/Developer/Verification/Core/Fixtures/FunctionsVerification.unity";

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
        private IDisposable m_Suspension;
        private readonly List<IDisposable> m_Disposables = new List<IDisposable>();

        private sealed class FakeOwner : OmniDotsRadialGuard.IMaterialOwner
        {
            internal Material Material;
            internal int Positioned;
            internal int Switched;

            public IEnumerable<Material> EnumerateMaterials() => new[] { Material };

            public int CountRadialPositionedEntities() => Positioned;

            public void OnMaterialsSwitched() => Switched++;
        }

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
            m_Suspension = OmniDotsRadialGuard.SuspendDevelopmentAllowanceForTests();
        }

        [TearDown]
        public void TearDown()
        {
            m_Registration?.Dispose();
            m_Registration = null;
            foreach (IDisposable disposable in m_Disposables)
            {
                disposable.Dispose();
            }

            m_Disposables.Clear();
            m_Suspension?.Dispose();
            m_Suspension = null;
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

        [Test]
        public void DevelopmentAllowance_ReplacesRejectionWithWarnings()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var detector = new FakeDetector { EntitiesGraphicsEntities = 5 };
            m_Registration = OmniDotsRadialGuard.Register(detector);
            Assert.That(OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(out _), Is.False,
                "許可が無い（利用者の環境）間は拒否します。");

            m_Suspension.Dispose();
            m_Suspension = null;
            m_Disposables.Add(OmniDotsRadialGuard.RegisterDevelopmentAllowance());
            var owner = new FakeOwner { Positioned = 2 };
            m_Disposables.Add(OmniDotsRadialGuard.RegisterMaterialOwner(owner));

            Assert.That(OmniDotsRadialGuard.DevelopmentAllowed, Is.True);
            Assert.That(OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(out string reason),
                Is.True, reason);
            string warnings = OmniDotsRadialGuard.DescribeDevelopmentWarnings(refresh: true);
            Assert.That(warnings, Does.Contain("5"));
            Assert.That(warnings, Does.Contain("3"), "位置情報の無いEntityは 5 - 2 = 3 件です。");

            detector.EntitiesGraphicsEntities = 0;
            Assert.That(OmniDotsRadialGuard.DescribeDevelopmentWarnings(refresh: true), Is.Empty,
                "DOTSコンテンツが無ければ警告しません。");
        }

        [Test]
        public void DevelopmentAllowance_LetsBuildPassWithRadialCameraAndSubScene()
        {
            var detector = new FakeDetector { SubScenePath = OtherScene };
            m_Registration = OmniDotsRadialGuard.Register(detector);
            string[] scenes = { RadialCameraScene, OtherScene };
            Assert.That(OmniDotsRadialGuard.TryValidateBuildScenes(scenes, out _), Is.False);

            m_Suspension.Dispose();
            m_Suspension = null;
            m_Disposables.Add(OmniDotsRadialGuard.RegisterDevelopmentAllowance());
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning,
                new System.Text.RegularExpressions.Regex(@"^\[Omni\] "));
            Assert.That(OmniDotsRadialGuard.TryValidateBuildScenes(scenes, out string reason),
                Is.True, reason);
        }

        [Test]
        public void MaterialOwner_SuppliesMaterialsOnlyWhileAllowed_AndIsNotifiedOfSwitches()
        {
            var owner = new FakeOwner();
            m_Disposables.Add(OmniDotsRadialGuard.RegisterMaterialOwner(owner));
            string path = "Assets/Omni/Experimental/Demos/Dots/Generated/Materials/03_Lit.mat";
            owner.Material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Assert.That(owner.Material, Is.Not.Null, path);
            Assert.That(OmniExternalMaterialSources.Enumerate().Contains(owner.Material), Is.False,
                "許可が無い間は所有者のMaterialを切替の対象にしません。");

            m_Suspension.Dispose();
            m_Suspension = null;
            m_Disposables.Add(OmniDotsRadialGuard.RegisterDevelopmentAllowance());
            Assert.That(OmniExternalMaterialSources.Enumerate().Contains(owner.Material), Is.True);

            OmniDotsRadialGuard.NotifyMaterialsSwitched();
            Assert.That(owner.Switched, Is.EqualTo(1));
        }
    }
}
