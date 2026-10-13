using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.Overlay;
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
        private const string Root = "Assets/Omni/Development/Tests/Fixtures/OmniInteractionStages/Scenes/";
        [TestCase("S00_StandardPrimitive.unity", 1, 0, 0)]
        [TestCase("S01_LogicalNear.unity", 1, 1, 0)]
        [TestCase("S02_LogicalFarRadial.unity", 1, 1, 1)]
        [TestCase("S03_BoundaryComposition.unity", 3, 3, 2)]
        [TestCase("S04_CachedPopulation.unity", 65, 65, 1)]
        [TestCase("S05_GalaxyRepresentativeBrg.unity", 34, 34, 1)]
        public void StageScene_HasExpectedRendererAndCameraLayers(
            string fileName, int minimumRenderers, int minimum, int radialCameras)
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
                    rig.GetComponentsInChildren<Omni.Logical.Transform>(true).Length,
                    Is.GreaterThanOrEqualTo(minimum));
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
                    Is.EqualTo(InteractionStageBoundaryLayers.UnityForeground));
                Assert.That(
                    unityMoon.layer,
                    Is.EqualTo(InteractionStageBoundaryLayers.UnityMoon));
                Assert.That(
                    Find(scene, "ForegroundProbe").layer,
                    Is.EqualTo(InteractionStageBoundaryLayers.RadialForeground));
                Assert.That(
                    Find(scene, "Moon").layer,
                    Is.EqualTo(InteractionStageBoundaryLayers.RadialMoon));
                Assert.That(
                    Find(scene, "OutsideProbe").layer,
                    Is.EqualTo(InteractionStageBoundaryLayers.RadialOutside));
                Assert.That(unityForeground.GetComponent<Omni.Logical.Transform>(), Is.Null);
                Assert.That(unityMoon.GetComponent<Omni.Logical.Transform>(), Is.Null);
                Assert.That(
                    unityForeground.GetComponentInParent<Omni.Logical.Transform>(), Is.Null);
                Assert.That(unityMoon.GetComponentInParent<Omni.Logical.Transform>(), Is.Null);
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
                projectRoot, "Assets", "Omni", "Core", "Editor", "Diagnostics");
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
        public void FocusGpuVerifier_RequiresThreePhysicalFocusInputsAndTenRepaintStability()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni", "Core", "Editor",
                "Diagnostics",
                "InteractionStageFocusGpu.cs"));

            StringAssert.Contains("SendThirdFocus", source);
            StringAssert.Contains("VerifyThirdFocus", source);
            StringAssert.Contains("PostFocusStabilityUpdates = 10", source);
            StringAssert.Contains("thirdFocusOsInput=", source);
            StringAssert.Contains("thirdFarReturn=", source);
            StringAssert.Contains("VerifyReselect", source);
        }

        [Test]
        public void FocusGpuVerifier_FarReturnToleranceAcceptsSubNanometreButRejectsLargerDrift()
        {
            Omni.Logical.Scalar halfNanometre = Omni.Logical.ScalarField.FromString("0.0000000005");
            Omni.Logical.Scalar overNanometre = Omni.Logical.ScalarField.FromString("0.0000000011");
            var within = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                halfNanometre, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero));
            var beyond = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                overNanometre, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero));

            Assert.That(
                InteractionStageFocusGpu.IsFarReturnWithinToleranceForTesting(
                    Omni.Logical.Position3.Zero,
                    within,
                    Omni.Logical.Scalar.Zero,
                    halfNanometre,
                    out Omni.Logical.Scalar _,
                    out Omni.Logical.Scalar _),
                Is.True);
            Assert.That(
                InteractionStageFocusGpu.IsFarReturnWithinToleranceForTesting(
                    Omni.Logical.Position3.Zero,
                    beyond,
                    Omni.Logical.Scalar.Zero,
                    Omni.Logical.Scalar.Zero,
                    out Omni.Logical.Scalar _,
                    out Omni.Logical.Scalar _),
                Is.False);
        }

        [Test]
        public void FocusGpuVerifier_S02RejectsFragmentedStageColorCoverage()
        {
            var mask = Enumerable.Repeat((byte)1, 100).ToArray();
            var continuous = Enumerable.Repeat(
                    new Color32(180, 20, 210, 255),
                    100)
                .ToArray();
            var fragmented = continuous.ToArray();
            for (int index = 0; index < 28; index++)
            {
                fragmented[index] = new Color32(40, 40, 40, 255);
            }

            Assert.That(
                InteractionStageFocusGpu.HasS02StageColorCoverageForTesting(
                    continuous,
                    mask,
                    out int continuousColorPixels,
                    out int continuousTargetPixels),
                Is.True);
            Assert.That(continuousColorPixels, Is.EqualTo(100));
            Assert.That(continuousTargetPixels, Is.EqualTo(100));

            Assert.That(
                InteractionStageFocusGpu.HasS02StageColorCoverageForTesting(
                    fragmented,
                    mask,
                    out int fragmentedColorPixels,
                    out int fragmentedTargetPixels),
                Is.False,
                "旧S02画像と同等の28% fragment欠落を合格にしてはいけません。");
            Assert.That(fragmentedColorPixels, Is.EqualTo(72));
            Assert.That(fragmentedTargetPixels, Is.EqualTo(100));
        }

        [Test]
        public void GizmoGpuVerifier_RequiresPhysicalBidirectionalMoveRotateScaleAndGpuEvidence()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni", "Core", "Editor",
                "Diagnostics",
                "InteractionStageGizmoGpu.cs"));

            StringAssert.Contains("MoveForward", source);
            StringAssert.Contains("MoveReverse", source);
            StringAssert.Contains("RotateForward", source);
            StringAssert.Contains("RotateReverse", source);
            StringAssert.Contains("ScaleForward", source);
            StringAssert.Contains("ScaleReverse", source);
            StringAssert.Contains("RequestLeftDrag", source);
            StringAssert.Contains("RequestSceneViewCapture", source);
            StringAssert.Contains("OmniSceneViewCapture.Begin", source);
            StringAssert.Contains("PostGestureStabilityUpdates = 10", source);
            StringAssert.Contains("GUIUtility.hotControl", source);
            StringAssert.Contains("RadialSceneBatchRendererService.IsActive", source);
            StringAssert.Contains("TryGetResidentDiagnostics", source);
            StringAssert.Contains("dependencyContainsResident", source);
            StringAssert.Contains("state.GridShowPlaneXZ = false", source);
            StringAssert.Contains("state.GridShowPlaneXY = false", source);
            StringAssert.Contains("state.GridShowPlaneYZ = false", source);
            StringAssert.Contains("passed != eligible", source);
        }

        [Test]
        public void RadialGizmoLayout_PositionHandleUsesUnityVisualArrowExtentOnlyForMove()
        {
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.GetAxisVisualExtentFactorForTesting(Tool.Move),
                Is.EqualTo(1.15f));
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.GetAxisVisualExtentFactorForTesting(
                    Tool.Transform),
                Is.EqualTo(1.15f));
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.GetAxisVisualExtentFactorForTesting(Tool.Scale),
                Is.EqualTo(1.0f));
            Assert.That(
                Omni.Logical.LinearReferenceMeshRenderer.GetAxisVisualExtentFactorForTesting(Tool.Rotate),
                Is.EqualTo(1.0f));
        }

        [Test]
        public void GizmoGpuVerifier_AxisColourRejectsTargetMagentaButAcceptsHandleRed()
        {
            Assert.That(
                InteractionStageGizmoGpu.IsAxisColourForTesting(
                    new Color32(255, 20, 184, 255), 0),
                Is.False,
                "S05の対象色をX軸として誤検出してはいけません。");
            Assert.That(
                InteractionStageGizmoGpu.IsAxisColourForTesting(
                    new Color32(220, 55, 30, 255), 0),
                Is.True);
        }

        [Test]
        public void GizmoGpuVerifier_InfiniteReferenceAxisIsNotUsedAsHandleExtent()
        {
            const int width = 100;
            const int height = 100;
            var pixels = new Color32[width * height];
            var pivot = new Vector2(10.0f, 50.0f);
            var tip = new Vector2(50.0f, 50.0f);
            Color32 blue = new(20, 45, 230, 255);

            for (int x = 10; x <= 50; x++)
            {
                pixels[(height - 1 - 50) * width + x] = blue;
            }
            Assert.That(
                InteractionStageGizmoGpu.HasAxisColourBeyondExpectedTipForTesting(
                    pixels, width, height, pivot, tip, 2),
                Is.False);

            for (int x = 51; x <= 62; x++)
            {
                pixels[(height - 1 - 50) * width + x] = blue;
            }
            Assert.That(
                InteractionStageGizmoGpu.HasAxisColourBeyondExpectedTipForTesting(
                    pixels, width, height, pivot, tip, 2),
                Is.True,
                "期待終端より先まで続く座標基準線をギズモ先端として採用してはいけません。");
        }

        [TestCase(32.0f, 1.5f, 21.333333f)]
        [TestCase(32.0f, 0.8f, 40.0f)]
        public void GizmoGpuVerifier_SeparateScaleReverseUsesMultiplicativeInverseDistance(
            float forwardPixels,
            float appliedScaleRatio,
            float expectedReversePixels)
        {
            Assert.That(
                InteractionStageGizmoGpu.TryResolveInverseScaleDragPixelsForTesting(
                    forwardPixels,
                    appliedScaleRatio,
                    out float reversePixels),
                Is.True);
            Assert.That(reversePixels, Is.EqualTo(expectedReversePixels).Within(0.0001f));

            // Unity ScaleHandleは各dragを currentScale * (1 + delta) として開始するため、
            // 別dragで元へ戻すdeltaは単純な -delta ではなく -delta / ratio です。
            float forwardDelta = appliedScaleRatio - 1.0f;
            float reverseDelta = -forwardDelta * reversePixels / forwardPixels;
            Assert.That(
                appliedScaleRatio * (1.0f + reverseDelta),
                Is.EqualTo(1.0f).Within(0.0001f));
        }

        [TestCase(0.0f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void GizmoGpuVerifier_InvalidScaleRatioDoesNotInventReverseGesture(float ratio)
        {
            Assert.That(
                InteractionStageGizmoGpu.TryResolveInverseScaleDragPixelsForTesting(
                    32.0f,
                    ratio,
                    out _),
                Is.False);
        }

        [Test]
        public void GizmoGpuVerifier_UsesActuallyChangedScaleAxis_NotProjectedCandidateLabel()
        {
            Assert.That(
                InteractionStageGizmoGpu.TryResolveDominantScaleRatioForTesting(
                    new Vector3(12_742_000.0f, 12_742_000.0f, 12_742_000.0f),
                    new Vector3(12_742_000.0f, 21_805_290.0f, 12_742_000.0f),
                    out char axis,
                    out float ratio),
                Is.True);
            Assert.That(axis, Is.EqualTo('Y'));
            Assert.That(ratio, Is.EqualTo(21_805_290.0f / 12_742_000.0f).Within(1.0e-6f));
        }

        [Test]
        public void GizmoGpuVerifier_ScaleCorrection_UsesMeasuredPhysicalResponse()
        {
            Assert.That(
                InteractionStageGizmoGpu.TryResolveScaleCorrectionDragPixelsForTesting(
                    baselineScale: 12_742_000.0f,
                    beforeScale: 22_071_858.0f,
                    afterScale: 14_683_841.0f,
                    signedAppliedPixels: -18.4735f,
                    out float correctionSignedPixels),
                Is.True);
            Assert.That(correctionSignedPixels, Is.EqualTo(-4.855f).Within(0.02f));
        }

        [Test]
        public void GizmoGpuVerifier_MoveCorrection_UsesMeasuredGpuResponse()
        {
            Assert.That(
                InteractionStageGizmoGpu.TryResolveScreenCorrectionDragPixelsForTesting(
                    targetPoint: Vector2.zero,
                    beforePoint: new Vector2(50.0f, 0.0f),
                    afterPoint: new Vector2(6.0f, 0.0f),
                    signedAppliedPixels: -32.0f,
                    out float correctionSignedPixels),
                Is.True);
            Assert.That(correctionSignedPixels, Is.EqualTo(-4.363636f).Within(0.0001f));
        }

        [Test]
        public void SceneViewVerification_DispatchesPhysicalGizmoScenario()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot,
                "Assets",
                "Omni", "Core", "Editor",
                "Diagnostics",
                "OmniSceneViewVerification.cs"));

            StringAssert.Contains("nameof(InteractionStageGizmoGpu)", source);
            StringAssert.Contains("InteractionStageGizmoGpu.Run(onComplete)", source);
        }

        [Test]
        public void BoundaryScenarioFilter_PreservesDirtyActiveSceneWithAdditiveStage()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = File.ReadAllText(Path.Combine(
                projectRoot, "Assets", "Omni", "Core", "Editor", "Diagnostics",
                "OmniSceneViewVerification.cs"));

            StringAssert.Contains("OpenSceneMode.Additive", source);
            // 既にactiveなSceneへのSetActiveSceneはfalseを返すため、EnsureActiveScene経由で戻す（UB-055）。
            StringAssert.Contains("EnsureActiveScene(originalScene)", source);
            StringAssert.Contains("SceneManager.SetActiveScene(scene)", source);
            StringAssert.Contains("EditorSceneManager.CloseScene(stageScene, true)", source);
        }

        [Test]
        public void BoundaryGpuVerifier_ContainsBaseAndObliqueDepthPlacements()
        {
            string[] expected =
            {
                "Unity.InsideBehind",
                "Unity.InsideFront",
                "Unity.OutsideBehind",
                "Legacy.InsideBehind",
                "Legacy.InsideFront",
                "Legacy.OutsideBehind",
                "Legacy.InsideBehindOblique",
                "Legacy.InsideFrontOblique",
                "Brg.InsideBehind",
                "Brg.InsideFront",
                "Brg.OutsideBehind",
                "Brg.InsideBehindOblique",
                "Brg.InsideFrontOblique",
            };

            CollectionAssert.AreEquivalent(
                expected,
                InteractionStageBoundaryGpu.GetCompositionScenarioIdsForTesting());
        }

        [Test]
        public void BoundaryGpuVerifier_GalaxyAlignmentOnlyUsesAllFacesAndNoComposition()
        {
            Assert.That(
                InteractionStageBoundaryGpu.IsAlignmentOnlySceneSupportedForTesting("Galaxy"),
                Is.True);
            Assert.That(
                InteractionStageBoundaryGpu.IsAlignmentOnlySceneSupportedForTesting(
                    "S03_BoundaryComposition"),
                Is.False);
            Assert.That(
                InteractionStageBoundaryGpu.GetExpectedCaptureCountForTesting(
                    alignmentOnly: true),
                Is.EqualTo(24),
                "Unity/Legacy/BRGごとにbaseline、edges、6 facesを実画像化します。");
        }

        [Test]
        public void BoundaryGpuVerifier_IsolatesEachCompositionTargetByLayer()
        {
            int unityMoon = InteractionStageBoundaryGpu.ResolveCompositionLayerForTesting(
                unityPath: true, moonTarget: true);
            int unityForeground =
                InteractionStageBoundaryGpu.ResolveCompositionLayerForTesting(
                    unityPath: true, moonTarget: false);
            int radialMoon = InteractionStageBoundaryGpu.ResolveCompositionLayerForTesting(
                unityPath: false, moonTarget: true);
            int radialForeground =
                InteractionStageBoundaryGpu.ResolveCompositionLayerForTesting(
                    unityPath: false, moonTarget: false);

            CollectionAssert.AllItemsAreUnique(new[]
            {
                unityMoon,
                unityForeground,
                radialMoon,
                radialForeground,
            });
            Assert.That(unityMoon, Is.EqualTo(
                InteractionStageBoundaryLayers.UnityMoon));
            Assert.That(unityForeground, Is.EqualTo(
                InteractionStageBoundaryLayers.UnityForeground));
            Assert.That(radialMoon, Is.EqualTo(
                InteractionStageBoundaryLayers.RadialMoon));
            Assert.That(radialForeground, Is.EqualTo(
                InteractionStageBoundaryLayers.RadialForeground));
        }

        [Test]
        public void BoundaryGpuVerifier_AppliesMaskToSceneViewLayerAuthorityAndCamera()
        {
            int restoreVisibleLayers = Tools.visibleLayers;
            var gameObject = new GameObject("Boundary Layer Mask Test Camera");
            try
            {
                Camera camera = gameObject.AddComponent<Camera>();
                int expectedMask = 1 << InteractionStageBoundaryLayers.RadialForeground;

                InteractionStageBoundaryGpu.ApplyCaptureLayerMask(camera, expectedMask);

                Assert.That(Tools.visibleLayers, Is.EqualTo(expectedMask));
                Assert.That(camera.cullingMask, Is.EqualTo(expectedMask));
            }
            finally
            {
                Tools.visibleLayers = restoreVisibleLayers;
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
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

        [Test]
        public void BoundaryGpuVerifier_SeparatesLargeExternalOcclusionFromGeometryDifference()
        {
            var baseline = new Color32[100];
            var geometry = new Color32[100];
            var occluded = new Color32[100];
            for (int index = 0; index < baseline.Length; index++)
            {
                baseline[index] = new Color32(64, 64, 64, 255);
                geometry[index] = index < 10
                    ? new Color32(0, 128, 0, 255)
                    : baseline[index];
                occluded[index] = index < 70
                    ? new Color32(255, 255, 255, 255)
                    : baseline[index];
            }

            Assert.That(
                InteractionStageBoundaryGpu.TryMeasureChangedPixelRatioForTesting(
                    baseline, geometry, 4, out double geometryRatio),
                Is.True);
            Assert.That(geometryRatio, Is.EqualTo(0.10).Within(1.0e-9));

            Assert.That(
                InteractionStageBoundaryGpu.TryMeasureChangedPixelRatioForTesting(
                    baseline, occluded, 4, out double occlusionRatio),
                Is.True);
            Assert.That(occlusionRatio, Is.EqualTo(0.70).Within(1.0e-9));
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
