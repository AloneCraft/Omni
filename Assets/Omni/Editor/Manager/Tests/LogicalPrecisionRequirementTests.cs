using System.Numerics;
using NUnit.Framework;
using Omni.Core;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Project Settings の距離・分解能から必要bit数を導く10進演算契約を検証します。
    /// </summary>
    [TestFixture]
    public sealed class LogicalPrecisionRequirementTests
    {
        [Test]
        public void RequiredIntegerBits_EvaluatesBeyondDoubleRange()
        {
            Assert.That(
                LogicalPrecisionRequirement.RequiredIntegerBits(
                    LogicalPrecisionRequirement.ObservableUniverseDiameter),
                Is.EqualTo(90));
            Assert.That(
                LogicalPrecisionRequirement.RequiredIntegerBits(
                    new DecimalMagnitude(BigInteger.One, 400)),
                Is.EqualTo(1329));
        }

        [Test]
        public void RequiredFractionalBits_EvaluatesBeyondDoubleRange()
        {
            Assert.That(
                LogicalPrecisionRequirement.RequiredFractionalBits(
                    LogicalPrecisionRequirement.PlanckLength),
                Is.EqualTo(116));
            Assert.That(
                LogicalPrecisionRequirement.RequiredFractionalBits(
                    new DecimalMagnitude(BigInteger.One, -400)),
                Is.EqualTo(1329));
        }

        [Test]
        public void RequiredBits_PreservePowerOfTwoBoundaries()
        {
            Assert.That(
                LogicalPrecisionRequirement.RequiredIntegerBits(
                    new DecimalMagnitude(new BigInteger(1024), 0)),
                Is.EqualTo(10));
            Assert.That(
                LogicalPrecisionRequirement.RequiredIntegerBits(
                    new DecimalMagnitude(new BigInteger(1025), 0)),
                Is.EqualTo(11));
            Assert.That(
                LogicalPrecisionRequirement.RequiredFractionalBits(
                    new DecimalMagnitude(new BigInteger(125), -3)),
                Is.EqualTo(3));
            Assert.That(
                LogicalPrecisionRequirement.RequiredFractionalBits(
                    new DecimalMagnitude(new BigInteger(124), -3)),
                Is.EqualTo(4));
        }

        [Test]
        public void PowerOfTwoMagnitudes_FormatBeyondDoubleRangeAsScientificNotation()
        {
            Assert.That(
                LogicalPrecisionValidation.MaxMagnitude(2113, 64).ToScientificString(4),
                Is.EqualTo("3.232e616"));
            Assert.That(
                LogicalPrecisionValidation.Resolution(2048).ToScientificString(4),
                Is.EqualTo("3.094e-617"));
            Assert.That(
                LogicalPrecisionValidation.FormatMaxMagnitudeMetres(2113, 64),
                Is.EqualTo("3.232e616 m"));
            Assert.That(
                LogicalPrecisionValidation.FormatResolutionMetres(2048),
                Is.EqualTo("3.094e-617 m"));
        }

        [Test]
        public void TryGetPowerOfTwoExponent_UsesLogicalRawBits()
        {
            Assert.That(LogicalScalar.TryParse("0.125", out LogicalScalar oneEighth), Is.True);
            Assert.That(
                LogicalPrecisionValidation.TryGetPowerOfTwoExponent(
                    oneEighth, out int exponent),
                Is.True);
            Assert.That(exponent, Is.EqualTo(-3));

            Assert.That(LogicalScalar.TryParse("0.3", out LogicalScalar nonPower), Is.True);
            Assert.That(
                LogicalPrecisionValidation.TryGetPowerOfTwoExponent(nonPower, out _),
                Is.False);
        }

        [Test]
        public void CurrentResolution_IsOneRawQuantum()
        {
            Assert.That(
                LogicalPrecisionValidation.CurrentResolution,
                Is.EqualTo(new LogicalScalar(LogicalIntRaw.One)));
            Assert.That(
                LogicalPrecisionValidation.TryGetPowerOfTwoExponent(
                    LogicalPrecisionValidation.CurrentResolution, out int exponent),
                Is.True);
            Assert.That(exponent, Is.EqualTo(-LogicalPrecision.FractionalBits));
        }
    }
}
