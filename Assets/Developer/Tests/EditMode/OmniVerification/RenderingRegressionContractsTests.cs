using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.Mathematics;

namespace Omni.Verification.Tests
{
    /// <summary>統合描画回帰のデータ、Mask、固定時計の外部契約を検証します。</summary>
    public sealed class RenderingRegressionContractsTests
    {
        [Test]
        public void DynamicDiagnosticFeatures_DoNotClaimUnwiredBits()
        {
            RenderingRegressionFeature supported =
                RenderingRegressionSupportPolicy.DynamicDiagnosticFeatures;

            Assert.That((supported & RenderingRegressionFeature.Geometry) != 0, Is.True);
            Assert.That((supported & RenderingRegressionFeature.DepthWrite) != 0, Is.True);
            Assert.That((supported & RenderingRegressionFeature.DecalProjector) != 0, Is.True);
            Assert.That((supported & RenderingRegressionFeature.DecalReceiver) != 0, Is.True);
            Assert.That((supported & RenderingRegressionFeature.MotionVectors) != 0, Is.True);
            Assert.That((supported & RenderingRegressionFeature.VfxMotionVectors) != 0, Is.True);
            Assert.That((supported & RenderingRegressionFeature.Normals) == 0, Is.True);
            Assert.That((supported & RenderingRegressionFeature.ShadowCaster) == 0, Is.True);
            Assert.That((supported & RenderingRegressionFeature.VfxQuad) == 0, Is.True);
        }

        [Test]
        public void RadialGlobalLit_ReceivesUrpDbufferUnderDiagnosticMask()
        {
            const string path = "Assets/Developer/Verification/Core/Shaders/RadialGlobalLit.shader";
            string shader = File.ReadAllText(path);

            Assert.That(shader, Does.Contain("_DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3"));
            Assert.That(shader, Does.Contain("#pragma multi_compile _ _CLUSTER_LIGHT_LOOP"),
                "URP 17.6 Forward+ selects clustered-light variants with _CLUSTER_LIGHT_LOOP.");
            Assert.That(shader, Does.Contain("ApplyDecalToSurfaceData(input.positionCS"));
            Assert.That(shader, Does.Contain("OMNI_RADIAL_DIAGNOSTIC_DECAL_RECEIVER"));
        }

        [Test]
        public void RadialGlobalLit_AllMaterialCbuffersUseOneSrpBatcherLayout()
        {
            const string path = "Assets/Developer/Verification/Core/Shaders/RadialGlobalLit.shader";
            string shader = File.ReadAllText(path);
            MatchCollection blocks = Regex.Matches(
                shader,
                @"CBUFFER_START\(UnityPerMaterial\)(?<body>.*?)CBUFFER_END",
                RegexOptions.Singleline);

            Assert.That(blocks.Count, Is.EqualTo(5),
                "Forward, ShadowCaster, DepthOnly, DepthNormals, and MotionVectors must declare the material layout.");
            string expected = Regex.Replace(blocks[0].Groups["body"].Value, @"\s+", " ").Trim();
            foreach (Match block in blocks.Cast<Match>().Skip(1))
            {
                string actual = Regex.Replace(block.Groups["body"].Value, @"\s+", " ").Trim();
                Assert.That(actual, Is.EqualTo(expected),
                    "BRG rejects a Shader when UnityPerMaterial differs between passes.");
            }
        }

        [Test]
        public void RadialGlobalLit_DepthEqualityPassesUseForwardShaderTarget()
        {
            const string path = "Assets/Developer/Verification/Core/Shaders/RadialGlobalLit.shader";
            string shader = File.ReadAllText(path);

            AssertPassContains(shader, "ForwardLit", "#pragma target 4.5");
            AssertPassContains(shader, "DepthOnly", "#pragma target 4.5");
            AssertPassContains(shader, "DepthNormals", "#pragma target 4.5");
        }

        [Test]
        public void DefaultScales_ContainSixUniquePositiveLogicalDiameters()
        {
            var scales = RenderingRegressionDefaults.CreateScales();

            Assert.That(scales.Count, Is.EqualTo(6));
            Assert.That(scales.Select(scale => scale.id).Distinct().Count(), Is.EqualTo(6));
            Assert.That(scales.All(scale => scale.TryGetDiameter(out _)), Is.True);
            Assert.That(scales[0].diameterMeters, Is.EqualTo("0.0000001"));
            Assert.That(scales[5].definition, Does.Contain("930億光年の直径"));
        }

        [Test]
        public void DefaultCases_ContainEveryStableCaseIdExactlyOnce()
        {
            var cases = RenderingRegressionDefaults.CreateCases();

            Assert.That(cases.Count, Is.EqualTo(45));
            Assert.That(cases.Select(item => item.id).Distinct().Count(), Is.EqualTo(45));
            Assert.That(cases.Any(item => item.id == "DEP-001"), Is.True);
            Assert.That(cases.Any(item => item.id == "VFX-012"), Is.True);
            Assert.That(cases.Any(item => item.id == "ECS-002"), Is.True);
            Assert.That(cases.Any(item => item.id == "ED-004"), Is.True);
            Assert.That(cases.All(item => !string.IsNullOrWhiteSpace(item.fixtureId)), Is.True);
            Assert.That(cases.All(item => !string.IsNullOrWhiteSpace(item.trajectoryId)), Is.True);
            Assert.That(cases.All(item => item.applicablePasses.Length > 0), Is.True);
            Assert.That(cases.All(item =>
                (item.suites & RenderingRegressionSuite.Regression) != 0), Is.True);
            Assert.That(cases.Count(item =>
                (item.suites & RenderingRegressionSuite.Smoke) != 0), Is.GreaterThan(0));
            Assert.That((cases.Single(item => item.id == "VFX-003").requiredFeatures &
                RenderingRegressionFeature.VfxStrip) != 0, Is.True);
            Assert.That(cases.Single(item => item.id == "VFX-012").applicableOutputs,
                Does.Contain("URP Lit Decal"));
            // VFX-006は専用のsoft particle fixtureを、既知の深度差から求めた不透明度（色）で採点する
            Assert.That(cases.Single(item => item.id == "VFX-006").fixtureId,
                Is.EqualTo(RenderingRegressionSoftParticleFixture.FixtureName));
            Assert.That(cases.Single(item => item.id == "VFX-006").comparison,
                Is.EqualTo(RenderingRegressionComparison.Color));
        }

        [Test]
        public void RunMatrix_SmokeCoversBothRenderersNanoMaxVfxAndEcs()
        {
            var requests = RenderingRegressionRunMatrix.Create(RenderingRegressionSuite.Smoke);

            Assert.That(requests.Count, Is.EqualTo(20));
            Assert.That(requests.Count(item =>
                item.rendererMode == RenderingRegressionRenderingMode.Forward), Is.EqualTo(10));
            Assert.That(requests.Count(item =>
                item.rendererMode == RenderingRegressionRenderingMode.ForwardPlus), Is.EqualTo(10));
            Assert.That(requests.Any(item => item.presetId == "P-NANO"), Is.True);
            Assert.That(requests.Any(item => item.presetId == "P-MAX"), Is.True);
            Assert.That(requests.Any(item => item.caseId == "VFX-012"), Is.True);
            Assert.That(requests.Any(item =>
                item.executionPath == RenderingRegressionExecutionPath.EcsOmniBrg), Is.True);
            Assert.That(requests.Any(item =>
                item.executionPath == RenderingRegressionExecutionPath.EcsVfxHybrid), Is.True);
        }

        [Test]
        public void RunMatrix_ReferencesKnownInputsAndNeverSchedulesEntitiesGraphics()
        {
            var knownCases = RenderingRegressionDefaults.CreateCases().Select(item => item.id).ToHashSet();
            var knownPresets = RenderingRegressionDefaults.CreatePresets().Select(item => item.id).ToHashSet();
            var requests = new[]
            {
                RenderingRegressionSuite.Smoke,
                RenderingRegressionSuite.Regression,
                RenderingRegressionSuite.Extended,
                RenderingRegressionSuite.Performance,
            }.SelectMany(RenderingRegressionRunMatrix.Create).ToArray();

            Assert.That(requests, Is.Not.Empty);
            Assert.That(requests.All(item => knownCases.Contains(item.caseId)), Is.True);
            Assert.That(requests.All(item => knownPresets.Contains(item.presetId)), Is.True);
            Assert.That(requests.All(item => item.instanceCount > 0), Is.True);
            Assert.That(requests.All(item =>
                item.executionPath != RenderingRegressionExecutionPath.EntitiesGraphics), Is.True);
            Assert.That(RenderingRegressionRunMatrix.PerformanceInstanceCounts,
                Is.EqualTo(new[] { 1, 100, 1_000, 10_000, 100_000 }));
        }

        [Test]
        public void RunMatrix_PlacesForwardAndForwardPlusAdjacentForSameStateABCapture()
        {
            foreach (RenderingRegressionSuite suite in new[]
                     {
                         RenderingRegressionSuite.Smoke,
                         RenderingRegressionSuite.Regression,
                         RenderingRegressionSuite.Extended,
                         RenderingRegressionSuite.Performance,
                     })
            {
                var requests = RenderingRegressionRunMatrix.Create(suite);
                Assert.That(requests.Count % 2, Is.Zero, suite.ToString());
                for (int index = 0; index < requests.Count; index += 2)
                {
                    RenderingRegressionRunRequest forward = requests[index];
                    RenderingRegressionRunRequest forwardPlus = requests[index + 1];
                    Assert.That(forward.rendererMode,
                        Is.EqualTo(RenderingRegressionRenderingMode.Forward));
                    Assert.That(forwardPlus.rendererMode,
                        Is.EqualTo(RenderingRegressionRenderingMode.ForwardPlus));
                    Assert.That(forwardPlus.caseId, Is.EqualTo(forward.caseId));
                    Assert.That(forwardPlus.presetId, Is.EqualTo(forward.presetId));
                    Assert.That(forwardPlus.executionPath, Is.EqualTo(forward.executionPath));
                    Assert.That(forwardPlus.instanceCount, Is.EqualTo(forward.instanceCount));
                }
            }
        }

        [Test]
        public void MaskResolver_DependencyUnavailable_RemovesDependentAndReportsReason()
        {
            RenderingRegressionFeature supported = RenderingRegressionFeature.All;
            RenderingRegressionFeature available = RenderingRegressionFeature.All &
                ~RenderingRegressionFeature.DepthReconstruction;

            RenderingRegressionMaskResolution result = RenderingRegressionMaskResolver.Resolve(
                RenderingRegressionMaskPreset.EnableOnlySelected,
                RenderingRegressionFeature.VfxSoftParticle |
                RenderingRegressionFeature.DepthWrite |
                RenderingRegressionFeature.DepthReconstruction,
                RenderingRegressionFeature.None,
                supported,
                available);

            Assert.That(
                result.Effective & RenderingRegressionFeature.VfxSoftParticle,
                Is.EqualTo(RenderingRegressionFeature.None));
            Assert.That(result.FullyApplied, Is.False);
            Assert.That(result.Reason, Does.Contain("DepthReconstruction"));
        }

        [TestCase("Forward")]
        [TestCase("Forward+")]
        public void SupportPolicy_AcceptsOnlyForwardFamilies(string renderer)
        {
            Assert.That(RenderingRegressionSupportPolicy.TryParseRendererMode(
                renderer, out _, out string reason), Is.True, reason);
        }

        [TestCase("Deferred")]
        [TestCase("Deferred+")]
        [TestCase("GBuffer")]
        public void SupportPolicy_RejectsDeferredAndGBuffer(string renderer)
        {
            Assert.That(RenderingRegressionSupportPolicy.TryParseRendererMode(
                renderer, out _, out string reason), Is.False);
            Assert.That(reason, Does.Contain("unsupported"));
        }

        [TestCase(RenderingRegressionRenderingMode.Forward,
            RenderingRegressionDetectedRendererMode.Forward, "Forward")]
        [TestCase(RenderingRegressionRenderingMode.ForwardPlus,
            RenderingRegressionDetectedRendererMode.ForwardPlus, "Forward+")]
        public void RendererModeValidator_AcceptsOnlyMatchingForwardMode(
            RenderingRegressionRenderingMode requested,
            RenderingRegressionDetectedRendererMode configured,
            string expectedActual)
        {
            RenderingRegressionRendererModeObservation result =
                RenderingRegressionRendererModeValidator.EvaluateConfiguredMode(
                    requested, configured, "RendererData");

            Assert.That(result.Status, Is.EqualTo(RenderingRegressionStatus.NotRun));
            Assert.That(result.Verified, Is.True);
            Assert.That(result.ActualModeName, Is.EqualTo(expectedActual));
            Assert.That(result.RendererDataName, Is.EqualTo("RendererData"));
        }

        [Test]
        public void RendererModeValidator_RejectsRequestedModeMismatch()
        {
            RenderingRegressionRendererModeObservation result =
                RenderingRegressionRendererModeValidator.EvaluateConfiguredMode(
                    RenderingRegressionRenderingMode.ForwardPlus,
                    RenderingRegressionDetectedRendererMode.Forward,
                    "ForwardRenderer");

            Assert.That(result.Status, Is.EqualTo(RenderingRegressionStatus.Unsupported));
            Assert.That(result.Verified, Is.True);
            Assert.That(result.ActualModeName, Is.EqualTo("Forward"));
            Assert.That(result.Reason, Does.Contain("Requested Forward+"));
        }

        [TestCase(RenderingRegressionDetectedRendererMode.Deferred, "Deferred")]
        [TestCase(RenderingRegressionDetectedRendererMode.DeferredPlus, "Deferred+")]
        public void RendererModeValidator_RejectsDeferredWithoutAcceptingFallback(
            RenderingRegressionDetectedRendererMode configured,
            string configuredName)
        {
            RenderingRegressionRendererModeObservation result =
                RenderingRegressionRendererModeValidator.EvaluateConfiguredMode(
                    RenderingRegressionRenderingMode.Forward,
                    configured,
                    "DeferredRenderer");

            Assert.That(result.Status, Is.EqualTo(RenderingRegressionStatus.Unsupported));
            Assert.That(result.Verified, Is.False);
            Assert.That(result.ConfiguredModeName, Is.EqualTo(configuredName));
            Assert.That(result.ActualModeName, Is.Empty);
            Assert.That(result.Reason, Does.Contain("fallback"));
        }

        [Test]
        public void ExpectedPlane_HugeAbsoluteTranslationPreservesDistanceAndPoint()
        {
            var center = Position("100000000000000000000", "-200000000000000000000",
                "300000000000000000000");
            var origin = Offset(center, new float3(0f, 0f, -10f));
            var hit = RenderingRegressionExpectedGeometry.EvaluatePlane(
                origin, Vector(0f, 0f, 1f), center, Vector(0f, 0f, 1f));

            Assert.That(hit.Status, Is.EqualTo(RenderingRegressionIntersectionStatus.Hit));
            Assert.That(hit.Distance, Is.EqualTo(Scalar("10")));
            Assert.That(hit.Point, Is.EqualTo(center));
        }

        [Test]
        public void ExpectedTriangle_HugeAbsolutePositionSeparatesHitAndMiss()
        {
            var center = Position("100000000000000000000", "200000000000000000000",
                "300000000000000000000");
            var a = Offset(center, new float3(-2f, -2f, 0f));
            var b = Offset(center, new float3(2f, -2f, 0f));
            var c = Offset(center, new float3(0f, 2f, 0f));
            var direction = Vector(0f, 0f, 1f);

            var hit = RenderingRegressionExpectedGeometry.EvaluateTriangle(
                Offset(center, new float3(0f, 0f, -10f)), direction, a, b, c);
            var miss = RenderingRegressionExpectedGeometry.EvaluateTriangle(
                Offset(center, new float3(10f, 10f, -10f)), direction, a, b, c);

            Assert.That(hit.Status, Is.EqualTo(RenderingRegressionIntersectionStatus.Hit));
            Assert.That(hit.Distance, Is.EqualTo(Scalar("10")));
            Assert.That(miss.Status, Is.EqualTo(RenderingRegressionIntersectionStatus.Miss));
        }

        [Test]
        public void ExpectedTriangle_DegenerateInputIsInvalidRatherThanPass()
        {
            var center = Position("0", "0", "0");
            var a = Offset(center, new float3(-1f, 0f, 0f));
            var b = Offset(center, new float3(1f, 0f, 0f));
            var result = RenderingRegressionExpectedGeometry.EvaluateTriangle(
                Offset(center, new float3(0f, 0f, -1f)), Vector(0f, 0f, 1f), a, b, b);

            Assert.That(result.Status,
                Is.EqualTo(RenderingRegressionIntersectionStatus.Invalid));
        }

        [Test]
        public void ExpectedAabb_HugeAbsolutePositionReturnsNearestSurface()
        {
            var center = Position("-100000000000000000000", "200000000000000000000",
                "300000000000000000000");
            var minimum = Offset(center, new float3(-1f, -1f, -1f));
            var maximum = Offset(center, new float3(1f, 1f, 1f));
            var direction = Vector(0f, 0f, 1f);

            var hit = RenderingRegressionExpectedGeometry.EvaluateAabb(
                Offset(center, new float3(0f, 0f, -10f)), direction, minimum, maximum);
            var miss = RenderingRegressionExpectedGeometry.EvaluateAabb(
                Offset(center, new float3(2f, 0f, -10f)), direction, minimum, maximum);

            Assert.That(hit.Status, Is.EqualTo(RenderingRegressionIntersectionStatus.Hit));
            Assert.That(hit.Distance, Is.EqualTo(Scalar("9")));
            Assert.That(miss.Status, Is.EqualTo(RenderingRegressionIntersectionStatus.Miss));
        }

        [Test]
        public void Clock_MultipleCamerasInOneFrame_AdvanceSimulationOnce()
        {
            var clock = new RenderingRegressionClock();
            clock.Play();

            Assert.That(clock.AdvanceFrame(42UL, 1d / 60d), Is.True);
            Assert.That(clock.AdvanceFrame(42UL, 1d / 60d), Is.False);
            Assert.That(clock.AdvanceFrame(43UL, 1d / 60d), Is.True);
            Assert.That(clock.StepIndex, Is.EqualTo(2));
            Assert.That(clock.TimeSeconds, Is.EqualTo(2d / 60d).Within(1.0e-12d));
        }

        [Test]
        public void ExecutionContext_UsesCasePresetAndScaleWithoutNarrowingLogicalDiameter()
        {
            RenderingRegressionCase regressionCase = RenderingRegressionDefaults.CreateCases()
                .Single(item => item.id == "SCL-001");
            RenderingRegressionPreset preset = RenderingRegressionDefaults.CreatePresets()
                .Single(item => item.id == "P-MAX");
            RenderingRegressionScale scale = RenderingRegressionDefaults.CreateScales()
                .Single(item => item.id == "S5");

            Assert.That(RenderingRegressionExecutionContext.TryCreate(
                regressionCase, preset, scale, out var context, out string reason),
                Is.True, reason);
            Assert.That(context.Diameter,
                Is.EqualTo(Scalar("879847933949034400000000000")));
            Assert.That(context.LogicalNear, Is.EqualTo(Scalar("1")));
            Assert.That(context.LogicalFar, Is.GreaterThan(context.Diameter));
            Assert.That(context.FixtureId, Is.EqualTo("ReferenceDiameter"));
            Assert.That(context.TrajectoryId, Is.EqualTo("ScaleSequence"));
        }

        [Test]
        public void RunMatrix_RuntimeSuitesExcludeEditorOnlyCases()
        {
            var requests = RenderingRegressionRunMatrix.Create(RenderingRegressionSuite.Regression);

            Assert.That(requests, Is.Not.Empty);
            Assert.That(requests.Any(item => item.caseId.StartsWith("ED-")), Is.False);
        }

        private static Omni.Logical.Scalar Scalar(string value)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(value, out var result), Is.True, value);
            return result;
        }

        private static void AssertPassContains(
            string shader,
            string passName,
            string expected)
        {
            int name = shader.IndexOf(
                $"Name \"{passName}\"",
                System.StringComparison.Ordinal);
            Assert.That(name, Is.GreaterThanOrEqualTo(0), passName);
            int end = shader.IndexOf("ENDHLSL", name, System.StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(name), passName);
            Assert.That(
                shader.Substring(name, end - name),
                Does.Contain(expected),
                $"{passName} must use the same shader target as Forward so fragment SV_Depth " +
                "remains bit-compatible with URP depth priming Equal.");
        }

        private static Omni.Logical.Position3 Position(string x, string y, string z) =>
            new(new Omni.Logical.Vector3(Scalar(x), Scalar(y), Scalar(z)));

        private static Omni.Logical.Vector3 Vector(float x, float y, float z)
        {
            Assert.That(Omni.Logical.Vector3.TryFromFloat3(
                new float3(x, y, z), out var result), Is.True);
            return result;
        }

        private static Omni.Logical.Position3 Offset(
            in Omni.Logical.Position3 origin, float3 offset)
        {
            Assert.That(Omni.Logical.Vector3.TryFromFloat3(offset, out var logicalOffset), Is.True);
            Assert.That(Omni.Logical.Position3.TryAdd(origin, logicalOffset, out var result), Is.True);
            return result;
        }
    }
}
