using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using Omni.Converter.Guarantees;
using Omni.Editor.Manager.Radial;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 変換保証の判定の表示（Omni Manager の通知、Console の報告、Validator の TMP の案内）の契約です。
    /// 通知は判定の写しを読むだけで、指紋を計算しません。「保証済み」は表示しません。
    /// </summary>
    public sealed class OmniConversionNoticeTests
    {
        private const string FakeSource = "Assets/OmniConversionNoticeTests/Fake.shader";
        private const string FakeOutput = "Assets/Radial/User/OmniConversionNoticeTests/Fake.shader";
        private const string FakeRuleId = "Test.ConversionNotice";
        private const string Lit = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
        private const string UnityInput = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl";

        [Test]
        public void ValidatedOnlyWarning_UnconvertibleError_GuaranteedNone()
        {
            Assert.That(CollectFrom(Verdict(Lit, OmniConversionVerdictKind.Guaranteed)), Is.Empty);

            List<OmniManagerNotice> validated = CollectFrom(Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly));
            Assert.That(validated.ConvertAll(notice => notice.Severity), Is.EqualTo(new[] { OmniNoticeSeverity.Warning }));
            StringAssert.Contains("URP ShaderLab 1", validated[0].Text);
            Assert.IsNotNull(validated[0].Action, "「Console に詳細」の操作が無い。");

            List<OmniManagerNotice> unconvertible = CollectFrom(Verdict(Lit, OmniConversionVerdictKind.Unconvertible));
            Assert.That(unconvertible.ConvertAll(notice => notice.Severity), Is.EqualTo(new[] { OmniNoticeSeverity.Error }));
            StringAssert.Contains("Lit.shader", unconvertible[0].Text);

            // 保証済みは混ざっていても数えない。
            List<OmniManagerNotice> mixed = CollectFrom(
                Verdict(Lit, OmniConversionVerdictKind.Guaranteed),
                Verdict("Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader", OmniConversionVerdictKind.ValidatedOnly),
                Verdict("Packages/com.unity.render-pipelines.universal/Shaders/SimpleLit.shader", OmniConversionVerdictKind.Unconvertible));
            Assert.That(
                mixed.ConvertAll(notice => notice.Severity),
                Is.EquivalentTo(new[] { OmniNoticeSeverity.Error, OmniNoticeSeverity.Warning }));
        }

        [Test]
        public void ValidatedOnly_NoVerifiedRecord_DoesNotNameAVerifiedVersion()
        {
            // 照合できる検証済みの行がある間は、検証した版と違うファイルを示す。
            OmniConversionVerdict verified = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
            verified.unityVersion = "6000.6.3f1";
            verified.differingFiles.Add("changed:" + UnityInput);
            string withRecord = OmniConversionReport.NoticeText(OmniConversionVerdictKind.ValidatedOnly, new[] { verified });
            StringAssert.Contains("6000.6.4f1", withRecord);
            StringAssert.Contains("UnityInput.hlsl", withRecord);

            // 同梱の表が空などで照合できる行が無いときは、「検証済みの - と入力が違う」と読める文にせず、
            // 比べた相手の無い「違うファイル」も出さない（文面は言語の設定で変わるので、言語に依らない部分だけを見る）。
            OmniConversionVerdict unverified = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
            unverified.unityVersion = "6000.6.3f1";
            unverified.verifiedUnity = null;
            unverified.differingFiles.Add("new:" + UnityInput);
            string withoutRecord = OmniConversionReport.NoticeText(OmniConversionVerdictKind.ValidatedOnly, new[] { unverified });
            StringAssert.Contains("URP ShaderLab 1", withoutRecord);
            StringAssert.Contains("6000.6.3f1", withoutRecord);
            StringAssert.DoesNotContain(" -", withoutRecord);
            StringAssert.DoesNotContain("UnityInput.hlsl", withoutRecord);
        }

        /// <summary>
        /// 除外（採点器が無い、Unity 側の既知の問題）だけの判定は、利用者が直せないので、Manager の警告にも Console の警告にも数えない。
        /// 数えると、組み込みの universal-config の標準の構成でも（SSAO と Decal の除外のために）警告が消えなかった。
        /// </summary>
        [Test]
        public void ExcludedOnly_IsNotAWarning()
        {
            OmniConversionVerdict excluded = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
            excluded.reasons.Clear();
            excluded.reasons.Add(OmniVerdictReason.Excluded);
            Assert.That(CollectFrom(excluded), Is.Empty, "除外だけの判定が警告に出ている");

            string unlit = "Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader";
            List<OmniManagerNotice> mixed = CollectFrom(excluded, Verdict(unlit, OmniConversionVerdictKind.ValidatedOnly));
            Assert.That(mixed.ConvertAll(notice => notice.Severity), Is.EqualTo(new[] { OmniNoticeSeverity.Warning }));
            StringAssert.Contains("URP ShaderLab 1", mixed[0].Text, "除外を数えている");
            StringAssert.Contains("Unlit.shader", mixed[0].Details);
            StringAssert.DoesNotContain("Lit.shader", mixed[0].Details, "除外の項目が詳細に出ている");

            string saved = OmniConversionReport.ReportedSignaturesForTests;
            try
            {
                OmniConversionReport.ReportedSignaturesForTests = string.Empty;
                Assert.That(OmniConversionReport.ReportToConsole(new[] { excluded }), Is.EqualTo(0),
                    "除外だけの判定が Console の警告に出ている");
            }
            finally
            {
                OmniConversionReport.ReportedSignaturesForTests = saved;
            }
        }

        [Test]
        public void ExcludedOnly_IsCountedSeparatelyInTheBuildLog()
        {
            OmniConversionVerdict excluded = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
            excluded.reasons.Clear();
            excluded.reasons.Add(OmniVerdictReason.Excluded);
            OmniConversionVerdict guaranteed = Verdict(
                "Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader", OmniConversionVerdictKind.Guaranteed);

            using (new OmniL10nLocaleScope("en"))
            {
                string line = OmniConversionReport.BuildLogLine(
                    OmniConversionFamily.UrpShaderLab, new[] { excluded, guaranteed });

                StringAssert.Contains("guaranteed 1 / validated only 0 / unconvertible 0", line);
                StringAssert.Contains("Excluded from automatic verification: 1", line);
            }
        }

        /// <summary>検証した Unity と今の Unity が同じ版なら、同じ版を2回並べる文にしない（埋め込みの universal-config などで起きる）。</summary>
        [Test]
        public void ValidatedOnly_SameUnity_SaysTheFilesDiffer()
        {
            OmniConversionVerdict verdict = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
            verdict.differingFiles.Add("changed:Packages/com.unity.render-pipelines.universal-config/Runtime/ShaderConfig.cs.hlsl");

            using (new OmniL10nLocaleScope("en"))
            {
                string text = OmniConversionReport.NoticeText(OmniConversionVerdictKind.ValidatedOnly, new[] { verdict });

                StringAssert.DoesNotContain("differs in inputs", text);
                StringAssert.Contains("record of this Unity (6000.6.4f1)", text);
                StringAssert.Contains("ShaderConfig.cs.hlsl", text);
            }
        }

        /// <summary>同じ版でファイルの差が無い（契約・出力・VFX の出力の種類が理由）ときは、「ファイルが違う」と言わない。</summary>
        [Test]
        public void ValidatedOnly_SameUnityWithoutDifferingFiles_DoesNotBlameFiles()
        {
            OmniConversionVerdict verdict = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
            verdict.reasons.Clear();
            verdict.reasons.Add(OmniVerdictReason.ContractChanged);

            using (new OmniL10nLocaleScope("en"))
            {
                string text = OmniConversionReport.NoticeText(OmniConversionVerdictKind.ValidatedOnly, new[] { verdict });

                StringAssert.DoesNotContain("Some files differ", text);
                StringAssert.DoesNotContain("Differing files", text);
                StringAssert.Contains("conversion contract or output", text);
            }
        }

        /// <summary>
        /// 保証は「変換が再現すること（入力が検証済みと同じなら同じ出力）」で、見た目の正しさの保証ではない（2026-10-09 のユーザー判断）。
        /// 「検査のみ合格」の本文と通知の tooltip がその意味を示し、保証が適用されないことを見た目の誤りと読ませない。
        /// </summary>
        [Test]
        public void ValidatedOnly_StatesThatTheGuaranteeIsReproductionNotAppearance()
        {
            using (new OmniL10nLocaleScope("en"))
            {
                OmniConversionVerdict verdict = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
                verdict.differingFiles.Add("changed:" + UnityInput);
                string text = OmniConversionReport.NoticeText(OmniConversionVerdictKind.ValidatedOnly, new[] { verdict });
                StringAssert.Contains("the same inputs as the verified ones reproduce the same output", text);
                StringAssert.Contains("not a guarantee that the result looks correct", text);

                // 照合できる検証済みの行が無いときも同じ意味を添える。
                OmniConversionVerdict unverified = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
                unverified.verifiedUnity = null;
                StringAssert.Contains(
                    "not a guarantee that the result looks correct",
                    OmniConversionReport.NoticeText(OmniConversionVerdictKind.ValidatedOnly, new[] { unverified }));

                // 変換不能は変換の失敗の知らせなので、保証の意味は添えない。
                StringAssert.DoesNotContain(
                    "reproduce",
                    OmniConversionReport.NoticeText(
                        OmniConversionVerdictKind.Unconvertible,
                        new[] { Verdict(Lit, OmniConversionVerdictKind.Unconvertible) }));

                List<OmniManagerNotice> notices = CollectFrom(verdict);
                Assert.That(notices.Count, Is.EqualTo(1));
                StringAssert.StartsWith(OmniConversionReport.GuaranteeMeaningText(), notices[0].Tooltip);
                StringAssert.Contains("Urp.17_6", notices[0].Tooltip);
            }
        }

        /// <summary>
        /// Shader Graph の視線の警告は見た目についてのもので、保証とは別の軸。保証済みの Graph（URP 同梱の SpeedTree の Graph の
        /// Sub Graph の視線）に出ても矛盾しないことを、警告の文面が示す。
        /// </summary>
        [Test]
        public void ViewDirectionWarning_SaysItIsSeparateFromTheGuarantee()
        {
            using (new OmniL10nLocaleScope("en"))
            {
                var report = new GraphViewDirectionReport();
                report.Hazards.Add(new GraphViewHazard(
                    GraphViewHazardKind.SubGraph, "SpeedTreeWind", "Assets/Tests/SpeedTreeWind.shadersubgraph"));
                var result = new OmniGraphViewWarnings.Result
                {
                    Report = report,
                    Acknowledgement = OmniRadialGraphWarningAcknowledgements.State.None,
                };

                string message = OmniGraphViewWarnings.ConsoleMessage(
                    "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree9_URP.shadergraph", result);

                StringAssert.Contains("SpeedTreeWind", message);
                StringAssert.Contains("separate from the conversion guarantee", message);
                StringAssert.Contains("guaranteed Shader Graph", message);
            }
        }

        /// <summary>除外に別の理由が混ざる判定は、除外だけではないので、警告に数える。</summary>
        [Test]
        public void ExcludedWithAnotherReason_IsStillAWarning()
        {
            OmniConversionVerdict mixed = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
            mixed.reasons.Clear();
            mixed.reasons.Add(OmniVerdictReason.Excluded);
            mixed.reasons.Add(OmniVerdictReason.VfxOutputNotVerified);

            List<OmniManagerNotice> notices = CollectFrom(mixed);

            Assert.That(notices.ConvertAll(notice => notice.Severity), Is.EqualTo(new[] { OmniNoticeSeverity.Warning }));
            Assert.That(OmniConversionReport.IsExcludedOnly(mixed), Is.False);
        }

        [Test]
        public void InvalidTable_Error()
        {
            var notices = new List<OmniManagerNotice>();
            OmniConversionGuaranteeNotices.Collect(
                notices, Array.Empty<OmniConversionVerdict>(), OmniConversionGuaranteeTable.Invalid("schema is unknown"));

            Assert.That(notices.ConvertAll(notice => notice.Severity), Is.EqualTo(new[] { OmniNoticeSeverity.Error }));
            StringAssert.Contains("schema is unknown", notices[0].Text);

            // まだ評価していない（表を読んでいない）ときは、表の通知を出さない。
            notices.Clear();
            OmniConversionGuaranteeNotices.Collect(notices, Array.Empty<OmniConversionVerdict>(), null);
            Assert.That(notices, Is.Empty);
        }

        [Test]
        public void OnePerSeverity_DetailsCapped()
        {
            var verdicts = new List<OmniConversionVerdict>();
            for (int index = 0; index < 10; index++)
            {
                verdicts.Add(Verdict($"Packages/com.unity.render-pipelines.universal/Shaders/Test{index:00}.shader",
                    OmniConversionVerdictKind.ValidatedOnly));
            }

            for (int index = 0; index < 5; index++)
            {
                OmniConversionVerdict vfx = Verdict($"Assets/Test/Effect{index}.vfx", OmniConversionVerdictKind.ValidatedOnly);
                vfx.family = OmniConversionFamily.Vfx;
                vfx.ruleId = "Vfx.17_6";
                verdicts.Add(vfx);
            }

            // 同じ項目が重なっても1件です。
            verdicts.Add(Verdict("Packages/com.unity.render-pipelines.universal/Shaders/Test00.shader",
                OmniConversionVerdictKind.ValidatedOnly));
            for (int index = 0; index < 3; index++)
            {
                verdicts.Add(Verdict($"Assets/Test/Broken{index}.shader", OmniConversionVerdictKind.Unconvertible));
            }

            var notices = new List<OmniManagerNotice>();
            OmniConversionGuaranteeNotices.Collect(notices, verdicts, null);

            Assert.That(
                notices.ConvertAll(notice => notice.Severity),
                Is.EquivalentTo(new[] { OmniNoticeSeverity.Error, OmniNoticeSeverity.Warning }));
            OmniManagerNotice warning = notices.Find(notice => notice.Severity == OmniNoticeSeverity.Warning);
            StringAssert.Contains("URP ShaderLab 10", warning.Text);
            StringAssert.Contains("VFX Graph 5", warning.Text);

            string[] lines = warning.Details.Split('\n');
            Assert.That(lines.Length, Is.EqualTo(OmniConversionGuaranteeNotices.DetailLines));
            Assert.That(lines[lines.Length - 1], Does.Contain("(+6)"));

            // tooltip は規約、約束の版の先頭12桁、検証した版と Run ID を示す。
            StringAssert.Contains("Urp.17_6", warning.Tooltip);
            StringAssert.Contains(new string('a', 12), warning.Tooltip);
            StringAssert.DoesNotContain(new string('a', 13), warning.Tooltip);
            StringAssert.Contains("6000.6.4f1", warning.Tooltip);
            StringAssert.Contains("20261009-061500", warning.Tooltip);
        }

        [Test]
        public void Collect_DoesNotComputeFingerprints()
        {
            Assert.IsTrue(
                OmniFingerprint.TryCompose(
                    "source", "test",
                    new[] { new OmniFingerprintEntry(OmniFingerprintEntryKind.Attribute, "test=1", null) },
                    out OmniFingerprint fingerprint, out string error),
                error);
            var environment = new CountingEnvironment(fingerprint, OmniConversionGuaranteeTable.Invalid("test table"));
            var rule = new OmniConversionRule(
                FakeRuleId, OmniConversionFamily.UrpShaderLab, "com.omni.tests.conversion-notice", "1.0.0", "2.0.0",
                false, "test-format/1", null, Array.Empty<string>(), new Dictionary<string, string>());
            var item = new OmniConversionItem(
                FakeSource, FakeSource, OmniConversionFamily.UrpShaderLab, new[] { FakeSource }, null);

            using (OmniConversionRuleRegistry.OverrideForTests(
                       new[] { rule }, path => string.Equals(path, FakeSource, StringComparison.Ordinal) ? item : null))
            using (OmniConversionGuarantee.OverrideEnvironmentForTests(environment))
            {
                Assert.AreEqual(FakeOutput, OmniConversionGuarantee.RunGuarded(FakeSource, _ => FakeOutput));
                Assert.That(environment.FingerprintCalls, Is.GreaterThan(0), "門が指紋を取っていない。");
                Assert.IsTrue(OmniConversionGuarantee.TryGetVerdict(FakeSource, out _), "門が判定を記録していない。");

                environment.FingerprintCalls = 0;
                var notices = new List<OmniManagerNotice>();
                OmniConversionGuaranteeNotices.Collect(notices);
                OmniConversionGuaranteeNotices.Collect(notices);

                Assert.AreEqual(0, environment.FingerprintCalls, "通知を組み立てるときに指紋を計算した。");
                Assert.IsTrue(
                    notices.Exists(notice => notice.Severity == OmniNoticeSeverity.Warning &&
                                             notice.Details != null && notice.Details.Contains(FakeSource)),
                    "門が記録した「検査のみ合格」が通知に出ていない。");
            }

            // 偽の判定を共有 Editor の置き場（と SessionState の写し）へ残さない。
            Assert.IsFalse(
                OmniConversionGuarantee.TryGetVerdict(FakeSource, out _),
                "テスト用の上書きを外した後も、偽の判定が残っている。");
        }

        [Test]
        public void Console_DedupedBySignature()
        {
            string saved = OmniConversionReport.ReportedSignaturesForTests;
            try
            {
                OmniConversionReport.ReportedSignaturesForTests = string.Empty;
                OmniConversionVerdict validated = Verdict(Lit, OmniConversionVerdictKind.ValidatedOnly);
                validated.unityVersion = "6000.6.3f1";
                validated.differingFiles.Add("changed:" + UnityInput);

                LogAssert.Expect(LogType.Warning, new Regex(
                    @"^\[OmniConversion\] ValidatedOnly family=UrpShaderLab rule=Urp\.17_6 items=1 " +
                    @"unity=6000\.6\.3f1 verified=6000\.6\.4f1 changed=" + Regex.Escape(UnityInput) + @" \(\+0\)$"));
                Assert.AreEqual(1, OmniConversionReport.ReportToConsole(new[] { validated }));

                // 同じ署名はセッションで1回だけです。同じ項目が重なっても増えません。
                Assert.AreEqual(0, OmniConversionReport.ReportToConsole(new[] { validated }));
                Assert.AreEqual(0, OmniConversionReport.ReportToConsole(new[] { validated, validated }));
                // 保証済みは Console へ出しません。
                Assert.AreEqual(
                    0, OmniConversionReport.ReportToConsole(new[] { Verdict(Lit, OmniConversionVerdictKind.Guaranteed) }));
                LogAssert.NoUnexpectedReceived();

                // 違うファイルの組が変われば、別の署名として出します。
                validated.differingFiles.Add("new:Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl");
                LogAssert.Expect(LogType.Warning, new Regex(@"^\[OmniConversion\] ValidatedOnly family=UrpShaderLab .*\(\+1\)$"));
                Assert.AreEqual(1, OmniConversionReport.ReportToConsole(new[] { validated }));

                // 変換不能は Error で出します。
                LogAssert.Expect(LogType.Error, new Regex(@"^\[OmniConversion\] Unconvertible family=UrpShaderLab "));
                Assert.AreEqual(
                    1, OmniConversionReport.ReportToConsole(new[] { Verdict(Lit, OmniConversionVerdictKind.Unconvertible) }));
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                OmniConversionReport.ReportedSignaturesForTests = saved;
            }
        }

        [Test]
        public void TmpShaderLab_ValidatorMessageHasGuidance()
        {
            const string tmpPath = "Assets/Tests/TMP_SDF.shader";
            const string tmpSource = @"Shader ""TextMeshPro/Distance Field""
{
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}";
            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(
                tmpSource, tmpPath, OmniShaderGenerator.PatchText(tmpSource, tmpPath), out string tmpError));
            StringAssert.Contains(tmpPath, tmpError);
            StringAssert.Contains("TMP_SDF-URP Lit", tmpError);
            StringAssert.Contains("OmniRadialShaderSubstitutes", tmpError);

            // TMP でない Built-in の Shader には、TMP の案内を出さない。
            const string otherPath = "Assets/Tests/LegacyOther.shader";
            const string otherSource = @"Shader ""Legacy/Other""
{
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}";
            Assert.IsFalse(OmniShaderPipelineValidator.TryValidateText(
                otherSource, otherPath, OmniShaderGenerator.PatchText(otherSource, otherPath), out string otherError));
            StringAssert.DoesNotContain("OmniRadialShaderSubstitutes", otherError);
        }

        private static List<OmniManagerNotice> CollectFrom(params OmniConversionVerdict[] verdicts)
        {
            var notices = new List<OmniManagerNotice>();
            OmniConversionGuaranteeNotices.Collect(notices, verdicts, null);
            return notices;
        }

        private static OmniConversionVerdict Verdict(string item, OmniConversionVerdictKind kind)
        {
            var verdict = new OmniConversionVerdict
            {
                kind = kind,
                family = OmniConversionFamily.UrpShaderLab,
                match = OmniRuleMatch.InRange,
                item = item,
                rowItem = item,
                ruleId = "Urp.17_6",
                contract = new string('a', 64),
                unityVersion = "6000.6.4f1",
                verifiedUnity = "6000.6.4f1",
                runId = "20261009-061500",
            };
            verdict.packageVersions.Add("com.unity.render-pipelines.universal@17.6.0");
            if (kind == OmniConversionVerdictKind.ValidatedOnly) verdict.reasons.Add(OmniVerdictReason.SourceNotVerified);
            if (kind == OmniConversionVerdictKind.Unconvertible)
            {
                verdict.reasons.Add(OmniVerdictReason.ConversionFailed);
                verdict.detail = "anchor not found";
            }

            return verdict;
        }

        /// <summary>指紋を取った回数を数える偽の環境です。指紋は固定の値を返します。</summary>
        private sealed class CountingEnvironment : IOmniGuaranteeEnvironment
        {
            private readonly OmniFingerprint m_Fingerprint;

            public CountingEnvironment(OmniFingerprint fingerprint, OmniConversionGuaranteeTable table)
            {
                m_Fingerprint = fingerprint;
                Table = table;
            }

            public int FingerprintCalls;

            public OmniConversionGuaranteeTable Table { get; }

            public string InstalledVersion(string packageName) => "1.5.0";

            public bool TrySource(OmniConversionItem item, OmniConversionRule rule, out OmniFingerprint fp, out string error)
            {
                FingerprintCalls++;
                fp = m_Fingerprint;
                error = null;
                return true;
            }

            public bool TryOutput(OmniConversionItem item, OmniConversionRule rule, out OmniFingerprint fp, out string error)
            {
                FingerprintCalls++;
                fp = m_Fingerprint;
                error = null;
                return true;
            }

            public bool TryContract(out OmniFingerprint fp, out string error)
            {
                FingerprintCalls++;
                fp = m_Fingerprint;
                error = null;
                return true;
            }
        }
    }
}
