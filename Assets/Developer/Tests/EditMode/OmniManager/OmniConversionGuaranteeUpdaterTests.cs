using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using Omni.Converter.Guarantees;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 変換保証表の更新器（<see cref="OmniConversionGuaranteeUpdater"/>）の、Editor の状態に依らない判断の契約です。
    /// 撮影・生成・表の書き込みはしません（共有 Editor の追跡資産を書き換えない）。
    /// </summary>
    [TestFixture]
    public sealed class OmniConversionGuaranteeUpdaterTests
    {
        private const string Lit = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
        private const string Unlit = "Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader";
        private const string UnityInput = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl";
        private const string LitOutput = "Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
        private static readonly string HashA = new string('a', 64);
        private static readonly string HashB = new string('b', 64);
        private static readonly string HashC = new string('c', 64);
        private static readonly string HashD = new string('d', 64);
        private static readonly string Contract = new string('e', 64);

        private static OmniStandardUrpShaderVerificationBuilder.GuaranteeModuleScore Score(
            int urp, int identity, int log, float urpLuma, float identityLuma, float logLuma,
            int standardUrp, int standardIdentity, int standardLog, int magenta = 0)
        {
            return new OmniStandardUrpShaderVerificationBuilder.GuaranteeModuleScore
            {
                module = "test",
                urpPixels = urp,
                identityPixels = identity,
                logPixels = log,
                urpMeanLuma = urpLuma,
                identityMeanLuma = identityLuma,
                logMeanLuma = logLuma,
                standardUrpPixels = standardUrp,
                standardIdentityPixels = standardIdentity,
                standardLogPixels = standardLog,
                errorMagentaPixels = magenta,
            };
        }

        private static bool Passes(OmniStandardUrpShaderVerificationBuilder.GuaranteeModuleScore score)
        {
            OmniStandardUrpShaderVerificationBuilder.ScoreForGuarantee(score);
            Assert.AreEqual(score.passed, score.failure == null, "合否と理由がそろっていない: " + score.failure);
            return score.passed;
        }

        [Test]
        public void ModuleScore_Thresholds()
        {
            // 6000.6.0f1 の実測（Modules.json、2026-10-07）の端の Module は合格する（閾値の較正の根拠）。
            Assert.IsTrue(Passes(Score(3931, 3376, 3931, 1f, 1f, 1f, 3931, 3376, 3931)), "12_SpatialMappingWireframe");
            Assert.IsTrue(Passes(Score(4170, 3974, 4170, 0.6315f, 0.5961f, 0.5291f, 4170, 3974, 4170)), "05_SpeedTree7Billboard");
            Assert.IsTrue(Passes(Score(5317, 5240, 5317, 0.05475f, 0.05930f, 0.06469f, 5317, 5240, 5317)), "14_TerrainLitAdd");
            Assert.IsTrue(Passes(Score(3196, 2813, 3358, 0.6199f, 0.6061f, 0.5959f, 3140, 3183, 3208)), "08_ParticlesSimpleLit");
            Assert.IsTrue(Passes(Score(7263, 7742, 7263, 0.6724f, 0.6724f, 0.6724f, 7263, 7742, 7263)), "11_SpatialMappingOcclusion");

            // 背景だけ（どの列も描かれていない）は、比が 1 にそろっても合格にしない。
            Assert.IsFalse(Passes(Score(0, 0, 0, 0f, 0f, 0f, 0, 0, 0)), "背景だけ");
            // Radial と標準のどちらの撮影でも、3列とも前景が要る。
            Assert.IsFalse(Passes(Score(1921, 1842, 199, 0.5f, 0.5f, 0.5f, 1921, 1842, 1921)), "対数の列が 199 画素");
            Assert.IsFalse(Passes(Score(1921, 1842, 1921, 0.5f, 0.5f, 0.5f, 1921, 0, 1921)), "標準の恒等の列が空");
            Assert.IsFalse(Passes(Score(1921, 1842, 1921, 0.5f, 0.5f, 0.5f, 1921, 1842, 1921, magenta: 21)), "マゼンタ 21");
            Assert.IsTrue(Passes(Score(1921, 1842, 1921, 0.5f, 0.5f, 0.5f, 1921, 1842, 1921, magenta: 20)), "マゼンタ 20");

            // 比の範囲の外は落とす（恒等/URP の画素 0.80〜1.25、恒等/URP の明るさ 0.85〜1.15、対数/恒等の明るさ 0.80〜1.25）。
            Assert.IsFalse(Passes(Score(1000, 790, 1000, 0.5f, 0.5f, 0.5f, 1000, 790, 1000)), "恒等/URP の画素 0.79");
            Assert.IsFalse(Passes(Score(1000, 1260, 1000, 0.5f, 0.5f, 0.5f, 1000, 1260, 1000)), "恒等/URP の画素 1.26");
            Assert.IsFalse(Passes(Score(1000, 1000, 1000, 0.5f, 0.42f, 0.42f, 1000, 1000, 1000)), "恒等/URP の明るさ 0.84");
            Assert.IsFalse(Passes(Score(1000, 1000, 1000, 0.5f, 0.58f, 0.58f, 1000, 1000, 1000)), "恒等/URP の明るさ 1.16");
            Assert.IsFalse(Passes(Score(1000, 1000, 1000, 0.5f, 0.5f, 0.39f, 1000, 1000, 1000)), "対数/恒等の明るさ 0.78");
            Assert.IsFalse(Passes(Score(1000, 1000, 1000, 0.5f, 0.5f, 0.63f, 1000, 1000, 1000)), "対数/恒等の明るさ 1.26");
            // 明るさが 0（真っ黒）の列は比が取れないので落とす。
            Assert.IsFalse(Passes(Score(1000, 1000, 1000, 0f, 0.5f, 0.5f, 1000, 1000, 1000)), "URP の列の明るさ 0");
            Assert.IsFalse(Passes(Score(1000, 1000, 1000, 0.5f, float.NaN, 0.5f, 1000, 1000, 1000)), "明るさが NaN");
        }

        [Test]
        public void Merge_ReplacesScoredFamiliesKeepsOthers()
        {
            IReadOnlyDictionary<string, OmniConversionFamily> rules = KnownRules();
            OmniConversionGuaranteeTable current = OmniConversionGuaranteeTable.Create(
                new[]
                {
                    Row(OmniConversionFamily.UrpShaderLab, Lit, OmniConversionRuleRegistry.UrpRuleId, HashA, "20261001-000000"),
                    Row(OmniConversionFamily.Vfx, OmniConversionRuleRegistry.VfxRowItem, OmniConversionRuleRegistry.VfxRuleId,
                        HashB, "20261001-000000"),
                },
                new[]
                {
                    Exclusion(OmniConversionFamily.UrpShaderLab, "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ScreenSpaceAmbientOcclusion.shader",
                        OmniConversionRuleRegistry.UrpRuleId, "20261001-000000"),
                    Exclusion(OmniConversionFamily.Vfx, "UnityEditor.VFX.VFXBasicCubeOutput", OmniConversionRuleRegistry.VfxRuleId,
                        "20261001-000000"),
                },
                new[]
                {
                    File(OmniConversionFamily.UrpShaderLab, UnityInput, HashA),
                    File(OmniConversionFamily.Vfx, "Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl", HashB),
                },
                rules);
            Assert.IsTrue(current.IsValid, current.Error);

            OmniConversionGuaranteeTable merged = OmniConversionGuaranteeUpdater.Merge(current,
                new[] { OmniConversionFamily.UrpShaderLab },
                new[] { Row(OmniConversionFamily.UrpShaderLab, Unlit, OmniConversionRuleRegistry.UrpRuleId, HashC, "20261009-061500") },
                Array.Empty<OmniConversionGuaranteeTable.Exclusion>(),
                new[] { File(OmniConversionFamily.UrpShaderLab, "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl", HashC) },
                rules);
            Assert.IsTrue(merged.IsValid, merged.Error);

            // 採点した系統は丸ごと置き換わる（古い行・除外・files は残らない）。
            CollectionAssert.AreEqual(new[] { Unlit },
                merged.Rows.Where(row => row.Family == OmniConversionFamily.UrpShaderLab).Select(row => row.Item).ToArray());
            Assert.IsFalse(merged.Exclusions.Any(exclusion => exclusion.Family == OmniConversionFamily.UrpShaderLab));
            CollectionAssert.AreEqual(new[] { "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl" },
                merged.Files.Where(file => file.Family == OmniConversionFamily.UrpShaderLab).Select(file => file.Key).ToArray());

            // 採点していない系統は、行・除外・files ともそのまま残る。
            OmniConversionGuaranteeTable.Row vfx = merged.Rows.Single(row => row.Family == OmniConversionFamily.Vfx);
            Assert.AreEqual(HashB, vfx.Source);
            Assert.AreEqual("UnityEditor.VFX.VFXBasicCubeOutput",
                merged.Exclusions.Single(exclusion => exclusion.Family == OmniConversionFamily.Vfx).Item);
            Assert.AreEqual(1, merged.Files.Count(file => file.Family == OmniConversionFamily.Vfx));

            // 採点していない系統の行を混ぜたら、書かせない。
            Assert.IsFalse(OmniConversionGuaranteeUpdater.Merge(current,
                new[] { OmniConversionFamily.UrpShaderLab },
                new[] { Row(OmniConversionFamily.Vfx, OmniConversionRuleRegistry.VfxRowItem, OmniConversionRuleRegistry.VfxRuleId,
                    HashD, "20261009-061500") },
                null, null, rules).IsValid);
            // 今の表が壊れていたら、他の系統を失わないよう書かせない。
            Assert.IsFalse(OmniConversionGuaranteeUpdater.Merge(OmniConversionGuaranteeTable.Invalid("broken"),
                new[] { OmniConversionFamily.UrpShaderLab }, null, null, null, rules).IsValid);
        }

        [Test]
        public void Rows_RefuseInputsThatDifferFromTheBuiltInPackages()
        {
            OmniFingerprint source = Compose("source", "urp-shaderlab",
                new OmniFingerprintEntry(OmniFingerprintEntryKind.File, Lit, HashA),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.File, UnityInput, HashB));
            OmniFingerprint output = Compose("output", "urp-shaderlab",
                new OmniFingerprintEntry(OmniFingerprintEntryKind.File, LitOutput, HashC),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute, "format=test", null));
            var verdict = new OmniConversionVerdict
            {
                kind = OmniConversionVerdictKind.ValidatedOnly,
                family = OmniConversionFamily.UrpShaderLab,
                match = OmniRuleMatch.InRange,
                item = Lit,
                rowItem = Lit,
                ruleId = OmniConversionRuleRegistry.UrpRuleId,
                sourceFingerprint = source.Value,
                outputFingerprint = output.Value,
                contract = Contract,
                unityVersion = OmniConversionGuaranteeUpdater.TargetUnityVersion,
                reasons = new List<OmniVerdictReason> { OmniVerdictReason.SourceNotVerified },
            };
            OmniConversionGuaranteeUpdater.FingerprintProbe probe = (OmniConversionVerdict _, out OmniFingerprint s,
                out OmniFingerprint o, out string e) => { s = source; o = output; e = null; return true; };
            bool Build(out string error) =>
                OmniConversionGuaranteeUpdater.TryBuildRows(OmniConversionFamily.UrpShaderLab,
                    OmniConversionRuleRegistry.UrpRuleId, new[] { verdict }, new[] { Lit }, probe,
                    OmniConversionGuaranteeUpdater.TargetUnityVersion, new[] { "com.unity.render-pipelines.universal@17.6.0" },
                    "20261009-061500", null, out _, out _, out error);

            // 埋め込みで直した universal-config のように、組み込みの原本と違う入力で作った行は、利用者の環境で一致しないので書かない。
            using (OmniConversionGuaranteeUpdater.OverrideBuiltInPackageHashForTests(
                       key => key == Lit ? HashA : key == UnityInput ? HashD : null))
            {
                Assert.IsFalse(Build(out string error));
                StringAssert.Contains(UnityInput, error);
                StringAssert.Contains("built-in", error);
                StringAssert.DoesNotContain(Lit, error);
            }

            // 原本に無いファイルも違う入力として扱い、組み込みでないパッケージ（null）と Assets 側は確かめない。
            using (OmniConversionGuaranteeUpdater.OverrideBuiltInPackageHashForTests(
                       key => key == Lit ? string.Empty : key == UnityInput ? HashB : null))
            {
                Assert.IsFalse(Build(out string error));
                StringAssert.Contains(Lit, error);
            }

            using (OmniConversionGuaranteeUpdater.OverrideBuiltInPackageHashForTests(
                       key => key == Lit ? HashA : key == UnityInput ? HashB : null))
            {
                Assert.IsTrue(Build(out string error), error);
            }

            using (OmniConversionGuaranteeUpdater.OverrideBuiltInPackageHashForTests(_ => null))
            {
                Assert.IsTrue(Build(out string error), error);
            }
        }

        [Test]
        public void Rows_OnlyFromGuardedVerdicts_RejectChangedOutput()
        {
            // この試験は門と出力の判断を見るので、組み込みパッケージの原本との照合は常に一致させる。
            using var builtIn = OmniConversionGuaranteeUpdater.OverrideBuiltInPackageHashForTests(
                key => key == Lit ? HashA : key == UnityInput ? HashB : null);
            OmniFingerprint source = Compose("source", "urp-shaderlab",
                new OmniFingerprintEntry(OmniFingerprintEntryKind.File, Lit, HashA),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.File, UnityInput, HashB));
            OmniFingerprint output = Compose("output", "urp-shaderlab",
                new OmniFingerprintEntry(OmniFingerprintEntryKind.File, LitOutput, HashC),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.File, UnityInput, HashB),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute, "format=test", null));
            OmniFingerprint changedOutput = Compose("output", "urp-shaderlab",
                new OmniFingerprintEntry(OmniFingerprintEntryKind.File, LitOutput, HashD),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.File, UnityInput, HashB),
                new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute, "format=test", null));
            OmniConversionVerdict Verdict() => new OmniConversionVerdict
            {
                kind = OmniConversionVerdictKind.ValidatedOnly,
                family = OmniConversionFamily.UrpShaderLab,
                match = OmniRuleMatch.InRange,
                item = Lit,
                rowItem = Lit,
                ruleId = OmniConversionRuleRegistry.UrpRuleId,
                sourceFingerprint = source.Value,
                outputFingerprint = output.Value,
                contract = Contract,
                unityVersion = OmniConversionGuaranteeUpdater.TargetUnityVersion,
                reasons = new List<OmniVerdictReason> { OmniVerdictReason.SourceNotVerified },
            };
            OmniConversionGuaranteeUpdater.FingerprintProbe unchanged = (OmniConversionVerdict _, out OmniFingerprint s,
                out OmniFingerprint o, out string e) => { s = source; o = output; e = null; return true; };
            OmniConversionGuaranteeUpdater.FingerprintProbe changed = (OmniConversionVerdict _, out OmniFingerprint s,
                out OmniFingerprint o, out string e) => { s = source; o = changedOutput; e = null; return true; };

            bool Build(IReadOnlyList<OmniConversionVerdict> verdicts, OmniConversionGuaranteeUpdater.FingerprintProbe probe,
                out List<OmniConversionGuaranteeTable.Row> rows, out List<OmniConversionGuaranteeTable.FileEntry> files,
                out string error) =>
                OmniConversionGuaranteeUpdater.TryBuildRows(OmniConversionFamily.UrpShaderLab,
                    OmniConversionRuleRegistry.UrpRuleId, verdicts, new[] { Lit }, probe,
                    OmniConversionGuaranteeUpdater.TargetUnityVersion, new[] { "com.unity.render-pipelines.universal@17.6.0" },
                    "20261009-061500", null, out rows, out files, out error);

            // 門の記録から作った行は、記録の指紋をそのまま持つ。表に無い項目の判定は行にしない。
            OmniConversionVerdict other = Verdict();
            other.item = Unlit;
            other.rowItem = Unlit;
            Assert.IsTrue(Build(new[] { Verdict(), other }, unchanged, out var built, out var builtFiles, out string builtError), builtError);
            OmniConversionGuaranteeTable.Row row = built.Single();
            Assert.AreEqual(Lit, row.Item);
            Assert.AreEqual(source.Value, row.Source);
            Assert.AreEqual(output.Value, row.Output);
            Assert.AreEqual(Contract, row.Contract);
            Assert.AreEqual("20261009-061500", row.RunId);
            Assert.AreEqual(OmniConversionGuaranteeUpdater.TargetUnityVersion, row.Unity);
            // files は元と出力の閉包の和で、追跡しない生成物（Assets/Radial）は含めない。
            CollectionAssert.AreEquivalent(new[] { Lit, UnityInput }, builtFiles.Select(file => file.Key).ToArray());

            // 門の記録が無い項目（別の経路で作った物）からは行を作らない。
            Assert.IsFalse(Build(new[] { other }, unchanged, out var none, out _, out _));
            Assert.IsNull(none);

            // SessionState から戻した判定は、この領域で生成して確かめたものではない。
            OmniConversionVerdict restored = Verdict();
            restored.restored = true;
            Assert.IsFalse(Build(new[] { restored }, unchanged, out _, out _, out _));

            // 変換不能、範囲外の版、除外、指紋が取れない判定は行にしない。
            OmniConversionVerdict unconvertible = Verdict();
            unconvertible.kind = OmniConversionVerdictKind.Unconvertible;
            Assert.IsFalse(Build(new[] { unconvertible }, unchanged, out _, out _, out _));
            OmniConversionVerdict newer = Verdict();
            newer.match = OmniRuleMatch.NewerThanLatest;
            newer.reasons.Add(OmniVerdictReason.NewerThanRange);
            Assert.IsFalse(Build(new[] { newer }, unchanged, out _, out _, out _));
            OmniConversionVerdict excluded = Verdict();
            excluded.reasons = new List<OmniVerdictReason> { OmniVerdictReason.Excluded };
            Assert.IsFalse(Build(new[] { excluded }, unchanged, out _, out _, out _));
            OmniConversionVerdict incomplete = Verdict();
            incomplete.contract = null;
            Assert.IsFalse(Build(new[] { incomplete }, unchanged, out _, out _, out _));

            // 生成の後にディスク上の出力が変わっていたら、書かない。
            Assert.IsFalse(Build(new[] { Verdict() }, changed, out var rejected, out _, out string changedError));
            Assert.IsNull(rejected);
            StringAssert.Contains(Lit, changedError);
        }

        [Test]
        public void Refuses_NonTargetUnity()
        {
            string[] clean = Array.Empty<string>();
            Assert.IsFalse(OmniConversionGuaranteeUpdater.TryCheckPreconditions("6000.6.3f1", false, false, clean, 1, out string reason));
            StringAssert.Contains(OmniConversionGuaranteeUpdater.TargetUnityVersion, reason);
            Assert.IsFalse(OmniConversionGuaranteeUpdater.TryCheckPreconditions("6000.7.0b1", false, false, clean, 1, out _));
            Assert.IsFalse(OmniConversionGuaranteeUpdater.TryCheckPreconditions(null, false, false, clean, 1, out _));

            string target = OmniConversionGuaranteeUpdater.TargetUnityVersion;
            Assert.IsTrue(OmniConversionGuaranteeUpdater.TryCheckPreconditions(target, false, false, clean, 1, out reason), reason);
            Assert.IsFalse(OmniConversionGuaranteeUpdater.TryCheckPreconditions(target, true, false, clean, 1, out _), "Play 中");
            Assert.IsFalse(OmniConversionGuaranteeUpdater.TryCheckPreconditions(target, false, true, clean, 1, out _), "コンパイル中");
            Assert.IsFalse(OmniConversionGuaranteeUpdater.TryCheckPreconditions(target, false, false,
                new[] { "Assets/Scenes/Dirty.unity" }, 1, out _), "未保存の Scene");
            Assert.IsFalse(OmniConversionGuaranteeUpdater.TryCheckPreconditions(target, false, false, clean, 2, out _), "Scene が2つ");

            // 系統の指定: VFX は Play Mode をまたぐので、ほかと混ぜない。
            Assert.IsTrue(OmniConversionGuaranteeUpdater.TryParseFamilies(null, out var scopes, out _));
            CollectionAssert.AreEqual(new[] { OmniConversionGuaranteeUpdater.Scope.Urp, OmniConversionGuaranteeUpdater.Scope.Graph }, scopes);
            Assert.IsTrue(OmniConversionGuaranteeUpdater.TryParseFamilies("vfx", out scopes, out _));
            CollectionAssert.AreEqual(new[] { OmniConversionGuaranteeUpdater.Scope.Vfx }, scopes);
            Assert.IsFalse(OmniConversionGuaranteeUpdater.TryParseFamilies("urp,vfx", out _, out _));
            Assert.IsFalse(OmniConversionGuaranteeUpdater.TryParseFamilies("ssao", out _, out _));
        }

        [Test]
        public void RunId_UtcFormat()
        {
            var utc = new DateTime(2026, 10, 9, 6, 15, 0, DateTimeKind.Utc);
            Assert.AreEqual("20261009-061500", OmniConversionGuaranteeUpdater.NewRunId(utc));

            // 現地時刻を渡しても UTC の値になる。
            DateTime local = utc.ToLocalTime();
            Assert.AreEqual(DateTimeKind.Local, local.Kind);
            Assert.AreEqual("20261009-061500", OmniConversionGuaranteeUpdater.NewRunId(local));

            // 書式は文化に依らず、表の検査（^\d{8}-\d{6}$）を通る。
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("ar-SA");
                Assert.AreEqual("20261009-061500", OmniConversionGuaranteeUpdater.NewRunId(utc));
                Thread.CurrentThread.CurrentCulture = new CultureInfo("tr-TR");
                StringAssert.IsMatch(@"^\d{8}-\d{6}$", OmniConversionGuaranteeUpdater.NewRunId(DateTime.UtcNow));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
            Assert.IsTrue(Regex.IsMatch(OmniConversionGuaranteeUpdater.NewRunId(DateTime.UtcNow), @"^\d{8}-\d{6}$"));
        }

        private static IReadOnlyDictionary<string, OmniConversionFamily> KnownRules() =>
            new Dictionary<string, OmniConversionFamily>(StringComparer.Ordinal)
            {
                [OmniConversionRuleRegistry.UrpRuleId] = OmniConversionFamily.UrpShaderLab,
                [OmniConversionRuleRegistry.GraphRuleId] = OmniConversionFamily.UrpShaderGraph,
                [OmniConversionRuleRegistry.VfxRuleId] = OmniConversionFamily.Vfx,
                [OmniConversionRuleRegistry.TmpRuleId] = OmniConversionFamily.Tmp,
            };

        private static OmniConversionGuaranteeTable.Row Row(OmniConversionFamily family, string item, string rule, string source,
            string runId) => new OmniConversionGuaranteeTable.Row
        {
            Family = family,
            Item = item,
            Rule = rule,
            Contract = Contract,
            Source = source,
            Output = HashD,
            Unity = OmniConversionGuaranteeUpdater.TargetUnityVersion,
            RunId = runId,
            Outputs = Array.Empty<string>(),
            Packages = new[] { "com.unity.render-pipelines.universal@17.6.0" },
        };

        private static OmniConversionGuaranteeTable.Exclusion Exclusion(OmniConversionFamily family, string item, string rule,
            string runId) => new OmniConversionGuaranteeTable.Exclusion
        {
            Family = family,
            Item = item,
            Rule = rule,
            Reason = OmniConversionGuaranteeUpdater.NoScorerReason,
            RunId = runId,
        };

        private static OmniConversionGuaranteeTable.FileEntry File(OmniConversionFamily family, string key, string hash) =>
            new OmniConversionGuaranteeTable.FileEntry { Family = family, Key = key, Hash = hash };

        private static OmniFingerprint Compose(string role, string kind, params OmniFingerprintEntry[] entries)
        {
            Assert.IsTrue(OmniFingerprint.TryCompose(role, kind, entries, out OmniFingerprint fingerprint, out string error), error);
            return fingerprint;
        }
    }
}
