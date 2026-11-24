using UnityEngine;
using UnityEngine.InputSystem;

namespace Omni.Development.DotsRadial
{
    /// <summary>RMBと新Input SystemでLogical Cameraを移動するサンプル専用操作です。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class DotsRadialFlyCamera : MonoBehaviour
    {
        private const float MaximumPitchDegrees = 89f;

        [SerializeField, Min(0.01f)] private float movementSpeed = 18f;
        [SerializeField, Min(1f)] private float shiftMultiplier = 8f;
        [SerializeField, Min(0.001f)] private float mouseSensitivity = 0.12f;

        private Omni.Logical.Transform m_LogicalTransform;
        private float m_Yaw;
        private float m_Pitch;
        private bool m_Captured;
        private CursorLockMode m_PreviousLockMode;
        private bool m_PreviousCursorVisible;

        private void Awake()
        {
            TryGetComponent(out m_LogicalTransform);
            ReadAngles(ReadRotation());
        }

        private void OnDisable()
        {
            ReleaseCursor();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                ReleaseCursor();
            }
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (keyboard == null || mouse == null || keyboard.escapeKey.wasPressedThisFrame)
            {
                ReleaseCursor();
                return;
            }

            if (!mouse.rightButton.isPressed)
            {
                ReleaseCursor();
                return;
            }

            CaptureCursor();
            ApplyLook(mouse.delta.ReadValue());
            ApplyMovement(keyboard, Mathf.Max(0f, Time.unscaledDeltaTime));
        }

        /// <summary>Scene生成器が移動速度を設定します。</summary>
        public void ConfigureMovementSpeed(float metersPerSecond)
        {
            if (float.IsFinite(metersPerSecond) && metersPerSecond > 0f)
            {
                movementSpeed = metersPerSecond;
            }
        }

        private void ApplyLook(Vector2 delta)
        {
            m_Yaw += delta.x * mouseSensitivity;
            m_Pitch = Mathf.Clamp(
                m_Pitch - delta.y * mouseSensitivity,
                -MaximumPitchDegrees,
                MaximumPitchDegrees);
            WriteRotation(Quaternion.Euler(m_Pitch, m_Yaw, 0f));
        }

        private void ApplyMovement(Keyboard keyboard, float deltaTime)
        {
            UnityEngine.Vector3 local = UnityEngine.Vector3.zero;
            if (keyboard.wKey.isPressed) local.z += 1f;
            if (keyboard.sKey.isPressed) local.z -= 1f;
            if (keyboard.aKey.isPressed) local.x -= 1f;
            if (keyboard.dKey.isPressed) local.x += 1f;
            if (keyboard.qKey.isPressed) local.y -= 1f;
            if (keyboard.eKey.isPressed) local.y += 1f;
            if (local.sqrMagnitude <= 0f)
            {
                return;
            }

            float multiplier = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed
                ? shiftMultiplier
                : 1f;
            UnityEngine.Vector3 step = ReadRotation() * local.normalized *
                                       (movementSpeed * multiplier * deltaTime);
            WritePositionDelta(step);
        }

        private Quaternion ReadRotation()
        {
            if (m_LogicalTransform != null &&
                m_LogicalTransform.LocalRotation.TryToFloat4(
                    out float x, out float y, out float z, out float w))
            {
                return new Quaternion(x, y, z, w);
            }

            return transform.rotation;
        }

        private void ReadAngles(Quaternion rotation)
        {
            UnityEngine.Vector3 forward = rotation * UnityEngine.Vector3.forward;
            m_Yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            m_Pitch = -Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        private void WriteRotation(Quaternion rotation)
        {
            if (m_LogicalTransform != null &&
                Omni.Logical.Quaternion.TryFromFloat4(
                    rotation.x, rotation.y, rotation.z, rotation.w,
                    out Omni.Logical.Quaternion logicalRotation))
            {
                m_LogicalTransform.LocalRotation = logicalRotation;
                m_LogicalTransform.SyncUnityTransform();
                return;
            }

            transform.rotation = rotation;
        }

        private void WritePositionDelta(UnityEngine.Vector3 step)
        {
            if (m_LogicalTransform != null &&
                Omni.Logical.Vector3.TryFromFloat3(
                    new Unity.Mathematics.float3(step.x, step.y, step.z),
                    out Omni.Logical.Vector3 logicalStep) &&
                Omni.Logical.Vector3.TryAdd(
                    m_LogicalTransform.LocalPosition,
                    logicalStep,
                    out Omni.Logical.Vector3 next))
            {
                m_LogicalTransform.LocalPosition = next;
                m_LogicalTransform.SyncUnityTransform();
                return;
            }

            transform.position += step;
        }

        private void CaptureCursor()
        {
            if (m_Captured)
            {
                return;
            }

            m_PreviousLockMode = Cursor.lockState;
            m_PreviousCursorVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            m_Captured = true;
        }

        private void ReleaseCursor()
        {
            if (!m_Captured)
            {
                return;
            }

            Cursor.lockState = m_PreviousLockMode;
            Cursor.visible = m_PreviousCursorVisible;
            m_Captured = false;
        }
    }
}
