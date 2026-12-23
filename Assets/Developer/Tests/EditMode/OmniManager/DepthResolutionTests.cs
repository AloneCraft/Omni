using System;
using System.IO;
using NUnit.Framework;
using Omni.Verification;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class DepthResolutionTests
    {
        [TestCase(8)]
        [TestCase(16)]
        public void PhaseGrid_LinearInterpolationUsesItsOwnQuantizationPhase(int bins)
        {
            double far = Math.Pow(2, 95);
            foreach (string mode in new[] { "d16", "d24", "d32" })
            {
                var grid = new DepthPhaseGrid(mode, 50000, .1f, far, 0, bins);
                var record = DepthPhaseGrid.Parse(grid.Record());
                Assert.That(record.PieceBins, Is.EqualTo(bins));
                Assert.That(record.State, Is.EqualTo("Ready"));
                Assert.That(record.Histogram, Is.All.EqualTo(8));
                Assert.That(record.Offset, Is.EqualTo(grid.Offset));
                Assert.That(record.Offset, Is.Not.EqualTo(new DepthPhaseGrid(mode, 50000, .1f, far, 0).Offset));
                string prefix = grid.Record().Substring(0, grid.Record().LastIndexOf(','));
                Assert.Throws<FormatException>(() => DepthPhaseGrid.Parse(prefix + ",12"));
            }
            // Within a linear segment a log-space midpoint decodes to the arithmetic mean.
            double left = 1 + 3d / bins, right = 1 + 4d / bins;
            double midpoint = .5 * (Math.Log(left) + Math.Log(right));
            Assert.That(DepthPhaseGrid.InversePiece(midpoint, bins),
                Is.EqualTo((left + right) / 2).Within(1e-14));
        }

        [TestCase("standard")]
        [TestCase("standard24")]
        [TestCase("d16")]
        [TestCase("d24")]
        [TestCase("d32")]
        public void PhaseGrid_CoversFractionalBinsWithoutRequiringDistinctDepths(string mode)
        {
            bool standard = mode.StartsWith("standard", StringComparison.Ordinal);
            double far = standard ? 100000 : Math.Pow(2, 95);
            var grid = new DepthPhaseGrid(mode, 50000, .1f, far, 0);
            var record = DepthPhaseGrid.Parse(grid.Record());
            Assert.That(record.State, Is.EqualTo("Ready"));
            Assert.That(record.Histogram, Is.All.EqualTo(8));
            for (int i = 0; i < 128; i++)
            {
                Assert.That(record.Matches(i, grid.Offset[i], 50000d - grid.Offset[i]), Is.True);
                Assert.That(record.Matches(i, grid.Offset[(i+1)%128], 50000d - grid.Offset[i]), Is.False);
            }
            if (mode != "d16") return;
            var indices = new System.Collections.Generic.HashSet<int>();
            foreach (float x in grid.Offset)
                indices.Add((int)Math.Round(65534 * Math.Log((50000d - x) / .1f) / Math.Log(far / .1f)));
            Assert.That(indices.Count, Is.InRange(1, 2));
            Assert.That(record.Step, Is.EqualTo(52.024152624).Within(.000001));
            Assert.That(new DepthPhaseGrid(mode, 50000, .1f, far, 12).Offset, Is.EqualTo(grid.Offset));
        }

        [Test]
        public void PhaseGrid_SeparatesStandardD16BackgroundFromValidDepth()
        {
            var grid = new DepthPhaseGrid("standard16", 50000, .1f, 100000, 0);
            Assert.That(DepthPhaseGrid.Parse(grid.Record()).State, Is.EqualTo("ClearCodeLimit"));
            Assert.That(grid.Matches(0, 0, 50000), Is.False);
            Assert.That(new DepthPhaseGrid("standard16", 50, .1f, 100000, 0).State, Is.EqualTo("Ready"));
        }

        [Test]
        public void PhaseReplay_RejectsMissingIterationsAndIncorrectIntermediateBounds()
        {
            foreach (double threshold in new[] { DepthErrorMetric.Practical, DepthErrorMetric.HighQuality })
            {
                var extra = new DepthPhaseReplay(threshold);
                extra.Verify(0,0,.5,0,double.NaN,"Control",false,50000);
                extra.Verify(1,1,.1,1,double.NaN,"Searching",false,50000);
                extra.Verify(2,2,threshold,1,2,"Searching",false,50000);
            }
            var replay = new DepthPhaseReplay();
            replay.Verify(0,0,.5,0,double.NaN,"Control",false,50000);
            Assert.Throws<FormatException>(() => replay.Verify(2,1,.25,0,1,"Searching",false,50000));
            replay.Verify(1,1,.25,0,1,"Searching",false,50000);
            Assert.Throws<FormatException>(() => replay.Verify(2,.5,.4,0,1,"Searching",false,50000));
        }

        [Test]
        public void PhaseGrid_DistinguishesClippingFromQuantizationAtOneAU()
        {
            const double distance = 149597870700;
            foreach (string mode in DepthPhaseGrid.Modes)
            {
                bool standard = mode.StartsWith("standard", StringComparison.Ordinal);
                double scale = standard ? 1 : 50000 / distance;
                var grid = new DepthPhaseGrid(mode, distance, .1f / scale,
                    standard ? 100000 : Math.Pow(2,95), Math.Log(scale,2));
                var parsed = DepthPhaseGrid.Parse(grid.Record());
                Assert.That(parsed.State, Is.EqualTo(standard ? "FarClip" : "Ready"));
                if (standard)
                    Assert.That(parsed.Matches(0,0,distance), Is.False);
                else
                    Assert.That(parsed.Histogram, Is.All.InRange(7,9));
            }
            Assert.Throws<ArgumentException>(() => new DepthPhaseGrid("standard", double.PositiveInfinity,.1,100000,0));
        }

        [TestCase(1.0)]
        [TestCase(-1.0)]
        public void DrawTransform_RetainsRendererDepthResidualWithoutChangingBasis(double sign)
        {
            double x = sign * 50000.001;
            double y = -sign * 50000.001;
            Assert.That(Omni.Logical.Scalar.TryFromDouble(x, out var lx), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(y, out var ly), Is.True);
            var position = new Omni.Logical.Position3(new Omni.Logical.Vector3(lx, ly, Omni.Logical.Scalar.Zero));
            var center = Omni.Logical.Position3.Zero;
            var basis = Omni.Logical.Matrix3x3.Identity;
            Assert.That(Omni.Logical.RenderPose.TryCreate(position, basis, true, out var pose), Is.True);
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreateBasisPacket(in basis, out var packet), Is.True);
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(in center, in pose, in packet, out var plain), Is.True);
            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(in center, in pose, in packet, out var residual, true), Is.True);

            Assert.That(Omni.Rendering.Radial.DrawTransform.TryCreate(in center, in pose, in packet, out var next), Is.True);
            Assert.That(next.BasisRow0, Is.EqualTo(plain.BasisRow0));
            Assert.That(next.BasisRow1, Is.EqualTo(plain.BasisRow1));
            Assert.That(next.BasisRow2, Is.EqualTo(plain.BasisRow2));
            double scale = Math.Pow(2.0, residual.RelativePositionExponent);
            Assert.That((double)residual.RelativePositionMantissa.x * scale, Is.Not.EqualTo(x).Within(0.0001));
            Assert.That(((double)residual.RelativePositionMantissa.x + residual.BasisRow0.w) * scale, Is.EqualTo(x).Within(1e-6));
            Assert.That(((double)residual.RelativePositionMantissa.y + residual.BasisRow1.w) * scale, Is.EqualTo(y).Within(1e-6));
            Assert.That(residual.BasisRow2.w, Is.Zero);
            Assert.That(residual.RelativePositionMantissa, Is.EqualTo(plain.RelativePositionMantissa));
            Assert.That(residual.RelativePositionExponent, Is.EqualTo(plain.RelativePositionExponent));
            Assert.That(residual.BasisExponent, Is.EqualTo(plain.BasisExponent));
            Assert.That((Vector3)residual.BasisRow0, Is.EqualTo((Vector3)plain.BasisRow0));
            Assert.That((Vector3)residual.BasisRow1, Is.EqualTo((Vector3)plain.BasisRow1));
            Assert.That((Vector3)residual.BasisRow2, Is.EqualTo((Vector3)plain.BasisRow2));
            Assert.That(residual.NormalRow0, Is.EqualTo(plain.NormalRow0));
            Assert.That(residual.NormalRow1, Is.EqualTo(plain.NormalRow1));
            Assert.That(residual.NormalRow2, Is.EqualTo(plain.NormalRow2));
            Assert.That(plain.BasisRow0.w, Is.Zero);
            Assert.That(plain.BasisRow1.w, Is.Zero);
            Assert.That(plain.BasisRow2.w, Is.Zero);
            Assert.That(residual.PrecisionGuaranteed, Is.EqualTo(plain.PrecisionGuaranteed));
        }

        [Test]
        public void PhaseSummarySeparatesPixelWeightingAndPreservesInputOrder()
        {
            double[] errors = { 1, 0, .25, .5 };
            int[] overlap = { 4, 1, 2, 3 };
            var s = DepthPhaseSummary.Calculate(errors, overlap);
            Assert.That(s.Count, Is.EqualTo(4));
            Assert.That(s.Mean, Is.EqualTo(.4375).Within(1e-14));
            Assert.That(s.Weighted, Is.EqualTo(.6).Within(1e-14));
            Assert.That(s.Variance, Is.EqualTo(.13671875).Within(1e-14));
            Assert.That(s.Median, Is.EqualTo(.375));
            Assert.That(s.Best, Is.Zero);
            Assert.That(s.Worst, Is.EqualTo(1d));
            Assert.That(s.P90, Is.EqualTo(.85).Within(1e-14));
            Assert.That(s.P95, Is.EqualTo(.925).Within(1e-14));
            Assert.That(s.P99, Is.EqualTo(.985).Within(1e-14));
            Assert.That(errors, Is.EqualTo(new double[] { 1, 0, .25, .5 }));
            Assert.That(overlap, Is.EqualTo(new[] { 4, 1, 2, 3 }));
        }

        [Test]
        public void PhaseSummarySinglePointHasNoDispersion()
        {
            var s = DepthPhaseSummary.Calculate(new[] { .25 }, new[] { 1 });
            Assert.That(s.Count, Is.EqualTo(1));
            Assert.That(s.Variance, Is.Zero);
            Assert.That(new[] { s.Mean, s.Weighted, s.Median, s.Best, s.Worst, s.P90, s.P95, s.P99 },
                Is.All.EqualTo(.25));
        }

        [Test]
        public void PhaseSummaryHandlesLargeEqualPixelCountsAndRepeatedErrors()
        {
            var s = DepthPhaseSummary.Calculate(new[] { .5, 0d, .5 },
                new[] { int.MaxValue, int.MaxValue, int.MaxValue });
            Assert.That(s.Count, Is.EqualTo(3));
            Assert.That(s.Median, Is.EqualTo(.5));
            Assert.That(s.Weighted, Is.EqualTo(1d / 3).Within(1e-14));
            Assert.That(s.Mean, Is.EqualTo(s.Weighted).Within(1e-14));
        }

        [Test]
        public void PhaseSummaryRejectsMissingOrUnpairedObservations()
        {
            Assert.Throws<ArgumentNullException>(() => DepthPhaseSummary.Calculate(null, new[] { 1 }));
            Assert.Throws<ArgumentNullException>(() => DepthPhaseSummary.Calculate(new[] { 0d }, null));
            Assert.Throws<ArgumentException>(() => DepthPhaseSummary.Calculate(Array.Empty<double>(), Array.Empty<int>()));
            Assert.Throws<ArgumentException>(() => DepthPhaseSummary.Calculate(new[] { 0d }, new[] { 1, 2 }));
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        [TestCase(-.01)]
        [TestCase(1.01)]
        public void PhaseSummaryRejectsInvalidError(double error)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                DepthPhaseSummary.Calculate(new[] { .25, error }, new[] { 1, 2 }));
        }

        [TestCase(0)]
        [TestCase(-1)]
        public void PhaseSummaryRejectsMissingOverlap(int pixels)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                DepthPhaseSummary.Calculate(new[] { .25, 0d }, new[] { 1, pixels }));
        }

        [Test]
        public void PhaseSummaryKeepsExactE25OnEitherSideOfASequence()
        {
            var rates = new double[128];
            var areas = new int[128];
            Array.Fill(rates, .5, 0, 64);
            Array.Fill(areas, 4225);
            for (int order = 0; order < 2; order++)
            {
                var summary = DepthPhaseSummary.Calculate(rates, areas);
                Assert.That(summary.Mean, Is.EqualTo(DepthErrorMetric.Primary));
                Assert.That(summary.Weighted, Is.EqualTo(DepthErrorMetric.Primary));
                Array.Reverse(rates);
            }
        }

        [TestCase(8, 0, 0, 0d)]
        [TestCase(8, 8, 0, .5d)] // 全画素で深度が同値なら、描画順の片方だけで奥の板が見える。
        [TestCase(8, 8, 8, 1d)] // 全画素で前後が逆転すると、両方の順で奥の板が見える。
        [TestCase(8, 1, 3, .25d)]
        [TestCase(int.MaxValue, int.MaxValue, 0, .5d)]
        [TestCase(int.MaxValue, int.MaxValue, int.MaxValue, 1d)]
        public void DepthErrorAverageIsIndependentOfDrawOrder(int overlap, int front, int back, double expected)
        {
            Assert.That(DepthErrorMetric.Average(overlap, front, back), Is.EqualTo(expected));
            Assert.That(DepthErrorMetric.Average(overlap, back, front), Is.EqualTo(expected));
        }

        [Test]
        public void DepthErrorThresholdsDistinguishOneWrongPixelAroundE25()
        {
            Assert.That(DepthErrorMetric.Primary, Is.EqualTo(.25d));
            Assert.That(DepthErrorMetric.Practical, Is.EqualTo(.05d));
            Assert.That(DepthErrorMetric.HighQuality, Is.EqualTo(.01d));
            Assert.That(DepthErrorMetric.Average(100, 20, 29), Is.LessThan(DepthErrorMetric.Primary));
            Assert.That(DepthErrorMetric.Average(100, 20, 30), Is.EqualTo(DepthErrorMetric.Primary));
            Assert.That(DepthErrorMetric.Average(100, 20, 31), Is.GreaterThan(DepthErrorMetric.Primary));
        }

        [TestCase(0, 0, 0)]
        [TestCase(-1, 0, 0)]
        [TestCase(8, -1, 1)]
        [TestCase(8, 1, -1)]
        [TestCase(8, 9, 0)]
        [TestCase(8, 0, 9)]
        public void DepthErrorRejectsInvalidPixelCounts(int overlap, int front, int back)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => DepthErrorMetric.Average(overlap, front, back));
        }

        [Test]
        public void ScanChecksBothOrdersAndRejectsReversalAfterHalf()
        {
            uint[] background = { 0, 0 }, front = { 1, 1 }, back = { 2, 2 };
            var pair = DepthPlateResult.Measure(background, front, back, new uint[] { 2, 1 },
                front, new byte[] { 1, 1 });
            Assert.That(pair.BackVisible(true), Is.EqualTo(1));
            Assert.That(pair.BackVisible(false), Is.Zero);
            DepthGapSearch.Sample Sample(double value, int wrong)
            {
                Assert.That(Omni.Logical.Scalar.TryFromDouble(value, out var gap), Is.True);
                return new DepthGapSearch.Sample(gap, wrong, pair.Overlap);
            }
            var scan = new[] { Sample(4, 0), Sample(2, pair.BackVisible(true)), Sample(1, 0) };
            Assert.That(DepthGapSearch.FromScan(scan).Status, Is.EqualTo(DepthGapSearch.Outcome.NonMonotonic));
            scan[1] = Sample(2, pair.BackVisible(false));
            Assert.That(DepthGapSearch.FromScan(scan).Status, Is.EqualTo(DepthGapSearch.Outcome.NoBoundary));
            scan[2] = Sample(1, 2);
            var search = DepthGapSearch.FromScan(scan);
            Assert.That(search.Status, Is.EqualTo(DepthGapSearch.Outcome.Measuring));
            Assert.That(search.Requested.TryToDouble(out var next), Is.True);
            Assert.That(next, Is.EqualTo(System.Math.Sqrt(2)).Within(1e-12));
        }

        [TestCase(0, .5)]
        [TestCase(100, 8)]
        public void DynamicHalfSeparationExpandsBeyondScan(int unresolved, double expected)
        {
            Assert.That(Omni.Logical.Scalar.TryFromDouble(4, out var wide), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(1, out var narrow), Is.True);
            var search = DepthGapSearch.FromScan(new[] { new DepthGapSearch.Sample(wide, unresolved, 100),
                new DepthGapSearch.Sample(narrow, unresolved, 100) }, expand:true);
            Assert.That(search.Requested.TryToDouble(out var actual), Is.True);
            Assert.That(actual, Is.EqualTo(expected));
            search.Observe(search.Requested, 50, 100);
            Assert.That(search.Status, Is.EqualTo(DepthGapSearch.Outcome.WithinBand));
            Assert.That(search.History.Count, Is.EqualTo(3));
        }

        [TestCase(.0005, DepthDistribution.Limit)]
        [TestCase(.3, DepthDistribution.Limit)]
        [TestCase(1, 1e5)]
        public void H2SpacingAndEndpoints(double near, double far)
        {
            var m = new DepthDistribution(near, far);
            double span = Math.Log(far / near);
            double ratio = (Math.Exp(span / DepthDistribution.Intervals24) - 1) /
                (Math.Exp(span / DepthDistribution.Codes) - 1);
            Assert.That(ratio, Is.EqualTo(63).Within(.001));
            foreach (int mode in new[] { 10, 16 })
            {
                int count = mode == 16 ? DepthDistribution.Intervals24 : DepthDistribution.Codes;
                int top = mode == 16 ? 0xffffff : 0x3f800000;
                int Raw(double d) => top - (int)Math.Round(m.TrialIndex(d, mode));
                Assert.That(Raw(near), Is.EqualTo(top));
                Assert.That(Raw(far), Is.EqualTo(mode == 16 ? 1 : 0x00800000));
                double step = span / count;
                int previous = top;
                for (int e = -11; e <= 95; e++)
                {
                    double boundary = Math.Pow(2, e);
                    if (boundary <= near || boundary >= far) continue;
                    foreach (double d in new[] { boundary * Math.Exp(-step), boundary, boundary * Math.Exp(step) })
                    {
                        if (d < near || d > far) continue;
                        int code = Raw(d);
                        Assert.That(code, Is.LessThan(previous));
                        previous = code;
                        double restored = near * Math.Exp((top - code) * step);
                        Assert.That(Math.Abs(Math.Log(restored / d)), Is.LessThanOrEqualTo(step / 2 + 1e-13));
                    }
                }
            }
        }

        [Test]
        public void UniformD32PreservesBoundariesAndDrawingDepth()
        {
            string folder = "TestResults/DepthResolution/" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            Directory.CreateDirectory(folder);
            using var log = new StreamWriter(Path.Combine(folder, "indices.csv"));
            var scene = EditorSceneManager.OpenPreviewScene(
                "Assets/Developer/Verification/Core/Fixtures/Depth/D08_DepthResolution.unity");
            try
            {
                var roots = scene.GetRootGameObjects();
                var probes = Array.FindAll(roots, root => root.GetComponent<DepthResolutionProbe>() != null);
                Assert.That(probes.Length, Is.EqualTo(1));
                var probe = probes[0].GetComponent<DepthResolutionProbe>();
                Assert.That(probe.enabled && probe.gameObject.activeSelf, Is.True);
                using var serialized = new SerializedObject(probe);
                var shader = serialized.FindProperty("depthShader").objectReferenceValue as Shader;
                Assert.That(shader, Is.Not.Null);
                Assert.That(shader.name, Is.EqualTo("Hidden/Omni/Verification/DepthResolution"));
                int checks = 0;
                DepthResolutionProbe.Run(shader, log, DepthResolutionProbe.Measurement.StorageAndEncoding,
                    _ => ++checks);
                Assert.That(checks, Is.EqualTo(6), "Both ranges require clear, storage and encoding.");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
