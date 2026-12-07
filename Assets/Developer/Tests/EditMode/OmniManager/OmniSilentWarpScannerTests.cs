using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Manager.AiConversion;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.ShaderLab;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自作 Shader の機械判定 J3（黙って未ワープになる書き方の検出）の純粋な部分を、Unity のアセットなしで検証します。
    /// ファイルは <see cref="IShaderFileSystem"/> の代わりの偽物で渡します。
    /// </summary>
    [TestFixture]
    public sealed class OmniSilentWarpScannerTests
    {
        private const string ShaderPath = "Assets/Scan/Test.shader";

        private sealed class FakeFileSystem : IShaderFileSystem
        {
            internal readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public bool Exists(string logicalPath) => logicalPath != null && Files.ContainsKey(logicalPath);

            public string ReadAllText(string logicalPath) =>
                logicalPath != null && Files.TryGetValue(logicalPath, out string text) ? text : null;

            public bool IsEngineInclude(string rawIncludePath) => false;
        }

        private static OmniSilentWarpScanner.ScanOptions UserFilesUnderAssets(ISet<string> approved = null) =>
            new OmniSilentWarpScanner.ScanOptions
            {
                IsUserOwnedInclude = path => path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase),
                ApprovedFingerprints = approved,
            };

        /// <summary>Pass 1 つの Shader を作ります。<paramref name="body"/> が HLSLPROGRAM の中身です。</summary>
        private static string PassShader(string body, string lightMode = "UniversalForward", string pipelineTag = "UniversalPipeline")
        {
            return "Shader \"Scan/Test\" { SubShader { Tags { \"RenderPipeline\" = \"" + pipelineTag + "\" }\n" +
                   "Pass { Name \"P\" Tags { \"LightMode\" = \"" + lightMode + "\" }\nHLSLPROGRAM\n" + body + "\nENDHLSL }\n} }";
        }

        private static List<OmniJudgeSilentHit> Scan(string text, FakeFileSystem fs = null, ISet<string> approved = null)
        {
            return OmniSilentWarpScanner.Scan(ShaderPath, text, fs ?? new FakeFileSystem(), UserFilesUnderAssets(approved));
        }

        // ── Scan: 検出するパターン ──

        [TestCase("float4 c = mul(UNITY_MATRIX_VP, float4(p, 1));", OmniSilentWarpScanner.PatternMulVp)]
        [TestCase("float4 c = mul( UNITY_MATRIX_VP , float4(p, 1));", OmniSilentWarpScanner.PatternMulVp)]
        [TestCase("float4 c = mul(UNITY_MATRIX_MVP, float4(p, 1));", OmniSilentWarpScanner.PatternMulMvp)]
        [TestCase("float4 c = mul(unity_MatrixVP, float4(p, 1));", OmniSilentWarpScanner.PatternMulMatrixVp)]
        [TestCase("float4 c = mul(float4(p, 1), UNITY_MATRIX_VP);", OmniSilentWarpScanner.PatternMulVpSecond)]
        [TestCase("float4 c = mul(float4(Foo(p), 1), UNITY_MATRIX_MVP);", OmniSilentWarpScanner.PatternMulMvpSecond)]
        [TestCase("float4 c = UnityObjectToClipPos(v);", OmniSilentWarpScanner.PatternObjectToClipPos)]
        [TestCase("VertexPositionInputs i = GetParticleVertexPositionInputs(p);", OmniSilentWarpScanner.PatternParticleInputs)]
        [TestCase("float4 c = TransformWorldToHClip(TransformObjectToWorld(p));", OmniSilentWarpScanner.PatternWorldToHClip)]
        public void Scan_DetectsPattern(string statement, string pattern)
        {
            List<OmniJudgeSilentHit> hits = Scan(PassShader("void F(){\n" + statement + "\n}"));
            Assert.That(hits.Count, Is.EqualTo(1), statement);
            Assert.That(hits[0].pattern, Is.EqualTo(pattern));
            Assert.That(hits[0].file, Is.EqualTo(ShaderPath));
            Assert.That(hits[0].pass, Does.Contain("P"));
            Assert.That(hits[0].fingerprint, Has.Length.EqualTo(64));
            Assert.That(hits[0].approved, Is.False);
        }

        /// <summary>乗っ取れる呼び出し（TransformObjectToHClip／GetVertexPositionInputs）と、行列を別の用途で使う形は検出しません。</summary>
        [TestCase("float4 c = TransformObjectToHClip(p);")]
        [TestCase("VertexPositionInputs i = GetVertexPositionInputs(p);")]
        [TestCase("float4x4 m = UNITY_MATRIX_V; float3 d = mul(m, float4(p, 0)).xyz;")]
        [TestCase("float x = mul(unity_ObjectToWorld, float4(p, 1)).x;")]
        public void Scan_DoesNotFlagSupportedCallsOrOtherMatrices(string statement)
        {
            Assert.That(Scan(PassShader("void F(){\n" + statement + "\n}")), Is.Empty, statement);
        }

        /// <summary>#define の本文も調べます（マクロ経由のクリップ変換を見落とさない）。</summary>
        [Test]
        public void Scan_DetectsPatternInsideDefineBody()
        {
            List<OmniJudgeSilentHit> hits = Scan(PassShader("#define TO_CLIP(p) mul(UNITY_MATRIX_VP, float4(p, 1))\nfloat4 F(float3 p){ return TO_CLIP(p); }"));
            Assert.That(hits.Count, Is.EqualTo(1));
            Assert.That(hits[0].pattern, Is.EqualTo(OmniSilentWarpScanner.PatternMulVp));
        }

        // ── Scan: コメント・文字列 ──

        [Test]
        public void Scan_IgnoresCommentsAndStrings()
        {
            string body = "// mul(UNITY_MATRIX_VP, p)\n" +
                          "/* TransformWorldToHClip(p) */\n" +
                          "/* multi\n line UnityObjectToClipPos(v) */\n" +
                          "#pragma message \"TransformWorldToHClip(\"\n" +
                          "void F(){ int s = 0; // GetParticleVertexPositionInputs(p)\n }";
            Assert.That(Scan(PassShader(body)), Is.Empty);
        }

        // ── Scan: ShadowCaster／Meta の除外 ──

        [TestCase("ShadowCaster")]
        [TestCase("Meta")]
        [TestCase("shadowcaster")]
        public void Scan_ExemptsShadowCasterAndMeta(string lightMode)
        {
            string body = "float4 F(float3 p){ return TransformWorldToHClip(p); }";
            Assert.That(Scan(PassShader(body, lightMode)), Is.Empty, lightMode);
            Assert.That(Scan(PassShader(body, "UniversalForward")).Count, Is.EqualTo(1));
        }

        /// <summary>同じ Shader に ShadowCaster と Forward があれば、Forward 側の検出だけが残ります。</summary>
        [Test]
        public void Scan_OnlyNonExemptPassesOfOneShaderAreReported()
        {
            string shader = "Shader \"Scan/Test\" { SubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                "Pass { Name \"Shadow\" Tags { \"LightMode\" = \"ShadowCaster\" }\nHLSLPROGRAM\nfloat4 S(float3 p){ return TransformWorldToHClip(p); }\nENDHLSL }\n" +
                "Pass { Name \"Fwd\" Tags { \"LightMode\" = \"UniversalForward\" }\nHLSLPROGRAM\nfloat4 F(float3 p){ return TransformWorldToHClip(p); }\nENDHLSL }\n} }";
            List<OmniJudgeSilentHit> hits = Scan(shader);
            Assert.That(hits.Count, Is.EqualTo(1));
            Assert.That(hits[0].pass, Does.Contain("Fwd"));
            Assert.That(hits[0].pass, Does.Not.Contain("Shadow"));
        }

        // ── Scan: Shader Graph が書き出した ShaderLab ──

        [Test]
        public void Scan_DoesNotFlagTransformWorldToHClipInShaderGraphOutput()
        {
            string body = "float4 F(float3 p){ return TransformWorldToHClip(p); }\nfloat4 G(float3 p){ return UnityObjectToClipPos(p); }";
            string graphGenerated = PassShader(body).Replace("Shader \"Scan/Test\"", "Shader \"Shader Graphs/Exported\"");
            List<OmniJudgeSilentHit> hits = Scan(graphGenerated);
            Assert.That(hits.Select(hit => hit.pattern), Is.EquivalentTo(new[] { OmniSilentWarpScanner.PatternObjectToClipPos }),
                "TransformWorldToHClip だけが検出から外れ、他のパターンは残る");
        }

        [Test]
        public void IsShaderGraphGenerated()
        {
            {
                // 書き出しの名前
                Assert.That(OmniSilentWarpScanner.IsShaderGraphGenerated("Shader \"Shader Graphs/Foo\" { }"), Is.True);
            }
            {
                // カスタムエディタ
                Assert.That(OmniSilentWarpScanner.IsShaderGraphGenerated("CustomEditorForRenderPipeline \"UnityEditor.ShaderGraphLitGUI\""), Is.True);
            }
            {
                // 普通の手書き
                Assert.That(OmniSilentWarpScanner.IsShaderGraphGenerated(PassShader("float x;")), Is.False);
                Assert.That(OmniSilentWarpScanner.IsShaderGraphGenerated(null), Is.False);
            }
        }

        // ── Scan: HLSLINCLUDE ──

        [Test]
        public void Scan_ChecksHlslIncludeBlocksAtEveryScope()
        {
            string bodyHit = "float4 F(float3 p){ return mul(UNITY_MATRIX_VP, float4(p, 1)); }";
            // Shader スコープ
            string atShader = "Shader \"Scan/Test\" {\nHLSLINCLUDE\n" + bodyHit + "\nENDHLSL\nSubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                "Pass { Tags { \"LightMode\" = \"UniversalForward\" }\nHLSLPROGRAM\nvoid Main(){}\nENDHLSL }\n} }";
            // SubShader スコープ
            string atSubShader = "Shader \"Scan/Test\" { SubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\nHLSLINCLUDE\n" + bodyHit + "\nENDHLSL\n" +
                "Pass { Tags { \"LightMode\" = \"UniversalForward\" }\nHLSLPROGRAM\nvoid Main(){}\nENDHLSL }\n} }";
            // Pass スコープ
            string atPass = "Shader \"Scan/Test\" { SubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                "Pass { Tags { \"LightMode\" = \"UniversalForward\" }\nHLSLINCLUDE\n" + bodyHit + "\nENDHLSL\nHLSLPROGRAM\nvoid Main(){}\nENDHLSL }\n} }";
            foreach (string shader in new[] { atShader, atSubShader, atPass })
            {
                List<OmniJudgeSilentHit> hits = Scan(shader);
                Assert.That(hits.Count, Is.EqualTo(1), shader);
                Assert.That(hits[0].pattern, Is.EqualTo(OmniSilentWarpScanner.PatternMulVp));
            }
        }

        /// <summary>全ての Pass が除外対象なら、HLSLINCLUDE の中の検出も報告しません。</summary>
        [Test]
        public void Scan_HlslIncludeOnlyReachingExemptPassesIsNotReported()
        {
            string shader = "Shader \"Scan/Test\" {\nHLSLINCLUDE\nfloat4 F(float3 p){ return TransformWorldToHClip(p); }\nENDHLSL\n" +
                "SubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                "Pass { Tags { \"LightMode\" = \"ShadowCaster\" }\nHLSLPROGRAM\nvoid Main(){}\nENDHLSL }\n} }";
            Assert.That(Scan(shader), Is.Empty);
        }

        /// <summary>共有部（HLSLINCLUDE）の頂点フックの呼び出しは、本体の先頭へ入るフックが届かないので検出します。Pass 本体の呼び出しは検出しません。</summary>
        [TestCase("GetVertexPositionInputs", "@HLSLINCLUDE:GetVertexPositionInputs")]
        [TestCase("TransformObjectToHClip", "@HLSLINCLUDE:TransformObjectToHClip")]
        public void Scan_DetectsHookCallInsideHlslIncludeButNotInPassBody(string symbol, string pattern)
        {
            string call = "float4 F(float3 p){ return " + symbol + "(p).positionCS; }";
            string inInclude = "Shader \"Scan/Test\" {\nHLSLINCLUDE\n" + call + "\nENDHLSL\nSubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                "Pass { Tags { \"LightMode\" = \"UniversalForward\" }\nHLSLPROGRAM\nvoid Main(){}\nENDHLSL }\n} }";
            List<OmniJudgeSilentHit> hits = Scan(inInclude);
            Assert.That(hits.Count, Is.EqualTo(1));
            Assert.That(hits[0].pattern, Is.EqualTo(pattern));

            Assert.That(Scan(PassShader(call)), Is.Empty, "Pass 本体の呼び出しは変換器が乗っ取るので検出しない");
        }

        // ── Scan: 届く include ──

        [Test]
        public void Scan_ChecksReachableUserIncludes()
        {
            var fs = new FakeFileSystem();
            fs.Files["Assets/Scan/Helper.hlsl"] = "#include \"Nested.hlsl\"\nfloat4 H(float3 p){ return 0; }";
            fs.Files["Assets/Scan/Nested.hlsl"] = "float4 N(float3 p){\n  return mul(UNITY_MATRIX_VP, float4(p, 1));\n}";
            List<OmniJudgeSilentHit> hits = Scan(PassShader("#include \"Helper.hlsl\"\nvoid Main(){}"), fs);
            Assert.That(hits.Count, Is.EqualTo(1));
            Assert.That(hits[0].file, Is.EqualTo("Assets/Scan/Nested.hlsl"));
            Assert.That(hits[0].line, Is.EqualTo(2));
            Assert.That(hits[0].pass, Does.Contain("P"));
        }

        [Test]
        public void Scan_IncludeReachedOnlyByExemptPassIsNotReported()
        {
            var fs = new FakeFileSystem();
            fs.Files["Assets/Scan/ShadowOnly.hlsl"] = "float4 S(float3 p){ return TransformWorldToHClip(p); }";
            Assert.That(Scan(PassShader("#include \"ShadowOnly.hlsl\"\nvoid Main(){}", "ShadowCaster"), fs), Is.Empty);
            Assert.That(Scan(PassShader("#include \"ShadowOnly.hlsl\"\nvoid Main(){}", "UniversalForward"), fs).Count, Is.EqualTo(1));
        }

        /// <summary>利用者のファイルでない include（URP の package など）は読まず、そこから先も辿りません。</summary>
        [Test]
        public void Scan_DoesNotReadNonUserIncludes()
        {
            var fs = new FakeFileSystem();
            fs.Files["Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"] =
                "float4 C(float3 p){ return mul(UNITY_MATRIX_VP, float4(p, 1)); }";
            Assert.That(Scan(PassShader("#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\nvoid Main(){}"), fs),
                Is.Empty);
        }

        [Test]
        public void Scan_IncludeInsideHlslIncludeAlsoGetsHookCheck()
        {
            var fs = new FakeFileSystem();
            fs.Files["Assets/Scan/Verts.hlsl"] = "float4 V(float3 p){ return GetVertexPositionInputs(p).positionCS; }";
            string shader = "Shader \"Scan/Test\" {\nHLSLINCLUDE\n#include \"Verts.hlsl\"\nENDHLSL\nSubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                "Pass { Tags { \"LightMode\" = \"UniversalForward\" }\nHLSLPROGRAM\nvoid Main(){}\nENDHLSL }\n} }";
            List<OmniJudgeSilentHit> hits = Scan(shader, fs);
            Assert.That(hits.Count, Is.EqualTo(1));
            Assert.That(hits[0].file, Is.EqualTo("Assets/Scan/Verts.hlsl"));
            Assert.That(hits[0].pattern, Is.EqualTo("@HLSLINCLUDE:GetVertexPositionInputs"));
        }

        // ── Scan: URP が使う SubShader だけ ──

        [Test]
        public void Scan_IgnoresBuiltInFallbackSubShaderAfterUrpSubShader()
        {
            string shader = "Shader \"Scan/Test\" {\n" +
                "SubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\nPass { Tags { \"LightMode\" = \"UniversalForward\" }\nHLSLPROGRAM\nvoid Main(){}\nENDHLSL }\n}\n" +
                "SubShader { Pass { CGPROGRAM\nfloat4 B(float4 v){ return UnityObjectToClipPos(v); }\nENDCG }\n}\n}";
            Assert.That(Scan(shader), Is.Empty);
        }

        [Test]
        public void SelectUrpSubShaders()
        {
            ShaderLabDocument Parse(string text)
            {
                Assert.IsTrue(ShaderLabParser.TryParse(text, out ShaderLabDocument document, out string error, out _), error);
                return document;
            }

            string Sub(string tag) => "SubShader { " + (tag == null ? "" : "Tags { \"RenderPipeline\" = \"" + tag + "\" } ") + "Pass { } }\n";
            string Shader(params string[] subs) => "Shader \"S\" {\n" + string.Join("", subs) + "}";
            List<int> Indices(string text) => OmniSilentWarpScanner.SelectUrpSubShaders(Parse(text)).Select(sub => sub.Index).ToList();

            {
                // URP のタグが先頭: 後ろのタグ無し（Built-in 予備）は使われない
                Assert.That(Indices(Shader(Sub("UniversalPipeline"), Sub(null))), Is.EqualTo(new List<int> { 0 }));
            }
            {
                // タグ無しが URP より前: URP は先頭のタグ無しを使うので、そちらも対象
                Assert.That(Indices(Shader(Sub(null), Sub("UniversalPipeline"))), Is.EqualTo(new List<int> { 0, 1 }));
            }
            {
                // 他のパイプラインを名指しした SubShader は対象外
                Assert.That(Indices(Shader(Sub("HDRenderPipeline"), Sub("UniversalPipeline"))), Is.EqualTo(new List<int> { 1 }));
            }
            {
                // URP のタグが無ければ、他のパイプラインを名指ししていない全て
                Assert.That(Indices(Shader(Sub(null), Sub("HDRenderPipeline"))), Is.EqualTo(new List<int> { 0 }));
                Assert.That(Indices(Shader(Sub("HDRenderPipeline"))), Is.Empty);
            }
        }

        // ── 指紋・承認 ──

        [Test]
        public void Fingerprint_IsStableAcrossWhitespaceCommentsAndLineMoves()
        {
            string statement = "float4 c = mul(UNITY_MATRIX_VP, float4(p, 1));";
            string original = PassShader("float4 F(float3 p){\n" + statement + "\nreturn c;}");
            string reformatted = PassShader("// 先頭のコメント\n\n\nfloat4 F(float3 p){\n  float4   c =   mul( UNITY_MATRIX_VP,\n  float4(p, 1) ); /* 末尾 */\nreturn c;}");
            string first = Scan(original).Single().fingerprint;
            OmniJudgeSilentHit moved = Scan(reformatted).Single();
            Assert.That(moved.fingerprint, Is.EqualTo(first));
            Assert.That(moved.line, Is.Not.EqualTo(Scan(original).Single().line), "行が動いても指紋は変わらない");
        }

        [Test]
        public void Fingerprint_ChangesWithStatementOrPattern()
        {
            string a = Scan(PassShader("float4 F(float3 p){ return mul(UNITY_MATRIX_VP, float4(p, 1)); }")).Single().fingerprint;
            string differentStatement = Scan(PassShader("float4 F(float3 p){ return mul(UNITY_MATRIX_VP, float4(p * 2, 1)); }")).Single().fingerprint;
            string differentPattern = Scan(PassShader("float4 F(float3 p){ return mul(unity_MatrixVP, float4(p, 1)); }")).Single().fingerprint;
            Assert.That(differentStatement, Is.Not.EqualTo(a));
            Assert.That(differentPattern, Is.Not.EqualTo(a));
        }

        [Test]
        public void Scan_MarksApprovedHits()
        {
            string shader = PassShader("float4 F(float3 p){ return mul(UNITY_MATRIX_VP, float4(p, 1)); }\nfloat4 G(float3 p){ return UnityObjectToClipPos(p); }");
            List<OmniJudgeSilentHit> hits = Scan(shader);
            Assert.That(hits.Count, Is.EqualTo(2));
            Assert.That(hits.All(hit => !hit.approved), Is.True);

            string toApprove = hits.First(hit => hit.pattern == OmniSilentWarpScanner.PatternMulVp).fingerprint;
            List<OmniJudgeSilentHit> afterApproval = Scan(shader, null, new HashSet<string> { toApprove });
            Assert.That(afterApproval.Single(hit => hit.pattern == OmniSilentWarpScanner.PatternMulVp).approved, Is.True);
            Assert.That(afterApproval.Single(hit => hit.pattern == OmniSilentWarpScanner.PatternObjectToClipPos).approved, Is.False);
        }

        // ── 境界 ──

        [Test]
        public void Scan_ReturnsEmptyForUnparsableOrEmptyText()
        {
            Assert.That(Scan(string.Empty), Is.Empty);
            Assert.That(Scan("not a shader"), Is.Empty);
            Assert.That(Scan(null), Is.Empty);
        }

        [Test]
        public void Scan_ReportsHitsSortedByFileAndLine()
        {
            var fs = new FakeFileSystem();
            fs.Files["Assets/Scan/Z.hlsl"] = "float4 Z(float3 p){ return UnityObjectToClipPos(p); }";
            string shader = PassShader("#include \"Z.hlsl\"\nfloat4 B(float3 p){ return TransformWorldToHClip(p); }\nfloat4 A(float3 p){ return UnityObjectToClipPos(p); }");
            List<OmniJudgeSilentHit> hits = Scan(shader, fs);
            Assert.That(hits.Count, Is.EqualTo(3));
            Assert.That(hits.Select(hit => hit.file).ToList(), Is.Ordered.Using<string>(StringComparer.Ordinal));
            Assert.That(hits.Where(hit => hit.file == ShaderPath).Select(hit => hit.line).ToList(), Is.Ordered);
        }

        [Test]
        public void DefaultIsUserOwnedInclude()
        {
            Assert.That(OmniSilentWarpScanner.DefaultIsUserOwnedInclude("Assets/My/X.hlsl"), Is.True);
            Assert.That(OmniSilentWarpScanner.DefaultIsUserOwnedInclude("Packages/com.verasl.water-system/Shaders/X.hlsl"), Is.True);
            Assert.That(OmniSilentWarpScanner.DefaultIsUserOwnedInclude("Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"), Is.False);
            Assert.That(OmniSilentWarpScanner.DefaultIsUserOwnedInclude("Assets/Radial/User/X.hlsl"), Is.False);
            Assert.That(OmniSilentWarpScanner.DefaultIsUserOwnedInclude(Omni.OmniProductPaths.Combine("Runtime/Sharders/RadialInject.hlsl")), Is.False);
            Assert.That(OmniSilentWarpScanner.DefaultIsUserOwnedInclude(null), Is.False);
            Assert.That(OmniSilentWarpScanner.DefaultIsUserOwnedInclude("UnityCG.cginc"), Is.False);
        }

        [Test]
        public void IsExemptLightMode()
        {
            Assert.That(OmniSilentWarpScanner.IsExemptLightMode("ShadowCaster"), Is.True);
            Assert.That(OmniSilentWarpScanner.IsExemptLightMode(" Meta "), Is.True);
            Assert.That(OmniSilentWarpScanner.IsExemptLightMode("UniversalForward"), Is.False);
            Assert.That(OmniSilentWarpScanner.IsExemptLightMode(null), Is.False);
            Assert.That(OmniSilentWarpScanner.IsExemptLightMode(string.Empty), Is.False);
        }
    }
}
