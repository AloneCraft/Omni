using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 旧形式（Master Node）の Shader Graph を今の形式へ上げた結果が、入力が同じなら毎回同じバイト列になることを固定します。
    /// Shader Graph の上げ方は、全ての Object に乱数の Id を振り、書き出す順序も乱数に左右されます。
    /// そのままでは生成物の指紋が毎回変わり、変換保証表に載せられません
    /// （URP 同梱の AutodeskInteractive の 3 本が該当。更新器の「Generation is not deterministic」）。
    /// </summary>
    public sealed class OmniShaderGraphLegacyUpgradeDeterminismTests
    {
        private const string AutodeskRoot = "Packages/com.unity.render-pipelines.universal/Shaders/AutodeskInteractive/";
        private static readonly Regex s_ObjectId = new Regex("\"m_ObjectId\"\\s*:\\s*\"([0-9a-f]{32})\"");
        private static readonly Regex s_Reference = new Regex("\"m_Id\"\\s*:\\s*\"([0-9a-f]{32})\"");

        [TestCase("AutodeskInteractive.shadergraph")]
        [TestCase("AutodeskInteractiveMasked.shadergraph")]
        [TestCase("AutodeskInteractiveTransparent.shadergraph")]
        public void LegacyUpgrade_SameInput_GivesSameText(string fileName)
        {
            string text = ReadSource(fileName);
            Assert.That(OmniShaderGraphLegacyUpgrader.IsLegacyFormat(text), Is.True, "前提: 旧形式の Graph");

            string first = Upgrade(text);
            for (int repeat = 0; repeat < 3; repeat++)
                Assert.That(Upgrade(text), Is.EqualTo(first), "旧形式を上げた結果が、同じ入力なのに前回と違う（" + fileName + "）。");
        }

        [TestCase("AutodeskInteractive.shadergraph")]
        [TestCase("AutodeskInteractiveMasked.shadergraph")]
        [TestCase("AutodeskInteractiveTransparent.shadergraph")]
        public void LegacyUpgrade_Output_HasUniqueIdsAndResolvedReferences(string fileName)
        {
            string upgraded = Upgrade(ReadSource(fileName));
            List<string> ids = s_ObjectId.Matches(upgraded).Cast<Match>().Select(match => match.Groups[1].Value).ToList();
            Assert.That(ids, Is.Not.Empty);
            Assert.That(ids.Distinct().Count(), Is.EqualTo(ids.Count), "m_ObjectId が重複している。");
            var known = new HashSet<string>(ids, StringComparer.Ordinal);
            string[] dangling = s_Reference.Matches(upgraded).Cast<Match>().Select(match => match.Groups[1].Value)
                .Where(id => !known.Contains(id)).Distinct().ToArray();
            Assert.That(dangling, Is.Empty, "Object を指さない参照がある。");
        }

        [TestCase("AutodeskInteractive.shadergraph")]
        [TestCase("AutodeskInteractiveMasked.shadergraph")]
        [TestCase("AutodeskInteractiveTransparent.shadergraph")]
        public void LegacyGraph_Injection_SameInput_GivesSameBytes(string fileName)
        {
            byte[] source = File.ReadAllBytes(Resolve(AutodeskRoot + fileName));
            const string destination = "Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/AutodeskInteractive/DeterminismProbe.shadergraph";
            byte[] first = OmniShaderGraphInjector.CreateInjectedGraphBytes(source, destination);
            byte[] second = OmniShaderGraphInjector.CreateInjectedGraphBytes(source, destination);
            Assert.That(second, Is.EqualTo(first), "旧形式の Graph の変換結果が、同じ入力なのに前回と違う（" + fileName + "）。");
        }

        [Test]
        public void CanonicalizeObjectIds_IgnoresRandomIdsAndEmissionOrder()
        {
            // 同じ Graph を、別の乱数の Id と別の書き出し順（根の後ろだけ入れ替え）で作る。
            string[] idsA = { "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa1", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa2", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa3", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa4" };
            string[] idsB = { "0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b04", "ffffffffffffffffffffffffffffff03", "5555555555555555555555555555555a", "123456789abcdef0123456789abcdef1" };
            string a = Graph(idsA[0], idsA[1], idsA[2], idsA[3], new[] { 0, 1, 2, 3 });
            string b = Graph(idsB[0], idsB[1], idsB[2], idsB[3], new[] { 0, 3, 1, 2 });
            Assert.That(a, Is.Not.EqualTo(b), "前提: 入力は文字列として違う");

            Assert.That(OmniShaderGraphManufacturingUpgrader.TryCanonicalizeObjectIds(a, out string canonicalA, out string reason), Is.True, reason);
            Assert.That(OmniShaderGraphManufacturingUpgrader.TryCanonicalizeObjectIds(b, out string canonicalB, out reason), Is.True, reason);
            Assert.That(canonicalB, Is.EqualTo(canonicalA));
            foreach (string id in idsA.Concat(idsB))
                StringAssert.DoesNotContain(id, canonicalA);

            // 根が先頭、参照は全て解決する（Slot の Id の整数や、ほかの文字列は変えない）。
            List<string> ids = s_ObjectId.Matches(canonicalA).Cast<Match>().Select(match => match.Groups[1].Value).ToList();
            Assert.That(ids.Count, Is.EqualTo(4));
            Assert.That(ids.Distinct().Count(), Is.EqualTo(4));
            StringAssert.Contains("UnityEditor.ShaderGraph.GraphData", canonicalA.Substring(0, canonicalA.IndexOf("\n\n", StringComparison.Ordinal)));
            Assert.That(s_Reference.Matches(canonicalA).Cast<Match>().All(match => ids.Contains(match.Groups[1].Value)), Is.True);
            StringAssert.Contains("\"m_Id\": 7", canonicalA);
        }

        [Test]
        public void CanonicalizeObjectIds_DifferentGraph_GivesDifferentText()
        {
            string a = Graph("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa1", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa2", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa3", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa4", new[] { 0, 1, 2, 3 });
            string changed = a.Replace("\"m_Name\": \"Third\"", "\"m_Name\": \"Other\"");
            Assert.That(changed, Is.Not.EqualTo(a));
            Assert.That(OmniShaderGraphManufacturingUpgrader.TryCanonicalizeObjectIds(a, out string canonicalA, out string reason), Is.True, reason);
            Assert.That(OmniShaderGraphManufacturingUpgrader.TryCanonicalizeObjectIds(changed, out string canonicalChanged, out reason), Is.True, reason);
            Assert.That(canonicalChanged, Is.Not.EqualTo(canonicalA));
        }

        [Test]
        public void CanonicalizeObjectIds_Malformed_FailsClosed()
        {
            string valid = Graph("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa1", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa2", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa3", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa4", new[] { 0, 1, 2, 3 });

            Assert.That(OmniShaderGraphManufacturingUpgrader.TryCanonicalizeObjectIds("", out string canonical, out string reason), Is.False);
            Assert.That(canonical, Is.Null);
            Assert.That(reason, Is.Not.Empty);

            // 根から参照されない Object。
            string orphan = valid + Node("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb1", "Orphan", null) + "\n\n";
            Assert.That(OmniShaderGraphManufacturingUpgrader.TryCanonicalizeObjectIds(orphan, out canonical, out reason), Is.False);
            Assert.That(canonical, Is.Null);
            StringAssert.Contains("参照されない", reason);

            // 同じ Id の Object。
            string duplicate = valid + Node("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa2", "Again", null) + "\n\n";
            Assert.That(OmniShaderGraphManufacturingUpgrader.TryCanonicalizeObjectIds(duplicate, out canonical, out reason), Is.False);
            StringAssert.Contains("同じ m_ObjectId", reason);

            // Id の無い Object。
            string noId = valid + "{\n    \"m_Type\": \"X\"\n}\n\n";
            Assert.That(OmniShaderGraphManufacturingUpgrader.TryCanonicalizeObjectIds(noId, out canonical, out reason), Is.False);
            StringAssert.Contains("m_ObjectId の無い", reason);
        }

        // 根（GraphData）が Nodes 2つ（First、Second）を指し、どちらも Third を指す。Third は slot の整数 Id を持つ。
        // emission は Objects の並びを入れ替えられる（根は常に先頭）。
        private static string Graph(string rootId, string firstId, string secondId, string thirdId, int[] emission)
        {
            string[] objects =
            {
                "{\n    \"m_SGVersion\": 3,\n    \"m_Type\": \"UnityEditor.ShaderGraph.GraphData\",\n    \"m_ObjectId\": \"" + rootId +
                    "\",\n    \"m_Nodes\": [\n        {\n            \"m_Id\": \"" + firstId + "\"\n        },\n        {\n            \"m_Id\": \"" +
                    secondId + "\"\n        }\n    ]\n}",
                Node(firstId, "First", thirdId),
                Node(secondId, "Second", thirdId),
                Node(thirdId, "Third", null),
            };
            return string.Join("\n\n", emission.Select(index => objects[index])) + "\n\n";
        }

        private static string Node(string id, string name, string childId)
        {
            string child = childId == null ? string.Empty
                : ",\n    \"m_Slots\": [\n        {\n            \"m_Id\": \"" + childId + "\"\n        }\n    ]";
            return "{\n    \"m_SGVersion\": 1,\n    \"m_Type\": \"UnityEditor.ShaderGraph.Node\",\n    \"m_ObjectId\": \"" + id +
                "\",\n    \"m_Name\": \"" + name + "\",\n    \"m_Id\": 7" + child + "\n}";
        }

        /// <summary>製品（開発用の道具が登録されていない状態）では、直し方を示して止めます。</summary>
        [Test]
        public void LegacyGraph_WithoutTheManufacturingUpgrade_StopsWithTheFix()
        {
            string text = ReadSource("AutodeskInteractive.shadergraph");
            OmniShaderGraphLegacyUpgrader.UpgradeHandler registered = OmniShaderGraphLegacyUpgrader.ManufacturingUpgrade;
            Assert.That(registered, Is.Not.Null, "前提: 開発環境では、開発用の道具が登録されている");
            try
            {
                OmniShaderGraphLegacyUpgrader.ManufacturingUpgrade = null;
                var error = Assert.Throws<InvalidDataException>(() => OmniShaderGraphInjector.CreateInjectedGraphBytes(
                    System.Text.Encoding.UTF8.GetBytes(text), "Assets/Radial/LegacyProbe.shadergraph"));
                StringAssert.Contains("保存し直して", error.Message);
                StringAssert.Contains("LegacyProbe.shadergraph", error.Message);
            }
            finally
            {
                OmniShaderGraphLegacyUpgrader.ManufacturingUpgrade = registered;
            }
        }

        private static string Upgrade(string text)
        {
            Assert.That(OmniShaderGraphLegacyUpgrader.TryUpgrade(text, string.Empty, out string upgraded, out string reason), Is.True, reason);
            return upgraded;
        }

        private static string ReadSource(string fileName) => File.ReadAllText(Resolve(AutodeskRoot + fileName));

        /// <summary>"Packages/..." のパスを、パッケージの実体の場所へ移します（File の読み取り用）。</summary>
        private static string Resolve(string packagePath)
        {
            UnityEditor.PackageManager.PackageInfo info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(packagePath);
            Assert.That(info, Is.Not.Null, packagePath);
            string root = "Packages/" + info.name;
            return Path.Combine(info.resolvedPath, packagePath.Substring(root.Length).TrimStart('/'));
        }
    }
}
