using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Build;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniForwardRenderingPathValidatorTests
    {
        [TestCase(RenderingMode.Forward)]
        [TestCase(RenderingMode.ForwardPlus)]
        public void ForwardRenderingModes_AreAccepted(RenderingMode mode)
        {
            Assert.IsTrue(
                OmniForwardRenderingPathValidator.TryValidateRenderingMode(
                    mode, out string reason),
                reason);
        }

        [TestCase(RenderingMode.Deferred)]
        [TestCase(RenderingMode.DeferredPlus)]
        public void DeferredRenderingModes_AreRejected(RenderingMode mode)
        {
            Assert.IsFalse(
                OmniForwardRenderingPathValidator.TryValidateRenderingMode(
                    mode, out string reason));
            StringAssert.Contains("only URP Forward and Forward+", reason);
        }

        [Test]
        public void DescribeUnsupportedRenderers_ListsOnlyDeferredRenderers()
        {
            {
                // Forward と Forward+ だけなら空
                string reason = OmniForwardRenderingPathValidator.DescribeUnsupportedRenderers(
                    new List<OmniForwardRenderingPathValidator.BuildRendererInfo>
                    {
                        Info("PC_High > High", RenderingMode.ForwardPlus, "PC/PC_High_Renderer", "PC/PC_High", "PC High"),
                        Info("PC_High > Cockpit", RenderingMode.Forward, "PC/Cockpit_Renderer", "PC/PC_High", "PC High"),
                    },
                    "Standalone");
                Assert.AreEqual(string.Empty, reason);
            }
            {
                // Deferred と Deferred+ は、直す資産（Renderer と URP 資産のパス）と品質レベルつきで列挙し、Forward 系は載せない。
                // 取り込み試験（URPDemo）では資産のパスも品質レベルも無く、どれを直せばよいか分からなかった。
                // 文は Editor の言語で訳されるので、言語に依らない語（名前、パス、メニューの道筋）で確かめる。
                string reason = OmniForwardRenderingPathValidator.DescribeUnsupportedRenderers(
                    new List<OmniForwardRenderingPathValidator.BuildRendererInfo>
                    {
                        Info("PC_Low > PC_Low_Renderer", RenderingMode.Deferred, "PC/PC_Low_Renderer", "PC/PC_Low", "PC Low"),
                        Info("PC_High > High", RenderingMode.ForwardPlus, "PC/PC_High_Renderer", "PC/PC_High", "PC High"),
                        Info("Mobile_Low > Low", RenderingMode.DeferredPlus, "Mobile/Mobile_Low_Renderer", "Mobile/Mobile_Low",
                            string.Empty),
                    },
                    "Standalone");
                StringAssert.Contains("PC_Low > PC_Low_Renderer", reason);
                StringAssert.Contains(nameof(RenderingMode.Deferred), reason);
                StringAssert.Contains("Assets/Settings/PC/PC_Low_Renderer.asset", reason);
                StringAssert.Contains("Assets/Settings/PC/PC_Low.asset", reason);
                StringAssert.Contains("PC Low", reason);
                StringAssert.Contains("Mobile_Low > Low", reason);
                StringAssert.Contains(nameof(RenderingMode.DeferredPlus), reason);
                // 品質レベルが URP 資産を上書きしていなければ、Graphics Settings の既定の URP 資産です。
                StringAssert.Contains(OmniL10n.Tr("Graphics Settings default"), reason);
                // 直し方の2つ（Rendering Path を Forward+ にする、品質レベルをビルド対象から外す）を示す。
                StringAssert.Contains("Forward+", reason);
                StringAssert.Contains("Project Settings > Quality", reason);
                StringAssert.Contains("Standalone", reason);
                StringAssert.DoesNotContain("PC_High", reason);
            }
        }

        [Test]
        public void CollectBuildRenderers_NamesTheQualityLevelsOfEachUrpAsset()
        {
            // この開発環境の Standalone は品質レベル PC High だけ（Mobile High は Standalone から外してある）。
            List<OmniForwardRenderingPathValidator.BuildRendererInfo> renderers =
                OmniForwardRenderingPathValidator.CollectBuildRenderers("Standalone");
            Assert.That(renderers, Is.Not.Empty);
            Assert.That(renderers.All(renderer => !string.IsNullOrEmpty(renderer.RendererPath) &&
                                                  !string.IsNullOrEmpty(renderer.PipelinePath)), Is.True);
            Assert.That(renderers.Any(renderer => renderer.QualityLevels.Contains("PC High")), Is.True,
                string.Join("\n", renderers.Select(renderer => renderer.Label + ": " + renderer.QualityLevels)));
            Assert.That(renderers.Any(renderer => renderer.QualityLevels.Contains("Mobile High")), Is.False,
                "Standalone から外した品質レベルを載せてはいけません。");
        }

        [Test]
        public void DescribeSsaoBuildFailure_GuidesTheActionThatFixesEachProblem()
        {
            const string manager = "Omni Manager";
            {
                // 接続済みで Renderer feature の cache だけが古いとき、Manager の操作は効かない。ビルドの前の準備を案内する。
                string stale = OmniForwardRenderingPathValidator.DescribeSsaoBuildFailure(
                    "Main Camera", "Assets/Scenes/A.unity", "PC_High_Renderer",
                    OmniSsaoResourceAdapter.InstallProblem.StaleFeatureCache,
                    "SSAO runtime shader cache is stale: Assets/Settings/PC/PC_High_Renderer.asset");
                StringAssert.Contains("OmniRadialBuildPreparation.Prepare", stale);
                StringAssert.Contains("BuildPipeline.BuildPlayer", stale);
                StringAssert.Contains("Assets/Settings/PC/PC_High_Renderer.asset", stale);
                StringAssert.DoesNotContain(manager, stale);
            }
            {
                // 接続していないときは、Manager で対数レンダリングを適用して接続する。
                string notConnected = OmniForwardRenderingPathValidator.DescribeSsaoBuildFailure(
                    "Main Camera", "Assets/Scenes/A.unity", "PC_High_Renderer",
                    OmniSsaoResourceAdapter.InstallProblem.NotConnected,
                    "Omni SSAO resource is not connected.");
                StringAssert.Contains(manager, notConnected);
                StringAssert.DoesNotContain("OmniRadialBuildPreparation.Prepare", notConnected);
            }
        }

        private static OmniForwardRenderingPathValidator.BuildRendererInfo Info(
            string label, RenderingMode mode, string renderer, string pipeline, string qualityLevels)
        {
            return new OmniForwardRenderingPathValidator.BuildRendererInfo(
                label, mode, "Assets/Settings/" + renderer + ".asset", "Assets/Settings/" + pipeline + ".asset",
                qualityLevels);
        }

        [Test]
        public void DescribeDevelopmentRenderers_ListsOnlyRenderersUnderAssetsDevelopment()
        {
            {
                // 製品の Renderer だけなら空
                string reason = OmniForwardRenderingPathValidator.DescribeDevelopmentRenderers(
                    new List<(string, string)>
                    {
                        ("PC_High > High", "Assets/Settings/PC/PC_High_Renderer.asset"),
                        ("PC_High > Null", null),
                    });
                Assert.AreEqual(string.Empty, reason);
            }
            {
                // Assets/Developer の Renderer は資産名とパスつきで列挙し、製品の Renderer は載せない
                string reason = OmniForwardRenderingPathValidator.DescribeDevelopmentRenderers(
                    new List<(string, string)>
                    {
                        ("PC_High > High", "Assets/Settings/PC/PC_High_Renderer.asset"),
                        ("PC_High > DotsRadialForwardPlusRenderer",
                            "Assets/Omni/Experimental/Demos/Dots/Generated/Rendering/DotsRadialForwardPlusRenderer.asset"),
                    });
                StringAssert.Contains("PC_High > DotsRadialForwardPlusRenderer", reason);
                StringAssert.Contains("Assets/Omni/Experimental/Demos/Dots", reason);
                StringAssert.DoesNotContain("PC_High_Renderer.asset", reason);
            }
        }

        // 0.1.0 では、この 2 つの検証用 Renderer を開発プロジェクトの URP 資産に残すと決めています。どの配布物にも入りません。
        // 経緯: DevelopmentDocs/Plans/0.1.0/AssetStoreSubmission.md
        private static readonly string[] s_KeptDevelopmentRenderers =
        {
            "Assets/Developer/Verification/Core/Generated/Rendering/RenderingRegression_ForwardPlusRenderer.asset",
            "Assets/Developer/Verification/Core/Generated/Rendering/RenderingRegression_ForwardRenderer.asset",
        };

        /// <summary>
        /// Deferred の Renderer は 1 つも無く、開発用の Renderer は残すと決めた 2 つだけです。製品の検査は、その 2 つを理由に
        /// 開発プロジェクトの対数の Player を止めます。残す物が増えても減っても失敗します。
        /// </summary>
        [TestCase(BuildTarget.StandaloneWindows64, "Standalone")]
        [TestCase(BuildTarget.WebGL, "WebGL")]
        public void BuildTargetRenderers_ContainNoDeferredAndOnlyTheKeptDevelopmentRenderers(
            BuildTarget target, string buildTargetGroupName)
        {
            List<OmniForwardRenderingPathValidator.BuildRendererInfo> renderers =
                OmniForwardRenderingPathValidator.CollectBuildRenderers(buildTargetGroupName);
            Assert.That(OmniForwardRenderingPathValidator.DescribeUnsupportedRenderers(renderers, buildTargetGroupName),
                Is.Empty);
            string[] development = renderers
                .Where(renderer => OmniForwardRenderingPathValidator.DescribeDevelopmentRenderers(
                    new[] { (renderer.Label, renderer.RendererPath) }).Length > 0)
                .Select(renderer => renderer.RendererPath)
                .Distinct()
                .ToArray();
            Assert.That(development, Is.EquivalentTo(s_KeptDevelopmentRenderers));

            bool valid = OmniForwardRenderingPathValidator.TryValidateBuildTargetRenderers(target, out string reason);
            Assert.That(valid, Is.False);
            foreach (string path in s_KeptDevelopmentRenderers) StringAssert.Contains(path, reason);
        }

        [Test]
        public void CameraMotionResource_InstallerUsesCompilableOmniAwareShader()
        {
            Assert.IsTrue(GraphicsSettings.TryGetRenderPipelineSettings(
                out UniversalRendererResources resources));
            Assert.IsNotNull(resources);
            Shader original = resources.cameraMotionVector;
            try
            {
                Assert.IsTrue(
                    OmniUniversalRendererResourceInstaller.TryInstall(out string error),
                    error);
                Assert.AreEqual(
                    OmniUniversalRendererResourceInstaller.RadialCameraMotionShaderPath,
                    AssetDatabase.GetAssetPath(resources.cameraMotionVector));

                ShaderMessage[] messages = ShaderUtil.GetShaderMessages(
                    resources.cameraMotionVector);
                foreach (ShaderMessage message in messages)
                {
                    Assert.AreNotEqual(
                        UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error,
                        message.severity,
                        message.message);
                }
            }
            finally
            {
                resources.cameraMotionVector = original;
            }
        }
    }
}
