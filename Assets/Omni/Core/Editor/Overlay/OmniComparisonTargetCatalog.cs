using System.Collections.Generic;
using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// Standard/Radial比較表示が一操作で参照するRendererとTerrainのスナップショットです。
    /// Legacy対象、BRG所有中のAuthoring正本、Terrainを同じ更新境界へ集約します。
    /// </summary>
    /// <remarks>
    /// CameraCombinationVerification、LogicalOriginalTransform、LogDepthVerificationの
    /// Scene View比較表示で使用します。対象Objectや抑止leaseは所有せず、再利用collectionだけを
    /// このクラスの寿命で保持します。
    /// </remarks>
    internal sealed class OmniComparisonTargetCatalog
    {
        private readonly List<Renderer> m_Renderers = new();
        private readonly HashSet<Renderer> m_RendererLookup = new();
        private readonly List<Terrain> m_Terrains = new();
        private readonly HashSet<Terrain> m_TerrainLookup = new();
        private readonly List<Renderer> m_PersistentlySuppressedScratch = new();
        private ulong m_Revision;

        /// <summary>Legacy順の後にBRG所有対象を加えた、null・重複なしのRenderer一覧です。</summary>
        internal IReadOnlyList<Renderer> Renderers => m_Renderers;

        /// <summary>
        /// RadialGlobalRenderSystemが公開した順序を保つTerrain一覧です。
        /// 元一覧に同一参照が複数ある場合も、従来の描画列挙契約を維持します。
        /// </summary>
        internal IReadOnlyList<Terrain> Terrains => m_Terrains;

        /// <summary>最後に構築した操作スナップショットの単調増加revisionです。</summary>
        internal ulong Revision => m_Revision;

        /// <summary>比較表示に利用できるRendererまたはTerrainが一件以上あるかを返します。</summary>
        internal bool HasTargets => m_Renderers.Count > 0 || m_TerrainLookup.Count > 0;

        /// <summary>
        /// 現在のRuntime対象とBRG所有正本から、割り当てなしでスナップショットを更新します。
        /// </summary>
        internal void Refresh()
        {
            m_PersistentlySuppressedScratch.Clear();
            RadialRendererSuppressionRegistry.AppendPersistentlySuppressed(
                m_PersistentlySuppressedScratch);
            RefreshFromSources(
                RadialGlobalRenderSystem.Targets,
                m_PersistentlySuppressedScratch,
                RadialGlobalRenderSystem.TerrainTargets);
        }

        /// <summary>
        /// 明示した三つのsourceから同じ統合規約でスナップショットを構築します。
        /// </summary>
        /// <param name="legacyTargets">Legacy描画対象です。nullは空一覧として扱います。</param>
        /// <param name="persistentlySuppressedTargets">
        /// BRG等が描画所有中のAuthoring Rendererです。nullは空一覧として扱います。
        /// </param>
        /// <param name="terrainTargets">
        /// Radial Terrain一覧です。nullは空一覧として扱います。
        /// </param>
        internal void RefreshFromSources(
            IReadOnlyList<Renderer> legacyTargets,
            IReadOnlyList<Renderer> persistentlySuppressedTargets,
            IReadOnlyList<Terrain> terrainTargets)
        {
            m_Renderers.Clear();
            m_RendererLookup.Clear();
            AppendRenderers(legacyTargets);
            AppendRenderers(persistentlySuppressedTargets);

            m_Terrains.Clear();
            m_TerrainLookup.Clear();
            if (terrainTargets != null)
            {
                for (int index = 0; index < terrainTargets.Count; index++)
                {
                    Terrain terrain = terrainTargets[index];
                    if (terrain == null)
                    {
                        continue;
                    }

                    m_Terrains.Add(terrain);
                    m_TerrainLookup.Add(terrain);
                }
            }

            m_Revision = m_Revision == ulong.MaxValue ? 1UL : m_Revision + 1UL;
        }

        /// <summary>現在のスナップショットに同一Rendererが含まれるかを返します。</summary>
        internal bool Contains(Renderer renderer) =>
            renderer != null && m_RendererLookup.Contains(renderer);

        /// <summary>現在のスナップショットに同一Terrainが含まれるかを返します。</summary>
        internal bool Contains(Terrain terrain) =>
            terrain != null && m_TerrainLookup.Contains(terrain);

        private void AppendRenderers(IReadOnlyList<Renderer> source)
        {
            if (source == null)
            {
                return;
            }

            for (int index = 0; index < source.Count; index++)
            {
                Renderer renderer = source[index];
                if (renderer != null && m_RendererLookup.Add(renderer))
                {
                    m_Renderers.Add(renderer);
                }
            }
        }
    }
}
