using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 交点方式(面と視線の交点)の書き換え規則 <see cref="HlslRadialFacePlaneRewrite"/> を、変換器が作った今の写しに当てて確かめます。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-1500-radial-face-plane-depth.md(段階 2)。
    /// </summary>
    public sealed class RadialFacePlaneRewriteTests
    {
        private static string ReadSidecar(string target)
        {
            string path = HlslSidecarMaterializer.DestinationPathFor(target);
            Assume.That(File.Exists(path), Is.True, "奥行き対数補間の写しがまだ作られていない: " + path);
            return File.ReadAllText(path);
        }

        /// <summary>対象の 10 個すべてで、目印が見つかり、交点の計算と補間しない値が入る。</summary>
        [Test]
        public void RewritesEveryTargetSidecar()
        {
            // Produce the pass sources on a clean checkout as well.
            foreach (string shader in new[] { "Lit", "SimpleLit", "BakedLit", "Unlit" })
                RadialTestShaders.Load("Shaders/" + shader + ".shader");
            foreach (string target in HlslRadialFacePlaneRewrite.TargetPassFiles)
            {
                string source = ReadSidecar(target);
                HlslSidecarMaterializer.MaterializeResult result = HlslRadialFacePlaneRewrite.Apply(source, target);
                Assert.That(result.Failed, Is.False, target + ": " + result.FailureReason);
                string text = result.Text;
                Assert.That(text, Does.Contain("nointerpolation float4 omniFacePosition"), target);
                Assert.That(text, Does.Contain("nointerpolation float4 omniFaceRelative"), target);
                Assert.That(text, Does.Contain("OmniFacePlaneVertexValues("), target);
                Assert.That(text, Does.Contain("OmniFacePlaneRasterClip(output.positionCS)"), target);
                Assert.That(text, Does.Contain("outputDepth = OmniFacePlaneDepth(omniFaceHit);"), target);
                Assert.That(Regex.Matches(text, @"TEXCOORD(\d+)").Count, Is.GreaterThan(0), target);
                // TEXCOORD は 31 まで(DX12)。
                foreach (Match m in Regex.Matches(text, @"TEXCOORD(\d+)"))
                    Assert.That(int.Parse(m.Groups[1].Value), Is.LessThanOrEqualTo(31), target);
            }
        }

        /// <summary>照明の位置と視線は、交点があれば交点から作る(色のパス)。</summary>
        [Test]
        public void ForwardLightingUsesIntersection()
        {
            const string target = "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl";
            // 生成器は注釈を付ける前に書き換える。注釈付きの別パスに再適用せず、描画に使う出力を検査する。
            string path = HlslRadialFacePlaneRewrite.DestinationPathFor(target);
            Assert.That(File.Exists(path), Is.True, path);
            string text = File.ReadAllText(path);
            Assert.That(text, Does.Contain("omniFaceValid ? OmniFacePlanePhysicalPosition(omniFaceHit)"));
            Assert.That(text, Does.Contain("omniFaceValid ? OmniFacePlaneViewDirection(omniFaceHit)"));
            Assert.That(text, Does.Contain("input.uv = OMNI_FACE_PLANE_LERP(input, omniFace_uv"));
            Assert.That(text, Does.Contain("input.normalWS = OMNI_FACE_PLANE_LERP(input, omniFace_normalWS"));
        }

        /// <summary>対象外の写しは変えない。</summary>
        [Test]
        public void LeavesNonTargetsUnchanged()
        {
            const string source = "struct Varyings { float4 positionCS : SV_POSITION; };";
            var result = HlslRadialFacePlaneRewrite.Apply(source, "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl");
            Assert.That(result.Failed, Is.False);
            Assert.That(result.Text, Is.EqualTo(source));
        }

        /// <summary>目印が無い写しは失敗にする(黙って奥行き対数補間に戻さない)。</summary>
        [Test]
        public void FailsWhenMarkersAreMissing()
        {
            const string source = "struct Varyings { float4 positionCS : SV_POSITION; };";
            var result = HlslRadialFacePlaneRewrite.Apply(source, HlslRadialFacePlaneRewrite.TargetPassFiles[0]);
            Assert.That(result.Failed, Is.True);
        }

        /// <summary>
        /// Radial 用の Lit で、交点方式の SubShader が奥行き対数補間の SubShader の前に足され、奥行き対数補間の SubShader は元のまま残る。
        /// 交点方式の SubShader だけが写しを読み、DXC と barycentrics を指定する。
        /// </summary>
        [Test]
        public void AddsFacePlaneSubShaderBeforeOriginal()
        {
            string original = File.ReadAllText("Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");
            // 生成物が既に交点方式を含むなら、同じ形の小さいシェーダー(写しを読む SubShader と、読まない SubShader)で確かめる。
            if (original.Contains(HlslRadialFacePlaneRewrite.FacePlaneRoot))
            {
                string sidecar = HlslSidecarMaterializer.DestinationPathFor(HlslRadialFacePlaneRewrite.TargetPassFiles[0]);
                original =
                    "Shader \"Hidden/Omni/Tests/FacePlaneRewrite\"\n{\n" +
                    "    SubShader\n    {\n        Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                    "        Pass\n        {\n            Name \"ForwardLit\"\n            HLSLPROGRAM\n            #pragma target 2.0\n" +
                    "            #include \"" + sidecar + "\"\n            ENDHLSL\n        }\n" +
                    "        Pass\n        {\n            Name \"ShadowCaster\"\n            HLSLPROGRAM\n            ENDHLSL\n        }\n" +
                    "        Pass\n        {\n            Name \"Picking\"\n            HLSLPROGRAM\n" +
                    "            #include \"Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl\"\n            ENDHLSL\n        }\n    }\n" +
                    "    SubShader\n    {\n        Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                    "        Pass\n        {\n            HLSLPROGRAM\n            ENDHLSL\n        }\n    }\n}\n";
            }
            Assert.That(original.Contains(HlslRadialFacePlaneRewrite.FacePlaneRoot), Is.False);
            string patched = HlslRadialFacePlaneRewrite.AddFacePlaneSubShaders(original);
            Assert.That(Regex.Matches(patched, @"^\s*SubShader\b", RegexOptions.Multiline).Count,
                Is.EqualTo(Regex.Matches(original, @"^\s*SubShader\b", RegexOptions.Multiline).Count + 1));
            int face = patched.IndexOf(HlslRadialFacePlaneRewrite.FacePlaneRoot, System.StringComparison.Ordinal);
            int current = patched.IndexOf(HlslSidecarMaterializer.DestinationPathFor(HlslRadialFacePlaneRewrite.TargetPassFiles[0]), System.StringComparison.Ordinal);
            Assert.That(face, Is.GreaterThan(0));
            Assert.That(face, Is.LessThan(current), "交点方式の SubShader が先");
            string first = patched.Substring(0, Regex.Matches(patched, @"^\s*SubShader\b", RegexOptions.Multiline)[1].Index);
            foreach (Match program in Regex.Matches(first, @"(?ms)^[ \t]*HLSLPROGRAM\b.*?^[ \t]*ENDHLSL\b"))
                Assert.That(Regex.Matches(program.Value, @"(?m)^[ \t]*#pragma require barycentrics\b").Count, Is.EqualTo(1),
                    "補助 Pass だけが残って補間側の選択を妨げないこと");
            // DXC の指定は、写しを読む Pass と、交点方式で奥行きを作る選択の Pass にだけ付く。
            Assert.That(Regex.Matches(patched, "#pragma use_dxc").Count, Is.EqualTo(
                Regex.Matches(patched, Regex.Escape(HlslRadialFacePlaneRewrite.FacePlaneRoot)).Count +
                Regex.Matches(patched, "#define OMNI_FACE_PLANE_PICKING 1").Count));
            Assert.That(patched, Does.Contain(original.Substring(original.IndexOf("SubShader", System.StringComparison.Ordinal))), "奥行き対数補間の SubShader は元のまま");
            // 選択の Pass も交点方式で奥行きを作る。
            Assert.That(patched, Does.Contain("#define OMNI_FACE_PLANE_PICKING 1"));
            // 交点方式の SubShader にだけ、ピッカーが方式を見分けるタグが付く。
            Assert.That(Regex.Matches(patched, "\"OmniRadialDepth\" = \"FacePlane\"").Count,
                Is.EqualTo(Regex.Matches(patched, @"^\s*SubShader\b", RegexOptions.Multiline).Count -
                    Regex.Matches(original, @"^\s*SubShader\b", RegexOptions.Multiline).Count));
            // 2 回当てても増えない。
            Assert.That(HlslRadialFacePlaneRewrite.AddFacePlaneSubShaders(patched), Is.EqualTo(patched));
        }
    }
}
