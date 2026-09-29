using System.Collections.Generic;
using NUnit.Framework;
using Omni.Editor.Build;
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
                    new List<(string, RenderingMode)>
                    {
                        ("PC_High > High", RenderingMode.ForwardPlus),
                        ("PC_High > Cockpit", RenderingMode.Forward),
                    });
                Assert.AreEqual(string.Empty, reason);
            }
            {
                // Deferred と Deferred+ は資産名つきで列挙し、Forward 系は載せない
                string reason = OmniForwardRenderingPathValidator.DescribeUnsupportedRenderers(
                    new List<(string, RenderingMode)>
                    {
                        ("PC_Low > Low", RenderingMode.Deferred),
                        ("PC_High > High", RenderingMode.ForwardPlus),
                        ("Mobile_Low > Low", RenderingMode.DeferredPlus),
                    });
                StringAssert.Contains("PC_Low > Low (Deferred)", reason);
                StringAssert.Contains("Mobile_Low > Low (DeferredPlus)", reason);
                StringAssert.DoesNotContain("PC_High", reason);
            }
        }

        [TestCase(BuildTarget.StandaloneWindows64)]
        [TestCase(BuildTarget.WebGL)]
        public void BuildTargetRenderers_ContainNoDeferredRenderer(BuildTarget target)
        {
            Assert.IsTrue(
                OmniForwardRenderingPathValidator.TryValidateBuildTargetRenderers(
                    target, out string reason),
                reason);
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
