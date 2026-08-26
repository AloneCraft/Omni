using NUnit.Framework;
using Omni.Core;
using Omni.Editor.SceneViewOrtho;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public class OrthoProjectionMathTests
    {
        private static readonly LogicalScalar HalfWidth = Scalar("16");
        private static readonly LogicalScalar HalfHeight = Scalar("9");
        private static readonly LogicalScalar HalfDepth = Scalar("9");
        private const float Smax = 2f;

        [Test]
        public void TryMapRectangleHybridLinearLog_PreservesLinearRegion()
        {
            Assert.IsTrue(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                Scalar("8"), Scalar("2.25"), HalfWidth, HalfHeight, Smax, Smax,
                out Vector2 mapped));
            Assert.That(mapped.x, Is.EqualTo(8f).Within(1e-5f));
            Assert.That(mapped.y, Is.EqualTo(2.25f).Within(1e-5f));

            Assert.IsTrue(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                HalfWidth, LogicalScalar.Zero, HalfWidth, HalfHeight, Smax, Smax,
                out mapped));
            Assert.That(mapped.x, Is.EqualTo(16f).Within(1e-5f));
        }

        [Test]
        public void TryMapRectangleHybridLinearLog_IsAxisIndependent()
        {
            Assert.IsTrue(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                Scalar("64"), LogicalScalar.Zero, HalfWidth, HalfHeight, 3f, 1.5f,
                out Vector2 yZero));
            Assert.IsTrue(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                Scalar("64"), Scalar("900"), HalfWidth, HalfHeight, 3f, 1.5f,
                out Vector2 yLarge));

            Assert.That(yLarge.x, Is.EqualTo(yZero.x).Within(1e-5f));
            Assert.Greater(yLarge.y, 9f);
        }

        [Test]
        public void TryMapRectangleHybridLinearLog_IsMonotonicAndBoundedForHugeLogicalInput()
        {
            string[] values = { "1e3", "1e6", "1e20", "1e50" };
            float previous = 16f;
            foreach (string text in values)
            {
                Assert.IsTrue(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                    Scalar(text), LogicalScalar.Zero, HalfWidth, HalfHeight, Smax, Smax,
                    out Vector2 mapped));
                Assert.Greater(mapped.x, previous);
                Assert.Less(mapped.x, HalfWidthToFloat() * Smax);
                previous = mapped.x;
            }
        }

        [Test]
        public void TryUnmapRectangleHybridLinearLog_RestoresLogicalSpatialValues()
        {
            LogicalScalar sourceX = Scalar("1600000");
            LogicalScalar sourceY = Scalar("-900000");
            Assert.IsTrue(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                sourceX, sourceY, HalfWidth, HalfHeight, Smax, Smax, out Vector2 mapped));
            Assert.IsTrue(OrthoProjectionMath.TryUnmapRectangleHybridLinearLog(
                mapped, HalfWidth, HalfHeight, Smax, Smax,
                out LogicalScalar restoredX, out LogicalScalar restoredY));

            AssertScalarNear(sourceX, restoredX, Scalar("1000"));
            AssertScalarNear(sourceY, restoredY, Scalar("1000"));
        }

        [Test]
        public void TryUnmapRectangleHybridLinearLog_RejectsAsymptote()
        {
            Assert.IsFalse(OrthoProjectionMath.TryUnmapRectangleHybridLinearLog(
                new Vector2(32f, 0f), HalfWidth, HalfHeight, Smax, Smax,
                out _, out _));
        }

        [Test]
        public void TryMapRectangleSignLog_MatchesHybridWhenSmaxMatches()
        {
            LogicalScalar x = Scalar("48");
            LogicalScalar y = Scalar("1.8");
            Assert.IsTrue(OrthoProjectionMath.TryMapRectangleSignLog(
                x, y, HalfWidth, HalfHeight, Smax, out Vector2 signLog));
            Assert.IsTrue(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                x, y, HalfWidth, HalfHeight, Smax, Smax, out Vector2 hybrid));

            Assert.That(signLog.x, Is.EqualTo(hybrid.x).Within(1e-5f));
            Assert.That(signLog.y, Is.EqualTo(hybrid.y).Within(1e-5f));
        }

        [Test]
        public void TryMapDepthBounded_PreservesSignAndOrdering()
        {
            string[] values = { "-1e50", "-100", "-1", "0", "1", "100", "1e50" };
            float previous = float.NegativeInfinity;
            foreach (string text in values)
            {
                Assert.IsTrue(OrthoProjectionMath.TryMapDepthBounded(
                    Scalar(text), HalfDepth, Smax, out float mapped));
                Assert.Greater(mapped, previous);
                previous = mapped;
            }
        }

        [Test]
        public void TryUnmapDepthBounded_RestoresLogicalValue()
        {
            LogicalScalar source = Scalar("-1000000");
            Assert.IsTrue(OrthoProjectionMath.TryMapDepthBounded(source, HalfDepth, Smax, out float mapped));
            Assert.IsTrue(OrthoProjectionMath.TryUnmapDepthBounded(mapped, HalfDepth, Smax, out LogicalScalar restored));
            AssertScalarNear(source, restored, Scalar("1000"));
        }

        [Test]
        public void InvalidInputs_FailWithoutLegacyNumericTypes()
        {
            Assert.IsFalse(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                Scalar("1"), Scalar("1"), LogicalScalar.Zero, HalfHeight, Smax, Smax,
                out _));
            Assert.IsFalse(OrthoProjectionMath.TryMapRectangleHybridLinearLog(
                Scalar("1"), Scalar("1"), HalfWidth, HalfHeight, 1f, Smax,
                out _));
            Assert.IsFalse(OrthoProjectionMath.TryMapDepthBounded(
                Scalar("1"), HalfDepth, float.NaN, out _));
        }

        private static float HalfWidthToFloat()
        {
            Assert.IsTrue(HalfWidth.TryToFloat(out float value));
            return value;
        }

        private static LogicalScalar Scalar(string text)
        {
            Assert.IsTrue(LogicalScalar.TryParse(text, out LogicalScalar value), text);
            return value;
        }

        private static void AssertScalarNear(
            in LogicalScalar expected,
            in LogicalScalar actual,
            in LogicalScalar tolerance)
        {
            Assert.IsTrue(LogicalScalar.TrySubtract(expected, actual, out LogicalScalar difference));
            if (difference.IsNegative)
            {
                Assert.IsTrue(LogicalScalar.TryNegate(difference, out difference));
            }

            Assert.IsTrue(difference <= tolerance);
        }
    }
}