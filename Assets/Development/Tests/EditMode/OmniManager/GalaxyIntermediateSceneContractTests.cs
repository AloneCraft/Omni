using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Core;
using Omni.BatchRendering;
using Omni.Editor.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// S05から実Galaxyまでの差分条件を一段ずつ追加する中間Scene契約を固定します。
    /// </summary>
    [TestFixture]
    public sealed class GalaxyIntermediateSceneContractTests
    {
        private RadialSceneBatchBackendMode m_PreviousBrgMode;

        [SetUp]
        public void DisableSceneBrgDuringAssetContractChecks()
        {
            // このFixtureはScene構造・Logical値だけを検証する。Scene加算のたびに
            // 4,000 RendererのBRG sidecarを再構築すると、実GPU検証ではない契約テストが
            // TestRunnerのScene遷移待ちへ変わるため、BRGをLegacyへ明示退避する。
            m_PreviousBrgMode = RadialBatchRendererRegistry.Mode;
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
        }

        [TearDown]
        public void RestoreSceneBrgAfterAssetContractChecks()
        {
            RadialSceneBatchRendererService.SetMode(m_PreviousBrgMode);
            RadialSceneBatchRendererService.ProcessPendingChanges();
        }
        private const string Directory =
            "Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes/GalaxyIntermediate";

        private static readonly StageExpectation[] Expectations =
        {
            new(
                "S06_ActualGalaxyAssets.unity",
                "Stage_06_ActualGalaxyAssets",
                requireDuplicateMoon: false,
                requireRing: false,
                requireGalaxySkybox: false,
                requireDirector: false,
                requireDirectorEnabled: false,
                requireGalaxyRoots: false),
            new(
                "S07_DuplicateNameIslands.unity",
                "Stage_07_DuplicateNameIslands",
                requireDuplicateMoon: true,
                requireRing: false,
                requireGalaxySkybox: false,
                requireDirector: false,
                requireDirectorEnabled: false,
                requireGalaxyRoots: false),
            new(
                "S08A_TransparentRingsOnly.unity",
                "Stage_08A_TransparentRingsOnly",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: false,
                requireDirector: false,
                requireDirectorEnabled: false,
                requireGalaxyRoots: false),
            new(
                "S08B_AmbientFlatBaseline.unity",
                "Stage_08B_AmbientFlatBaseline",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: false,
                requireDirector: false,
                requireDirectorEnabled: false,
                requireGalaxyRoots: false,
                requireFlatAmbient: true),
            new(
                "S08C_GalaxySkyboxMaterialFlat.unity",
                "Stage_08C_GalaxySkyboxMaterialFlat",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: true,
                requireDirector: false,
                requireDirectorEnabled: false,
                requireGalaxyRoots: false,
                requireFlatAmbient: true),
            new(
                "S08_TransparentRingAndSkybox.unity",
                "Stage_08_TransparentRingAndSkybox",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: true,
                requireDirector: false,
                requireDirectorEnabled: false,
                requireGalaxyRoots: false,
                requireFlatAmbient: true,
                requireGalaxyAmbientColor: true),
            new(
                "S09A_GalaxyLineupOnly.unity",
                "Stage_09A_GalaxyLineupOnly",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: true,
                requireDirector: true,
                requireDirectorEnabled: false,
                requireGalaxyRoots: true),
            new(
                "S09B_GalaxyAllIslands.unity",
                "Stage_09B_GalaxyAllIslands",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: true,
                requireDirector: true,
                requireDirectorEnabled: false,
                requireGalaxyRoots: true,
                allIslandsActive: true),
            new(
                "S09C_GalaxyCameraVolume.unity",
                "Stage_09C_GalaxyCameraVolume",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: true,
                requireDirector: true,
                requireDirectorEnabled: false,
                requireGalaxyRoots: true,
                allIslandsActive: true,
                cameraAndVolumeActive: true),
            new(
                "S09D_GalaxyCaptionCanvas.unity",
                "Stage_09D_GalaxyCaptionCanvas",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: true,
                requireDirector: true,
                requireDirectorEnabled: false,
                requireGalaxyRoots: true,
                allIslandsActive: true,
                cameraAndVolumeActive: true,
                captionActive: true),
            new(
                "S09_GalaxyHierarchyDirectorDisabled.unity",
                "Stage_09_GalaxyHierarchyDirectorDisabled",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: true,
                requireDirector: true,
                requireDirectorEnabled: false,
                requireGalaxyRoots: true,
                allIslandsActive: true,
                cameraAndVolumeActive: true,
                captionActive: true,
                audioActive: true,
                directorRootActive: true),
            new(
                "S10_GalaxyCloneDirectorEnabled.unity",
                "Stage_10_GalaxyCloneDirectorEnabled",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: true,
                requireDirector: true,
                requireDirectorEnabled: true,
                requireGalaxyRoots: true,
                allIslandsActive: true,
                cameraAndVolumeActive: true,
                captionActive: true,
                audioActive: true,
                directorRootActive: true),
            new(
                "S10A_GalaxyDirectorCaptionNeverActivated.unity",
                "Stage_10A_GalaxyDirectorCaptionNeverActivated",
                requireDuplicateMoon: true,
                requireRing: true,
                requireGalaxySkybox: true,
                requireDirector: true,
                requireDirectorEnabled: true,
                requireGalaxyRoots: true,
                allIslandsActive: true,
                cameraAndVolumeActive: true,
                captionActive: false,
                audioActive: true,
                directorRootActive: true),
        };

        [Test]
        public void IntermediateScenes_ProgressFromS05ToGalaxy_OneConditionAtATime()
        {
            var sceneScope = new IsolatedSceneScope();

            try
            {
                int previousCumulativeRendererCount = -1;
                for (int index = 0; index < Expectations.Length; index++)
                {
                    StageExpectation expectation = Expectations[index];
                    string path = Directory + "/" + expectation.FileName;
                    Assert.That(
                        AssetDatabase.LoadAssetAtPath<SceneAsset>(path),
                        Is.Not.Null,
                        "中間Sceneが未生成です: " + path);

                    Scene scene = sceneScope.Open(path);
                    Assert.That(
                        InteractionStageFocusGpu.IsSupportedScene(scene),
                        Is.True,
                        "実入力検証器が中間Sceneを拒否してはいけません: " + path);
                    int rendererCount = AssertStage(scene, expectation);
                    if (string.Equals(
                            expectation.FileName,
                            "S08_TransparentRingAndSkybox.unity",
                            StringComparison.Ordinal))
                    {
                        Assert.That(
                            FindRoot(scene, "Key Light"),
                            Is.Not.Null,
                            "累積S08はS08Y/S08Zで追加したGalaxy Key Lightを保持する必要があります。");
                    }
                    if (index <= 5)
                    {
                        Assert.That(
                            rendererCount,
                            Is.GreaterThanOrEqualTo(previousCumulativeRendererCount),
                            "S06〜S08は累積SceneなのでRenderer数を減らしてはいけません。");
                        previousCumulativeRendererCount = rendererCount;
                    }
                }

                string coupledPath =
                    Directory + "/S08X_GalaxySkyboxAmbientCoupled.unity";
                Assert.That(
                    AssetDatabase.LoadAssetAtPath<SceneAsset>(coupledPath),
                    Is.Not.Null,
                    "Skybox/Ambient結合比較Sceneが未生成です。");
                Scene coupled = sceneScope.Open(coupledPath);
                Assert.That(
                    InteractionStageFocusGpu.IsSupportedScene(coupled),
                    Is.True);
                AssertStage(coupled, new StageExpectation(
                    "S08X_GalaxySkyboxAmbientCoupled.unity",
                    "Stage_08X_GalaxySkyboxAmbientCoupled",
                    requireDuplicateMoon: true,
                    requireRing: true,
                    requireGalaxySkybox: true,
                    requireDirector: false,
                    requireDirectorEnabled: false,
                    requireGalaxyRoots: false));

                string keyLightPath = Directory + "/S08Y_GalaxyKeyLightFlat.unity";
                Scene keyLight = sceneScope.Open(keyLightPath);
                Assert.That(FindRoot(keyLight, "Key Light"), Is.Not.Null);
                AssertStage(keyLight, new StageExpectation(
                    "S08Y_GalaxyKeyLightFlat.unity",
                    "Stage_08Y_GalaxyKeyLightFlat",
                    requireDuplicateMoon: true,
                    requireRing: true,
                    requireGalaxySkybox: false,
                    requireDirector: false,
                    requireDirectorEnabled: false,
                    requireGalaxyRoots: false,
                    requireFlatAmbient: true));

                string keyLightSkyboxPath =
                    Directory + "/S08Z_GalaxyKeyLightSkyboxFlat.unity";
                Scene keyLightSkybox = sceneScope.Open(keyLightSkyboxPath);
                Assert.That(FindRoot(keyLightSkybox, "Key Light"), Is.Not.Null);
                AssertStage(keyLightSkybox, new StageExpectation(
                    "S08Z_GalaxyKeyLightSkyboxFlat.unity",
                    "Stage_08Z_GalaxyKeyLightSkyboxFlat",
                    requireDuplicateMoon: true,
                    requireRing: true,
                    requireGalaxySkybox: true,
                    requireDirector: false,
                    requireDirectorEnabled: false,
                    requireGalaxyRoots: false,
                    requireFlatAmbient: true));
            }
            finally
            {
                sceneScope.Dispose();
            }
        }

        /// <summary>
        /// Exact Lineup比較Sceneは、実Lineup subtree以外のPair/Distance islandを
        /// 同時Activeにしてはいけません。重複Moonを混ぜるとLineup差分の二分になりません。
        /// </summary>
        [Test]
        public void ExactLineupScene_OnlyLineupIslandIsActive()
        {
            var sceneScope = new IsolatedSceneScope();

            try
            {
                string path = Directory + "/S08D_ExactGalaxyLineup.unity";
                Scene scene = sceneScope.Open(path);
                Transform universe = FindTransformInScene(scene, "Universe");
                Assert.That(universe, Is.Not.Null, "S08DのUniverseがありません。");
                Assert.That(universe.childCount, Is.GreaterThan(1));
                for (int index = 0; index < universe.childCount; index++)
                {
                    Transform island = universe.GetChild(index);
                    bool expectedActive = string.Equals(
                        island.name, "Lineup", StringComparison.Ordinal);
                    Assert.That(
                        island.gameObject.activeSelf,
                        Is.EqualTo(expectedActive),
                        "S08DへLineup以外の条件が混入しています: " + island.name);
                }
            }
            finally
            {
                sceneScope.Dispose();
            }
        }

        /// <summary>
        /// Exact Moonと残りLineupを内側/外側の半集合へ分けたSceneを恒久回帰資産として保持します。
        /// </summary>
        [Test]
        public void ExactMoonCombinationHalves_ExistAndOnlyLineupIslandIsActive()
        {
            string[] files =
            {
                "S08K_ExactMoonInnerHalf.unity",
                "S08L_ExactMoonOuterHalf.unity",
                "S08M_ExactMoonMercuryMars.unity",
                "S08N_ExactMoonVenusEarth.unity",
                "S08O_ExactMoonMercury.unity",
                "S08P_ExactMoonMars.unity",
                "S08Q_ExactMercurySpatialMarsRendering.unity",
                "S08R_SyntheticMercurySpatialExactRendering.unity",
                "S08S_ExactMercuryPoseWithCollider.unity",
                "S08T_SyntheticMercuryPoseWithoutCollider.unity",
                "S08U_ExactMercuryPosition.unity",
                "S08V_ExactMercuryRotationScale.unity",
                "S08W_ExactMercuryPositionRotation.unity",
                "S08X1_ExactMercuryPositionScale.unity",
                "S08Y1_LogicalExactNativeSynthetic.unity",
                "S08Z1_LogicalSyntheticNativeExact.unity",
            };
            var sceneScope = new IsolatedSceneScope();

            try
            {
                foreach (string file in files)
                {
                    string path = Directory + "/" + file;
                    Assert.That(
                        AssetDatabase.LoadAssetAtPath<SceneAsset>(path),
                        Is.Not.Null,
                        "Lineup二分Sceneが未生成です: " + path);
                    Scene scene = sceneScope.Open(path);
                    Assert.That(InteractionStageFocusGpu.IsSupportedScene(scene), Is.True);
                    Transform universe = FindTransformInScene(scene, "Universe");
                    Assert.That(universe, Is.Not.Null);
                    for (int index = 0; index < universe.childCount; index++)
                    {
                        Transform island = universe.GetChild(index);
                        Assert.That(
                            island.gameObject.activeSelf,
                            Is.EqualTo(string.Equals(
                                island.name, "Lineup", StringComparison.Ordinal)),
                            file + "へLineup以外の条件が混入しています: " + island.name);
                    }
                    Assert.That(
                        universe.Find("Lineup/Moon"),
                        Is.Not.Null,
                        file + "に検証対象Moonがありません。");
                }
            }
            finally
            {
                sceneScope.Dispose();
            }
        }

        [Test]
        public void MercuryComponentMixScenes_SplitSpatialAndRenderingConditions()
        {
            string qPath = Directory + "/S08Q_ExactMercurySpatialMarsRendering.unity";
            string rPath = Directory + "/S08R_SyntheticMercurySpatialExactRendering.unity";
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(qPath), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(rPath), Is.Not.Null);

            var sceneScope = new IsolatedSceneScope();
            try
            {
                Scene q = sceneScope.Open(qPath);
                Transform qMercury = FindTransformInScene(q, "Mercury");
                Assert.That(qMercury, Is.Not.Null);
                Assert.That(
                    AssetDatabase.GetAssetPath(
                        qMercury.GetComponent<MeshRenderer>().sharedMaterial),
                    Does.EndWith("/GalaxyMars.mat"));
                Assert.That(qMercury.GetComponents<Collider>(), Is.Empty);
                Omni.Logical.Transform qPose = qMercury.GetComponent<Omni.Logical.Transform>();

                string galaxyPath = Directory + "/S08S_ExactMercuryPoseWithCollider.unity";
                Scene galaxy = SceneManager.GetSceneByPath(galaxyPath);
                bool ownsGalaxy = !galaxy.IsValid() || !galaxy.isLoaded;
                if (ownsGalaxy)
                {
                    galaxy = EditorSceneManager.OpenScene(
                        galaxyPath, OpenSceneMode.Additive);
                }

                Omni.Logical.Vector3 exactPosition;
                Omni.Logical.Quaternion exactRotation;
                Omni.Logical.Vector3 exactScale;
                Vector3 exactNativePosition;
                Vector3 exactNativeScale;
                try
                {
                    Transform exactMercury = FindTransformInScene(galaxy, "Mercury");
                    Assert.That(exactMercury, Is.Not.Null);
                    Omni.Logical.Transform exact =
                        exactMercury.GetComponent<Omni.Logical.Transform>();
                    exactPosition = exact.LocalPosition;
                    exactRotation = exact.LocalRotation;
                    exactScale = exact.LocalScale;
                    exactNativePosition = exactMercury.localPosition;
                    exactNativeScale = exactMercury.localScale;
                    Assert.That(qPose.LocalPosition, Is.EqualTo(exactPosition));
                    Assert.That(qPose.LocalRotation, Is.EqualTo(exactRotation));
                    Assert.That(qPose.LocalScale, Is.EqualTo(exactScale));
                }
                finally
                {
                    if (ownsGalaxy && galaxy.IsValid() && galaxy.isLoaded)
                    {
                        EditorSceneManager.CloseScene(galaxy, removeScene: true);
                    }
                }

                Scene r = sceneScope.Open(rPath);
                Transform rMercury = FindTransformInScene(r, "Mercury");
                Assert.That(rMercury, Is.Not.Null);
                Assert.That(
                    AssetDatabase.GetAssetPath(
                        rMercury.GetComponent<MeshRenderer>().sharedMaterial),
                    Does.EndWith("/GalaxyMercury.mat"));
                Assert.That(rMercury.GetComponents<Collider>(), Is.Not.Empty);
                Omni.Logical.Transform rPose = rMercury.GetComponent<Omni.Logical.Transform>();
                Omni.Logical.Vector3 syntheticPosition = rPose.LocalPosition;
                Omni.Logical.Quaternion syntheticRotation = rPose.LocalRotation;
                Omni.Logical.Vector3 syntheticScale = rPose.LocalScale;
                Vector3 syntheticNativePosition = rMercury.localPosition;
                Vector3 syntheticNativeScale = rMercury.localScale;

                Scene s = sceneScope.Open(
                    Directory + "/S08S_ExactMercuryPoseWithCollider.unity");
                Transform sMercury = FindTransformInScene(s, "Mercury");
                Assert.That(sMercury, Is.Not.Null);
                Assert.That(
                    AssetDatabase.GetAssetPath(
                        sMercury.GetComponent<MeshRenderer>().sharedMaterial),
                    Does.EndWith("/GalaxyMars.mat"));
                Assert.That(sMercury.GetComponents<Collider>(), Is.Not.Empty);

                Scene t = sceneScope.Open(
                    Directory + "/S08T_SyntheticMercuryPoseWithoutCollider.unity");
                Transform tMercury = FindTransformInScene(t, "Mercury");
                Assert.That(tMercury, Is.Not.Null);
                Assert.That(
                    AssetDatabase.GetAssetPath(
                        tMercury.GetComponent<MeshRenderer>().sharedMaterial),
                    Does.EndWith("/GalaxyMars.mat"));
                Assert.That(tMercury.GetComponents<Collider>(), Is.Empty);

                Scene u = sceneScope.Open(
                    Directory + "/S08U_ExactMercuryPosition.unity");
                Transform uMercury = FindTransformInScene(u, "Mercury");
                Omni.Logical.Transform uPose = uMercury.GetComponent<Omni.Logical.Transform>();
                Assert.That(uPose.LocalPosition, Is.EqualTo(exactPosition));
                Assert.That(uPose.LocalRotation, Is.EqualTo(syntheticRotation));
                Assert.That(uPose.LocalScale, Is.EqualTo(syntheticScale));
                Assert.That(uMercury.GetComponents<Collider>(), Is.Not.Empty);

                Scene v = sceneScope.Open(
                    Directory + "/S08V_ExactMercuryRotationScale.unity");
                Transform vMercury = FindTransformInScene(v, "Mercury");
                Omni.Logical.Transform vPose = vMercury.GetComponent<Omni.Logical.Transform>();
                Assert.That(vPose.LocalPosition, Is.EqualTo(syntheticPosition));
                Assert.That(vPose.LocalRotation, Is.EqualTo(exactRotation));
                Assert.That(vPose.LocalScale, Is.EqualTo(exactScale));
                Assert.That(vMercury.GetComponents<Collider>(), Is.Not.Empty);

                Scene w = sceneScope.Open(
                    Directory + "/S08W_ExactMercuryPositionRotation.unity");
                Transform wMercury = FindTransformInScene(w, "Mercury");
                Omni.Logical.Transform wPose = wMercury.GetComponent<Omni.Logical.Transform>();
                Assert.That(wPose.LocalPosition, Is.EqualTo(exactPosition));
                Assert.That(wPose.LocalRotation, Is.EqualTo(exactRotation));
                Assert.That(wPose.LocalScale, Is.EqualTo(syntheticScale));
                Assert.That(wMercury.GetComponents<Collider>(), Is.Not.Empty);

                Scene x1 = sceneScope.Open(
                    Directory + "/S08X1_ExactMercuryPositionScale.unity");
                Transform x1Mercury = FindTransformInScene(x1, "Mercury");
                Omni.Logical.Transform x1Pose = x1Mercury.GetComponent<Omni.Logical.Transform>();
                Assert.That(x1Pose.LocalPosition, Is.EqualTo(exactPosition));
                Assert.That(x1Pose.LocalRotation, Is.EqualTo(syntheticRotation));
                Assert.That(x1Pose.LocalScale, Is.EqualTo(exactScale));
                Assert.That(x1Mercury.GetComponents<Collider>(), Is.Not.Empty);

                Scene y1 = sceneScope.Open(
                    Directory + "/S08Y1_LogicalExactNativeSynthetic.unity");
                Transform y1Mercury = FindTransformInScene(y1, "Mercury");
                Omni.Logical.Transform y1Pose = y1Mercury.GetComponent<Omni.Logical.Transform>();
                Assert.That(y1Pose.enabled, Is.False);
                Assert.That(y1Pose.LocalPosition, Is.EqualTo(exactPosition));
                Assert.That(y1Pose.LocalScale, Is.EqualTo(exactScale));
                Assert.That(y1Mercury.localPosition, Is.EqualTo(syntheticNativePosition));
                Assert.That(y1Mercury.localScale, Is.EqualTo(syntheticNativeScale));

                Scene z1 = sceneScope.Open(
                    Directory + "/S08Z1_LogicalSyntheticNativeExact.unity");
                Transform z1Mercury = FindTransformInScene(z1, "Mercury");
                Omni.Logical.Transform z1Pose = z1Mercury.GetComponent<Omni.Logical.Transform>();
                Assert.That(z1Pose.enabled, Is.False);
                Assert.That(z1Pose.LocalPosition, Is.EqualTo(syntheticPosition));
                Assert.That(z1Pose.LocalScale, Is.EqualTo(syntheticScale));
                Assert.That(z1Mercury.localPosition, Is.EqualTo(exactNativePosition));
                Assert.That(z1Mercury.localScale, Is.EqualTo(exactNativeScale));
            }
            finally
            {
                sceneScope.Dispose();
            }
        }

        private static int AssertStage(Scene scene, StageExpectation expectation)
        {
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            bool markerFound = false;
            bool ringFound = false;
            MonoBehaviour director = null;
            int rendererCount = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int index = 0; index < roots.Length; index++)
            {
                GameObject root = roots[index];
                rendererCount += root
                    .GetComponentsInChildren<MeshRenderer>(true).Length;
                Transform[] transforms = root
                    .GetComponentsInChildren<Transform>(true);
                for (int child = 0; child < transforms.Length; child++)
                {
                    Transform value = transforms[child];
                    markerFound |= string.Equals(
                        value.name, expectation.MarkerName, StringComparison.Ordinal);
                    ringFound |= string.Equals(value.name, "Ring", StringComparison.Ordinal);
                    names.TryGetValue(value.name, out int count);
                    names[value.name] = count + 1;
                    MonoBehaviour[] behaviours = value.GetComponents<MonoBehaviour>();
                    for (int behaviourIndex = 0;
                         behaviourIndex < behaviours.Length;
                         behaviourIndex++)
                    {
                        MonoBehaviour behaviour = behaviours[behaviourIndex];
                        if (behaviour != null && string.Equals(
                                behaviour.GetType().Name,
                                "GalaxyDirector",
                                StringComparison.Ordinal))
                        {
                            director = behaviour;
                        }
                    }
                }
            }

            Assert.That(rendererCount, Is.GreaterThanOrEqualTo(10));

            Assert.That(markerFound, Is.True, expectation.MarkerName);
            Assert.That(names.TryGetValue("Moon", out int moonCount), Is.True);
            Assert.That(
                moonCount > 1,
                Is.EqualTo(expectation.RequireDuplicateMoon),
                "重複名条件が段階定義と一致しません。");
            Assert.That(ringFound, Is.EqualTo(expectation.RequireRing));
            bool hasGalaxySkybox = string.Equals(
                AssetDatabase.GetAssetPath(RenderSettings.skybox),
                "Assets/Development/Tests/LegacyScenarios/Galaxy/Materials/GalaxyStars.mat",
                StringComparison.Ordinal);
            Assert.That(
                hasGalaxySkybox,
                Is.EqualTo(expectation.RequireGalaxySkybox),
                "Galaxy skybox条件が段階定義と一致しません。");
            bool expectedFlatAmbient =
                expectation.RequireFlatAmbient || expectation.RequireGalaxyRoots;
            Assert.That(
                RenderSettings.ambientMode == AmbientMode.Flat,
                Is.EqualTo(expectedFlatAmbient),
                "AmbientMode条件が段階定義と一致しません。");
            Color ambient = RenderSettings.ambientLight;
            bool hasGalaxyAmbientColor =
                Mathf.Abs(ambient.r - 0.016f) <= 0.00001f &&
                Mathf.Abs(ambient.g - 0.018f) <= 0.00001f &&
                Mathf.Abs(ambient.b - 0.028f) <= 0.00001f;
            bool expectedGalaxyAmbientColor =
                expectation.RequireGalaxyAmbientColor || expectation.RequireGalaxyRoots;
            Assert.That(
                hasGalaxyAmbientColor,
                Is.EqualTo(expectedGalaxyAmbientColor),
                "AmbientLight条件が段階定義と一致しません。");
            Assert.That(director != null, Is.EqualTo(expectation.RequireDirector));
            if (director != null)
            {
                Assert.That(
                    director.enabled,
                    Is.EqualTo(expectation.RequireDirectorEnabled));
            }
            if (expectation.RequireGalaxyRoots)
            {
                AssertGalaxyRootState(scene, expectation);
            }
            return rendererCount;
        }

        private static void AssertGalaxyRootState(
            Scene scene, StageExpectation expectation)
        {
            Transform universe = FindRoot(scene, "Universe").transform;
            Assert.That(universe.childCount, Is.GreaterThan(1));
            for (int index = 0; index < universe.childCount; index++)
            {
                Transform island = universe.GetChild(index);
                bool expectedActive = expectation.AllIslandsActive ||
                    string.Equals(island.name, "Lineup", StringComparison.Ordinal);
                Assert.That(
                    island.gameObject.activeSelf,
                    Is.EqualTo(expectedActive),
                    "Island Active条件が段階定義と一致しません: " + island.name);
            }

            Assert.That(FindRoot(scene, "Global Volume").activeSelf,
                Is.EqualTo(expectation.CameraAndVolumeActive));
            Assert.That(FindRoot(scene, "Main Camera").activeSelf,
                Is.EqualTo(expectation.CameraAndVolumeActive));
            Assert.That(FindRoot(scene, "Caption Canvas").activeSelf,
                Is.EqualTo(expectation.CaptionActive));
            Assert.That(FindRoot(scene, "Galaxy Audio").activeSelf,
                Is.EqualTo(expectation.AudioActive));
            Assert.That(FindRoot(scene, "Galaxy Director").activeSelf,
                Is.EqualTo(expectation.DirectorRootActive));
        }

        private static GameObject FindRoot(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (string.Equals(root.name, name, StringComparison.Ordinal))
                {
                    return root;
                }
            }
            Assert.Fail("Galaxy rootがありません: " + name);
            return null;
        }

        private static Transform FindTransformInScene(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
                for (int index = 0; index < transforms.Length; index++)
                {
                    if (string.Equals(transforms[index].name, name, StringComparison.Ordinal))
                    {
                        return transforms[index];
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// ユーザーが開いているSceneを保存・破棄せず、検証Sceneだけを加算で差し替えます。
        /// </summary>
        private sealed class IsolatedSceneScope : IDisposable
        {
            private readonly Scene m_OriginalActiveScene =
                SceneManager.GetActiveScene();
            private Scene m_CurrentStage;

            internal Scene Open(string path)
            {
                CloseCurrent();
                m_CurrentStage = EditorSceneManager.OpenScene(
                    path, OpenSceneMode.Additive);
                Assert.That(
                    SceneManager.SetActiveScene(m_CurrentStage),
                    Is.True,
                    "検証SceneをActiveにできません: " + path);
                return m_CurrentStage;
            }

            public void Dispose()
            {
                CloseCurrent();
                RestoreOriginalActiveScene();
            }

            private void CloseCurrent()
            {
                if (!m_CurrentStage.IsValid() || !m_CurrentStage.isLoaded)
                {
                    return;
                }

                RestoreOriginalActiveScene();
                EditorSceneManager.CloseScene(m_CurrentStage, removeScene: true);
                m_CurrentStage = default;
            }

            private void RestoreOriginalActiveScene()
            {
                if (m_OriginalActiveScene.IsValid() &&
                    m_OriginalActiveScene.isLoaded)
                {
                    SceneManager.SetActiveScene(m_OriginalActiveScene);
                }
            }
        }

        private readonly struct StageExpectation
        {
            internal StageExpectation(
                string fileName,
                string markerName,
                bool requireDuplicateMoon,
                bool requireRing,
                bool requireGalaxySkybox,
                bool requireDirector,
                bool requireDirectorEnabled,
                bool requireGalaxyRoots,
                bool requireFlatAmbient = false,
                bool requireGalaxyAmbientColor = false,
                bool allIslandsActive = false,
                bool cameraAndVolumeActive = false,
                bool captionActive = false,
                bool audioActive = false,
                bool directorRootActive = false)
            {
                FileName = fileName;
                MarkerName = markerName;
                RequireDuplicateMoon = requireDuplicateMoon;
                RequireRing = requireRing;
                RequireGalaxySkybox = requireGalaxySkybox;
                RequireDirector = requireDirector;
                RequireDirectorEnabled = requireDirectorEnabled;
                RequireGalaxyRoots = requireGalaxyRoots;
                RequireFlatAmbient = requireFlatAmbient;
                RequireGalaxyAmbientColor = requireGalaxyAmbientColor;
                AllIslandsActive = allIslandsActive;
                CameraAndVolumeActive = cameraAndVolumeActive;
                CaptionActive = captionActive;
                AudioActive = audioActive;
                DirectorRootActive = directorRootActive;
            }

            internal string FileName { get; }
            internal string MarkerName { get; }
            internal bool RequireDuplicateMoon { get; }
            internal bool RequireRing { get; }
            internal bool RequireGalaxySkybox { get; }
            internal bool RequireDirector { get; }
            internal bool RequireDirectorEnabled { get; }
            internal bool RequireGalaxyRoots { get; }
            internal bool RequireFlatAmbient { get; }
            internal bool RequireGalaxyAmbientColor { get; }
            internal bool AllIslandsActive { get; }
            internal bool CameraAndVolumeActive { get; }
            internal bool CaptionActive { get; }
            internal bool AudioActive { get; }
            internal bool DirectorRootActive { get; }
        }
    }
}
