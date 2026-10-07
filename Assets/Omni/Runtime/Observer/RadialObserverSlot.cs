using Omni.Localization;
using UnityEngine;

namespace Omni.Observer
{
    /// <summary>枠が周回か固定角度かです。</summary>
    public enum ObserverSlotKind
    {
        Orbit = 0,
        Fixed = 1,
    }

    /// <summary>
    /// 観察枠1つの設定です。Cameraとレイアウト上の番号（<see cref="RadialObserverLayout"/> の枠番号）を持ち、
    /// 配置と表示は <see cref="RadialObserverRig"/> が決めます。
    /// 平行投影のCameraは、Radialでは写像が常に恒等になり変形後の世界を見られないため使いません。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Omni/Radial Observer Slot")]
    public sealed class RadialObserverSlot : MonoBehaviour
    {
        [SerializeField] private Camera m_Camera;
        [SerializeField, Range(0, RadialObserverLayout.SlotCount - 1)] private int m_Index;
        [SerializeField] private ObserverSlotKind m_Kind = ObserverSlotKind.Orbit;

        [Tooltip("固定枠の水平角（度）。0でCから見て+Z側の世界を正面に見ます。")]
        [SerializeField, Range(-180f, 180f)] private float m_Yaw;

        [Tooltip("固定枠の仰角（度、±89）。正の値で上から見下ろします。")]
        [SerializeField, Range(-89f, 89f)] private float m_Pitch;

        [SerializeField, Range(5f, 120f)] private float m_FieldOfView = 50f;

        /// <summary>この枠のCamera。未設定なら同じ階層の子から探します。</summary>
        public Camera Camera
        {
            get
            {
                if (m_Camera == null)
                {
                    m_Camera = GetComponentInChildren<Camera>(true);
                }

                return m_Camera;
            }
        }

        /// <summary><see cref="RadialObserverLayout"/> の枠番号です。</summary>
        public int Index => m_Index;

        public ObserverSlotKind Kind => m_Kind;
        public float Yaw => m_Yaw;
        public float Pitch => m_Pitch;
        public float FieldOfView => m_FieldOfView;

        /// <summary>コードから枠を構成します（Prefab生成とテスト用）。</summary>
        public void Configure(
            Camera camera, int index, ObserverSlotKind kind, float yaw, float pitch, float fieldOfView)
        {
            m_Camera = camera;
            m_Index = Mathf.Clamp(index, 0, RadialObserverLayout.SlotCount - 1);
            m_Kind = kind;
            m_Yaw = yaw;
            m_Pitch = pitch;
            m_FieldOfView = fieldOfView;
        }

        private void OnValidate()
        {
            if (m_Camera != null && m_Camera.orthographic)
            {
                Debug.LogWarning(
                    OmniL10n.Tr(
                        "[Omni] Radial Observer Slot '{0}' uses an orthographic camera. Radial mapping is " +
                        "always identity for orthographic cameras, so the warped world cannot be observed. " +
                        "Use a perspective camera.",
                        name),
                    this);
            }
        }
    }
}
