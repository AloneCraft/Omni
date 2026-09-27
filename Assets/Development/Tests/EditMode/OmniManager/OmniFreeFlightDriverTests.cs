using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.ShortcutManagement;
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
        // Compatibility-layer regression, not an OS-input acceptance test. Unity may
        // deliver Shortcut End without ever delivering KeyUp to the original Scene GUI.
        [TestCase("Forward", true)]
        [TestCase("Left", true)]
        [TestCase("Backward", true)]
        [TestCase("Right", true)]
        [TestCase("Down", true)]
        [TestCase("Up", true)]
        [TestCase("Down", false)]
        public void CameraFlyContextGuard_UnityShortcutEndWithoutSceneGuiKeyUp_ReleasesLease(
            string keyMask, bool shortcutEnded)
        {
            WithGuardLease(keyMask, (view, context) =>
            {
                if (shortcutEnded)
                {
                    InvokeGuard("OnBeforeUnityShortcutInvoked", null,
                        new ShortcutArguments { context = context, stage = ShortcutStage.End });
                }

                // The pre-action callback must retain a valid Repaint target until Unity
                // completes End, even when its active-clutch dictionary is already empty.
                var beforeUpdate = OmniCameraFlyModeContextGuard.GetSnapshotForTesting();
                Assert.That(beforeUpdate.GuardedSceneViewEntityId, Is.Not.Zero);
                Assert.That(beforeUpdate.HasLatchedFlyKey, Is.True);
                InvokeGuard("ReconcileContextLease");
                var afterUpdate = OmniCameraFlyModeContextGuard.GetSnapshotForTesting();
                Assert.That(afterUpdate.Phase,
                    Is.EqualTo(shortcutEnded ? "Idle" : "AwaitingFinalKeyUp"));
                Assert.That(afterUpdate.HasLatchedFlyKey, Is.EqualTo(!shortcutEnded));
                Assert.That(afterUpdate.GuardedSceneViewEntityId == 0, Is.EqualTo(shortcutEnded));
                Assert.That(afterUpdate.HasPendingUnityFlyClutch, Is.False);
            });
        }

        [TestCase("OnBeforeAssemblyReload")]
        [TestCase("OnEditorQuitting")]
        public void CameraFlyContextGuard_ShutdownDoesNotResubscribeShortcutObserver(string callback)
        {
            WithGuardLease("Down", (view, context) =>
            {
                InvokeGuard(callback);
                Assert.That(GuardField("s_SubscribedTrigger").GetValue(null), Is.Null);
                Assert.That(GuardField("s_BeforeShortcutInvokedHandler").GetValue(null), Is.Null);
            });
        }

        private static void WithGuardLease(string keyMask, Action<SceneView, object> assertion)
        {
            var original = OmniCameraFlyModeContextGuard.GetSnapshotForTesting();
            Assert.That(original.IsSupported, Is.True);
            Assert.That(original.Phase, Is.EqualTo("Idle"), "Test requires idle user input.");
            Assert.That(original.HasPendingUnityFlyClutch, Is.False);
            Assert.That(original.IsCameraFlyContextActive, Is.False);
            Assert.That(OmniSceneNavigationInputBridge.GetInputState(out _),
                Is.EqualTo(OmniSceneNavigationInputBridge.SceneNavigationInputState.Idle));
            var contextField = (FieldInfo)GuardField("s_CameraFlyModeContextField").GetValue(null);
            object context = contextField.GetValue(null);
            var windowProperty = (PropertyInfo)GuardField("s_WindowProperty").GetValue(null);
            var activeProperty = (PropertyInfo)GuardField("s_ContextActiveProperty").GetValue(null);
            object originalWindow = windowProperty.GetValue(context);
            var view = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                windowProperty.SetValue(context, null);
                GuardField("s_ActiveSceneView").SetValue(null, view);
                var phase = GuardField("s_Phase");
                phase.SetValue(null, Enum.Parse(phase.FieldType, "Flying"));
                var held = GuardField("s_HeldFlyKeys");
                held.SetValue(null, Enum.Parse(held.FieldType, keyMask));
                OmniCameraFlyModeContextGuard.PrepareForStateChange();
                assertion(view, context);
            }
            finally
            {
                activeProperty.SetValue(context, false);
                InvokeGuard("ReleaseGuardedWindowNow");
                windowProperty.SetValue(context, originalWindow);
                UnityEngine.Object.DestroyImmediate(view);
                Assert.That(OmniCameraFlyModeContextGuard.IsSupportedForTesting, Is.True);
            }
        }

        [Test]
        public void CameraFlyContextGuard_ShortcutEndRetainsLeaseWhileRmbContextRemainsActive()
        {
            WithGuardLease("Down", (view, context) =>
            {
                var active = (PropertyInfo)GuardField("s_ContextActiveProperty").GetValue(null);
                active.SetValue(context, true);
                InvokeGuard("OnBeforeUnityShortcutInvoked", null,
                    new ShortcutArguments { context = context, stage = ShortcutStage.End });
                InvokeGuard("ReconcileContextLease");
                Assert.That(OmniCameraFlyModeContextGuard.GetSnapshotForTesting().GuardedSceneViewEntityId,
                    Is.Not.Zero, "Releasing Q must not end an ongoing RMB gesture.");
                active.SetValue(context, false);
                InvokeGuard("ReconcileContextLease");
                Assert.That(OmniCameraFlyModeContextGuard.GetSnapshotForTesting().Phase, Is.EqualTo("Idle"));
            });
        }

        [Test]
        public void CameraFlyContextGuard_UnrelatedShortcutEndDoesNotClearLocalFlyLatch()
        {
            WithGuardLease("Down", (view, context) =>
            {
                InvokeGuard("OnBeforeUnityShortcutInvoked", null,
                    new ShortcutArguments { context = new object(), stage = ShortcutStage.End });
                InvokeGuard("ReconcileContextLease");
                Assert.That(OmniCameraFlyModeContextGuard.GetSnapshotForTesting().HasLatchedFlyKey, Is.True);
            });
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

        private static FieldInfo GuardField(string name) =>
            typeof(OmniCameraFlyModeContextGuard).GetField(name, BindingFlags.NonPublic | BindingFlags.Static);

        private static void InvokeGuard(string name, params object[] arguments) =>
            typeof(OmniCameraFlyModeContextGuard).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, arguments);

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
