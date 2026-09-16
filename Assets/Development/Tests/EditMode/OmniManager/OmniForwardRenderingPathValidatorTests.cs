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
