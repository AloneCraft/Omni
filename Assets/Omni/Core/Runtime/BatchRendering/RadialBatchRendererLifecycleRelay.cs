using System.Collections.Generic;
using UnityEngine;

namespace Omni.BatchRendering
{
    /// <summary>
    /// 明示Registerされた動的Rendererの破棄だけをRegistryへ通知します。
    /// Updateを持たず、Object破棄時以外は処理しません。
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("")]
    internal sealed class RadialBatchRendererLifecycleRelay : MonoBehaviour
    {
        private readonly List<TrackedRenderer> m_Tracked = new();

        internal void Track(ulong rendererEntityId, int entryIndex, uint generation)
        {
            for (int index = 0; index < m_Tracked.Count; index++)
            {
                if (m_Tracked[index].RendererEntityId != rendererEntityId)
                {
                    continue;
                }

                m_Tracked[index] = new TrackedRenderer(
                    rendererEntityId,
                    entryIndex,
                    generation);
                return;
            }

            m_Tracked.Add(new TrackedRenderer(
                rendererEntityId,
                entryIndex,
                generation));
        }

        private void OnDestroy()
        {
            for (int index = 0; index < m_Tracked.Count; index++)
            {
                TrackedRenderer tracked = m_Tracked[index];
                RadialBatchRendererRegistry.NotifyRendererDestroyed(
                    tracked.RendererEntityId,
                    tracked.EntryIndex,
                    tracked.Generation);
            }

            m_Tracked.Clear();
        }

        private readonly struct TrackedRenderer
        {
            internal TrackedRenderer(
                ulong rendererEntityId,
                int entryIndex,
                uint generation)
            {
                RendererEntityId = rendererEntityId;
                EntryIndex = entryIndex;
                Generation = generation;
            }

            internal ulong RendererEntityId { get; }

            internal int EntryIndex { get; }

            internal uint Generation { get; }
        }
    }
}
