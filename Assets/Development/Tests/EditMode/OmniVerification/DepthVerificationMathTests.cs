using NUnit.Framework;
using UnityEngine;

namespace Omni.Verification.Tests
{
    /// <summary>製品Shaderから独立したCPU参照と辺可視化の不変条件を検証します。</summary>
    public sealed class DepthVerificationMathTests
    {
        [Test]
        public void RayTriangleIntersection_InsideFrontFace_ReturnsExpectedDistance()
        {
            bool hit = DepthVerificationMath.TryIntersectRayTriangle(
                Vector3.zero,
                Vector3.forward,
                new Vector3(-2f, -2f, 10f),
                new Vector3(0f, 2f, 10f),
                new Vector3(2f, -2f, 10f),
                out float distance);

            Assert.That(hit, Is.True);
            Assert.That(distance, Is.EqualTo(10f).Within(1.0e-5f));
        }

        [Test]
        public void NonLinearMap_EdgeMidpoint_DiffersFromRasterStraightMidpoint()
        {
            var settings = new RadialSettings(
                RadialMode.ThresholdLinearLog,
                RadialSettings.SeamlessRadialScale(0.47f),
                0.47f,
                0f);
            Vector3 a = new Vector3(-20f, 0f, 10f);
            Vector3 b = new Vector3(20f, 0f, 120f);
            Vector3 mappedA = DepthVerificationMath.MapWorldPoint(in settings, Vector3.zero, a);
            Vector3 mappedB = DepthVerificationMath.MapWorldPoint(in settings, Vector3.zero, b);
            Vector3 mappedLogicalMidpoint = DepthVerificationMath.MapWorldPoint(
                in settings,
                Vector3.zero,
                Vector3.Lerp(a, b, 0.5f));

            Assert.That(
                Vector3.Distance(mappedLogicalMidpoint, Vector3.Lerp(mappedA, mappedB, 0.5f)),
                Is.GreaterThan(0.01f),
                "オレンジのラスタ直線とマゼンタの個別写像曲線を区別できる配置が必要です。");
        }
    }
}
