using NUnit.Framework;
using UnityEditor.Rendering;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 交点方式の SubShader を、Direct3D・Vulkan 以外向けのビルドから取り除く判定(<see cref="Omni.Editor.Build.OmniFacePlaneShaderStripper"/>)。
    /// </summary>
    public sealed class OmniFacePlaneShaderStripperTests
    {
        [Test]
        public void KeepsFacePlaneOnlyForDirect3DAndVulkan()
        {
            Assert.That(Omni.Editor.Build.OmniFacePlaneShaderStripper.SupportsFacePlane(ShaderCompilerPlatform.D3D), Is.True);
            Assert.That(Omni.Editor.Build.OmniFacePlaneShaderStripper.SupportsFacePlane(ShaderCompilerPlatform.Vulkan), Is.True);
            Assert.That(Omni.Editor.Build.OmniFacePlaneShaderStripper.SupportsFacePlane(ShaderCompilerPlatform.WebGPU), Is.False);
            Assert.That(Omni.Editor.Build.OmniFacePlaneShaderStripper.SupportsFacePlane(ShaderCompilerPlatform.Metal), Is.False);
            Assert.That(Omni.Editor.Build.OmniFacePlaneShaderStripper.SupportsFacePlane(ShaderCompilerPlatform.GLES3x), Is.False);
        }

        /// <summary>生成した Radial の Lit では、1 つ目の SubShader が交点方式で、2 つ目(奥行き対数補間)はそうでない。</summary>
        [Test]
        public void FindsTheFacePlaneSubShaderOfGeneratedRadialLit()
        {
            Shader shader = Shader.Find("Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit");
            Assume.That(shader != null, Is.True, "generated Radial Lit is required");
            Assert.That(Omni.Editor.Build.OmniFacePlaneShaderStripper.IsFacePlaneSubShader(shader, 0), Is.True);
            Assert.That(Omni.Editor.Build.OmniFacePlaneShaderStripper.IsFacePlaneSubShader(shader, 1), Is.False);
        }
    }
}
