using System;
using System.Collections.Generic;
using System.Globalization;

namespace Omni.Converter.Guarantees
{
    /// <summary>
    /// 系統ごとの変換規約の一覧と、元の分類、規約の選び方です。
    /// <para>
    /// 規約はコードのデータとして凍結します（保証表が壊れていても、扱える元の範囲と TMP の原本の見分け方が変わらないように）。
    /// 範囲より新しい版は一番新しい規約で変換し、良くても「検査のみ合格」にします（決定15）。全ての範囲より古い版、
    /// または引退した規約しか合わない元は「変換不能」です。
    /// </para>
    /// </summary>
    public static class OmniConversionRuleRegistry
    {
        public const string UrpRuleId = "Urp.17_6", GraphRuleId = "UrpGraph.17_6", VfxRuleId = "Vfx.17_6", TmpRuleId = "Tmp.Ugui2_6";
        public const string VfxRowItem = "vfx-templates";

        internal const string UrpPackage = "com.unity.render-pipelines.universal";
        internal const string ShaderGraphPackage = "com.unity.shadergraph";
        internal const string VfxPackage = "com.unity.visualeffectgraph";
        internal const string UguiPackage = "com.unity.ugui";

        private static readonly OmniConversionRule[] s_Frozen =
        {
            new OmniConversionRule(
                UrpRuleId, OmniConversionFamily.UrpShaderLab, UrpPackage, "17.6.0", "17.7.0", false,
                "urp-shaderlab/1;terrain=omni-terrain-radial-closure-v3;ssao=1", null,
                new[]
                {
                    "OmniShaderPatcher InjectionOutcome.Failed*",
                    "OmniShaderPipelineValidator.TryValidateText / LitLighting",
                    "HlslRewriteRules (237-248, 362, 444)",
                    "pass file sidecars: all or nothing",
                    "Terrain closure IsReady",
                    "SSAO shape: Shader name x1, SSAO.hlsl include x11",
                },
                null),
            new OmniConversionRule(
                GraphRuleId, OmniConversionFamily.UrpShaderGraph, ShaderGraphPackage, "17.6.0", "17.7.0", false,
                "graph-injector/1", OmniTemplateSets.ShaderGraph17_6,
                GraphAnchors(),
                null),
            new OmniConversionRule(
                VfxRuleId, OmniConversionFamily.Vfx, VfxPackage, "17.6.0", "17.7.0", false,
                "vfx-copy=1", OmniTemplateSets.Vfx17_6,
                new[]
                {
                    "OmniVfxCopyBuilder: Custom HLSL block in every render output",
                    "OmniVfxCopyInspector: same passes as the original, block in every pass",
                },
                null),
            new OmniConversionRule(
                TmpRuleId, OmniConversionFamily.Tmp, UguiPackage, "2.6.0", "2.7.0", false,
                "graph-injector/1", OmniTemplateSets.ShaderGraph17_6,
                GraphAnchors(),
                // ugui 2.6.0 の TMP Essential Resources.unitypackage にある原本の、正規化した本文の SHA-256 です。
                // GUID は写しでも同じなので、GUID では原本と書き換えた写しを見分けられません。
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "TMP_SDF-URP Lit", "e0148ce8e5904232a4e711376a45b7af2a007fb9690c5a69c1cb4952a696cdbf" },
                    { "TMP_SDF-URP Unlit", "dc15b6819ad87a4b34ed888ae2c274624efc0ada902d1a9e7752d87922414dcc" },
                }),
        };

        private static IReadOnlyList<OmniConversionRule> s_OverrideRules;
        private static Func<string, OmniConversionItem> s_OverrideClassify;

        public static IReadOnlyList<OmniConversionRule> All => s_OverrideRules ?? s_Frozen;

        public static bool TryGet(string id, out OmniConversionRule rule)
        {
            return TryFind(All, id, out rule);
        }

        /// <summary>
        /// 元の資産パスを、保証表の対象（標準 URP の 17 本と SSAO、Graph 5 本と Decal、TMP の原本）に分類します。
        /// 分類できない元は利用者の自作 Shader で、保証の段も警告もありません。
        /// </summary>
        public static bool TryClassify(string sourcePath, out OmniConversionItem item)
        {
            item = null;
            if (string.IsNullOrEmpty(sourcePath)) return false;
            if (s_OverrideClassify != null)
            {
                item = s_OverrideClassify(sourcePath);
                return item != null;
            }

            string path = sourcePath.Replace('\\', '/');
            IReadOnlyList<string> terrain = OmniStandardUrpSources.TerrainClosure;
            foreach (string module in OmniStandardUrpSources.ModuleSources)
            {
                if (!string.Equals(module, path, StringComparison.OrdinalIgnoreCase)) continue;
                bool inTerrain = Contains(terrain, module);
                item = new OmniConversionItem(module, module, OmniConversionFamily.UrpShaderLab,
                    inTerrain ? terrain : new[] { module }, null);
                return true;
            }

            if (string.Equals(OmniStandardUrpSources.Ssao, path, StringComparison.OrdinalIgnoreCase))
            {
                item = new OmniConversionItem(OmniStandardUrpSources.Ssao, OmniStandardUrpSources.Ssao,
                    OmniConversionFamily.UrpShaderLab, new[] { OmniStandardUrpSources.Ssao }, null);
                return true;
            }

            if (string.Equals(OmniStandardUrpSources.ScreenSpaceShadows, path, StringComparison.OrdinalIgnoreCase))
            {
                item = new OmniConversionItem(OmniStandardUrpSources.ScreenSpaceShadows,
                    OmniStandardUrpSources.ScreenSpaceShadows, OmniConversionFamily.UrpShaderLab,
                    new[] { OmniStandardUrpSources.ScreenSpaceShadows }, null);
                return true;
            }

            if (string.Equals(OmniStandardUrpSources.TerrainDetailLit, path, StringComparison.OrdinalIgnoreCase))
            {
                item = new OmniConversionItem(OmniStandardUrpSources.TerrainDetailLit,
                    OmniStandardUrpSources.TerrainDetailLit, OmniConversionFamily.UrpShaderLab,
                    new[] { OmniStandardUrpSources.TerrainDetailLit }, null);
                return true;
            }

            foreach (string graph in OmniStandardUrpSources.StandardGraphs)
            {
                if (!string.Equals(graph, path, StringComparison.OrdinalIgnoreCase)) continue;
                item = new OmniConversionItem(graph, graph, OmniConversionFamily.UrpShaderGraph, new[] { graph }, null);
                return true;
            }

            if (string.Equals(OmniStandardUrpSources.DecalGraph, path, StringComparison.OrdinalIgnoreCase))
            {
                item = new OmniConversionItem(OmniStandardUrpSources.DecalGraph, OmniStandardUrpSources.DecalGraph,
                    OmniConversionFamily.UrpShaderGraph, new[] { OmniStandardUrpSources.DecalGraph }, null);
                return true;
            }

            // TMP の原本は利用者が Assets へ取り込んだ写しなので、置き場所ではなく本文の指紋で見分けます。
            if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) &&
                path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
                !RadialSourceResolver.IsGeneratedPath(path))
            {
                string fullPath = UnityAssetPathResolver.GetFullPath(path);
                if (!string.IsNullOrEmpty(fullPath) &&
                    OmniFingerprintText.TryHashFile(fullPath, false, out string hash, out _))
                {
                    return TryClassifyTmp(path, hash, out item);
                }
            }

            return false;
        }

        /// <summary>
        /// 本文の指紋が、TMP 系統の規約（引退したものを含む）が持つ既知の原本と一致すれば、その規約の元として分類します。
        /// 中身が違う写しは自作 Shader と同じ扱いです（保証も警告もありません）。
        /// </summary>
        internal static bool TryClassifyTmp(string assetPath, string contentHash, out OmniConversionItem item)
        {
            item = null;
            if (string.IsNullOrEmpty(assetPath) || string.IsNullOrEmpty(contentHash)) return false;
            OmniConversionRule matched = null;
            string matchedName = null;
            foreach (OmniConversionRule rule in All)
            {
                if (rule.Family != OmniConversionFamily.Tmp) continue;
                foreach (KeyValuePair<string, string> known in rule.KnownSources)
                {
                    if (!string.Equals(known.Value, contentHash, StringComparison.Ordinal)) continue;
                    // 同じ原本を複数の規約が扱うなら、引退していない規約を選びます。
                    if (matched == null || (matched.Retired && !rule.Retired))
                    {
                        matched = rule;
                        matchedName = known.Key;
                    }
                }
            }

            if (matched == null) return false;
            string path = assetPath.Replace('\\', '/');
            item = new OmniConversionItem(path, matchedName, OmniConversionFamily.Tmp, new[] { path }, matched.Id);
            return true;
        }

        public static OmniConversionItem ForVfxAsset(string vfxAssetPath)
        {
            string path = (vfxAssetPath ?? string.Empty).Replace('\\', '/');
            return new OmniConversionItem(path, VfxRowItem, OmniConversionFamily.Vfx, new[] { path }, null);
        }

        public static OmniRuleSelection Select(OmniConversionItem item)
        {
            if (item == null) return new OmniRuleSelection(null, OmniRuleMatch.NoRule, null);
            IReadOnlyList<OmniConversionRule> rules = All;
            string packageName = PackageNameFor(rules, item);
            return Select(rules, item.Family, InstalledPackageVersion(packageName), item.KnownSourceRuleId);
        }

        internal static OmniRuleSelection Select(IReadOnlyList<OmniConversionRule> rules, OmniConversionFamily family,
            string installedVersion, string knownSourceRuleId)
        {
            if (rules == null) return new OmniRuleSelection(null, OmniRuleMatch.NoRule, installedVersion);

            // TMP は、取り込んだ時点で版が止まる写しなので、インストールした ugui の版ではなく一致した原本の規約で選びます。
            if (!string.IsNullOrEmpty(knownSourceRuleId))
            {
                if (!TryFind(rules, knownSourceRuleId, out OmniConversionRule known))
                    return new OmniRuleSelection(null, OmniRuleMatch.NoRule, installedVersion);
                return new OmniRuleSelection(known, known.Retired ? OmniRuleMatch.RetiredOnly : OmniRuleMatch.InRange,
                    installedVersion);
            }

            if (!TryParseVersion(installedVersion, out int[] version))
                return new OmniRuleSelection(null, OmniRuleMatch.NoRule, installedVersion);

            OmniConversionRule inRange = null;
            int[] inRangeMin = null;
            OmniConversionRule newest = null;
            int[] newestMax = null;
            OmniConversionRule retiredInRange = null;
            foreach (OmniConversionRule rule in rules)
            {
                if (rule == null || rule.Family != family) continue;
                if (!TryParseVersion(rule.MinVersion, out int[] min) ||
                    !TryParseVersion(rule.MaxVersionExclusive, out int[] max))
                    continue;
                bool contains = Compare(min, version) <= 0 && Compare(version, max) < 0;
                if (rule.Retired)
                {
                    if (contains && retiredInRange == null) retiredInRange = rule;
                    continue;
                }

                if (contains && (inRange == null || Compare(min, inRangeMin) > 0))
                {
                    inRange = rule;
                    inRangeMin = min;
                }

                if (newest == null || Compare(max, newestMax) > 0)
                {
                    newest = rule;
                    newestMax = max;
                }
            }

            if (inRange != null) return new OmniRuleSelection(inRange, OmniRuleMatch.InRange, installedVersion);
            if (newest != null && Compare(version, newestMax) >= 0)
                return new OmniRuleSelection(newest, OmniRuleMatch.NewerThanLatest, installedVersion);
            if (retiredInRange != null)
                return new OmniRuleSelection(retiredInRange, OmniRuleMatch.RetiredOnly, installedVersion);
            return new OmniRuleSelection(null, OmniRuleMatch.NoRule, installedVersion);
        }

        /// <summary>規約の選び方に使う主パッケージです（TMP は一致した原本の規約のパッケージ）。</summary>
        internal static string PackageNameFor(IReadOnlyList<OmniConversionRule> rules, OmniConversionItem item)
        {
            if (rules == null || item == null) return null;
            if (!string.IsNullOrEmpty(item.KnownSourceRuleId) && TryFind(rules, item.KnownSourceRuleId, out OmniConversionRule known))
                return known.PackageName;
            foreach (OmniConversionRule rule in rules)
            {
                if (rule != null && rule.Family == item.Family) return rule.PackageName;
            }
            return null;
        }

        internal static string InstalledPackageVersion(string packageName)
        {
            if (string.IsNullOrEmpty(packageName)) return null;
            // Shader Graph は URP の依存として入る（manifest に直接は無い）ので、資産パスからも引きます。
            UnityEditor.PackageManager.PackageInfo info =
                UnityEditor.PackageManager.PackageInfo.FindForPackageName(packageName) ??
                UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/" + packageName);
            return info?.version;
        }

        internal static IDisposable OverrideForTests(IReadOnlyList<OmniConversionRule> rules, Func<string, OmniConversionItem> classify)
        {
            var scope = new OverrideScope(s_OverrideRules, s_OverrideClassify);
            s_OverrideRules = rules;
            s_OverrideClassify = classify;
            return scope;
        }

        private sealed class OverrideScope : IDisposable
        {
            private readonly IReadOnlyList<OmniConversionRule> m_Rules;
            private readonly Func<string, OmniConversionItem> m_Classify;
            private bool m_Disposed;

            internal OverrideScope(IReadOnlyList<OmniConversionRule> rules, Func<string, OmniConversionItem> classify)
            {
                m_Rules = rules;
                m_Classify = classify;
            }

            public void Dispose()
            {
                if (m_Disposed) return;
                m_Disposed = true;
                s_OverrideRules = m_Rules;
                s_OverrideClassify = m_Classify;
            }
        }

        private static string[] GraphAnchors()
        {
            return new[]
            {
                "OmniShaderGraphInjector.TryValidateGeneralSubTargets",
                "OmniShaderGraphInjector.TryValidateDecalProjectorGraph",
                "IsCurrentSchema",
                "view direction replacement",
                "post-import validation and Decal pass names",
            };
        }

        private static bool TryFind(IReadOnlyList<OmniConversionRule> rules, string id, out OmniConversionRule rule)
        {
            rule = null;
            if (rules == null || string.IsNullOrEmpty(id)) return false;
            foreach (OmniConversionRule candidate in rules)
            {
                if (candidate != null && string.Equals(candidate.Id, id, StringComparison.Ordinal))
                {
                    rule = candidate;
                    return true;
                }
            }
            return false;
        }

        private static bool Contains(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// "17.6.0" や "17.6.0-pre.1" を数値の並びにします。プレリリースの印は落とします（同じ番号の正式版と同じ範囲に入れる）。
        /// </summary>
        internal static bool TryParseVersion(string text, out int[] version)
        {
            version = null;
            if (string.IsNullOrEmpty(text)) return false;
            string core = text.Trim();
            int suffix = core.IndexOfAny(new[] { '-', '+' });
            if (suffix >= 0) core = core.Substring(0, suffix);
            string[] parts = core.Split('.');
            if (parts.Length > 3) return false;
            var parsed = new int[3];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out int value)) return false;
                parsed[i] = value;
            }
            version = parsed;
            return true;
        }

        private static int Compare(int[] left, int[] right)
        {
            for (int i = 0; i < 3; i++)
            {
                int c = left[i].CompareTo(right[i]);
                if (c != 0) return c;
            }
            return 0;
        }
    }
}
