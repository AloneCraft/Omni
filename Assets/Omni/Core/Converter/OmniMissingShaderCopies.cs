using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 対数のまま保存した Material が指している対数用シェーダーが無いとき（Assets/Radial を入れずに受け取った Project など）に、
    /// 作り直します。写しの GUID は元の GUID から計算できる（<see cref="OmniGeneratedShaderGuid"/>）ので、記録が無くても元が分かります。
    /// </summary>
    internal static class OmniMissingShaderCopies
    {
        private static readonly Regex s_ShaderReference = new Regex(
            @"m_Shader: \{fileID: -?[0-9]+, guid: ([0-9a-f]{32}),\s+type: 3\}", RegexOptions.CultureInvariant);

        /// <summary>
        /// 切替とビルドの準備の前に呼びます。作り直した対数用シェーダーの数を返します。作り直せない Material は元のシェーダーへ
        /// 戻します。続く切替が、変換できない Material として扱います。
        /// </summary>
        internal static int Restore(string folder = "Assets")
        {
            var paths = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { folder })) paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            Dictionary<string, List<string>> missing = FindMissing(paths);
            if (missing.Count == 0) return 0;

            var restored = new List<string>();
            foreach (string sourceGuid in AssetDatabase.FindAssets("t:Shader"))
            {
                if (!missing.TryGetValue(
                        OmniGeneratedShaderGuid.Compute(OmniGeneratedShaderGuid.ShaderKind, sourceGuid), out List<string> materials)) continue;
                string source = AssetDatabase.GUIDToAssetPath(sourceGuid);
                if (!RadialMaterialPreparationService.TryResolveRadialShader(
                        AssetDatabase.LoadAssetAtPath<Shader>(source), true, out _, out _, out string reason))
                {
                    Debug.LogWarning(OmniL10n.Tr("[Omni] Could not recreate the logarithmic version of {0}. {1}", source, reason));
                    RestoreOriginal(materials);
                    continue;
                }
                restored.Add(source);
                // 読み込み済みの Material は、切れた参照のままなので読み直します。
                foreach (string material in materials) AssetDatabase.ImportAsset(material, ImportAssetOptions.ForceUpdate);
            }

            if (restored.Count > 0)
                Debug.Log(OmniL10n.Tr("[Omni] Recreated the logarithmic versions of {0} shaders that Materials refer to:\n{1}",
                    restored.Count, string.Join("\n", restored)));
            return restored.Count;
        }

        /// <summary>
        /// 渡した資産のうち、消えている対数用シェーダーを指す Material を返します。Omni が作る物でないシェーダーは数えません。
        /// </summary>
        internal static List<string> FindReferrers(IEnumerable<string> assetPaths)
        {
            var referrers = new List<string>();
            Dictionary<string, List<string>> missing = FindMissing(assetPaths);
            if (missing.Count == 0) return referrers;
            foreach (string sourceGuid in AssetDatabase.FindAssets("t:Shader"))
                if (missing.TryGetValue(
                        OmniGeneratedShaderGuid.Compute(OmniGeneratedShaderGuid.ShaderKind, sourceGuid), out List<string> materials))
                    referrers.AddRange(materials);
            return referrers;
        }

        private static void RestoreOriginal(IEnumerable<string> paths)
        {
            var targets = new List<KeyValuePair<Material, Shader>>();
            foreach (string path in paths)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (OmniMaterialShaderField.TryGetOriginal(material, out Shader original))
                    targets.Add(new KeyValuePair<Material, Shader>(material, original));
            }
            if (targets.Count > 0) OmniMaterialShaderField.ToOriginal(targets, "Omni: Restore Original Shaders");
        }

        // 見つからないシェーダーの GUID と、それを指す Material のパスです。
        private static Dictionary<string, List<string>> FindMissing(IEnumerable<string> assetPaths)
        {
            var missing = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in assetPaths)
            {
                // Material を中に持つ .asset（TextMesh Pro のフォントなど）も調べます。モデルなど、文字で読めない物は対象外です。
                if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (Match match in s_ShaderReference.Matches(File.ReadAllText(Path.GetFullPath(path))))
                {
                    string guid = match.Groups[1].Value;
                    if (known.Contains(guid)) continue;
                    if (Exists(guid))
                    {
                        known.Add(guid);
                        continue;
                    }
                    if (!missing.TryGetValue(guid, out List<string> materials)) missing.Add(guid, materials = new List<string>());
                    if (!materials.Contains(path)) materials.Add(path);
                }
            }
            return missing;
        }

        internal static bool Exists(string guid)
        {
            // 消えた資産のパスを、GUIDToAssetPath がしばらく返すことがあるので、ファイルも確かめます。
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return path.StartsWith("Resources/", StringComparison.Ordinal) || path.StartsWith("Library/", StringComparison.Ordinal) ||
                (!string.IsNullOrEmpty(path) && File.Exists(UnityAssetPathResolver.GetFullPath(path)));
        }
    }
}
