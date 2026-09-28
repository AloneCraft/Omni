using System.Collections;
using NUnit.Framework;
using Omni.Development.DotsRadial.Editor;
using Unity.Entities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Omni.Development.DotsRadial.Tests
{
    /// <summary>
    /// Reloadを無効にした実Play往復で、sample ownerが新しいDefault Worldへ
    /// Entityとcamera packet requirementを一重に復元することを確認します。
    /// </summary>
    public sealed class DotsRadialPlayModeLifetimeTests
    {
        private const EnterPlayModeOptions ReloadDisabled =
            EnterPlayModeOptions.DisableDomainReload |
            EnterPlayModeOptions.DisableSceneReload;

        private bool m_SettingsCaptured;
        private bool m_PreviousOptionsEnabled;
        private EnterPlayModeOptions m_PreviousOptions;
        private SceneAsset m_PreviousStartScene;
        private EntityId m_BootstrapEntityId;
        private World m_PreviousDefaultWorld;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            // UTFが通常Sceneを退避した後のuntitled bootstrapだけを置換します。
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
            Scene entryScene = SceneManager.GetActiveScene();
            Assert.That(entryScene.path, Is.Empty);

            m_PreviousOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            m_PreviousOptions = EditorSettings.enterPlayModeOptions;
            m_PreviousStartScene = EditorSceneManager.playModeStartScene;
            m_SettingsCaptured = true;

            EditorSceneManager.playModeStartScene = null;
            EditorSettings.enterPlayModeOptions = ReloadDisabled;
            EditorSettings.enterPlayModeOptionsEnabled = true;

            DefaultWorldInitialization.DefaultLazyEditModeInitialize();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            m_BootstrapEntityId = default;
            m_PreviousDefaultWorld = null;
        }

        [UnityTest]
        public IEnumerator ReloadDisabled_ThreeDimensionalScene_TwoPlayRoundTrips_RebindCurrentWorldAndProviderOnce()
        {
            string scenePath = DotsRadialSampleBuilder.ThreeDimensionalScenePath;
            OpenSampleScene(scenePath);
            DotsRadialBootstrap bootstrap = FindSingle<DotsRadialBootstrap>();
            m_BootstrapEntityId = bootstrap.GetEntityId();
            m_PreviousDefaultWorld = GetCreatedDefaultWorld("initial 3D Editor World");

            for (int round = 1; round <= 2; round++)
            {
                AssertLoadedSampleScene(scenePath);
                // falseは「Domain Reloadを期待しない」の指定で、設定変更ではありません。
                yield return new EnterPlayMode(expectDomainReload: false);

                Assert.That(Application.isPlaying, Is.True);
                Assert.That(EditorSettings.enterPlayModeOptionsEnabled, Is.True);
                Assert.That(EditorSettings.enterPlayModeOptions, Is.EqualTo(ReloadDisabled));
                AssertThreeDimensionalRoundState(round, "Play入場", scenePath);

                yield return new ExitPlayMode();
                Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
                // EnteredEditModeで予約されたEditor World復元の正規delayCall境界です。
                yield return null;
                AssertThreeDimensionalRoundState(round, "Edit復帰", scenePath);
                TestContext.WriteLine(
                    $"DOTS Radial 3D reload-disabled round trip {round}: completed.");
            }
        }

        [UnityTest]
        public IEnumerator ReloadDisabled_TwoDimensionalScene_TwoPlayRoundTrips_RebindCurrentWorldAndProviderOnce()
        {
            string scenePath = DotsRadialSampleBuilder.TwoDimensionalScenePath;
            OpenSampleScene(scenePath);
            DotsRadial2DBootstrap bootstrap = FindSingle<DotsRadial2DBootstrap>();
            m_BootstrapEntityId = bootstrap.GetEntityId();
            m_PreviousDefaultWorld = GetCreatedDefaultWorld("initial 2D Editor World");

            for (int round = 1; round <= 2; round++)
            {
                AssertLoadedSampleScene(scenePath);
                // falseは「Domain Reloadを期待しない」の指定で、設定変更ではありません。
                yield return new EnterPlayMode(expectDomainReload: false);

                Assert.That(Application.isPlaying, Is.True);
                Assert.That(EditorSettings.enterPlayModeOptionsEnabled, Is.True);
                Assert.That(EditorSettings.enterPlayModeOptions, Is.EqualTo(ReloadDisabled));
                AssertTwoDimensionalRoundState(round, "Play入場", scenePath);

                yield return new ExitPlayMode();
                Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
                // EnteredEditModeで予約されたEditor World復元の正規delayCall境界です。
                yield return null;
                AssertTwoDimensionalRoundState(round, "Edit復帰", scenePath);
                TestContext.WriteLine(
                    $"DOTS Radial 2D reload-disabled round trip {round}: completed.");
            }
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (!m_SettingsCaptured)
            {
                yield break;
            }

            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    yield return new ExitPlayMode();
                    yield return null;
                }
            }
            finally
            {
                try
                {
                    if (!EditorApplication.isPlaying)
                    {
                        EditorSceneManager.NewScene(
                            NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    }
                }
                finally
                {
                    EditorSettings.enterPlayModeOptions = m_PreviousOptions;
                    EditorSettings.enterPlayModeOptionsEnabled = m_PreviousOptionsEnabled;
                    EditorSceneManager.playModeStartScene = m_PreviousStartScene;
                    m_SettingsCaptured = false;
                }
            }

            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
            Assert.That(SceneManager.GetActiveScene().path, Is.Empty);
        }

        private void AssertThreeDimensionalRoundState(
            int round,
            string phase,
            string scenePath)
        {
            AssertLoadedSampleScene(scenePath);
            World currentWorld = AssertNewWorldGeneration(round, phase);
            DotsRadialBootstrap threeDimensional = FindSingle<DotsRadialBootstrap>();
            Assert.That(threeDimensional.GetEntityId(),
                Is.EqualTo(m_BootstrapEntityId),
                $"round {round} {phase}: Scene Reloadが発生しました。");
            Assert.That(threeDimensional.isActiveAndEnabled, Is.True);
            Assert.That(threeDimensional.LastError, Is.Empty);
            Assert.That(threeDimensional.CurrentPreset, Is.EqualTo(DotsRadialLoadPreset.Gallery));
            Assert.That(threeDimensional.EntityCount, Is.EqualTo(21));
            Assert.That(threeDimensional.ShaderEntityCount, Is.EqualTo(17));
            Assert.That(threeDimensional.EntitiesGraphicsShaderEntityCount, Is.EqualTo(6));
            Assert.That(threeDimensional.ExplicitShaderEntityCount, Is.EqualTo(11));
            Assert.That(threeDimensional.LoadEntityCount, Is.Zero);

            Assert.That(CountEntities<DotsRadialGalleryExhibit>(currentWorld), Is.EqualTo(9),
                $"round {round} {phase}: 3D Entities Graphicsは現在のDefault Worldへ復元されます。");
            Assert.That(CountEntities<DotsRadialExplicitRenderable>(currentWorld), Is.EqualTo(12),
                $"round {round} {phase}: Explicit 3D Entityは現在のDefault Worldへ復元されます。");
            Assert.That(CountEntities<DotsRadial2DRenderable>(currentWorld), Is.Zero,
                $"round {round} {phase}: 3D SceneへRenderer2D Entityを混在させません。");

            AssertSingleThreeDimensionalProviderEvaluation(round, phase, threeDimensional);
            AssertLoadedSampleScene(scenePath);
        }

        private void AssertTwoDimensionalRoundState(
            int round,
            string phase,
            string scenePath)
        {
            AssertLoadedSampleScene(scenePath);
            World currentWorld = AssertNewWorldGeneration(round, phase);
            DotsRadial2DBootstrap twoDimensional = FindSingle<DotsRadial2DBootstrap>();
            Assert.That(twoDimensional.GetEntityId(),
                Is.EqualTo(m_BootstrapEntityId),
                $"round {round} {phase}: Scene Reloadが発生しました。");
            Assert.That(twoDimensional.isActiveAndEnabled, Is.True);
            Assert.That(twoDimensional.LastError, Is.Empty);
            Assert.That(twoDimensional.EntityCount, Is.EqualTo(5));

            Assert.That(CountEntities<DotsRadialGalleryExhibit>(currentWorld), Is.Zero,
                $"round {round} {phase}: 2D Sceneへ3D Entities Graphicsを混在させません。");
            Assert.That(CountEntities<DotsRadialExplicitRenderable>(currentWorld), Is.Zero,
                $"round {round} {phase}: 2D SceneへExplicit 3D Entityを混在させません。");
            Assert.That(CountEntities<DotsRadial2DRenderable>(currentWorld), Is.EqualTo(5),
                $"round {round} {phase}: Renderer2D Entityは現在のDefault Worldへ復元されます。");

            AssertSingleTwoDimensionalProviderEvaluation(round, phase, twoDimensional);
            AssertLoadedSampleScene(scenePath);
        }

        private static void AssertSingleThreeDimensionalProviderEvaluation(
            int round,
            string phase,
            DotsRadialBootstrap threeDimensional)
        {
            threeDimensional.ResetSharedCameraPacketRequirementDiagnostics();
            Omni.RadialGlobalRenderSystem.MarkDirty();
            Omni.RadialGlobalRenderSystem.TryGetViewportVeto(out _);

            Assert.That(threeDimensional.SharedCameraPacketRequirementQueryCount,
                Is.EqualTo(1),
                $"round {round} {phase}: 3D providerは一重登録である必要があります。");
            Assert.That(threeDimensional.LastRequirementIncludedGlobalShaderPacket, Is.True);
            Assert.That(threeDimensional.LastRequirementIncludedSceneViewContent,
                Is.EqualTo(HasSceneViewEligibleForSample(threeDimensional)),
                "3D展示を描けるScene Viewがあるときだけviewport contentを要求します。");
            Assert.That(threeDimensional.LastRequirementIncludedCameraRelativeData, Is.False);
        }

        private static void AssertSingleTwoDimensionalProviderEvaluation(
            int round,
            string phase,
            DotsRadial2DBootstrap twoDimensional)
        {
            twoDimensional.ResetSharedCameraPacketRequirementDiagnostics();
            Omni.RadialGlobalRenderSystem.MarkDirty();
            Omni.RadialGlobalRenderSystem.TryGetViewportVeto(out _);

            Assert.That(twoDimensional.SharedCameraPacketRequirementQueryCount,
                Is.EqualTo(1),
                $"round {round} {phase}: 2D providerは一重登録である必要があります。");
            Assert.That(twoDimensional.LastRequirementIncludedGlobalShaderPacket, Is.True);
            Assert.That(twoDimensional.LastRequirementIncludedSceneViewContent,
                Is.EqualTo(HasSceneViewEligibleForSample(twoDimensional)),
                "2D previewを描けるScene Viewがあるときだけviewport contentを要求します。");
            Assert.That(twoDimensional.LastRequirementIncludedCameraRelativeData, Is.False);
        }

        private static bool HasSceneViewEligibleForSample(Component owner)
        {
            if (owner == null || owner.gameObject.scene != SceneManager.GetActiveScene() ||
                UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is not
                    UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset pipeline ||
                pipeline.scriptableRenderer == null ||
                (owner is DotsRadial2DBootstrap &&
                 Shader.Find(
                     "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit") == null))
            {
                return false;
            }

            ulong ownerSceneMask = owner.gameObject.sceneCullingMask;
            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                Camera camera = sceneView != null ? sceneView.camera : null;
                if (camera == null || camera.cameraType != CameraType.SceneView ||
                    (camera.cullingMask & 1) == 0)
                {
                    continue;
                }

                ulong cameraSceneMask = camera.overrideSceneCullingMask;
                if (cameraSceneMask == 0UL || ownerSceneMask == 0UL ||
                    (cameraSceneMask & ownerSceneMask) != 0UL)
                {
                    return true;
                }
            }

            return false;
        }

        private World AssertNewWorldGeneration(int round, string phase)
        {
            World currentWorld = GetCreatedDefaultWorld(
                $"round {round} {phase}: Default World");
            Assert.That(object.ReferenceEquals(currentWorld, m_PreviousDefaultWorld), Is.False,
                $"round {round} {phase}: Default World世代を更新する必要があります。");
            m_PreviousDefaultWorld = currentWorld;
            return currentWorld;
        }

        private static World GetCreatedDefaultWorld(string message)
        {
            World world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null, message);
            Assert.That(world.IsCreated, Is.True, message);
            return world;
        }

        private static int CountEntities<T>(World world)
            where T : unmanaged, IComponentData
        {
            EntityQuery query = world.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<T>());
            try
            {
                return query.CalculateEntityCount();
            }
            finally
            {
                query.Dispose();
            }
        }

        private static T FindSingle<T>() where T : Component
        {
            T[] values = Object.FindObjectsByType<T>(FindObjectsInactive.Include);
            Assert.That(values, Has.Length.EqualTo(1));
            return values[0];
        }

        private static void OpenSampleScene(string scenePath)
        {
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath), Is.Not.Null);
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Assert.That(scene.IsValid() && scene.isLoaded, Is.True);
            AssertLoadedSampleScene(scenePath);
        }

        private static void AssertLoadedSampleScene(string scenePath)
        {
            Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
            Scene scene = SceneManager.GetActiveScene();
            Assert.That(scene.IsValid() && scene.isLoaded, Is.True);
            Assert.That(scene.path, Is.EqualTo(scenePath));
            Assert.That(scene.isDirty, Is.False);
        }
    }
}
