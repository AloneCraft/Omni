using System;
using System.Threading;

namespace Omni
{
    /// <summary>
    /// 描画キャッシュが依存できる正本の領域です。異なる寿命を同じdirty flagへ混ぜません。
    /// </summary>
    [Flags]
    internal enum OmniRenderCacheDomain : byte
    {
        None = 0,
        SceneTopology = 1 << 0,
        RendererCompatibility = 1 << 1,
        RendererState = 1 << 2,
        PersistentOwnership = 1 << 3,
        BackendOwnership = 1 << 4,
        View = 1 << 5,
        FrameTransient = 1 << 6,
        AllPersistent = SceneTopology | RendererCompatibility | RendererState |
                        PersistentOwnership | BackendOwnership | View,
        All = AllPersistent | FrameTransient,
    }

    /// <summary>世代を進めた原因です。文字列をhot pathへ持ち込まない診断用の固定値です。</summary>
    internal enum OmniRenderCacheChangeReason : byte
    {
        None = 0,
        ManualRefresh,
        SceneTopologyChanged,
        HierarchyMembershipChanged,
        MaterialReferenceChanged,
        RendererStateChanged,
        PersistentOwnershipAcquired,
        PersistentOwnershipReleased,
        BackendActivated,
        BackendReleased,
        ViewPublished,
        ViewRemoved,
        FrameScopeChanged,
        CacheReset,
    }

    /// <summary>
    /// 各正本領域の不変な世代スナップショットです。値型比較だけなので割り当てません。
    /// </summary>
    internal readonly struct OmniRenderCacheStamp
    {
        internal OmniRenderCacheStamp(
            ulong sceneTopology,
            ulong rendererCompatibility,
            ulong rendererState,
            ulong persistentOwnership,
            ulong backendOwnership,
            ulong view,
            ulong frameTransient)
        {
            SceneTopology = sceneTopology;
            RendererCompatibility = rendererCompatibility;
            RendererState = rendererState;
            PersistentOwnership = persistentOwnership;
            BackendOwnership = backendOwnership;
            View = view;
            FrameTransient = frameTransient;
        }

        internal ulong SceneTopology { get; }
        internal ulong RendererCompatibility { get; }
        internal ulong RendererState { get; }
        internal ulong PersistentOwnership { get; }
        internal ulong BackendOwnership { get; }
        internal ulong View { get; }
        internal ulong FrameTransient { get; }
    }

    /// <summary>
    /// 正本領域ごとの単調世代を保持します。書き込みは通知時だけ、通常描画はVolatile readだけです。
    /// </summary>
    internal sealed class OmniRenderCacheVersionVector
    {
        private long m_SceneTopology = 1;
        private long m_RendererCompatibility = 1;
        private long m_RendererState = 1;
        private long m_PersistentOwnership = 1;
        private long m_BackendOwnership = 1;
        private long m_View = 1;
        private long m_FrameTransient = 1;
        private int m_LastReason;

        internal OmniRenderCacheChangeReason LastReason =>
            (OmniRenderCacheChangeReason)Volatile.Read(ref m_LastReason);

        internal OmniRenderCacheStamp Capture()
        {
            return new OmniRenderCacheStamp(
                Read(ref m_SceneTopology),
                Read(ref m_RendererCompatibility),
                Read(ref m_RendererState),
                Read(ref m_PersistentOwnership),
                Read(ref m_BackendOwnership),
                Read(ref m_View),
                Read(ref m_FrameTransient));
        }

        internal void Invalidate(
            OmniRenderCacheDomain domains,
            OmniRenderCacheChangeReason reason)
        {
            if ((domains & OmniRenderCacheDomain.SceneTopology) != 0)
            {
                Advance(ref m_SceneTopology);
            }

            if ((domains & OmniRenderCacheDomain.RendererCompatibility) != 0)
            {
                Advance(ref m_RendererCompatibility);
            }

            if ((domains & OmniRenderCacheDomain.RendererState) != 0)
            {
                Advance(ref m_RendererState);
            }

            if ((domains & OmniRenderCacheDomain.PersistentOwnership) != 0)
            {
                Advance(ref m_PersistentOwnership);
            }

            if ((domains & OmniRenderCacheDomain.BackendOwnership) != 0)
            {
                Advance(ref m_BackendOwnership);
            }

            if ((domains & OmniRenderCacheDomain.View) != 0)
            {
                Advance(ref m_View);
            }

            if ((domains & OmniRenderCacheDomain.FrameTransient) != 0)
            {
                Advance(ref m_FrameTransient);
            }

            if (domains != OmniRenderCacheDomain.None)
            {
                Volatile.Write(ref m_LastReason, (int)reason);
            }
        }

        internal bool IsCurrent(
            in OmniRenderCacheStamp stamp,
            OmniRenderCacheDomain dependencies)
        {
            return ((dependencies & OmniRenderCacheDomain.SceneTopology) == 0 ||
                    stamp.SceneTopology == Read(ref m_SceneTopology)) &&
                   ((dependencies & OmniRenderCacheDomain.RendererCompatibility) == 0 ||
                    stamp.RendererCompatibility == Read(ref m_RendererCompatibility)) &&
                   ((dependencies & OmniRenderCacheDomain.RendererState) == 0 ||
                    stamp.RendererState == Read(ref m_RendererState)) &&
                   ((dependencies & OmniRenderCacheDomain.PersistentOwnership) == 0 ||
                    stamp.PersistentOwnership == Read(ref m_PersistentOwnership)) &&
                   ((dependencies & OmniRenderCacheDomain.BackendOwnership) == 0 ||
                    stamp.BackendOwnership == Read(ref m_BackendOwnership)) &&
                   ((dependencies & OmniRenderCacheDomain.View) == 0 ||
                    stamp.View == Read(ref m_View)) &&
                   ((dependencies & OmniRenderCacheDomain.FrameTransient) == 0 ||
                    stamp.FrameTransient == Read(ref m_FrameTransient));
        }

        internal static ulong NextGenerationForTesting(ulong current)
        {
            return current == 0UL || current == ulong.MaxValue ? 1UL : current + 1UL;
        }

        private static ulong Read(ref long value)
        {
            return unchecked((ulong)Volatile.Read(ref value));
        }

        private static void Advance(ref long value)
        {
            while (true)
            {
                long current = Volatile.Read(ref value);
                long next = current <= 0 || current == long.MaxValue ? 1 : current + 1;
                if (Interlocked.CompareExchange(ref value, next, current) == current)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Omni描画キャッシュ全体が共有する世代正本です。個々のキャッシュは依存領域だけを比較します。
    /// </summary>
    internal static class OmniRenderCacheCoherency
    {
        private static readonly OmniRenderCacheVersionVector Versions = new();

        internal static OmniRenderCacheChangeReason LastReason => Versions.LastReason;

        internal static OmniRenderCacheStamp Capture() => Versions.Capture();

        internal static bool IsCurrent(
            in OmniRenderCacheStamp stamp,
            OmniRenderCacheDomain dependencies) =>
            Versions.IsCurrent(stamp, dependencies);

        internal static void Invalidate(
            OmniRenderCacheDomain domains,
            OmniRenderCacheChangeReason reason) =>
            Versions.Invalidate(domains, reason);
    }
}
