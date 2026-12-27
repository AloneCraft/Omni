using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.ShaderLab;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// HLSL 島パーサー（Phase 1）の上に立つ、読み取り専用の構造的クエリ（Phase 2）を検証します。
    /// <para>
    /// 目的は「同じマッチング規則が、書き方の異なる複数のシェーダーfamily
    /// （Lit / SimpleLit / Particles / SpeedTree / Terrain）へ本当に一般化するか」を、
    /// 一切書き換えずに確認することです。ここで一般化を確認できて初めて、
    /// Phase 3以降の書き換え（サイドカー生成・実座標への差し替え）に進む価値があります。
    /// </para>
    /// <para>
    /// 期待値の表は、導入済みの URP 17.7 の実ファイルで数えた、影の座標への代入の数です。
    /// 17.7 は <c>条件 ? 呼び出し : 別の値</c> の形で代入するので、右辺に呼び出しを含む代入を数えます。
    /// 画素側は、頂点の補間子を使う構成と使わない構成の 2 つの <c>#if</c> 分岐があるため 2 になります。
    /// </para>
    /// </summary>
    [TestFixture]
    public class HlslRewriteQueriesTests
    {
        private const string UrpShaders = "Packages/com.unity.render-pipelines.universal/Shaders/";

        private sealed class Expectation
        {
            internal readonly string Path;
            internal readonly int GetShadowCoordCount;
            internal readonly int TransformWorldToShadowCoordCount;
            internal readonly bool IsShaderLabFile;

            internal Expectation(string path, int getCount, int transformCount, bool isShaderLabFile = false)
            {
                Path = path;
                GetShadowCoordCount = getCount;
                TransformWorldToShadowCoordCount = transformCount;
                IsShaderLabFile = isShaderLabFile;
            }
        }

        private static readonly Expectation[] Expectations =
        {
            new(UrpShaders + "LitForwardPass.hlsl", 1, 2),
            new(UrpShaders + "LitGBufferPass.hlsl", 1, 2),
            new(UrpShaders + "SimpleLitForwardPass.hlsl", 1, 2),
            new(UrpShaders + "SimpleLitGBufferPass.hlsl", 1, 2),
            new(UrpShaders + "Particles/ParticlesLitForwardPass.hlsl", 1, 2),
            new(UrpShaders + "Particles/ParticlesLitGbufferPass.hlsl", 1, 2),
            new(UrpShaders + "Particles/ParticlesSimpleLitForwardPass.hlsl", 1, 2),
            new(UrpShaders + "Particles/ParticlesSimpleLitGBufferPass.hlsl", 1, 2),
            new(UrpShaders + "Nature/SpeedTree7Passes.hlsl", 1, 0),
            new(UrpShaders + "Nature/SpeedTree7BillboardPasses.hlsl", 1, 0),
            new(UrpShaders + "Nature/SpeedTree7CommonPasses.hlsl", 0, 2),
            // SpeedTree8Passes.hlsl の subsurface の経路にも TransformWorldToShadowCoord があるが、
            // ローカル変数の宣言と初期化であり、既存のメンバへの代入文ではないため数えない。
            new(UrpShaders + "Nature/SpeedTree8Passes.hlsl", 1, 2),
            new(UrpShaders + "Terrain/TerrainLitPasses.hlsl", 1, 2),
            // 頂点側 output.ShadowCoords / フラグメント側 inputData.shadowCoord と
            // 左辺の綴りが割れている実例（下の専用テストで別途確認）。
            new(UrpShaders + "Terrain/TerrainDetailLitPasses.hlsl", 1, 2),
            new(UrpShaders + "Terrain/WavingGrassPasses.hlsl", 1, 2),
            // ShaderLab でラップされた .shader ファイル直書きの実例。フラグメント側の
            // カスケード分岐そのものを持たないため TransformWorldToShadowCoord は 0。
            new(UrpShaders + "Terrain/TerrainDetailLit.shader", 1, 0, isShaderLabFile: true),
        };

        private static string ReadSource(string logicalPath) => Omni.Editor.Manager.Tests.TestSourceText.ReadOrNull(logicalPath);

        [Test]
        public void ShadowCoordCallSites_MatchExpectedCounts_AcrossShaderFamilies()
        {
            var failures = new List<string>();
            int checkedFiles = 0;

            foreach (Expectation exp in Expectations)
            {
                string src = ReadSource(exp.Path);
                if (src == null)
                {
                    failures.Add($"{exp.Path}: ファイルが見つかりません（URPバージョン差の可能性）。");
                    continue;
                }
                checkedFiles++;

                (int getCount, int transformCount, bool malformed) =
                    exp.IsShaderLabFile ? CountSitesInShaderLabFile(src) : CountSitesInPlainHlsl(src);

                if (malformed)
                {
                    failures.Add($"{exp.Path}: 島パーサーが Malformed を報告しました。");
                    continue;
                }

                if (getCount != exp.GetShadowCoordCount)
                    failures.Add($"{exp.Path}: GetShadowCoord 呼び出し数が期待と不一致" +
                                 $"（期待 {exp.GetShadowCoordCount}, 実際 {getCount}）。");

                if (transformCount != exp.TransformWorldToShadowCoordCount)
                    failures.Add($"{exp.Path}: TransformWorldToShadowCoord 呼び出し数が期待と不一致" +
                                 $"（期待 {exp.TransformWorldToShadowCoordCount}, 実際 {transformCount}）。");
            }

            Assert.Greater(checkedFiles, 0,
                "コーパスを1件も読めていません。インストール済みURPのパス構成を確認してください。");

            if (failures.Count > 0)
                Assert.Fail("shadowCoord 呼び出しサイトの検出数が期待と異なるファイルがあります:\n" +
                            string.Join("\n", failures));
        }

        /// <summary>
        /// 左辺のメンバ名（<c>shadowCoord</c> か <c>ShadowCoords</c> か）に依存しない設計が、
        /// 実際に両方の綴りを同一ファイル内で拾えていることをピンポイントで確認します。
        /// これが「複数シェーダーfamilyへ一般化する」の技術的な核です。
        /// </summary>
        [Test]
        public void TerrainDetailLitPasses_MatchesBothShadowCoordSpellings()
        {
            string src = ReadSource(UrpShaders + "Terrain/TerrainDetailLitPasses.hlsl");
            Assume.That(src, Is.Not.Null, "TerrainDetailLitPasses.hlsl が見つかりません。");

            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            Assert.IsFalse(doc.Malformed, "TerrainDetailLitPasses.hlsl の解析が Malformed になりました。");

            List<AssignStmt> vertSites = FindAssignmentsContainingCall(doc, src, "GetShadowCoord");
            List<AssignStmt> fragSites = FindAssignmentsContainingCall(doc, src, "TransformWorldToShadowCoord");

            Assert.AreEqual(1, vertSites.Count, "GetShadowCoord のサイト数が期待と異なります。");
            Assert.AreEqual(2, fragSites.Count, "TransformWorldToShadowCoord のサイト数が期待と異なります。");

            Assert.IsTrue(LastPartIs(src, vertSites[0].Lhs, "ShadowCoords"),
                "頂点側の左辺が ShadowCoords（複数形）ではありませんでした。");
            foreach (AssignStmt site in fragSites)
                Assert.IsTrue(LastPartIs(src, site.Lhs, "shadowCoord"),
                    "フラグメント側の左辺が shadowCoord（単数形）ではありませんでした。");
        }

        /// <summary>
        /// ガード合成（<see cref="HlslRewriteQueries.DeriveGuardText"/>）が、頂点の補間子を使う分岐と
        /// 使わない分岐（<c>#else</c>）で、互いに逆の条件を作ることを、導入済みの LitForwardPass.hlsl で確認します。
        /// </summary>
        [Test]
        public void DeriveGuardText_ProducesComplementaryGuards_ForLitForwardPass()
        {
            string src = ReadSource(UrpShaders + "LitForwardPass.hlsl");
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            Assert.IsFalse(doc.Malformed);

            List<AssignStmt> vertSites = FindAssignmentsContainingCall(doc, src, "GetShadowCoord");
            List<AssignStmt> fragSites = FindAssignmentsContainingCall(doc, src, "TransformWorldToShadowCoord");
            Assert.AreEqual(1, vertSites.Count);
            Assert.AreEqual(2, fragSites.Count);

            // ファイル全体のヘッダガードの条件も合成に含まれるので、補間子の条件の部分だけを見る。
            const string uses = "(USE_VERTEX_SHADOW_COORD_INTERPOLATOR)";
            string vertGuard = HlslRewriteQueries.DeriveGuardText(vertSites[0].Region, src);
            string interpolated = HlslRewriteQueries.DeriveGuardText(fragSites[0].Region, src);
            string recomputed = HlslRewriteQueries.DeriveGuardText(fragSites[1].Region, src);

            StringAssert.Contains(uses, vertGuard);
            StringAssert.DoesNotContain("!" + uses, vertGuard);
            Assert.AreEqual(vertGuard, interpolated,
                "補間子を書く頂点側と、読む画素側の条件が違います。");
            Assert.AreEqual(vertGuard.Replace(uses, "!" + uses), recomputed,
                "#else 側の条件が、補間子を使う条件の否定になっていません。");
        }

        /// <summary>
        /// 書き換えに使う検索は、右辺の全体が呼び出し 1 つの代入だけを返すこと。条件つきの式まで返すと、
        /// 残りの式を見落としたまま書き換えてしまいます。
        /// </summary>
        [Test]
        public void FindAssignmentsWithCallNamed_ReturnsOnlyWholeRightSideCalls()
        {
            const string src =
                "void F()\n{\n" +
                "    output.shadowCoord = GetShadowCoord(vertexInput);\n" +
                "    output.ShadowCoords = GetShadowCoord(vertexInput);\n" +
                "    output.shadowCoord = Available() ? GetShadowCoord(vertexInput) : float4(0, 0, 0, 0);\n" +
                "    output.shadowCoord = OtherCall(vertexInput);\n" +
                "}\n";
            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            Assert.IsFalse(doc.Malformed);

            List<AssignStmt> sites = HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, "GetShadowCoord");

            Assert.AreEqual(2, sites.Count);
            Assert.IsTrue(LastPartIs(src, sites[0].Lhs, "shadowCoord"));
            Assert.IsTrue(LastPartIs(src, sites[1].Lhs, "ShadowCoords"));
            Assert.AreEqual(3, FindAssignmentsContainingCall(doc, src, "GetShadowCoord").Count);
        }

        // ── 補助 ────────────────────────────────────────────────────

        /// <summary>右辺のどこかで <paramref name="calleeName"/> を呼ぶ代入文を、書かれた順に返します。</summary>
        private static List<AssignStmt> FindAssignmentsContainingCall(
            HlslDocument doc, string src, string calleeName)
        {
            var result = new List<AssignStmt>();
            foreach (HlslNode item in doc.Items)
            {
                if (item is not FunctionDecl fn) continue;
                foreach (HlslNode stmt in fn.Statements)
                    if (stmt is AssignStmt a &&
                        Regex.IsMatch(a.RhsSpan.Of(src), @"\b" + calleeName + @"\s*\("))
                        result.Add(a);
            }
            return result;
        }

        private static (int getCount, int transformCount, bool malformed) CountSitesInPlainHlsl(string src)
        {
            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            if (doc.Malformed) return (0, 0, true);

            int get = FindAssignmentsContainingCall(doc, src, "GetShadowCoord").Count;
            int transform = FindAssignmentsContainingCall(doc, src, "TransformWorldToShadowCoord").Count;
            return (get, transform, false);
        }

        private static (int getCount, int transformCount, bool malformed) CountSitesInShaderLabFile(string src)
        {
            if (!ShaderLabParser.TryParse(src, out ShaderLabDocument slDoc, out _, out _))
                return (0, 0, true);

            int get = 0, transform = 0;
            foreach (ProgramNode program in EnumeratePrograms(slDoc))
            {
                if (program.IsIncludeBlock) continue;

                HlslDocument hlslDoc = HlslIslandParser.Parse(src, program.Body.Start, program.Body.End);
                if (hlslDoc.Malformed) return (0, 0, true);

                get += FindAssignmentsContainingCall(hlslDoc, src, "GetShadowCoord").Count;
                transform += FindAssignmentsContainingCall(hlslDoc, src, "TransformWorldToShadowCoord").Count;
            }
            return (get, transform, false);
        }

        private static IEnumerable<ProgramNode> EnumeratePrograms(ShaderLabDocument doc)
        {
            foreach (ProgramNode p in doc.Shader.IncludeBlocks) yield return p;
            foreach (SubShaderNode sub in doc.Shader.SubShaders)
            {
                foreach (ProgramNode p in sub.IncludeBlocks) yield return p;
                foreach (PassNode pass in sub.Passes)
                {
                    foreach (ProgramNode p in pass.IncludeBlocks) yield return p;
                    foreach (ProgramNode p in pass.Programs) yield return p;
                }
            }
        }

        private static bool LastPartIs(string src, AccessPath path, string name)
        {
            if (path.Parts.Count == 0) return false;
            TextSpan last = path.Parts[path.Parts.Count - 1];
            return last.Length == name.Length &&
                   string.CompareOrdinal(src, last.Start, name, 0, name.Length) == 0;
        }
    }
}
