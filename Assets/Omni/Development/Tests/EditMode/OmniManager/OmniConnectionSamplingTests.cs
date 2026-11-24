using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 接続線の本数を絞る仕組みの試験です。接続線の意味は変形前と変形後の対応を見つけることで、線が多すぎると読めなくなります
    /// (2026-11-24、CosmicScale では 1 フレームに 600 万本以上だった)。
    /// </summary>
    public sealed class OmniConnectionSamplingTests
    {
        [TestCase(131841)]
        [TestCase(146575)]
        [TestCase(126150)]
        [TestCase(13041)]
        [TestCase(2156)]
        [TestCase(13)]
        public void TheSelectedVerticesAreDistinctAndSpreadOverTheWholeMesh(int vertexCount)
        {
            const int lines = Omni.Logical.LinearReferenceMeshRenderer.ConnectionLinesPerObject;
            int stride = Omni.Logical.LinearReferenceMeshRenderer.ResolveConnectionSampleStride(vertexCount, lines);
            Assert.That(stride, Is.GreaterThan(0));

            var indices = new List<long>();
            var seen = new HashSet<long>();
            for (int i = 0; i < lines; i++)
            {
                long index = ((long)i * stride) % vertexCount;
                Assert.That(index, Is.InRange(0L, (long)vertexCount - 1));
                Assert.That(seen.Add(index), Is.True, "the same vertex was chosen twice");
                indices.Add(index);
            }

            // 頂点番号の並び(輪・列)に偏らず、全体に散らばる: 並べ替えて、隣り合う番号の最大の隙間が全体の 1/4 以下。
            indices.Sort();
            long largestGap = vertexCount - indices[indices.Count - 1] + indices[0];
            for (int i = 1; i < indices.Count; i++)
            {
                largestGap = System.Math.Max(largestGap, indices[i] - indices[i - 1]);
            }

            Assert.That(largestGap, Is.LessThanOrEqualTo(vertexCount / 4.0), "the chosen vertices are bunched together");
        }

        [Test]
        public void AMeshWithFewVerticesUsesAllOfThem()
        {
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ResolveConnectionSampleStride(
                Omni.Logical.LinearReferenceMeshRenderer.ConnectionLinesPerObject, Omni.Logical.LinearReferenceMeshRenderer.ConnectionLinesPerObject), Is.EqualTo(0));
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ResolveConnectionSampleStride(1, 12), Is.EqualTo(0));
        }

        [Test]
        public void SmallOnScreenObjectsGetOneLineAndLargeOnesGetMore()
        {
            const int cap = Omni.Logical.LinearReferenceMeshRenderer.ConnectionLinesPerObject;
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ResolveConnectionLineCount(0.0f, cap), Is.EqualTo(1), "unknown size");
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ResolveConnectionLineCount(3.0f, cap), Is.EqualTo(1), "a dot on the screen");
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ResolveConnectionLineCount(100.0f, cap), Is.EqualTo(3));
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ResolveConnectionLineCount(5000.0f, cap), Is.EqualTo(cap), "never above the cap");
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ResolveConnectionLineCount(float.PositiveInfinity, cap), Is.EqualTo(cap));
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ResolveConnectionLineCount(float.NaN, cap), Is.EqualTo(1));
        }

        [Test]
        public void TheLineBudgetIsFarBelowTheOldPerVertexCount()
        {
            // 以前は頂点 1 個につき 1 本(131,841 頂点の物 1 つで 13 万本)。今は 1 つの物で最大 12 本(選択中は 96 本)、1 フレームで 1,500 本。
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ConnectionLinesPerObject, Is.LessThanOrEqualTo(16));
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ConnectionLinesPerSelectedObject, Is.LessThanOrEqualTo(128));
            Assert.That(Omni.Logical.LinearReferenceMeshRenderer.ConnectionLinesPerFrame, Is.LessThanOrEqualTo(2000));
        }
    }
}
