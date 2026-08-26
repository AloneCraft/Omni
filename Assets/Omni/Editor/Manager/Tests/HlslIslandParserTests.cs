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

        private static string ReadSource(string logicalPath)
        {
            string full = Path.GetFullPath(logicalPath);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }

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

            // 頂点側: output.shadowCoord = GetShadowCoord(vertexInput);
            FunctionDecl litPassVertex = FindFunction(doc, src, "LitPassVertex");
            Assert.IsNotNull(litPassVertex, "LitPassVertex が見つかりませんでした。");
            AssignStmt vertexAssign = FindAssignmentToLastPart(litPassVertex.Statements, src, "shadowCoord");
            Assert.IsNotNull(vertexAssign,
                "LitPassVertex 内に shadowCoord への代入が見つかりませんでした（対象の1つが" +
                "不透明ランへ落ちてしまっている可能性があります）。");
            Assert.IsTrue(HlslIslandParser.TryParseCallExpr(src, vertexAssign.RhsSpan, out CallExpr vertexCall),
                "頂点側 shadowCoord の右辺が呼び出し式として解釈できませんでした。");
            Assert.IsTrue(AccessPathEndsWith(src, vertexCall.Callee, "GetShadowCoord"),
                "頂点側 shadowCoord の右辺呼び出しが GetShadowCoord ではありません。");

            // フラグメント側（カスケード時）: inputData.shadowCoord = TransformWorldToShadowCoord(inputData.positionWS);
            FunctionDecl initializeInputData = FindFunction(doc, src, "InitializeInputData");
            Assert.IsNotNull(initializeInputData, "InitializeInputData が見つかりませんでした。");
            AssignStmt fragAssign = FindAssignmentToLastPart(initializeInputData.Statements, src, "shadowCoord");
            Assert.IsNotNull(fragAssign,
                "InitializeInputData 内に shadowCoord への代入が見つかりませんでした。");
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

        /// <summary>アクセス連鎖の最後の部分だけを見て代入文を探します。
        /// <c>input.shadowCoord</c> と <c>input.interpolated.shadowCoord</c> の両方を
        /// 同じ規則で拾えることが、複数シェーダーfamilyへ一般化する上での要です。</summary>
        private static AssignStmt FindAssignmentToLastPart(List<HlslNode> statements, string src, string name)
        {
            foreach (HlslNode stmt in statements)
                if (stmt is AssignStmt a && a.Lhs.Parts.Count > 0 &&
                    SpanEquals(src, a.Lhs.Parts[a.Lhs.Parts.Count - 1], name))
                    return a;
            return null;
        }

        private static bool AccessPathEndsWith(string src, AccessPath path, string name) =>
            path.Parts.Count > 0 && SpanEquals(src, path.Parts[path.Parts.Count - 1], name);

        private static bool SpanEquals(string src, ShaderLab.TextSpan span, string word) =>
            span.Length == word.Length &&
            string.CompareOrdinal(src, span.Start, word, 0, word.Length) == 0;
    }
}
