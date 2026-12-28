using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// URP TerrainLit の依存 Shader 閉包を、実際の package source と独立した小さな ShaderLab
    /// 入力の両方で検証します。TerrainData や Scene を保存しない EditMode 回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniTerrainShaderClosureGeneratorTests
    {
        /// <summary>
        /// 生成した TerrainLit.shader は、元の本文（LF）と注入した行（この環境の改行）が混ざり、Unity の ShaderImporter が
        /// 改行の混在と inconsistent result の警告を出していた（取り込み試験: CRLF 52 行・LF 356 行）。
        /// 書き込みは、この環境の改行1種類にそろえた本文で行う。
        /// </summary>
        [Test]
        public void LineEndings_MixedText_IsNormalizedToOneKindWithoutChangingTheLines()
        {
            string normalized = OmniShaderGenerator.NormalizeLineEndings("a\nb\r\nc\rd\n");

            bool hasCrLf = normalized.Contains("\r\n");
            bool hasLoneLf = System.Text.RegularExpressions.Regex.IsMatch(normalized, "(?<!\r)\n");
            Assert.That(hasCrLf && hasLoneLf, Is.False, "改行が混在している");
            Assert.That(normalized.Replace("\r\n", "\n").Split('\n'), Is.EqualTo(new[] { "a", "b", "c", "d", "" }));
        }

        /// <summary>
        /// 依存参照の書換えは UsePass/Dependency の値だけに限定し、コメントや Property の表示名を
        /// 変更してはいけません。文字列置換で HLSL やコメントを壊す回帰を防ぎます。
        /// </summary>
        [Test]
        public void ReferenceRewrite_OnlyChangesShaderLabReferenceArguments()
        {
            const string picking = "Hidden/Nature/Terrain/Utilities/PICKING";
            const string generatedPicking = "Omni/Radial/Tests/Terrain/ScenePickingPass";
            const string basePass = "Hidden/Universal Render Pipeline/Terrain/Lit (Base Pass)";
            const string generatedBase = "Omni/Radial/Tests/Terrain/Base";
            string source =
                "// UsePass \"" + picking + "\" must stay a comment.\n" +
                "Shader \"Tests/Terrain\"\n" +
                "{\n" +
                "    Properties { _Title(\"" + picking + "\", Float) = 0 }\n" +
                "    SubShader { UsePass \"" + picking + "\" }\n" +
                "    Dependency \"BaseMapShader\" = \"" + basePass + "\"\n" +
                "}\n";
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { picking, generatedPicking },
                { basePass, generatedBase },
            };

            bool rewritten = OmniTerrainShaderClosureGenerator.TryRewriteReferencesForTests(
                source,
                replacements,
                new[] { picking, basePass },
                out string output,
                out string[] missing);

            Assert.IsTrue(rewritten);
            Assert.IsEmpty(missing);
            StringAssert.Contains("// UsePass \"" + picking + "\" must stay a comment.", output);
            StringAssert.Contains("_Title(\"" + picking + "\", Float)", output);
            StringAssert.Contains("UsePass \"" + generatedPicking + "\"", output);
            StringAssert.Contains("Dependency \"BaseMapShader\" = \"" + generatedBase + "\"", output);
        }

        /// <summary>
        /// URP が必須の Dependency を削除・改名した場合は、部分的に書き換えた出力を返さず
        /// fail-closed にします。これにより既存 Terrain Material の原子的な適用判定を守ります。
        /// </summary>
        [Test]
        public void ReferenceRewrite_MissingRequiredReference_FailsWithoutReturningPartialText()
        {
            const string required = "Hidden/Universal Render Pipeline/Terrain/Lit (Add Pass)";
            const string source =
                "Shader \"Tests/Terrain\" { SubShader { UsePass \"Tests/Unrelated/Pass\" } }";
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { required, "Omni/Radial/Tests/Terrain/Add" },
            };

            bool rewritten = OmniTerrainShaderClosureGenerator.TryRewriteReferencesForTests(
                source,
                replacements,
                new[] { required },
                out string output,
                out string[] missing);

            Assert.IsFalse(rewritten);
            Assert.AreEqual(source, output, "必須依存不足時に部分的な書換えを返してはいけません。");
            CollectionAssert.AreEqual(new[] { required }, missing);
        }

        /// <summary>
        /// 現在の URP 17.x TerrainLit 実ソースをメモリ上で閉包生成し、Add/Base/Basemap と
        /// Picking/Selection を Base にも配置し、TerrainLit への逆参照を作らないことを確認します。
        /// </summary>
        [Test]
        public void CurrentUrpTerrainClosure_RewritesEveryRequiredReference()
        {
            Dictionary<string, string> sources = ReadCurrentTerrainSources();

            TerrainShaderClosureResult result =
                OmniTerrainShaderClosureGenerator.BuildInMemoryForTests(sources, out Dictionary<string, string> outputs);

            Assert.That(result.Status, Is.EqualTo(TerrainShaderClosureStatus.Ready),
                string.Join("\n", result.Diagnostics));
            Assert.That(result.SchemaVersion, Is.EqualTo(TerrainShaderClosureResult.CurrentSchemaVersion));
            Assert.That(result.SourceFingerprint, Is.Not.Empty);
            Assert.That(result.GeneratedPaths, Has.Length.EqualTo(4));

            string terrainLit = outputs[OmniTerrainShaderClosureGenerator.TerrainLitSourcePath];
            string terrainBase = outputs[OmniTerrainShaderClosureGenerator.TerrainLitBaseSourcePath];
            string generatedLit = OmniTerrainShaderClosureGenerator.GetGeneratedShaderNameForSource(
                OmniTerrainShaderClosureGenerator.TerrainLitSourcePath);
            string generatedAdd = OmniTerrainShaderClosureGenerator.GetGeneratedShaderNameForSource(
                OmniTerrainShaderClosureGenerator.TerrainLitAddSourcePath);
            string generatedBase = OmniTerrainShaderClosureGenerator.GetGeneratedShaderNameForSource(
                OmniTerrainShaderClosureGenerator.TerrainLitBaseSourcePath);
            string generatedBasemap = OmniTerrainShaderClosureGenerator.GetGeneratedShaderNameForSource(
                OmniTerrainShaderClosureGenerator.TerrainLitBasemapGenSourcePath);

            StringAssert.Contains("\"" + generatedAdd + "\"", terrainLit);
            StringAssert.Contains("\"" + generatedBase + "\"", terrainLit);
            StringAssert.Contains("\"" + generatedBasemap + "\"", terrainLit);
            StringAssert.DoesNotContain(
                "UsePass \"" + generatedLit + "/ScenePickingPass\"",
                terrainLit,
                "TerrainLit は同一 Shader を UsePass 参照してはいけません。");
            StringAssert.Contains("Name \"ScenePickingPass\"", terrainLit);
            StringAssert.Contains("ClipHoles(input.uv);", terrainLit);
            Assert.That(Regex.Matches(terrainLit, @"#pragma multi_compile_fragment __ _ALPHATEST_ON\b").Count,
                Is.EqualTo(1), "TerrainLit の Picking は共通ブロックの穴キーワードを継承する。");
            StringAssert.Contains("#pragma multi_compile_local _ _NORMALMAP", terrainLit);
            StringAssert.Contains("#pragma multi_compile_local_fragment _ _MASKMAP", terrainLit);
            StringAssert.DoesNotContain(
                OmniTerrainShaderClosureGenerator.NativeTerrainPickingReference,
                WithoutLineComments(terrainLit),
                "生成後 TerrainLit が native Picking Shader へ戻ってはいけません。");

            StringAssert.DoesNotContain("UsePass \"" + generatedLit + "/", terrainBase);
            StringAssert.Contains("Name \"ScenePickingPass\"", terrainBase);
            StringAssert.Contains("Name \"SceneSelectionPass\"", terrainBase);
            StringAssert.Contains("ClipHoles(input.uv);", terrainBase);
            Assert.That(Regex.Matches(terrainBase, @"#pragma multi_compile_fragment __ _ALPHATEST_ON\b").Count,
                Is.EqualTo(1), "TerrainLitBase の Picking は移植先の穴キーワードを継承する。");
            StringAssert.DoesNotContain(OmniTerrainShaderClosureGenerator.NativeTerrainPickingReference, WithoutLineComments(terrainBase));
            StringAssert.DoesNotContain(
                OmniTerrainShaderClosureGenerator.NativeTerrainSelectionReference,
                WithoutLineComments(terrainBase),
                "Base Pass は自身の Selection パスを持つ必要があります。");
        }

        /// <summary>変換器は、外した行を理由つきの注釈として残します。働く行だけを検査します。</summary>
        private static string WithoutLineComments(string shader) => Regex.Replace(shader, @"//[^\r\n]*", string.Empty);

        /// <summary>
        /// 4 依存のうち1本でも読めなければ出力辞書は空のまま失敗し、生成物を部分適用できない
        /// 結果を返すことを確認します。
        /// </summary>
        [Test]
        public void InMemoryClosure_MissingDependency_IsFailClosedAndReturnsNoOutputs()
        {
            Dictionary<string, string> sources = ReadCurrentTerrainSources();
            sources.Remove(OmniTerrainShaderClosureGenerator.TerrainLitBaseSourcePath);

            TerrainShaderClosureResult result =
                OmniTerrainShaderClosureGenerator.BuildInMemoryForTests(sources, out Dictionary<string, string> outputs);

            Assert.That(result.Status, Is.EqualTo(TerrainShaderClosureStatus.MissingDependency));
            CollectionAssert.Contains(
                result.MissingDependencies,
                OmniTerrainShaderClosureGenerator.TerrainLitBaseSourcePath);
            Assert.IsEmpty(outputs, "依存不足時に部分的な生成出力を返してはいけません。");
        }

        private static Dictionary<string, string> ReadCurrentTerrainSources()
        {
            string[] paths =
            {
                OmniTerrainShaderClosureGenerator.TerrainLitSourcePath,
                OmniTerrainShaderClosureGenerator.TerrainLitAddSourcePath,
                OmniTerrainShaderClosureGenerator.TerrainLitBaseSourcePath,
                OmniTerrainShaderClosureGenerator.TerrainLitBasemapGenSourcePath,
            };
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < paths.Length; i++)
            {
                string fullPath = UnityAssetPathResolver.GetFullPath(paths[i]);
                Assert.IsTrue(File.Exists(fullPath), "URP Terrain source が見つかりません: " + paths[i]);
                result.Add(paths[i], File.ReadAllText(fullPath));
            }

            return result;
        }
    }
}
