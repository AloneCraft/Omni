using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 選択中の物の輪郭の円の試験です。頂点が多い物は CPU の輪郭を省くため、円と名前で何を選んでいるか示す(2026-11-24)。
    /// </summary>
    public sealed class OmniSelectionRingTests
    {
        [TestCase(0.0f)]
        [TestCase(-5.0f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void AnUnusableRadiusStaysInsideTheVisibleRange(float radius)
        {
            float clamped = Omni.Logical.LinearReferenceMeshRenderer.ClampSelectionRingRadius(radius);
            Assert.That(clamped, Is.InRange(
                Omni.Logical.LinearReferenceMeshRenderer.SelectionRingMinRadiusPoints,
                Omni.Logical.LinearReferenceMeshRenderer.SelectionRingMaxRadiusPoints));
        }

        [Test]
        public void ACosmicSizedSphereGivesAFiniteRing()
        {
            // 半径 1e22 m の球が、正面 1e23 m にある。float の 2 乗は溢れるが、比で求めるので有限になる。
            bool ok = Omni.Logical.LinearReferenceMeshRenderer.TryProjectSphereToGui(
                new float3(0.0f, 0.0f, 1.0e23f), 1.0e22f, Quaternion.identity, 60.0f, new Vector2(1000.0f, 600.0f),
                out Vector2 center, out float radiusPoints);
            Assert.IsTrue(ok);
            Assert.AreEqual(500.0f, center.x, 0.5f);
            Assert.AreEqual(300.0f, center.y, 0.5f);
            float ring = Omni.Logical.LinearReferenceMeshRenderer.ClampSelectionRingRadius(radiusPoints);
            Assert.That(ring, Is.InRange(
                Omni.Logical.LinearReferenceMeshRenderer.SelectionRingMinRadiusPoints,
                Omni.Logical.LinearReferenceMeshRenderer.SelectionRingMaxRadiusPoints));
        }
    }
}
