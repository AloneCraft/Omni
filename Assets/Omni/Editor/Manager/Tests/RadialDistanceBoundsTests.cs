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
            LogicalAabb bounds = Bounds(
                Position("0", "0", "0"), Vector("3", "4", "0"));

            Assert.That(
                RadialDistanceBounds.TryGetRange(
                    Position("0", "0", "0"), bounds,
                    out LogicalScalar minimum, out LogicalScalar maximum),
                Is.True);
            Assert.That(minimum, Is.EqualTo(LogicalScalar.Zero));
            Assert.That(maximum, Is.EqualTo(Scalar("5")));
        }

        [Test]
        public void TryGetSquaredRange_PointInsideAabb_ReturnsRawSquares()
        {
            LogicalAabb bounds = Bounds(
                Position("0", "0", "0"), Vector("3", "4", "0"));
            LogicalScalar five = Scalar("5");
            LogicalWideInt expectedMaximum =
                LogicalWideInt.FromSignedProduct(five.Raw, five.Raw);

            Assert.That(
                RadialDistanceBounds.TryGetSquaredRange(
                    Position("0", "0", "0"), bounds,
                    out LogicalWideInt minimumSquared,
                    out LogicalWideInt maximumSquared),
                Is.True);
            Assert.That(minimumSquared, Is.EqualTo(LogicalWideInt.Zero));
            Assert.That(maximumSquared, Is.EqualTo(expectedMaximum));
        }

        [Test]
        public void TryGetRangeFromRegion_UsesLogicalAabbIntervalBounds()
        {
            LogicalAabb cameraRegion = Bounds(
                Position("0", "0", "0"), Vector("1", "0", "0"));
            LogicalAabb target = Bounds(
                Position("6", "0", "0"), Vector("1", "0", "0"));

            Assert.That(
                RadialDistanceBounds.TryGetRangeFromRegion(
                    cameraRegion, target,
                    out LogicalScalar minimum, out LogicalScalar maximum),
                Is.True);
            Assert.That(minimum, Is.EqualTo(Scalar("4")));
            Assert.That(maximum, Is.EqualTo(Scalar("8")));
        }

        [Test]
        public void TryGetRange_PreservesSmallOffsetAfterHugeCommonTranslation()
        {
            LogicalAabb target = Bounds(
                Position("100000000000000000000", "0", "0"),
                Vector("1", "0", "0"));
            LogicalPosition3 camera = Position("100000000000000000003", "0", "0");

            Assert.That(
                RadialDistanceBounds.TryGetRange(
                    camera, target,
                    out LogicalScalar minimum, out LogicalScalar maximum),
                Is.True);
            Assert.That(minimum, Is.EqualTo(Scalar("2")));
            Assert.That(maximum, Is.EqualTo(Scalar("4")));
        }

        [Test]
        public void TryGetRange_Overflow_ReturnsFalseForFailOpenCaller()
        {
            Assert.That(
                LogicalAabb.TryCreate(
                    Position(LogicalScalar.MaxValue, LogicalScalar.Zero, LogicalScalar.Zero),
                    new LogicalVector3(LogicalScalar.One, LogicalScalar.Zero, LogicalScalar.Zero),
                    out LogicalAabb bounds),
                Is.True);

            Assert.That(
                RadialDistanceBounds.TryGetRange(
                    LogicalPosition3.Zero, bounds,
                    out LogicalScalar _, out LogicalScalar _),
                Is.False);
        }

        [Test]
        public void TryGetSquaredRange_Overflow_ReturnsFalseForFailOpenCaller()
        {
            Assert.That(
                LogicalAabb.TryCreate(
                    Position(LogicalScalar.MaxValue, LogicalScalar.Zero, LogicalScalar.Zero),
                    new LogicalVector3(LogicalScalar.One, LogicalScalar.Zero, LogicalScalar.Zero),
                    out LogicalAabb bounds),
                Is.True);

            Assert.That(
                RadialDistanceBounds.TryGetSquaredRange(
                    LogicalPosition3.Zero, bounds,
                    out LogicalWideInt _, out LogicalWideInt _),
                Is.False);
        }

        [Test]
        public void UnknownBakeValues_OptOutOfLogicalCullingAndCaching()
        {
            RadialBakeEntry entry = default;
            Assert.That(entry.TryGetLogicalBounds(out LogicalAabb _), Is.False);
            Assert.That(
                entry.TryGetLogicalDistanceRange(
                    out LogicalScalar _, out LogicalScalar _),
                Is.False);

            RadialFarFieldGroup group = default;
            Assert.That(
                group.TryGetLogicalInvalidationDistance(out LogicalScalar _),
                Is.False);

            RadialBakeData data = ScriptableObject.CreateInstance<RadialBakeData>();
            try
            {
                Assert.That(data.TryGetCameraRegion(out LogicalAabb _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(data);
            }
        }

        private static LogicalAabb Bounds(LogicalPosition3 center, LogicalVector3 extents)
        {
            Assert.That(LogicalAabb.TryCreate(center, extents, out LogicalAabb bounds), Is.True);
            return bounds;
        }

        private static LogicalPosition3 Position(string x, string y, string z) =>
            Position(Scalar(x), Scalar(y), Scalar(z));

        private static LogicalPosition3 Position(LogicalScalar x, LogicalScalar y, LogicalScalar z) =>
            new LogicalPosition3(new LogicalVector3(x, y, z));

        private static LogicalVector3 Vector(string x, string y, string z) =>
            new LogicalVector3(Scalar(x), Scalar(y), Scalar(z));

        private static LogicalScalar Scalar(string text)
        {
            Assert.That(LogicalScalar.TryParse(text, out LogicalScalar value), Is.True);
            return value;
        }
    }
}
