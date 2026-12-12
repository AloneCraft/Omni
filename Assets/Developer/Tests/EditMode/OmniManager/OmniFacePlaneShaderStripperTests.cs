using NUnit.Framework;
using UnityEditor;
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
            Assert.That(Omni.Editor.Build.OmniFacePlaneShaderStripper.SupportsFacePlane(ShaderCompilerPlatform.D3D11), Is.True);
            Assert.That(Omni.Editor.Build.OmniFacePlaneShaderStripper.SupportsFacePlane(ShaderCompilerPlatform.D3D12), Is.True);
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

        /// <summary>
        /// 交点方式に要る「画素で 3 頂点の値を読む」(GetAttributeAtVertex)と重心座標(SV_Barycentrics)は、Vulkan 向けにはコンパイルでき、
        /// WebGPU 向けにはコンパイルできない(2026-11-14、Unity 6000.6.8f1)。WebGPU の標準(WGSL)にこの機能は無く、Chrome の実験機能
        /// (chromium_experimental_barycentric_coord)も重心座標だけで、3 頂点の値は読めない。
        /// この試験が落ちたら Unity の WebGPU が対応した可能性があるので、<see cref="Omni.Editor.Build.OmniFacePlaneShaderStripper.SupportsFacePlane"/>
        /// と OmniFacePlaneCapability に WebGPU を足せるか、実機で確かめる。
        /// </summary>
        [Test]
        public void WebGpuCannotCompilePerVertexAttributeReads()
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Developer/Tests/Fixtures/PerVertexAttribute/PerVertexAttributeProbe.shader");
            Assert.That(shader, Is.Not.Null);
            ShaderData.Subshader subshader = ShaderUtil.GetShaderData(shader).GetSubshader(0);
            for (int p = 0; p < subshader.PassCount; p++)
            {
                ShaderData.Pass pass = subshader.GetPass(p);
                Assert.That(pass.CompileVariant(ShaderType.Fragment, new string[0], ShaderCompilerPlatform.Vulkan, UnityEditor.BuildTarget.StandaloneWindows64).Success,
                    Is.True, pass.Name + ": Vulkan では読めるはず(比較の対照)");
                Assert.That(pass.CompileVariant(ShaderType.Fragment, new string[0], ShaderCompilerPlatform.WebGPU, UnityEditor.BuildTarget.WebGL).Success,
                    Is.False, pass.Name + ": WebGPU で読めるようになった。交点方式を WebGPU で使えるか確かめる");
            }
        }
    }
}
