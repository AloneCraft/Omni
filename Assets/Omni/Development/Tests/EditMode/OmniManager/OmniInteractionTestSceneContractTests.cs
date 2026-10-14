using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.Overlay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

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

        private static string[] DescribeLoadedScenes()
        {
            var paths = new string[SceneManager.sceneCount];
            for (int index = 0; index < paths.Length; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                paths[index] = scene.path + "|" + scene.isLoaded;
            }

            return paths;
        }

        private static void AssertUnavailableMarker(
            bool? succeeded, string message, OmniObservationReason expected)
        {
            Assert.That(succeeded, Is.False, "完了は同期的に、非成功で返ります。");
            string firstLine = (message ?? string.Empty).Split('\n')[0];
            Assert.That(
                OmniObservationReport.TryParseMarkerLine(
                    firstLine, out OmniObservationOutcome outcome, out string[] reasons),
                Is.True,
                message);
            Assert.That(outcome, Is.EqualTo(OmniObservationOutcome.Unavailable), message);
            Assert.That(reasons, Does.Contain(expected.ToString()), message);
        }

        /// <summary>
        /// S03 以外で境界検証を要求しても、S03 を加算ロードせず（他の Scene が写り込む観測になるため）、
        /// Scene を開閉しないまま Unavailable で完了します。
        /// </summary>
        [TestCase("InteractionStageBoundaryGpu")]
        [TestCase("InteractionStageBoundaryGpu.Scenario.Brg.OutsideBehind")]
        public void BoundaryVerification_OutsideS03_CompletesUnavailableWithoutLoadingScenes(
            string scenario)
        {
            Assert.That(
                SceneManager.GetActiveScene().name,
                Is.Not.EqualTo("S03_BoundaryComposition"),
                "このテストは S03 以外の Scene で実行する前提です（実際の検証を始めないため）。");
            string[] before = DescribeLoadedScenes();
            bool? succeeded = null;
            string message = null;

            OmniSceneViewVerification.Run(scenario, (success, result) =>
            {
                succeeded = success;
                message = result;
            });

            AssertUnavailableMarker(succeeded, message, OmniObservationReason.UnsupportedScene);
            Assert.That(DescribeLoadedScenes(), Is.EqualTo(before));
        }

        [Test]
        public void BoundaryVerification_UnknownScenario_FailsWithoutMarker()
        {
            bool? succeeded = null;
            string message = null;

            OmniSceneViewVerification.Run(
                "InteractionStageBoundaryGpu.Scenario.DoesNotExist",
                (success, result) =>
                {
                    succeeded = success;
                    message = result;
                });

            Assert.That(succeeded, Is.False);
            Assert.That(message, Does.Contain("Unknown boundary composition scenario"));
            Assert.That(
                message.StartsWith(OmniObservationReport.MarkerPrefix, StringComparison.Ordinal),
                Is.False,
                "要求の誤りは観測の無効ではなく失敗です。");
        }

        /// <summary>段の Scene 以外で F フォーカス検証を要求すると、例外ではなく Unavailable で完了します。</summary>
        [Test]
        public void FocusVerification_OutsideStageScenes_CompletesUnavailable()
        {
            Assert.That(
                InteractionStageFocusGpu.IsSupportedScene(SceneManager.GetActiveScene()),
                Is.False,
                "このテストは段の Scene 以外で実行する前提です（実際の検証を始めないため）。");
            string[] before = DescribeLoadedScenes();
            bool? succeeded = null;
            string message = null;

            InteractionStageFocusGpu.Run((success, result) =>
            {
                succeeded = success;
                message = result;
            });

            AssertUnavailableMarker(succeeded, message, OmniObservationReason.UnsupportedScene);
            Assert.That(DescribeLoadedScenes(), Is.EqualTo(before));
        }

        [Test]
        public void BoundaryGpuVerifier_ConvertsOccludersIntoCapturePixels()
        {
            var captureScreenRect = new RectInt(200, 100, 400, 300);
            OmniScreenOccluder[] converted =
                InteractionStageBoundaryGpu.ConvertOccludersToCapturePixels(
                    new[]
                    {
                        new OmniScreenOccluder("Inside", new RectInt(250, 150, 50, 40)),
                        new OmniScreenOccluder("CrossesTopLeft", new RectInt(150, 50, 100, 100)),
                        new OmniScreenOccluder("Outside", new RectInt(700, 100, 50, 50)),
                    },
                    captureScreenRect);

            Assert.That(converted.Select(occluder => occluder.name), Is.EqualTo(new[] { "Inside", "CrossesTopLeft" }));
            Assert.That(converted[0].rect, Is.EqualTo(new RectInt(50, 50, 50, 40)));
            Assert.That(converted[1].rect, Is.EqualTo(new RectInt(0, 0, 50, 50)));
        }

        /// <summary>
        /// 測定領域は面の差分 mask の最大連結成分の外接矩形（PNG の左上が原点）に余白を足したものです。
        /// 離れた小さな差分（ノイズ）は含めず、成分が無ければ画像全体です。
        /// </summary>
        [Test]
        public void BoundaryGpuVerifier_MeasuredFaceRegionUsesLargestComponentFromTopLeft()
        {
            const int width = 20;
            const int height = 10;
            var mask = new bool[width * height];
            // テクスチャの下が原点: x=5..8, y=6..7 が面、(18,0) は孤立したノイズ。
            for (int y = 6; y <= 7; y++)
            {
                for (int x = 5; x <= 8; x++)
                {
                    mask[(y * width) + x] = true;
                }
            }
            mask[18] = true;

            RectInt region = InteractionStageBoundaryGpu.ResolveMeasuredFaceRegion(
                mask, width, height, 2);
            RectInt empty = InteractionStageBoundaryGpu.ResolveMeasuredFaceRegion(
                new bool[width * height], width, height, 2);

            // 左上原点の y は 9-7=2..9-6=3。余白 2 で x=3..10, y=0..5。
            Assert.That(region, Is.EqualTo(new RectInt(3, 0, 8, 6)));
            Assert.That(empty, Is.EqualTo(new RectInt(0, 0, width, height)));
        }

        /// <summary>
        /// 変化した画素の領域は、最大連結成分に絞らず変化した全画素の外接矩形（PNG の左上が原点）です。
        /// 撮り直しても baseline と違う撮影の失敗文に、変化の範囲を漏れなく載せるためです。
        /// </summary>
        [Test]
        public void BoundaryGpuVerifier_ChangedRegionCoversEveryChangedPixelFromTopLeft()
        {
            const int width = 20;
            const int height = 10;
            var mask = new bool[width * height];
            // テクスチャの下が原点: (2,1) と (15,8) の 2 点だけが変化。
            mask[(1 * width) + 2] = true;
            mask[(8 * width) + 15] = true;

            RectInt region = InteractionStageBoundaryGpu.ResolveChangedRegion(
                mask, width, height);
            RectInt unchanged = InteractionStageBoundaryGpu.ResolveChangedRegion(
                new bool[width * height], width, height);
            RectInt mismatched = InteractionStageBoundaryGpu.ResolveChangedRegion(
                new bool[3], width, height);

            // 左上原点の y は 9-8=1 から 9-1=8 まで。x は 2 から 15 まで。
            Assert.That(region, Is.EqualTo(new RectInt(2, 1, 14, 8)));
            Assert.That(unchanged, Is.EqualTo(new RectInt(0, 0, width, height)));
            Assert.That(mismatched, Is.EqualTo(new RectInt(0, 0, width, height)));
        }

        private const string FocusObserver = "InteractionStageFocusGpu";
        private const string BoundaryObserver = "InteractionStageBoundaryGpu";

        /// <summary>
        /// 前提が保たれた観測では、実行と同じ開始と終了の経路を通っても計測の合否がそのまま残ります。
        /// 観測の前提のゲートが、計測の不合格を Unavailable に変えて隠さないことの確認です。
        /// </summary>
        [TestCase(FocusObserver)]
        [TestCase(BoundaryObserver)]
        public void ObservationLifecycle_PreconditionsHold_KeepsMeasurementOutcome(string observer)
        {
            AssertNoObservationRunning();
            AssertObservationOutcome(
                RunObservationLifecycle(observer, null, () => FinishObservation(observer, true, "measured pass")),
                OmniObservationOutcome.Passed);
            ExpectObservationErrorLog(observer);
            AssertObservationOutcome(
                RunObservationLifecycle(observer, null, () => FinishObservation(observer, false, "measured failure")),
                OmniObservationOutcome.Failed);
        }

        /// <summary>
        /// 外部ランナーが Unity を前面にできなかった記録を持つ観測窓は、Finish で計測の不合格を Unavailable にします。
        /// Finish が観測窓を評価しなくなると、このテストが落ちます。
        /// </summary>
        [TestCase(FocusObserver)]
        [TestCase(BoundaryObserver)]
        public void ObservationLifecycle_ForegroundRefusedWindow_MakesFailureUnavailable(string observer)
        {
            AssertNoObservationRunning();
            var editor = new FakeObservationEditor();
            var window = new OmniExternalInputObservationWindow(editor.Sampler);
            window.Record(
                OmniExternalInputBridge.CreateCompletionRecord(
                    succeeded: false,
                    lostForeground: false,
                    new OmniExternalInputResponse
                    {
                        protocolVersion = 1,
                        succeeded = false,
                        failure = "Unity main window is not foreground.",
                        requestedMainWindowHandle = 0x1001,
                        foregroundWindowHandle = 0x2002,
                    },
                    OmniExternalInputKind.CaptureSceneView,
                    applicationActive: false,
                    lossDescription: "none"),
                new OmniObservationWindowSample { applicationActive = false });
            ExpectObservationUnavailableLog(observer);

            string message = RunObservationLifecycle(
                observer, window, () => FinishObservation(observer, false, "F did not focus"), editor);

            AssertObservationOutcome(
                message, OmniObservationOutcome.Unavailable, OmniObservationReason.EditorNotForeground);
        }

        /// <summary>
        /// 実行と同じ開始の経路で作った観測窓は、ブリッジの完了を受け取り、その結果が Finish の判定に届きます。
        /// Unity を前面にして成功した要求で窓が始まり、終了の時点で Editor がアクティブなら計測の合否が残り、
        /// アクティブでなければ窓の間に前面を失った観測（Unavailable）です。前面の値は偽の読み取りから渡すので、
        /// 実行した Editor の前面の状態によらず両方の分岐を確かめます。
        /// </summary>
        [TestCase(FocusObserver, true)]
        [TestCase(FocusObserver, false)]
        [TestCase(BoundaryObserver, true)]
        [TestCase(BoundaryObserver, false)]
        public void ObservationLifecycle_BridgeCompletionReachesFinish(string observer, bool activeAtEnd)
        {
            AssertNoObservationRunning();
            Assert.That(OmniExternalInputBridge.IsPending, Is.False, "外部入力の要求が保留中です。");
            var editor = new FakeObservationEditor();
            bool windowStarted = false;

            string message = RunObservationLifecycle(observer, null, () =>
            {
                CompleteExternalRequest(OmniExternalInputKind.KeyDown);
                windowStarted = observer == FocusObserver
                    ? InteractionStageFocusGpu.IsObservationWindowStartedForTesting
                    : InteractionStageBoundaryGpu.IsObservationWindowStartedForTesting;
                editor.ApplicationActive = activeAtEnd;
                FinishObservation(observer, true, "measured pass");
            }, editor);

            Assert.That(
                windowStarted,
                Is.True,
                "実行と同じ開始の経路で作った観測窓が、ブリッジの完了を受け取っていません。");
            if (activeAtEnd)
            {
                AssertObservationOutcome(message, OmniObservationOutcome.Passed);
            }
            else
            {
                AssertObservationOutcome(
                    message,
                    OmniObservationOutcome.Unavailable,
                    OmniObservationReason.ForegroundLostDuringObservation);
            }
        }

        /// <summary>
        /// 観測の途中で assembly の再読み込みが始まった終了は、製品の不合格ではなく Unavailable です（履歴 (6)）。
        /// </summary>
        [TestCase(FocusObserver)]
        [TestCase(BoundaryObserver)]
        public void ObservationLifecycle_AssemblyReloadInterruption_IsUnavailable(string observer)
        {
            AssertNoObservationRunning();
            ExpectObservationUnavailableLog(observer);

            string message = RunObservationLifecycle(observer, null, () =>
            {
                if (observer == FocusObserver)
                {
                    InteractionStageFocusGpu.AbortForAssemblyReloadForTesting();
                }
                else
                {
                    InteractionStageBoundaryGpu.AbortForReloadForTesting();
                }
            });

            AssertObservationOutcome(
                message,
                OmniObservationOutcome.Unavailable,
                OmniObservationReason.AssemblyReloadInterrupted);
        }

        /// <summary>
        /// 終了の前提の評価が例外になっても、観測は 1 回だけ完了し、実行中の印と窓の購読を残さず、Failed で終わります。
        /// </summary>
        [TestCase(FocusObserver)]
        [TestCase(BoundaryObserver)]
        public void ObservationLifecycle_PreconditionEvaluationThrows_StillCompletesAsFailed(string observer)
        {
            AssertNoObservationRunning();
            var editor = new FakeObservationEditor { ThrowOnCapture = true };
            ExpectObservationErrorLog(observer);

            string message = RunObservationLifecycle(
                observer, null, () => FinishObservation(observer, true, "measured pass"), editor);

            AssertObservationOutcome(message, OmniObservationOutcome.Failed);
            StringAssert.Contains("fake reader failure", message);
            Assert.That(OmniExternalInputBridge.IsPending, Is.False);
        }

        /// <summary>
        /// 外部 F・撮影の後に Scene View の描画が進まなかった記録は、計測が合格でも Finish で Unavailable になります
        /// （履歴 (2)）。描画が進んだのに BRG の culling が進まなかった窓は、製品の失敗の証拠なので前提として記録せず
        /// Failed です。描画も BRG も進んでいれば計測の合否が残ります。
        /// </summary>
        [TestCase(FocusObserver)]
        [TestCase(BoundaryObserver)]
        public void ObservationLifecycle_RenderWindowThatDidNotAdvance_IsUnavailable(string observer)
        {
            AssertNoObservationRunning();
            var begin = new OmniObservationWindowSample
            {
                applicationActive = true,
                observedFrames = 4,
                hasBrgSample = true,
                brgBackendGeneration = 2,
                brgCullingSequence = 9,
            };
            OmniObservationWindowSample rendered = begin;
            rendered.observedFrames = 6;
            OmniObservationWindowSample renderedWithBrg = rendered;
            renderedWithBrg.brgCullingSequence = 10;
            OmniObservationOutcome framesHeld = OmniObservationOutcome.Passed;
            OmniObservationOutcome neitherHeld = OmniObservationOutcome.Passed;
            OmniObservationOutcome brgHeld = OmniObservationOutcome.Passed;
            OmniObservationOutcome advancedHeld = OmniObservationOutcome.Failed;
            string brgDetail = null;

            string noFrames = RunObservationLifecycle(observer, null, () =>
            {
                framesHeld = RecordRenderWindow(observer, "capture", begin, begin, false, out _);
                FinishObservation(observer, true, "measured pass");
            });
            string neither = RunObservationLifecycle(observer, null, () =>
            {
                neitherHeld = RecordRenderWindow(observer, "capture", begin, begin, true, out _);
                FinishObservation(observer, true, "measured pass");
            });
            // 観測者は Failed の窓で計測の不合格として Finish を呼びます。記録が前提に混ざっていないことは、計測を
            // 合格として Finish へ渡して確かめます（前提に混ざっていれば Unavailable になります）。
            ExpectObservationErrorLog(observer);
            string noBrgRecorded = RunObservationLifecycle(observer, null, () =>
            {
                brgHeld = RecordRenderWindow(observer, "capture", begin, rendered, true, out brgDetail);
                FinishObservation(observer, false, "rendered but BRG did not cull: " + brgDetail);
            });
            string noBrgNotPrecondition = RunObservationLifecycle(observer, null, () =>
            {
                RecordRenderWindow(observer, "capture", begin, rendered, true, out _);
                FinishObservation(observer, true, "measured pass");
            });
            ExpectObservationErrorLog(observer);
            string advanced = RunObservationLifecycle(observer, null, () =>
            {
                advancedHeld = RecordRenderWindow(observer, "capture", begin, renderedWithBrg, true, out _);
                FinishObservation(observer, false, "measured failure");
            });

            Assert.That(framesHeld, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(neitherHeld, Is.EqualTo(OmniObservationOutcome.Unavailable));
            Assert.That(brgHeld, Is.EqualTo(OmniObservationOutcome.Failed));
            StringAssert.Contains("BRG did not cull", brgDetail);
            Assert.That(advancedHeld, Is.EqualTo(OmniObservationOutcome.Passed));
            AssertObservationOutcome(
                noFrames, OmniObservationOutcome.Unavailable, OmniObservationReason.FramesDidNotAdvance);
            AssertObservationOutcome(
                neither,
                OmniObservationOutcome.Unavailable,
                OmniObservationReason.FramesDidNotAdvance,
                OmniObservationReason.BrgSequenceDidNotAdvance);
            AssertObservationOutcome(noBrgRecorded, OmniObservationOutcome.Failed);
            StringAssert.Contains("BRG did not cull", noBrgRecorded);
            AssertObservationOutcome(noBrgNotPrecondition, OmniObservationOutcome.Passed);
            AssertObservationOutcome(advanced, OmniObservationOutcome.Failed);
        }

        /// <summary>
        /// S03 の終了で Omni Overlay が展開されていても、外部撮影が 1 枚も成功していない終了（Overlay を折りたたむ前の
        /// setup の例外など）は OccludedByOverlay にせず、計測の不合格のまま Failed です。撮影が成功した後なら Unavailable です。
        /// </summary>
        [Test]
        public void BoundaryOverlayExpanded_IsUnavailableOnlyAfterACapture()
        {
            AssertNoObservationRunning();
            Assert.That(OmniExternalInputBridge.IsPending, Is.False, "外部入力の要求が保留中です。");
            ExpectObservationErrorLog(BoundaryObserver);
            string setupFailure = RunObservationLifecycle(
                BoundaryObserver,
                null,
                () => FinishObservation(BoundaryObserver, false, "Boundary GPU setup failed: test"),
                new FakeObservationEditor { OverlayExpanded = true });
            string captured = RunObservationLifecycle(
                BoundaryObserver,
                null,
                () =>
                {
                    CompleteExternalRequest(OmniExternalInputKind.CaptureSceneView);
                    FinishObservation(BoundaryObserver, true, "measured pass");
                },
                new FakeObservationEditor { OverlayExpanded = true });

            AssertObservationOutcome(setupFailure, OmniObservationOutcome.Failed);
            AssertObservationOutcome(
                captured, OmniObservationOutcome.Unavailable, OmniObservationReason.OccludedByOverlay);
        }

        /// <summary>
        /// 撮り直しても baseline と大きく違う alignment の撮影は、遮蔽の証拠が無ければ製品の不合格です。baseline と
        /// 同じ位置に写る静止したウィンドウも、この撮影だけに現れたウィンドウも、矩形の外にも広がる変化（面が画面を覆う、
        /// 視点が跳ぶ）の理由にしません。変化がウィンドウの中に収まる場合（この撮影だけに現れたウィンドウの中の変化を
        /// 含む）だけ Unavailable です。
        /// </summary>
        [Test]
        public void BoundaryAlignmentMismatch_IsUnavailableOnlyWhenWindowsExplainTheChange()
        {
            AssertNoObservationRunning();
            const int width = 40;
            const int height = 20;
            var window = new OmniScreenOccluder("Inspector(rect)", new RectInt(5, 5, 10, 10));
            var otherWindow = new OmniScreenOccluder("Console(rect)", new RectInt(25, 2, 10, 10));
            bool[] everywhere = Enumerable.Repeat(true, width * height).ToArray();
            bool[] insideWindow = BuildTopLeftMask(width, height, window.rect);
            bool[] insideOtherWindow = BuildTopLeftMask(width, height, otherWindow.rect);

            ExpectObservationErrorLog(BoundaryObserver);
            string staticWindowAndProductFailure = FinishMismatch(
                everywhere, width, height, new[] { window }, new[] { window });
            ExpectObservationErrorLog(BoundaryObserver);
            string noWindow = FinishMismatch(
                everywhere, width, height, Array.Empty<OmniScreenOccluder>(), Array.Empty<OmniScreenOccluder>());
            ExpectObservationUnavailableLog(BoundaryObserver);
            string staticWindowContentChanged = FinishMismatch(
                insideWindow, width, height, new[] { window }, new[] { window });
            ExpectObservationUnavailableLog(BoundaryObserver);
            string newWindow = FinishMismatch(
                insideOtherWindow, width, height, new[] { window }, new[] { window, otherWindow });
            ExpectObservationErrorLog(BoundaryObserver);
            string newWindowAndProductFailure = FinishMismatch(
                everywhere, width, height, new[] { window }, new[] { window, otherWindow });

            AssertObservationOutcome(staticWindowAndProductFailure, OmniObservationOutcome.Failed);
            StringAssert.Contains("changedRatio=0.5", staticWindowAndProductFailure);
            AssertObservationOutcome(noWindow, OmniObservationOutcome.Failed);
            AssertObservationOutcome(
                staticWindowContentChanged,
                OmniObservationOutcome.Unavailable,
                OmniObservationReason.OccludedByFloatingWindow);
            AssertObservationOutcome(
                newWindow,
                OmniObservationOutcome.Unavailable,
                OmniObservationReason.OccludedByFloatingWindow);
            StringAssert.Contains("Console(rect)", newWindow);
            StringAssert.Contains("a window appeared only in this capture", newWindow);
            AssertObservationOutcome(newWindowAndProductFailure, OmniObservationOutcome.Failed);
            StringAssert.Contains("changedRatio=", newWindowAndProductFailure);
        }

        /// <summary>
        /// 新しく現れたウィンドウでも、その矩形の中に変化が無ければ（変化が別の場所だけなら）遮蔽の証拠になりません。
        /// </summary>
        [Test]
        public void BoundaryAlignmentMismatchOcclusion_NewWindowWithoutChangedPixelsIsNotEvidence()
        {
            const int width = 40;
            const int height = 20;
            var newWindow = new OmniScreenOccluder("Console(rect)", new RectInt(25, 2, 10, 10));
            bool[] changedElsewhere = BuildTopLeftMask(width, height, new RectInt(0, 0, 20, 20));

            OmniObservationReport report = InteractionStageBoundaryGpu.EvaluateAlignmentMismatchOcclusion(
                "Unity.Alignment.edges",
                changedElsewhere,
                width,
                height,
                Array.Empty<OmniScreenOccluder>(),
                new[] { newWindow },
                0.20);
            OmniObservationReport missingMask = InteractionStageBoundaryGpu.EvaluateAlignmentMismatchOcclusion(
                "Unity.Alignment.edges", null, width, height, null, new[] { newWindow }, 0.20);

            Assert.That(report.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), report.detail);
            Assert.That(missingMask.Outcome, Is.EqualTo(OmniObservationOutcome.Passed), missingMask.detail);
        }

        /// <summary>
        /// 合格した面の測定領域に重なった遮蔽は、計測が合格でも Finish で観測を Unavailable にします。領域の外の
        /// ウィンドウは理由にしません。
        /// </summary>
        [Test]
        public void BoundaryMeasuredRegionOcclusion_ReachesFinish()
        {
            AssertNoObservationRunning();
            string occluded = RunObservationLifecycle(BoundaryObserver, null, () =>
            {
                MeasureFace("Unity face 0", aligned: true, FaceRegionOccluders);
                FinishObservation(BoundaryObserver, true, "measured pass");
            });
            string clear = RunObservationLifecycle(BoundaryObserver, null, () =>
            {
                MeasureFace("Unity face 0", aligned: true, FaceRegionOutsideOccluders);
                FinishObservation(BoundaryObserver, true, "measured pass");
            });

            AssertObservationOutcome(
                occluded,
                OmniObservationOutcome.Unavailable,
                OmniObservationReason.OccludedByFloatingWindow);
            AssertObservationOutcome(clear, OmniObservationOutcome.Passed);
        }

        /// <summary>
        /// 測定の領域の遮蔽は、その測定の途中で終わった（不合格の）観測と、合格で終わる観測だけを Unavailable にします。
        /// 先に合格した測定の遮蔽を、遮られていない別の測定の不合格の理由にしません（測定の順番で結果が変わりません）。
        /// 面の測定は解析と同じ <see cref="InteractionStageBoundaryGpu.MeasureAlignmentFace"/> を通ります。
        /// </summary>
        [Test]
        public void BoundaryMeasuredRegionOcclusion_ExplainsOnlyItsOwnMeasurement()
        {
            AssertNoObservationRunning();

            ExpectObservationErrorLog(BoundaryObserver);
            string occludedPassThenClearFailure = RunObservationLifecycle(BoundaryObserver, null, () =>
            {
                MeasureFace("Unity face 0", aligned: true, FaceRegionOccluders);
                MeasureFace("Unity face 1", aligned: true, FaceRegionOccluders);
                MeasureFace("Legacy face 3", aligned: false, FaceRegionOutsideOccluders);
            });
            ExpectObservationUnavailableLog(BoundaryObserver);
            string clearPassThenOccludedFailure = RunObservationLifecycle(BoundaryObserver, null, () =>
            {
                MeasureFace("Unity face 0", aligned: true, FaceRegionOutsideOccluders);
                MeasureFace("Legacy face 3", aligned: false, FaceRegionOccluders);
            });
            ExpectObservationUnavailableLog(BoundaryObserver);
            string occludedPassThenPass = RunObservationLifecycle(BoundaryObserver, null, () =>
            {
                MeasureFace("Unity face 0", aligned: true, FaceRegionOccluders);
                MeasureFace("Legacy face 3", aligned: true, FaceRegionOutsideOccluders);
                FinishObservation(BoundaryObserver, true, "measured pass");
            });

            AssertObservationOutcome(occludedPassThenClearFailure, OmniObservationOutcome.Failed);
            StringAssert.Contains("Legacy face 3 does not coincide with its edge", occludedPassThenClearFailure);
            AssertObservationOutcome(
                clearPassThenOccludedFailure,
                OmniObservationOutcome.Unavailable,
                OmniObservationReason.OccludedByFloatingWindow);
            StringAssert.Contains("Legacy face 3", clearPassThenOccludedFailure);
            AssertObservationOutcome(
                occludedPassThenPass,
                OmniObservationOutcome.Unavailable,
                OmniObservationReason.OccludedByFloatingWindow);
        }

        /// <summary>
        /// 不合格の測定は例外で解析を止めます。不合格の後に別の測定が始まるのは解析の作りの誤りなので、前の測定の遮蔽で
        /// Unavailable に隠さず、例外で Failed にします。
        /// </summary>
        [Test]
        public void BoundaryMeasurementAfterAFailedMeasurement_IsFailedNotOccluded()
        {
            AssertNoObservationRunning();
            ExpectObservationErrorLog(BoundaryObserver);
            string message = RunObservationLifecycle(BoundaryObserver, null, () =>
            {
                Assert.Throws<InvalidOperationException>(
                    () => MeasureFaceOrThrow("Unity face 0", aligned: false, FaceRegionOccluders));
                InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(
                    () => MeasureFaceOrThrow("Unity face 1", aligned: true, FaceRegionOutsideOccluders));
                FinishObservation(BoundaryObserver, false, "Boundary GPU capture failed: " + thrown.Message);
            });

            AssertObservationOutcome(message, OmniObservationOutcome.Failed);
            StringAssert.Contains("after a failed measurement", message);
        }

        // 10x10 の画像の面（テクスチャの下が原点の 5x5）の測定領域は、PNG の左上原点で (0,1,9x9) です。
        private const int FaceImageSize = 10;

        // 面の測定領域に重なる浮いたウィンドウです。
        private static readonly OmniScreenOccluder[] FaceRegionOccluders =
        {
            new OmniScreenOccluder("Console", new RectInt(5, 5, 3, 3)),
        };

        // 撮影には写るが、面の測定領域の外にある浮いたウィンドウです。
        private static readonly OmniScreenOccluder[] FaceRegionOutsideOccluders =
        {
            new OmniScreenOccluder("Console", new RectInt(9, 0, 1, 1)),
        };

        /// <summary>
        /// 解析と同じ面の測定を、合成した mask で 1 つ行います。不合格の例外は、解析を呼ぶ Tick と同じく観測を Failed で
        /// 終えます。
        /// </summary>
        private static void MeasureFace(string label, bool aligned, OmniScreenOccluder[] occluders)
        {
            try
            {
                MeasureFaceOrThrow(label, aligned, occluders);
            }
            catch (InvalidOperationException exception)
            {
                FinishObservation(BoundaryObserver, false, "Boundary GPU capture failed: " + exception.Message);
            }
        }

        // 辺が面の境界に重なれば合格、2 画素ずれれば不合格の面の測定です。
        private static int MeasureFaceOrThrow(string label, bool aligned, OmniScreenOccluder[] occluders)
        {
            var face = new bool[FaceImageSize * FaceImageSize];
            var edge = new bool[FaceImageSize * FaceImageSize];
            int shift = aligned ? 0 : 2;
            for (int y = 2; y <= 6; y++)
            {
                for (int x = 2; x <= 6; x++)
                {
                    face[(y * FaceImageSize) + x] = true;
                    if ((x == 2 || x == 6 || y == 2 || y == 6) && x + shift < FaceImageSize)
                    {
                        edge[(y * FaceImageSize) + x + shift] = true;
                    }
                }
            }

            return InteractionStageBoundaryGpu.MeasureAlignmentFace(
                label,
                face,
                edge,
                FaceImageSize,
                FaceImageSize,
                occluders,
                (measured, boundaryPixels) =>
                    label + " does not coincide with its edge: measured=" + measured +
                    ", boundaryPixels=" + boundaryPixels,
                out int _);
        }

        /// <summary>
        /// 落ち着きの更新を終えた観測で描画がまだ始まっていなければ、更新の回数ではなく期限まで描画を待ちます。描画が
        /// 始まっていれば待たず、期限を過ぎれば待つのをやめて描画窓を判定します（無期限には待ちません）。
        /// </summary>
        [Test]
        public void RenderStartWait_WaitsForTheFirstRenderOnlyUntilTheDeadline()
        {
            var begin = new OmniObservationWindowSample { applicationActive = true, observedFrames = 4 };
            OmniObservationWindowSample held = begin;
            OmniObservationWindowSample rendered = begin;
            rendered.observedFrames = 5;
            const double start = 100.0;
            double expectedDeadline = start + OmniObservationPreconditions.RenderStartWaitSeconds;
            double deadline = 0.0;
            double untouched = 0.0;

            bool waitsAtStart = OmniObservationPreconditions.ShouldWaitForRender(begin, held, start, ref deadline);
            double deadlineAfterStart = deadline;
            bool waitsBeforeDeadline = OmniObservationPreconditions.ShouldWaitForRender(
                begin, held, expectedDeadline - 0.01, ref deadline);
            bool waitsAtDeadline = OmniObservationPreconditions.ShouldWaitForRender(
                begin, held, expectedDeadline, ref deadline);
            bool waitsAfterRender = OmniObservationPreconditions.ShouldWaitForRender(
                begin, rendered, start, ref untouched);

            Assert.That(waitsAtStart, Is.True);
            Assert.That(deadlineAfterStart, Is.EqualTo(expectedDeadline));
            Assert.That(waitsBeforeDeadline, Is.True);
            Assert.That(waitsAtDeadline, Is.False);
            Assert.That(waitsAfterRender, Is.False);
            Assert.That(untouched, Is.EqualTo(0.0), "描画が始まっていれば期限を設定しません。");
        }

        /// <summary>
        /// F フォーカスは、外部 F の後の落ち着きの更新を終えても描画が始まっていなければ、S03 と同じく期限まで描画の
        /// 開始を待ちます。期限の前に描画が始まれば検証へ進み、期限を過ぎても描画が無ければ
        /// <see cref="OmniObservationReason.FramesDidNotAdvance"/> の Unavailable で終わります。外部 F の完了と検証の直前と
        /// 同じ窓の開閉を通るので、待ちを消すと最初の判定で観測が終わり、このテストが落ちます。
        /// </summary>
        [Test]
        public void FocusRenderWindow_WaitsForTheFirstRenderUntilTheDeadline()
        {
            AssertNoObservationRunning();
            var editor = new FakeObservationEditor { ObservedFrames = 3 };
            const double start = 100.0;
            double wait = OmniObservationPreconditions.RenderStartWaitSeconds;
            var states = new List<InteractionStageFocusGpu.RenderWindowState>();
            bool runningAfterFirstWindow = false;
            string message = RunObservationLifecycle(FocusObserver, null, () =>
            {
                InteractionStageFocusGpu.BeginRenderWindowForTesting();
                states.Add(InteractionStageFocusGpu.CloseRenderWindowForTesting("first F", start));
                states.Add(InteractionStageFocusGpu.CloseRenderWindowForTesting("first F", start + wait - 0.01));
                editor.ObservedFrames = 4;
                states.Add(InteractionStageFocusGpu.CloseRenderWindowForTesting("first F", start + wait - 0.01));
                runningAfterFirstWindow = InteractionStageFocusGpu.IsRunningForTesting;

                InteractionStageFocusGpu.BeginRenderWindowForTesting();
                states.Add(InteractionStageFocusGpu.CloseRenderWindowForTesting("repeated F", start + 10.0));
                states.Add(InteractionStageFocusGpu.CloseRenderWindowForTesting("repeated F", start + 10.0 + wait));
            }, editor);

            Assert.That(
                states,
                Is.EqualTo(new[]
                {
                    InteractionStageFocusGpu.RenderWindowState.Waiting,
                    InteractionStageFocusGpu.RenderWindowState.Waiting,
                    InteractionStageFocusGpu.RenderWindowState.Rendered,
                    InteractionStageFocusGpu.RenderWindowState.Waiting,
                    InteractionStageFocusGpu.RenderWindowState.Finished,
                }));
            Assert.That(runningAfterFirstWindow, Is.True, "待ちと描画の開始では観測を終えません。");
            AssertObservationOutcome(
                message, OmniObservationOutcome.Unavailable, OmniObservationReason.FramesDidNotAdvance);
            StringAssert.Contains("repeated F", message);
        }

        /// <summary>
        /// S03 の撮影の完了の処理（ブリッジの完了から、Tick の try の外で呼ばれる）が例外になれば、観測はその場で 1 回だけ
        /// Failed で完了し、実行中の印を残しません。
        /// </summary>
        [Test]
        public void BoundaryCaptureCompletionThatThrows_FinishesOnceAsFailed()
        {
            AssertNoObservationRunning();
            string capture = Path.Combine(
                Path.GetTempPath(), "OmniBoundaryCompletion-" + Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(capture, new byte[] { 0 });
            try
            {
                ExpectObservationErrorLog(BoundaryObserver);
                string message = RunObservationLifecycle(BoundaryObserver, null, () =>
                    InteractionStageBoundaryGpu.DeliverAlignmentCaptureCompletionForTesting(
                        capture, true, "captured"));

                AssertObservationOutcome(message, OmniObservationOutcome.Failed);
                StringAssert.Contains("capture completion failed for Unity.Alignment.edges", message);
                StringAssert.Contains("Missing boundary capture spec", message);
            }
            finally
            {
                File.Delete(capture);
            }
        }

        /// <summary>
        /// S03 の観測を閉じた後の例外（完了の呼び出しの例外）は、撮影の完了の処理で握りつぶさず呼び出し元へ伝わります。
        /// 完了は 1 回だけで、実行中の印を残しません。
        /// </summary>
        [Test]
        public void BoundaryCompletionThatThrows_IsNotSwallowedByTheCaptureCompletion()
        {
            AssertNoObservationRunning();
            int completions = 0;
            string message = null;
            InteractionStageBoundaryGpu.BeginObservationOnlyForTesting(
                (success, result) =>
                {
                    completions++;
                    message = result;
                    if (completions == 1)
                    {
                        throw new InvalidOperationException("fake completion failure");
                    }
                },
                null,
                new FakeObservationEditor().Sampler);
            ExpectObservationErrorLog(BoundaryObserver);
            Exception thrown;
            try
            {
                thrown = Assert.Throws<InvalidOperationException>(() =>
                    InteractionStageBoundaryGpu.DeliverAlignmentCaptureCompletionForTesting(
                        string.Empty, false, "capture refused"));
            }
            finally
            {
                if (InteractionStageBoundaryGpu.IsRunningForTesting)
                {
                    LogAssert.ignoreFailingMessages = true;
                    InteractionStageBoundaryGpu.FinishForTesting(false, "test cleanup");
                }
            }

            StringAssert.Contains("fake completion failure", thrown.Message);
            Assert.That(completions, Is.EqualTo(1), "完了は 1 回だけ呼ばれます。");
            Assert.That(InteractionStageBoundaryGpu.IsRunningForTesting, Is.False);
            AssertObservationOutcome(message, OmniObservationOutcome.Failed);
            StringAssert.Contains("capture refused", message);
        }

        /// <summary>
        /// 入力ライフサイクル Probe の終了で証跡の保存などが例外になっても、完了は 1 回だけ Failed で呼ばれ、実行を
        /// 残しません。
        /// </summary>
        [Test]
        public void InputLifecycleProbe_FinishThatThrows_CompletesOnceAsFailed()
        {
            Assert.That(SceneViewInputLifecycleProbe.IsSessionActiveForTesting, Is.False, "入力ライフサイクル Probe が実行中です。");
            Assert.That(OmniExternalInputBridge.IsPending, Is.False, "外部入力の要求が保留中です。");
            string directory = Path.Combine(
                Path.GetTempPath(), "OmniInputLifecycle-" + Guid.NewGuid().ToString("N"));
            int completions = 0;
            bool? succeeded = null;
            string message = null;
            SceneViewInputLifecycleProbe.BeginEvidenceOnlySessionForTesting(
                directory,
                (success, result) =>
                {
                    completions++;
                    succeeded = success;
                    message = result;
                });
            try
            {
                // 証跡の保存先を消し、終了の証跡の保存を例外にします。
                Directory.Delete(directory, true);
                SceneViewInputLifecycleProbe.FinishSessionForTesting(true);
            }
            finally
            {
                if (SceneViewInputLifecycleProbe.IsSessionActiveForTesting)
                {
                    SceneViewInputLifecycleProbe.FinishSessionForTesting(false);
                }
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }

            Assert.That(completions, Is.EqualTo(1), "完了は 1 回だけ呼ばれます。");
            Assert.That(succeeded, Is.False, message);
            AssertObservationOutcome(message, OmniObservationOutcome.Failed);
            StringAssert.Contains("finish failed", message);
            Assert.That(SceneViewInputLifecycleProbe.IsSessionActiveForTesting, Is.False);
        }

        /// <summary>
        /// 入力ライフサイクル Probe の完了の呼び出しの例外は、終了の処理で握りつぶさず（完了を呼び直さず）呼び出し元へ
        /// 伝わります。実行は残しません。
        /// </summary>
        [Test]
        public void InputLifecycleProbe_CompletionThatThrows_IsNotSwallowed()
        {
            Assert.That(SceneViewInputLifecycleProbe.IsSessionActiveForTesting, Is.False, "入力ライフサイクル Probe が実行中です。");
            Assert.That(OmniExternalInputBridge.IsPending, Is.False, "外部入力の要求が保留中です。");
            string directory = Path.Combine(
                Path.GetTempPath(), "OmniInputLifecycle-" + Guid.NewGuid().ToString("N"));
            int completions = 0;
            SceneViewInputLifecycleProbe.BeginEvidenceOnlySessionForTesting(
                directory,
                (success, result) =>
                {
                    completions++;
                    throw new InvalidOperationException("fake completion failure");
                });
            Exception thrown;
            try
            {
                thrown = Assert.Throws<InvalidOperationException>(
                    () => SceneViewInputLifecycleProbe.FinishSessionForTesting(true));
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }

            StringAssert.Contains("fake completion failure", thrown.Message);
            Assert.That(completions, Is.EqualTo(1), "完了は 1 回だけ呼ばれます。");
            Assert.That(SceneViewInputLifecycleProbe.IsSessionActiveForTesting, Is.False);
        }

        /// <summary>
        /// 段の Scene を開始するとき、他の Scene も読み込まれていれば、F フォーカスは実行と同じ入口（Run）で
        /// ExtraSceneLoaded の Unavailable として始めずに終わります（履歴 (1)）。Run の Scene の集合の判定を消すと
        /// このテストが落ちます。
        /// </summary>
        [Test]
        public void FocusVerification_StageSceneWithAnotherSceneLoaded_IsUnavailable()
        {
            AssertNoObservationRunning();
            WithActiveStageScene("S01_LogicalNear.unity", () =>
            {
                string message = RunEntryAndCleanUp(
                    FocusObserver, completion => InteractionStageFocusGpu.Run(completion));

                AssertObservationOutcome(
                    message, OmniObservationOutcome.Unavailable, OmniObservationReason.ExtraSceneLoaded);
            });
        }

        /// <summary>
        /// S03 を開始するとき、他の Scene も読み込まれていれば、境界検証は実行と同じ入口（RunCore）で
        /// ExtraSceneLoaded の Unavailable として始めずに終わります（履歴 (1)）。
        /// </summary>
        [Test]
        public void BoundaryVerification_S03WithAnotherSceneLoaded_IsUnavailable()
        {
            AssertNoObservationRunning();
            WithActiveStageScene("S03_BoundaryComposition.unity", () =>
            {
                string message = RunEntryAndCleanUp(
                    BoundaryObserver, completion => InteractionStageBoundaryGpu.Run(completion));

                AssertObservationOutcome(
                    message, OmniObservationOutcome.Unavailable, OmniObservationReason.ExtraSceneLoaded);
            });
        }

        /// <summary>
        /// 未保存の変更を持つ Scene では、Scene View の Probe・Overlay 回帰・入力ライフサイクル Probe は、例外
        /// （Failed と区別できない）ではなく Unavailable で始めずに終わり、何も作りません。対象外の Scene の
        /// Overlay 回帰も同じです。
        /// </summary>
        [Test]
        public void SceneViewProbes_BrokenScenePreconditions_CompleteUnavailable()
        {
            WithActiveStageScene("S01_LogicalNear.unity", () =>
            {
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

                AssertObservationOutcome(
                    RunImmediate(ProductSceneRepaintProbe.Run),
                    OmniObservationOutcome.Unavailable,
                    OmniObservationReason.DirtySceneLoaded);
                AssertObservationOutcome(
                    RunImmediate(ProductSceneLookProbe.Run),
                    OmniObservationOutcome.Unavailable,
                    OmniObservationReason.DirtySceneLoaded);
                AssertObservationOutcome(
                    RunImmediate(OmniOverlayBrgRegression.Begin),
                    OmniObservationOutcome.Unavailable,
                    OmniObservationReason.UnsupportedScene);
                AssertObservationOutcome(
                    RunImmediate(OmniOverlayBrgRegression.BeginComparisonDisplay),
                    OmniObservationOutcome.Unavailable,
                    OmniObservationReason.UnsupportedScene);
                AssertObservationOutcome(
                    RunImmediate(completion => SceneViewInputLifecycleProbe.Run("CloseKeyFirst", completion)),
                    OmniObservationOutcome.Unavailable,
                    OmniObservationReason.DirtySceneLoaded);
            });
        }

        private static string RunImmediate(Action<Action<bool, string>> run)
        {
            int completions = 0;
            bool? succeeded = null;
            string message = null;
            run((success, result) =>
            {
                completions++;
                succeeded = success;
                message = result;
            });

            Assert.That(completions, Is.EqualTo(1), "前提が崩れた入口は、その場で 1 回だけ完了します。");
            Assert.That(succeeded, Is.False, message);
            return message;
        }

        private static void WithActiveStageScene(string fileName, Action assertion)
        {
            Scene previous = SceneManager.GetActiveScene();
            WithScene(fileName, scene =>
            {
                try
                {
                    SceneManager.SetActiveScene(scene);
                    Assert.That(SceneManager.sceneCount, Is.GreaterThan(1), "段の Scene 以外の Scene が必要です。");
                    assertion();
                }
                finally
                {
                    if (previous.IsValid() && previous.isLoaded)
                    {
                        SceneManager.SetActiveScene(previous);
                    }
                }
            });
        }

        /// <summary>
        /// 実行の入口を呼び、その場の完了を返します。入口が前提の判定を通り抜けて実際の検証を始めた場合（判定を
        /// 消した変異など）は、観測を閉じてから失敗させ、共有 Editor に実行を残しません。
        /// </summary>
        private static string RunEntryAndCleanUp(string observer, Action<Action<bool, string>> run)
        {
            int completions = 0;
            string message = null;
            run((success, result) =>
            {
                completions++;
                message = result;
            });

            if (IsObservationRunning(observer))
            {
                LogAssert.ignoreFailingMessages = true;
                FinishObservation(observer, false, "test cleanup: the entry started a real verification");
                Assert.Fail("前提が崩れているのに、入口が実際の検証を始めました。");
            }

            Assert.That(completions, Is.EqualTo(1), "前提が崩れた入口は、その場で 1 回だけ完了します。");
            return message;
        }

        private static string FinishMismatch(
            bool[] changedMask,
            int width,
            int height,
            OmniScreenOccluder[] baselineOccluders,
            OmniScreenOccluder[] actualOccluders)
        {
            return RunObservationLifecycle(BoundaryObserver, null, () =>
                InteractionStageBoundaryGpu.FinishAlignmentCaptureMismatch(
                    "Unity.Alignment.edges",
                    0.5,
                    2,
                    changedMask,
                    width,
                    height,
                    baselineOccluders,
                    actualOccluders));
        }

        // PNG の左上を原点とする矩形の中を true にした、テクスチャの下が原点の mask です。
        private static bool[] BuildTopLeftMask(int width, int height, RectInt topLeftRect)
        {
            var mask = new bool[width * height];
            for (int topY = topLeftRect.y; topY < topLeftRect.y + topLeftRect.height; topY++)
            {
                for (int x = topLeftRect.x; x < topLeftRect.x + topLeftRect.width; x++)
                {
                    mask[((height - 1 - topY) * width) + x] = true;
                }
            }

            return mask;
        }

        private static OmniObservationOutcome RecordRenderWindow(
            string observer,
            string label,
            OmniObservationWindowSample begin,
            OmniObservationWindowSample end,
            bool requireBrgAdvance,
            out string detail)
        {
            return observer == FocusObserver
                ? InteractionStageFocusGpu.RecordRenderWindow(label, begin, end, requireBrgAdvance, out detail)
                : InteractionStageBoundaryGpu.RecordRenderWindow(label, begin, end, requireBrgAdvance, out detail);
        }

        // 外部ランナーが Unity のメインウィンドウを前面にして成功した応答で、ブリッジの完了を 1 件発行します。
        private static void CompleteExternalRequest(OmniExternalInputKind kind)
        {
            OmniExternalInputBridge.CompleteForTesting(
                (ignoredSuccess, ignoredEvidence) => { },
                new OmniExternalInputResponse
                {
                    protocolVersion = 1,
                    succeeded = true,
                    failure = string.Empty,
                    requestedMainWindowHandle = 0x1001,
                    foregroundWindowHandle = 0x1001,
                },
                kind);
        }

        /// <summary>
        /// 観測の終了の前提を、実 Editor ではなく決まった値で返す読み取りです。既定は前提が保たれた Editor です
        /// （Play・コンパイル・更新が無く、前面で、Overlay は折りたたまれている）。
        /// </summary>
        private sealed class FakeObservationEditor
        {
            internal bool ApplicationActive = true;
            internal bool OverlayExpanded;
            internal bool ThrowOnCapture;

            // null でなければ、観測者が数えた描画回数の代わりにこの値を窓の値として返します。
            internal long? ObservedFrames;

            internal OmniObservationSampler Sampler => new OmniObservationSampler(Capture, Sample);

            private OmniObservationEnvironment Capture(SceneView sceneView, bool includeOcclusion)
            {
                if (ThrowOnCapture)
                {
                    throw new InvalidOperationException("fake reader failure");
                }

                return new OmniObservationEnvironment
                {
                    activeScenePath = "Assets/Fake/Stage.unity",
                    loadedScenePaths = new[] { "Assets/Fake/Stage.unity" },
                    dirtyScenePaths = Array.Empty<string>(),
                    foreground = ApplicationActive ? OmniForegroundState.Foreground : OmniForegroundState.Background,
                    hasSceneView = true,
                    omniOverlayExpanded = includeOcclusion && OverlayExpanded,
                    floatingWindowsOverSceneView = Array.Empty<string>(),
                };
            }

            private OmniObservationWindowSample Sample(Camera brgCamera, long observedFrames)
            {
                return new OmniObservationWindowSample
                {
                    applicationActive = ApplicationActive,
                    observedFrames = ObservedFrames ?? observedFrames,
                };
            }
        }

        // 実行中の観測が残っていれば、それは前の観測が状態を漏らした不具合です。
        private static void AssertNoObservationRunning()
        {
            Assert.That(InteractionStageFocusGpu.IsRunningForTesting, Is.False, "F フォーカス検証が実行中です。");
            Assert.That(InteractionStageBoundaryGpu.IsRunningForTesting, Is.False, "境界検証が実行中です。");
        }

        /// <summary>
        /// 実行と同じ開始の経路で観測を始め、<paramref name="act"/> で終わらせ、完了に渡った本文を返します。終了の前提は
        /// <paramref name="editor"/>（既定は前提が保たれた偽の Editor）から読むので、実行した Editor の状態に依りません。
        /// 終わらなかった場合も観測を閉じて、後のテストと実行へ状態を残しません。
        /// </summary>
        private static string RunObservationLifecycle(
            string observer,
            OmniExternalInputObservationWindow window,
            Action act,
            FakeObservationEditor editor = null)
        {
            OmniObservationSampler sampler = (editor ?? new FakeObservationEditor()).Sampler;
            int completions = 0;
            bool? succeeded = null;
            string message = null;
            Action<bool, string> completion = (success, result) =>
            {
                completions++;
                succeeded = success;
                message = result;
            };
            if (observer == FocusObserver)
            {
                InteractionStageFocusGpu.BeginObservationOnlyForTesting(completion, window, sampler);
            }
            else
            {
                InteractionStageBoundaryGpu.BeginObservationOnlyForTesting(completion, window, sampler);
            }

            try
            {
                act();
            }
            finally
            {
                if (IsObservationRunning(observer))
                {
                    LogAssert.ignoreFailingMessages = true;
                    FinishObservation(observer, false, "test cleanup");
                }
                window?.Close();
            }

            Assert.That(completions, Is.EqualTo(1), "完了は 1 回だけ呼ばれます。");
            Assert.That(IsObservationRunning(observer), Is.False, "Finish の後に観測が残っています。");
            Assert.That(
                succeeded,
                Is.EqualTo(message.StartsWith(
                    OmniObservationReport.MarkerPrefix + nameof(OmniObservationOutcome.Passed) + ";",
                    StringComparison.Ordinal)),
                "完了の成否はマーカー行の結果と一致します。");
            return message;
        }

        private static bool IsObservationRunning(string observer)
        {
            return observer == FocusObserver
                ? InteractionStageFocusGpu.IsRunningForTesting
                : InteractionStageBoundaryGpu.IsRunningForTesting;
        }

        private static void FinishObservation(string observer, bool succeeded, string message)
        {
            if (observer == FocusObserver)
            {
                InteractionStageFocusGpu.FinishForTesting(succeeded, message);
            }
            else
            {
                InteractionStageBoundaryGpu.FinishForTesting(succeeded, message);
            }
        }

        // 境界検証は非成功の終了を Console のエラーに 1 行残します。
        // S03 は Failed の終了をエラー、Unavailable の終了を警告として Console へ出します（F フォーカスは出しません）。
        private static void ExpectObservationErrorLog(string observer)
        {
            if (observer == BoundaryObserver)
            {
                LogAssert.Expect(LogType.Error, new Regex(@"^\[InteractionStageBoundaryGpu\] "));
            }
        }

        private static void ExpectObservationUnavailableLog(string observer)
        {
            if (observer == BoundaryObserver)
            {
                LogAssert.Expect(LogType.Warning, new Regex(@"^\[InteractionStageBoundaryGpu\] "));
            }
        }

        private static void AssertObservationOutcome(
            string message, OmniObservationOutcome expected, params OmniObservationReason[] reasons)
        {
            string firstLine = (message ?? string.Empty).Split('\n')[0];
            Assert.That(
                OmniObservationReport.TryParseMarkerLine(
                    firstLine, out OmniObservationOutcome outcome, out string[] actualReasons),
                Is.True,
                message);
            Assert.That(outcome, Is.EqualTo(expected), message);
            if (reasons.Length == 0)
            {
                Assert.That(actualReasons, Is.Empty, message);
            }
            foreach (OmniObservationReason reason in reasons)
            {
                Assert.That(actualReasons, Does.Contain(reason.ToString()), message);
            }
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
