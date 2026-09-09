using NUnit.Framework;
using Omni;
using Omni.Bake;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// RadialDistanceBounds が空間距離をLogical正本で計算し、
    /// 不明な範囲をカリング根拠にしないことを検証します。
    /// </summary>
    [TestFixture]
    public sealed class RadialDistanceBoundsTests
    {
        [Test]
        public void TryGetRange_PointInsideAabb_ReturnsZeroToFarthestCorner()
        {
            Omni.Logical.Aabb bounds = Bounds(
                Position("0", "0", "0"), Vector("3", "4", "0"));

            Assert.That(
                RadialDistanceBounds.TryGetRange(
                    Position("0", "0", "0"), bounds,
                    out Omni.Logical.Scalar minimum, out Omni.Logical.Scalar maximum),
                Is.True);
            Assert.That(minimum, Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(maximum, Is.EqualTo(Scalar("5")));
        }

        [Test]
        public void TryGetSquaredRange_PointInsideAabb_ReturnsRawSquares()
        {
            Omni.Logical.Aabb bounds = Bounds(
                Position("0", "0", "0"), Vector("3", "4", "0"));
            Omni.Logical.Scalar five = Scalar("5");
            Omni.Logical.WideInt expectedMaximum =
                Omni.Logical.WideInt.FromSignedProduct(five.Raw, five.Raw);

            Assert.That(
                RadialDistanceBounds.TryGetSquaredRange(
                    Position("0", "0", "0"), bounds,
                    out Omni.Logical.WideInt minimumSquared,
                    out Omni.Logical.WideInt maximumSquared),
                Is.True);
            Assert.That(minimumSquared, Is.EqualTo(Omni.Logical.WideInt.Zero));
            Assert.That(maximumSquared, Is.EqualTo(expectedMaximum));
        }

        [Test]
        public void TryGetRangeFromRegion_UsesAabbIntervalBounds()
        {
            Omni.Logical.Aabb cameraRegion = Bounds(
                Position("0", "0", "0"), Vector("1", "0", "0"));
            Omni.Logical.Aabb target = Bounds(
                Position("6", "0", "0"), Vector("1", "0", "0"));

            Assert.That(
                RadialDistanceBounds.TryGetRangeFromRegion(
                    cameraRegion, target,
                    out Omni.Logical.Scalar minimum, out Omni.Logical.Scalar maximum),
                Is.True);
            Assert.That(minimum, Is.EqualTo(Scalar("4")));
            Assert.That(maximum, Is.EqualTo(Scalar("8")));
        }

        [Test]
        public void TryGetRange_PreservesSmallOffsetAfterHugeCommonTranslation()
        {
            Omni.Logical.Aabb target = Bounds(
                Position("100000000000000000000", "0", "0"),
                Vector("1", "0", "0"));
            Omni.Logical.Position3 camera = Position("100000000000000000003", "0", "0");

            Assert.That(
                RadialDistanceBounds.TryGetRange(
                    camera, target,
                    out Omni.Logical.Scalar minimum, out Omni.Logical.Scalar maximum),
                Is.True);
            Assert.That(minimum, Is.EqualTo(Scalar("2")));
            Assert.That(maximum, Is.EqualTo(Scalar("4")));
        }

        [Test]
        public void TryGetRange_Overflow_ReturnsFalseForFailOpenCaller()
        {
            Assert.That(
                Omni.Logical.Aabb.TryCreate(
                    Position(Omni.Logical.Scalar.MaxValue, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                    new Omni.Logical.Vector3(Omni.Logical.Scalar.One, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                    out Omni.Logical.Aabb bounds),
                Is.True);

            Assert.That(
                RadialDistanceBounds.TryGetRange(
                    Omni.Logical.Position3.Zero, bounds,
                    out Omni.Logical.Scalar _, out Omni.Logical.Scalar _),
                Is.False);
        }

        [Test]
        public void TryGetSquaredRange_Overflow_ReturnsFalseForFailOpenCaller()
        {
            Assert.That(
                Omni.Logical.Aabb.TryCreate(
                    Position(Omni.Logical.Scalar.MaxValue, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                    new Omni.Logical.Vector3(Omni.Logical.Scalar.One, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero),
                    out Omni.Logical.Aabb bounds),
                Is.True);

            Assert.That(
                RadialDistanceBounds.TryGetSquaredRange(
                    Omni.Logical.Position3.Zero, bounds,
                    out Omni.Logical.WideInt _, out Omni.Logical.WideInt _),
                Is.False);
        }

        [Test]
        public void UnknownBakeValues_OptOutOfCullingAndCaching()
        {
            Omni.Rendering.Radial.BakeEntry entry = default;
            Assert.That(entry.TryGetBounds(out Omni.Logical.Aabb _), Is.False);
            Assert.That(
                entry.TryGetDistanceRange(
                    out Omni.Logical.Scalar _, out Omni.Logical.Scalar _),
                Is.False);

            Omni.Rendering.Radial.FarFieldGroup group = default;
            Assert.That(
                group.TryGetInvalidationDistance(out Omni.Logical.Scalar _),
                Is.False);

            Omni.Rendering.Radial.BakeData data = ScriptableObject.CreateInstance<Omni.Rendering.Radial.BakeData>();
            try
            {
                Assert.That(data.TryGetCameraRegion(out Omni.Logical.Aabb _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(data);
            }
        }

        private static Omni.Logical.Aabb Bounds(Omni.Logical.Position3 center, Omni.Logical.Vector3 extents)
        {
            Assert.That(Omni.Logical.Aabb.TryCreate(center, extents, out Omni.Logical.Aabb bounds), Is.True);
            return bounds;
        }

        private static Omni.Logical.Position3 Position(string x, string y, string z) =>
            Position(Scalar(x), Scalar(y), Scalar(z));

        private static Omni.Logical.Position3 Position(Omni.Logical.Scalar x, Omni.Logical.Scalar y, Omni.Logical.Scalar z) =>
            new Omni.Logical.Position3(new Omni.Logical.Vector3(x, y, z));

        private static Omni.Logical.Vector3 Vector(string x, string y, string z) =>
            new Omni.Logical.Vector3(Scalar(x), Scalar(y), Scalar(z));

        private static Omni.Logical.Scalar Scalar(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True);
            return value;
        }
    }
}
