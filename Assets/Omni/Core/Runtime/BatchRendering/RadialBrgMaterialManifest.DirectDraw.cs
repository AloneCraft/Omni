using System.Collections.Generic;
using UnityEngine;
namespace Omni.BatchRendering
{
    public sealed partial class RadialBrgMaterialManifest
    {
        /// <summary>正本または一意な実行時コピーの通常描画判定です。</summary>
        public bool IsDirectDraw(Material source)
        {
            if (source == null) return false;
            EnsureLookup();
            return (m_Lookup.TryGetValue(source, out var entry) || TryResolveRuntimeCloneEntry(source, out entry)) && entry.DirectDraw;
        }

        /// <summary>全slotを調べ、通常描画へ残すRendererの理由を返します。</summary>
        internal bool TryGetDirectDrawReason(MeshRenderer renderer, IReadOnlyList<Material> materials, out string reason)
        {
            reason = string.Empty;
            bool hasStandardMaterial = false;
            for (int slot = 0; slot < materials.Count; slot++)
            {
                Material source = materials[slot];
                if (!IsDirectDraw(source) && RadialGlobalRenderSystem.TryGetRuntimeOriginalMaterial(renderer, slot, out var original)) source = original;
                if (!IsDirectDraw(source)) continue;
                EnsureLookup();
                if (!m_Lookup.TryGetValue(source, out var entry)) TryResolveRuntimeCloneEntry(source, out entry);
                if (entry.DirectDrawReason == RadialBrgMaterialManifestEntry.StandardRenderingDirectDrawReason)
                {
                    // 標準描画の選択は診断不要ですが、他のslotの実際のエラー理由は引き続き探します。
                    hasStandardMaterial = true;
                    continue;
                }
                reason = "uses DirectDraw: " + entry.DirectDrawReason;
                return true;
            }
            return hasStandardMaterial;
        }
    }
}
