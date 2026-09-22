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
        public void ShouldApplyTranslation_RequiresAvailableNonZeroInput()
        {
            Assert.That(OmniFreeFlightDriver.ShouldApplyTranslation(
                OmniSceneNavigationInputBridge.SceneNavigationInputState.Unavailable), Is.False);
            Assert.That(OmniFreeFlightDriver.ShouldApplyTranslation(
                OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle), Is.False);
            Assert.That(OmniFreeFlightDriver.ShouldApplyTranslation(
                OmniSceneNavigationInputBridge.SceneNavigationInputState.Active), Is.True);
        }

        [Test]
        public void CameraFlyContextGuard_KeepsWindowUntilUnityProcessesFinalFlyKeyUp()
        {
            Assert.That(
                OmniCameraFlyModeContextGuard.IsSupportedForTesting,
                Is.True,
                "現在のUnity EditorでSceneViewMotionの飛行コンテキストを解決できること。");
            Assert.That(
                OmniCameraFlyModeContextGuard.ShouldKeepWindowAliveForTesting(
                    EventType.MouseUp,
                    1,
                    OmniSceneNavigationInputBridge.SceneNavigationInputState.Active,
                    hasLatchedFlyKey: false),
                Is.True);
            Assert.That(
                OmniCameraFlyModeContextGuard.ShouldKeepWindowAliveForTesting(
                    EventType.MouseUp,
                    1,
                    inputState: OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle,
                    hasLatchedFlyKey: true),
                Is.True,
                "Unity 6.6で入力ベクトルが先にIdleへ変わっても、実際のKeyDownラッチを優先すること。");
            Assert.That(
                OmniCameraFlyModeContextGuard.ShouldKeepWindowAliveForTesting(
                    EventType.MouseUp,
                    0,
                    OmniSceneNavigationInputBridge.SceneNavigationInputState.Active,
                    hasLatchedFlyKey: true),
                Is.False);

            Assert.That(
                OmniCameraFlyModeContextGuard.ShouldScheduleReleaseAfterShortcutForTesting(
                    EventType.KeyUp,
                    KeyCode.A,
                    awaitingFinalKeyUp: true,
                    hasLatchedFlyKey: true),
                Is.False,
                "別の飛行キーが残る間はScene View参照を維持すること。");
            Assert.That(
                OmniCameraFlyModeContextGuard.ShouldScheduleReleaseAfterShortcutForTesting(
                    EventType.KeyUp,
                    KeyCode.A,
                    awaitingFinalKeyUp: true,
                    hasLatchedFlyKey: false),
                Is.True);
            Assert.That(
                OmniCameraFlyModeContextGuard.ShouldScheduleReleaseAfterShortcutForTesting(
                    EventType.KeyUp,
                    KeyCode.LeftArrow,
                    awaitingFinalKeyUp: true,
                    hasLatchedFlyKey: false),
                Is.False,
                "矢印キーはnullガード済みの別Unity経路なので変更しないこと。");
            Assert.That(
                OmniCameraFlyModeContextGuard.ShouldScheduleReleaseAfterShortcutForTesting(
                    EventType.KeyUp,
                    KeyCode.A,
                    awaitingFinalKeyUp: false,
                    hasLatchedFlyKey: false),
                Is.False,
                "RMBを先に離した危険区間だけを補償すること。");
        }

        [Test]
        public void CameraFlyContextGuard_LifecycleLeaseRequiresOnlyPendingFlyState()
        {
            Assert.That(
                OmniCameraFlyModeContextGuard.ShouldRetainLeaseForTesting(
                    hasPendingUnityFlyClutch: true,
                    isCameraFlyContextActive: false,
                    inputState: OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle,
                    hasLatchedFlyKey: false,
                    hasDeferredNativeInput: false),
                Is.True);
            Assert.That(
                OmniCameraFlyModeContextGuard.ShouldRetainLeaseForTesting(
                    hasPendingUnityFlyClutch: false,
                    isCameraFlyContextActive: false,
                    OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle,
                    hasLatchedFlyKey: false,
                    hasDeferredNativeInput: false),
                Is.False);
            Assert.That(OmniCameraFlyModeContextGuard.IsFlyKeyForTesting(KeyCode.Q), Is.True);
            Assert.That(OmniCameraFlyModeContextGuard.IsFlyKeyForTesting(KeyCode.LeftArrow), Is.False);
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

        private static Omni.Logical.Scalar Parse(string value)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(value, out Omni.Logical.Scalar result), Is.True);
            return result;
        }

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
