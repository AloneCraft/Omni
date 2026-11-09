using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace Omni.Editor.Build
{
    /// <summary>通常描画だけに残したGraphのDOTS版をBuildから除き、正常BRGと通常版を保護します。</summary>
    internal sealed class OmniBrgDirectDrawShaderPolicy
    {
        private readonly HashSet<string> m_ExcludedPaths;

        private OmniBrgDirectDrawShaderPolicy(HashSet<string> paths) { m_ExcludedPaths = paths; }

        internal static OmniBrgDirectDrawShaderPolicy FromEntries(
            IEnumerable<RadialBrgMaterialManifestEntry> entries,
            Func<Shader, string> resolvePath = null)
        {
            resolvePath ??= shader => AssetDatabase.GetAssetPath(shader);
            var direct = new HashSet<string>(StringComparer.Ordinal);
            var protectedPaths = new HashSet<string>(StringComparer.Ordinal);
            if (entries != null)
            {
                foreach (var entry in entries)
                {
                    if (entry?.SourceMaterial == null || entry.SourceMaterial.shader == null) continue;
                    string sourcePath = resolvePath(entry.SourceMaterial.shader);
                    if (entry.DirectDraw)
                    {
                        // Shader Graphは通常版とBRG版を同じShaderで表す。手書きの正常Shaderには適用しない。
                        if (!string.IsNullOrEmpty(sourcePath) && sourcePath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                            direct.Add(sourcePath);
                    }
                    else
                    {
                        Shader required = entry.SidecarMaterial != null ? entry.SidecarMaterial.shader : entry.SourceMaterial.shader;
                        if (required != null) protectedPaths.Add(resolvePath(required));
                    }
                }
            }
            direct.ExceptWith(protectedPaths);
            return new OmniBrgDirectDrawShaderPolicy(direct);
        }

        internal bool ExcludesDots(string assetPath) => !string.IsNullOrEmpty(assetPath) && m_ExcludedPaths.Contains(assetPath);

        /// <summary>
        /// 保存済みDirectDraw判定の後で同じSourceを正規再Importし、Buildが古い失敗programを持ち越すのを防ぎます。
        /// 診断だけの消去は行いません。依存内容が変わった場合は古い判定でBuildを続けません。
        /// </summary>
        internal void ReimportKnownFailures()
        {
            // Importは呼出元と同じpipeline状態で行う。ここだけ切り替えると内容不変でもGraph自身の依存hashが変わる。
            foreach (string path in m_ExcludedPaths)
            {
                Hash128 before = AssetDatabase.GetAssetDependencyHash(path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                if (AssetDatabase.GetAssetDependencyHash(path) != before)
                    throw new InvalidOperationException("DirectDraw Shader dependencies changed during Build preparation: " + path);
            }
        }

        internal int Strip(Shader shader, IList<ShaderCompilerData> variants)
        {
            if (shader == null || variants == null || !ExcludesDots(AssetDatabase.GetAssetPath(shader))) return 0;
            int removed = 0;
            for (int index = variants.Count - 1; index >= 0; index--)
            {
                foreach (var keyword in variants[index].shaderKeywordSet.GetShaderKeywords())
                {
                    if (!string.Equals(keyword.name, "DOTS_INSTANCING_ON", StringComparison.Ordinal)) continue;
                    variants.RemoveAt(index); removed++; break;
                }
            }
            return removed;
        }
    }
}
