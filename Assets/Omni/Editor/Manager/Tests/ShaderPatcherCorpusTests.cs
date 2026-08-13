using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using Omni.Editor.Manager.Radial;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// プロジェクトの実シェーダー全件に対して、パス単位の判定結果が期待どおりであることを
    /// 確認します。上流（URP / ShaderGraph）が呼び出し経路を変えると、必ずここが落ちます。
    /// <para>
    /// 個々の規則（R1〜R9）の単体テストは scratchpad のヘッドレス harness 側にあります。
    /// こちらは「実物に対して通しで正しいか」を見る役です。
    /// </para>
    /// </summary>
    [TestFixture]
    public class ShaderPatcherCorpusTests
    {
        private const string GoldenDir = "Assets/Omni/Editor/Manager/Tests/Goldens";

        /// <summary>
        /// 「シェーダー → 注入されたパス数」の期待値。
        /// <para>
        /// 上流のバージョンアップでパス構成が変わればここも変わります。数字を更新する前に、
        /// <b>なぜ変わったのか</b>を必ず確かめてください。黙って数字を合わせると、
        /// ワープが効かなくなった回帰をそのまま通してしまいます。
        /// </para>
        /// </summary>
        private static readonly Dictionary<string, int> ExpectedInjectedPassCount =
            new Dictionary<string, int>(StringComparer.Ordinal)
        {
            // URP 標準（旧正規表現方式と同一の結果。移行で 1 パスも失っていないことの証拠）
            ["Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader"] = 7,
            ["Packages/com.unity.render-pipelines.universal/Shaders/SimpleLit.shader"] = 7,
            ["Packages/com.unity.render-pipelines.universal/Shaders/ComplexLit.shader"] = 7,
            ["Packages/com.unity.render-pipelines.universal/Shaders/BakedLit.shader"] = 8,
            ["Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader"] = 6,
            ["Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit.shader"] = 5,
            ["Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7.shader"] = 5,
            ["Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Billboard.shader"] = 4,
            ["Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8.shader"] = 5,
            ["Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLit.shader"] = 7,
            ["Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesSimpleLit.shader"] = 7,
            ["Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesUnlit.shader"] = 5,
            ["Packages/com.unity.render-pipelines.universal/Shaders/SpatialMappingOcclusion.shader"] = 1,
            ["Packages/com.unity.render-pipelines.universal/Shaders/SpatialMappingWireframe.shader"] = 1,

            // 移行で新たにワープが効くようになったもの（旧方式では全部 0 だった）
            ["Packages/com.unity.render-pipelines.universal/Shaders/2D/Sprite-Lit-Default.shader"] = 3,
            ["Packages/com.unity.render-pipelines.universal/Shaders/2D/Sprite-Unlit-Default.shader"] = 1,
            ["Packages/com.unity.render-pipelines.universal/Shaders/2D/Sprite-Mask.shader"] = 3,
            ["Packages/com.unity.render-pipelines.universal/Shaders/2D/Mesh2D-Lit-Default.shader"] = 3,
            ["Packages/com.unity.render-pipelines.universal/Shaders/2D/Mesh2D-Unlit-Default.shader"] = 1,
            ["Packages/com.unity.render-pipelines.universal/Shaders/2D/RenderAs2D-Flattening.shader"] = 3,

            // ワープしてはいけないもの
            ["Packages/com.unity.render-pipelines.universal/Runtime/RendererFeatures/OnTileUberPost.shader"] = 0,
        };

        private static string ReadSource(string logicalPath)
        {
            string full = Path.GetFullPath(logicalPath);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }

        /// <summary>
        /// <see cref="OmniSrpShaderBatchGenerator.CollectTargets"/> は Assets 配下の全マテリアルを
        /// 走査するため、TextMeshPro のフォントアセット等、本テストと無関係なアセットの初回読み込みで
        /// 出る一度きりの情報ログ（例:「Please commit the newly serialized value.」）を巻き込むことが
        /// あります。Unity Test Framework は既定で未処理ログをテスト失敗に変えるため、ここだけ
        /// 一時的に無視します（パッチ適用そのものの診断は各テスト側の Assert で見ているので握り
        /// つぶしても安全です）。
        /// </summary>
        private static List<string> CollectTargetsQuietly(out int skipped)
        {
            LogAssert.ignoreFailingMessages = true;
            try
            {
                return OmniSrpShaderBatchGenerator.CollectTargets(out skipped);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }
        }

        [Test]
        public void EveryShader_ProducesExpectedInjectionCount()
        {
            var failures = new List<string>();

            foreach (KeyValuePair<string, int> kv in ExpectedInjectedPassCount)
            {
                string source = ReadSource(kv.Key);
                if (source == null)
                {
                    failures.Add($"{kv.Key}: ソースが見つかりません（パッケージ構成が変わった可能性）");
                    continue;
                }

                OmniShaderPatcher.PatchResult r = OmniShaderGenerator.PatchText(source, kv.Key);

                if (!r.Parsed) { failures.Add($"{kv.Key}: ShaderLab として解析できません"); continue; }

                if (r.InjectedCount != kv.Value)
                    failures.Add($"{kv.Key}: 注入パス数 期待 {kv.Value} / 実際 {r.InjectedCount}\n" +
                                 "        " + SummarizeOutcomes(r));
            }

            Assert.IsEmpty(failures, "注入結果が期待と異なります:\n" + string.Join("\n", failures));
        }

        /// <summary>
        /// ShadowCaster / Meta には絶対にワープを入れないこと。
        /// ライト視点とライトマップベイクには「描画カメラからの距離」が存在しないため、
        /// ここが漏れると影とライトマップが壊れます。
        /// </summary>
        [Test]
        public void ShadowCasterAndMeta_AreNeverInjected()
        {
            var failures = new List<string>();

            foreach (string path in CollectTargetsQuietly(out _))
            {
                string source = ReadSource(path);
                if (source == null) continue;

                OmniShaderPatcher.PatchResult r = OmniShaderGenerator.PatchText(source, path);
                foreach (OmniShaderPatcher.PassDiagnostic d in r.Diagnostics)
                {
                    if (d.Outcome != OmniShaderPatcher.InjectionOutcome.Injected) continue;
                    if (d.LightMode == null) continue;

                    if (d.LightMode.Equals("ShadowCaster", StringComparison.OrdinalIgnoreCase) ||
                        d.LightMode.Equals("Meta", StringComparison.OrdinalIgnoreCase))
                    {
                        failures.Add($"{path}: {d.PassLabel} ({d.LightMode}) にワープが入りました");
                    }
                }
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        /// <summary>
        /// 生成物に致命的な診断（解析失敗・include 解決失敗・乗っ取り競合）が出ていないこと。
        /// </summary>
        [Test]
        public void NoShader_ProducesErrorDiagnostics()
        {
            var failures = new List<string>();

            foreach (string path in CollectTargetsQuietly(out _))
            {
                string source = ReadSource(path);
                if (source == null) continue;

                OmniShaderPatcher.PatchResult r = OmniShaderGenerator.PatchText(source, path);
                foreach (OmniShaderPatcher.PassDiagnostic d in r.Diagnostics)
                    if (d.IsError) failures.Add($"{path}: {d}");
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        /// <summary>
        /// 注入したパスには必ず位置アサーション用の define が対で入っていること。
        /// これが欠けると「位置を外しても黙って無効化される」故障モードが復活します。
        /// </summary>
        [Test]
        public void EveryInjection_CarriesThePositionAssertion()
        {
            string expect = "#define " + RadialPipelineProfile.Universal.ExpectActiveMacro;
            string include = RadialPipelineProfile.Universal.InjectIncludePath;
            var failures = new List<string>();

            foreach (string path in CollectTargetsQuietly(out _))
            {
                string source = ReadSource(path);
                if (source == null) continue;

                OmniShaderPatcher.PatchResult r = OmniShaderGenerator.PatchText(source, path);
                if (r.InjectedCount == 0) continue;

                int includes = Count(r.Text, include) - Count(source, include);
                int defines = Count(r.Text, expect) - Count(source, expect);

                if (includes != r.InjectedCount || defines != r.InjectedCount)
                {
                    failures.Add($"{path}: 注入 {r.InjectedCount} / include {includes} / define {defines}");
                }
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        /// <summary>
        /// 旧正規表現方式のゴールデンと突き合わせます。差分は
        /// <c>Goldens/_expected-divergence.tsv</c> に理由つきで列挙されたものだけが許されます。
        /// </summary>
        [Test]
        public void OutputMatchesLegacyGoldens_ExceptDocumentedDivergences()
        {
            string goldenRoot = Path.GetFullPath(GoldenDir);
            if (!Directory.Exists(goldenRoot))
                Assert.Ignore("ゴールデンが未採取です。scratchpad の harness で capture-goldens を実行してください。");

            Dictionary<string, string> allowed = LoadExpectedDivergence(goldenRoot);
            var failures = new List<string>();

            foreach (string path in CollectTargetsQuietly(out _))
            {
                string source = ReadSource(path);
                if (source == null) continue;

                string goldenPath = Path.Combine(goldenRoot, path.Replace('/', '~') + ".golden.txt");
                if (!File.Exists(goldenPath)) continue;

                string golden = StripRadialTransformPropertyUpgrade(
                    Normalize(File.ReadAllText(goldenPath)));
                OmniShaderPatcher.PatchResult r = OmniShaderGenerator.PatchText(source, path);

                // 位置アサーションと RadialTransform 用 Properties は全件共通の意図した差分。
                string actual = StripRadialTransformPropertyUpgrade(
                    Normalize(r.Text).Replace(
                        "\n#define " + RadialPipelineProfile.Universal.ExpectActiveMacro + " 1\n#include",
                        "\n#include"));

                bool same = string.Equals(golden, actual, StringComparison.Ordinal);
                bool documented = allowed.ContainsKey(path);

                if (!same && !documented)
                {
                    int difference = FirstDifference(golden, actual);
                    failures.Add(
                        $"{path}: 想定外の差分 at {difference}\n" +
                        $"expected: {Excerpt(golden, difference)}\n" +
                        $"actual:   {Excerpt(actual, difference)}");
                }
                if (same && documented)
                    failures.Add($"{path}: 差分を期待していたのに一致しました。許可リストが古くなっています。");
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        /// <summary>
        /// <b>ディスク上の生成物</b>が、現在のパッチャの出力と一致していることを確認します。
        /// <para>
        /// 他のテストはすべて「パッチャの出力」しか見ておらず、<c>Assets/Omni/Generated/</c> に
        /// 実際に置かれているファイルを見ていませんでした。この穴のせいで、2026-08 に
        /// <c>ScenePickingPass</c> の合成を実装したのに生成物が古いまま残り、
        /// 「対数表示オブジェクトがクリックで選択できない」症状として3回report されるまで
        /// 気付けませんでした（パッチャのテストは全部緑だったため、原因の切り分けが長引いた）。
        /// </para>
        /// <para>
        /// 生成物は gitignore 対象のローカル生成物なので、<b>未生成のものはスキップ</b>し、
        /// このテストの責務を「既にある生成物が古くないか」だけに絞ります。
        /// 失敗したときは <c>Tools &gt; Omni &gt; Generate All SRP Shaders</c> を実行してください。
        /// </para>
        /// </summary>
        [Test]
        public void GeneratedShadersOnDisk_MatchCurrentPatcherOutput()
        {
            var stale = new List<string>();
            int inspected = 0;

            foreach (string path in ExpectedInjectedPassCount.Keys)
            {
                if (ReadSource(path) == null) continue;

                string omniPath = Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                if (!File.Exists(Path.GetFullPath(omniPath))) continue; // 未生成はこのテストの対象外

                inspected++;
                if (OmniShaderGenerator.IsGeneratedShaderStale(path, out string reason))
                    stale.Add($"{omniPath}: {reason}");
            }

            if (inspected == 0)
                Assert.Ignore("生成物がまだ1つもありません（Tools > Omni > Generate All SRP Shaders）。");

            Assert.IsEmpty(stale,
                "生成物がパッチャの現在の出力と食い違っています。" +
                "Tools > Omni > Generate All SRP Shaders を実行してください:\n" +
                string.Join("\n", stale));
        }

        /// <summary>
        /// 対数(Radial)表示オブジェクトがシーンビューでクリック選択できない不具合の回帰テスト。
        /// ワープが注入された SubShader には ScenePickingPass(LightMode=Picking) /
        /// SceneSelectionPass が新規合成されて追加され、無ければ Unity のフォールバック・
        /// ピッキングが実座標ベースで当たり判定してしまい、対数表示位置とズレて選択できなくなる。
        /// </summary>
        [Test]
        public void ScenePickingPassAndSceneSelectionPass_AreAddedToWarpedSubShaders()
        {
            string source = ReadSource("Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");
            Assert.IsNotNull(source, "URP Lit.shader が見つかりません（パッケージ構成が変わった可能性）");

            OmniShaderPatcher.PatchResult r = OmniShaderGenerator.PatchText(
                source, "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");

            Assert.IsTrue(r.Parsed);
            Assert.Greater(r.InjectedCount, 0, "前提: 少なくとも1パスへワープが注入されていること");
            Assert.AreEqual(1, Count(r.Text, "\"LightMode\" = \"Picking\""),
                "ScenePickingPass が追加されていません");
            Assert.AreEqual(1, Count(r.Text, "\"LightMode\" = \"SceneSelectionPass\""),
                "SceneSelectionPass が追加されていません");
            Assert.IsTrue(r.Text.Contains("Assets/Omni/Runtime/Sharders/RadialPickingPass.hlsl"));
            StringAssert.Contains("_RadialGlobal_UseRadialTransform(",
                r.Text, "ワープ注入済みシェーダーにRadialTransform対応プロパティがありません");
        }

        /// <summary>
        /// 元シェーダーが既に ScenePickingPass/SceneSelectionPass を持つ場合（ParticlesLit 等）は、
        /// 二重に追加しないこと。既存パスは通常のワープ注入(DecidePass)に任せる。
        /// </summary>
        [Test]
        public void ScenePickingPass_IsNotDuplicated_WhenSourceAlreadyHasIt()
        {
            const string path = "Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesLit.shader";
            string source = ReadSource(path);
            Assert.IsNotNull(source, "ParticlesLit.shader が見つかりません（パッケージ構成が変わった可能性）");

            int pickingInSource = Count(source, "\"LightMode\" = \"Picking\"");
            int selectionInSource = Count(source, "\"LightMode\" = \"SceneSelectionPass\"");
            Assert.Greater(pickingInSource, 0, "前提: 元シェーダーが既に Picking パスを持つこと");

            OmniShaderPatcher.PatchResult r = OmniShaderGenerator.PatchText(source, path);

            Assert.AreEqual(pickingInSource, Count(r.Text, "\"LightMode\" = \"Picking\""),
                "既存の Picking パスに加えて新規パスが二重に追加されています");
            Assert.AreEqual(selectionInSource, Count(r.Text, "\"LightMode\" = \"SceneSelectionPass\""),
                "既存の SceneSelectionPass に加えて新規パスが二重に追加されています");
        }

        [Test]
        public void SubShaderSurfacePrograms_AbsolutizeRelativeIncludes()
        {
            string[] paths =
            {
                "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Surface.shader",
                "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Surface-Mobile.shader"
            };

            foreach (string path in paths)
            {
                string source = ReadSource(path);
                Assert.IsNotNull(source, path + " が見つかりません");

                OmniShaderPatcher.PatchResult result =
                    OmniShaderGenerator.PatchText(source, path);

                StringAssert.Contains(
                    "#include " + (char)34 +
                    "Assets/SharedAssets/TextMeshPro/Shaders/TMPro_Properties.cginc" + (char)34,
                    result.Text,
                    path);
                StringAssert.Contains(
                    "#include " + (char)34 +
                    "Assets/SharedAssets/TextMeshPro/Shaders/TMPro.cginc" + (char)34,
                    result.Text,
                    path);
                StringAssert.DoesNotContain(
                    "_RadialGlobal_UseRadialTransform(",
                    result.Text,
                    path + " は頂点ワープ未注入なのでLogicalTransform対応を宣言してはいけません");
            }
        }

        private static Dictionary<string, string> LoadExpectedDivergence(string goldenRoot)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            string file = Path.Combine(goldenRoot, "_expected-divergence.tsv");
            if (!File.Exists(file)) return map;

            foreach (string line in File.ReadAllLines(file))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                map[line.Substring(0, tab)] = line.Substring(tab + 1);
            }
            return map;
        }

        private static string Normalize(string text) =>
            text.Replace("\r\n", "\n").Replace("\r", "\n").TrimEnd('\n');

        private static string StripRadialTransformPropertyUpgrade(string text)
        {
            string[] upgradedProperties =
            {
                "_RadialGlobal_UseObjectRelative(",
                "_RadialGlobal_ObjectRelativeHi(",
                "_RadialGlobal_ObjectRelativeLo(",
                "_RadialGlobal_UseRadialTransform(",
                "_RadialGlobal_RadialTransformRelative(",
                "_RadialGlobal_RadialTransformExponents(",
                "_RadialGlobal_RadialTransformBasisRow0(",
                "_RadialGlobal_RadialTransformBasisRow1(",
                "_RadialGlobal_RadialTransformBasisRow2(",
                "_RadialGlobal_RadialTransformNormalRow0(",
                "_RadialGlobal_RadialTransformNormalRow1(",
                "_RadialGlobal_RadialTransformNormalRow2("
            };

            var result = new StringBuilder(text.Length);
            using var reader = new StringReader(text);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                bool upgraded = false;
                for (int i = 0; i < upgradedProperties.Length; i++)
                {
                    if (line.IndexOf(upgradedProperties[i], StringComparison.Ordinal) < 0) continue;
                    upgraded = true;
                    break;
                }

                if (upgraded) continue;
                if (result.Length > 0) result.Append('\n');
                result.Append(line);
            }

            return result.ToString();
        }

        private static int FirstDifference(string left, string right)
        {
            int count = Math.Min(left.Length, right.Length);
            for (int i = 0; i < count; i++)
            {
                if (left[i] != right[i]) return i;
            }

            return count;
        }

        private static string Excerpt(string text, int index)
        {
            int start = Math.Max(0, index - 80);
            int length = Math.Min(text.Length - start, 180);
            return text.Substring(start, length).Replace("\n", "\\n");
        }

        private static int Count(string haystack, string needle)
        {
            int n = 0, i = 0;
            while ((i = haystack.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }

        private static string SummarizeOutcomes(OmniShaderPatcher.PatchResult r)
        {
            var sb = new StringBuilder();
            foreach (OmniShaderPatcher.PassDiagnostic d in r.Diagnostics)
                sb.Append(d.Outcome).Append(' ');
            return sb.ToString();
        }
    }
}
