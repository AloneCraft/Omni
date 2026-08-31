using System;
using System.Collections.Generic;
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
            public IRadialBatchInstanceDataProvider Provider;
            public Dictionary<int, Vector4> Values;
            public uint Generation;
            public RadialBatchDirtyFlags DirtyFlags;
        }

        private static readonly List<Entry> s_Entries = new();
        private static readonly Stack<int> s_FreeIndices = new();
        private static readonly Dictionary<MeshRenderer, int> s_IndexByRenderer = new();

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
                existing.Provider = provider;
                existing.DirtyFlags |= RadialBatchDirtyFlags.All;
                RefreshProvider(existing);
                RadialSceneBatchRendererService.RequestRebuild();
                return new RadialBatchInstanceHandle(existingIndex, existing.Generation);
            }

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
            entry.Provider = provider;
            entry.Values = new Dictionary<int, Vector4>();
            entry.DirtyFlags = RadialBatchDirtyFlags.All;
            RefreshProvider(entry);
            s_IndexByRenderer.Add(renderer, index);
            RadialSceneBatchRendererService.RequestRebuild();
            return new RadialBatchInstanceHandle(index, entry.Generation);
        }

        /// <summary>世代が一致するランタイムRenderer登録を解除します。</summary>
        public static bool Unregister(RadialBatchInstanceHandle handle)
        {
            if (!TryGetEntry(handle, out Entry entry))
            {
                return false;
            }

            s_IndexByRenderer.Remove(entry.Renderer);
            entry.Renderer = null;
            entry.Provider = null;
            entry.Values = null;
            entry.DirtyFlags = RadialBatchDirtyFlags.None;
            s_FreeIndices.Push(handle.Index);
            RadialSceneBatchRendererService.RequestRebuild();
            return true;
        }

        /// <summary>指定入力だけを次の安全な更新境界で再評価します。</summary>
        public static bool MarkDirty(
            RadialBatchInstanceHandle handle,
            RadialBatchDirtyFlags flags = RadialBatchDirtyFlags.All)
        {
            if (flags == RadialBatchDirtyFlags.None || !TryGetEntry(handle, out Entry entry))
            {
                return false;
            }

            entry.DirtyFlags |= flags;
            if ((flags & RadialBatchDirtyFlags.GeometryOrMaterial) != 0)
            {
                RefreshProvider(entry);
            }

            RadialSceneBatchRendererService.RequestRebuild();
            return true;
        }

        internal static void AppendRegisteredRenderers(List<MeshRenderer> destination)
        {
            foreach (Entry entry in s_Entries)
            {
                if (entry.Renderer != null && !destination.Contains(entry.Renderer))
                {
                    destination.Add(entry.Renderer);
                }
            }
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

        private static uint NextGeneration(uint value) => value == uint.MaxValue ? 1U : value + 1U;
    }
}
