using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Rendererの恒久描画抑止を識別する世代付きleaseです。
    /// 古いbackendが遅れて解放しても、新しいbackendの所有権には影響しません。
    /// </summary>
    internal readonly struct RadialRendererSuppressionLease
    {
        internal readonly Renderer Renderer;
        internal readonly ulong RendererEntityId;
        internal readonly uint Generation;

        internal RadialRendererSuppressionLease(
            Renderer renderer,
            ulong rendererEntityId,
            uint generation)
        {
            Renderer = renderer;
            RendererEntityId = rendererEntityId;
            Generation = generation;
        }

        internal bool IsValid =>
            !ReferenceEquals(Renderer, null) && RendererEntityId != 0UL && Generation != 0;
    }

    /// <summary>
    /// フレーム内の一時抑止所有者です。所有者ごとに同時に1本だけleaseを持てます。
    /// </summary>
    [Flags]
    internal enum RadialTransientSuppressionOwner : byte
    {
        None = 0,
        EditorBoundary = 1 << 0,
        CameraCompatibility = 1 << 1,
        Diagnostics = 1 << 2,
        FiniteSkinned = 1 << 3,
    }

    /// <summary>
    /// Rendererの一時描画抑止を解放する世代・所有者付きleaseです。
    /// 前フレームの遅延解放は、同じRendererの新しい一時所有権へ作用しません。
    /// </summary>
    internal readonly struct RadialRendererTransientSuppressionLease
    {
        internal RadialRendererTransientSuppressionLease(
            Renderer renderer,
            ulong rendererEntityId,
            uint generation,
            RadialTransientSuppressionOwner owner)
        {
            Renderer = renderer;
            RendererEntityId = rendererEntityId;
            Generation = generation;
            Owner = owner;
        }

        internal Renderer Renderer { get; }
        internal ulong RendererEntityId { get; }
        internal uint Generation { get; }
        internal RadialTransientSuppressionOwner Owner { get; }

        internal bool IsValid =>
            !ReferenceEquals(Renderer, null) && RendererEntityId != 0UL &&
            Generation != 0 && Owner != RadialTransientSuppressionOwner.None;
    }

    /// <summary>
    /// BRG等が元Rendererを恒久的に抑止する所有権の正本です。
    /// CameraやEditor previewの一時復元は必ずここを経由し、恒久所有中のfalse書き込みを拒否します。
    /// </summary>
    internal static class RadialRendererSuppressionRegistry
    {
        private sealed class Entry
        {
            internal Renderer Renderer;
            internal bool OriginalForceRenderingOff;
            internal uint Generation;
        }

        private struct TransientEntry
        {
            internal Renderer Renderer;
            internal bool OriginalForceRenderingOff;
            internal uint Generation;
            internal RadialTransientSuppressionOwner Owners;
        }

        private static readonly Dictionary<ulong, Entry> s_Entries = new();
        private static readonly Dictionary<ulong, TransientEntry> s_TransientEntries = new();
        private static uint s_NextTransientGeneration;

        /// <summary>Rendererを恒久抑止し、解放に必要な世代付きleaseを返します。</summary>
        internal static RadialRendererSuppressionLease AcquirePersistent(Renderer renderer)
        {
            if (renderer == null)
            {
                throw new ArgumentNullException(nameof(renderer));
            }

            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            if (s_Entries.TryGetValue(entityId, out Entry existing) &&
                ReferenceEquals(existing.Renderer, renderer))
            {
                existing.Generation = NextGeneration(existing.Generation);
                renderer.forceRenderingOff = true;
                NotifyPersistentOwnershipChanged(
                    OmniRenderCacheChangeReason.PersistentOwnershipAcquired);
                return CreateLease(existing, entityId);
            }

            // 破棄済みObjectのinstance IDが再利用された場合は古い記録を捨て、
            // 新しいRendererの現在値を正しい復元値として取り込みます。
            var entry = new Entry
            {
                Renderer = renderer,
                // LogicalProxyの一時抑止中にBRGが所有権を得ても、そのtrueを作者の元値として
                // 取り込みません。各層の下にあるAuthoring正本だけを保持します。
                OriginalForceRenderingOff =
                    ResolveBaseForceRenderingOff(
                        renderer,
                        RadialGlobalRenderSystem.ResolveCameraScopedBaseForceRenderingOff(
                            renderer,
                            Omni.Logical.RenderProxyRegistry.ResolveBaseForceRenderingOff(
                                renderer, renderer.forceRenderingOff))),
                Generation = 1,
            };
            s_Entries[entityId] = entry;
            renderer.forceRenderingOff = true;
            NotifyPersistentOwnershipChanged(
                OmniRenderCacheChangeReason.PersistentOwnershipAcquired);
            return CreateLease(entry, entityId);
        }

        /// <summary>
        /// backend世代交代時に元の復元値を維持したままlease世代を進め、描画抑止を再適用します。
        /// </summary>
        internal static RadialRendererSuppressionLease TransferPersistent(
            in RadialRendererSuppressionLease previous,
            Renderer renderer)
        {
            if (renderer == null)
            {
                throw new ArgumentNullException(nameof(renderer));
            }

            if (!TryGetCurrent(previous, renderer, out Entry entry))
            {
                return AcquirePersistent(renderer);
            }

            entry.Generation = NextGeneration(entry.Generation);
            renderer.forceRenderingOff = true;
            NotifyPersistentOwnershipChanged(
                OmniRenderCacheChangeReason.PersistentOwnershipAcquired);
            return CreateLease(entry, previous.RendererEntityId);
        }

        /// <summary>現在世代のleaseだけを解放し、最初の取得前の描画状態へ戻します。</summary>
        internal static void ReleasePersistent(in RadialRendererSuppressionLease lease)
        {
            if (!lease.IsValid ||
                !s_Entries.TryGetValue(lease.RendererEntityId, out Entry entry) ||
                entry.Generation != lease.Generation ||
                !ReferenceEquals(entry.Renderer, lease.Renderer))
            {
                return;
            }

            s_Entries.Remove(lease.RendererEntityId);
            if (entry.Renderer != null)
            {
                // BRG所有中に作られたProxyも同じAuthoring正本へrebaseします。
                // bounds-only Proxyは抑止せず、Unsupported ProxyだけがBRG解放後も抑止します。
                Omni.Logical.RenderProxyRegistry.RebaseForceRenderingOff(
                    entry.Renderer, entry.OriginalForceRenderingOff);
                entry.Renderer.forceRenderingOff =
                    entry.OriginalForceRenderingOff ||
                    Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(entry.Renderer) ||
                    IsTransientlySuppressed(entry.Renderer);
            }

            NotifyPersistentOwnershipChanged(
                OmniRenderCacheChangeReason.PersistentOwnershipReleased);
        }

        /// <summary>
        /// Camera／Editor境界がRendererを一時的に抑止します。
        /// 下位所有者が同じframeで状態を捕捉しても、現在のtrueではなく抑止前の値を解決できます。
        /// </summary>
        internal static RadialRendererTransientSuppressionLease AcquireTransient(
            Renderer renderer,
            RadialTransientSuppressionOwner owner)
        {
            if (renderer == null)
            {
                throw new ArgumentNullException(nameof(renderer));
            }

            if (!IsSingleOwner(owner))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(owner), owner, "一時抑止leaseは単一所有者で取得してください。");
            }

            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            if (s_TransientEntries.TryGetValue(entityId, out TransientEntry existing) &&
                ReferenceEquals(existing.Renderer, renderer))
            {
                existing.Owners |= owner;
                s_TransientEntries[entityId] = existing;
                renderer.forceRenderingOff = true;
                return CreateTransientLease(existing, entityId, owner);
            }

            // 永続所有権が先に存在する場合も、その強制trueではなく作者値を保存します。
            s_NextTransientGeneration = NextGeneration(s_NextTransientGeneration);
            var entry = new TransientEntry
            {
                Renderer = renderer,
                OriginalForceRenderingOff = ResolveBaseForceRenderingOff(
                    renderer,
                    RadialGlobalRenderSystem.ResolveCameraScopedBaseForceRenderingOff(
                        renderer,
                        Omni.Logical.RenderProxyRegistry.ResolveBaseForceRenderingOff(
                            renderer, renderer.forceRenderingOff))),
                Generation = s_NextTransientGeneration,
                Owners = owner,
            };
            s_TransientEntries[entityId] = entry;
            renderer.forceRenderingOff = true;
            return CreateTransientLease(entry, entityId, owner);
        }

        /// <summary>一時抑止を1所有者ぶん解放し、最後の所有者なら下位状態へ戻します。</summary>
        internal static void ReleaseTransient(
            in RadialRendererTransientSuppressionLease lease)
        {
            if (!lease.IsValid ||
                !s_TransientEntries.TryGetValue(
                    lease.RendererEntityId, out TransientEntry entry) ||
                entry.Generation != lease.Generation ||
                !ReferenceEquals(entry.Renderer, lease.Renderer) ||
                (entry.Owners & lease.Owner) == 0)
            {
                return;
            }

            // 破棄済みRendererにはUnity native propertyを書けない。entity id再利用前に
            // 全ownerの記録を捨て、後続の古いleaseは世代照合で無効にする。
            if (entry.Renderer == null)
            {
                s_TransientEntries.Remove(lease.RendererEntityId);
                return;
            }

            entry.Owners &= ~lease.Owner;
            if (entry.Owners != RadialTransientSuppressionOwner.None)
            {
                s_TransientEntries[lease.RendererEntityId] = entry;
                lease.Renderer.forceRenderingOff = true;
                return;
            }

            s_TransientEntries.Remove(lease.RendererEntityId);
            RestoreTransient(lease.Renderer, entry.OriginalForceRenderingOff);
        }

        /// <summary>
        /// カメラ固有処理等の一時状態を復元します。恒久所有中はfalseへの復元を拒否し、
        /// 元Rendererの二重描画を防ぎます。
        /// </summary>
        internal static void RestoreTransient(Renderer renderer, bool forceRenderingOff)
        {
            if (renderer == null)
            {
                return;
            }

            if (!forceRenderingOff &&
                (IsPersistentlySuppressed(renderer) ||
                 IsTransientlySuppressed(renderer) ||
                 Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(renderer)))
            {
                renderer.forceRenderingOff = true;
                return;
            }

            renderer.forceRenderingOff = forceRenderingOff;
        }

        /// <summary>Rendererが現在の恒久抑止所有者に保持されているかを返します。</summary>
        internal static bool IsPersistentlySuppressed(Renderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            return s_Entries.TryGetValue(entityId, out Entry entry) &&
                ReferenceEquals(entry.Renderer, renderer);
        }

        /// <summary>現在いずれかのCamera／Editor一時所有者が抑止中ならtrueです。</summary>
        internal static bool IsTransientlySuppressed(Renderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            return s_TransientEntries.TryGetValue(entityId, out TransientEntry entry) &&
                ReferenceEquals(entry.Renderer, renderer) &&
                entry.Owners != RadialTransientSuppressionOwner.None;
        }

        /// <summary>
        /// LogicalProxy等の一時所有者が復元値を記録するとき、BRG所有中の強制trueではなく
        /// BRGが保持するAuthoring正本を返します。
        /// </summary>
        internal static bool ResolveBaseForceRenderingOff(Renderer renderer,bool fallback)
        {
            if(renderer==null)
            {
                return fallback;
            }

            ulong entityId=EntityId.ToULong(renderer.GetEntityId());
            if(s_TransientEntries.TryGetValue(entityId,out TransientEntry transient)&&
                ReferenceEquals(transient.Renderer,renderer))
            {
                return transient.OriginalForceRenderingOff;
            }

            return s_Entries.TryGetValue(entityId,out Entry entry)&&
                ReferenceEquals(entry.Renderer,renderer)
                ? entry.OriginalForceRenderingOff
                : fallback;
        }

        /// <summary>
        /// BRGなどが描画所有中の元Rendererを、Editor Picking用の再利用リストへ追加します。
        /// 毎フレームのScene走査を避け、ユーザーがクリックした時だけAuthoring正本を参照します。
        /// </summary>
        /// <param name=destination>追加先。nullは許可しません。既存要素は保持します。</param>
        internal static void AppendPersistentlySuppressed(List<Renderer> destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            foreach (Entry entry in s_Entries.Values)
            {
                if (entry.Renderer != null)
                {
                    destination.Add(entry.Renderer);
                }
            }
        }

        private static bool TryGetCurrent(
            in RadialRendererSuppressionLease lease,
            Renderer renderer,
            out Entry entry)
        {
            entry = null;
            return lease.IsValid &&
                ReferenceEquals(lease.Renderer, renderer) &&
                s_Entries.TryGetValue(lease.RendererEntityId, out entry) &&
                entry.Generation == lease.Generation &&
                ReferenceEquals(entry.Renderer, renderer);
        }

        private static RadialRendererSuppressionLease CreateLease(Entry entry, ulong entityId)
        {
            return new RadialRendererSuppressionLease(
                entry.Renderer,
                entityId,
                entry.Generation);
        }

        private static RadialRendererTransientSuppressionLease CreateTransientLease(
            in TransientEntry entry,
            ulong entityId,
            RadialTransientSuppressionOwner owner)
        {
            return new RadialRendererTransientSuppressionLease(
                entry.Renderer,
                entityId,
                entry.Generation,
                owner);
        }

        private static bool IsSingleOwner(RadialTransientSuppressionOwner owner)
        {
            byte value = (byte)owner;
            return value != 0 && (value & (value - 1)) == 0;
        }

        private static void NotifyPersistentOwnershipChanged(
            OmniRenderCacheChangeReason reason)
        {
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.PersistentOwnership,
                reason);
        }

        /// <summary>
        /// Camera描画など一つの一時状態スコープ境界を公開します。RendererごとのAcquire/Releaseでは
        /// 呼ばず、所有者が1スコープにつき一度だけ呼ぶことで大量atomic更新を防ぎます。
        /// </summary>
        internal static void AdvanceTransientFrameScope()
        {
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.FrameTransient,
                OmniRenderCacheChangeReason.FrameScopeChanged);
        }

        private static uint NextGeneration(uint generation)
        {
            uint next = unchecked(generation + 1u);
            return next == 0u ? 1u : next;
        }

        /// <summary>テストで静的状態を隔離するため、全leaseを復元して破棄します。</summary>
        internal static void ResetForTests()
        {
            foreach (TransientEntry transient in s_TransientEntries.Values)
            {
                if (transient.Renderer != null)
                {
                    transient.Renderer.forceRenderingOff =
                        IsPersistentlySuppressed(transient.Renderer) ||
                        transient.OriginalForceRenderingOff ||
                        Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(transient.Renderer);
                }
            }

            s_TransientEntries.Clear();
            foreach (Entry entry in s_Entries.Values)
            {
                if (entry.Renderer != null)
                {
                    Omni.Logical.RenderProxyRegistry.RebaseForceRenderingOff(
                        entry.Renderer, entry.OriginalForceRenderingOff);
                    entry.Renderer.forceRenderingOff =
                        entry.OriginalForceRenderingOff ||
                        Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(entry.Renderer);
                }
            }

            s_Entries.Clear();
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.PersistentOwnership |
                OmniRenderCacheDomain.FrameTransient,
                OmniRenderCacheChangeReason.CacheReset);
        }
    }
}
