using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Galaxyへ一足飛びに進まず、最初に契約が崩れる段階を特定するScene群の構成契約です。
    /// </summary>
    [TestFixture]
    public sealed class OmniInteractionTestSceneContractTests
    {
        private const string Root = "Assets/_Project/Scenes/OmniInteractionStages/";
        private const int UnityBoundaryReferenceLayer = 30;

        [TestCase("S00_StandardPrimitive.unity", 1, 0, 0)]
        [TestCase("S01_LogicalNear.unity", 1, 1, 0)]
        [TestCase("S02_LogicalFarRadial.unity", 1, 1, 1)]
        [TestCase("S03_BoundaryComposition.unity", 3, 3, 2)]
        [TestCase("S04_CachedPopulation.unity", 65, 65, 1)]
        [TestCase("S05_GalaxyRepresentativeBrg.unity", 34, 34, 1)]
        public void StageScene_HasExpectedRendererLogicalAndCameraLayers(
            string fileName, int minimumRenderers, int minimumLogical, int radialCameras)
        {
            WithScene(fileName, scene =>
            {
                GameObject rig = Find(scene, "OmniInteractionTestRig");
                Assert.That(rig, Is.Not.Null);
                Assert.That(Find(scene, "Moon"), Is.Not.Null);
                Assert.That(
                    rig.GetComponentsInChildren<MeshRenderer>(true).Length,
                    Is.GreaterThanOrEqualTo(minimumRenderers));
                Assert.That(
                    rig.GetComponentsInChildren<LogicalTransform>(true).Length,
                    Is.GreaterThanOrEqualTo(minimumLogical));
                Assert.That(
                    rig.GetComponentsInChildren<RadialCamera>(true).Length,
                    Is.EqualTo(radialCameras));
                Assert.That(
                    rig.GetComponentsInChildren<MeshRenderer>(true)
                        .All(renderer => renderer.sharedMaterial != null),
                    Is.True, "全MeshRendererに明示的Materialが必要です。");
            });
        }

        /// <summary>
        /// S03は安全域専用検証へ分離し、それ以外の基礎段階は同じ実入力Focus GPU検証を
        /// 使う。後段だけを許可して前段のHit/Miss・輪郭・Fを未検証にしない契約です。
        /// </summary>
        [TestCase("S00_StandardPrimitive.unity")]
        [TestCase("S01_LogicalNear.unity")]
        [TestCase("S02_LogicalFarRadial.unity")]
        [TestCase("S04_CachedPopulation.unity")]
        [TestCase("S05_GalaxyRepresentativeBrg.unity")]
        public void FocusGpuVerifier_RequiredInteractionStageIsSupportedAndResolvesMoon(
            string fileName)
        {
            WithScene(fileName, scene =>
            {
                GameObject expectedMoon = Find(scene, "Moon");

                Assert.That(
                    InteractionStageFocusGpu.IsSupportedScene(scene),
                    Is.True,
                    $"{scene.name}を後段Sceneの結果で代替してはいけません。");
                Assert.That(
                    InteractionStageFocusGpu.ResolveVerificationTarget(scene),
                    Is.SameAs(expectedMoon),
                    $"{scene.name}の正規Moonを実入力検証対象にする必要があります。");
            });
        }

        [TestCase("S00_StandardPrimitive.unity", RadialSceneBatchBackendMode.Legacy)]
        [TestCase("S01_LogicalNear.unity", RadialSceneBatchBackendMode.Legacy)]
        [TestCase("S02_LogicalFarRadial.unity", RadialSceneBatchBackendMode.Legacy)]
        [TestCase("S04_CachedPopulation.unity", RadialSceneBatchBackendMode.Legacy)]
        [TestCase(
            "S05_GalaxyRepresentativeBrg.unity",
            RadialSceneBatchBackendMode.BatchRendererGroup)]
        public void FocusGpuVerifier_BackendIsIntroducedOnlyAtS05(
            string fileName,
            RadialSceneBatchBackendMode expected)
        {
            WithScene(fileName, scene =>
            {
                Assert.That(
                    InteractionStageFocusGpu.ResolveExpectedBackendForTesting(scene),
                    Is.EqualTo(expected));
            });
        }

        [Test]
        public void BoundaryStage_ContainsObjectsOnBothSidesAndInsideOutsideCameras()
        {
            WithScene("S03_BoundaryComposition.unity", scene =>
            {
                Assert.That(Find(scene, "ForegroundProbe"), Is.Not.Null);
                Assert.That(Find(scene, "Moon"), Is.Not.Null);
                Assert.That(Find(scene, "OutsideProbe"), Is.Not.Null);
                GameObject unityForeground = Find(scene, "UnityForegroundProbe");
                GameObject unityMoon = Find(scene, "UnityMoon");
                Assert.That(unityForeground, Is.Not.Null);
                Assert.That(unityMoon, Is.Not.Null);
                Assert.That(
                    unityForeground.layer,
                    Is.EqualTo(UnityBoundaryReferenceLayer));
                Assert.That(
                    unityMoon.layer,
                    Is.EqualTo(UnityBoundaryReferenceLayer));
                Assert.That(unityForeground.GetComponent<LogicalTransform>(), Is.Null);
                Assert.That(unityMoon.GetComponent<LogicalTransform>(), Is.Null);
                Assert.That(
                    unityForeground.GetComponentInParent<LogicalTransform>(), Is.Null);
                Assert.That(unityMoon.GetComponentInParent<LogicalTransform>(), Is.Null);
                Assert.That(unityForeground.transform.position, Is.EqualTo(
                    new Vector3(-2500.0f, 0.0f, 5000.0f)));
                Assert.That(unityMoon.transform.position, Is.EqualTo(
                    new Vector3(0.0f, 0.0f, 20000.0f)));
                Assert.That(Find(scene, "Main Camera"), Is.Not.Null);
                Assert.That(Find(scene, "Outside Camera"), Is.Not.Null);
            });
        }

        [Test]
        public void GalaxyRepresentativeStage_PreservesSelectionTargetHierarchy()
        {
            WithScene("S05_GalaxyRepresentativeBrg.unity", scene =>
            {
                GameObject rig = Find(scene, "OmniInteractionTestRig");
                Transform lineup = rig.transform.Find("Universe/Lineup");
                Assert.That(lineup, Is.Not.Null);
                string[] expected =
                {
                    "Moon", "Mercury", "Mars", "Venus", "Earth",
                    "Neptune", "Uranus", "Saturn", "Jupiter", "Sun",
                };
                foreach (string name in expected)
                {
                    Assert.That(lineup.Find(name), Is.Not.Null, name);
                }
            });
        }

        [Test]
        public void VerificationTarget_DuplicateMoonBeforeLineup_UsesExactAuthoringPath()
        {
            Scene scene = SceneManager.GetActiveScene();
            var decoyRoot = new GameObject("Decoy");
            var universe = new GameObject("Universe");
            try
            {
                var decoyMoon = new GameObject("Moon");
                decoyMoon.transform.SetParent(decoyRoot.transform, false);

                var lineup = new GameObject("Lineup");
                lineup.transform.SetParent(universe.transform, false);
                var expectedMoon = new GameObject("Moon");
                expectedMoon.transform.SetParent(lineup.transform, false);

                Assert.That(
                    InteractionStageFocusGpu.ResolveVerificationTarget(scene),
                    Is.SameAs(expectedMoon),
                    "同名Moonの列挙順ではなくUniverse/Lineup/Moonを選択する必要があります。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(decoyRoot);
                UnityEngine.Object.DestroyImmediate(universe);
            }
        }

        [Test]
        public void GalaxyInteractionVerifiers_UseSharedDeterministicFocusRotation()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string diagnostics = Path.Combine(
                projectRoot, "Assets", "Omni", "Editor", "Diagnostics");
            string focusSource = File.ReadAllText(Path.Combine(
                diagnostics, "InteractionStageFocusGpu.cs"));
            string wheelSource = File.ReadAllText(Path.Combine(
                diagnostics, "GalaxyWheelGpu.cs"));
            const string sharedRotation =
                "OmniSceneViewVerification.DeterministicTargetFocusRotation";

            StringAssert.Contains(sharedRotation, focusSource);
            StringAssert.Contains(sharedRotation, wheelSource);
        }

        [Test]
        public void BoundaryGpuVerifier_ContainsThreePlacementsAcrossAllDisplayPaths()
        {
            string[] expected =
            {
                "Unity.InsideBehind",
                "Unity.InsideFront",
                "Unity.OutsideBehind",
                "Legacy.InsideBehind",
                "Legacy.InsideFront",
                "Legacy.OutsideBehind",
                "Brg.InsideBehind",
                "Brg.InsideFront",
                "Brg.OutsideBehind",
            };

            CollectionAssert.AreEquivalent(
                expected,
                InteractionStageBoundaryGpu.GetCompositionScenarioIdsForTesting());
        }

        [Test]
        public void BoundaryGpuVerifier_FaceEdgeMaskRejectsTwoPixelSeparation()
        {
            const int width = 10;
            const int height = 10;
            var face = new bool[width * height];
            var alignedEdge = new bool[width * height];
            var shiftedEdge = new bool[width * height];
            for (int y = 2; y <= 6; y++)
            {
                for (int x = 2; x <= 6; x++)
                {
                    face[(y * width) + x] = true;
                    if (x == 2 || x == 6 || y == 2 || y == 6)
                    {
                        alignedEdge[(y * width) + x] = true;
                        if (x + 2 < width)
                        {
                            shiftedEdge[(y * width) + x + 2] = true;
                        }
                    }
                }
            }

            Assert.That(
                InteractionStageBoundaryGpu.TryMeasureFaceEdgeDistanceForTesting(
                    face,
                    alignedEdge,
                    width,
                    height,
                    InteractionStageBoundaryGpu.MaximumFaceEdgeDistancePixels,
                    out int alignedMaximum,
                    out int alignedBoundaryPixels),
                Is.True);
            Assert.That(alignedMaximum, Is.Zero);
            Assert.That(alignedBoundaryPixels, Is.GreaterThan(0));

            Assert.That(
                InteractionStageBoundaryGpu.TryMeasureFaceEdgeDistanceForTesting(
                    face,
                    shiftedEdge,
                    width,
                    height,
                    InteractionStageBoundaryGpu.MaximumFaceEdgeDistancePixels,
                    out int _,
                    out int _),
                Is.False);
        }

        private static void WithScene(string fileName, Action<Scene> assertion)
        {
            string path = Root + fileName;
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), Is.Not.Null, path);
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                assertion(scene);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static GameObject Find(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < transforms.Length; i++)
                {
                    if (transforms[i].name == name)
                    {
                        return transforms[i].gameObject;
                    }
                }
            }

            return null;
        }
    }
}
