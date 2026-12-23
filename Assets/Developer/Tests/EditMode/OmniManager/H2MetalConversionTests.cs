using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// H2 の深度を書くシェーダーと、読み戻すシェーダーを Metal の言語へ変換できることを確かめます。
    /// 変換だけの確認です。Mac の実機で正しく動くことは示しません。
    /// </summary>
    public sealed class H2MetalConversionTests
    {
        private const string Shaders = "Assets/Omni/Core/Runtime/Sharders/";

        [TestCase("Shaders/Lit.shader", true)]
        [TestCase("Shaders/Unlit.shader", true)]
        [TestCase(Shaders + "RadialGlobalLit.shader", true)]
        [TestCase(Shaders + "CameraPerspectiveDepthCopy.shader", true)]
        [TestCase(Shaders + "PhysicalDepthColorCopy.shader", false)]
        public void ConvertsToMetal(string path, bool writesDepth)
        {
            Shader shader = path.StartsWith("Assets/") ? AssetDatabase.LoadAssetAtPath<Shader>(path) : RadialTestShaders.Load(path);
            Assert.That(shader, Is.Not.Null, path);
            ShaderData data = ShaderUtil.GetShaderData(shader);
            var errors = new StringBuilder();
            int converted = 0, depthWriters = 0;
            for (int s = 0; s < data.SubshaderCount; s++)
            {
                // 交点方式は Metal では選ばれないので、ビルドから取り除く。
                if (Omni.Editor.Build.OmniFacePlaneShaderStripper.IsFacePlaneSubShader(shader, s)) continue;
                ShaderData.Subshader subshader = data.GetSubshader(s);
                for (int p = 0; p < subshader.PassCount; p++)
                {
                    ShaderData.Pass pass = subshader.GetPass(p);
                    foreach (ShaderType stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                    {
                        if (!pass.HasShaderStage(stage)) continue;
                        ShaderData.VariantCompileInfo info = pass.CompileVariant(stage, new string[0], ShaderCompilerPlatform.Metal, BuildTarget.StandaloneOSX);
                        if (!info.Success)
                        {
                            errors.AppendLine($"{s}/{pass.Name}/{stage}: {string.Join(" | ", info.Messages.Select(m => m.severity + " " + m.message + " " + m.file + ":" + m.line))}");
                            continue;
                        }
                        converted++;
                        string text = Encoding.ASCII.GetString(info.ShaderData);
                        if (stage == ShaderType.Fragment && text.Contains("[[ depth(")) depthWriters++;
                    }
                }
            }
            Debug.Log($"H2_METAL {path} converted={converted} depthWriters={depthWriters} errors={errors}");
            Assert.That(errors.ToString(), Is.Empty);
            Assert.That(converted, Is.GreaterThan(0));
            if (writesDepth) Assert.That(depthWriters, Is.GreaterThan(0), "画素で深度を書く命令が、変換後の Metal のコードに見つからない");
        }
    }
}
