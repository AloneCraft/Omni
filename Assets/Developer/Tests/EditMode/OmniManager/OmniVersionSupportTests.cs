using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter.Guarantees;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 対応範囲の外の Unity／URP を検出する判定と、警告の出し方（同じ版の組み合わせで1回だけ）を確かめます。
    /// </summary>
    [TestFixture]
    public sealed class OmniVersionSupportTests
    {
        private const string Urp = "com.unity.render-pipelines.universal";
        private const string ShaderGraph = "com.unity.shadergraph";
        private const string Vfx = "com.unity.visualeffectgraph";

        [SetUp]
        public void SetUp() => OmniVersionSupportNotices.ResetForTesting();

        [TearDown]
        public void TearDown() => OmniVersionSupportNotices.ResetForTesting();

        [Test]
        public void SupportedVersions_NoFinding()
        {
            List<OmniVersionSupportFinding> findings = Evaluate("6000.6.4f1", "17.6.0");
            Assert.That(findings, Is.Empty);

            Assert.That(Evaluate("6000.6.0f1", "17.6.9"), Is.Empty, "パッチ版は範囲の内です。");
        }

        [Test]
        public void UrpNewerThanRange_ReportsUrpShaderGraphAndVfx()
        {
            List<OmniVersionSupportFinding> findings = Evaluate("6000.6.4f1", "17.7.0");

            Assert.That(findings.Select(f => f.Subject), Is.EquivalentTo(new[] { "URP", "Shader Graph", "VFX Graph" }));
            OmniVersionSupportFinding urp = findings.Single(f => f.Subject == "URP");
            Assert.That(urp.Installed, Is.EqualTo("17.7.0"));
            Assert.That(urp.Newer, Is.True);
            Assert.That(urp.Supported, Does.Contain("17.6.0").And.Contain("17.7.0"), "対応範囲は規約の下限と上限（含まない）から作ります。");
        }

        [Test]
        public void UnityNewerLine_ReportsUnity()
        {
            List<OmniVersionSupportFinding> findings = Evaluate("7000.0.0a8", "17.6.0");

            OmniVersionSupportFinding unity = findings.Single();
            Assert.That(unity.Subject, Is.EqualTo("Unity"));
            Assert.That(unity.Installed, Is.EqualTo("7000.0.0a8"));
            Assert.That(unity.Newer, Is.True);
        }

        [Test]
        public void UnityNextMinorLine_ReportsUnity()
        {
            Assert.That(Evaluate("6000.7.0f1", "17.6.0").Single().Subject, Is.EqualTo("Unity"));
        }

        [Test]
        public void MissingPackage_IsNotAFinding()
        {
            // VFX Graph を入れていないプロジェクト（版が取れない）では、VFX の所見を作りません。
            List<OmniVersionSupportFinding> findings = OmniVersionSupport.Evaluate(
                "6000.6.4f1", OmniConversionRuleRegistry.All, package => package == Vfx ? null : "17.6.0");
            Assert.That(findings, Is.Empty);
        }

        [Test]
        public void OlderThanRange_IsFindingButNotNewer()
        {
            List<OmniVersionSupportFinding> findings = Evaluate("6000.6.4f1", "17.5.0");
            Assert.That(findings, Is.Not.Empty);
            Assert.That(findings.All(f => !f.Newer), Is.True);
        }

        [Test]
        public void Describe_NamesPackageInstalledVersionAndRange()
        {
            string text = OmniVersionSupport.Describe(Evaluate("6000.6.4f1", "17.7.0"));

            Assert.That(text, Does.Contain("URP").And.Contain("17.7.0").And.Contain("17.6.0"));
            Assert.That(OmniVersionSupport.Describe(Evaluate("6000.6.4f1", "17.6.0")), Is.Empty);
        }

        [Test]
        public void FailureHint_OnlyForNewerThanLatest()
        {
            Assert.That(OmniVersionSupport.FailureHint(OmniRuleMatch.InRange, OmniConversionRuleRegistry.UrpRuleId, "17.6.0"), Is.Null);
            string hint = OmniVersionSupport.FailureHint(OmniRuleMatch.NewerThanLatest, OmniConversionRuleRegistry.UrpRuleId, "17.7.0");
            Assert.That(hint, Does.Contain("17.7.0").And.Contain(OmniConversionRuleRegistry.UrpRuleId));
        }

        [Test]
        public void WarnOnce_SameSignatureLogsOnce_DifferentSignatureLogsAgain()
        {
            var logged = new List<string>();
            List<OmniVersionSupportFinding> urp17_7 = Evaluate("6000.6.4f1", "17.7.0");

            Assert.That(OmniVersionSupportNotices.WarnOnce(urp17_7, logged.Add), Is.True);
            Assert.That(OmniVersionSupportNotices.WarnOnce(urp17_7, logged.Add), Is.False, "同じ版の組み合わせでは繰り返しません。");
            Assert.That(OmniVersionSupportNotices.WarnOnce(Evaluate("6000.6.4f1", "17.8.0"), logged.Add), Is.True, "版が変わったら出します。");
            Assert.That(OmniVersionSupportNotices.WarnOnce(Evaluate("6000.6.4f1", "17.6.0"), logged.Add), Is.False, "範囲の内なら出しません。");

            Assert.That(logged.Count, Is.EqualTo(2));
            Assert.That(logged[0], Does.StartWith("[Omni]").And.Contain("17.7.0"));
        }

        [Test]
        public void Collect_AddsOneWarningNoticeOnlyWhenOutOfRange()
        {
            var inRange = new List<OmniManagerNotice>();
            OmniVersionSupportNotices.Collect(inRange, Evaluate("6000.6.4f1", "17.6.0"));
            Assert.That(inRange, Is.Empty);

            var outOfRange = new List<OmniManagerNotice>();
            OmniVersionSupportNotices.Collect(outOfRange, Evaluate("6000.6.4f1", "17.7.0"));
            Assert.That(outOfRange.Count, Is.EqualTo(1));
            Assert.That(outOfRange[0].Severity, Is.EqualTo(OmniNoticeSeverity.Warning));
            Assert.That(outOfRange[0].Details, Does.Contain("17.7.0"));
        }

        [Test]
        public void VerifiedUnityLine_MatchesInstalledPackageJson()
        {
            // 配布物の package.json の unity は Packaging/packages.json の minimumUnity（"6000.6.0f1"）の先頭2つの数から作る。
            string definition = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Packaging", "packages.json"));
            if (!File.Exists(definition))
                Assert.Ignore("配布の定義（Packaging/packages.json）が無いプロジェクトです: " + definition);

            System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(
                File.ReadAllText(definition), "\"minimumUnity\"\\s*:\\s*\"(\\d+)\\.(\\d+)\\.");
            Assert.That(match.Success, Is.True, "minimumUnity を読めません。");
            Assert.That(match.Groups[1].Value + "." + match.Groups[2].Value, Is.EqualTo(OmniVersionSupport.VerifiedUnityLine),
                "Omni を検証した Unity の系統（VerifiedUnityLine）と配布物の unity（minimumUnity）を揃えます。");
        }

        private static List<OmniVersionSupportFinding> Evaluate(string unity, string packageVersion)
        {
            return OmniVersionSupport.Evaluate(unity, OmniConversionRuleRegistry.All, package =>
                package == Urp || package == ShaderGraph || package == Vfx ? packageVersion : null);
        }
    }
}
