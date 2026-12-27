using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// HLSL 島パーサー（<see cref="HlslIslandParser"/>）のラウンドトリップ契約を検証します。
    /// <para>
    /// これは対数レンダリングの「影が歩くと動く」不具合を根本修正するための、
    /// 構造的シェーダー書き換えエンジンの Phase 1（書き換えを一切行わず、パーサーが
    /// 実在の URP ソースを1バイトも失わず・重複させずに解析できるかだけを見る段階）です。
    /// ここが通らなければ、以降の構造的マッチング・書き換えは土台から間違っています
    /// （安く・早く気付くための関門）。
    /// </para>
    /// </summary>
    [TestFixture]
    public class HlslIslandParserTests
    {
        /// <summary>
        /// 実際に書き換え対象となる家系（Lit/SimpleLit/Particles/SpeedTree/Terrain）の
        /// フォワードパス・GBufferパスに加え、マクロを多用する共有ライブラリも含めた、
        /// 意図的に多様なコーパスです。
        /// </summary>
        private static readonly string[] CorpusFiles =
        {
            "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/LitGBufferPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitGBufferPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLitForwardPass.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesInput.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8Passes.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Passes.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitPasses.hlsl",
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitInput.hlsl",
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl",
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl",
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl",
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl",
            "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl",
            "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl",
            "Packages/com.unity.render-pipelines.core/ShaderLibrary/SpaceTransforms.hlsl",
        };

        private static string ReadSource(string logicalPath) => Omni.Editor.Manager.Tests.TestSourceText.ReadOrNull(logicalPath);

        // ── Phase 1 の関門 ──────────────────────────────────────────

        [Test]
        public void Parser_RoundTripsWholeCorpus_PreservesEveryByte()
        {
            var failures = new List<string>();
            int parsed = 0;

            foreach (string path in CorpusFiles)
            {
                string src = ReadSource(path);
                if (src == null)
                {
                    failures.Add($"{path}: ファイルが見つかりません（URPバージョン差の可能性。" +
                                 "コーパスから外すか、新しいパスへ更新してください）。");
                    continue;
                }

                parsed++;
                HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);

                if (doc.Malformed)
                {
                    failures.Add($"{path}: Malformed=true（{string.Join(" / ", doc.Notes)}）");
                    continue;
                }

                if (!HlslIslandParser.TryVerifyRoundTrip(doc, out string detail))
                    failures.Add($"{path}: {detail}");
            }

            Assert.Greater(parsed, 0,
                "コーパスを1件も読めていません。インストール済みURPのパス構成を確認してください。");

            if (failures.Count > 0)
                Assert.Fail("ラウンドトリップに失敗したファイルがあります:\n" + string.Join("\n", failures));
        }

        // ── 個別の頑健性 ────────────────────────────────────────────

        [Test]
        public void Parser_PreservesMacroMembers_InVaryingsStruct()
        {
            string src = ReadSource("Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl");
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            Assert.IsFalse(doc.Malformed, "LitForwardPass.hlsl の解析が Malformed になりました。");

            StructDecl varyings = FindStruct(doc, src, "Varyings");
            Assert.IsNotNull(varyings, "Varyings 構造体が見つかりませんでした。");

            bool foundShadowCoordMember = false;
            bool foundOpaqueOrMacroMember = false;
            foreach (HlslNode member in varyings.Members)
            {
                if (member is StructMember sm && !sm.IsMacroMember &&
                    SpanEquals(src, sm.NameSpan, "shadowCoord"))
                {
                    foundShadowCoordMember = true;
                    Assert.IsTrue(sm.HasSemantic, "shadowCoord メンバにセマンティクスがありません。");
                }

                // DECLARE_LIGHTMAP_OR_SH(...) 等のマクロメンバ、UNITY_VERTEX_OUTPUT_STEREO
                // 等の裸のマクロは、いずれかの形で（StructMember.IsMacroMember か
                // OpaqueSpanNode か）壊さずに保持できていればよい。
                if ((member is StructMember macroMember && macroMember.IsMacroMember) ||
                    member is OpaqueSpanNode)
                {
                    foundOpaqueOrMacroMember = true;
                }
            }

            Assert.IsTrue(foundShadowCoordMember,
                "Varyings.shadowCoord が通常のメンバとして認識されませんでした。");
            Assert.IsTrue(foundOpaqueOrMacroMember,
                "DECLARE_LIGHTMAP_OR_SH / UNITY_VERTEX_OUTPUT_STEREO 相当のマクロメンバが" +
                "見当たりません（不透明ランとしてでも保持されているべきです）。");
        }

        [Test]
        public void Parser_FindsShadowCoordAssignments_InLitForwardPass()
        {
            string src = ReadSource("Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl");
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            Assert.IsFalse(doc.Malformed, "LitForwardPass.hlsl の解析が Malformed になりました。");

            // URP 17.7 は「補間子が使えるか」を条件つきの式で選ぶ。呼び出しは式の一部なので、
            // 代入として見つかり、右辺の範囲に呼び出しを含むことを確かめる。
            FunctionDecl litPassVertex = FindFunction(doc, src, "LitPassVertex");
            Assert.IsNotNull(litPassVertex, "LitPassVertex が見つかりませんでした。");
            AssertShadowCoordAssignments(src, litPassVertex, "GetShadowCoord", 1);

            // 画素側は、補間子を使う構成と使わない構成の 2 つの #if 分岐にある。
            FunctionDecl initializeInputData = FindFunction(doc, src, "InitializeInputData");
            Assert.IsNotNull(initializeInputData, "InitializeInputData が見つかりませんでした。");
            AssertShadowCoordAssignments(src, initializeInputData, "TransformWorldToShadowCoord", 2);
        }

        private static void AssertShadowCoordAssignments(
            string src, FunctionDecl function, string calleeName, int expectedCount)
        {
            List<HlslNode> assignments = function.Statements.FindAll(node =>
                node is AssignStmt assign && AccessPathEndsWith(src, assign.Lhs, "shadowCoord"));
            Assert.AreEqual(expectedCount, assignments.Count,
                "shadowCoord への代入の数が違います（代入が不透明ランへ落ちた可能性があります）。");
            foreach (HlslNode node in assignments)
            {
                ShaderLab.TextSpan rhs = ((AssignStmt)node).RhsSpan;
                StringAssert.Contains(calleeName + "(", rhs.Of(src));
                // 右辺の一部だけを「呼び出し 1 つ」と読むと、条件つきの式の残りを壊して書き換えてしまう。
                Assert.IsFalse(HlslIslandParser.TryParseCallExpr(src, rhs, out _),
                    "条件つきの式を、呼び出し 1 つの式と読み違えています: " + rhs.Of(src));
            }
        }

        // ── 補助 ────────────────────────────────────────────────────

        private static StructDecl FindStruct(HlslDocument doc, string src, string name)
        {
            foreach (HlslNode item in doc.Items)
                if (item is StructDecl sd && SpanEquals(src, sd.NameSpan, name))
                    return sd;
            return null;
        }

        private static FunctionDecl FindFunction(HlslDocument doc, string src, string name)
        {
            foreach (HlslNode item in doc.Items)
                if (item is FunctionDecl fd && SpanEquals(src, fd.NameSpan, name))
                    return fd;
            return null;
        }

        /// <summary>アクセス連鎖の最後の部分だけを見ます。
        /// <c>input.shadowCoord</c> と <c>input.interpolated.shadowCoord</c> の両方を
        /// 同じ規則で拾えることが、複数シェーダーfamilyへ一般化する上での要です。</summary>
        private static bool AccessPathEndsWith(string src, AccessPath path, string name) =>
            path.Parts.Count > 0 && SpanEquals(src, path.Parts[path.Parts.Count - 1], name);

        private static bool SpanEquals(string src, ShaderLab.TextSpan span, string word) =>
            span.Length == word.Length &&
            string.CompareOrdinal(src, span.Start, word, 0, word.Length) == 0;
    }
}
