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
            merged = null;
            reason = string.Empty;
            var entries = new List<RadialBrgMaterialManifestEntry>();
            var bySource = new Dictionary<Material, RadialBrgMaterialManifestEntry>();
            if (sceneManifests != null)
            {
                foreach (RadialBrgSceneManifest sceneManifest in sceneManifests)
                {
                    if (sceneManifest == null || !sceneManifest.isActiveAndEnabled)
                    {
                        continue;
                    }

                    foreach (RadialBrgMaterialManifestEntry entry in sceneManifest.Entries)
                    {
                        if (entry?.SourceMaterial == null || entry.SidecarMaterial == null)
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
                            if (existing.SidecarMaterial != entry.SidecarMaterial ||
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
                return false;
            }

            merged = CreateInstance<RadialBrgMaterialManifest>();
            merged.m_Entries = entries;
            return true;
        }
    }
}
