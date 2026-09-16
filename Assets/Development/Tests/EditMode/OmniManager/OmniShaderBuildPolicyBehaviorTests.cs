using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;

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
    }
}
