using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager.AiConversion;
using Omni.Editor.Manager.Radial;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自作 Shader の機械判定（<see cref="OmniCustomShaderJudge"/>）。トリッキーな URP 自作 Shader の表
    /// （<see cref="CustomShaderFixtureManifest"/>）を表駆動で判定し、期待（合否・最初に失敗する段）と照らします。
    /// Fixture は一時フォルダ <see cref="CustomShaderFixtureManifest.TemporaryFolder"/> へ写して判定し（Generate の出力は
    /// <c>Assets/Radial/User/__OmniAiJudgeTest</c> に出る）、テストの後に両方を消します。
    /// </summary>
    [TestFixture]
    public sealed class OmniCustomShaderJudgeTests
    {
        // Generate の出力先（一時フォルダの写しの出力が出る、Assets/Radial/User の下の対応するフォルダ）。
        private static readonly string s_GeneratedFolder =
            Path.GetDirectoryName(RadialMaterialConverter.GetOmniOutputPath(CustomShaderFixtureManifest.TemporaryFolder + "/x.shader"))
                .Replace("\\", "/");

        private bool _previousIgnoreFailingMessages;

        [SetUp]
        public void SetUp()
        {
            _previousIgnoreFailingMessages = LogAssert.ignoreFailingMessages;
            DeleteTemporary();
            AssetDatabase.CreateFolder("Assets", CustomShaderFixtureManifest.TemporaryFolder.Substring("Assets/".Length));
        }

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = _previousIgnoreFailingMessages;
            DeleteTemporary();
        }

        private static void DeleteTemporary()
        {
            // 生成物（元の include を読む）を先に消す。元の folder を先に消すと、生成物が再取り込みされて
            // include を開けず、Console に Shader error が出る。
            if (AssetDatabase.IsValidFolder(s_GeneratedFolder))
                AssetDatabase.DeleteAsset(s_GeneratedFolder);
            if (AssetDatabase.IsValidFolder(CustomShaderFixtureManifest.TemporaryFolder))
                AssetDatabase.DeleteAsset(CustomShaderFixtureManifest.TemporaryFolder);
        }

        // ── Fixture を一時フォルダへ写す ──

        private static CustomShaderFixtureManifest.Entry EntryOf(string id)
        {
            CustomShaderFixtureManifest.Entry entry = CustomShaderFixtureManifest.All.FirstOrDefault(candidate => candidate.Id == id);
            Assert.That(entry, Is.Not.Null, "表に無い Fixture: " + id);
            return entry;
        }

        private static string FixtureSourcePath(CustomShaderFixtureManifest.Entry entry) =>
            entry.IsReference ? entry.Path : CustomShaderFixtureManifest.FixtureFolder + "/" + entry.Path;

        /// <summary>Fixture を一時フォルダへ写して取り込み、写しのパスを返します。</summary>
        private static string CopyToTemporary(CustomShaderFixtureManifest.Entry entry)
        {
            string sourcePath = FixtureSourcePath(entry);
            Assert.That(File.Exists(Path.GetFullPath(sourcePath)), Is.True, "Fixture が見つかりません: " + sourcePath);
            string destination = CustomShaderFixtureManifest.TemporaryFolder + "/" + Path.GetFileName(sourcePath);
            string text = File.ReadAllText(Path.GetFullPath(sourcePath));
            if (destination.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                // 元の Fixture と同じ Shader 名を並べないため、名前の接頭辞を置き換える。
                text = text.Replace(CustomShaderFixtureManifest.ShaderNamePrefix, CustomShaderFixtureManifest.CopiedShaderNamePrefix);
                if (entry.IsReference)
                    text = Regex.Replace(text, "Shader\\s+\"[^\"]*\"", "Shader \"" + CustomShaderFixtureManifest.CopiedShaderNamePrefix + entry.Id + "\"");
            }

            File.WriteAllText(Path.GetFullPath(destination), text, new UTF8Encoding(false));
            if (entry.UsesIncludes)
            {
                string includesSource = CustomShaderFixtureManifest.FixtureFolder + "/Includes";
                string includesDestination = CustomShaderFixtureManifest.TemporaryFolder + "/Includes";
                if (!AssetDatabase.IsValidFolder(includesDestination))
                    AssetDatabase.CreateFolder(CustomShaderFixtureManifest.TemporaryFolder, "Includes");
                foreach (string file in Directory.GetFiles(Path.GetFullPath(includesSource), "*.hlsl"))
                {
                    string copied = includesDestination + "/" + Path.GetFileName(file);
                    File.Copy(file, Path.GetFullPath(copied), true);
                    AssetDatabase.ImportAsset(copied, ImportAssetOptions.ForceSynchronousImport);
                }
            }

            AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
            return destination;
        }

        private static string Describe(OmniJudgeReport report)
        {
            var text = new StringBuilder();
            text.Append(report.source).Append(" passed=").Append(report.passed).Append(" first=").Append(report.firstFailure);
            foreach (OmniJudgeStage stage in report.stages)
                text.Append("\n  ").Append(stage.id).Append(stage.ok ? " ok " : " FAIL ").Append(stage.detail.Replace("\n", " / "));
            foreach (OmniJudgePass pass in report.passes)
                text.Append("\n  pass ").Append(pass.subShader).Append(' ').Append(pass.pass).Append(' ').Append(pass.lightMode).Append(" -> ").Append(pass.outcome);
            foreach (OmniJudgeSilentHit hit in report.silent)
                text.Append("\n  silent ").Append(hit.file).Append(':').Append(hit.line).Append(' ').Append(hit.pattern).Append(hit.approved ? " (approved)" : string.Empty);
            return text.ToString();
        }

        private static OmniCustomShaderJudge.JudgeOptions Options(ISet<string> approved = null, bool skipCompile = false) =>
            new OmniCustomShaderJudge.JudgeOptions { ApprovedSilentHits = approved, SkipCompile = skipCompile, ShowProgress = false };

        // ── 表と Fixture の整合 ──

        [Test]
        public void Manifest_CoversEveryFixtureFile()
        {
            string folder = Path.GetFullPath(CustomShaderFixtureManifest.FixtureFolder);
            Assert.That(Directory.Exists(folder), Is.True, folder);
            // RadialD24StencilWindowTests の描画の部品です。判定の見本ではないので、表に載せません。
            const string notAJudgeFixture = "D24StencilWindow.shader";
            var onDisk = Directory.GetFiles(folder, "*.shader").Select(Path.GetFileName)
                .Where(name => name != notAJudgeFixture).OrderBy(name => name, StringComparer.Ordinal).ToList();
            var listed = CustomShaderFixtureManifest.All.Where(entry => !entry.IsReference).Select(entry => entry.Path)
                .OrderBy(name => name, StringComparer.Ordinal).ToList();
            Assert.That(listed, Is.EqualTo(onDisk), "Fixture のファイルと表が食い違っています");
            Assert.That(CustomShaderFixtureManifest.All.Select(entry => entry.Id), Is.Unique);
        }

        [Test]
        public void Manifest_EntriesAreInternallyConsistent()
        {
            foreach (CustomShaderFixtureManifest.Entry entry in CustomShaderFixtureManifest.All)
            {
                Assert.That(entry.Passed, Is.EqualTo(entry.FailingStage == null), entry.Id + ": 合格なら失敗する段は無い");
                if (entry.FailingStage != null)
                    Assert.That(entry.FailingStage, Does.Match("^(J[1-6]|G[1-5])$"), entry.Id);
                Assert.That(entry.Route, Does.Match("^[A-I]$"), entry.Id);
                Assert.That(File.Exists(Path.GetFullPath(FixtureSourcePath(entry))), Is.True, entry.Id + ": " + FixtureSourcePath(entry));
            }
        }

        /// <summary>各 Fixture は、先頭に「FIXTURE 識別子」と期待を書いたコメントを持ちます（読む人が表を開かずに目的を分かるように）。</summary>
        [Test]
        public void FixtureFiles_StateTheirExpectationInTheHeader()
        {
            foreach (CustomShaderFixtureManifest.Entry entry in CustomShaderFixtureManifest.All.Where(candidate => !candidate.IsReference))
            {
                string header = string.Join("\n", File.ReadLines(Path.GetFullPath(FixtureSourcePath(entry))).Take(8));
                StringAssert.Contains("// FIXTURE " + entry.Id, header, entry.Id);
                StringAssert.Contains("期待", header, entry.Id);
            }
        }

        public static IEnumerable<string> FixtureIds => CustomShaderFixtureManifest.All.Select(entry => entry.Id);

        // ── 表駆動 ──

        [TestCaseSource(nameof(FixtureIds))]
        public void Judge_MatchesManifest(string id)
        {
            CustomShaderFixtureManifest.Entry entry = EntryOf(id);
            if (entry.Provisional) LogAssert.ignoreFailingMessages = true;
            string path = CopyToTemporary(entry);
            Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom(path), Is.True, "一時フォルダの写しは自作 Shader として扱われる: " + path);

            OmniCustomShaderJudge.JudgeOptions options = Options();
            OmniJudgeReport report = OmniCustomShaderJudge.Judge(path, options);
            string description = Describe(report);
            Assert.That(report, Is.Not.Null);
            Assert.That(report.source, Is.EqualTo(path));
            Assert.That(report.stages, Is.Not.Empty, description);
            Assert.That(options.Cancelled, Is.False);

            if (entry.Provisional)
            {
                // 実測前の暫定の期待: 例外なく終わることだけを確かめ、実測値を出す（確定して表へ書く）。
                TestContext.WriteLine("[暫定] " + entry.Id + " 期待 passed=" + entry.Passed + " stage=" + entry.FailingStage + " / 実測:\n" + description);
                return;
            }

            bool graph = path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase);
            Assert.That(report.passed, Is.EqualTo(entry.Passed), description);
            if (entry.Passed)
            {
                Assert.That(report.firstFailure, Is.Null, description);
                string[] expectedStages = graph ? new[] { "G1", "G2", "G3", "G4", "G5" } : new[] { "J1", "J2", "J3", "J4", "J5", "J6" };
                Assert.That(report.stages.Select(stage => stage.id), Is.EqualTo(expectedStages), description);
                Assert.That(report.outputFingerprint, Is.Not.Empty, "合格したら生成物の指紋がある: " + description);
                Assert.That(report.compile, Is.Empty, description);
                Assert.That(report.stages.All(stage => stage.ok), Is.True, description);
            }
            else
            {
                Assert.That(report.firstFailure, Does.StartWith(entry.FailingStage + ":"), description);
                // 生成の前に失敗したら、生成物は書かない（ShaderLab の J1〜J3。Graph は G2 で生成してから G3 以降を見る）。
                if (!graph && string.CompareOrdinal(entry.FailingStage, "J4") < 0)
                {
                    Assert.That(File.Exists(Path.GetFullPath(RadialMaterialConverter.GetOmniOutputPath(path))), Is.False,
                        "J1〜J3 で失敗した元の生成物を書いてはいけません: " + description);
                }
            }

            Assert.That(report.sourceFingerprint, Is.Not.Empty, "元の指紋は常に求める: " + description);
            Assert.That(report.kind, Is.EqualTo(graph ? OmniJudgeReport.KindGraph : OmniJudgeReport.KindShaderLab));
            Assert.That(report.schema, Is.EqualTo(OmniJudgeReport.SchemaId));
        }

        /// <summary>J3 の誤検出は、検出箇所の指紋を承認すれば全段合格になります。</summary>
        [Test]
        public void Judge_ApprovingTheDetection_PassesAllStages()
        {
            CustomShaderFixtureManifest.Entry entry = EntryOf("J_FragmentOnlyViewProj");
            Assert.That(entry.PassesWhenApproved, Is.True);
            string path = CopyToTemporary(entry);

            OmniJudgeReport first = OmniCustomShaderJudge.Judge(path, Options());
            Assert.That(first.passed, Is.False, Describe(first));
            Assert.That(first.silent.Count, Is.EqualTo(1), Describe(first));
            Assert.That(first.silent[0].approved, Is.False);
            Assert.That(first.silent[0].pattern, Is.EqualTo(OmniSilentWarpScanner.PatternMulVp));

            var approved = new HashSet<string>(first.silent.Select(hit => hit.fingerprint));
            OmniJudgeReport second = OmniCustomShaderJudge.Judge(path, Options(approved));
            Assert.That(second.passed, Is.True, Describe(second));
            Assert.That(second.silent.Count, Is.EqualTo(1));
            Assert.That(second.silent[0].approved, Is.True, "承認済みとして残す（消さない）");
            Assert.That(second.stages.Select(stage => stage.id), Is.EqualTo(new[] { "J1", "J2", "J3", "J4", "J5", "J6" }));

            // 無関係な指紋の承認では通らない。
            OmniJudgeReport unrelated = OmniCustomShaderJudge.Judge(path, Options(new HashSet<string> { "not-this-hit" }));
            Assert.That(unrelated.passed, Is.False);
        }

        /// <summary>承認は表（OmniCustomShaderConversionConfirmations）から読んだ集合でも同じに働きます。</summary>
        [Test]
        public void JudgeOptions_FromConfirmations_ReturnsNullApprovalsWhenNothingIsApproved()
        {
            CustomShaderFixtureManifest.Entry entry = EntryOf("J_FragmentOnlyViewProj");
            string path = CopyToTemporary(entry);
            OmniCustomShaderJudge.JudgeOptions options = OmniCustomShaderJudge.JudgeOptions.FromConfirmations(path);
            Assert.That(options.ApprovedSilentHits, Is.Null);
            Assert.That(options.SkipCompile, Is.False);
        }

        // ── PreJudge ──

        [Test]
        public void PreJudge_HasNoSideEffectsAndOnlyRunsTheCheapStages()
        {
            string good = CopyToTemporary(EntryOf("A_CleanUnlit"));
            OmniJudgeReport report = OmniCustomShaderJudge.PreJudge(good, Options());
            Assert.That(report.passed, Is.True, Describe(report));
            Assert.That(report.stages.Select(stage => stage.id), Is.EqualTo(new[] { "J1", "J2", "J3" }));
            Assert.That(report.outputFingerprint, Is.Null, "先行判定は生成しないので出力の指紋は無い");
            Assert.That(report.sourceFingerprint, Is.Not.Empty);
            Assert.That(File.Exists(Path.GetFullPath(RadialMaterialConverter.GetOmniOutputPath(good))), Is.False, "生成物を書いてはいけません");
            Assert.That(report.passes.Count, Is.EqualTo(2), "Forward と ShadowCaster");

            string bad = CopyToTemporary(EntryOf("B_ManualClipMulVp"));
            OmniJudgeReport failing = OmniCustomShaderJudge.PreJudge(bad, Options());
            Assert.That(failing.passed, Is.False);
            Assert.That(failing.firstFailure, Does.StartWith("J2:"), Describe(failing));
            Assert.That(failing.stages.Select(stage => stage.id), Is.EqualTo(new[] { "J1", "J2", "J3" }), "J1 が通れば J2 と J3 は両方報告する");
        }

        // ── Judge の個別の確認 ──

        [Test]
        public void Judge_SkipCompile_MarksTheStageAsUnchecked()
        {
            string path = CopyToTemporary(EntryOf("A_CleanUnlit"));
            OmniJudgeReport report = OmniCustomShaderJudge.Judge(path, Options(skipCompile: true));
            Assert.That(report.stages.Select(stage => stage.id), Is.EqualTo(new[] { "J1", "J2", "J3", "J4", "J5", "J6" }), Describe(report));
            OmniJudgeStage compile = report.stages.Single(stage => stage.id == "J6");
            Assert.That(compile.ok, Is.True);
            StringAssert.Contains("未検査", compile.detail);
            Assert.That(report.compile, Is.Empty);
        }

        /// <summary>コンパイル検査を中断すると、合否不明として返す（Cancelled が真、J6 は失敗の段、合格にはならない）。</summary>
        [Test]
        public void Judge_CancelledDuringCompile_ReportsCancellation()
        {
            string path = CopyToTemporary(EntryOf("A_CleanUnlit"));
            OmniCustomShaderJudge.JudgeOptions options = Options();
            options.IsCancelled = () => true;
            OmniJudgeReport report = OmniCustomShaderJudge.Judge(path, options);
            Assert.That(options.Cancelled, Is.True, Describe(report));
            Assert.That(report.passed, Is.False, Describe(report));
            Assert.That(report.firstFailure, Does.StartWith("J6:"), Describe(report));
            StringAssert.Contains("中断", report.stages.Single(stage => stage.id == "J6").detail);

            // 次の判定では Cancelled が戻る。
            options.IsCancelled = null;
            OmniCustomShaderJudge.Judge(path, options);
            Assert.That(options.Cancelled, Is.False);
        }

        /// <summary>
        /// Boat Attack の Blocker.shader の形: RenderPipeline タグの値が "Universal"（正しくは "UniversalPipeline"）。
        /// URP 用と見なされず判定から外れるので、失敗の説明がタグの値と正しい綴りを言わなければ、AI も利用者も原因に辿り着けない。
        /// </summary>
        [Test]
        public void Judge_WrongPipelineTag_ExplainsTheTagValueAndTheRightSpelling()
        {
            CustomShaderFixtureManifest.Entry entry = EntryOf("U_WrongPipelineTag");
            string path = CopyToTemporary(entry);
            OmniJudgeReport report = OmniCustomShaderJudge.Judge(path, Options(skipCompile: true));
            string description = Describe(report);

            Assert.That(report.passed, Is.False, description);
            OmniJudgeStage j2 = report.stages.First(stage => stage.id == "J2");
            Assert.That(j2.ok, Is.False, description);
            Assert.That(j2.detail, Does.Contain("\"Universal\""), "the wrong value is quoted: " + j2.detail);
            Assert.That(j2.detail, Does.Contain("UniversalPipeline"), "the right spelling is named: " + j2.detail);
            Assert.That(report.passes.Any(pass => pass.outcome == "IgnoredFallbackSubShader" && pass.detail.Contains("UniversalPipeline")), Is.True,
                "the ignored pass explains why it was ignored: " + description);
        }

        [Test]
        public void Judge_Fingerprints_FollowTheSourceAndTheOutput()
        {
            string path = CopyToTemporary(EntryOf("A_CleanUnlit"));
            Assert.That(OmniCustomShaderJudge.TryComputeOutputFingerprint(path, out _), Is.False, "生成前は出力の指紋が無い");
            Assert.That(OmniCustomShaderJudge.TryComputeSourceFingerprint(path, out string source), Is.True);
            Assert.That(source, Is.Not.Empty);

            OmniJudgeReport report = OmniCustomShaderJudge.Judge(path, Options(skipCompile: true));
            Assert.That(report.passed, Is.True, Describe(report));
            Assert.That(report.sourceFingerprint, Is.EqualTo(source));
            Assert.That(OmniCustomShaderJudge.TryComputeOutputFingerprint(path, out string output), Is.True);
            Assert.That(report.outputFingerprint, Is.EqualTo(output));
            StringAssert.Contains("+", output, "生成物の指紋に Radial の約束の版を足している");

            // 元を編集すると元の指紋が変わる（出力の指紋は再生成するまで変わらない）。
            string full = Path.GetFullPath(path);
            File.AppendAllText(full, "\n// edited\n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            Assert.That(OmniCustomShaderJudge.TryComputeSourceFingerprint(path, out string edited), Is.True);
            Assert.That(edited, Is.Not.EqualTo(source));
            Assert.That(OmniCustomShaderJudge.TryComputeOutputFingerprint(path, out string stillOld), Is.True);
            Assert.That(stillOld, Is.EqualTo(output));
        }

        [Test]
        public void Judge_MissingSource_FailsAtTheFirstStage()
        {
            OmniJudgeReport report = OmniCustomShaderJudge.Judge(CustomShaderFixtureManifest.TemporaryFolder + "/DoesNotExist.shader", Options());
            Assert.That(report.passed, Is.False);
            Assert.That(report.firstFailure, Does.StartWith("J1:"));
            Assert.That(report.stages.Count, Is.EqualTo(1));
        }

        // ── EvaluatePasses（J2）──

        private const string CoreInclude = "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"";

        // 手書き inline Pass の深度の書き換え（HlslInlineDepthRewrite）が受け付ける形です。
        // 書き換えられない形は UnsupportedInlineDepthUnverified で J2 が失敗します（EvaluatePasses で確かめる）。
        private const string VertexBody =
            CoreInclude + "\nstruct A { float4 positionOS : POSITION; };\nstruct V { float4 positionCS : SV_POSITION; };\n" +
            "V Vert(A i) { V o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); return o; }\nhalf4 Frag(V i) : SV_Target { return 1; }";

        private static string Pass(string lightMode, string body = VertexBody) =>
            "Pass { Name \"" + lightMode + "\" Tags { \"LightMode\" = \"" + lightMode + "\" }\nHLSLPROGRAM\n#pragma vertex Vert\n#pragma fragment Frag\n" + body + "\nENDHLSL }\n";

        private static OmniJudgeReport EvaluateJ2(string shaderText)
        {
            OmniShaderPatcher.PatchResult patched = OmniShaderGenerator.PatchText(shaderText, "Assets/Judge/Inline.shader");
            var report = new OmniJudgeReport();
            OmniCustomShaderJudge.EvaluatePasses(shaderText, VersionedShaderConverter.ToContract(patched), report);
            return report;
        }

        [Test]
        public void EvaluatePasses()
        {
            string tag = "Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n";
            {
                // Forward と ShadowCaster: ShadowCaster は対象外、Forward は注入できて合格
                OmniJudgeReport report = EvaluateJ2("Shader \"J/Inline\" { SubShader { " + tag + Pass("UniversalForward") + Pass("ShadowCaster") + "} }");
                Assert.That(report.stages.Single().ok, Is.True, Describe(report));
                Assert.That(report.passes.Select(pass => pass.outcome), Is.EqualTo(new[] { "Injected", "SkippedByLightMode" }));
            }
            {
                // 頂点で位置を変えてから clip にする形: 頂点は注入できても深度を書き換えられないので失敗（fail closed）
                string scaled = VertexBody.Replace("TransformObjectToHClip(i.positionOS.xyz)", "TransformObjectToHClip(i.positionOS.xyz * 2)");
                OmniJudgeReport report = EvaluateJ2("Shader \"J/Inline\" { SubShader { " + tag + Pass("UniversalForward", scaled) + "} }");
                Assert.That(report.stages.Single().ok, Is.False, Describe(report));
                Assert.That(report.passes.Select(pass => pass.outcome), Does.Contain("UnsupportedInlineDepthUnverified"), Describe(report));
                StringAssert.Contains("UnsupportedInlineDepthUnverified", report.stages.Single().detail);
            }
            {
                // ShadowCaster と Meta だけ: 注入した Pass が無いので失敗
                OmniJudgeReport report = EvaluateJ2("Shader \"J/Inline\" { SubShader { " + tag + Pass("ShadowCaster") + Pass("Meta") + "} }");
                Assert.That(report.stages.Single().ok, Is.False, Describe(report));
                StringAssert.Contains("1つもありません", report.stages.Single().detail);
            }
            {
                // 乗っ取る呼び出しが無い Pass: 失敗（注目すべき結果）
                string manual = CoreInclude + "\nstruct A { float4 positionOS : POSITION; };\nstruct V { float4 positionCS : SV_POSITION; };\n" +
                                "V Vert(A i) { V o; o.positionCS = mul(UNITY_MATRIX_VP, mul(UNITY_MATRIX_M, i.positionOS)); return o; }\nhalf4 Frag(V i) : SV_Target { return 1; }";
                OmniJudgeReport report = EvaluateJ2("Shader \"J/Inline\" { SubShader { " + tag + Pass("UniversalForward", manual) + "} }");
                Assert.That(report.stages.Single().ok, Is.False, Describe(report));
                Assert.That(report.passes.Single().outcome, Is.EqualTo("UnsupportedNoHookCallSite"));
            }
            {
                // UsePass は到達できない参照: 失敗
                OmniJudgeReport report = EvaluateJ2("Shader \"J/Inline\" { SubShader { " + tag + Pass("UniversalForward") + "UsePass \"Universal Render Pipeline/Lit/SHADOWCASTER\"\n} }");
                Assert.That(report.stages.Single().ok, Is.False, Describe(report));
                StringAssert.Contains("UsePass", report.stages.Single().detail);
            }
            {
                // URP の SubShader の後ろの Built-in 予備は判定から外す
                string fallback = "SubShader { Pass { CGPROGRAM\n#pragma vertex v\n#pragma fragment f\n#include \"UnityCG.cginc\"\n" +
                                  "float4 v(float4 p : POSITION) : SV_POSITION { return UnityObjectToClipPos(p); }\nfloat4 f() : SV_Target { return 1; }\nENDCG }\n}";
                OmniJudgeReport report = EvaluateJ2("Shader \"J/Inline\" { SubShader { " + tag + Pass("UniversalForward") + "}\n" + fallback + " }");
                Assert.That(report.stages.Single().ok, Is.True, Describe(report));
                Assert.That(report.passes.Select(pass => pass.outcome), Is.EqualTo(new[] { "Injected", OmniCustomShaderJudge.OutcomeIgnoredFallback }));
            }
            {
                // 全面的に注入済み（SkippedAlreadyInjected）だけでは「注入した Pass」が無いので失敗する（設計: Injected が1つ以上）
                // ここでは SkippedAlreadyInjected が失敗の原因にならない（problems に Outcome を積まない）ことを確かめる。
                string injectedPath = Omni.OmniProductPaths.Combine("Runtime/Sharders/RadialVertexInject.hlsl");
                string already = CoreInclude + "\n#include \"" + injectedPath + "\"\nstruct A { float4 positionOS : POSITION; };\nstruct V { float4 positionCS : SV_POSITION; };\n" +
                                 "V Vert(A i) { V o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); return o; }\nhalf4 Frag(V i) : SV_Target { return 1; }";
                OmniJudgeReport report = EvaluateJ2("Shader \"J/Inline\" { SubShader { " + tag + Pass("UniversalForward", already) + Pass("UniversalForward", VertexBody) + "} }");
                Assert.That(report.passes.Select(pass => pass.outcome), Is.EqualTo(new[] { "SkippedAlreadyInjected", "Injected" }), Describe(report));
                Assert.That(report.stages.Single().ok, Is.True, Describe(report));
            }
        }

        // ── IsUserOwnedCustom ──

        [Test]
        public void IsUserOwnedCustom_NativeRadialShaderIsNotOwnedCustom()
        {
            // 変換契約を自前で宣言したShaderはOmniが変換も検証もしないため、AI変換の判定（J2）へ載せない。
            const string nativePath = "Assets/SharedAssets/Shaders/HLSL/StencilOnly.shader";
            Shader native = AssetDatabase.LoadAssetAtPath<Shader>(nativePath);
            Assume.That(native, Is.Not.Null, nativePath + " が無い");
            Assume.That(Omni.RadialMaterialContract.DeclaresRadialTransform(native), Is.True);

            Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom(nativePath), Is.False);
        }

        [Test]
        public void IsUserOwnedCustom()
        {
            {
                // 自作（Assets の下）
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom("Assets/MyGame/Shaders/Water.shader"), Is.True);
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom("Assets\\MyGame\\Shaders\\Water.shadergraph"), Is.True, "区切りは正規化する");
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom(CustomShaderFixtureManifest.FixtureFolder + "/A_CleanUnlit.shader"), Is.True);
            }
            {
                // 対象外: 標準 URP、生成物、Omni 本体、Shader でないもの
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom("Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader"), Is.False);
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom("Assets/Radial/User/MyGame/Shaders/Water.shader"), Is.False);
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom(Omni.OmniProductPaths.Combine("Runtime/Sharders/RadialTerrainGrass.shader")), Is.False);
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom("Assets/MyGame/Materials/Water.mat"), Is.False);
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom("Assets/MyGame/Shaders/Part.shadersubgraph"), Is.False);
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom("Assets/MyGame/Shaders/Include.hlsl"), Is.False);
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom(string.Empty), Is.False);
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom(null), Is.False);
                Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom("Library/PackageCache/x/Y.shader"), Is.False);
            }
            {
                // 同梱カタログの対（標準 URP の Shader）は、どれも対象外
                foreach (string catalogSource in OmniShaderCatalogResolver.SourcePaths)
                    Assert.That(OmniCustomShaderJudge.IsUserOwnedCustom(catalogSource), Is.False, catalogSource);
            }
        }

        // ── G5（カメラ位置の直接の読み取り）──

        [Test]
        public void FindCameraReads()
        {
            {
                Assert.That(OmniCustomShaderJudge.FindCameraReads("float3 d = _WorldSpaceCameraPos - p;"), Is.EqualTo(new[] { "_WorldSpaceCameraPos" }));
                Assert.That(OmniCustomShaderJudge.FindCameraReads("float3 v = GetWorldSpaceNormalizeViewDir(p); float3 w = GetWorldSpaceViewDir(p);"),
                    Is.EquivalentTo(new[] { "GetWorldSpaceNormalizeViewDir", "GetWorldSpaceViewDir" }));
            }
            {
                // コメントと文字列は飛ばす／重複は1回
                Assert.That(OmniCustomShaderJudge.FindCameraReads("// _WorldSpaceCameraPos\n/* GetCameraPositionWS() */\nint x;"), Is.Empty);
                Assert.That(OmniCustomShaderJudge.FindCameraReads("a = _WorldSpaceCameraPos; b = _WorldSpaceCameraPos;"), Has.Count.EqualTo(1));
            }
            {
                // 空・無関係
                Assert.That(OmniCustomShaderJudge.FindCameraReads(null), Is.Empty);
                Assert.That(OmniCustomShaderJudge.FindCameraReads("float x = _Time.y;"), Is.Empty);
            }
        }
    }
}
