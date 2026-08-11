using System.Collections.Generic;
using System.IO;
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
    /// 期待値の表は、インストール済み URP の実ファイルへ <c>grep</c> を当てて
    /// 個別に裏取り済みです（サブエージェントの報告を鵜呑みにしていません）。
    /// SpeedTree8 だけ <c>TransformWorldToShadowCoord</c> 呼び出しが2箇所あり、
    /// うち1箇所（subsurface 経路）は #if チェーンの対になっていない独立した
    /// ローカル変数宣言です。これは Phase 2 の単純な「呼び出し名で探す」規則が
    /// 意図的に両方とも拾う——「対になっているかどうか」の判定は Phase 5 の
    /// R-SHADOW-FRAG 規則の仕事であり、ここでは関与しません。
    /// </para>
    /// </summary>
    [TestFixture]
    public class HlslRewriteRuleTests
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
            new(UrpShaders + "LitForwardPass.hlsl", 1, 1),
            new(UrpShaders + "LitGBufferPass.hlsl", 1, 1),
            new(UrpShaders + "SimpleLitForwardPass.hlsl", 1, 1),
            new(UrpShaders + "SimpleLitGBufferPass.hlsl", 1, 1),
            new(UrpShaders + "Particles/ParticlesLitForwardPass.hlsl", 1, 1),
            new(UrpShaders + "Particles/ParticlesLitGBufferPass.hlsl", 1, 1),
            new(UrpShaders + "Particles/ParticlesSimpleLitForwardPass.hlsl", 1, 1),
            new(UrpShaders + "Particles/ParticlesSimpleLitGBufferPass.hlsl", 1, 1),
            new(UrpShaders + "Nature/SpeedTree7Passes.hlsl", 1, 0),
            new(UrpShaders + "Nature/SpeedTree7BillboardPasses.hlsl", 1, 0),
            new(UrpShaders + "Nature/SpeedTree7CommonPasses.hlsl", 0, 1),
            // SpeedTree8Passes.hlsl:457 にも TransformWorldToShadowCoord 呼び出しがもう1箇所
            // あるが（subsurface 経路）、"float4 shadowCoord = TransformWorldToShadowCoord(...);"
            // という＜ローカル変数の宣言＋初期化＞であって既存メンバへの代入文ではないため、
            // AssignStmt しか見ない本規則は意図的に非対応（計画の非目標§9のSpeedTree8の
            // 制約そのもの）。ここでの期待値1は「対になっている side だけを見つける」という
            // 設計の正しい帰結であり、取りこぼしではない。
            new(UrpShaders + "Nature/SpeedTree8Passes.hlsl", 1, 1),
            new(UrpShaders + "Terrain/TerrainLitPasses.hlsl", 1, 1),
            // 頂点側 output.ShadowCoords / フラグメント側 inputData.shadowCoord と
            // 左辺の綴りが割れている実例（下の専用テストで別途確認）。
            new(UrpShaders + "Terrain/TerrainDetailLitPasses.hlsl", 1, 1),
            new(UrpShaders + "Terrain/WavingGrassPasses.hlsl", 1, 1),
            // ShaderLab でラップされた .shader ファイル直書きの実例。フラグメント側の
            // カスケード分岐そのものを持たないため TransformWorldToShadowCoord は 0。
            new(UrpShaders + "Terrain/TerrainDetailLit.shader", 1, 0, isShaderLabFile: true),
        };

        private static string ReadSource(string logicalPath)
        {
            string full = Path.GetFullPath(logicalPath);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }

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

            List<AssignStmt> vertSites =
                HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, "GetShadowCoord");
            List<AssignStmt> fragSites =
                HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, "TransformWorldToShadowCoord");

            Assert.AreEqual(1, vertSites.Count, "GetShadowCoord のサイト数が期待と異なります。");
            Assert.AreEqual(1, fragSites.Count, "TransformWorldToShadowCoord のサイト数が期待と異なります。");

            Assert.IsTrue(LastPartIs(src, vertSites[0].Lhs, "ShadowCoords"),
                "頂点側の左辺が ShadowCoords（複数形）ではありませんでした。");
            Assert.IsTrue(LastPartIs(src, fragSites[0].Lhs, "shadowCoord"),
                "フラグメント側の左辺が shadowCoord（単数形）ではありませんでした。");
        }

        /// <summary>
        /// ガード合成（<see cref="HlslRewriteQueries.DeriveGuardText"/>）が、頂点側
        /// （<c>REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR</c>）とフラグメント側
        /// （その否定 かつ <c>MAIN_LIGHT_CALCULATE_SHADOWS</c>）で相補的なテキストを
        /// 合成できていることを、実際の LitForwardPass.hlsl で確認します。
        /// </summary>
        [Test]
        public void DeriveGuardText_ProducesComplementaryGuards_ForLitForwardPass()
        {
            string src = ReadSource(UrpShaders + "LitForwardPass.hlsl");
            Assume.That(src, Is.Not.Null, "LitForwardPass.hlsl が見つかりません。");

            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            Assert.IsFalse(doc.Malformed);

            List<AssignStmt> vertSites =
                HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, "GetShadowCoord");
            List<AssignStmt> fragSites =
                HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, "TransformWorldToShadowCoord");
            Assert.AreEqual(1, vertSites.Count);
            Assert.AreEqual(1, fragSites.Count);

            string vertGuard = HlslRewriteQueries.DeriveGuardText(vertSites[0].Region, src);
            string fragGuard = HlslRewriteQueries.DeriveGuardText(fragSites[0].Region, src);

            // LitForwardPass.hlsl 全体がファイル冒頭のヘッダガード
            // （#ifndef UNIVERSAL_FORWARD_LIT_PASS_INCLUDED）で包まれているため、
            // 合成されたガードにはそれも含まれる（これは正しい——実際にその条件下でしか
            // コンパイルされない）。ここで確認したいのは「肝心の
            // REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR 自体が否定されずに現れているか」
            // だけなので、その部分文字列だけを狙い撃ちで見る。
            StringAssert.Contains("(defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR))", vertGuard,
                "頂点側ガードに REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR の肯定形が見当たりません。");

            StringAssert.Contains("!(defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR))", fragGuard,
                "フラグメント側ガードに REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR の否定形が見当たりません。");
            StringAssert.Contains("MAIN_LIGHT_CALCULATE_SHADOWS", fragGuard);
        }

        // ── 補助 ────────────────────────────────────────────────────

        private static (int getCount, int transformCount, bool malformed) CountSitesInPlainHlsl(string src)
        {
            HlslDocument doc = HlslIslandParser.Parse(src, 0, src.Length);
            if (doc.Malformed) return (0, 0, true);

            int get = HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, "GetShadowCoord").Count;
            int transform =
                HlslRewriteQueries.FindAssignmentsWithCallNamed(doc, src, "TransformWorldToShadowCoord").Count;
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

                get += HlslRewriteQueries.FindAssignmentsWithCallNamed(hlslDoc, src, "GetShadowCoord").Count;
                transform +=
                    HlslRewriteQueries.FindAssignmentsWithCallNamed(hlslDoc, src, "TransformWorldToShadowCoord")
                        .Count;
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
