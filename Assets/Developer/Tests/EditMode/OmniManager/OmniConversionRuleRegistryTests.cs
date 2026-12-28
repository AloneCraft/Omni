using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using Omni.Converter.Guarantees;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 変換規約の一覧（凍結した4規約）、元の分類、規約の選び方を確かめます。
    /// </summary>
    [TestFixture]
    public sealed class OmniConversionRuleRegistryTests
    {
        private const string TmpLit = "TMP_SDF-URP Lit";
        private const string TmpUnlit = "TMP_SDF-URP Unlit";

        [Test]
        public void InitialRules_FourUniqueNotRetired()
        {
            IReadOnlyList<OmniConversionRule> rules = OmniConversionRuleRegistry.All;
            Assert.That(rules.Count, Is.EqualTo(4));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var families = new HashSet<OmniConversionFamily>();
            foreach (OmniConversionRule rule in rules)
            {
                Assert.That(ids.Add(rule.Id), Is.True, "規約の Id が重なっています: " + rule.Id);
                Assert.That(families.Add(rule.Family), Is.True, "系統ごとに1つの規約から始めます: " + rule.Family);
                Assert.That(rule.Retired, Is.False, rule.Id);
                Assert.That(OmniConversionRuleRegistry.TryParseVersion(rule.MinVersion, out _), Is.True, rule.Id);
                Assert.That(OmniConversionRuleRegistry.TryParseVersion(rule.MaxVersionExclusive, out _), Is.True, rule.Id);
                Assert.That(rule.OutputFormat, Is.Not.Empty, rule.Id);
                Assert.That(rule.Anchors, Is.Not.Empty, rule.Id);
                Assert.That(OmniConversionRuleRegistry.TryGet(rule.Id, out OmniConversionRule found), Is.True);
                Assert.That(found, Is.SameAs(rule));
            }

            Assert.That(ids, Is.EquivalentTo(new[]
            {
                OmniConversionRuleRegistry.UrpRuleId, OmniConversionRuleRegistry.GraphRuleId,
                OmniConversionRuleRegistry.VfxRuleId, OmniConversionRuleRegistry.TmpRuleId,
            }));
            Assert.That(OmniConversionRuleRegistry.TryGet(OmniConversionRuleRegistry.TmpRuleId, out OmniConversionRule tmp), Is.True);
            Assert.That(tmp.KnownSources.Keys, Is.EquivalentTo(new[] { TmpLit, TmpUnlit }));
            foreach (string hash in tmp.KnownSources.Values)
                Assert.That(Regex.IsMatch(hash, "^[0-9a-f]{64}$"), Is.True, hash);
        }

        [Test]
        public void Select_InRange()
        {
            OmniConversionRule[] rules = { Rule("A", "17.6.0", "17.7.0"), Rule("B", "17.7.0", "17.8.0") };

            OmniRuleSelection patch = OmniConversionRuleRegistry.Select(rules, OmniConversionFamily.UrpShaderLab, "17.6.3", null);
            OmniRuleSelection next = OmniConversionRuleRegistry.Select(rules, OmniConversionFamily.UrpShaderLab, "17.7.0", null);

            Assert.That(patch.Match, Is.EqualTo(OmniRuleMatch.InRange));
            Assert.That(patch.Rule.Id, Is.EqualTo("A"));
            Assert.That(patch.InstalledVersion, Is.EqualTo("17.6.3"));
            Assert.That(next.Match, Is.EqualTo(OmniRuleMatch.InRange));
            Assert.That(next.Rule.Id, Is.EqualTo("B"), "上限は範囲に含めません。");
        }

        [Test]
        public void Select_NewerThanLatest_UsesNewest()
        {
            OmniConversionRule[] rules = { Rule("B", "17.7.0", "17.8.0"), Rule("A", "17.6.0", "17.7.0") };

            OmniRuleSelection selection = OmniConversionRuleRegistry.Select(rules, OmniConversionFamily.UrpShaderLab, "18.0.1", null);

            Assert.That(selection.Match, Is.EqualTo(OmniRuleMatch.NewerThanLatest));
            Assert.That(selection.Rule.Id, Is.EqualTo("B"));
        }

        [Test]
        public void Select_RetiredOnly()
        {
            {
                //版の範囲に合うのが引退した規約だけ
                OmniConversionRule[] rules = { Rule("Old", "17.5.0", "17.6.0", retired: true), Rule("A", "17.6.0", "17.7.0") };
                OmniRuleSelection selection = OmniConversionRuleRegistry.Select(
                    rules, OmniConversionFamily.UrpShaderLab, "17.5.2", null);
                Assert.That(selection.Match, Is.EqualTo(OmniRuleMatch.RetiredOnly));
                Assert.That(selection.Rule.Id, Is.EqualTo("Old"));
            }
            {
                //TMP は一致した原本の規約で選ぶ（インストールした ugui の版によらない）
                var retiredTmp = new OmniConversionRule("Tmp.Old", OmniConversionFamily.Tmp, "com.unity.ugui", "2.5.0", "2.6.0",
                    true, "graph-injector/1", OmniTemplateSets.ShaderGraph17_7, new[] { "anchor" }, null);
                OmniRuleSelection selection = OmniConversionRuleRegistry.Select(
                    new[] { retiredTmp }, OmniConversionFamily.Tmp, "2.6.0", retiredTmp.Id);
                Assert.That(selection.Match, Is.EqualTo(OmniRuleMatch.RetiredOnly));
                Assert.That(selection.Rule, Is.SameAs(retiredTmp));
            }
        }

        [Test]
        public void Select_OlderThanAll_NoRule()
        {
            OmniConversionRule[] rules = { Rule("A", "17.6.0", "17.7.0") };

            Assert.That(OmniConversionRuleRegistry.Select(rules, OmniConversionFamily.UrpShaderLab, "17.4.0", null).Match,
                Is.EqualTo(OmniRuleMatch.NoRule));
            Assert.That(OmniConversionRuleRegistry.Select(rules, OmniConversionFamily.UrpShaderLab, null, null).Match,
                Is.EqualTo(OmniRuleMatch.NoRule), "パッケージが無い");
            Assert.That(OmniConversionRuleRegistry.Select(rules, OmniConversionFamily.UrpShaderLab, "seventeen", null).Match,
                Is.EqualTo(OmniRuleMatch.NoRule), "版を解釈できない");
            Assert.That(OmniConversionRuleRegistry.Select(rules, OmniConversionFamily.Vfx, "17.6.0", null).Match,
                Is.EqualTo(OmniRuleMatch.NoRule), "別の系統の規約は使いません。");
        }

        [Test]
        public void Classify_UrpSsaoGraphsDecal()
        {
            foreach (string module in OmniStandardUrpSources.ModuleSources)
            {
                Assert.That(OmniConversionRuleRegistry.TryClassify(module, out OmniConversionItem item), Is.True, module);
                Assert.That(item.Family, Is.EqualTo(OmniConversionFamily.UrpShaderLab), module);
                Assert.That(item.Item, Is.EqualTo(module));
                Assert.That(item.RowItem, Is.EqualTo(module));
                bool terrain = OmniStandardUrpSources.TerrainClosure.Contains(module);
                Assert.That(item.UnitSources, terrain
                    ? Is.EquivalentTo(OmniStandardUrpSources.TerrainClosure)
                    : Is.EquivalentTo(new[] { module }), module);
            }

            Assert.That(OmniConversionRuleRegistry.TryClassify(OmniStandardUrpSources.Ssao, out OmniConversionItem ssao), Is.True);
            Assert.That(ssao.Family, Is.EqualTo(OmniConversionFamily.UrpShaderLab));

            Assert.That(OmniStandardUrpSources.StandardGraphs.Count, Is.EqualTo(9));
            Assert.That(OmniConversionRuleRegistry.TryClassify(OmniStandardUrpSources.ScreenSpaceShadows, out OmniConversionItem shadows), Is.True);
            Assert.That(shadows.Family, Is.EqualTo(OmniConversionFamily.UrpShaderLab));
            var graphs = new List<string>(OmniStandardUrpSources.StandardGraphs) { OmniStandardUrpSources.DecalGraph };
            foreach (string graph in graphs)
            {
                Assert.That(OmniConversionRuleRegistry.TryClassify(graph, out OmniConversionItem item), Is.True, graph);
                Assert.That(item.Family, Is.EqualTo(OmniConversionFamily.UrpShaderGraph), graph);
                Assert.That(item.KnownSourceRuleId, Is.Null);
            }

            Assert.That(OmniConversionRuleRegistry.TryClassify(
                OmniStandardUrpSources.GetSourcePath("Shaders/Utils/Blit.shader"), out _), Is.False,
                "保証表の対象でない URP の Shader は、自作 Shader と同じく分類しません。");
            Assert.That(OmniConversionRuleRegistry.TryClassify("Assets/Tests/UserShader.shader", out _), Is.False);

            // このプロジェクトは URP 17.7 なので、Lit は Urp.17_7 の範囲に入ります。
            Assert.That(OmniConversionRuleRegistry.TryClassify(OmniStandardUrpSources.GetSourcePath("Shaders/Lit.shader"),
                out OmniConversionItem lit), Is.True);
            OmniRuleSelection selection = OmniConversionRuleRegistry.Select(lit);
            Assert.That(selection.Match, Is.EqualTo(OmniRuleMatch.InRange), selection.InstalledVersion);
            Assert.That(selection.Rule.Id, Is.EqualTo(OmniConversionRuleRegistry.UrpRuleId));
        }

        [Test]
        public void Classify_TmpOriginalByHash_ModifiedIsUser()
        {
            const string importedPath = "Assets/TextMesh Pro/Shaders/TMP_SDF-URP Lit.shadergraph";
            string original = ReadTmpEssentialGraphs()[TmpLit];

            Assert.That(OmniConversionRuleRegistry.TryClassifyTmp(
                importedPath, OmniFingerprintText.HashText(original), out OmniConversionItem item), Is.True);
            Assert.That(item.Family, Is.EqualTo(OmniConversionFamily.Tmp));
            Assert.That(item.Item, Is.EqualTo(importedPath));
            Assert.That(item.RowItem, Is.EqualTo(TmpLit), "TMP の行は置き場所によらない名前で引きます。");
            Assert.That(item.KnownSourceRuleId, Is.EqualTo(OmniConversionRuleRegistry.TmpRuleId));

            string crlf = original.Replace("\r\n", "\n").Replace("\n", "\r\n");
            Assert.That(OmniConversionRuleRegistry.TryClassifyTmp(
                importedPath, OmniFingerprintText.HashText(crlf), out _), Is.True, "改行の違いは同じ原本です。");

            string modified = original.Insert(original.Length / 2, " ");
            Assert.That(OmniConversionRuleRegistry.TryClassifyTmp(
                importedPath, OmniFingerprintText.HashText(modified), out _), Is.False,
                "中身を書き換えた写しは、自作 Shader と同じ扱いです。");

            // このプロジェクトの写しは原本に Property を足したもので、GUID は原本と同じでも TMP の原本としては扱いません。
            const string projectCopy = "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph";
            if (File.Exists(projectCopy))
            {
                Assert.That(OmniConversionRuleRegistry.TryClassify(projectCopy, out _), Is.False);
            }
        }

        [Test]
        public void TmpRule_KnownHashes_MatchUguiPackage()
        {
            Dictionary<string, string> graphs = ReadTmpEssentialGraphs();
            Assert.That(OmniConversionRuleRegistry.TryGet(OmniConversionRuleRegistry.TmpRuleId, out OmniConversionRule rule), Is.True);

            foreach (KeyValuePair<string, string> known in rule.KnownSources)
            {
                Assert.That(graphs.ContainsKey(known.Key), Is.True, "TMP Essential Resources に無い原本: " + known.Key);
                Assert.That(OmniFingerprintText.HashText(graphs[known.Key]), Is.EqualTo(known.Value), known.Key);
            }
        }

        private static OmniConversionRule Rule(string id, string min, string maxExclusive, bool retired = false)
        {
            return new OmniConversionRule(id, OmniConversionFamily.UrpShaderLab, "com.unity.render-pipelines.universal",
                min, maxExclusive, retired, "urp-shaderlab/1", null, new[] { "anchor" }, null);
        }

        /// <summary>ugui パッケージの TMP Essential Resources.unitypackage（gzip の tar）から、TMP の Shader Graph の原本を読みます。</summary>
        private static Dictionary<string, string> ReadTmpEssentialGraphs()
        {
            UnityEditor.PackageManager.PackageInfo info =
                UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.unity.ugui");
            Assert.That(info, Is.Not.Null, "com.unity.ugui is not installed.");
            string[] packages = Directory.GetFiles(info.resolvedPath, "TMP Essential Resources.unitypackage",
                SearchOption.AllDirectories);
            Assert.That(packages, Has.Length.EqualTo(1), info.resolvedPath);

            var assets = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var pathnames = new Dictionary<string, string>(StringComparer.Ordinal);
            using (FileStream file = File.OpenRead(packages[0]))
            using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            {
                foreach (KeyValuePair<string, byte[]> entry in ReadTar(gzip))
                {
                    string name = entry.Key.StartsWith("./", StringComparison.Ordinal) ? entry.Key.Substring(2) : entry.Key;
                    int slash = name.IndexOf('/');
                    if (slash <= 0) continue;
                    string guid = name.Substring(0, slash);
                    string leaf = name.Substring(slash + 1);
                    if (leaf == "asset") assets[guid] = entry.Value;
                    else if (leaf == "pathname") pathnames[guid] = Encoding.UTF8.GetString(entry.Value).Split('\n')[0].Trim();
                }
            }

            var graphs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pathname in pathnames)
            {
                if (!pathname.Value.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase)) continue;
                string name = Path.GetFileNameWithoutExtension(pathname.Value);
                if ((name == TmpLit || name == TmpUnlit) && assets.TryGetValue(pathname.Key, out byte[] data))
                    graphs[name] = new UTF8Encoding(false).GetString(data);
            }
            return graphs;
        }

        private static IEnumerable<KeyValuePair<string, byte[]>> ReadTar(Stream stream)
        {
            var header = new byte[512];
            string longName = null;
            while (ReadExactly(stream, header, header.Length))
            {
                if (IsZero(header)) yield break;
                string name = Ascii(header, 0, 100);
                if (Ascii(header, 257, 5) == "ustar")
                {
                    string prefix = Ascii(header, 345, 155);
                    if (prefix.Length > 0) name = prefix + "/" + name;
                }
                long size = Convert.ToInt64(Ascii(header, 124, 12).Trim().PadLeft(1, '0'), 8);
                char type = (char)header[156];
                var data = new byte[size];
                Assert.That(ReadExactly(stream, data, data.Length), Is.True, "truncated tar entry: " + name);
                long padding = (512 - size % 512) % 512;
                if (padding > 0) Assert.That(ReadExactly(stream, new byte[padding], (int)padding), Is.True);

                if (type == 'L')
                {
                    longName = Encoding.UTF8.GetString(data).TrimEnd('\0');
                    continue;
                }
                if (longName != null)
                {
                    name = longName;
                    longName = null;
                }
                if (type == '0' || type == '\0') yield return new KeyValuePair<string, byte[]>(name, data);
            }
        }

        private static bool ReadExactly(Stream stream, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read <= 0) return false;
                offset += read;
            }
            return true;
        }

        private static bool IsZero(byte[] block)
        {
            foreach (byte value in block)
            {
                if (value != 0) return false;
            }
            return true;
        }

        private static string Ascii(byte[] block, int offset, int length)
        {
            int end = offset;
            while (end < offset + length && block[end] != 0) end++;
            return Encoding.ASCII.GetString(block, offset, end - offset);
        }
    }
}
