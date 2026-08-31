using System;
using System.IO;
using Omni.Editor.Diagnostics;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Scene View検証がOS画面ではなく対象カメラのGPU出力を正本にすることを固定します。</summary>
    [TestFixture]
    public sealed class OmniSceneViewCaptureTests
    {
        [Test]
        public void Source_UsesUrpRenderRequest_AndHasNoBackbufferOrOsFallback()
        {
            string path = Path.Combine(
                Application.dataPath,
                "Omni/Editor/Diagnostics/OmniSceneViewCapture.cs");
            string source = File.ReadAllText(path);

            StringAssert.Contains("RenderPipelineManager.endCameraRendering", source);
            StringAssert.Contains("UniversalRenderPipeline.SingleCameraRequest", source);
            StringAssert.Contains("RenderPipeline.SubmitRenderRequest", source);
            StringAssert.Contains("EditorApplication.delayCall", source);
            StringAssert.Contains("SubmitPendingRenderRequest", source);
            StringAssert.DoesNotContain("BuiltinRenderTextureType.CameraTarget", source);
            StringAssert.DoesNotContain("camera.Render()", source);
            StringAssert.DoesNotContain("ReadScreenPixel", source);
            StringAssert.DoesNotContain("InternalEditorUtility", source);
        }

        [Test]
        public void CompletionCallbackThrows_CaptureOwnershipWasAlreadyReleased()
        {
            bool callbackCalled = false;
            Action<bool, string> released = OmniSceneViewCapture.ReleaseCompletionForTesting(
                (_, _) =>
                {
                    callbackCalled = true;
                    Assert.That(OmniSceneViewCapture.IsRunningForTesting, Is.False);
                    throw new InvalidOperationException("completion-contract-sentinel");
                });

            Assert.That(OmniSceneViewCapture.IsRunningForTesting, Is.False);
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => released(true, "test"));
            Assert.That(exception.Message, Is.EqualTo("completion-contract-sentinel"));
            Assert.That(callbackCalled, Is.True);
        }
    }
}
