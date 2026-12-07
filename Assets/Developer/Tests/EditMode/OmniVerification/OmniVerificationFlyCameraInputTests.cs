using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omni.Verification.Tests
{
    /// <summary>Input Systemの実device stateから、Verification用RMBクラッチと移動契約を検証します。</summary>
    public sealed class OmniVerificationFlyCameraInputTests : InputTestFixture
    {
        private Keyboard m_Keyboard;
        private Mouse m_Mouse;
        private CursorLockMode m_OriginalLockState;
        private bool m_OriginalCursorVisible;

        public override void Setup()
        {
            base.Setup();
            m_Keyboard = InputSystem.AddDevice<Keyboard>();
            m_Mouse = InputSystem.AddDevice<Mouse>();
            m_OriginalLockState = Cursor.lockState;
            m_OriginalCursorVisible = Cursor.visible;
        }

        public override void TearDown()
        {
            Cursor.lockState = m_OriginalLockState;
            Cursor.visible = m_OriginalCursorVisible;
            base.TearDown();
        }

        [Test]
        public void WithoutRightMouse_InputDoesNotChangePose()
        {
            GameObject owner = CreateCamera("No RMB camera", out OmniVerificationFlyCamera controller);
            try
            {
                Vector3 position = owner.transform.position;
                Quaternion rotation = owner.transform.rotation;
                Press(m_Keyboard.wKey);
                Set(m_Mouse.delta, new Vector2(80f, -40f));

                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 1f);

                Assert.That(owner.transform.position, Is.EqualTo(position));
                Assert.That(owner.transform.rotation, Is.EqualTo(rotation));
                Assert.That(controller.IsCapturingForTesting, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void RightMouse_WasdQeAndShiftUseConfiguredSpeed()
        {
            GameObject owner = CreateCamera("Movement camera", out OmniVerificationFlyCamera controller);
            try
            {
                Press(m_Mouse.rightButton);
                Press(m_Keyboard.wKey);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 1f);
                Assert.That(owner.transform.position, Is.EqualTo(new Vector3(0f, 0f, 10f)));

                Release(m_Keyboard.wKey);
                Press(m_Keyboard.dKey);
                Press(m_Keyboard.eKey);
                Press(m_Keyboard.leftShiftKey);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 1f);
                Assert.That(owner.transform.position.x, Is.EqualTo(35.35534f).Within(0.001f));
                Assert.That(owner.transform.position.y, Is.EqualTo(35.35534f).Within(0.001f));
                Assert.That(owner.transform.position.z, Is.EqualTo(10f).Within(0.001f));


                Release(m_Keyboard.dKey);
                Release(m_Keyboard.eKey);
                Release(m_Keyboard.leftShiftKey);
                Press(m_Keyboard.aKey);
                Press(m_Keyboard.qKey);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 1f);
                Assert.That(owner.transform.position.x, Is.LessThan(35.35534f));
                Assert.That(owner.transform.position.y, Is.LessThan(35.35534f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void RightMouse_MouseDeltaUpdatesYawPitchWithoutRoll()
        {
            GameObject owner = CreateCamera("Look camera", out OmniVerificationFlyCamera controller);
            try
            {
                Press(m_Mouse.rightButton);
                Set(m_Mouse.delta, new Vector2(100f, -50f));

                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 0f);

                Vector3 euler = owner.transform.rotation.eulerAngles;
                Assert.That(Mathf.DeltaAngle(0f, euler.x), Is.EqualTo(6f).Within(0.01f));
                Assert.That(Mathf.DeltaAngle(0f, euler.y), Is.EqualTo(12f).Within(0.01f));
                Assert.That(Mathf.DeltaAngle(0f, euler.z), Is.EqualTo(0f).Within(0.01f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void EscapeFocusLossAndDisableReleaseUntilNextRightMousePress()
        {
            GameObject owner = CreateCamera("Cursor lifecycle camera", out OmniVerificationFlyCamera controller);
            try
            {
                Press(m_Mouse.rightButton);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 0f);
                Assert.That(controller.IsCapturingForTesting, Is.True);

                Press(m_Keyboard.escapeKey);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 0f);
                Assert.That(controller.IsCapturingForTesting, Is.False);
                Assert.That(controller.IsWaitingForRightMouseReleaseForTesting, Is.True);

                Release(m_Keyboard.escapeKey);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 0f);
                Assert.That(controller.IsCapturingForTesting, Is.False);

                Release(m_Mouse.rightButton);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 0f);
                Assert.That(controller.IsWaitingForRightMouseReleaseForTesting, Is.False);

                Press(m_Mouse.rightButton);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 0f);
                Assert.That(controller.IsCapturingForTesting, Is.True);

                controller.SimulateFocusLossForTesting();
                Assert.That(controller.IsCapturingForTesting, Is.False);
                Assert.That(controller.IsWaitingForRightMouseReleaseForTesting, Is.True);

                Release(m_Mouse.rightButton);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 0f);
                Press(m_Mouse.rightButton);
                controller.ProcessInputFrame(m_Keyboard, m_Mouse, 0f);
                Assert.That(controller.IsCapturingForTesting, Is.True);

                controller.SimulateDisableForTesting();
                Assert.That(controller.IsCapturingForTesting, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void RadialCameraPresenceDoesNotChangeMovement()
        {
            GameObject nativeOwner = CreateCamera("Native camera", out OmniVerificationFlyCamera nativeController);
            GameObject radialOwner = CreateCamera("Radial camera", out OmniVerificationFlyCamera radialController);
            radialOwner.AddComponent<RadialCamera>();
            try
            {
                Press(m_Mouse.rightButton);
                Press(m_Keyboard.wKey);

                nativeController.ProcessInputFrame(m_Keyboard, m_Mouse, 0.5f);
                radialController.ProcessInputFrame(m_Keyboard, m_Mouse, 0.5f);

                Assert.That(radialOwner.transform.position, Is.EqualTo(nativeOwner.transform.position));
                Assert.That(radialOwner.transform.rotation, Is.EqualTo(nativeOwner.transform.rotation));
            }
            finally
            {
                Object.DestroyImmediate(radialOwner);
                Object.DestroyImmediate(nativeOwner);
            }
        }

        private static GameObject CreateCamera(
            string name,
            out OmniVerificationFlyCamera controller)
        {
            var owner = new GameObject(name);
            owner.AddComponent<Camera>();
            controller = owner.AddComponent<OmniVerificationFlyCamera>();
            return owner;
        }
    }
}
