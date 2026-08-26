using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Logical Near Clip純関数のLogical/float境界を検証します。</summary>
    [TestFixture]
    public sealed class LogicalNearClipMathTests
    {
        private const float RenderNear = 0.3f;
        private const float LinearRadius = 10f;
        private const float VerticalFov = 60f;
        private const float Aspect = 16f / 9f;

        [Test]
        public void ViewDepthAndSignedNearDistance_StayLogical()
        {
            LogicalVector3 relative = Vector(3f, 4f, 12f);
            LogicalVector3 forward = Vector(0f, 0f, 2f);
            Assert.That(
                LogicalNearClipMath.TryGetLogicalViewDepth(
                    relative, forward, out LogicalScalar depth),
                Is.True);
            Assert.That(depth.TryToFloat(out float depthFloat), Is.True);
            Assert.That(depthFloat, Is.EqualTo(12f));

            Assert.That(
                LogicalNearClipMath.TryGetSignedNearDistance(
                    relative, forward, Logical("10"), out LogicalScalar signed),
                Is.True);
            Assert.That(signed.TryToFloat(out float signedFloat), Is.True);
            Assert.That(signedFloat, Is.EqualTo(2f));
        }

        [Test]
        public void HugeSharedOrigin_PreservesNanometreNearDecision()
        {
            LogicalScalar huge = Logical("1e20");
            LogicalScalar nano = Logical("1e-9");
            Assert.That(
                LogicalScalar.TryAdd(huge, nano, out LogicalScalar targetZ),
                Is.True);
            var camera = new LogicalPosition3(
                new LogicalVector3(
                    LogicalScalar.Zero, LogicalScalar.Zero, huge));
            var target = new LogicalPosition3(
                new LogicalVector3(
                    LogicalScalar.Zero, LogicalScalar.Zero, targetZ));
            Assert.That(
                LogicalPosition3.TryDifference(
                    target, camera, out LogicalVector3 relative),
                Is.True);

            Assert.That(
                LogicalScalar.TryScaleByPowerOfTwo(
                    nano, -1, out LogicalScalar halfNano),
                Is.True);
            Assert.That(
                LogicalNearClipMath.TryGetSignedNearDistance(
                    relative, Vector(0f, 0f, 1f), halfNano, out LogicalScalar signed),
                Is.True);
            Assert.That(signed, Is.GreaterThan(LogicalScalar.Zero));
        }

        [Test]
        public void PerspectiveCosMinAngle_UsesFrustumCorners()
        {
            Assert.That(
                LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out float cosMin),
                Is.True);

            float tanV = UnityEngine.Mathf.Tan(
                VerticalFov * 0.5f * UnityEngine.Mathf.Deg2Rad);
            float expected = 1f / UnityEngine.Mathf.Sqrt(
                1f + (tanV * tanV) + (tanV * Aspect * tanV * Aspect));
            Assert.That(cosMin, Is.EqualTo(expected).Within(1.0e-6f));
        }

        [Test]
        public void OrthographicCosMinAngle_AcceptsHugeLogicalNear()
        {
            Assert.That(
                LogicalNearClipMath.TryGetOrthographicCosMinAngle(
                    LogicalScalar.MaxValue,
                    10f,
                    Aspect,
                    out float cosMin),
                Is.True);
            Assert.That(float.IsFinite(cosMin), Is.True);
            Assert.That(cosMin, Is.GreaterThan(0.999f));
        }

        [Test]
        public void LinearNearRegime_UsesMInsideAndSafeRenderNear()
        {
            LogicalScalar logicalNear = Logical("1e-9");
            RadialSettings settings = Threshold(logicalNear);
            Assert.That(
                LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out float cosMin),
                Is.True);

            Assert.That(
                LogicalNearClipMath.IsLinearNearPlaneRegime(
                    settings, logicalNear, cosMin),
                Is.True);
            Assert.That(
                LogicalNearClipMath.TryGetSafeRenderNear(
                    settings, logicalNear, cosMin, out float safeNear),
                Is.True);
            Assert.That(
                safeNear,
                Is.EqualTo(
                    RenderNear * LogicalNearClipMath.SafeRenderNearGuard)
                    .Within(2.0e-5f));
        }

        [Test]
        public void SmoothNearRegime_IsConservativeAndReportsUnderClip()
        {
            LogicalScalar logicalNear = Logical("0.3");
            Assert.That(logicalNear.TryToFloat(out float nearFloat), Is.True);
            float log2M = MathfLog2(RenderNear) - MathfLog2(nearFloat);
            var settings = new RadialSettings(
                RadialMode.SmoothLinearLog,
                1f,
                LinearRadius,
                log2M);
            Assert.That(
                LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out float cosMin),
                Is.True);

            Assert.That(
                LogicalNearClipMath.IsLinearNearPlaneRegime(
                    settings, logicalNear, cosMin),
                Is.False);
            Assert.That(
                LogicalNearClipMath.TryGetSafeRenderNear(
                    settings, logicalNear, cosMin, out float safeNear),
                Is.True);
            Assert.That(safeNear, Is.GreaterThan(0f));
            Assert.That(
                LogicalNearClipMath.TryGetCenterUnderClipRatio(
                    settings, logicalNear, cosMin, out float ratio),
                Is.True);
            Assert.That(ratio, Is.InRange(0f, 1f));
        }

        [Test]
        public void ConservativeCullingNear_OnlyRoundsDown()
        {
            LogicalScalar small = Logical("1e-20");
            Assert.That(
                LogicalNearClipMath.ConservativeCullingNear(small),
                Is.EqualTo(small));
            Assert.That(
                LogicalNearClipMath.ConservativeCullingNear(
                    LogicalScalar.MaxValue),
                Is.EqualTo(LogicalNearClipMath.MaximumCullingNear));
            Assert.That(
                LogicalNearClipMath.ConservativeCullingNear(
                    LogicalScalar.Zero),
                Is.EqualTo(LogicalScalar.Zero));
        }

        private static RadialSettings Threshold(LogicalScalar logicalNear)
        {
            Assert.That(logicalNear.TryToFloat(out float near), Is.True);
            float log2M = MathfLog2(RenderNear) - MathfLog2(near);
            return new RadialSettings(
                RadialMode.ThresholdLinearLog,
                RadialSettings.SeamlessRadialScale(LinearRadius),
                LinearRadius,
                log2M);
        }

        private static LogicalScalar Logical(string text)
        {
            Assert.That(LogicalScalar.TryParse(text, out LogicalScalar value), Is.True);
            return value;
        }

        private static LogicalVector3 Vector(float x, float y, float z)
        {
            Assert.That(
                LogicalVector3.TryFromFloat3(
                    new float3(x, y, z), out LogicalVector3 value),
                Is.True);
            return value;
        }

        private static float MathfLog2(float value)
        {
            return UnityEngine.Mathf.Log(value, 2f);
        }
    }
}
