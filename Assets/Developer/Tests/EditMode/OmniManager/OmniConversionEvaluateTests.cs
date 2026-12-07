using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;
using Omni.Converter.Guarantees;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 判定の純関数（<see cref="OmniConversionGuarantee.Evaluate"/>）が、保証表と指紋から
    /// 保証済み／検査のみ合格／変換不能を決めることを確かめます。保証済みは、全てが一致したときだけです。
    /// </summary>
    [TestFixture]
    public sealed class OmniConversionEvaluateTests
    {
        private static readonly string LitPath = OmniStandardUrpSources.GetSourcePath("Shaders/Lit.shader");
        private const string UnityInputKey = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl";
        private const string CoreKey = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl";
        private const string GeneratedKey = "Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
        private const string ExcludedVfxOutput = "UnityEditor.VFX.VFXBasicCubeOutput";

        [Test]
        public void Match_Guaranteed()
        {
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { UrpRow(Source().Value, Output().Value, Contract().Value) });

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(UrpInput(), table);

            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.Guaranteed), string.Join(",", verdict.reasons));
            Assert.That(verdict.reasons, Is.Empty);
            Assert.That(verdict.verifiedUnity, Is.EqualTo(OmniConversionTestData.VerifiedUnity));
            Assert.That(verdict.runId, Is.EqualTo(OmniConversionTestData.RunId));
            Assert.That(verdict.ruleId, Is.EqualTo(OmniConversionRuleRegistry.UrpRuleId));
            Assert.That(verdict.sourceFingerprint, Is.EqualTo(Source().Value));
        }

        [Test]
        public void SourceMismatch_ValidatedOnly_ListsFiles()
        {
            // 表は別の元（UnityInput.hlsl の中身が違う）で検証した。Core.hlsl は同じ、元にだけある新しいファイルもある。
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { UrpRow(OmniConversionTestData.Hex('9'), Output().Value, Contract().Value) },
                files: new[]
                {
                    OmniConversionTestData.File(OmniConversionFamily.UrpShaderLab, UnityInputKey, '8'),
                    OmniConversionTestData.File(OmniConversionFamily.UrpShaderLab, CoreKey, '2'),
                });

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(UrpInput(), table);

            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.SourceNotVerified }));
            Assert.That(verdict.differingFiles, Does.Contain("changed:" + UnityInputKey));
            Assert.That(verdict.differingFiles, Does.Contain("new:" + LitPath));
            Assert.That(verdict.differingFiles, Has.None.Contains(CoreKey), "同じ hash のファイルは違うファイルではありません。");
            Assert.That(verdict.differingFiles, Has.None.Contains("Assets/Radial/"),
                "生成物は環境ごとに違うので、違うファイルの一覧に出しません。");
        }

        [Test]
        public void OutputMismatch_ValidatedOnly()
        {
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { UrpRow(Source().Value, OmniConversionTestData.Hex('7'), Contract().Value) });

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(UrpInput(), table);

            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.OutputMismatch }));
            Assert.That(verdict.runId, Is.EqualTo(OmniConversionTestData.RunId));
        }

        [Test]
        public void ContractChanged_ValidatedOnly()
        {
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { UrpRow(Source().Value, Output().Value, OmniConversionTestData.Hex('6')) });

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(UrpInput(), table);

            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.ContractChanged }));
        }

        [Test]
        public void NewerThanRange_CapsValidatedOnly()
        {
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { UrpRow(Source().Value, Output().Value, Contract().Value) });
            var selection = new OmniRuleSelection(UrpRule(), OmniRuleMatch.NewerThanLatest, "17.8.0");

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(UrpInput(selection), table);

            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly),
                "範囲より新しい版は、指紋が全て一致しても保証済みにしません（決定15）。");
            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.NewerThanRange }));
        }

        [Test]
        public void InvalidTable_NeverGuaranteed()
        {
            {
                //壊れた表
                OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(
                    UrpInput(), OmniConversionGuaranteeTable.Invalid("broken for test"));
                Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
                Assert.That(verdict.reasons, Does.Contain(OmniVerdictReason.TableUnavailable));
                Assert.That(verdict.detail, Does.Contain("broken for test"));
            }
            {
                //表が無い
                OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(UrpInput(), null);
                Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
                Assert.That(verdict.reasons, Does.Contain(OmniVerdictReason.TableUnavailable));
            }
            {
                //指紋が取れない
                OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                    new[] { UrpRow(Source().Value, Output().Value, Contract().Value) });
                var input = new OmniEvaluationInput(UrpItem(), Selection(), true, null,
                    Source(), null, Contract(), "output: unreadable", false, false, null);
                OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(input, table);
                Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
                Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.FingerprintUnavailable }));
                Assert.That(verdict.detail, Does.Contain("unreadable"));
            }
        }

        [Test]
        public void Excluded_ValidatedOnly()
        {
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { UrpRow(Source().Value, Output().Value, Contract().Value) },
                new[] { OmniConversionTestData.Exclusion(OmniConversionFamily.UrpShaderLab, LitPath,
                    OmniConversionRuleRegistry.UrpRuleId, "scorer is not ready") });

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(UrpInput(), table);

            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.Excluded }));
            Assert.That(verdict.detail, Does.Contain("scorer is not ready"));
        }

        /// <summary>
        /// 除外の項目には表の行もファイルの記録も無い（更新器が除外にした項目は行を持たない）。そのとき「検査のみ合格」の理由は
        /// 除外だけで、「未検証」や全ファイルが new: の差分は付かない（付けると、標準の構成でも「入力が違います」と読める警告が消えない）。
        /// </summary>
        [Test]
        public void Excluded_WithoutARow_OnlyExcluded_NoDifferingFiles()
        {
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new OmniConversionGuaranteeTable.Row[0],
                new[] { OmniConversionTestData.Exclusion(OmniConversionFamily.UrpShaderLab, LitPath,
                    OmniConversionRuleRegistry.UrpRuleId, "scorer is not ready") });

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(UrpInput(), table);

            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.Excluded }));
            Assert.That(verdict.differingFiles, Is.Empty);
            Assert.That(OmniConversionReport.IsExcludedOnly(verdict), Is.True);
        }

        [Test]
        public void ConversionFailed_UnconvertibleEvenIfFingerprintsMatch()
        {
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { UrpRow(Source().Value, Output().Value, Contract().Value) });
            var input = new OmniEvaluationInput(UrpItem(), Selection(), false, "anchor missed",
                Source(), Output(), Contract(), null, false, false, null);

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(input, table);

            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.Unconvertible),
                "アンカーが1つでも外れた変換は、古い指紋が一致していても成功に混ぜません。");
            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.ConversionFailed }));
            Assert.That(verdict.detail, Is.EqualTo("anchor missed"));
        }

        [Test]
        public void ConversionFailed_NewerThanLatest_DetailNamesInstalledVersionAndRange()
        {
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { UrpRow(Source().Value, Output().Value, Contract().Value) });
            var selection = new OmniRuleSelection(UrpRule(), OmniRuleMatch.NewerThanLatest, "17.7.0");
            var input = new OmniEvaluationInput(UrpItem(), selection, false, "anchor missed",
                Source(), Output(), Contract(), null, false, false, null);

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(input, table);

            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.ConversionFailed }));
            Assert.That(verdict.detail, Does.StartWith("anchor missed"), "元の失敗理由は残します。");
            Assert.That(verdict.detail, Does.Contain("17.7.0").And.Contain(OmniConversionRuleRegistry.UrpRuleId),
                "範囲より新しい版で失敗したら、版が原因かもしれないことを詳細に書きます。");
        }

        [Test]
        public void RetiredOnly_Unconvertible()
        {
            var retired = new OmniConversionRule("Tmp.TestRetired", OmniConversionFamily.Tmp, "com.unity.ugui", "2.5.0", "2.6.0",
                true, "graph-injector/1", OmniTemplateSets.ShaderGraph17_6, null, null);
            var item = new OmniConversionItem("Assets/TextMesh Pro/Shaders/TMP_SDF-URP Lit.shadergraph", "TMP_SDF-URP Lit",
                OmniConversionFamily.Tmp, null, retired.Id);
            var input = new OmniEvaluationInput(item, new OmniRuleSelection(retired, OmniRuleMatch.RetiredOnly, "2.6.0"),
                false, "retired", null, null, null, null, false, false, null);

            OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(input, OmniConversionTestData.Table(null));

            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.Unconvertible));
            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.RetiredRuleOnly }));
            Assert.That(verdict.family, Is.EqualTo(OmniConversionFamily.Tmp));
        }

        [Test]
        public void Vfx_ExcludedOrUnknownOutput_ValidatedOnly()
        {
            const string planar = "UnityEditor.VFX.VFXPlanarPrimitiveOutput";
            const string decal = "UnityEditor.VFX.URP.VFXDecalURPOutput";
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { VfxRow(new[] { planar, decal }) },
                new[] { OmniConversionTestData.Exclusion(OmniConversionFamily.Vfx, ExcludedVfxOutput,
                    OmniConversionRuleRegistry.VfxRuleId, "Unity known issue") });
            {
                //検証した出力だけを使う資産は保証済み（対照）
                OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(VfxInput(true, true, planar), table);
                Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.Guaranteed), string.Join(",", verdict.reasons));
            }
            {
                //除外した出力を使う資産
                OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(
                    VfxInput(true, true, planar, ExcludedVfxOutput), table);
                Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
                Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.Excluded }));
            }
            {
                //検証していない出力を使う資産
                OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(
                    VfxInput(true, true, decal, "UnityEditor.VFX.VFXQuadStripOutput"), table);
                Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly));
                Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.VfxOutputNotVerified }));
                Assert.That(verdict.detail, Does.Contain("VFXQuadStripOutput"));
            }
        }

        [Test]
        public void Vfx_NotPatched_Unconvertible()
        {
            OmniConversionGuaranteeTable table = OmniConversionTestData.Table(
                new[] { VfxRow(new[] { "UnityEditor.VFX.VFXPlanarPrimitiveOutput" }) });
            {
                //描画シェーダーにパッチが無い
                OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(
                    VfxInput(true, false, "UnityEditor.VFX.VFXPlanarPrimitiveOutput"), table);
                Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.Unconvertible));
                Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.NotPatched }));
            }
            {
                //取り込みのフックが無い
                OmniConversionVerdict verdict = OmniConversionGuarantee.Evaluate(
                    VfxInput(false, true, "UnityEditor.VFX.VFXPlanarPrimitiveOutput"), table);
                Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.Unconvertible));
                Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.HookUnavailable }));
            }
        }

        // ── 入力 ─────────────────────────────────────────

        private static OmniConversionRule UrpRule()
        {
            Assert.That(OmniConversionRuleRegistry.TryGet(OmniConversionRuleRegistry.UrpRuleId, out OmniConversionRule rule), Is.True);
            return rule;
        }

        private static OmniRuleSelection Selection() => new OmniRuleSelection(UrpRule(), OmniRuleMatch.InRange, "17.6.0");

        private static OmniConversionItem UrpItem() =>
            new OmniConversionItem(LitPath, LitPath, OmniConversionFamily.UrpShaderLab, new[] { LitPath }, null);

        private static OmniFingerprint Source() => OmniConversionTestData.Compose("source", "urp-shaderlab",
            OmniConversionTestData.F(LitPath, '1'),
            OmniConversionTestData.F(UnityInputKey, '3'),
            OmniConversionTestData.F(CoreKey, '2'));

        private static OmniFingerprint Output() => OmniConversionTestData.Compose("output", "urp-shaderlab",
            OmniConversionTestData.F(GeneratedKey, '4'),
            OmniConversionTestData.F(UnityInputKey, '3'),
            OmniConversionTestData.A("format=urp-shaderlab/1"));

        private static OmniFingerprint Contract() => OmniConversionTestData.Compose("contract", "omni-sharders",
            OmniConversionTestData.F("omni:Runtime/Sharders/RadialWarp.hlsl", '5'),
            OmniConversionTestData.A("epoch=1"));

        private static OmniEvaluationInput UrpInput() => UrpInput(Selection());

        private static OmniEvaluationInput UrpInput(OmniRuleSelection selection) =>
            new OmniEvaluationInput(UrpItem(), selection, true, null, Source(), Output(), Contract(), null, false, false, null);

        private static OmniConversionGuaranteeTable.Row UrpRow(string source, string output, string contract) =>
            OmniConversionTestData.Row(OmniConversionFamily.UrpShaderLab, LitPath, OmniConversionRuleRegistry.UrpRuleId,
                contract, source, output, null);

        private static OmniFingerprint VfxSource() => OmniConversionTestData.Compose("source", "vfx",
            OmniConversionTestData.F("Packages/com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl", 'a'),
            OmniConversionTestData.A("patch-schema=7"));

        private static OmniFingerprint VfxOutput() => OmniConversionTestData.Compose("output", "vfx",
            OmniConversionTestData.A("format=vfx-patch-schema=7"));

        private static OmniConversionGuaranteeTable.Row VfxRow(IReadOnlyList<string> outputs) =>
            OmniConversionTestData.Row(OmniConversionFamily.Vfx, OmniConversionRuleRegistry.VfxRowItem,
                OmniConversionRuleRegistry.VfxRuleId, Contract().Value, VfxSource().Value, VfxOutput().Value, outputs);

        private static OmniEvaluationInput VfxInput(bool hookInstalled, bool patched, params string[] outputTypes)
        {
            Assert.That(OmniConversionRuleRegistry.TryGet(OmniConversionRuleRegistry.VfxRuleId, out OmniConversionRule rule), Is.True);
            OmniConversionItem item = OmniConversionRuleRegistry.ForVfxAsset("Assets/Tests/Sample.vfx");
            return new OmniEvaluationInput(item, new OmniRuleSelection(rule, OmniRuleMatch.InRange, "17.6.0"), true, null,
                VfxSource(), VfxOutput(), Contract(), null, hookInstalled, patched, outputTypes);
        }
    }

    /// <summary>変換保証のテストが使う、指紋と保証表の組み立てです。</summary>
    internal static class OmniConversionTestData
    {
        internal const string VerifiedUnity = "6000.6.4f1";
        internal const string RunId = "20261009-061500";

        internal static string Hex(char digit) => new string(digit, 64);

        internal static OmniFingerprintEntry F(string key, char hashDigit) =>
            new OmniFingerprintEntry(OmniFingerprintEntryKind.File, key, Hex(hashDigit));

        internal static OmniFingerprintEntry A(string value) =>
            new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute, value, null);

        internal static OmniFingerprint Compose(string role, string kind, params OmniFingerprintEntry[] entries)
        {
            Assert.That(OmniFingerprint.TryCompose(role, kind, entries, out OmniFingerprint fingerprint, out string error),
                Is.True, error);
            return fingerprint;
        }

        internal static IReadOnlyDictionary<string, OmniConversionFamily> KnownRules(IEnumerable<OmniConversionRule> extra = null)
        {
            var known = new Dictionary<string, OmniConversionFamily>();
            foreach (OmniConversionRule rule in OmniConversionRuleRegistry.All) known[rule.Id] = rule.Family;
            if (extra != null)
            {
                foreach (OmniConversionRule rule in extra) known[rule.Id] = rule.Family;
            }
            return known;
        }

        internal static OmniConversionGuaranteeTable Table(
            IEnumerable<OmniConversionGuaranteeTable.Row> rows,
            IEnumerable<OmniConversionGuaranteeTable.Exclusion> exclusions = null,
            IEnumerable<OmniConversionGuaranteeTable.FileEntry> files = null,
            IEnumerable<OmniConversionRule> extraRules = null)
        {
            OmniConversionGuaranteeTable table = OmniConversionGuaranteeTable.Create(
                rows ?? new OmniConversionGuaranteeTable.Row[0],
                exclusions ?? new OmniConversionGuaranteeTable.Exclusion[0],
                files ?? new OmniConversionGuaranteeTable.FileEntry[0],
                KnownRules(extraRules));
            Assert.That(table, Is.Not.Null);
            Assert.That(table.IsValid, Is.True, table.Error);
            return table;
        }

        internal static OmniConversionGuaranteeTable.Row Row(OmniConversionFamily family, string item, string rule,
            string contract, string source, string output, IReadOnlyList<string> outputs)
        {
            return new OmniConversionGuaranteeTable.Row
            {
                Family = family,
                Item = item,
                Rule = rule,
                Contract = contract,
                Source = source,
                Output = output,
                Unity = VerifiedUnity,
                RunId = RunId,
                Outputs = outputs ?? new string[0],
                Packages = new[]
                {
                    "com.unity.render-pipelines.universal@17.6.0",
                    "com.unity.shadergraph@17.6.0",
                    "com.unity.visualeffectgraph@17.6.0",
                    "com.unity.render-pipelines.core@17.6.0",
                    "com.unity.ugui@2.6.0",
                },
            };
        }

        internal static OmniConversionGuaranteeTable.Exclusion Exclusion(OmniConversionFamily family, string item, string rule,
            string reason)
        {
            return new OmniConversionGuaranteeTable.Exclusion
            {
                Family = family,
                Item = item,
                Rule = rule,
                Reason = reason,
                RunId = RunId,
            };
        }

        internal static OmniConversionGuaranteeTable.FileEntry File(OmniConversionFamily family, string key, char hashDigit)
        {
            return new OmniConversionGuaranteeTable.FileEntry { Family = family, Key = key, Hash = Hex(hashDigit) };
        }
    }
}
