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

        /// <summary>重心座標を有効にしていない Vulkan でも補助 Pass だけの SubShader を選ばない。</summary>
        [Test]
        public void GeneratedRadialLitKeepsForwardAndDepthPasses()
        {
            UnityEngine.Shader shader = UnityEngine.Shader.Find("Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit");
            Assume.That(shader != null, Is.True, "generated Radial Lit is required");
            Assume.That(OmniFacePlaneCapability.Supported, Is.True, "this check runs on Direct3D 12 or Vulkan");
            var material = new UnityEngine.Material(shader);
            try
            {
                bool facePlane = OmniFacePlaneCapability.UsesFacePlaneSubShader(material);
                TestContext.WriteLine($"api={UnityEngine.SystemInfo.graphicsDeviceType} facePlane={facePlane} passes={material.passCount}");
                if (UnityEngine.SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12)
                    Assert.That(facePlane, Is.True);
                foreach (string pass in new[] { "ForwardLit", "DepthOnly", "DepthNormals", "ShadowCaster" })
                    Assert.That(material.FindPass(pass), Is.GreaterThanOrEqualTo(0), pass);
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
