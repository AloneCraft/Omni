using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 客観の矩形選択が使う、Logical の相対位置から画面の円を求める計算の試験です。
    /// 2026-11-24、CosmicHierarchy で、画面に写っている物を矩形で囲んでも選ばれなかった
    /// (GPU の ID 描画が客観で 0 件、変形前の物理の箱が 89 個中 55 個で取れなかった)。
    /// </summary>
    public sealed class OmniLogicalMarqueeTests
    {
        private static readonly Vector2 View = new Vector2(800.0f, 600.0f);

        [Test]
        public void ASphereStraightAheadProjectsToTheViewCenter()
        {
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.TryProjectSphereToGui(
                new float3(0.0f, 0.0f, 10.0f), 1.0f, Quaternion.identity, 60.0f, View, out Vector2 center, out float radius), Is.True);
            Assert.AreEqual(400.0f, center.x, 0.01f);
            Assert.AreEqual(300.0f, center.y, 0.01f);
            Assert.That(radius, Is.GreaterThan(0.0f));
        }

        [Test]
        public void AboveTheAxisIsUpOnTheScreen()
        {
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.TryProjectSphereToGui(
                new float3(0.0f, 3.0f, 10.0f), 0.0f, Quaternion.identity, 60.0f, View, out Vector2 center, out _), Is.True);
            Assert.That(center.y, Is.LessThan(300.0f), "the GUI y axis points down");
        }

        [Test]
        public void ACosmicScaleSphereDoesNotOverflow()
        {
            // 銀河(半径 10²¹ m)が 10²³ m の先にある。距離の 2 乗は float の上限を超えるが、半径と距離の比から求める。
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.TryProjectSphereToGui(
                new float3(0.0f, 0.0f, 1.0e23f), 1.0e21f, Quaternion.identity, 60.0f, View, out Vector2 center, out float radius), Is.True);
            Assert.AreEqual(400.0f, center.x, 0.01f);
            Assert.That(float.IsFinite(radius) && radius > 0.0f, Is.True);
        }

        [Test]
        public void BehindOrInsideIsNotSelectable()
        {
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.TryProjectSphereToGui(
                new float3(0.0f, 0.0f, -10.0f), 1.0f, Quaternion.identity, 60.0f, View, out _, out _), Is.False, "behind the eye");
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.TryProjectSphereToGui(
                new float3(0.0f, 0.0f, 5.0f), 10.0f, Quaternion.identity, 60.0f, View, out _, out _), Is.False, "the eye is inside (a background object)");
        }

        [Test]
        public void TheCircleRectTestTouchesAndMisses()
        {
            var rect = new Rect(100.0f, 100.0f, 50.0f, 50.0f);
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.CircleIntersectsRect(new Vector2(125.0f, 125.0f), 0.0f, rect), Is.True, "a point inside");
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.CircleIntersectsRect(new Vector2(200.0f, 125.0f), 10.0f, rect), Is.False, "too far to touch");
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.CircleIntersectsRect(new Vector2(160.0f, 125.0f), 15.0f, rect), Is.True, "the edge reaches into the rect");
        }
    }
}
