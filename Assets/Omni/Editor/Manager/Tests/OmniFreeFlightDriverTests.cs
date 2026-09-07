using NUnit.Framework;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewNavigation;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniFreeFlightDriver"/>の、SceneView非依存なLogical並進計算の回帰テストです。
    /// </summary>
    public sealed class OmniFreeFlightDriverTests
    {
        [Test]
        public void HeldFlightDirection_UsesCameraLocalAxesAndCancelsOpposingKeys()
        {
            Assert.That(
                OmniFreeFlightDriver.ComputeHeldFlightDirectionForTesting(
                    OmniFreeFlightDriver.HeldFlightKeyMask.Forward),
                Is.EqualTo(Vector3.forward));
            Assert.That(
                OmniFreeFlightDriver.ComputeHeldFlightDirectionForTesting(
                    OmniFreeFlightDriver.HeldFlightKeyMask.Left |
                    OmniFreeFlightDriver.HeldFlightKeyMask.Up),
                Is.EqualTo(Vector3.left + Vector3.up));
            Assert.That(
                OmniFreeFlightDriver.ComputeHeldFlightDirectionForTesting(
                    OmniFreeFlightDriver.HeldFlightKeyMask.Forward |
                    OmniFreeFlightDriver.HeldFlightKeyMask.Backward),
                Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void ShouldApplyLogicalTranslation_RequiresAvailableNonZeroInput()
        {
            Assert.That(OmniFreeFlightDriver.ShouldApplyLogicalTranslation(
                OmniSceneNavigationInputBridge.SceneNavigationInputState.Unavailable), Is.False);
            Assert.That(OmniFreeFlightDriver.ShouldApplyLogicalTranslation(
                OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle), Is.False);
            Assert.That(OmniFreeFlightDriver.ShouldApplyLogicalTranslation(
                OmniSceneNavigationInputBridge.SceneNavigationInputState.Active), Is.True);
        }
        [Test]
        public void ShouldReconcileVirtualViewport_SkipsIdleAndAllowsNativeObservation()
        {
            Assert.That(
                SceneViewLogicalViewportController.ShouldReconcileVirtualViewport(
                    useVirtualViewport: true, isNativeFlying: false, hasViewportChange: false),
                Is.False,
                "無入力・無差分のLayoutでは物理setterを呼ばず、Omni起因の再描画を発生させないこと。");
            Assert.That(
                SceneViewLogicalViewportController.ShouldReconcileVirtualViewport(
                    useVirtualViewport: true, isNativeFlying: true, hasViewportChange: false),
                Is.True,
                "ネイティブ飛行中は差分がなくても基準記録を更新できること。");
            Assert.That(
                SceneViewLogicalViewportController.ShouldReconcileVirtualViewport(
                    useVirtualViewport: false, isNativeFlying: true, hasViewportChange: true),
                Is.False);
        }

        [Test]
        public void ComputeFlightTranslation()
        {
            LogicalScalar speed = Parse("10");
            {
                LogicalVector3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.zero, Quaternion.identity, speed, 0.016);

                Assert.That(result, Is.EqualTo(LogicalVector3.Zero));
            }
            {
                LogicalVector3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, speed, 0.5);

                AssertVector(result, 0f, 0f, 5f);
            }
            {
                LogicalVector3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.Euler(0f, 90f, 0f), speed, 1.0);

                AssertVector(result, 10f, 0f, 0f);
            }
            {
                LogicalVector3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    new Vector3(1f, 0f, 1f), Quaternion.identity, speed, 1.0);

                Assert.That(LogicalVector3.TryLength(result, out LogicalScalar length), Is.True);
                Assert.That(length.TryToFloat(out float displayLength), Is.True);
                Assert.That(displayLength, Is.EqualTo(10f).Within(1e-4f));
            }
            {
                LogicalVector3 resultZero = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, LogicalScalar.Zero, 1.0);

                Assert.That(resultZero, Is.EqualTo(LogicalVector3.Zero));
            }
            {
                LogicalVector3 resultNaN = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, speed, double.NaN);
                LogicalVector3 resultZero = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, speed, 0.0);

                Assert.That(resultNaN, Is.EqualTo(LogicalVector3.Zero));
                Assert.That(resultZero, Is.EqualTo(LogicalVector3.Zero));
            }
        }

        [Test]
        public void ResolveShiftAdjustedSpeed_ShiftDoublesWithoutChangingNormalSpeed()
        {
            LogicalScalar speed = Parse("12.5");

            LogicalScalar normal = OmniFreeFlightDriver.ResolveShiftAdjustedSpeed(speed, false);
            LogicalScalar boosted = OmniFreeFlightDriver.ResolveShiftAdjustedSpeed(speed, true);

            Assert.That(normal, Is.EqualTo(speed));
            Assert.That(boosted.TryToFloat(out float boostedFloat), Is.True);
            Assert.That(boostedFloat, Is.EqualTo(25f).Within(1e-5f));
        }

        private static LogicalScalar Parse(string value)
        {
            Assert.That(LogicalScalar.TryParse(value, out LogicalScalar result), Is.True);
            return result;
        }

        private static void AssertVector(
            in LogicalVector3 value,
            float expectedX,
            float expectedY,
            float expectedZ)
        {
            Assert.That(value.TryToFloat3(out float3 display), Is.True);
            Assert.That(display.x, Is.EqualTo(expectedX).Within(1e-4f));
            Assert.That(display.y, Is.EqualTo(expectedY).Within(1e-4f));
            Assert.That(display.z, Is.EqualTo(expectedZ).Within(1e-4f));
        }
    }
}
