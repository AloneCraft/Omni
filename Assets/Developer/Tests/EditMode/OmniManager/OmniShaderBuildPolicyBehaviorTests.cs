using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>設定の誤りでPlayer Buildが桁違いに長くなるのを止めるShader variant上限を検証します。</summary>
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

        /// <summary>Shader/Pass/Stage単位の65,536件は許可し、65,537件を拒否します。</summary>
        [Test]
        public void VariantBudget_PerStageBoundaryIsEnforced()
        {
            var budget = new OmniShaderVariantBudget();
            Assert.That(
                budget.TryAdd(
                    "Garden/Terrain", "ForwardLit", "Fragment", 65536,
                    BuildTarget.StandaloneWindows64, out _),
                Is.True);

            budget.Reset();
            Assert.That(
                budget.TryAdd(
                    "Garden/Terrain", "ForwardLit", "Fragment", 65537,
                    BuildTarget.StandaloneWindows64, out string reason),
                Is.False);
            StringAssert.Contains("65,537", reason);
            StringAssert.Contains("ForwardLit", reason);
            StringAssert.Contains("Fragment", reason);
        }

        /// <summary>Build累計500,000件は許可し、500,001件目を拒否します。</summary>
        [Test]
        public void VariantBudget_TotalBoundaryAndResetAreEnforced()
        {
            var budget = new OmniShaderVariantBudget();
            for (int index = 0; index < 7; index++)
            {
                Assert.That(
                    budget.TryAdd(
                        "Garden/Shader" + index, "Pass", "Fragment", 65536,
                        BuildTarget.StandaloneWindows64, out _),
                    Is.True);
            }

            Assert.That(
                budget.TryAdd(
                    "Garden/Last", "Pass", "Fragment", 41248,
                    BuildTarget.StandaloneWindows64, out _),
                Is.True);
            Assert.That(budget.TotalVariantCount, Is.EqualTo(500000));
            Assert.That(
                budget.TryAdd(
                    "Garden/Overflow", "Pass", "Fragment", 1,
                    BuildTarget.StandaloneWindows64, out string reason),
                Is.False);
            StringAssert.Contains("500,001", reason);

            budget.Reset();
            Assert.That(budget.TotalVariantCount, Is.Zero);
        }

        /// <summary>診断表示の写しが残っていれば、元Shaderと理由を示してBuildを拒否します。</summary>
        [Test]
        public void DiagnosticCopy_FailsClosedWithOriginalShaderAndReason()
        {
            const string folder="Assets/__OmniShaderBuildPolicyTests";
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            AssetDatabase.CreateFolder("Assets","__OmniShaderBuildPolicyTests");
            OmniMaterialCopyTestScope.Begin();
            var cube=GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var original=new Material(Shader.Find("Legacy Shaders/Diffuse"));
                AssetDatabase.CreateAsset(original,folder+"/Unsupported.mat");
                cube.GetComponent<Renderer>().sharedMaterial=original;
                Assert.That(OmniMaterialShaderSwitchService.Apply(
                    OmniMaterialShaderSwitchService.Analyze(new[]{original})).Succeeded,Is.True);

                Assert.That(
                    OmniShaderBuildPolicy.TryValidateNoDiagnosticState(out string reason),
                    Is.False);
                StringAssert.Contains("Legacy Shaders/Diffuse",reason);
                StringAssert.Contains("BuiltinRP未対応",reason);
                StringAssert.Contains(folder+"/Unsupported.mat",reason);
                StringAssert.Contains("標準レンダリング",reason);
            }
            finally
            {
                // 物を消すだけでは Scene が「変更あり」のまま残り、後の試験が始まりません。
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                OmniMaterialCopyTestScope.End();
                AssetDatabase.DeleteAsset(folder);
            }
        }
    }
}
