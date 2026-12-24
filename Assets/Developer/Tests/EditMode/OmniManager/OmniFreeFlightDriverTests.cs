using NUnit.Framework;
using Omni.Core;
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
        public void HeldFlightDirection_UsesCameraLocalAxesAndLastPressedOfOpposingKeysWins()
        {
            const OmniFreeFlightDriver.HeldFlightKeyMask forward = OmniFreeFlightDriver.HeldFlightKeyMask.Forward;
            const OmniFreeFlightDriver.HeldFlightKeyMask backward = OmniFreeFlightDriver.HeldFlightKeyMask.Backward;
            Assert.That(OmniFreeFlightDriver.ComputeHeldFlightDirection(forward, forward, false),
                Is.EqualTo(Vector3.forward));
            const OmniFreeFlightDriver.HeldFlightKeyMask leftUp =
                OmniFreeFlightDriver.HeldFlightKeyMask.Left | OmniFreeFlightDriver.HeldFlightKeyMask.Up;
            Assert.That(OmniFreeFlightDriver.ComputeHeldFlightDirection(leftUp, leftUp, false),
                Is.EqualTo(Vector3.left + Vector3.up));
            Assert.That(OmniFreeFlightDriver.ComputeHeldFlightDirection(forward | backward, backward, false),
                Is.EqualTo(Vector3.back), "標準と同じく、後から押した向きへ動くこと。");
            Assert.That(OmniFreeFlightDriver.ComputeHeldFlightDirection(forward | backward, forward, false),
                Is.EqualTo(Vector3.forward));
        }

        [Test]
        public void HeldFlightDirection_ArrowForwardMovesUpOnlyInPlanarViews()
        {
            const OmniFreeFlightDriver.HeldFlightKeyMask arrow = OmniFreeFlightDriver.HeldFlightKeyMask.ArrowForward;
            Assert.That(OmniFreeFlightDriver.ComputeHeldFlightDirection(arrow, arrow, false), Is.EqualTo(Vector3.forward));
            Assert.That(OmniFreeFlightDriver.ComputeHeldFlightDirection(arrow, arrow, true), Is.EqualTo(Vector3.up));
        }

        [Test]
        public void FlightInputVariants_CoverBothReleaseOrdersAndAllSixDirections()
        {
            string[] keys = { "W", "A", "S", "D", "Q", "E" };
            Vector3[] directions = { Vector3.forward, Vector3.left, Vector3.back, Vector3.right, Vector3.down, Vector3.up };
            for (int index = 0; index < keys.Length; index++)
            {
                foreach (bool mouseFirst in new[] { true, false })
                {
                    string variant = (mouseFirst ? "FlightMouseFirst" : "FlightKeyFirst") + keys[index];
                    Assert.That(Omni.Editor.Diagnostics.ProductSceneInteractionSmoke.TryGetFlightVariantForTesting(
                        variant, out KeyCode key, out int virtualKey, out bool actualMouseFirst, out Vector3 direction), Is.True);
                    Assert.That(key.ToString(), Is.EqualTo(keys[index]));
                    Assert.That(virtualKey, Is.EqualTo((int)keys[index][0]));
                    Assert.That(actualMouseFirst, Is.EqualTo(mouseFirst));
                    Assert.That(direction, Is.EqualTo(directions[index]));
                }
            }
            Assert.That(Omni.Editor.Diagnostics.ProductSceneInteractionSmoke.TryGetFlightVariantForTesting(
                "FlightMouseFirstX", out _, out _, out _, out _), Is.False);
        }

        [Test]
        public void ShouldReconcileVirtualViewport_SkipsIdleAndAllowsNativeObservation()
        {
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldReconcileVirtualViewport(
                    useVirtualViewport: true, isNativeFlying: false, hasViewportChange: false),
                Is.False,
                "無入力・無差分のLayoutでは物理setterを呼ばず、Omni起因の再描画を発生させないこと。");
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldReconcileVirtualViewport(
                    useVirtualViewport: true, isNativeFlying: true, hasViewportChange: false),
                Is.True,
                "ネイティブ飛行中は差分がなくても基準記録を更新できること。");
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldReconcileVirtualViewport(
                    useVirtualViewport: false, isNativeFlying: true, hasViewportChange: true),
                Is.False);
        }

        [Test]
        public void ComputeFlightTranslation()
        {
            Omni.Logical.Scalar speed = Parse("10");
            {
                Omni.Logical.Vector3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.zero, Quaternion.identity, speed, 0.016);

                Assert.That(result, Is.EqualTo(Omni.Logical.Vector3.Zero));
            }
            {
                Omni.Logical.Vector3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, speed, 0.5);

                AssertVector(result, 0f, 0f, 5f);
            }
            {
                Omni.Logical.Vector3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.Euler(0f, 90f, 0f), speed, 1.0);

                AssertVector(result, 10f, 0f, 0f);
            }
            {
                Omni.Logical.Vector3 result = OmniFreeFlightDriver.ComputeFlightTranslation(
                    new Vector3(1f, 0f, 1f), Quaternion.identity, speed, 1.0);

                Assert.That(Omni.Logical.Vector3.TryLength(result, out Omni.Logical.Scalar length), Is.True);
                Assert.That(length.TryToFloat(out float displayLength), Is.True);
                Assert.That(displayLength, Is.EqualTo(10f).Within(1e-4f));
            }
            {
                Omni.Logical.Vector3 resultZero = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, Omni.Logical.Scalar.Zero, 1.0);

                Assert.That(resultZero, Is.EqualTo(Omni.Logical.Vector3.Zero));
            }
            {
                Omni.Logical.Vector3 resultNaN = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, speed, double.NaN);
                Omni.Logical.Vector3 resultZero = OmniFreeFlightDriver.ComputeFlightTranslation(
                    Vector3.forward, Quaternion.identity, speed, 0.0);

                Assert.That(resultNaN, Is.EqualTo(Omni.Logical.Vector3.Zero));
                Assert.That(resultZero, Is.EqualTo(Omni.Logical.Vector3.Zero));
            }
        }

        [Test]
        public void ResolveShiftAdjustedSpeed_ShiftDoublesWithoutChangingNormalSpeed()
        {
            Omni.Logical.Scalar speed = Parse("12.5");

            Omni.Logical.Scalar normal = OmniFreeFlightDriver.ResolveShiftAdjustedSpeed(speed, false);
            Omni.Logical.Scalar boosted = OmniFreeFlightDriver.ResolveShiftAdjustedSpeed(speed, true);

            Assert.That(normal, Is.EqualTo(speed));
            Assert.That(boosted.TryToFloat(out float boostedFloat), Is.True);
            Assert.That(boostedFloat, Is.EqualTo(25f).Within(1e-5f));
        }

        private static Omni.Logical.Scalar Parse(string value) => Omni.Editor.Manager.Tests.LogicalTestValues.Scalar(value);

        private static void AssertVector(
            in Omni.Logical.Vector3 value,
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
