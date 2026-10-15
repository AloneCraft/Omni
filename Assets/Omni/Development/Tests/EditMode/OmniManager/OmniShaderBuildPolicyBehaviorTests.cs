using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Garden性能Buildを長時間化させないShader variant上限を検証します。</summary>
    [TestFixture]
    public sealed class OmniShaderBuildPolicyBehaviorTests
    {
        /// <summary>未使用variantのStripが無効なら、Shader処理前にBuildを拒否します。</summary>
        [Test]
        public void ValidateStripSetting_DisabledFails()
        {
            Assert.That(
                OmniShaderBuildPolicy.TryValidateStripSetting(false, out string reason),
                Is.False);
            StringAssert.Contains("Strip Unused Variants", reason);
            Assert.That(
                OmniShaderBuildPolicy.TryValidateStripSetting(true, out _),
                Is.True);
        }

        /// <summary>
        /// BRGのvariantが除かれる設定のままなら、Player Buildを拒否します（Forward+でScene BRGの物体が描かれなくなるため）。
        /// </summary>
        [Test]
        public void ValidateBrgStrippingSetting_RejectsSettingsThatStripBrgVariants()
        {
            {
                // Keep Allは、Entities Graphicsの有無にかかわらず通る
                Assert.That(
                    OmniShaderBuildPolicy.TryValidateBrgStrippingSetting(
                        BatchRendererGroupStrippingMode.KeepAll, false, out string reason),
                    Is.True);
                Assert.That(reason, Is.Empty);
                Assert.That(
                    OmniShaderBuildPolicy.TryValidateBrgStrippingSetting(
                        BatchRendererGroupStrippingMode.KeepAll, true, out _),
                    Is.True);
            }
            {
                // 既定の設定は、Entities Graphicsがあるときだけ通る
                Assert.That(
                    OmniShaderBuildPolicy.TryValidateBrgStrippingSetting(
                        BatchRendererGroupStrippingMode.KeepIfEntitiesGraphics, true, out _),
                    Is.True);
                Assert.That(
                    OmniShaderBuildPolicy.TryValidateBrgStrippingSetting(
                        BatchRendererGroupStrippingMode.KeepIfEntitiesGraphics, false, out string reason),
                    Is.False);
                StringAssert.Contains("KeepIfEntitiesGraphics", reason);
                StringAssert.Contains("DOTS_INSTANCING_ON", reason);
                StringAssert.Contains("Keep All", reason);
            }
            {
                // Strip Allは、Entities Graphicsがあっても拒否する
                Assert.That(
                    OmniShaderBuildPolicy.TryValidateBrgStrippingSetting(
                        BatchRendererGroupStrippingMode.StripAll, true, out string reason),
                    Is.False);
                StringAssert.Contains("StripAll", reason);
            }
            {
                // 未知の値は拒否する（fail closed）
                Assert.That(
                    OmniShaderBuildPolicy.TryValidateBrgStrippingSetting(
                        (BatchRendererGroupStrippingMode)99, true, out _),
                    Is.False);
            }
        }

        /// <summary>Shader/Pass/Stage単位の8,192件は許可し、8,193件を拒否します。</summary>
        [Test]
        public void VariantBudget_PerStageBoundaryIsEnforced()
        {
            var budget = new OmniShaderVariantBudget();
            Assert.That(
                budget.TryAdd(
                    "Garden/Terrain", "ForwardLit", "Fragment", 8192,
                    BuildTarget.StandaloneWindows64, out _),
                Is.True);

            budget.Reset();
            Assert.That(
                budget.TryAdd(
                    "Garden/Terrain", "ForwardLit", "Fragment", 8193,
                    BuildTarget.StandaloneWindows64, out string reason),
                Is.False);
            StringAssert.Contains("8,193", reason);
            StringAssert.Contains("ForwardLit", reason);
            StringAssert.Contains("Fragment", reason);
        }

        /// <summary>Build累計100,000件は許可し、100,001件目を拒否します。</summary>
        [Test]
        public void VariantBudget_TotalBoundaryAndResetAreEnforced()
        {
            var budget = new OmniShaderVariantBudget();
            for (int index = 0; index < 12; index++)
            {
                Assert.That(
                    budget.TryAdd(
                        "Garden/Shader" + index, "Pass", "Fragment", 8192,
                        BuildTarget.StandaloneWindows64, out _),
                    Is.True);
            }

            Assert.That(
                budget.TryAdd(
                    "Garden/Last", "Pass", "Fragment", 1696,
                    BuildTarget.StandaloneWindows64, out _),
                Is.True);
            Assert.That(budget.TotalVariantCount, Is.EqualTo(100000));
            Assert.That(
                budget.TryAdd(
                    "Garden/Overflow", "Pass", "Fragment", 1,
                    BuildTarget.StandaloneWindows64, out string reason),
                Is.False);
            StringAssert.Contains("100,001", reason);

            budget.Reset();
            Assert.That(budget.TotalVariantCount, Is.Zero);
        }

        /// <summary>未復元の診断台帳は元Shaderと理由を示してBuildを拒否します。</summary>
        [Test]
        public void DiagnosticLedger_FailsClosedWithOriginalShaderAndReason()
        {
            OmniMaterialShaderMappingStore store=
                OmniMaterialShaderMappingStore.LoadOrCreate();
            Shader original=Shader.Find("Legacy Shaders/Diffuse");
            Assert.That(original, Is.Not.Null);
            var entry=new OmniMaterialShaderMappingStore.DiagnosticReplacement
            {
                TransactionId="build-policy-test",
                OriginalShader=original,
                SourceIdentity="Assets/Test/Unsupported.mat|Unsupported",
                FailureReason="Built-in未対応",
            };
            store.Add(entry);
            try
            {
                Assert.That(
                    OmniShaderBuildPolicy.TryValidateNoDiagnosticState(out string reason),
                    Is.False);
                StringAssert.Contains("Legacy Shaders/Diffuse",reason);
                StringAssert.Contains("Built-in未対応",reason);
                StringAssert.Contains("標準レンダリング",reason);
            }
            finally
            {
                store.Remove(entry);
            }
        }
    }
}
