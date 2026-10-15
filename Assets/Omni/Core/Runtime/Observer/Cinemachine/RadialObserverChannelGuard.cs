using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

namespace Omni.Observer
{
    /// <summary>
    /// 観察枠のVirtual Cameraを、その枠のBrainだけが拾うように分離します。
    /// <para>
    /// CinemachineBrainの既定のChannelMaskは「全チャンネル」で、シーン内の別のBrain
    /// （ゲーム側の主カメラ）が観察枠のVirtual Cameraを拾うと、主カメラが観察位置へ動いてしまいます。
    /// そのため、枠ごとに専用のOutputChannel（Channel01〜05）を割り当て、枠のBrainをそのチャンネルだけにし、
    /// 有効化時点で存在する他のBrainからこのチャンネルを外します（無効化時に元へ戻します）。
    /// 有効化より後に作られたBrainは対象外なので、その場合はそのBrainのChannelMaskを設定してください。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    [AddComponentMenu("Omni/Radial Observer Channel Guard")]
    public sealed class RadialObserverChannelGuard : MonoBehaviour
    {
        [SerializeField] private RadialObserverSlot m_Slot;
        [SerializeField] private CinemachineBrain m_Brain;
        [SerializeField] private CinemachineCamera m_VirtualCamera;

        private struct Saved
        {
            public CinemachineBrain Brain;
            public OutputChannels Mask;
        }

        private readonly List<Saved> m_Saved = new();
        private OutputChannels m_Channel;

        /// <summary>枠番号に対応する観察専用チャンネルです（枠0→Channel01 … 枠4→Channel05）。</summary>
        public static OutputChannels ChannelForSlot(int slotIndex)
        {
            return (OutputChannels)(2u << Mathf.Clamp(slotIndex, 0, RadialObserverLayout.SlotCount - 1));
        }

        /// <summary>コードから構成します（Prefab生成とテスト用）。</summary>
        public void Configure(
            RadialObserverSlot slot, CinemachineBrain brain, CinemachineCamera virtualCamera)
        {
            m_Slot = slot;
            m_Brain = brain;
            m_VirtualCamera = virtualCamera;
        }

        private void OnEnable()
        {
            if (m_Slot == null || m_Brain == null || m_VirtualCamera == null)
            {
                return;
            }

            m_Channel = ChannelForSlot(m_Slot.Index);
            m_VirtualCamera.OutputChannel = m_Channel;
            m_Brain.ChannelMask = m_Channel;

            CinemachineBrain[] brains = FindObjectsByType<CinemachineBrain>(FindObjectsSortMode.None);
            for (int i = 0; i < brains.Length; i++)
            {
                CinemachineBrain other = brains[i];
                if (other == m_Brain || ((uint)other.ChannelMask & (uint)m_Channel) == 0u)
                {
                    continue;
                }

                m_Saved.Add(new Saved { Brain = other, Mask = other.ChannelMask });
                other.ChannelMask = (OutputChannels)((uint)other.ChannelMask & ~(uint)m_Channel);
            }
        }

        private void OnDisable()
        {
            for (int i = 0; i < m_Saved.Count; i++)
            {
                Saved saved = m_Saved[i];
                if (saved.Brain != null)
                {
                    saved.Brain.ChannelMask = (OutputChannels)((uint)saved.Brain.ChannelMask | (uint)m_Channel);
                }
            }

            m_Saved.Clear();
        }
    }
}
