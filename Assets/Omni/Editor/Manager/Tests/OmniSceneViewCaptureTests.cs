using System.IO;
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
    }
}
