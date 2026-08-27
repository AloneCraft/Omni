using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Trackball Orbitの座標投影と絶対Quaternion計算の回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniTrackballOrbitMathTests
    {
        [Test]
        public void ProjectCenterAndAspectRatioUseTheSameVirtualSphere()
        {
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(900.0f, 400.0f), 1600.0f, 800.0f, out Vector3 wide), Is.True);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(450.0f, 200.0f), 800.0f, 400.0f, out Vector3 narrow), Is.True);
            Assert.That(wide.x, Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(wide.x, Is.EqualTo(narrow.x).Within(1e-6f));
            Assert.That(wide.y, Is.EqualTo(narrow.y).Within(1e-6f));
            Assert.That(wide.z, Is.EqualTo(narrow.z).Within(1e-6f));
        }

        [Test]
        public void SphereAndHyperbolicSheetMeetContinuously()
        {
            float boundary = Mathf.Sqrt(0.5f) * 500.0f;
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(500.0f + boundary - 0.01f, 500.0f),
                    1000.0f, 1000.0f, out Vector3 inside), Is.True);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(500.0f + boundary + 0.01f, 500.0f),
                    1000.0f, 1000.0f, out Vector3 outside), Is.True);
            Assert.That(Vector3.Distance(inside, outside), Is.LessThan(1e-3f));
        }

        [Test]
        public void AbsoluteCalculationIsIndependentOfEventSplitting()
        {
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(400.0f, 300.0f), 800.0f, 600.0f, out Vector3 start), Is.True);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(520.0f, 220.0f), 800.0f, 600.0f, out Vector3 middle), Is.True);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(650.0f, 180.0f), 800.0f, 600.0f, out Vector3 end), Is.True);

            // 中間イベントで一度計算しても、最終イベントは開始ベクトルから絶対計算します。
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    start, middle, out Quaternion _, out Vector3 _, out float _), Is.True);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    start, end, out Quaternion direct, out Vector3 _, out float _), Is.True);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    start, end, out Quaternion split, out Vector3 _, out float _), Is.True);
            AssertQuaternionEquivalent(direct, split);
        }

        [Test]
        public void DiagonalDragProducesACombinedTrackballAxis()
        {
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    Vector3.forward, new Vector3(0.5f, 0.5f, 0.70710677f),
                    out Quaternion _, out Vector3 axis, out float angle), Is.True);

            Assert.That(angle, Is.GreaterThan(0.0f));
            Assert.That(Mathf.Abs(axis.x), Is.GreaterThan(0.1f));
            Assert.That(Mathf.Abs(axis.y), Is.GreaterThan(0.1f));
            Assert.That(Mathf.Abs(axis.z), Is.LessThan(1e-5f));
        }

        [Test]
        public void OppositeVectorsUseADeterministicFallbackAxis()
        {
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    Vector3.forward, Vector3.back,
                    out Quaternion first, out Vector3 firstAxis, out float firstAngle), Is.True);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    Vector3.forward, Vector3.back,
                    out Quaternion second, out Vector3 secondAxis, out float secondAngle), Is.True);

            Assert.That(firstAngle, Is.EqualTo(180.0f).Within(1e-5f));
            Assert.That(secondAngle, Is.EqualTo(firstAngle).Within(1e-5f));
            Assert.That(Vector3.Distance(firstAxis, secondAxis), Is.LessThan(1e-6f));
            AssertQuaternionEquivalent(first, second);
        }

        [Test]
        public void ReturningToTheStartReturnsToTheIdentityDelta()
        {
            Vector3 start = new Vector3(0.1f, -0.2f, 0.97f).normalized;
            Vector3 end = new Vector3(-0.45f, 0.35f, 0.82f).normalized;
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    start, end, out Quaternion forward, out Vector3 _, out float _), Is.True);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    end, start, out Quaternion backward, out Vector3 _, out float _), Is.True);

            AssertQuaternionEquivalent(backward * forward, Quaternion.identity);
        }

        [Test]
        public void ExplicitScreenCenterMakesEdgeAndCenterDragsEquivalent()
        {
            Vector2 centerA = new Vector2(400.0f, 300.0f);
            Vector2 centerB = new Vector2(700.0f, 300.0f);
            Vector2 startA = centerA + new Vector2(-80.0f, 40.0f);
            Vector2 endA = centerA + new Vector2(120.0f, -60.0f);
            Vector2 startB = centerB + new Vector2(-80.0f, 40.0f);
            Vector2 endB = centerB + new Vector2(120.0f, -60.0f);
            Assert.That(OmniNavigationMath.TryProjectTrackballPoint(startA, centerA, 1200.0f, 800.0f, out Vector3 a0), Is.True);
            Assert.That(OmniNavigationMath.TryProjectTrackballPoint(endA, centerA, 1200.0f, 800.0f, out Vector3 a1), Is.True);
            Assert.That(OmniNavigationMath.TryProjectTrackballPoint(startB, centerB, 1200.0f, 800.0f, out Vector3 b0), Is.True);
            Assert.That(OmniNavigationMath.TryProjectTrackballPoint(endB, centerB, 1200.0f, 800.0f, out Vector3 b1), Is.True);
            AssertQuaternionEquivalent(BuildRotation(a0, a1), BuildRotation(b0, b1));
        }

        [Test]
        public void UnprojectSpherePointRoundTripsWithAnExternalCenter()
        {
            const float viewportWidth = 1600.0f;
            const float viewportHeight = 900.0f;
            Vector2 center = new Vector2(1230.25f, 172.75f);
            Vector2 sourceMousePosition = center + new Vector2(-120.0f, 145.0f);

            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    sourceMousePosition, center, viewportWidth, viewportHeight, out Vector3 vector),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    vector, center, viewportWidth, viewportHeight, out Vector2 roundTripMousePosition),
                Is.True);

            Assert.That(roundTripMousePosition.x, Is.EqualTo(sourceMousePosition.x).Within(1e-4f));
            Assert.That(roundTripMousePosition.y, Is.EqualTo(sourceMousePosition.y).Within(1e-4f));
        }

        [Test]
        public void UnprojectHyperbolicPointRoundTripsWithAnExternalCenter()
        {
            const float viewportWidth = 1600.0f;
            const float viewportHeight = 900.0f;
            Vector2 center = new Vector2(-310.5f, 1180.25f);
            Vector2 sourceMousePosition = center + new Vector2(960.0f, -540.0f);

            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    sourceMousePosition, center, viewportWidth, viewportHeight, out Vector3 vector),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    vector, center, viewportWidth, viewportHeight, out Vector2 roundTripMousePosition),
                Is.True);

            Assert.That(roundTripMousePosition.x, Is.EqualTo(sourceMousePosition.x).Within(1e-3f));
            Assert.That(roundTripMousePosition.y, Is.EqualTo(sourceMousePosition.y).Within(1e-3f));
        }

        [Test]
        public void UnprojectInvalidVectorsAndViewportFailSafely()
        {
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    Vector3.zero, Vector2.zero, 100.0f, 100.0f, out Vector2 _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    new Vector3(float.NaN, 0.0f, 1.0f), Vector2.zero, 100.0f, 100.0f, out Vector2 _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    Vector3.back, Vector2.zero, 100.0f, 100.0f, out Vector2 _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    Vector3.forward, new Vector2(float.PositiveInfinity, 0.0f), 100.0f, 100.0f, out Vector2 _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryUnprojectTrackballPoint(
                    Vector3.forward, Vector2.zero, 0.0f, 100.0f, out Vector2 _),
                Is.False);
        }

        [Test]
        public void InvalidViewportAndVectorsFailSafely()
        {
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    Vector2.zero, 0.0f, 100.0f, out Vector3 _), Is.False);
            Assert.That(
                OmniNavigationMath.TryProjectTrackballPoint(
                    new Vector2(float.NaN, 0.0f), 100.0f, 100.0f, out Vector3 _), Is.False);
            Assert.That(
                OmniNavigationMath.TryBuildTrackballRotation(
                    Vector3.zero, Vector3.forward, out Quaternion _, out Vector3 _, out float _),
                Is.False);
        }

        private static Quaternion BuildRotation(Vector3 from, Vector3 to)
        {
            Assert.That(OmniNavigationMath.TryBuildTrackballRotation(
                from, to, out Quaternion rotation, out Vector3 _, out float _), Is.True);
            return rotation;
        }

        private static void AssertQuaternionEquivalent(Quaternion actual, Quaternion expected)
        {
            float absoluteDot = Mathf.Abs(Quaternion.Dot(actual, expected));
            Assert.That(absoluteDot, Is.EqualTo(1.0f).Within(1e-5f));
        }
    }
}
