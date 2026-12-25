using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 照明を受ける VFX（URP Lit の出力）の写しが、写像後のラスタ位置ではなく、物理の位置で照明することを確かめます。
    /// 位置を差し替える定義（<c>TransformPositionVFXToWorld</c> など）は <c>RadialVfxInject.hlsl</c> にあり、中身は
    /// <see cref="RadialVfxPhysicalLightingContractTests"/> が確かめます。ここでは、それが生成されたシェーダーの全部のパスで、
    /// 位置を使う所より先に読み込まれることを見ます。順番が逆だと、エラーにならないまま写像後の位置で照明します。
    /// </summary>
    public sealed class OmniVfxCopyLightingTests
    {
        private const string Samples = "Assets/Developer/Verification/Core/Generated/VFX/Modules/";
        private const string VfxCommon = "com.unity.visualeffectgraph/Shaders/VFXCommon.hlsl\"";

        [TestCase("14_URPLitQuad.vfx")]
        [TestCase("15_URPLitMesh.vfx")]
        [TestCase("16_URPLitQuadStrip.vfx")]
        public void 写しのLitは物理の位置で照明する(string sample)
        {
            string source = Samples + sample;
            Assert.That(RadialVfxBackend.GenerateForAssetPaths(new[] { source }, out string error), Is.True, error);

            int litPasses = 0;
            foreach ((string name, string code) in ReadPasses(OmniVfxCopyLedger.GetCopyPath(source)))
            {
                int common = code.IndexOf(VfxCommon, StringComparison.Ordinal);
                int block = code.IndexOf("OmniVfxCopyBlock.hlsl", StringComparison.Ordinal);
                int firstUse = code.IndexOf("TransformPositionVFXTo", StringComparison.Ordinal);
                Assert.That(common, Is.GreaterThanOrEqualTo(0), name);
                Assert.That(block, Is.GreaterThan(common), name + ": 対数の処理は VFXCommon.hlsl の後に読み込む");
                if (firstUse >= 0) Assert.That(firstUse, Is.GreaterThan(block), name + ": 位置を使う前に差し替える");
                if (code.IndexOf("VFXGetInputData(", StringComparison.Ordinal) >= 0 ||
                    code.IndexOf("VFXLitPixelOutput.hlsl", StringComparison.Ordinal) >= 0) litPasses++;
            }

            Assert.That(litPasses, Is.GreaterThan(0), "前提: 照明を計算するパスがある");
        }

        private static IEnumerable<(string Name, string Code)> ReadPasses(string path)
        {
            foreach (Shader shader in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Shader>())
            {
                ShaderData data = ShaderUtil.GetShaderData(shader);
                for (int subshader = 0; subshader < data.SerializedSubshaderCount; subshader++)
                {
                    ShaderData.Subshader block = data.GetSerializedSubshader(subshader);
                    for (int index = 0; index < block.PassCount; index++)
                        yield return (shader.name + "/" + block.GetPass(index).Name, block.GetPass(index).SourceCode ?? string.Empty);
                }
            }
        }
    }
}
