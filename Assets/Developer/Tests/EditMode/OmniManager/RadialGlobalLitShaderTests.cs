using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class RadialGlobalLitShaderTests
    {
        private const string ShaderPath = "Assets/Developer/Verification/Core/Shaders/RadialGlobalLit.shader";

        [Test]
        public void UnityPerMaterial_IsIdenticalInEveryPass()
        {
            // BRG／SRP Batcherは、同じSubShaderのPassごとのUnityPerMaterialの大きさが違うと描画を拒否する
            // （Playerで「UnityPerMaterial CBuffer inconsistent size inside a SubShader」）。
            // Editorでは検出されなかったので、Shaderの原文で揃っていることを固定する。
            string source = File.ReadAllText(Path.GetFullPath(ShaderPath));
            Dictionary<string, string> bodies = CollectUnityPerMaterialBodies(source);
            {
                // 実際に描画へ使う主要なPassは、どれも自前のcbufferを持つ
                foreach (string pass in new[] { "ForwardLit", "ShadowCaster", "DepthOnly", "DepthNormals", "MotionVectors" })
                {
                    Assert.That(bodies.ContainsKey(pass), Is.True, pass + " がUnityPerMaterialを宣言していない");
                }
            }
            {
                // cbufferを持つPassの中身は、Passの間で完全に同じ
                string expected = bodies["ForwardLit"];
                foreach (KeyValuePair<string, string> pair in bodies)
                {
                    Assert.That(pair.Value, Is.EqualTo(expected), pair.Key + " のUnityPerMaterialがForwardLitと違う");
                }
            }
            {
                // LitInput.hlslはURP標準のUnityPerMaterialを持ち込むので、このShaderのPassでは使わない
                Assert.That(source, Does.Not.Contain("Shaders/LitInput.hlsl"));
            }
        }

        private static Dictionary<string, string> CollectUnityPerMaterialBodies(string source)
        {
            var bodies = new Dictionary<string, string>();
            foreach (Match pass in Regex.Matches(
                         source,
                         "Name\\s+\"(?<name>[^\"]+)\"(?<body>.*?)(?=\\bName\\s+\"|\\z)",
                         RegexOptions.Singleline))
            {
                Match cbuffer = Regex.Match(
                    pass.Groups["body"].Value,
                    "CBUFFER_START\\(UnityPerMaterial\\)(?<layout>.*?)CBUFFER_END",
                    RegexOptions.Singleline);
                if (cbuffer.Success)
                {
                    bodies[pass.Groups["name"].Value] = Regex.Replace(cbuffer.Groups["layout"].Value, "\\s+", " ").Trim();
                }
            }

            return bodies;
        }
    }
}
