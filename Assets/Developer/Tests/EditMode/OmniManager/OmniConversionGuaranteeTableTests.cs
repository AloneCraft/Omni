using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Omni.Converter.Guarantees;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 変換保証表（<see cref="OmniConversionGuaranteeTable"/>）の読み書きを確かめます。壊れた表は全体を使わず（Fail Closed）、
    /// 書いた表は LF・BOM なし・Ordinal 順で、読み直すと同じ表になることを見ます。
    /// </summary>
    public sealed class OmniConversionGuaranteeTableTests
    {
        private const string Lit = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
        private const string Unlit = "Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader";
        private const string UnityInput = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl";
        private const string Cube = "UnityEditor.VFX.VFXBasicCubeOutput";
        private const string Planar = "UnityEditor.VFX.VFXPlanarPrimitiveOutput";
        private const string Decal = "UnityEditor.VFX.URP.VFXDecalURPOutput";
        private const string Verified = "6000.6.4f1";
        private const string RunId = "20261009-061500";

        private static readonly string Contract = new string('c', 64);
        private static readonly string SourceLit = new string('1', 64);
        private static readonly string SourceUnlit = new string('2', 64);
        private static readonly string OutputLit = new string('3', 64);
        private static readonly string OutputUnlit = new string('4', 64);
        private static readonly string SourceVfx = new string('5', 64);
        private static readonly string OutputVfx = new string('6', 64);
        private static readonly string FileHash = new string('7', 64);
        private static readonly string RadialHash = new string('8', 64);

        private static readonly Dictionary<string, OmniConversionFamily> Rules = new Dictionary<string, OmniConversionFamily>
        {
            { "Urp.17_7", OmniConversionFamily.UrpShaderLab },
            { "UrpGraph.17_7", OmniConversionFamily.UrpShaderGraph },
            { "Vfx.17_7", OmniConversionFamily.Vfx },
        };

        private string m_Directory;

        [SetUp]
        public void SetUp()
        {
            m_Directory = Path.Combine(Path.GetTempPath(), "OmniConversionGuaranteeTableTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Directory != null && Directory.Exists(m_Directory))
            {
                Directory.Delete(m_Directory, true);
            }
        }

        [Test]
        public void Parse_Valid_RoundTripDeterministic()
        {
            OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.Parse(ValidJson(), Rules);
            Assert.That(table.IsValid, Is.True, table.Error);
            Assert.That(table.Error, Is.Null);
            {
                //行は（系統, 項目, 規約, 約束の版, 元）の全てが合うときだけ見つかる
                Assert.That(table.TryFindRow(OmniConversionFamily.UrpShaderLab, Lit, "Urp.17_7", Contract, SourceLit,
                    out OmniConversionGuaranteeTable.Row row), Is.True);
                Assert.That(row.Output, Is.EqualTo(OutputLit));
                Assert.That(row.Unity, Is.EqualTo(Verified));
                Assert.That(row.RunId, Is.EqualTo(RunId));
                Assert.That(table.TryFindRow(OmniConversionFamily.UrpShaderLab, Lit, "Urp.17_7", new string('d', 64), SourceLit,
                    out _), Is.False);
                Assert.That(table.TryFindRow(OmniConversionFamily.UrpShaderLab, Lit, "Urp.17_7", Contract, SourceUnlit,
                    out _), Is.False);
                Assert.That(table.TryFindRow(OmniConversionFamily.UrpShaderGraph, Lit, "Urp.17_7", Contract, SourceLit,
                    out _), Is.False);
            }
            {
                //約束の版だけが違う行は「約束の版が変わった」の判定に使える
                Assert.That(table.HasRowIgnoringContract(OmniConversionFamily.UrpShaderLab, Lit, "Urp.17_7", SourceLit), Is.True);
                Assert.That(table.HasRowIgnoringContract(OmniConversionFamily.UrpShaderLab, Lit, "Urp.17_7", SourceUnlit), Is.False);
            }
            {
                //除外、files、検証した版
                Assert.That(table.TryGetExclusion(OmniConversionFamily.Vfx, Cube, "Vfx.17_7", out string reason), Is.True);
                Assert.That(reason, Does.StartWith("05_UnlitCube"));
                Assert.That(table.TryGetExclusion(OmniConversionFamily.Vfx, Planar, "Vfx.17_7", out _), Is.False);
                Assert.That(table.FilesFor(OmniConversionFamily.UrpShaderLab)[UnityInput], Is.EqualTo(FileHash));
                Assert.That(table.FilesFor(OmniConversionFamily.Tmp), Is.Empty);
                Assert.That(table.VerifiedUnityFor(OmniConversionFamily.UrpShaderLab), Is.EqualTo(Verified));
                Assert.That(table.VerifiedUnityFor(OmniConversionFamily.Tmp), Is.Null);
                CollectionAssert.AreEqual(new[] { Decal, Planar },
                    table.Rows.Single(item => item.Family == OmniConversionFamily.Vfx).Outputs);
            }
            {
                //書いて読み直しても同じ文字列。行の順と改行が違う同じ中身も同じ文字列になる
                string first = OmniConversionGuaranteeTable.Serialize(table);
                OmniConversionGuaranteeTable reparsed = OmniConversionGuaranteeTable.Parse(first, Rules);
                Assert.That(reparsed.IsValid, Is.True, reparsed.Error);
                Assert.That(OmniConversionGuaranteeTable.Serialize(reparsed), Is.EqualTo(first));

                string shuffled = Json(
                    new[] { VfxRow(), UrpRow(Unlit, SourceUnlit, OutputUnlit), UrpRow(Lit, SourceLit, OutputLit) },
                    new[] { Exclusion("Vfx", Cube, "Vfx.17_7", "05_UnlitCube: Unity 側の既知の問題で不合格") },
                    new[] { FileJson("UrpShaderLab", "Assets/Radial/Generated/X.hlsl", RadialHash), FileJson("UrpShaderLab", UnityInput, FileHash) })
                    .Replace("\n", "\r\n");
                OmniConversionGuaranteeTable other = OmniConversionGuaranteeTable.Parse(shuffled, Rules);
                Assert.That(other.IsValid, Is.True, other.Error);
                Assert.That(OmniConversionGuaranteeTable.Serialize(other), Is.EqualTo(first));
            }
        }

        [TestCase("json")]
        [TestCase("not-object")]
        [TestCase("schema")]
        [TestCase("fingerprint")]
        [TestCase("family-unknown")]
        [TestCase("family-number")]
        [TestCase("rule-unknown")]
        [TestCase("rule-family-mismatch")]
        [TestCase("hash-uppercase")]
        [TestCase("hash-length")]
        [TestCase("key-prefix")]
        [TestCase("personal-drive")]
        [TestCase("personal-users")]
        [TestCase("duplicate-row")]
        [TestCase("duplicate-file")]
        [TestCase("run-id")]
        [TestCase("unity")]
        public void Parse_Invalid_FailsClosed(string defect)
        {
            OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.Parse(BrokenJson(defect), Rules);
            Assert.That(table, Is.Not.Null);
            Assert.That(table.IsValid, Is.False, defect);
            Assert.That(table.Error, Is.Not.Null.And.Not.Empty);
            //壊れていない行も含めて、表の全体を使わない
            Assert.That(table.Rows, Is.Empty);
            Assert.That(table.Exclusions, Is.Empty);
            Assert.That(table.Files, Is.Empty);
            Assert.That(table.TryFindRow(OmniConversionFamily.UrpShaderLab, Lit, "Urp.17_7", Contract, SourceLit, out _), Is.False);
            Assert.That(table.HasRowIgnoringContract(OmniConversionFamily.UrpShaderLab, Lit, "Urp.17_7", SourceLit), Is.False);
            Assert.That(table.TryGetExclusion(OmniConversionFamily.Vfx, Cube, "Vfx.17_7", out _), Is.False);
            Assert.That(table.FilesFor(OmniConversionFamily.UrpShaderLab), Is.Empty);
            Assert.That(table.VerifiedUnityFor(OmniConversionFamily.UrpShaderLab), Is.Null);
            Assert.Throws<ArgumentException>(() => OmniConversionGuaranteeTable.Serialize(table));
        }

        [Test]
        public void Load_Missing_Invalid()
        {
            {
                //無いファイル
                OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.Load(
                    Path.Combine(m_Directory, "missing.json"), Rules);
                Assert.That(table, Is.Not.Null);
                Assert.That(table.IsValid, Is.False);
                Assert.That(table.Error, Is.Not.Null.And.Not.Empty);
                Assert.That(table.Rows, Is.Empty);
            }
            {
                //空のファイル
                string empty = Path.Combine(m_Directory, "empty.json");
                File.WriteAllBytes(empty, new byte[0]);
                OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.Load(empty, Rules);
                Assert.That(table.IsValid, Is.False);
            }
            {
                //BOM 付き・CRLF の正しい表は読める
                string bom = Path.Combine(m_Directory, "bom.json");
                File.WriteAllText(bom, ValidJson().Replace("\n", "\r\n"), new UTF8Encoding(true));
                OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.Load(bom, Rules);
                Assert.That(table.IsValid, Is.True, table.Error);
                Assert.That(table.Rows.Count, Is.EqualTo(3));
            }
        }

        [Test]
        public void Write_LfNoBomOrdinal_Reparse()
        {
            string path = Path.Combine(m_Directory, "Guarantees", "OmniConversionGuarantees.json");
            OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.Create(
                new[]
                {
                    new OmniConversionGuaranteeTable.Row
                    {
                        Family = OmniConversionFamily.Vfx, Item = "vfx-templates", Rule = "Vfx.17_7", Contract = Contract,
                        Source = SourceVfx, Output = OutputVfx, Unity = Verified, RunId = RunId,
                        Outputs = new[] { Planar, Decal }, Packages = new[] { "com.unity.visualeffectgraph@17.6.0" },
                    },
                    new OmniConversionGuaranteeTable.Row
                    {
                        Family = OmniConversionFamily.UrpShaderLab, Item = Unlit, Rule = "Urp.17_7", Contract = Contract,
                        Source = SourceUnlit, Output = OutputUnlit, Unity = Verified, RunId = RunId,
                        Outputs = null, Packages = new[] { "com.unity.shadergraph@17.6.0", "com.unity.render-pipelines.universal@17.6.0" },
                    },
                    new OmniConversionGuaranteeTable.Row
                    {
                        Family = OmniConversionFamily.UrpShaderLab, Item = Lit, Rule = "Urp.17_7", Contract = Contract,
                        Source = SourceLit, Output = OutputLit, Unity = Verified, RunId = RunId,
                        Outputs = new string[0], Packages = new[] { "com.unity.render-pipelines.universal@17.6.0" },
                    },
                },
                new[]
                {
                    new OmniConversionGuaranteeTable.Exclusion
                    {
                        Family = OmniConversionFamily.Vfx, Item = Cube, Rule = "Vfx.17_7",
                        Reason = "05_UnlitCube: Unity 側の既知の問題で不合格\t(16/17)", RunId = RunId,
                    },
                },
                new[]
                {
                    new OmniConversionGuaranteeTable.FileEntry { Family = OmniConversionFamily.UrpShaderLab, Key = UnityInput, Hash = FileHash },
                    new OmniConversionGuaranteeTable.FileEntry { Family = OmniConversionFamily.UrpShaderLab, Key = "Assets/Radial/Generated/X.hlsl", Hash = RadialHash },
                },
                Rules);
            Assert.That(table.IsValid, Is.True, table.Error);

            Assert.That(OmniConversionGuaranteeTable.TryWrite(path, table, out string error), Is.True, error);
            Assert.That(error, Is.Null);
            byte[] bytes = File.ReadAllBytes(path);
            string text = Encoding.UTF8.GetString(bytes);
            {
                //BOM なし、LF だけ、末尾は改行
                Assert.That(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, Is.False);
                Assert.That(Array.IndexOf(bytes, (byte)'\r'), Is.EqualTo(-1));
                Assert.That(text, Does.EndWith("}\n"));
                Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)), Has.Length.EqualTo(1));
            }
            {
                //Ordinal 順（系統の名前、項目）。出力の種類と packages も Ordinal 順
                Assert.That(text.IndexOf(Lit, StringComparison.Ordinal), Is.LessThan(text.IndexOf(Unlit, StringComparison.Ordinal)));
                Assert.That(text.IndexOf(Unlit, StringComparison.Ordinal), Is.LessThan(text.IndexOf("vfx-templates", StringComparison.Ordinal)));
                Assert.That(text.IndexOf(Decal, StringComparison.Ordinal), Is.LessThan(text.IndexOf(Planar, StringComparison.Ordinal)));
                Assert.That(text.IndexOf("Assets/Radial/Generated/X.hlsl", StringComparison.Ordinal),
                    Is.LessThan(text.IndexOf(UnityInput, StringComparison.Ordinal)));
            }
            {
                //読み直すと同じ表（日本語とタブを含む理由も保つ）
                OmniConversionGuaranteeTable reread = OmniConversionGuaranteeTable.Load(path, Rules);
                Assert.That(reread.IsValid, Is.True, reread.Error);
                Assert.That(OmniConversionGuaranteeTable.Serialize(reread), Is.EqualTo(text));
                Assert.That(reread.TryGetExclusion(OmniConversionFamily.Vfx, Cube, "Vfx.17_7", out string reason), Is.True);
                Assert.That(reason, Is.EqualTo("05_UnlitCube: Unity 側の既知の問題で不合格\t(16/17)"));
                Assert.That(reread.TryFindRow(OmniConversionFamily.UrpShaderLab, Unlit, "Urp.17_7", Contract, SourceUnlit,
                    out OmniConversionGuaranteeTable.Row row), Is.True);
                Assert.That(row.Outputs, Is.Empty);
            }
            {
                //既にあるファイルは置き換える。一時ファイルは残さない
                OmniConversionGuaranteeTable emptyTable = OmniConversionGuaranteeTable.Create(
                    null, null, null, Rules);
                Assert.That(OmniConversionGuaranteeTable.TryWrite(path, emptyTable, out error), Is.True, error);
                Assert.That(OmniConversionGuaranteeTable.Load(path, Rules).Rows, Is.Empty);
                Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)), Has.Length.EqualTo(1));
            }
            {
                //無効な表は書かず、元のファイルを変えない
                string before = File.ReadAllText(path);
                OmniConversionGuaranteeTable invalid = OmniConversionGuaranteeTable.Invalid("broken");
                Assert.That(OmniConversionGuaranteeTable.TryWrite(path, invalid, out error), Is.False);
                Assert.That(error, Is.Not.Null.And.Not.Empty);
                Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            }
        }

        [Test]
        public void ShippedTable_ValidNotInResourcesNoPersonalMarkers()
        {
            string assetPath = OmniProductPaths.Combine(OmniConversionGuaranteeTable.RelativePath);
            string fullPath = OmniProductPaths.CombineAbsolute(OmniConversionGuaranteeTable.RelativePath);
            Assert.That(File.Exists(fullPath), Is.True, fullPath);
            //Resources に置くと Player へ入ってしまう。本体の根からの相対で File IO で読む
            Assert.That(assetPath.Split('/').Any(part => string.Equals(part, "Resources", StringComparison.OrdinalIgnoreCase)),
                Is.False, assetPath);

            OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.LoadShipped();
            Assert.That(table, Is.Not.Null);
            Assert.That(table.IsValid, Is.True, table.Error);
            Assert.That(OmniConversionGuaranteeTable.LoadShipped(), Is.SameAs(table));

            string text = File.ReadAllText(fullPath, Encoding.UTF8);
            foreach (string marker in OmniDistributionPackageBuilder.PersonalMarkers)
            {
                StringAssert.DoesNotContain(marker, text);
            }
            //同梱の表は更新器が書く形のまま（改行は Git の変換に依らず比べる）
            Assert.That(text.Replace("\r\n", "\n"), Is.EqualTo(OmniConversionGuaranteeTable.Serialize(table)));
        }

        [Test]
        public void ShippedTable_AllRowsAreTheTargetUnityVersion()
        {
            OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.LoadShipped();
            Assert.That(table.IsValid, Is.True, table.Error);
            foreach (OmniConversionGuaranteeTable.Row row in table.Rows)
            {
                Assert.That(row.Unity, Is.EqualTo(OmniConversionGuaranteeUpdater.TargetUnityVersion), row.Family + " " + row.Item);
            }
        }

        private static string ValidJson()
        {
            return Json(
                new[] { UrpRow(Lit, SourceLit, OutputLit), UrpRow(Unlit, SourceUnlit, OutputUnlit), VfxRow() },
                new[] { Exclusion("Vfx", Cube, "Vfx.17_7", "05_UnlitCube: Unity 側の既知の問題で不合格") },
                new[] { FileJson("UrpShaderLab", UnityInput, FileHash), FileJson("UrpShaderLab", "Assets/Radial/Generated/X.hlsl", RadialHash) });
        }

        private static string BrokenJson(string defect)
        {
            string lit = UrpRow(Lit, SourceLit, OutputLit);
            string unlit = UrpRow(Unlit, SourceUnlit, OutputUnlit);
            string vfx = VfxRow();
            string exclusion = Exclusion("Vfx", Cube, "Vfx.17_7", "05_UnlitCube: Unity 側の既知の問題で不合格");
            string file = FileJson("UrpShaderLab", UnityInput, FileHash);
            switch (defect)
            {
                case "json":
                    return ValidJson().Substring(0, ValidJson().Length / 2);
                case "not-object":
                    return "[1, 2, 3]";
                case "schema":
                    return ValidJson().Replace(OmniConversionGuaranteeTable.Schema, "omni-conversion-guarantees/2");
                case "fingerprint":
                    return ValidJson().Replace("\"omni-fp/1\"", "\"omni-fp/2\"");
                case "family-unknown":
                    return Json(new[] { lit, unlit, vfx.Replace("\"family\": \"Vfx\"", "\"family\": \"vfx\"") }, new[] { exclusion }, new[] { file });
                case "family-number":
                    return Json(new[] { lit, unlit, vfx.Replace("\"family\": \"Vfx\"", "\"family\": \"2\"") }, new[] { exclusion }, new[] { file });
                case "rule-unknown":
                    return Json(new[] { lit, unlit.Replace("Urp.17_7", "Urp.17_8"), vfx }, new[] { exclusion }, new[] { file });
                case "rule-family-mismatch":
                    return Json(new[] { lit, unlit, vfx }, new[] { Exclusion("Vfx", Cube, "Urp.17_7", "x") }, new[] { file });
                case "hash-uppercase":
                    return Json(new[] { lit, UrpRow(Unlit, new string('A', 64), OutputUnlit), vfx }, new[] { exclusion }, new[] { file });
                case "hash-length":
                    return Json(new[] { lit, unlit, vfx }, new[] { exclusion }, new[] { FileJson("UrpShaderLab", UnityInput, FileHash.Substring(1)) });
                case "key-prefix":
                    return Json(new[] { lit, unlit, vfx }, new[] { exclusion }, new[] { file, FileJson("UrpShaderLab", "Library/PackageCache/x.hlsl", FileHash) });
                case "personal-drive":
                    return Json(new[] { lit, unlit, vfx }, new[] { Exclusion("Vfx", Cube, "Vfx.17_7", "see D:/Unity/6.6/Omni/Logs/Editor.log") }, new[] { file });
                case "personal-users":
                    return Json(new[] { lit, unlit, vfx }, new[] { exclusion }, new[] { file, FileJson("UrpShaderLab", "asset:/Users/someone/x.hlsl", FileHash) });
                case "duplicate-row":
                    return Json(new[] { lit, unlit, vfx, UrpRow(Lit, SourceLit, OutputUnlit) }, new[] { exclusion }, new[] { file });
                case "duplicate-file":
                    return Json(new[] { lit, unlit, vfx }, new[] { exclusion }, new[] { file, FileJson("UrpShaderLab", UnityInput, RadialHash) });
                case "run-id":
                    return Json(new[] { lit, unlit, vfx }, new[] { Exclusion("Vfx", Cube, "Vfx.17_7", "x").Replace(RunId, "2026-10-09 06:15") }, new[] { file });
                case "unity":
                    return Json(new[] { lit, unlit.Replace(Verified, "6000.6"), vfx }, new[] { exclusion }, new[] { file });
                default:
                    throw new ArgumentOutOfRangeException(nameof(defect), defect, null);
            }
        }

        private static string UrpRow(string item, string source, string output)
        {
            return "{\"family\": \"UrpShaderLab\", \"item\": \"" + item + "\", \"rule\": \"Urp.17_7\", \"contract\": \"" + Contract +
                "\", \"source\": \"" + source + "\", \"output\": \"" + output + "\", \"outputs\": [], \"unity\": \"" + Verified +
                "\", \"packages\": [\"com.unity.render-pipelines.universal@17.6.0\", \"com.unity.shadergraph@17.6.0\"], \"runId\": \"" + RunId + "\"}";
        }

        private static string VfxRow()
        {
            return "{\"family\": \"Vfx\", \"item\": \"vfx-templates\", \"rule\": \"Vfx.17_7\", \"contract\": \"" + Contract +
                "\", \"source\": \"" + SourceVfx + "\", \"output\": \"" + OutputVfx + "\", \"outputs\": [\"" + Planar + "\", \"" + Decal +
                "\"], \"unity\": \"" + Verified + "\", \"packages\": [\"com.unity.visualeffectgraph@17.6.0\"], \"runId\": \"" + RunId + "\"}";
        }

        private static string Exclusion(string family, string item, string rule, string reason)
        {
            return "{\"family\": \"" + family + "\", \"item\": \"" + item + "\", \"rule\": \"" + rule + "\", \"reason\": \"" + reason +
                "\", \"runId\": \"" + RunId + "\"}";
        }

        private static string FileJson(string family, string key, string hash)
        {
            return "{\"family\": \"" + family + "\", \"key\": \"" + key + "\", \"hash\": \"" + hash + "\"}";
        }

        private static string Json(IEnumerable<string> rows, IEnumerable<string> exclusions, IEnumerable<string> files)
        {
            return "{\n  \"schema\": \"" + OmniConversionGuaranteeTable.Schema + "\",\n  \"fingerprint\": \"omni-fp/1\",\n" +
                "  \"rows\": [\n    " + string.Join(",\n    ", rows) + "\n  ],\n" +
                "  \"exclusions\": [\n    " + string.Join(",\n    ", exclusions) + "\n  ],\n" +
                "  \"files\": [\n    " + string.Join(",\n    ", files) + "\n  ]\n}\n";
        }
    }
}
