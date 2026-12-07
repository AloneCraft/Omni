using System.Linq;
using NUnit.Framework;

namespace Omni.Verification.Tests
{
    [TestFixture]
    public sealed class HubScaleDistanceInspectionTests
    {
        [Test]
        public void PatternSpecs_CoverEveryHugeAndUltraFarCombination()
        {
            HubScaleDistanceInspectionController.PatternSpec[] specs =
                HubScaleDistanceInspectionController.CreatePatternSpecs();

            Assert.That(specs, Has.Length.EqualTo(4));
            Assert.That(specs.Select(spec => (spec.Huge, spec.UltraFar)).Distinct().Count(),
                Is.EqualTo(4));
            Assert.That(specs.Count(spec => spec.Huge), Is.EqualTo(2));
            Assert.That(specs.Count(spec => spec.UltraFar), Is.EqualTo(2));
            Assert.That(specs.Select(spec => spec.Id).Distinct().Count(), Is.EqualTo(4));
        }

        [Test]
        public void PatternSpecs_PlaceCameraEightDiametersBeforeEachTarget()
        {
            foreach (HubScaleDistanceInspectionController.PatternSpec spec in
                     HubScaleDistanceInspectionController.CreatePatternSpecs())
            {
                Assert.That(
                    Omni.Logical.Vector3.TrySubtract(
                        spec.TargetPosition,
                        spec.CameraPosition,
                        out Omni.Logical.Vector3 relative),
                    Is.True);
                Assert.That(relative.X, Is.EqualTo(Omni.Logical.Scalar.Zero));
                Assert.That(
                    Omni.Logical.Scalar.TryNegate(
                        spec.Diameter,
                        out Omni.Logical.Scalar expectedY),
                    Is.True);
                Assert.That(relative.Y, Is.EqualTo(expectedY));
                Assert.That(
                    Omni.Logical.Scalar.TryParse(
                        "8",
                        out Omni.Logical.Scalar eight),
                    Is.True);
                Assert.That(
                    Omni.Logical.Scalar.TryMultiply(
                        spec.Diameter,
                        eight,
                        out Omni.Logical.Scalar expectedZ),
                    Is.True);
                Assert.That(relative.Z, Is.EqualTo(expectedZ));
            }
        }
    }
}
