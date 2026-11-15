using System;
using System.Collections.Generic;
using Omni.Core;
using UnityEngine;

namespace Omni.BatchRendering
{
    /// <summary>Scene Mesh描画に使う内部A/B backendです。</summary>
    public enum RadialSceneBatchBackendMode : byte
    {
        /// <summary>既存Renderer経路を使います。</summary>
        Legacy = 0,

        /// <summary>BatchRendererGroup経路を使います。</summary>
        BatchRendererGroup = 1
    }

    /// <summary>BRG instance dataへ書き込める値の受け口です。</summary>
    public sealed class RadialBatchInstanceWriter
    {
        private readonly Dictionary<int, Vector4> m_Values;

        internal RadialBatchInstanceWriter(Dictionary<int, Vector4> values)
        {
            m_Values = values ?? throw new ArgumentNullException(nameof(values));
        }

        /// <summary>float値を永続instance dataへ設定します。</summary>
        public void SetFloat(int propertyId, float value)
        {
            if (propertyId == 0 || !float.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(propertyId));
            }

            m_Values[propertyId] = new Vector4(value, 0f, 0f, 0f);
        }

        /// <summary>Vector4値を永続instance dataへ設定します。</summary>
        public void SetVector(int propertyId, Vector4 value)
        {
            if (propertyId == 0 || !IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(propertyId));
            }

            m_Values[propertyId] = value;
        }

        private static bool IsFinite(Vector4 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) &&
            float.IsFinite(value.z) && float.IsFinite(value.w);
    }

    /// <summary>
    /// 非標準のper-instance値をBRGへ渡すProviderです。
    /// Textureはinstance overrideできないため、floatとVectorだけを登録時またはMarkDirty時に書きます。
    /// </summary>
    public interface IRadialBatchInstanceDataProvider
    {
        /// <summary>対象instanceの永続値を書き込みます。</summary>
        void WriteInstanceData(RadialBatchInstanceWriter writer);
    }

    /// <summary>Play時に生成するbatch MaterialのAuthoring依存をEditor生成器へ申告します。</summary>
    public interface IRadialBatchMaterialDependencyProvider
    {
        /// <summary>sidecar生成が必要な正本Materialを追加します。</summary>
        void CollectBatchMaterialDependencies(List<Material> destination);
    }

    /// <summary>
    /// ランタイム生成MeshRendererをScene BRGへ登録する公開窓口です。
    /// Sceneに保存されたMeshRendererはbackendが自動登録するため、このAPIは生成物専用です。
    /// </summary>
    public static class RadialBatchRendererRegistry
    {
        private sealed class Entry
        {
            public MeshRenderer Renderer;
            public ulong RendererEntityId;
            public IRadialBatchInstanceDataProvider Provider;
            public Dictionary<int, Vector4> Values;
            public uint Generation;
            public RadialBatchDirtyFlags DirtyFlags;
        }

        private static readonly List<Entry> s_Entries = new();
        private static readonly Stack<int> s_FreeIndices = new();
        private static readonly Dictionary<MeshRenderer, int> s_IndexByRenderer = new();
        private static readonly Dictionary<ulong, MeshRenderer> s_ExplicitlyUnregistered =
            new();

        /// <summary>現在選択中のScene Mesh backendです。</summary>
        public static RadialSceneBatchBackendMode Mode { get; set; } =
            RadialSceneBatchBackendMode.BatchRendererGroup;

        /// <summary>現在有効な明示登録Renderer数です。</summary>
        public static int RegisteredRendererCount => s_IndexByRenderer.Count;

        /// <summary>ランタイム生成Rendererを登録します。</summary>
        public static RadialBatchInstanceHandle Register(
            MeshRenderer renderer,
            IRadialBatchInstanceDataProvider provider = null)
        {
            if (renderer == null)
            {
                throw new ArgumentNullException(nameof(renderer));
            }

            if (s_IndexByRenderer.TryGetValue(renderer, out int existingIndex))
            {
                Entry existing = s_Entries[existingIndex];
                RemoveExplicitExclusion(renderer);
                existing.Provider = provider;
                existing.DirtyFlags |= RadialBatchDirtyFlags.All;
                RefreshProvider(existing);
                AttachLifecycleRelay(renderer, existingIndex, existing.Generation);
                RadialSceneBatchRendererService.RequestRebuild(
                    RadialSceneBatchRebuildReason.RegisteredRendererContractChanged);
                return new RadialBatchInstanceHandle(existingIndex, existing.Generation);
            }

            // Providerの検証（非有限値などでの例外）を、空きindexや索引へ触れる前に済ませる。
            // ここで例外が出ても登録の状態は何も変わらず、例外は呼び出し側へ伝わる。
            var values = new Dictionary<int, Vector4>();
            provider?.WriteInstanceData(new RadialBatchInstanceWriter(values));

            int index = s_FreeIndices.Count > 0 ? s_FreeIndices.Pop() : s_Entries.Count;
            Entry entry;
            if (index == s_Entries.Count)
            {
                entry = new Entry { Generation = 1U };
                s_Entries.Add(entry);
            }
            else
            {
                entry = s_Entries[index];
                entry.Generation = NextGeneration(entry.Generation);
            }

            entry.Renderer = renderer;
            entry.RendererEntityId = EntityId.ToULong(renderer.GetEntityId());
            entry.Provider = provider;
            entry.Values = values;
            entry.DirtyFlags = RadialBatchDirtyFlags.All;
            RemoveExplicitExclusion(renderer);
            s_IndexByRenderer.Add(renderer, index);
            AttachLifecycleRelay(renderer, index, entry.Generation);
            RadialSceneBatchRendererService.RequestKnownMembershipAddition(
                renderer);
            return new RadialBatchInstanceHandle(index, entry.Generation);
        }

        /// <summary>
        /// 世代が一致するランタイムRenderer登録を解除します。
        /// 生存中Rendererは通常描画へ戻し、再RegisterされるまでScene自動収集からも除外します。
        /// </summary>
        public static bool Unregister(RadialBatchInstanceHandle handle)
        {
            if (!TryGetEntry(handle, out Entry entry))
            {
                return false;
            }

            MeshRenderer renderer = entry.Renderer;
            if (renderer != null)
            {
                s_ExplicitlyUnregistered[entry.RendererEntityId] = renderer;
            }

            ulong rendererEntityId = entry.RendererEntityId;
            ReleaseEntry(handle.Index, entry);
            RadialSceneBatchRendererService.RequestKnownMembershipRemoval(
                rendererEntityId);
            return true;
        }

        /// <summary>
        /// 指定入力だけを次の安全な更新境界で再評価します。
        /// Renderer.enabled変更後はVisibilityを通知してください。
        /// </summary>
        public static bool MarkDirty(
            RadialBatchInstanceHandle handle,
            RadialBatchDirtyFlags flags = RadialBatchDirtyFlags.All)
        {
            if (flags == RadialBatchDirtyFlags.None || !TryGetEntry(handle, out Entry entry))
            {
                return false;
            }

            entry.DirtyFlags |= flags;
            if ((flags & RadialBatchDirtyFlags.MeshVertexData) != 0)
            {
                RadialSceneBatchRendererService.RequestResidentMeshBoundsUpdate(entry.Renderer);
            }

            if ((flags & RadialBatchDirtyFlags.MeshBinding) != 0)
            {
                RadialSceneBatchRendererService.RequestKnownMembershipRebind(
                    entry.Renderer);
            }

            if ((flags & RadialBatchDirtyFlags.GeometryOrMaterial) != 0)
            {
                RefreshProvider(entry);
            }

            if ((flags & RadialBatchDirtyFlags.Visibility) != 0)
            {
                RadialSceneBatchRendererService.RequestResidentVisibilityUpdate(
                    entry.Renderer);
            }

            if ((flags & RadialBatchDirtyFlags.Transform) != 0)
            {
                RadialSceneBatchRendererService.RequestResidentDataUpdate();
            }

            if ((flags & (RadialBatchDirtyFlags.GeometryOrMaterial |
                RadialBatchDirtyFlags.Filtering)) != 0)
            {
                // Material/Batch bindingの局所Rebind接続までは厳格な全再検証を維持します。
                RadialSceneBatchRendererService.RequestRebuild(
                    RadialSceneBatchRebuildReason.RendererBindingChanged);
            }
            return true;
        }

        internal static void AppendRegisteredRenderers(List<MeshRenderer> destination)
        {
            for (int index = 0; index < s_Entries.Count; index++)
            {
                Entry entry = s_Entries[index];
                if (entry.Renderer == null &&
                    !ReferenceEquals(entry.Renderer, null))
                {
                    ReleaseEntry(index, entry);
                    continue;
                }

                if (entry.Renderer != null && !destination.Contains(entry.Renderer))
                {
                    destination.Add(entry.Renderer);
                }
            }
        }

        /// <summary>
        /// 明示Unregisterされた生存中Rendererを、自動Scene収集から除外します。
        /// instance ID再利用時は参照同一性を照合し、古い除外が新Objectへ漏れないようにします。
        /// </summary>
        internal static bool IsExplicitlyUnregistered(MeshRenderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            if (!s_ExplicitlyUnregistered.TryGetValue(
                    entityId,
                    out MeshRenderer excluded))
            {
                return false;
            }

            if (excluded == null || !ReferenceEquals(excluded, renderer))
            {
                s_ExplicitlyUnregistered.Remove(entityId);
                return false;
            }

            return true;
        }

        /// <summary>
        /// 登録済みまたは明示解除済みの動的Objectが破棄された通知を受け、
        /// Handle表と除外表の双方を世代安全に解放します。
        /// </summary>
        internal static void NotifyRendererDestroyed(
            ulong rendererEntityId,
            int entryIndex,
            uint entryGeneration)
        {
            s_ExplicitlyUnregistered.Remove(rendererEntityId);
            if (entryIndex >= 0 && entryIndex < s_Entries.Count)
            {
                Entry entry = s_Entries[entryIndex];
                if (entry.RendererEntityId == rendererEntityId &&
                    entry.Generation == entryGeneration &&
                    !ReferenceEquals(entry.Renderer, null))
                {
                    ReleaseEntry(entryIndex, entry);
                }
            }

            // Backend側のVisibilityRelay通知と同一Editor更新ならEntity ID単位で集約されます。
            RadialSceneBatchRendererService.RequestKnownMembershipRemoval(
                rendererEntityId);
        }

        internal static bool TryGetValues(
            MeshRenderer renderer,
            out IReadOnlyDictionary<int, Vector4> values)
        {
            values = null;
            if (renderer == null || !s_IndexByRenderer.TryGetValue(renderer, out int index))
            {
                return false;
            }

            values = s_Entries[index].Values;
            return values != null;
        }

        private static bool TryGetEntry(RadialBatchInstanceHandle handle, out Entry entry)
        {
            entry = null;
            if (!handle.IsValid || handle.Index >= s_Entries.Count)
            {
                return false;
            }

            Entry candidate = s_Entries[handle.Index];
            if (candidate.Renderer == null || candidate.Generation != handle.Generation)
            {
                return false;
            }

            entry = candidate;
            return true;
        }

        private static void RefreshProvider(Entry entry)
        {
            entry.Values.Clear();
            entry.Provider?.WriteInstanceData(new RadialBatchInstanceWriter(entry.Values));
        }

        private static void AttachLifecycleRelay(
            MeshRenderer renderer,
            int entryIndex,
            uint generation)
        {
            RadialBatchRendererLifecycleRelay relay =
                renderer.GetComponent<RadialBatchRendererLifecycleRelay>();
            if (relay == null)
            {
                relay = renderer.gameObject
                    .AddComponent<RadialBatchRendererLifecycleRelay>();
                relay.hideFlags = HideFlags.HideAndDontSave;
            }

            relay.Track(
                EntityId.ToULong(renderer.GetEntityId()),
                entryIndex,
                generation);
        }

        private static void RemoveExplicitExclusion(MeshRenderer renderer)
        {
            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            if (s_ExplicitlyUnregistered.TryGetValue(
                    entityId,
                    out MeshRenderer excluded) &&
                ReferenceEquals(excluded, renderer))
            {
                s_ExplicitlyUnregistered.Remove(entityId);
            }
        }

        private static void ReleaseEntry(int index, Entry entry)
        {
            if (!ReferenceEquals(entry.Renderer, null))
            {
                s_IndexByRenderer.Remove(entry.Renderer);
            }

            entry.Renderer = null;
            entry.RendererEntityId = 0UL;
            entry.Provider = null;
            entry.Values = null;
            entry.DirtyFlags = RadialBatchDirtyFlags.None;
            s_FreeIndices.Push(index);
        }

        private static uint NextGeneration(uint value) => value == uint.MaxValue ? 1U : value + 1U;
    }
}
