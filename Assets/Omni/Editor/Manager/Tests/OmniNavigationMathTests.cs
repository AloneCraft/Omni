using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewNavigation;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniNavigationMath"/>の回帰テストです。
    /// 空間値はLogicalのまま検証し、Unity入力境界と旧診断APIだけでfloat/doubleを使います。
    /// </summary>
    [TestFixture]
    public sealed class OmniNavigationMathTests
    {
        private const float ApproachStepRatio = 1f / 0.7f;

        [Test]
        public void ResolveSpeedMultiplier()
        {
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(0, 2f),
                Is.EqualTo(1f).Within(1e-6f));
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(3, 2f),
                Is.EqualTo(8f).Within(1e-5f));
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(-2, 2f),
                Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(1, -1f),
                Is.EqualTo(OmniNavigationMath.DefaultSpeedStepRatio).Within(1e-6f));
            Assert.That(
                OmniNavigationMath.ResolveSpeedMultiplier(2, 1f),
                Is.EqualTo(
                    OmniNavigationMath.DefaultSpeedStepRatio *
                    OmniNavigationMath.DefaultSpeedStepRatio).Within(1e-5f));
        }

        [Test]
        public void AdvanceSpeedStep()
        {
            Assert.That(OmniNavigationMath.AdvanceSpeedStep(0, true, false, 2f), Is.EqualTo(1));
            Assert.That(OmniNavigationMath.AdvanceSpeedStep(0, false, true, 2f), Is.EqualTo(-1));
            Assert.That(OmniNavigationMath.AdvanceSpeedStep(5, true, true, 2f), Is.EqualTo(5));
            Assert.That(OmniNavigationMath.AdvanceSpeedStep(5, false, false, 2f), Is.EqualTo(5));
        }

        [Test]
        public void ResolveScrollSteps()
        {
            // ホイール蓄積は非空間の入力値なのでdoubleを維持します。
            int steps = OmniNavigationMath.ResolveScrollSteps(0.5d, 1d, 8, out double remaining);
            Assert.That(steps, Is.EqualTo(0));
            Assert.That(remaining, Is.EqualTo(0.5d));

            steps = OmniNavigationMath.ResolveScrollSteps(2.5d, 1d, 8, out remaining);
            Assert.That(steps, Is.EqualTo(2));
            Assert.That(remaining, Is.EqualTo(0.5d).Within(1e-9d));

            steps = OmniNavigationMath.ResolveScrollSteps(-2.5d, 1d, 8, out remaining);
            Assert.That(steps, Is.EqualTo(-2));
            Assert.That(remaining, Is.EqualTo(-0.5d).Within(1e-9d));

            steps = OmniNavigationMath.ResolveScrollSteps(100d, 1d, 3, out remaining);
            Assert.That(steps, Is.EqualTo(3));
            Assert.That(remaining, Is.EqualTo(0d));

            steps = OmniNavigationMath.ResolveScrollSteps(10d, 0d, 8, out remaining);
            Assert.That(steps, Is.EqualTo(0));
            Assert.That(remaining, Is.EqualTo(10d));
        }

        [Test]
        public void ResolveDeltaTime()
        {
            // 時刻・経過時間はdoubleのまま扱います。
            Assert.That(
                OmniNavigationMath.ResolveDeltaTime(10.5d, 10.483d, 0.25d),
                Is.EqualTo(0.017d).Within(1e-9d));
            Assert.That(
                OmniNavigationMath.ResolveDeltaTime(10d, 10d, 0.25d),
                Is.EqualTo(0d));
            Assert.That(
                OmniNavigationMath.ResolveDeltaTime(100d, 10d, 0.25d),
                Is.EqualTo(0.25d));
        }

        [Test]
        public void ResolveAutoFlightSpeed()
        {
            LogicalScalar fallback = Parse("10");
            LogicalScalar result = OmniNavigationMath.ResolveAutoFlightSpeed(
                Parse("1.16e6"), 10d, fallback);
            AssertLogicalNear(result, 116000f, 1f);

            Assert.That(
                OmniNavigationMath.ResolveAutoFlightSpeed(LogicalScalar.Zero, 10d, fallback),
                Is.EqualTo(fallback));
            Assert.That(
                OmniNavigationMath.ResolveAutoFlightSpeed(Parse("-5"), 10d, fallback),
                Is.EqualTo(fallback));
            Assert.That(
                OmniNavigationMath.ResolveAutoFlightSpeed(Parse("1000"), 0d, fallback),
                Is.EqualTo(fallback));
            Assert.That(
                OmniNavigationMath.ResolveAutoFlightSpeed(Parse("1000"), double.NaN, fallback),
                Is.EqualTo(fallback));
        }

        [Test]
        public void TryResolveDominantDollySteps_UsesSignedDominantAxis()
        {
            Assert.That(
                OmniNavigationMath.TryResolveDominantDollySteps(
                    new Vector2(80f, 10f), out double right),
                Is.True);
            Assert.That(right, Is.EqualTo(1d).Within(1e-9d));

            Assert.That(
                OmniNavigationMath.TryResolveDominantDollySteps(
                    new Vector2(-80f, 10f), out double left),
                Is.True);
            Assert.That(left, Is.EqualTo(-1d).Within(1e-9d));

            Assert.That(
                OmniNavigationMath.TryResolveDominantDollySteps(
                    new Vector2(10f, 160f), out double down),
                Is.True);
            Assert.That(down, Is.EqualTo(2d).Within(1e-9d));

            Assert.That(
                OmniNavigationMath.TryResolveDominantDollySteps(
                    new Vector2(10f, -160f), out double up),
                Is.True);
            Assert.That(up, Is.EqualTo(-2d).Within(1e-9d));
        }

        [Test]
        public void TryResolveAbsolutePanDestination_IsIndependentOfDragEventSplitting()
        {
            LogicalPosition3 startEye = new LogicalPosition3(new LogicalVector3(
                Parse("1e12"), Parse("-2e12"), Parse("3e12")));
            LogicalVector3 firstSample = new LogicalVector3(
                Parse("10"), Parse("-5"), LogicalScalar.Zero);
            LogicalVector3 finalSample = new LogicalVector3(
                Parse("40"), Parse("-20"), LogicalScalar.Zero);

            Assert.That(
                OmniNavigationMath.TryResolveAbsolutePanDestination(
                    startEye, firstSample, out LogicalPosition3 afterFirstSample),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryResolveAbsolutePanDestination(
                    startEye, finalSample, out LogicalPosition3 afterFinalSample),
                Is.True);

            Assert.That(afterFirstSample, Is.Not.EqualTo(afterFinalSample));
            Assert.That(
                afterFinalSample,
                Is.EqualTo(new LogicalPosition3(new LogicalVector3(
                    Parse("1000000000040"),
                    Parse("-2000000000020"),
                    Parse("3e12")))));
        }

        [Test]
        public void TryCreatePanRay_UsesCapturedCameraBasis()
        {
            Vector3 position = new Vector3(7f, 8f, 9f);
            Assert.That(
                OmniNavigationMath.TryCreatePanRay(
                    new Vector2(100f, 50f),
                    200f,
                    100f,
                    position,
                    Vector3.right,
                    Vector3.up,
                    Vector3.forward,
                    orthographic: false,
                    orthographicSize: 0f,
                    aspect: 2f,
                    fieldOfView: 90f,
                    out Ray perspectiveRay),
                Is.True);
            Assert.That(perspectiveRay.origin, Is.EqualTo(position));
            Assert.That(
                Vector3.Angle(perspectiveRay.direction, Vector3.forward),
                Is.LessThan(0.001f));

            Assert.That(
                OmniNavigationMath.TryCreatePanRay(
                    new Vector2(150f, 25f),
                    200f,
                    100f,
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    Vector3.forward,
                    orthographic: true,
                    orthographicSize: 10f,
                    aspect: 2f,
                    fieldOfView: 0f,
                    out Ray orthographicRay),
                Is.True);
            Assert.That(orthographicRay.origin, Is.EqualTo(new Vector3(10f, 5f, 0f)));
            Assert.That(orthographicRay.direction, Is.EqualTo(Vector3.forward));
        }

        [Test]
        public void TryResolveRadialPanRelative_PreservesMappedDragAmount()
        {
            RadialSettings curve = new RadialSettings(
                RadialMode.ThresholdLinearLog,
                radialScale: 10f,
                linearRadius: 10f);
            LogicalVector3 startRelative = new LogicalVector3(
                Parse("1e6"), LogicalScalar.Zero, LogicalScalar.Zero);

            Assert.That(
                curve.TryMap(startRelative, out Unity.Mathematics.float3 mappedStart),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryResolveRadialPanRelative(
                    curve,
                    startRelative,
                    new Vector3(-1f, 0f, 0f),
                    out LogicalVector3 resolvedRelative),
                Is.True);
            Assert.That(
                curve.TryMap(resolvedRelative, out Unity.Mathematics.float3 mappedResolved),
                Is.True);
            Assert.That(mappedResolved.x, Is.EqualTo(mappedStart.x - 1f).Within(1e-4f));
            Assert.That(mappedResolved.y, Is.EqualTo(mappedStart.y).Within(1e-4f));
            Assert.That(mappedResolved.z, Is.EqualTo(mappedStart.z).Within(1e-4f));
        }

        [Test]
        public void IsSameWheelBurst_UsesInclusiveTimeAndPointerBoundaries()
        {
            Vector2 origin = Vector2.zero;
            Assert.That(
                OmniNavigationMath.IsSameWheelBurst(0.25d, origin, new Vector2(6f, 0f)),
                Is.True);
            Assert.That(
                OmniNavigationMath.IsSameWheelBurst(0.250001d, origin, new Vector2(6f, 0f)),
                Is.False);
            Assert.That(
                OmniNavigationMath.IsSameWheelBurst(0.25d, origin, new Vector2(6.001f, 0f)),
                Is.False);
        }

        [Test]
        public void TryResolveContinuousApproachDistance_MatchesWheelCurveAndIsReversible()
        {
            LogicalScalar minimum = Parse("1e-6");
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1d, ApproachStepRatio, minimum, out LogicalScalar eightyPixels),
                Is.True);
            AssertLogicalNear(eightyPixels, 70f, 1e-3f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 0.5d, ApproachStepRatio, minimum, out LogicalScalar fortyPixels),
                Is.True);
            AssertLogicalNear(fortyPixels, Mathf.Sqrt(70f * 100f), 1e-3f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    fortyPixels, -0.5d, ApproachStepRatio, minimum, out LogicalScalar restored),
                Is.True);
            AssertLogicalNear(restored, 100f, 1e-2f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    minimum, 1d, ApproachStepRatio, minimum, out LogicalScalar clamped),
                Is.True);
            Assert.That(clamped, Is.EqualTo(minimum));
        }

        [Test]
        public void TryResolveApproachDistance()
        {
            LogicalScalar minimum = Parse("1e-6");

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1, ApproachStepRatio, minimum, out LogicalScalar oneStep),
                Is.True);
            AssertLogicalNear(oneStep, 70f, 1e-3f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("2.5e7"), 48, ApproachStepRatio, minimum, out LogicalScalar distant),
                Is.True);
            Assert.That(distant < Parse("1"), Is.True);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 5, ApproachStepRatio, minimum, out LogicalScalar approached),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    approached, -5, ApproachStepRatio, minimum, out LogicalScalar receded),
                Is.True);
            AssertLogicalNear(receded, 100f, 1e-3f);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("1"), -50, ApproachStepRatio, minimum, out LogicalScalar farther),
                Is.True);
            Assert.That(farther > Parse("1e6"), Is.True);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("-5"), 1, ApproachStepRatio, minimum, out _),
                Is.False);

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("-100"), -1, ApproachStepRatio, minimum, out LogicalScalar inside),
                Is.True);
            AssertLogicalNear(inside, -70f, 1e-3f);

            LogicalScalar distance = Parse("-274000");
            bool crossedToOutside = false;
            for (int i = 0; i < 200 && !crossedToOutside; i++)
            {
                Assert.That(
                    OmniNavigationMath.TryResolveApproachDistance(
                        distance, -1, ApproachStepRatio, minimum, out LogicalScalar next),
                    Is.True);
                Assert.That(next > distance, Is.True);
                distance = next;
                crossedToOutside = distance > LogicalScalar.Zero;
            }

            Assert.That(crossedToOutside, Is.True);
            Assert.That(distance, Is.EqualTo(minimum));

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    LogicalScalar.Zero, -1, ApproachStepRatio, minimum, out LogicalScalar fromSurface),
                Is.True);
            Assert.That(fromSurface, Is.EqualTo(minimum));

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1, 0f, minimum, out _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1, 1f, minimum, out _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    Parse("100"), 1, ApproachStepRatio, LogicalScalar.Zero, out _),
                Is.False);
        }

        [Test]
        public void TryResolveCappedApproachDistance()
        {
            LogicalScalar safeCeiling = Parse("250000");

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    Parse("100"), safeCeiling, out LogicalScalar uncapped, out LogicalScalar noExcess),
                Is.True);
            Assert.That(uncapped, Is.EqualTo(Parse("100")));
            Assert.That(noExcess, Is.EqualTo(LogicalScalar.Zero));

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    safeCeiling, safeCeiling, out LogicalScalar atCeiling, out noExcess),
                Is.True);
            Assert.That(atCeiling, Is.EqualTo(safeCeiling));
            Assert.That(noExcess, Is.EqualTo(LogicalScalar.Zero));

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    Parse("369215.5"), safeCeiling,
                    out LogicalScalar capped, out LogicalScalar excess),
                Is.True);
            Assert.That(capped, Is.EqualTo(safeCeiling));
            Assert.That(excess, Is.EqualTo(Parse("119215.5")));

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    LogicalScalar.Zero, safeCeiling, out _, out _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    Parse("100"), Parse("-1"), out _, out _),
                Is.False);
            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    Parse("-100"), safeCeiling, out _, out _),
                Is.False);
        }


        [Test]
        public void ResolveCameraDistancePrecisionCeiling()
        {
            LogicalScalar step = Parse("0.00046");
            LogicalScalar ceiling = OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(step);
            Assert.That(ceiling < Parse("131072"), Is.True);
            Assert.That(ceiling > LogicalScalar.Zero, Is.True);

            Assert.That(
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(Parse("4.286")) >
                Parse("100000"),
                Is.True);

            Assert.That(LogicalScalar.TryScaleByPowerOfTwo(step, 15, out LogicalScalar expected), Is.True);
            Assert.That(ceiling, Is.EqualTo(expected));
            Assert.That(ceiling < Parse("16"), Is.True);

            Assert.That(
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(LogicalScalar.Zero),
                Is.EqualTo(LogicalScalar.MaxValue));
            Assert.That(
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(Parse("-1")),
                Is.EqualTo(LogicalScalar.MaxValue));
        }

        [Test]
        public void ApproachCeilingComposition_MatchesReportedHugeSurfaceCase()
        {
            LogicalScalar radius = Parse("131072");
            LogicalScalar currentSurfaceDistance = Parse("0.00107");
            LogicalScalar minimum = Parse("1e-6");
            LogicalScalar safeCeiling = Parse("250000");

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    currentSurfaceDistance, -1, ApproachStepRatio, minimum,
                    out LogicalScalar newSurfaceDistance),
                Is.True);
            Assert.That(
                LogicalScalar.TryAdd(newSurfaceDistance, radius, out LogicalScalar newTotalDistance),
                Is.True);
            LogicalScalar stepMagnitude = AbsoluteDifference(
                newSurfaceDistance, currentSurfaceDistance);
            LogicalScalar precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            LogicalScalar ceiling = precisionCeiling < safeCeiling ? precisionCeiling : safeCeiling;

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    newTotalDistance, ceiling,
                    out LogicalScalar cappedTotalDistance, out LogicalScalar pivotExcess),
                Is.True);

            AssertLogicalNear(stepMagnitude, 0.00046f, 1e-5f);
            Assert.That(
                LogicalScalar.TryScaleByPowerOfTwo(radius, -23, out LogicalScalar priorFloatUlp),
                Is.True);
            Assert.That(stepMagnitude < priorFloatUlp, Is.True);
            Assert.That(precisionCeiling < safeCeiling, Is.True);
            Assert.That(cappedTotalDistance, Is.EqualTo(precisionCeiling));
            Assert.That(cappedTotalDistance < Parse("1310"), Is.True);
            Assert.That(pivotExcess > Parse("117964.8"), Is.True);

            Assert.That(
                LogicalScalar.TryAdd(cappedTotalDistance, pivotExcess, out LogicalScalar reconstructed),
                Is.True);
            Assert.That(reconstructed, Is.EqualTo(newTotalDistance));
            Assert.That(reconstructed > radius, Is.True);

            Assert.That(
                LogicalScalar.TryScaleByPowerOfTwo(stepMagnitude, 15, out LogicalScalar expectedCeiling),
                Is.True);
            Assert.That(precisionCeiling, Is.EqualTo(expectedCeiling));
        }

        [Test]
        public void ApproachCeilingComposition_NormalDistanceIsUnaffected()
        {
            LogicalScalar radius = Parse("0.5");
            LogicalScalar currentSurfaceDistance = Parse("9.5");
            LogicalScalar minimum = Parse("1e-6");
            LogicalScalar safeCeiling = Parse("250000");

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    currentSurfaceDistance, -1, ApproachStepRatio, minimum,
                    out LogicalScalar newSurfaceDistance),
                Is.True);
            Assert.That(
                LogicalScalar.TryAdd(newSurfaceDistance, radius, out LogicalScalar newTotalDistance),
                Is.True);
            LogicalScalar stepMagnitude = AbsoluteDifference(
                newSurfaceDistance, currentSurfaceDistance);
            LogicalScalar precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            LogicalScalar ceiling = precisionCeiling < safeCeiling ? precisionCeiling : safeCeiling;

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    newTotalDistance, ceiling,
                    out LogicalScalar cappedTotalDistance, out LogicalScalar pivotExcess),
                Is.True);

            Assert.That(precisionCeiling > newTotalDistance, Is.True);
            Assert.That(pivotExcess, Is.EqualTo(LogicalScalar.Zero));
            Assert.That(cappedTotalDistance, Is.EqualTo(newTotalDistance));
        }

        [Test]
        public void FrameCeilingComposition_MatchesReportedHugeSphereCase()
        {
            LogicalScalar radius = Parse("262144");
            LogicalScalar safeCeiling = Parse("250000");
            Assert.That(
                LogicalScalar.TryMultiply(radius, Parse("1.2"), out LogicalScalar desiredTotalDistance),
                Is.True);

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    desiredTotalDistance, safeCeiling,
                    out LogicalScalar cappedTotalDistance, out LogicalScalar pivotExcess),
                Is.True);

            Assert.That(desiredTotalDistance > safeCeiling, Is.True);
            Assert.That(safeCeiling < radius, Is.True);
            Assert.That(cappedTotalDistance, Is.EqualTo(safeCeiling));
            Assert.That(
                LogicalScalar.TrySubtract(
                    desiredTotalDistance, safeCeiling, out LogicalScalar expectedExcess),
                Is.True);
            Assert.That(pivotExcess, Is.EqualTo(expectedExcess));
            Assert.That(
                LogicalScalar.TryAdd(cappedTotalDistance, pivotExcess, out LogicalScalar reconstructed),
                Is.True);
            Assert.That(reconstructed, Is.EqualTo(desiredTotalDistance));
            Assert.That(reconstructed > radius, Is.True);
        }

        [Test]
        public void FrameCeilingComposition_SmallSphereIsUnaffected()
        {
            LogicalScalar radius = Parse("131072");
            LogicalScalar safeCeiling = Parse("250000");
            Assert.That(
                LogicalScalar.TryMultiply(radius, Parse("1.2"), out LogicalScalar desiredTotalDistance),
                Is.True);

            Assert.That(
                OmniNavigationMath.TryResolveCappedApproachDistance(
                    desiredTotalDistance, safeCeiling,
                    out LogicalScalar cappedTotalDistance, out LogicalScalar pivotExcess),
                Is.True);

            Assert.That(desiredTotalDistance < safeCeiling, Is.True);
            Assert.That(pivotExcess, Is.EqualTo(LogicalScalar.Zero));
            Assert.That(cappedTotalDistance, Is.EqualTo(desiredTotalDistance));
        }

        [Test]
        public void ResolveSpaceLookRotation_HorizontalUsesCameraLocalUpFromBottomView()
        {
            Quaternion start = Quaternion.LookRotation(Vector3.up, Vector3.forward);
            var delta = new Vector2(100f, 0f);

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, delta, false, false, out Quaternion actual),
                Is.True);

            float angle = delta.x * OmniNavigationMath.LookRadiansPerPixel * Mathf.Rad2Deg;
            Quaternion expected = Quaternion.AngleAxis(angle, start * Vector3.up) * start;
            Quaternion worldY = Quaternion.AngleAxis(angle, Vector3.up) * start;
            Assert.That(Quaternion.Angle(actual, expected), Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(actual, worldY), Is.GreaterThan(1f));
            Assert.That(
                Vector3.Angle(actual * Vector3.up, start * Vector3.up),
                Is.LessThan(1e-4f));
        }

        [Test]
        public void ResolveSpaceLookRotation_VerticalUsesYawedCameraLocalRight()
        {
            Quaternion start = Quaternion.Euler(63f, 117f, 41f);
            var delta = new Vector2(37f, -19f);

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, delta, false, false, out Quaternion actual),
                Is.True);

            float yawDegrees = delta.x * OmniNavigationMath.LookRadiansPerPixel * Mathf.Rad2Deg;
            float pitchDegrees = delta.y * OmniNavigationMath.LookRadiansPerPixel * Mathf.Rad2Deg;
            Quaternion yaw = Quaternion.AngleAxis(yawDegrees, start * Vector3.up) * start;
            Quaternion expected = Quaternion.AngleAxis(
                pitchDegrees, yaw * Vector3.right) * yaw;
            Assert.That(Quaternion.Angle(actual, expected), Is.LessThan(1e-4f));
        }

        [Test]
        public void ResolveSpaceLookRotation_SegmentedEventsConvergeToSameRotation()
        {
            Quaternion start = Quaternion.Euler(278f, 15f, 93f);
            Vector2[] segments =
            {
                new(9f, -4f),
                new(11f, -7f),
                new(17f, -8f),
            };
            Vector2 cumulative = Vector2.zero;
            Quaternion segmented = start;
            foreach (Vector2 segment in segments)
            {
                cumulative += segment;
                Assert.That(
                    OmniNavigationMath.TryResolveSpaceLookRotation(
                        start, cumulative, false, false, out segmented),
                    Is.True);
            }

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, new Vector2(37f, -19f), false, false, out Quaternion single),
                Is.True);
            Assert.That(Quaternion.Angle(segmented, single), Is.LessThan(1e-4f));
        }

        [Test]
        public void ResolveSpaceLookRotation_AppliesConfiguredInversionExactlyOnce()
        {
            Quaternion start = Quaternion.Euler(25f, 70f, 130f);
            var delta = new Vector2(31f, -23f);

            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, delta, true, true, out Quaternion inverted),
                Is.True);
            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    start, -delta, false, false, out Quaternion expected),
                Is.True);
            Assert.That(Quaternion.Angle(inverted, expected), Is.LessThan(1e-4f));
        }

        [Test]
        public void ResolveSpaceLookRotation_RejectsNonFiniteInput()
        {
            Assert.That(
                OmniNavigationMath.TryResolveSpaceLookRotation(
                    Quaternion.identity,
                    new Vector2(float.NaN, 0f),
                    false,
                    false,
                    out Quaternion actual),
                Is.False);
            Assert.That(actual, Is.EqualTo(Quaternion.identity));
        }

        [Test]
        public void SpaceLookScenarioMatrix_ContainsTwelveResolvableCells()
        {
            string[] scenarioIds = InteractionStageSpaceLookGpu.GetScenarioIdsForTesting();
            Assert.That(scenarioIds, Has.Length.EqualTo(12));

            var uniqueIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string scenarioId in scenarioIds)
            {
                Assert.That(uniqueIds.Add(scenarioId), Is.True, scenarioId);
                Assert.That(
                    InteractionStageSpaceLookGpu.TryResolveScenarioForTesting(
                        scenarioId,
                        out Quaternion rotation,
                        out Vector2 drag),
                    Is.True,
                    scenarioId);
                Assert.That(rotation.x, Is.Not.NaN, scenarioId);
                Assert.That(rotation.y, Is.Not.NaN, scenarioId);
                Assert.That(rotation.z, Is.Not.NaN, scenarioId);
                Assert.That(rotation.w, Is.Not.NaN, scenarioId);
                Assert.That(drag.sqrMagnitude, Is.GreaterThan(0.0f), scenarioId);

                if (scenarioId.EndsWith("-horizontal", StringComparison.Ordinal))
                {
                    Assert.That(drag, Is.EqualTo(new Vector2(40.0f, 0.0f)), scenarioId);
                }
                else if (scenarioId.EndsWith("-vertical", StringComparison.Ordinal))
                {
                    Assert.That(drag, Is.EqualTo(new Vector2(0.0f, 40.0f)), scenarioId);
                }
                else
                {
                    Assert.That(drag, Is.EqualTo(new Vector2(30.0f, 24.0f)), scenarioId);
                }
            }

            scenarioIds[0] = "mutated";
            Assert.That(
                InteractionStageSpaceLookGpu.GetScenarioIdsForTesting()[0],
                Is.EqualTo("upright-horizontal"));
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveScenarioForTesting(
                    "sideways-horizontal",
                    out _,
                    out _),
                Is.False);
        }

        [Test]
        public void SpaceLookScenarioOrientations_AreDeterministic()
        {
            AssertSpaceLookOrientation(
                "upright-horizontal", Vector3.forward, Vector3.up);
            AssertSpaceLookOrientation(
                "top-horizontal", Vector3.down, Vector3.forward);
            AssertSpaceLookOrientation(
                "bottom-horizontal", Vector3.up, Vector3.forward);
            AssertSpaceLookOrientation(
                "roll-horizontal", Vector3.forward, Vector3.left);
        }

        [Test]
        public void SpaceLookWithForwardScenario_ResolvesPreDragWChord()
        {
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveScenarioForTesting(
                    "upright-horizontal-w",
                    out Quaternion rotation,
                    out Vector2 drag),
                Is.True);
            Assert.That(rotation, Is.EqualTo(Quaternion.identity));
            Assert.That(drag, Is.EqualTo(new Vector2(40.0f, 0.0f)));
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolvePreDragVirtualKeyForTesting(
                    "upright-horizontal-w", out int virtualKey),
                Is.True);
            Assert.That(virtualKey, Is.EqualTo(0x57));
        }

        [TestCase(false, false, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(true, true, false)]
        public void SpaceLookEligibility_Rejects2DAndRotationLock(
            bool in2DMode,
            bool rotationLocked,
            bool expected)
        {
            Assert.That(
                OmniSpaceLookDriver.IsRotationEligibleForTesting(
                    in2DMode,
                    rotationLocked),
                Is.EqualTo(expected));
        }

        [TestCase(EventType.MouseDown, EventType.MouseDown, true)]
        [TestCase(EventType.Used, EventType.MouseDown, true)]
        [TestCase(EventType.Ignore, EventType.MouseDown, true)]
        [TestCase(EventType.Used, EventType.MouseDrag, false)]
        [TestCase(EventType.MouseDrag, EventType.MouseDrag, false)]
        [TestCase(EventType.Repaint, EventType.Repaint, false)]
        public void SpaceLookMouseDownDetection_FallsBackToRawTypeForTesting(
            EventType type,
            EventType rawType,
            bool expected)
        {
            // Scene View以外へフォーカスがある状態からのRMB押下は、Unity内部のフォーカス
            // 確立処理がtypeだけをUsed等へ書き換えることが実機検証で確認されています。
            // rawTypeへフォールバックしないとMouseDownを取りこぼします。
            Assert.That(
                OmniSpaceLookDriver.IsMouseDownObservedForTesting(type, rawType),
                Is.EqualTo(expected));
        }

        [TestCase(true, UnityEditor.ViewTool.Pan, true)]
        [TestCase(true, UnityEditor.ViewTool.None, true)]
        [TestCase(false, UnityEditor.ViewTool.FPS, true)]
        [TestCase(false, UnityEditor.ViewTool.Pan, false)]
        public void SpaceLookDragOwnership_LatchedMouseDownDoesNotWaitForUnityFpsTool(
            bool hasLatchedGesture,
            UnityEditor.ViewTool viewTool,
            bool expected)
        {
            // beforeSceneGuiがUnity標準clutchより先に呼ばれるため、最初のMouseDragでは
            // Tools.viewToolがまだFPSではありません。MouseDownで所有済みならその順序に
            // 依存せずOmniが同じgestureを継続しなければなりません。
            Assert.That(
                OmniSpaceLookDriver.ShouldHandleDragForTesting(
                    hasLatchedGesture,
                    viewTool),
                Is.EqualTo(expected));
        }

        [Test]
        public void SpaceLookInput_ObservesMouseDownThenAppliesEveryMouseDragImmediately()
        {
            string controllerSource = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Editor/SceneViewLogical/SceneViewLogicalViewportController.cs"));
            int beforeSceneGui = controllerSource.IndexOf(
                "private static void OnBeforeSceneGui", StringComparison.Ordinal);
            int shortcut = controllerSource.IndexOf(
                "[Shortcut(\"Omni/Frame Logical Selection\"", StringComparison.Ordinal);
            int duringSceneGui = controllerSource.IndexOf(
                "private static void OnSceneGui", StringComparison.Ordinal);
            int nativeInputMarker = controllerSource.IndexOf(
                "private static void MarkNativeViewportInput", StringComparison.Ordinal);

            Assert.That(beforeSceneGui, Is.GreaterThanOrEqualTo(0));
            Assert.That(shortcut, Is.GreaterThan(beforeSceneGui));
            Assert.That(duringSceneGui, Is.GreaterThan(shortcut));
            Assert.That(nativeInputMarker, Is.GreaterThan(duringSceneGui));
            string beforeSceneGuiBody = controllerSource.Substring(
                beforeSceneGui, shortcut - beforeSceneGui);
            StringAssert.Contains(
                "OmniSpaceLookDriver.ObserveBeforeSceneGui", beforeSceneGuiBody);
            StringAssert.DoesNotContain(
                "OmniSpaceLookDriver.TryHandleSceneGui", beforeSceneGuiBody,
                "The pre-Unity phase must not consume the drag or Unity opens an RMB popup.");
            string duringSceneGuiBody = controllerSource.Substring(
                duringSceneGui, nativeInputMarker - duringSceneGui);
            StringAssert.Contains(
                "OmniSpaceLookDriver.TryHandleSceneGui", duringSceneGuiBody);

            string driverSource = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Editor/SceneViewNavigation/OmniSpaceLookDriver.cs"));
            int observer = driverSource.IndexOf(
                "internal static void ObserveBeforeSceneGui", StringComparison.Ordinal);
            int handler = driverSource.IndexOf(
                "internal static bool TryHandleSceneGui", StringComparison.Ordinal);
            Assert.That(observer, Is.GreaterThanOrEqualTo(0));
            Assert.That(handler, Is.GreaterThan(observer));
            string observerBody = driverSource.Substring(observer, handler - observer);
            StringAssert.DoesNotContain(
                "current.Use()", observerBody,
                "The pre-Unity phase must not consume the drag or Unity opens an RMB popup.");

            string handlerBody = driverSource.Substring(handler);
            StringAssert.Contains("TryMoveLogicalCamera", handlerBody);
            StringAssert.Contains("TryApplyTrackballOrbitAroundTarget", handlerBody);
            StringAssert.Contains(
                "current.Use()", handlerBody,
                "Once Omni has applied a resolved rotation immediately, it must consume the " +
                "event so Unity's world-up FPS rotation does not also apply and double-draw.");
        }

        [Test]
        public void SpaceLookAndFreeFlight_ComposeTranslationBeforeRotationApplication()
        {
            string freeFlightSource = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Editor/SceneViewNavigation/OmniFreeFlightDriver.cs"));
            string spaceLookSource = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Editor/SceneViewNavigation/OmniSpaceLookDriver.cs"));

            StringAssert.Contains(
                "OmniSpaceLookDriver.NotifyLogicalTranslation(sceneView, translation)",
                freeFlightSource,
                "Free-flight translation must rebase the delayed RMB-look origin.");
            StringAssert.Contains(
                "TryRebaseForLogicalTranslation", spaceLookSource,
                "Delayed RMB look must not restore the mouse-down StartEye after free-flight movement.");
        }

        [Test]
        public void SpaceLookTranslationRebase_PreservesExactLogicalDisplacement()
        {
            LogicalPosition3 originEye = new LogicalPosition3(new LogicalVector3(
                Parse("1e20"), Parse("-2e20"), Parse("3e20")));
            LogicalPosition3 originFocus = new LogicalPosition3(new LogicalVector3(
                Parse("1e20"), Parse("-2e20"), Parse("3.000000000000001e20")));
            LogicalVector3 translation = new LogicalVector3(
                Parse("125"), Parse("-250"), Parse("500"));

            Assert.That(
                OmniSpaceLookDriver.TryRebaseForLogicalTranslation(
                    originEye,
                    originFocus,
                    translation,
                    out LogicalPosition3 rebasedEye,
                    out LogicalPosition3 rebasedFocus),
                Is.True);
            Assert.That(
                LogicalPosition3.TryDifference(
                    rebasedEye, originEye, out LogicalVector3 eyeDelta),
                Is.True);
            Assert.That(
                LogicalPosition3.TryDifference(
                    rebasedFocus, originFocus, out LogicalVector3 focusDelta),
                Is.True);
            Assert.That(eyeDelta, Is.EqualTo(translation));
            Assert.That(focusDelta, Is.EqualTo(translation));
        }

        [TestCase(EventType.MouseDown, 1, false, 100.0f, 100.0f, true)]
        [TestCase(EventType.MouseDrag, 1, false, 799.0f, 599.0f, true)]
        [TestCase(EventType.MouseDown, 1, false, -1.0f, 100.0f, false)]
        [TestCase(EventType.MouseDrag, 1, false, 800.0f, 100.0f, false)]
        [TestCase(EventType.MouseDown, 0, false, 100.0f, 100.0f, false)]
        [TestCase(EventType.MouseDown, 1, true, 100.0f, 100.0f, false)]
        [TestCase(EventType.Repaint, 1, false, 100.0f, 100.0f, false)]
        public void SpaceLookPointerOwnership_UsesCurrentSceneGuiViewportNotMouseOverCache(
            EventType eventType,
            int button,
            bool alt,
            float x,
            float y,
            bool expected)
        {
            Assert.That(
                OmniSpaceLookDriver.IsPointerEventOwnedBySceneViewForTesting(
                    eventType,
                    button,
                    alt,
                    new Vector2(x, y),
                    800,
                    600),
                Is.EqualTo(expected));
        }

        [TestCase(true, EventType.MouseDrag, 1, false, -100.0f, 100.0f, true)]
        [TestCase(true, EventType.MouseDrag, 1, false, 900.0f, 700.0f, true)]
        [TestCase(false, EventType.MouseDrag, 1, false, 900.0f, 100.0f, false)]
        [TestCase(true, EventType.MouseDrag, 1, true, 900.0f, 100.0f, false)]
        [TestCase(true, EventType.MouseDown, 1, false, 900.0f, 100.0f, false)]
        public void SpaceLookLatchedGesture_KeepsOwnershipOutsideViewportUntilRelease(
            bool hasLatchedGesture,
            EventType eventType,
            int button,
            bool alt,
            float x,
            float y,
            bool expected)
        {
            Assert.That(
                OmniSpaceLookDriver.ShouldRoutePointerEventForTesting(
                    hasLatchedGesture,
                    eventType,
                    button,
                    alt,
                    new Vector2(x, y),
                    800,
                    600),
                Is.EqualTo(expected));
        }

        [TestCase(true, 1, 0, true)]
        [TestCase(true, 3, 0, true)]
        [TestCase(true, 0, 0, false)]
        [TestCase(false, 1, 0, false)]
        [TestCase(true, 1, 42, false)]
        public void SpaceLookIgnoreTermination_CompletesOnlyReleasedAppliedGesture(
            bool active,
            int appliedDragEventCount,
            int hotControl,
            bool expected)
        {
            // Unity標準clutchはMouseUpをduringSceneGuiへ渡さず、hotControl解放後の
            // Ignoreだけを通知する場合があります。既に適用済みの所有gestureなら正常終了、
            // 未適用または他control所有中ならCancelとして扱います。
            Assert.That(
                OmniSpaceLookDriver.ShouldCompleteOnIgnoreForTesting(
                    active,
                    appliedDragEventCount,
                    hotControl),
                Is.EqualTo(expected));
        }

        [Test]
        public void RmbModeScenarioMatrix_ContainsNineResolvableCells()
        {
            string[] scenarioIds = InteractionStageSpaceLookGpu.GetModeScenarioIdsForTesting();
            Assert.That(scenarioIds, Has.Length.EqualTo(9));

            var uniqueIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string scenarioId in scenarioIds)
            {
                Assert.That(uniqueIds.Add(scenarioId), Is.True, scenarioId);
                Assert.That(
                    InteractionStageSpaceLookGpu.TryResolveModeScenarioForTesting(
                        scenarioId,
                        out string mode,
                        out Vector2 drag),
                    Is.True,
                    scenarioId);
                Assert.That(mode, Is.Not.Empty, scenarioId);
                Assert.That(drag.sqrMagnitude, Is.GreaterThan(0.0f), scenarioId);

                bool orthographic = string.Equals(
                    mode,
                    "Orthographic",
                    StringComparison.Ordinal);
                if (scenarioId.EndsWith("-horizontal", StringComparison.Ordinal))
                {
                    Assert.That(
                        drag,
                        Is.EqualTo(orthographic
                            ? new Vector2(120.0f, 0.0f)
                            : new Vector2(40.0f, 0.0f)),
                        scenarioId);
                }
                else if (scenarioId.EndsWith("-vertical", StringComparison.Ordinal))
                {
                    Assert.That(
                        drag,
                        Is.EqualTo(orthographic
                            ? new Vector2(0.0f, 120.0f)
                            : new Vector2(0.0f, 40.0f)),
                        scenarioId);
                }
                else
                {
                    Assert.That(
                        drag,
                        Is.EqualTo(orthographic
                            ? new Vector2(90.0f, 70.0f)
                            : new Vector2(30.0f, 24.0f)),
                        scenarioId);
                }
            }

            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveModeScenarioForTesting(
                    "orthographic-sideways",
                    out _,
                    out _),
                Is.False);
        }

        [Test]
        public void RmbGpuVerification_RecordsOnlyAfterPostGestureSettleWindow()
        {
            string source = File.ReadAllText(Path.Combine(
                UnityEngine.Application.dataPath,
                "Omni/Editor/Diagnostics/InteractionStageSpaceLookGpu.cs"));
            int requestMethod = source.IndexOf(
                "private static void RequestRightDrag()",
                StringComparison.Ordinal);
            int recordMethod = source.IndexOf(
                "private static void RecordPostInputState()",
                StringComparison.Ordinal);
            string requestBody = source.Substring(
                requestMethod,
                recordMethod - requestMethod);
            StringAssert.Contains(
                "Begin(Phase.SettleAfterInput, PostGestureStabilityUpdates);",
                requestBody);
            StringAssert.DoesNotContain("Phase.RecordAfterInput", requestBody);

            int settleCase = source.IndexOf(
                "case Phase.SettleAfterInput:",
                StringComparison.Ordinal);
            int confirmCase = source.IndexOf(
                "case Phase.ConfirmAfterInput:",
                StringComparison.Ordinal);
            int verifyCase = source.IndexOf(
                "case Phase.Verify:",
                StringComparison.Ordinal);
            Assert.That(requestMethod, Is.GreaterThanOrEqualTo(0));
            Assert.That(recordMethod, Is.GreaterThan(requestMethod));
            Assert.That(settleCase, Is.GreaterThanOrEqualTo(0));
            Assert.That(confirmCase, Is.GreaterThan(settleCase));
            Assert.That(verifyCase, Is.GreaterThan(confirmCase));
            StringAssert.Contains(
                "RecordPostInputState();",
                source.Substring(settleCase, confirmCase - settleCase));
            StringAssert.DoesNotContain(
                "BeginCapture(before: false);",
                source.Substring(settleCase, confirmCase - settleCase));
            StringAssert.Contains(
                "BeginCapture(before: false);",
                source.Substring(confirmCase, verifyCase - confirmCase));

            int verifyMethod = source.IndexOf(
                "private static void Verify()",
                StringComparison.Ordinal);
            string recordBody = source.Substring(
                recordMethod,
                verifyMethod - recordMethod);
            StringAssert.Contains(
                "Begin(Phase.ConfirmAfterInput, PostGestureConfirmationUpdates);",
                recordBody);
        }

        [TestCase(false, false, "Unity")]
        [TestCase(false, true, "Unity")]
        [TestCase(true, false, "Radial")]
        [TestCase(true, true, "Unity")]
        public void RmbTargetEvidence_SelectsGpuIdProjectionWithoutColourFallback(
            bool radialFixture,
            bool orthographic,
            string expected)
        {
            Assert.That(
                InteractionStageSpaceLookGpu.ResolveTargetMaskProjectionForTesting(
                    radialFixture,
                    orthographic).ToString(),
                Is.EqualTo(expected));
        }

        [TestCase("upright-horizontal", false)]
        [TestCase("roll-diagonal", false)]
        [TestCase("orthographic-roll-horizontal", false)]
        [TestCase("2d-diagonal", false)]
        [TestCase("locked-horizontal", false)]
        public void RmbTargetEvidence_DoesNotMutateAuthoringMaterialForVerification(
            string scenarioId,
            bool expected)
        {
            Assert.That(
                InteractionStageSpaceLookGpu
                    .RequiresDedicatedTargetColourForTesting(scenarioId),
                Is.EqualTo(expected));
        }

        [Test]
        public void ApplyLookInversion()
        {
            var delta = new Vector2(3f, -5f);

            {
                // 両方OFF: 何も変えない。
                Vector2 result = OmniNavigationMath.ApplyLookInversion(delta, false, false);
                Assert.That(result, Is.EqualTo(delta));
            }
            {
                // 左右のみON: xだけ反転する。
                Vector2 result = OmniNavigationMath.ApplyLookInversion(delta, true, false);
                Assert.That(result, Is.EqualTo(new Vector2(-3f, -5f)));
            }
            {
                // 上下のみON: yだけ反転する。
                Vector2 result = OmniNavigationMath.ApplyLookInversion(delta, false, true);
                Assert.That(result, Is.EqualTo(new Vector2(3f, 5f)));
            }
            {
                // 両方ON: 両軸とも反転する。
                Vector2 result = OmniNavigationMath.ApplyLookInversion(delta, true, true);
                Assert.That(result, Is.EqualTo(new Vector2(-3f, 5f)));
            }
        }

        private static LogicalScalar Parse(string text)
        {
            Assert.That(LogicalScalar.TryParse(text, out LogicalScalar value), Is.True, text);
            return value;
        }

        private static LogicalScalar AbsoluteDifference(
            in LogicalScalar left,
            in LogicalScalar right)
        {
            Assert.That(LogicalScalar.TrySubtract(left, right, out LogicalScalar difference), Is.True);
            if (difference < LogicalScalar.Zero)
            {
                Assert.That(LogicalScalar.TryNegate(difference, out difference), Is.True);
            }

            return difference;
        }

        private static void AssertSpaceLookOrientation(
            string scenarioId,
            Vector3 expectedForward,
            Vector3 expectedUp)
        {
            Assert.That(
                InteractionStageSpaceLookGpu.TryResolveScenarioForTesting(
                    scenarioId,
                    out Quaternion rotation,
                    out _),
                Is.True,
                scenarioId);
            Assert.That(
                Vector3.Angle(rotation * Vector3.forward, expectedForward),
                Is.LessThan(1e-4f),
                scenarioId + " forward");
            Assert.That(
                Vector3.Angle(rotation * Vector3.up, expectedUp),
                Is.LessThan(1e-4f),
                scenarioId + " up");
        }

        private static void AssertLogicalNear(
            in LogicalScalar value,
            float expected,
            float tolerance)
        {
            Assert.That(value.TryToFloat(out float actual), Is.True);
            Assert.That(actual, Is.EqualTo(expected).Within(tolerance));
        }
    }
}
