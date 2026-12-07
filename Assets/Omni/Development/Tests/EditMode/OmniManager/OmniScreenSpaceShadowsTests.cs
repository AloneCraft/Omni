using System.IO;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Build;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// URP の ScreenSpaceShadows Feature を Radial 対応の Shader へ接続する仕組みの検査です。
    /// 元の Shader の形が変わったときに黙って壊れず、Fail Closed することが要点です（URP の版上げの懸念事項）。
    /// </summary>
    public sealed class OmniScreenSpaceShadowsTests
    {
        private const string RadialInclude =
            "#include \"Assets/Omni/Core/Runtime/Sharders/RadialScreenSpaceShadows.hlsl\"";

        private static string ReadUrpSource()
        {
            string path = UnityAssetPathResolver.GetFullPath(OmniScreenSpaceShadowsAdapter.SourceShaderPath);
            Assert.That(File.Exists(path), Is.True, "URP の ScreenSpaceShadows.shader が見つかりません: " + path);
            return File.ReadAllText(path);
        }

        [Test]
        public void Rewrite_RealUrpSource_ReplacesTheThreeAnchorsExactlyOnce()
        {
            string source = ReadUrpSource();
            Assert.That(OmniShaderGenerator.TryRewriteScreenSpaceShadows(source, RadialInclude, out string text), Is.True,
                "URP の形が変わった可能性があります。DevelopmentDocs/URPUpgrade/UrpVersionNotes.md の ScreenSpaceShadows の節を見てください。");
            StringAssert.Contains("Shader \"" + OmniShaderGenerator.ScreenSpaceShadowsShaderName + "\"", text);
            StringAssert.DoesNotContain("Hidden/Universal Render Pipeline/ScreenSpaceShadows", text);
            StringAssert.Contains("OmniRadialScreenShadowsWorldPosition(input.texcoord.xy, deviceDepth, unity_MatrixInvVP)", text);
            StringAssert.DoesNotContain("ComputeWorldSpacePosition(input.texcoord.xy, deviceDepth, unity_MatrixInvVP)", text);
            Assert.That(CountOf(text, RadialInclude), Is.EqualTo(1));
        }

        [Test]
        public void Rewrite_AnchorMissingOrDuplicated_FailsClosed()
        {
            string source = ReadUrpSource();
            const string call = "ComputeWorldSpacePosition(input.texcoord.xy, deviceDepth, unity_MatrixInvVP)";
            const string depthInclude =
                "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl\"";
            {
                // 位置の復元の1行が無い（URP が書き換えた）
                string broken = source.Replace(call, "ComputeWorldSpacePosition(uv, deviceDepth, unity_MatrixInvVP)");
                Assert.That(OmniShaderGenerator.TryRewriteScreenSpaceShadows(broken, RadialInclude, out string text), Is.False);
                Assert.That(text, Is.Null);
            }
            {
                // 同じ行が2回ある（どちらを置き換えるか決められない）
                string doubled = source + "\n" + call + "\n";
                Assert.That(OmniShaderGenerator.TryRewriteScreenSpaceShadows(doubled, RadialInclude, out _), Is.False);
            }
            {
                // include の目印が無い
                string broken = source.Replace(depthInclude, "// removed");
                Assert.That(OmniShaderGenerator.TryRewriteScreenSpaceShadows(broken, RadialInclude, out _), Is.False);
            }
            {
                // Shader 名が違う
                string broken = source.Replace("Hidden/Universal Render Pipeline/ScreenSpaceShadows", "Hidden/Other");
                Assert.That(OmniShaderGenerator.TryRewriteScreenSpaceShadows(broken, RadialInclude, out _), Is.False);
            }
            {
                Assert.That(OmniShaderGenerator.TryRewriteScreenSpaceShadows(string.Empty, RadialInclude, out _), Is.False);
                Assert.That(OmniShaderGenerator.TryRewriteScreenSpaceShadows(null, RadialInclude, out _), Is.False);
            }
        }

        [Test]
        public void RadialHelper_StandardPathKeepsTheUrpReconstruction()
        {
            // Standard の描画では URP 原本と同じ式（ComputeWorldSpacePosition）にならなければ、影が変わってしまう。
            string path = UnityAssetPathResolver.GetFullPath("Assets/Omni/Core/Runtime/Sharders/RadialScreenSpaceShadows.hlsl");
            string hlsl = File.ReadAllText(path);
            StringAssert.Contains("OmniRadialScreenShadowsWorldPosition", hlsl);
            StringAssert.Contains("OmniRadialScreenEnabled()", hlsl);
            StringAssert.Contains("ComputeWorldSpacePosition(", hlsl);
        }

        [Test]
        public void Contract_MatchesTheInstalledUrp()
        {
            Assert.That(OmniScreenSpaceShadowsAdapter.TryValidateContract(out string error), Is.True, error);
        }

        [Test]
        public void HasUnconnectedScreenSpaceShadows_DetectsActiveFeatureWithoutRadialShader()
        {
            Assume.That(OmniScreenSpaceShadowsAdapter.TryValidateContract(out string contractError), Is.True, contractError);
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            var feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(
                typeof(UniversalRendererData).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceShadows"));
            try
            {
                renderer.rendererFeatures.Clear();
                Assert.That(OmniForwardRenderingPathValidator.HasUnconnectedScreenSpaceShadows(renderer), Is.False,
                    "Feature が無ければ検査は通ります。");

                renderer.rendererFeatures.Add(feature);
                Assert.That(OmniScreenSpaceShadowsAdapter.IsScreenSpaceShadows(feature), Is.True);
                feature.SetActive(true);
                Assert.That(OmniForwardRenderingPathValidator.HasUnconnectedScreenSpaceShadows(renderer), Is.True,
                    "Radial 対応の Shader へ接続していない有効な Feature は、ビルドを止める対象です。");

                feature.SetActive(false);
                Assert.That(OmniForwardRenderingPathValidator.HasUnconnectedScreenSpaceShadows(renderer), Is.False,
                    "無効な Feature は描画に使われないので、止めません。");
            }
            finally
            {
                renderer.rendererFeatures.Clear();
                Object.DestroyImmediate(feature);
                Object.DestroyImmediate(renderer);
            }
        }

        [Test]
        public void DescribeScreenSpaceShadowsBuildFailure_NamesTheCauseAndBothFixes()
        {
            string message = OmniForwardRenderingPathValidator.DescribeScreenSpaceShadowsBuildFailure(
                "Main Camera", "Assets/Scenes/A.unity", "PC_High_Renderer");
            StringAssert.Contains("Main Camera", message);
            StringAssert.Contains("Assets/Scenes/A.unity", message);
            StringAssert.Contains("PC_High_Renderer", message);
            StringAssert.Contains("Omni Manager", message);
            StringAssert.Contains("Screen Space Shadows", message);
        }

        private static int CountOf(string text, string value)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(value, index, System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }

            return count;
        }
    }
}
