using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 標準へ戻す処理の事後検証（ラジオと同じ材質単位の残り）と、通知の全件コピーの形式を固定します。
    /// いずれも Unity の状態に依らない純関数です。
    /// </summary>
    [TestFixture]
    public sealed class StandardRestoreRemainingAndCopyAllTests
    {
        [Test]
        public void RemainingRadialMaterialPathsCountsOnlyMaterialsRadioWouldNotCountAsStandard()
        {
            var entries = new List<MaterialEntry>
            {
                Entry("Assets/Standard.mat", MaterialShaderUsageKind.UrpStandard),
                Entry("Assets/BuiltIn.mat", MaterialShaderUsageKind.BuiltInStandard),
                Entry("Assets/CustomStd.mat", MaterialShaderUsageKind.CustomStandard),
                Entry("Assets/Excluded.mat", MaterialShaderUsageKind.Excluded),
                Entry("Assets/Native.mat", MaterialShaderUsageKind.UrpRadial, isNativeRadial: true),
                Entry("Assets/Radial.mat", MaterialShaderUsageKind.UrpRadial),
                Entry("Assets/CustomRadial.mat", MaterialShaderUsageKind.CustomRadial),
                Entry("Assets/Diagnostic.mat", MaterialShaderUsageKind.DiagnosticRadial),
                Entry("Assets/Missing.mat", MaterialShaderUsageKind.Missing),
                Entry("Assets/Conflict.mat", MaterialShaderUsageKind.UrpStandard,
                    radialState: RadialVersionState.ManualConflict),
                null,
            };

            Assert.That(
                RadialRenderingSwitch.RemainingRadialMaterialPaths(entries),
                Is.EqualTo(new[]
                {
                    "Assets/Radial.mat",
                    "Assets/CustomRadial.mat",
                    "Assets/Diagnostic.mat",
                    "Assets/Missing.mat",
                    "Assets/Conflict.mat",
                }));
        }

        [Test]
        public void RemainingRadialMaterialPathsIsEmptyWhenEverythingIsStandard()
        {
            var entries = new List<MaterialEntry>
            {
                Entry("Assets/A.mat", MaterialShaderUsageKind.UrpStandard),
                Entry("Assets/B.mat", MaterialShaderUsageKind.Excluded),
            };

            Assert.That(RadialRenderingSwitch.RemainingRadialMaterialPaths(entries), Is.Empty);
        }

        [Test]
        public void RemainingRadialMaterialPathsFallsBackToShaderNameWithoutAPath()
        {
            var entries = new List<MaterialEntry>
            {
                new MaterialEntry { ShaderName = "Custom/Ghost", ShaderUsage = MaterialShaderUsageKind.CustomRadial },
            };

            Assert.That(
                RadialRenderingSwitch.RemainingRadialMaterialPaths(entries),
                Is.EqualTo(new[] { "Custom/Ghost" }));
        }

        [Test]
        public void CopyAllTextIsEmptyWithoutNotices()
        {
            Assert.That(OmniManagerNoticeLayout.CopyAllText(new List<OmniManagerNotice>()), Is.EqualTo(string.Empty));
            Assert.That(OmniManagerNoticeLayout.CopyAllText(null), Is.EqualTo(string.Empty));
        }

        [Test]
        public void CopyAllTextKeepsOrderSeverityTextAndIndentedDetails()
        {
            var notices = new List<OmniManagerNotice>
            {
                new OmniManagerNotice(OmniNoticeSeverity.Error, "切替に失敗しました。",
                    details: "- 理由: A\n- 残り: B"),
                new OmniManagerNotice(OmniNoticeSeverity.Info, "情報です。"),
            };

            string newline = Environment.NewLine;
            string expected =
                "[Error] 切替に失敗しました。" + newline +
                "  - 理由: A" + newline +
                "  - 残り: B" + newline +
                "[Info] 情報です。";

            Assert.That(OmniManagerNoticeLayout.CopyAllText(notices), Is.EqualTo(expected));
        }

        private static MaterialEntry Entry(
            string path,
            MaterialShaderUsageKind usage,
            bool isNativeRadial = false,
            RadialVersionState radialState = RadialVersionState.NotGenerated)
        {
            return new MaterialEntry
            {
                SourcePath = path,
                ShaderUsage = usage,
                IsNativeRadial = isNativeRadial,
                RadialState = radialState,
            };
        }
    }
}
