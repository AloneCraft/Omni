using NUnit.Framework;
using Omni.Core;
using Omni.Editor.SceneViewOrtho;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public class OrthographicViewSettingsTests
    {
        private static readonly Omni.Logical.Scalar HalfWidth = Scalar("16");
        private static readonly Omni.Logical.Scalar HalfHeight = Scalar("9");
        private static readonly Omni.Logical.Scalar HalfDepth = Scalar("9");

        private static OrthographicViewSettings Make()
        {
            return new OrthographicViewSettings(HalfWidth, HalfHeight, HalfDepth);
        }

        [Test]
        public void TryMap_IdentityWithinCentralRegion()
        {
            OrthographicViewSettings settings = Make();
            Omni.Logical.Vector3 relative = new(Scalar("8"), Scalar("4.5"), Scalar("4.5"));

            Assert.IsTrue(settings.TryMap(relative, out Vector3 mapped));
            Assert.That(mapped.x, Is.EqualTo(8f).Within(1e-5f));
            Assert.That(mapped.y, Is.EqualTo(4.5f).Within(1e-5f));
            Assert.That(mapped.z, Is.EqualTo(4.5f).Within(1e-5f));
        }

        [Test]
        public void TryMap_TryUnmap_RoundTripsValues()
        {
            Omni.Logical.Vector3[] relatives =
            {
                new(Scalar("1.6"), Scalar("0.9"), Scalar("0.9")),
                new(Scalar("16"), Scalar("4.5"), Scalar("18")),
                new(Scalar("1600000"), Scalar("900000"), Scalar("-900000")),
                new(Scalar("-48"), Scalar("-27"), Scalar("-27")),
            };

            OrthographicViewSettings settings = Make();
            foreach (Omni.Logical.Vector3 relative in relatives)
            {
                Assert.IsTrue(settings.TryMap(relative, out Vector3 mapped));
                Assert.IsTrue(settings.TryUnmap(mapped, out Omni.Logical.Vector3 restored));
                AssertVectorNear(relative, restored, Scalar("1000"));
            }
        }

        [Test]
        public void TryMap_HugeDistance_ProducesFiniteDrawPosition()
        {
            OrthographicViewSettings settings = Make();
            Omni.Logical.Vector3 relative = new(Scalar("1e28"), Scalar("1e28"), Scalar("-1e28"));

            Assert.IsTrue(settings.TryMap(relative, out Vector3 mapped));
            Assert.IsTrue(float.IsFinite(mapped.x));
            Assert.IsTrue(float.IsFinite(mapped.y));
            Assert.IsTrue(float.IsFinite(mapped.z));
        }

        [Test]
        public void Default_HasPositiveDimensions()
        {
            OrthographicViewSettings settings = OrthographicViewSettings.Default;
            Assert.IsTrue(settings.LinearHalfWidth > Omni.Logical.Scalar.Zero);
            Assert.IsTrue(settings.LinearHalfHeight > Omni.Logical.Scalar.Zero);
            Assert.IsTrue(settings.HalfDepth > Omni.Logical.Scalar.Zero);
            Assert.Greater(settings.SmaxX, 1f);
            Assert.Greater(settings.SmaxY, 1f);
            Assert.Greater(settings.SmaxZ, 1f);
        }

        [Test]
        public void InvalidValues_FallBackToDefaults()
        {
            OrthographicViewSettings settings = new(
                Scalar("-1"),
                Omni.Logical.Scalar.Zero,
                Scalar("-5"),
                0.5f);

            Assert.IsTrue(settings.LinearHalfWidth > Omni.Logical.Scalar.Zero);
            Assert.IsTrue(settings.LinearHalfHeight > Omni.Logical.Scalar.Zero);
            Assert.IsTrue(settings.HalfDepth > Omni.Logical.Scalar.Zero);
            Assert.AreEqual(OrthographicViewSettings.DefaultSmax, settings.SmaxX);
        }

        [Test]
        public void QMax_DefaultsAndInvalidValuesFallBack()
        {
            OrthographicViewSettings settings = Make();
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, settings.QMaxX);
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, settings.QMaxY);
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, settings.QMaxZ);

            OrthographicViewSettings invalid = new(
                HalfWidth,
                HalfHeight,
                HalfDepth,
                qMaxX: Omni.Logical.Scalar.Zero,
                qMaxY: Omni.Logical.Scalar.One,
                qMaxZ: Scalar("-1"));
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, invalid.QMaxX);
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, invalid.QMaxY);
            Assert.AreEqual(OrthographicViewSettings.DefaultQMax, invalid.QMaxZ);
        }

        [Test]
        public void SmaxCurve_FallsBackWhenQMaxIsTooSmall()
        {
            OrthographicViewSettings settings = new(
                HalfWidth,
                HalfHeight,
                HalfDepth,
                smaxX: 50f,
                qMaxX: Scalar("2"));

            Assert.AreEqual(OrthographicViewSettings.DefaultSmax, settings.SmaxCurveX);
        }

        [Test]
        public void TryMap_ReachesSmaxVisualAtQMax()
        {
            Omni.Logical.Scalar qMax = Scalar("1e20");
            OrthographicViewSettings settings = new(
                HalfWidth,
                HalfHeight,
                HalfDepth,
                qMaxX: qMax,
                qMaxY: qMax,
                qMaxZ: qMax);
            Assert.IsTrue(Omni.Logical.Scalar.TryMultiply(HalfWidth, qMax, out Omni.Logical.Scalar relativeX));

            Assert.IsTrue(settings.TryMap(
                new Omni.Logical.Vector3(relativeX, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                out Vector3 mapped));
            Assert.That(mapped.x / 16f, Is.EqualTo(settings.SmaxX).Within(1e-4f));
        }

        [Test]
        public void TryMap_QMax_IsMonotonicAndBounded()
        {
            Omni.Logical.Scalar qMax = Scalar("1e20");
            OrthographicViewSettings settings = new(
                HalfWidth,
                HalfHeight,
                HalfDepth,
                qMaxX: qMax,
                qMaxY: qMax,
                qMaxZ: qMax);
            string[] qTexts = { "1", "1e3", "1e10", "1e20" };
            float previous = 0f;
            foreach (string text in qTexts)
            {
                Omni.Logical.Scalar q = Scalar(text);
                Assert.IsTrue(Omni.Logical.Scalar.TryMultiply(HalfWidth, q, out Omni.Logical.Scalar relativeX));
                Assert.IsTrue(settings.TryMap(
                    new Omni.Logical.Vector3(relativeX, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                    out Vector3 mapped));
                float normalized = mapped.x / 16f;
                Assert.GreaterOrEqual(normalized, previous);
                Assert.LessOrEqual(normalized, settings.SmaxX + 1e-4f);
                previous = normalized;
            }
        }

        private static Omni.Logical.Scalar Scalar(string text)
        {
            Assert.IsTrue(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), text);
            return value;
        }

        private static void AssertVectorNear(
            in Omni.Logical.Vector3 expected,
            in Omni.Logical.Vector3 actual,
            in Omni.Logical.Scalar tolerance)
        {
            AssertScalarNear(expected.X, actual.X, tolerance);
            AssertScalarNear(expected.Y, actual.Y, tolerance);
            AssertScalarNear(expected.Z, actual.Z, tolerance);
        }

        private static void AssertScalarNear(
            in Omni.Logical.Scalar expected,
            in Omni.Logical.Scalar actual,
            in Omni.Logical.Scalar tolerance)
        {
            Assert.IsTrue(Omni.Logical.Scalar.TrySubtract(expected, actual, out Omni.Logical.Scalar difference));
            if (difference.IsNegative)
            {
                Assert.IsTrue(Omni.Logical.Scalar.TryNegate(difference, out difference));
            }

            Assert.IsTrue(difference <= tolerance);
        }
    }
}
