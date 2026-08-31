using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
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

        [Test]
        public void BoundaryStage_ContainsObjectsOnBothSidesAndInsideOutsideCameras()
        {
            WithScene("S03_BoundaryComposition.unity", scene =>
            {
                Assert.That(Find(scene, "ForegroundProbe"), Is.Not.Null);
                Assert.That(Find(scene, "Moon"), Is.Not.Null);
                Assert.That(Find(scene, "OutsideProbe"), Is.Not.Null);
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
