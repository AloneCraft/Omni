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

        private static readonly Dictionary<ulong, Entry> s_Entries = new();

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
                    RadialGlobalRenderSystem.ResolveCameraScopedBaseForceRenderingOff(
                        renderer,
                        LogicalRenderProxyRegistry.ResolveBaseForceRenderingOff(
                            renderer, renderer.forceRenderingOff)),
                Generation = 1,
            };
            s_Entries[entityId] = entry;
            renderer.forceRenderingOff = true;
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
                LogicalRenderProxyRegistry.RebaseForceRenderingOff(
                    entry.Renderer, entry.OriginalForceRenderingOff);
                entry.Renderer.forceRenderingOff =
                    entry.OriginalForceRenderingOff ||
                    LogicalRenderProxyRegistry.IsSourceSuppressed(entry.Renderer);
            }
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

            if (!forceRenderingOff && IsPersistentlySuppressed(renderer))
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

        private static uint NextGeneration(uint generation)
        {
            uint next = unchecked(generation + 1u);
            return next == 0u ? 1u : next;
        }

        /// <summary>テストで静的状態を隔離するため、全leaseを復元して破棄します。</summary>
        internal static void ResetForTests()
        {
            foreach (Entry entry in s_Entries.Values)
            {
                if (entry.Renderer != null)
                {
                    LogicalRenderProxyRegistry.RebaseForceRenderingOff(
                        entry.Renderer, entry.OriginalForceRenderingOff);
                    entry.Renderer.forceRenderingOff =
                        entry.OriginalForceRenderingOff ||
                        LogicalRenderProxyRegistry.IsSourceSuppressed(entry.Renderer);
                }
            }

            s_Entries.Clear();
        }
    }
}
