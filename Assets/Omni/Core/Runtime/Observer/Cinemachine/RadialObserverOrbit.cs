using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omni.Observer
{
    /// <summary>
    /// 観察枠1つのCinemachine仮想カメラを駆動します。
    /// <para>
    /// 距離は枠の固定距離（<see cref="ObserverFrame.FixedDistance"/>）です。
    /// 桁違いのスケール間を滑らかに動くよう、距離はlog空間でSmoothDampします。
    /// 周回枠は自動周回し、右ボタンドラッグ（枠の内側）で手動回転、ホイールで拡縮、操作後は一定時間おいて周回を再開します。
    /// 固定枠は角度を固定します。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(200)]
    [AddComponentMenu("Omni/Radial Observer Orbit")]
    public sealed class RadialObserverOrbit : MonoBehaviour
    {
        [SerializeField] private RadialObserverRig m_Rig;
        [SerializeField] private RadialObserverSlot m_Slot;
        [SerializeField] private CinemachineCamera m_VirtualCamera;
        [SerializeField] private CinemachineOrbitalFollow m_Orbital;

        [Header("Auto orbit (Orbit slot only)")]
        [SerializeField, Min(0f)] private float m_SpinDegreesPerSecond = 12f;
        [SerializeField, Min(0f)] private float m_ResumeDelaySeconds = 3f;

        [Header("Input (Orbit slot only)")]
        [SerializeField, Min(0f)] private float m_DragDegreesPerPixel = 0.2f;
        [SerializeField, Min(0f)] private float m_ZoomPerScrollUnit = 0.0015f;

        [Header("Distance")]
        [SerializeField, Min(0.01f)] private float m_DistanceSmoothSeconds = 0.4f;

        private float m_LogRadius;
        private float m_LogVelocity;
        private bool m_HasRadius;
        private float m_LastInputTime = float.NegativeInfinity;

        /// <summary>コードから構成します（Prefab生成とテスト用）。</summary>
        public void Configure(
            RadialObserverRig rig, RadialObserverSlot slot,
            CinemachineCamera virtualCamera, CinemachineOrbitalFollow orbital)
        {
            m_Rig = rig;
            m_Slot = slot;
            m_VirtualCamera = virtualCamera;
            m_Orbital = orbital;
        }

        private void OnDisable()
        {
            m_HasRadius = false;
            m_LogVelocity = 0f;
        }

        private void Update()
        {
            if (m_Rig == null || m_Slot == null || m_Orbital == null ||
                !m_Rig.TryGetFrame(out ObserverFrame frame))
            {
                return;
            }

            Camera slotCamera = m_Slot.Camera;
            float aspect = slotCamera != null ? slotCamera.aspect : 16f / 9f;
            float targetRadius = frame.FixedDistance;
            float radius = SmoothRadius(targetRadius);

            m_Orbital.Radius = radius;
            ApplyLens(radius, frame.BoundingRadius);

            InputAxis horizontal = m_Orbital.HorizontalAxis;
            InputAxis vertical = m_Orbital.VerticalAxis;
            InputAxis radial = m_Orbital.RadialAxis;
            if (m_Slot.Kind == ObserverSlotKind.Fixed)
            {
                horizontal.Value = horizontal.ClampValue(m_Slot.Yaw);
                vertical.Value = vertical.ClampValue(m_Slot.Pitch);
            }
            else
            {
                DriveOrbit(slotCamera, ref horizontal, ref vertical, ref radial);
            }

            m_Orbital.HorizontalAxis = horizontal;
            m_Orbital.VerticalAxis = vertical;
            m_Orbital.RadialAxis = radial;
        }

        private float SmoothRadius(float targetRadius)
        {
            float logTarget = Mathf.Log(Mathf.Max(targetRadius, 1e-6f));
            if (!m_HasRadius)
            {
                m_LogRadius = logTarget;
                m_LogVelocity = 0f;
                m_HasRadius = true;
            }
            else
            {
                m_LogRadius = Mathf.SmoothDamp(
                    m_LogRadius, logTarget, ref m_LogVelocity, m_DistanceSmoothSeconds,
                    Mathf.Infinity, Time.unscaledDeltaTime);
            }

            return Mathf.Exp(m_LogRadius);
        }

        /// <summary>
        /// 近遠クリップを距離に比例させます。内容は注視点を中心とする半径Rの球の中にあるので、
        /// 最も近い点は <c>distance − R</c>、最も遠い点は <c>distance + R</c> です。
        /// </summary>
        private void ApplyLens(float distance, float boundingRadius)
        {
            if (m_VirtualCamera == null)
            {
                return;
            }

            LensSettings lens = m_VirtualCamera.Lens;
            lens.FieldOfView = m_Slot.FieldOfView;
            lens.NearClipPlane = Mathf.Max(
                Mathf.Max(distance * 1e-3f, (distance - boundingRadius) * 0.5f), 1e-4f);
            lens.FarClipPlane = Mathf.Max((distance + boundingRadius) * 1.1f, lens.NearClipPlane * 10f);
            m_VirtualCamera.Lens = lens;
        }

        private void DriveOrbit(
            Camera slotCamera, ref InputAxis horizontal, ref InputAxis vertical, ref InputAxis radial)
        {
            bool interacted = false;
            Mouse mouse = Mouse.current;
            if (mouse != null && slotCamera != null &&
                slotCamera.pixelRect.Contains(mouse.position.ReadValue()))
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    if (delta != Vector2.zero)
                    {
                        horizontal.Value = horizontal.ClampValue(
                            horizontal.Value + delta.x * m_DragDegreesPerPixel);
                        vertical.Value = vertical.ClampValue(
                            vertical.Value - delta.y * m_DragDegreesPerPixel);
                    }

                    interacted = true;
                }

                float scroll = mouse.scroll.ReadValue().y;
                if (scroll != 0f)
                {
                    radial.Value = radial.ClampValue(
                        radial.Value * Mathf.Exp(-scroll * m_ZoomPerScrollUnit));
                    interacted = true;
                }
            }

            if (interacted)
            {
                m_LastInputTime = Time.unscaledTime;
            }
            else if (Time.unscaledTime - m_LastInputTime >= m_ResumeDelaySeconds)
            {
                horizontal.Value = horizontal.ClampValue(
                    horizontal.Value + m_SpinDegreesPerSecond * Time.unscaledDeltaTime);
            }
        }
    }
}
