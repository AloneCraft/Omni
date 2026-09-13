using UnityEngine;

namespace Omni.BatchRendering
{
    /// <summary>
    /// 親階層を含むGameObjectのactive切替をScene BRG residentへ通知します。
    /// Updateを持たず、UnityのOnEnable/OnDisable時だけ動くため、通常フレームでは無負荷です。
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("")]
    internal sealed class RadialSceneBatchVisibilityRelay : MonoBehaviour
    {
        private RadialSceneBatchBackend m_Owner;
        private MeshRenderer m_Renderer;
        private int m_ResidentIndex;
        private ulong m_RendererEntityId;

        internal void Configure(
            RadialSceneBatchBackend owner,
            int residentIndex,
            MeshRenderer renderer)
        {
            m_Owner = owner;
            m_ResidentIndex = residentIndex;
            m_Renderer = renderer;
            m_RendererEntityId =
                renderer != null
                    ? EntityId.ToULong(renderer.GetEntityId())
                    : 0UL;
            NotifyCurrentState();
        }

        internal void Detach()
        {
            m_Owner = null;
            m_Renderer = null;
            m_ResidentIndex = 0;
            m_RendererEntityId = 0UL;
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

        private void OnDestroy()
        {
            // Backend解放時はDetach済みです。Authoring GameObject自体の破棄だけを
            // membership Patchへ送り、次TickのTransform jobより先にslotを外します。
            if (m_Owner != null)
            {
                RadialSceneBatchRendererService.RequestKnownMembershipRemoval(
                    m_RendererEntityId);
            }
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
