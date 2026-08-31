using UnityEngine;

namespace Omni.BatchRendering
{
    /// <summary>
    /// 親階層を含むGameObjectのactive切替をScene BRG residentへ通知します。
    /// Updateを持たず、UnityのOnEnable/OnDisable時だけ動くため、通常フレームでは無負荷です。
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class RadialSceneBatchVisibilityRelay : MonoBehaviour
    {
        private RadialSceneBatchBackend m_Owner;
        private MeshRenderer m_Renderer;
        private int m_ResidentIndex;

        internal void Configure(
            RadialSceneBatchBackend owner,
            int residentIndex,
            MeshRenderer renderer)
        {
            m_Owner = owner;
            m_ResidentIndex = residentIndex;
            m_Renderer = renderer;
            NotifyCurrentState();
        }

        internal void Detach()
        {
            m_Owner = null;
            m_Renderer = null;
            m_ResidentIndex = 0;
        }

        private void OnEnable()
        {
            NotifyCurrentState();
        }

        private void OnDisable()
        {
            m_Owner?.SetResidentVisibility(
                m_ResidentIndex,
                m_Renderer,
                hierarchyActive: false);
        }

        private void NotifyCurrentState()
        {
            m_Owner?.SetResidentVisibility(
                m_ResidentIndex,
                m_Renderer,
                gameObject.activeInHierarchy);
        }
    }
}
