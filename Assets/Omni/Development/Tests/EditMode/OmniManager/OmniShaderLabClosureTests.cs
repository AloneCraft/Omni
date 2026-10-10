using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter.Guarantees;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using UnityEditor;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// ShaderLab の元・出力の指紋が、include の閉包（条件付き・相対・未解決を含む）を覆い、
    /// 本体のファイルを約束の版へ分け、同じ入力から同じ値になることを確かめます。
    /// </summary>
    [TestFixture]
    public class OmniShaderLabClosureTests
    {
        private const string UrpLitPath = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
        private const string UnityInputPath = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl";
        private const string OutputFormat = "urp-shaderlab/1;terrain=omni-terrain-radial-closure-v1;ssao=1";

        private readonly List<string> _createdAssets = new List<string>();

        [SetUp]
        public void SetUp()
        {
            OmniSourceFingerprints.ClearCachesForTests();
            _createdAssets.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            OmniSourceFingerprints.ClearCachesForTests();
            // このテストが新しく作った生成物だけを消し、元からあった生成物は残します。
            foreach (string path in _createdAssets)
                if (File.Exists(Path.GetFullPath(path))) AssetDatabase.DeleteAsset(path);
            _createdAssets.Clear();
        }

        [Test]
        public void UrpLit_ClosureContainsUnityInput_Stable()
        {
            Collected lit = Collect(UrpLitPath);
            CollectionAssert.Contains(lit.Logical, UnityInputPath);
            CollectionAssert.DoesNotContain(lit.Logical, UrpLitPath, "根は閉包の一覧に入れません。");

            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabSource(new[] { UrpLitPath }, out OmniFingerprint first,
                out string error), error);
            OmniSourceFingerprints.ClearCachesForTests();
            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabSource(new[] { UrpLitPath }, out OmniFingerprint second,
                out error), error);

            Assert.AreEqual(first.Value, second.Value);
            Assert.AreEqual("source", first.Role);
            string[] files = FileKeys(first);
            CollectionAssert.Contains(files, UrpLitPath);
            CollectionAssert.Contains(files, UnityInputPath);
            foreach (string key in files)
                StringAssert.StartsWith("Packages/", key, "URP の元の閉包はパッケージだけのはずです。");
        }

        [Test]
        public void ConditionalAndRelativeIncludes_Included()
        {
            var fs = new FakeShaderFileSystem();
            fs.Files["Assets/Radial/Test/Root.shader"] =
                "Shader \"Test/Root\" { SubShader { Pass {\n" +
                "    HLSLPROGRAM\n" +
                "    #if defined(FOO)\n" +
                "        #include \"Inc/A.hlsl\"\n" +
                "    #else\n" +
                "        #include \"Packages/com.example/B.hlsl\"\n" +
                "    #endif\n" +
                "    // #include \"Commented.hlsl\"\n" +
                "    ENDHLSL\n" +
                "} } }\n";
            fs.Files["Assets/Radial/Test/Inc/A.hlsl"] = "#include \"../C.hlsl\"\n";
            fs.Files["Assets/Radial/Test/C.hlsl"] = "#include \"Inc/A.hlsl\"\nfloat c;\n";
            fs.Files["Packages/com.example/B.hlsl"] =
                "#ifndef B_INCLUDED\n#define B_INCLUDED\n#ifdef BAR\n#include \"Sub/D.hlsl\"\n#endif\n#endif\n";
            fs.Files["Packages/com.example/Sub/D.hlsl"] = string.Empty;
            fs.Files["Assets/Radial/Test/Commented.hlsl"] = string.Empty;

            Collected collected = Collect(fs, "Assets/Radial/Test/Root.shader");

            CollectionAssert.AreEquivalent(
                new[]
                {
                    "Assets/Radial/Test/Inc/A.hlsl",
                    "Assets/Radial/Test/C.hlsl",
                    "Packages/com.example/B.hlsl",
                    "Packages/com.example/Sub/D.hlsl",
                },
                collected.Logical, "全ての分岐と、include したファイル自身のフォルダからの相対を辿ります。循環は1回だけ数えます。");
            CollectionAssert.IsEmpty(collected.Engine);
            CollectionAssert.IsEmpty(collected.Unresolved);
        }

        [Test]
        public void Unresolved_RecordedNotFailed()
        {
            var fs = new FakeShaderFileSystem();
            fs.EngineIncludes.Add("UnityCG.cginc");
            fs.Files["Assets/Radial/Test/Root.shader"] =
                "#include \"UnityCG.cginc\"\n" +
                "#if defined(SHADER_API_PSSL)\n#include \"Packages/com.unity.render-pipelines.ps5/PSSL.hlsl\"\n#endif\n" +
                "#include \"Missing.hlsl\"\n" +
                "#include \"UnityCG.cginc\"\n";

            Collected collected = Collect(fs, "Assets/Radial/Test/Root.shader");
            CollectionAssert.AreEqual(new[] { "UnityCG.cginc" }, collected.Engine);
            CollectionAssert.AreEquivalent(
                new[] { "Packages/com.unity.render-pipelines.ps5/PSSL.hlsl", "Missing.hlsl" }, collected.Unresolved);
            CollectionAssert.IsEmpty(collected.Logical);

            // 在るのに読めないファイルは、入力が分からないので失敗です。
            fs.Files["Assets/Radial/Test/Unreadable.hlsl"] = null;
            fs.Files["Assets/Radial/Test/Other.shader"] = "#include \"Unreadable.hlsl\"\n";
            Assert.IsFalse(OmniShaderLabClosureCollector.Collect(fs, "Assets/Radial/Test/Other.shader",
                new List<string>(), new List<string>(), new List<string>(), out string error));
            StringAssert.Contains("Unreadable.hlsl", error);

            Assert.IsFalse(OmniShaderLabClosureCollector.Collect(fs, "Assets/Radial/Test/Absent.shader",
                new List<string>(), new List<string>(), new List<string>(), out error));
        }

        [Test]
        public void Output_SkipsOmniFiles_IncludesSidecars()
        {
            string output = GenerateLit();

            Collected collected = Collect(output);
            string omniPrefix = Omni.OmniProductPaths.Root + "/";
            Assert.IsTrue(collected.Logical.Any(p => p.StartsWith(omniPrefix, StringComparison.Ordinal)),
                "生成物は本体の約束を include するはずです。");
            string[] sidecars = collected.Logical
                .Where(p => p.StartsWith("Assets/Radial/Hlsl/", StringComparison.Ordinal))
                .ToArray();
            CollectionAssert.IsNotEmpty(sidecars, "Lit の生成物は pass file の sidecar を include するはずです。");

            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabOutput(new[] { output }, OutputFormat,
                out OmniFingerprint fp, out string error), error);
            Assert.AreEqual("output", fp.Role);
            string[] files = FileKeys(fp);
            CollectionAssert.Contains(files, output);
            foreach (string sidecar in sidecars)
                CollectionAssert.Contains(files, sidecar);
            CollectionAssert.Contains(files, UnityInputPath);
            Assert.IsFalse(fp.Entries.Any(e => e.Key.StartsWith(OmniLogicalKey.OmniPrefix, StringComparison.Ordinal)),
                "本体のファイルは約束の版だけに入れます。");
            CollectionAssert.Contains(fp.Entries.Where(e => e.Kind == OmniFingerprintEntryKind.Attribute)
                .Select(e => e.Key).ToArray(), "format=" + OutputFormat);

            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabOutput(new[] { output }, OutputFormat + ";next",
                out OmniFingerprint otherFormat, out error), error);
            Assert.AreNotEqual(fp.Value, otherFormat.Value, "出力の形式は出力の指紋に入ります。");
        }

        [Test]
        public void Output_DeterministicAcrossTwoGenerations()
        {
            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabSource(new[] { UrpLitPath }, out OmniFingerprint sourceBefore,
                out string error), error);

            string first = GenerateLit();
            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabOutput(new[] { first }, OutputFormat,
                out OmniFingerprint firstOutput, out error), error);

            OmniSourceFingerprints.ClearCachesForTests();
            string second = GenerateLit();
            Assert.AreEqual(first, second);
            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabOutput(new[] { second }, OutputFormat,
                out OmniFingerprint secondOutput, out error), error);

            Assert.AreEqual(firstOutput.Value, secondOutput.Value, "同じ元と変換器からは同じ出力の指紋になります。");
            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabSource(new[] { UrpLitPath }, out OmniFingerprint sourceAfter,
                out error), error);
            Assert.AreEqual(sourceBefore.Value, sourceAfter.Value, "生成で元の指紋が変わってはいけません。");
        }

        [Test]
        public void Generators_RecordGateVerdicts_WithIndependentFingerprints()
        {
            // 製品の入口（Generate と GenerateSsao）が門を通り、実際の環境（UnityGuaranteeEnvironment）が、元・出力・約束の版を
            // 独立に取った指紋と同じ値で記録することを確かめます。門の配線が外れると、判定が無いまま切替とビルドが進み
            // （ビルドは警告だけ）、保証の段が黙って消えるためです。判定は実際の生成の結果なので、共有 Editor の置き場へ残っても
            // 切替と同じ内容です。保証表の中身に依らないよう、判定の種類は「変換不能でない」ことだけを見ます。
            Assert.IsTrue(OmniConversionRuleRegistry.TryGet(OmniConversionRuleRegistry.UrpRuleId, out OmniConversionRule rule));

            string lit = GenerateLit();
            AssertGateVerdict(UrpLitPath, lit, rule);

            RememberIfAbsent(OmniShaderGenerator.SsaoShaderOutputPath);
            RememberIfAbsent(OmniShaderGenerator.SsaoHlslOutputPath);
            string ssao = OmniShaderGenerator.GenerateSsao();
            Assert.AreEqual(OmniShaderGenerator.SsaoShaderOutputPath, ssao, "SSAO を生成できません。");
            AssertGateVerdict(OmniShaderGenerator.SsaoShaderSourcePath, ssao, rule);
        }

        private static void AssertGateVerdict(string source, string output, OmniConversionRule rule)
        {
            Assert.IsTrue(OmniConversionGuarantee.TryGetVerdict(source, out OmniConversionVerdict verdict),
                "生成の門が判定を記録していません: " + source);
            Assert.IsFalse(verdict.restored, source);
            Assert.AreNotEqual(OmniConversionVerdictKind.Unconvertible, verdict.kind,
                source + ": " + string.Join(",", verdict.reasons) + " " + verdict.detail);
            Assert.AreEqual(OmniRuleMatch.InRange, verdict.match, source);
            Assert.AreEqual(rule.Id, verdict.ruleId, source);
            CollectionAssert.DoesNotContain(verdict.reasons, OmniVerdictReason.FingerprintUnavailable, verdict.detail);

            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabSource(new[] { source }, out OmniFingerprint expectedSource,
                out string error), error);
            Assert.IsTrue(OmniSourceFingerprints.TryShaderLabOutput(new[] { output }, rule.OutputFormat,
                out OmniFingerprint expectedOutput, out error), error);
            Assert.IsTrue(OmniRadialContractVersion.TryCompute(out OmniFingerprint expectedContract, out error), error);
            Assert.AreEqual(expectedSource.Value, verdict.sourceFingerprint, source);
            Assert.AreEqual(expectedOutput.Value, verdict.outputFingerprint, source);
            Assert.AreEqual(expectedContract.Value, verdict.contract, source);
        }

        private string GenerateLit()
        {
            string expected = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(UrpLitPath);
            RememberIfAbsent(expected);
            foreach (string sidecar in RadialPipelineProfile.Universal.PassFileForks.Values)
                RememberIfAbsent(sidecar);

            string generated = OmniShaderGenerator.Generate(UrpLitPath);
            Assert.AreEqual(expected, generated, "URP Lit を生成できません。");
            return generated;
        }

        private void RememberIfAbsent(string assetPath)
        {
            if (!File.Exists(Path.GetFullPath(assetPath)) && !_createdAssets.Contains(assetPath))
                _createdAssets.Add(assetPath);
        }

        private static string[] FileKeys(OmniFingerprint fp)
        {
            return fp.Entries.Where(e => e.Kind == OmniFingerprintEntryKind.File).Select(e => e.Key).ToArray();
        }

        private static Collected Collect(string assetPath)
        {
            var collected = new Collected();
            Assert.IsTrue(OmniShaderLabClosureCollector.Collect(assetPath, collected.Logical, collected.Engine,
                collected.Unresolved, out string error), error);
            return collected;
        }

        private static Collected Collect(IShaderFileSystem fs, string assetPath)
        {
            var collected = new Collected();
            Assert.IsTrue(OmniShaderLabClosureCollector.Collect(fs, assetPath, collected.Logical, collected.Engine,
                collected.Unresolved, out string error), error);
            return collected;
        }

        private sealed class Collected
        {
            public readonly List<string> Logical = new List<string>();
            public readonly List<string> Engine = new List<string>();
            public readonly List<string> Unresolved = new List<string>();
        }

        private sealed class FakeShaderFileSystem : IShaderFileSystem
        {
            public readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> EngineIncludes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public bool Exists(string logicalPath) => logicalPath != null && Files.ContainsKey(logicalPath);

            public string ReadAllText(string logicalPath)
            {
                return logicalPath != null && Files.TryGetValue(logicalPath, out string text) ? text : null;
            }

            public bool IsEngineInclude(string rawIncludePath) =>
                rawIncludePath != null && EngineIncludes.Contains(Path.GetFileName(rawIncludePath));
        }
    }
}
