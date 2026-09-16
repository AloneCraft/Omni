using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;

namespace Omni.Logical
{
    /// <summary>Logical Near Clip純関数のLogical/float境界を検証します。</summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalNearClipMathTests")]
    public sealed class NearClipMathTests
    {
        private const float RenderNear = 0.3f;
        private const float LinearRadius = 10f;
        private const float VerticalFov = 60f;
        private const float Aspect = 16f / 9f;

        [Test]
        public void ViewDepthAndSignedNearDistance_Stay()
        {
            Omni.Logical.Vector3 relative = Vector(3f, 4f, 12f);
            Omni.Logical.Vector3 forward = Vector(0f, 0f, 2f);
            Assert.That(
                Omni.Logical.NearClipMath.TryGetViewDepth(
                    relative, forward, out Omni.Logical.Scalar depth),
                Is.True);
            Assert.That(depth.TryToFloat(out float depthFloat), Is.True);
            Assert.That(depthFloat, Is.EqualTo(12f));

            Assert.That(
                Omni.Logical.NearClipMath.TryGetSignedNearDistance(
                    relative, forward, Logical("10"), out Omni.Logical.Scalar signed),
                Is.True);
            Assert.That(signed.TryToFloat(out float signedFloat), Is.True);
            Assert.That(signedFloat, Is.EqualTo(2f));
        }

        [Test]
        public void HugeSharedOrigin_PreservesNanometreNearDecision()
        {
            Omni.Logical.Scalar huge = Logical("1e20");
            Omni.Logical.Scalar nano = Logical("1e-9");
            Assert.That(
                Omni.Logical.Scalar.TryAdd(huge, nano, out Omni.Logical.Scalar targetZ),
                Is.True);
            var camera = new Omni.Logical.Position3(
                new Omni.Logical.Vector3(
                    Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, huge));
            var target = new Omni.Logical.Position3(
                new Omni.Logical.Vector3(
                    Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, targetZ));
            Assert.That(
                Omni.Logical.Position3.TryDifference(
                    target, camera, out Omni.Logical.Vector3 relative),
                Is.True);

            Assert.That(
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    nano, -1, out Omni.Logical.Scalar halfNano),
                Is.True);
            Assert.That(
                Omni.Logical.NearClipMath.TryGetSignedNearDistance(
                    relative, Vector(0f, 0f, 1f), halfNano, out Omni.Logical.Scalar signed),
                Is.True);
            Assert.That(signed, Is.GreaterThan(Omni.Logical.Scalar.Zero));
        }

        [Test]
        public void PerspectiveCosMinAngle_UsesFrustumCorners()
        {
            Assert.That(
                Omni.Logical.NearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out float cosMin),
                Is.True);

            float tanV = UnityEngine.Mathf.Tan(
                VerticalFov * 0.5f * UnityEngine.Mathf.Deg2Rad);
            float expected = 1f / UnityEngine.Mathf.Sqrt(
                1f + (tanV * tanV) + (tanV * Aspect * tanV * Aspect));
            Assert.That(cosMin, Is.EqualTo(expected).Within(1.0e-6f));
        }

        [Test]
        public void OrthographicCosMinAngle_AcceptsHugeNear()
        {
            Assert.That(
                Omni.Logical.NearClipMath.TryGetOrthographicCosMinAngle(
                    Omni.Logical.Scalar.MaxValue,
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
            Omni.Logical.Scalar logicalNear = Logical("1e-9");
            RadialSettings settings = Threshold(logicalNear);
            Assert.That(
                Omni.Logical.NearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out float cosMin),
                Is.True);

            Assert.That(
                Omni.Logical.NearClipMath.IsLinearNearPlaneRegime(
                    settings, logicalNear, cosMin),
                Is.True);
            Assert.That(
                Omni.Logical.NearClipMath.TryGetSafeRenderNear(
                    settings, logicalNear, cosMin, out float safeNear),
                Is.True);
            Assert.That(
                safeNear,
                Is.EqualTo(
                    RenderNear * Omni.Logical.NearClipMath.SafeRenderNearGuard)
                    .Within(2.0e-5f));
        }

        [Test]
        public void SmoothNearRegime_IsConservativeAndReportsUnderClip()
        {
            Omni.Logical.Scalar logicalNear = Logical("0.3");
            Assert.That(logicalNear.TryToFloat(out float nearFloat), Is.True);
            float log2M = MathfLog2(RenderNear) - MathfLog2(nearFloat);
            var settings = new RadialSettings(
                RadialMode.SmoothLinearLog,
                1f,
                LinearRadius,
                log2M);
            Assert.That(
                Omni.Logical.NearClipMath.TryGetPerspectiveCosMinAngle(
                    VerticalFov, Aspect, out float cosMin),
                Is.True);

            Assert.That(
                Omni.Logical.NearClipMath.IsLinearNearPlaneRegime(
                    settings, logicalNear, cosMin),
                Is.False);
            Assert.That(
                Omni.Logical.NearClipMath.TryGetSafeRenderNear(
                    settings, logicalNear, cosMin, out float safeNear),
                Is.True);
            Assert.That(safeNear, Is.GreaterThan(0f));
            Assert.That(
                Omni.Logical.NearClipMath.TryGetCenterUnderClipRatio(
                    settings, logicalNear, cosMin, out float ratio),
                Is.True);
            Assert.That(ratio, Is.InRange(0f, 1f));
        }

        [Test]
        public void ConservativeCullingNear_OnlyRoundsDown()
        {
            Omni.Logical.Scalar small = Logical("1e-20");
            Assert.That(
                Omni.Logical.NearClipMath.ConservativeCullingNear(small),
                Is.EqualTo(small));
            Assert.That(
                Omni.Logical.NearClipMath.ConservativeCullingNear(
                    Omni.Logical.Scalar.MaxValue),
                Is.EqualTo(Omni.Logical.NearClipMath.MaximumCullingNear));
            Assert.That(
                Omni.Logical.NearClipMath.ConservativeCullingNear(
                    Omni.Logical.Scalar.Zero),
                Is.EqualTo(Omni.Logical.Scalar.Zero));
        }

        private static RadialSettings Threshold(Omni.Logical.Scalar logicalNear)
        {
            Assert.That(logicalNear.TryToFloat(out float near), Is.True);
            float log2M = MathfLog2(RenderNear) - MathfLog2(near);
            return new RadialSettings(
                RadialMode.ThresholdLinearLog,
                RadialSettings.SeamlessRadialScale(LinearRadius),
                LinearRadius,
                log2M);
        }

        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True);
            return value;
        }

        private static Omni.Logical.Vector3 Vector(float x, float y, float z)
        {
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(x, y, z), out Omni.Logical.Vector3 value),
                Is.True);
            return value;
        }

        private static float MathfLog2(float value)
        {
            return UnityEngine.Mathf.Log(value, 2f);
        }
    }
}
