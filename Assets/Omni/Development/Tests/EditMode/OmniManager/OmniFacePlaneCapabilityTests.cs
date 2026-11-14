using NUnit.Framework;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 交点方式(面と視線の交点)を使えない環境で、理由が分かる文が返ることを確かめます(Geometry Shader は 2026-11-14 に外した)。
    /// </summary>
    public sealed class OmniFacePlaneCapabilityTests
    {
        [Test]
        public void Direct3D12AndVulkanAreSupportedWithOrWithoutGeometryShaders()
        {
            Assert.That(OmniFacePlaneCapability.IsSupported(GraphicsDeviceType.Direct3D12, true), Is.True);
            Assert.That(OmniFacePlaneCapability.IsSupported(GraphicsDeviceType.Vulkan, true), Is.True);
            Assert.That(OmniFacePlaneCapability.IsSupported(GraphicsDeviceType.Direct3D12, false), Is.True);
            Assert.That(OmniFacePlaneCapability.Reason(GraphicsDeviceType.Direct3D12, true, true), Is.Empty);
        }

        /// <summary>この Editor(Direct3D 12)では、生成した Radial の Lit で交点方式の SubShader が選ばれる(材質のタグで直接確かめる)。</summary>
        [Test]
        public void GeneratedRadialLitUsesTheFacePlaneSubShaderOnDirect3D12()
        {
            UnityEngine.Shader shader = UnityEngine.Shader.Find("Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit");
            Assume.That(shader != null, Is.True, "generated Radial Lit is required");
            Assume.That(OmniFacePlaneCapability.Supported, Is.True, "this check runs on Direct3D 12 or Vulkan");
            var material = new UnityEngine.Material(shader);
            try
            {
                Assert.That(OmniFacePlaneCapability.UsesFacePlaneSubShader(material), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void WebGpuAndMetalExplainWhatIsMissing()
        {
            Assert.That(OmniFacePlaneCapability.IsSupported(GraphicsDeviceType.WebGPU, false), Is.False);
            Assert.That(OmniFacePlaneCapability.IsSupported(GraphicsDeviceType.Metal, false), Is.False);
            string webGpu = OmniFacePlaneCapability.Reason(GraphicsDeviceType.WebGPU, false, true);
            StringAssert.Contains("WebGPU", webGpu);
            StringAssert.Contains("barycentrics", webGpu);
            StringAssert.Contains("奥行き対数補間", webGpu);
            StringAssert.Contains("barycentrics", OmniFacePlaneCapability.Reason(GraphicsDeviceType.Metal, false, false));
            StringAssert.Contains("barycentrics", OmniFacePlaneCapability.Reason(GraphicsDeviceType.Direct3D11, true, true));
        }
    }
}
