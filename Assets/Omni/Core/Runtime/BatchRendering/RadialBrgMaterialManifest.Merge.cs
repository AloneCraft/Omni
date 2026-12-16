using System;
using System.Collections.Generic;
using Omni.Localization;
using UnityEngine;

namespace Omni.BatchRendering
{
    public sealed partial class RadialBrgMaterialManifest
    {
        /// <summary>ロード済みScene Manifestを一つの一時lookupへ統合します。</summary>
        internal static bool TryCreateMerged(
            IEnumerable<RadialBrgSceneManifest> sceneManifests,
            out RadialBrgMaterialManifest merged,
            out string reason)
        {
            return TryCreateMerged(sceneManifests, out merged, out reason, out _);
        }

        /// <param name="noEntries">
        /// 失敗の理由が「有効なentryが1件も無い」だけのとき true です（無効なentryや衝突では false）。
        /// 標準のPlayer（RadialCameraが無く、manifestを埋め込まないビルド）では、これは正常な状態です。
        /// </param>
        internal static bool TryCreateMerged(
            IEnumerable<RadialBrgSceneManifest> sceneManifests,
            out RadialBrgMaterialManifest merged,
            out string reason,
            out bool noEntries)
        {
            merged = null;
            reason = string.Empty;
            noEntries = false;
            var entries = new List<RadialBrgMaterialManifestEntry>();
            var bySource = new Dictionary<Material, RadialBrgMaterialManifestEntry>();
            bool? standard = null;
            StandardBrgOverridePlan selected = null;
            if (sceneManifests != null)
            {
                foreach (RadialBrgSceneManifest sceneManifest in sceneManifests)
                {
                    if (sceneManifest == null || !sceneManifest.isActiveAndEnabled)
                    {
                        continue;
                    }

                    if (standard.HasValue && standard.Value != sceneManifest.StandardBrg)
                    {
                        reason = "Scene BRG cannot mix standard and radial build manifests.";
                        return false;
                    }
                    standard = sceneManifest.StandardBrg;
                    if (sceneManifest.StandardBrg)
                    {
                        if (!StandardBrgOverridePlan.TrySelect(sceneManifest.StandardPlans, out var plan, out reason))
                            return false;
                        if (selected != null && !selected.Matches(plan))
                        {
                            reason = "Conflicting standard BRG overrides across loaded scenes.";
                            return false;
                        }
                        selected = plan;
                    }

                    foreach (RadialBrgMaterialManifestEntry entry in sceneManifest.Entries)
                    {
                        if (entry?.SourceMaterial == null || (!entry.DirectDraw && entry.SidecarMaterial == null))
                        {
                            reason = OmniL10n.Tr(
                                "Scene BRG manifest contains an invalid entry: {0}.",
                                sceneManifest.name);
                            return false;
                        }

                        if (bySource.TryGetValue(
                                entry.SourceMaterial,
                                out RadialBrgMaterialManifestEntry existing))
                        {
                            if (existing.DirectDraw != entry.DirectDraw ||
                                (entry.DirectDraw && existing.DirectDrawReason != entry.DirectDrawReason) ||
                                existing.SidecarMaterial != entry.SidecarMaterial ||
                                !string.Equals(
                                    existing.DependencyHash,
                                    entry.DependencyHash,
                                    StringComparison.Ordinal))
                            {
                                reason = OmniL10n.Tr(
                                    "Scene BRG manifest conflict: material={0}.",
                                    entry.SourceMaterial.name);
                                return false;
                            }
                            continue;
                        }

                        bySource.Add(entry.SourceMaterial, entry);
                        entries.Add(entry);
                    }
                }
            }

            if (entries.Count == 0)
            {
                reason = OmniL10n.Tr("No active Scene BRG manifest entry is available.");
                noEntries = true;
                return false;
            }

            merged = CreateInstance<RadialBrgMaterialManifest>();
            merged.m_Entries = entries;
            merged.StandardOverrides = selected;
            return true;
        }
    }
}
