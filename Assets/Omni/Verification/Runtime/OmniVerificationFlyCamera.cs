using UnityEngine;
using UnityEngine.InputSystem;
using LogicalTransform = Omni.Logical.Transform;

namespace Omni.Verification
{
    /// <summary>
    /// Verification配下の主操作Cameraにだけ付与する、Play Mode専用の自由飛行入力です。
    /// Logical TransformがあるCameraでは固定小数点の姿勢を正本として更新します。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class OmniVerificationFlyCamera : MonoBehaviour
    {
        private const float MaximumPitchDegrees = 89f;

        [Header("Verification flight")]
        [SerializeField, Min(0.001f)] private float movementSpeed = 10f;
        [SerializeField, Min(1f)] private float shiftMultiplier = 5f;
        [SerializeField, Min(0.001f)] private float mouseSensitivity = 0.12f;

        private LogicalTransform m_LogicalTransform;
        private float m_YawDegrees;
        private float m_PitchDegrees;
        private bool m_IsCapturing;
        private bool m_WaitForRightMouseRelease;
        private CursorLockMode m_PreviousLockState;
        private bool m_PreviousCursorVisible;

        /// <summary>Inspector又は生成器が主操作Cameraへ安全に付与する入口です。</summary>
        public static OmniVerificationFlyCamera GetOrAdd(Camera camera)
        {
            if (camera == null)
            {
                return null;
            }

            return camera.TryGetComponent(out OmniVerificationFlyCamera existing)
                ? existing
                : camera.gameObject.AddComponent<OmniVerificationFlyCamera>();
        }

        /// <summary>巨大Fixture近傍でも同じ入力経路を使えるよう移動速度だけを調整します。</summary>
        public void ConfigureMovementSpeed(float metersPerSecond)
        {
            if (float.IsFinite(metersPerSecond) && metersPerSecond > 0f)
                movementSpeed = metersPerSecond;
        }

        private void Awake()
        {
            RefreshLogicalTransform();
            ReadPitchAndYaw(ReadUnityRotation());
        }

        private void OnDisable()
        {
            ReleaseCursor();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                ReleaseCursorAndWaitForRightMouseRelease();
            }
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            ProcessInputFrame(Keyboard.current, Mouse.current, Time.unscaledDeltaTime);
        }

        /// <summary>Input Systemの1フレーム分を適用します。EditModeテストも同じ経路を使用します。</summary>
        internal void ProcessInputFrame(Keyboard keyboard, Mouse mouse, float unscaledDeltaTime)
        {
            if (keyboard == null || mouse == null)
            {
                ReleaseCursor();
                return;
            }

            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                ReleaseCursorAndWaitForRightMouseRelease();
                return;
            }

            if (!mouse.rightButton.isPressed)
            {
                m_WaitForRightMouseRelease = false;
                ReleaseCursor();
                return;
            }

            if (m_WaitForRightMouseRelease)
            {
                return;
            }

            CaptureCursor();
            ApplyLook(mouse.delta.ReadValue());
            ApplyMovement(keyboard, Mathf.Max(0f, unscaledDeltaTime));
        }

        internal bool IsCapturingForTesting => m_IsCapturing;
        internal bool IsWaitingForRightMouseReleaseForTesting => m_WaitForRightMouseRelease;

        internal void SimulateFocusLossForTesting()
        {
            OnApplicationFocus(false);
        }

        internal void SimulateDisableForTesting()
        {
            OnDisable();
        }

        private void CaptureCursor()
        {
            if (m_IsCapturing)
            {
                return;
            }

            m_PreviousLockState = Cursor.lockState;
            m_PreviousCursorVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            m_IsCapturing = true;
        }

        private void ReleaseCursor()
        {
            if (!m_IsCapturing)
            {
                return;
            }

            Cursor.lockState = m_PreviousLockState;
            Cursor.visible = m_PreviousCursorVisible;
            m_IsCapturing = false;
        }

        private void ReleaseCursorAndWaitForRightMouseRelease()
        {
            m_WaitForRightMouseRelease = true;
            ReleaseCursor();
        }

        private void ApplyLook(Vector2 mouseDelta)
        {
            m_YawDegrees += mouseDelta.x * mouseSensitivity;
            m_PitchDegrees = Mathf.Clamp(
                m_PitchDegrees - mouseDelta.y * mouseSensitivity,
                -MaximumPitchDegrees,
                MaximumPitchDegrees);
            WriteRotation(Quaternion.Euler(m_PitchDegrees, m_YawDegrees, 0f));
        }

        private void ApplyMovement(Keyboard keyboard, float unscaledDeltaTime)
        {
            Vector3 localDirection = Vector3.zero;
            if (keyboard.wKey.isPressed) localDirection.z += 1f;
            if (keyboard.sKey.isPressed) localDirection.z -= 1f;
            if (keyboard.aKey.isPressed) localDirection.x -= 1f;
            if (keyboard.dKey.isPressed) localDirection.x += 1f;
            if (keyboard.qKey.isPressed) localDirection.y -= 1f;
            if (keyboard.eKey.isPressed) localDirection.y += 1f;
            if (localDirection.sqrMagnitude <= 0f)
            {
                return;
            }

            float multiplier = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed
                ? shiftMultiplier
                : 1f;
            Vector3 worldStep = ReadUnityRotation() * localDirection.normalized *
                (movementSpeed * multiplier * unscaledDeltaTime);
            WritePositionDelta(worldStep);
        }

        private void RefreshLogicalTransform()
        {
            if (m_LogicalTransform == null)
            {
                TryGetComponent(out m_LogicalTransform);
            }
        }

        private Quaternion ReadUnityRotation()
        {
            RefreshLogicalTransform();
            if (m_LogicalTransform != null &&
                m_LogicalTransform.LocalRotation.TryToFloat4(
                    out float x, out float y, out float z, out float w))
            {
                return new Quaternion(x, y, z, w);
            }

            return transform.rotation;
        }

        private void ReadPitchAndYaw(Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            m_YawDegrees = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            m_PitchDegrees = -Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        private void WriteRotation(Quaternion rotation)
        {
            RefreshLogicalTransform();
            if (m_LogicalTransform != null && Omni.Logical.Quaternion.TryFromFloat4(
                    rotation.x, rotation.y, rotation.z, rotation.w,
                    out Omni.Logical.Quaternion logicalRotation))
            {
                m_LogicalTransform.LocalRotation = logicalRotation;
                m_LogicalTransform.SyncUnityTransform();
                return;
            }

            transform.rotation = rotation;
        }

        private void WritePositionDelta(Vector3 worldStep)
        {
            RefreshLogicalTransform();
            if (m_LogicalTransform != null &&
                Omni.Logical.Vector3.TryFromFloat3(worldStep, out Omni.Logical.Vector3 logicalStep) &&
                Omni.Logical.Vector3.TryAdd(
                    m_LogicalTransform.LocalPosition, logicalStep,
                    out Omni.Logical.Vector3 nextPosition))
            {
                m_LogicalTransform.LocalPosition = nextPosition;
                m_LogicalTransform.SyncUnityTransform();
                return;
            }

            transform.position += worldStep;
        }
    }
}
