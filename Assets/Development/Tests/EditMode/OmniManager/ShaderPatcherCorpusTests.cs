using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using Omni.Editor.Manager.Radial;
using UnityEditor;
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
        private const string GoldenDir = "Assets/Development/Tests/EditMode/OmniManager/Goldens";
        private const string TmpSdfMobilePath =
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile.shader";
        private const string ShaderGraphTestRoot =
            "Assets/Development/Tests/Temp/ShaderGraphCorpus";

        [OneTimeTearDown]
        public void RemoveShaderGraphTestOutputs()
        {
            AssetDatabase.DeleteAsset(ShaderGraphTestRoot);
        }

        private static readonly string[] CurrentRadialSchemaProperties =
        {
            "_RadialGlobal_EyeRelative", "_RadialGlobal_EyeRelativeExponent",
            "_RadialGlobal_ViewRow0", "_RadialGlobal_ViewRow1", "_RadialGlobal_ViewRow2",
            "_RadialGlobal_RadialScale", "_RadialGlobal_Mode", "_RadialGlobal_LinearRadius", "_RadialGlobal_Log2ViewScale",
            "_RadialGlobal_UseRadialTransform", "_RadialGlobal_RadialTransformRelative", "_RadialGlobal_RadialTransformExponents",
            "_RadialGlobal_RadialTransformBasisRow0", "_RadialGlobal_RadialTransformBasisRow1", "_RadialGlobal_RadialTransformBasisRow2",
            "_RadialGlobal_RadialTransformNormalRow0", "_RadialGlobal_RadialTransformNormalRow1", "_RadialGlobal_RadialTransformNormalRow2",
            "_RadialGlobal_UseRigidAnchor", "_RadialGlobal_LabelVisible"
        };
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

        /// <summary>
        /// Unity の ShaderLab preprocessor は可変長マクロを解釈できません。
        /// normal-only と normal+tangent のURP overloadを一つの関数名マクロで置換する契約を守ります。
        /// </summary>
        [Test]
        public void RadialVertexHooks_UseFunctionNameMacroInsteadOfVariadicMacro()
        {
            const string path = "Assets/Omni/Runtime/Sharders/RadialVertexHooks.hlsl";
            string source = ReadSource(path);

            Assert.IsNotNull(source, path + " が見つかりません");
            StringAssert.DoesNotContain(
                "#define GetVertexNormalInputs(...)", source,
                "Unity非対応の可変長マクロを使用してはいけません");
            StringAssert.Contains(
                "#define GetVertexNormalInputs OmniGetVertexNormalInputs", source,
                "URPの関数overloadを保つ関数名マクロが必要です");
            StringAssert.Contains(
                "VertexNormalInputs OmniGetVertexNormalInputs(float3 normalOS)", source);
            StringAssert.Contains(
                "VertexNormalInputs OmniGetVertexNormalInputs(float3 normalOS, float4 tangentOS)", source);
        }
        /// <summary>
        /// 生成済みShaderGraphのPreview Materialを実使用材質と誤認して、古いテンプレート出力の
        /// エラーを回帰させないことを実際のUnityコンパイラ結果で確認します。
        /// </summary>
        [Test]
        public void GeneratedShaders_HaveNoCompileErrors()
        {
            List<OmniShaderErrorChecker.ShaderError> errors =
                OmniShaderErrorChecker.CollectErrors();
            var details = new StringBuilder();
            foreach (OmniShaderErrorChecker.ShaderError error in errors)
                details.AppendLine(error.ToString());

            Assert.IsEmpty(errors, details.ToString());
        }
        /// <summary>
        /// 既に出力済みのプロジェクトShaderGraphは、ShaderLab用の
        /// <see cref="OmniSrpShaderBatchGenerator.CollectTargets"/> とは別経路で、
        /// 現行の注入器を再適用する対象へ必ず入ります。
        /// </summary>
        [Test]
        public void ExistingGeneratedProjectShaderGraphs_AreScheduledForRegeneration()
        {
            const string sourcePath = "Assets/Scenes/Cockpit/Shaders/Planet.shadergraph";
            string generatedPath = Converter.RadialMaterialConverter.GetOmniOutputPath(sourcePath);
            Assert.IsTrue(File.Exists(Path.GetFullPath(generatedPath)),
                "回帰ケースの生成済みPlanet ShaderGraphが見つかりません: " + generatedPath);

            List<string> targets =
                OmniSrpShaderBatchGenerator.CollectShaderGraphRegenerationTargets();

            CollectionAssert.Contains(targets, sourcePath,
                "既存生成物を持つプロジェクトShaderGraphが再生成対象から漏れています");
            foreach (string path in targets)
            {
                StringAssert.EndsWith(".shadergraph", path);
                Assert.IsTrue(File.Exists(Path.GetFullPath(
                        Converter.RadialMaterialConverter.GetOmniOutputPath(path))),
                    "生成物を持たないShaderGraphを再生成対象へ入れてはいけません: " + path);
            }
        }
        /// <summary>
        /// Registry package のMesh系ShaderGraphはプロジェクト直下のPackagesに物理ファイルを
        /// 持たないため、PackageInfo.resolvedPath経由でPackageCacheの実体をコピーします。
        /// GeneratorとConverterのどちらの入口でも現行のLogical camera-relative schemaが
        /// 注入されることを確認します。Decalは別契約で頂点注入対象外です。
        /// </summary>
        [Test]
        public void PackageMeshShaderGraphCopies_ResolvePackageCacheAndInjectCurrentSchema()
        {
            const string sourcePath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8_PBRLit.shadergraph";
            // Packages/ が物理リンクかPackageCache解決かは環境で異なります。
            // ハッシュ名を推測せず、常にResolverが返す実体だけを検証します。
            string resolvedPath = Converter.UnityAssetPathResolver.GetFullPath(sourcePath);
            Assert.IsTrue(File.Exists(resolvedPath),
                "Package ShaderGraphの実体をPackage Manager経由で解決できません: " + resolvedPath);

            string generatedPath =
                ShaderGraphTestRoot+"/PackageMeshGenerator.shadergraph";

            string generatedByGenerator =
                OmniShaderGenerator.GenerateShaderGraphForTests(sourcePath,generatedPath);
            Assert.AreEqual(generatedPath, generatedByGenerator,
                "Generator がPackage ShaderGraphをPackageCacheからコピーできません");
            AssertCurrentShaderGraphSchema(generatedPath, "Generator");

            string converterPath=
                ShaderGraphTestRoot+"/PackageMeshConverter.shadergraph";
            string generatedByConverter =
                Converter.RadialMaterialConverter.ConvertShaderGraphForTests(
                    sourcePath,converterPath);
            Assert.AreEqual(converterPath, generatedByConverter,
                "Converter がPackage ShaderGraphをPackageCacheからコピーできません");
            AssertCurrentShaderGraphSchema(converterPath, "Converter");
        }

        /// <summary>
        /// Decal GraphはProjectorの投影ボリュームを描くため、Mesh用のRadial頂点関数を
        /// 注入してはいけません。一方、Radial深度からProjector空間を復元する専用の恒等
        /// Alphaノードは必要です。Graphの見た目を変えずに専用HLSLを全Projector passへ
        /// 読ませる契約を検証します。
        /// </summary>
        [Test]
        public void PackageDecalShaderGraphCopies_InjectProjectorReconstructionWithoutMeshVertexInjection()
        {
            const string sourcePath =
                "Packages/com.unity.render-pipelines.universal/Shaders/Decal.shadergraph";
            string resolvedPath = Converter.UnityAssetPathResolver.GetFullPath(sourcePath);
            Assert.IsTrue(File.Exists(resolvedPath));
            string source = File.ReadAllText(resolvedPath);
            string generatedPath=
                ShaderGraphTestRoot+"/PackageDecalGenerator.shadergraph";

            Assert.AreEqual(
                generatedPath,
                OmniShaderGenerator.GenerateShaderGraphForTests(sourcePath,generatedPath));
            string generated = File.ReadAllText(Path.GetFullPath(generatedPath));
            Assert.AreNotEqual(source, generated,
                "GeneratorがDecal Projector用のRadial復元ノードを注入していません");
            StringAssert.Contains("RadialPreserveDecalAlpha", generated,
                "GeneratorがDecal Projector用の恒等Alphaノードを注入していません");
            StringAssert.DoesNotContain("RadialKeepObjectPosition", generated,
                "GeneratorがDecal GraphへMesh用Radial頂点注入を行いました");

            string converterPath=
                ShaderGraphTestRoot+"/PackageDecalConverter.shadergraph";
            Assert.AreEqual(
                converterPath,
                Converter.RadialMaterialConverter.ConvertShaderGraphForTests(
                    sourcePath,converterPath));
            generated = File.ReadAllText(Path.GetFullPath(converterPath));
            StringAssert.Contains("RadialPreserveDecalAlpha", generated,
                "ConverterがDecal Projector用の恒等Alphaノードを注入していません");
            StringAssert.DoesNotContain(
                "RadialKeepObjectPosition",
                generated,
                "ConverterがDecal GraphへMesh用Radial頂点注入を行いました");
        }

        /// <summary>
        /// Terminalで実際に使うDecal Graphも、Packageの検体だけでなく同じProjector復元契約で
        /// 再生成できることを確認します。出力先のmetaは維持されるため、既存Material参照の
        /// GUIDを変えずに生成内容だけを更新します。
        /// </summary>
        [Test]
        public void TerminalDecalGraph_UsesRadialProjectorReconstruction()
        {
            const string sourcePath = "Assets/Scenes/Terminal/Shaders/Decal_Graph.shadergraph";
            string generatedPath=
                ShaderGraphTestRoot+"/TerminalDecalGenerator.shadergraph";

            Assert.AreEqual(
                generatedPath,
                OmniShaderGenerator.GenerateShaderGraphForTests(sourcePath,generatedPath));
            string generated = File.ReadAllText(Path.GetFullPath(generatedPath));
            StringAssert.Contains("RadialPreserveDecalAlpha", generated,
                "Terminalの実使用Decal GraphへProjector復元ノードが注入されていません");
            StringAssert.DoesNotContain("RadialKeepObjectPosition", generated,
                "TerminalのDecal GraphへMesh用Radial頂点注入を行ってはいけません");
        }

        [Test]
        public void RadialWarp_ProvidesFiniteInverseForDecalProjectorDepthReconstruction()
        {
            string warp = ReadSource("Assets/Omni/Runtime/Sharders/RadialWarp.hlsl");
            string inject = ReadSource("Assets/Omni/Runtime/Sharders/RadialInject.hlsl");
            string graphNode = ReadSource("Assets/Omni/Runtime/Sharders/RadialWarpNode.hlsl");

            StringAssert.Contains("RadialUnmapDistance", warp);
            StringAssert.Contains("RadialUnmapRelative", warp);
            StringAssert.Contains("OmniRadialReconstructProjectorWorldPosition", inject);
            StringAssert.Contains("RadialPreserveDecalAlpha_float", graphNode);
            StringAssert.Contains("OMNI_RADIAL_DECAL_PROJECTOR", graphNode);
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

        [Test]
        public void HandWrittenPlanetSurfaceRadialShader_DoesNotReceiveSecondVertexInjection()
        {
            const string path =
                "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface/ProceduralSurface.shader";
            string source = ReadSource(path);
            Assert.That(source, Is.Not.Null, path);

            OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(source, path);
            Assert.That(result.Parsed, Is.True);
            Assert.That(result.InjectedCount, Is.Zero,
                "手書きの完全Radial Shaderへ自動頂点warpを二重注入してはいけません。");
            Assert.That(result.Diagnostics.Exists(diagnostic => diagnostic.IsError), Is.False,
                string.Join("\n", result.Diagnostics));
            Assert.That(result.Text, Does.Not.Contain(RadialPipelineProfile.Universal.InjectIncludePath));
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

        /// <summary>現行Patcherの出力が明示的に採取したGoldenと一致することを検証します。</summary>
        [Test]
        public void OutputMatchesCurrentGoldens()
        {
            string goldenRoot = Path.GetFullPath(GoldenDir);
            Assert.That(Directory.Exists(goldenRoot), Is.True,
                "Goldenがありません。制御されたEditor自動化からOmniRadialGoldenUpdater.CaptureCurrentGoldensを実行してください。");
            var failures = new List<string>();
            string[] goldenPaths = Directory.GetFiles(goldenRoot, "*.golden.txt");
            Assert.That(goldenPaths, Is.Not.Empty, "比較対象のGoldenがありません。");

            foreach (string goldenPath in goldenPaths)
            {
                string path = OmniRadialGoldenUpdater.SourcePathFromGoldenPath(goldenPath);
                string source = ReadSource(path);
                if (source == null)
                {
                    failures.Add(path + ": Goldenに対応する入力Shaderがありません");
                    continue;
                }

                string golden = OmniRadialGoldenUpdater.NormalizeGoldenText(
                    File.ReadAllText(goldenPath));
                OmniShaderPatcher.PatchResult result =
                    OmniShaderGenerator.PatchText(source, path);
                string actual = OmniRadialGoldenUpdater.NormalizeGoldenText(result.Text);
                if (!string.Equals(golden, actual, StringComparison.Ordinal))
                {
                    int difference = FirstDifference(golden, actual);
                    failures.Add(
                        $"{path}: 想定外の差分 at {difference}\n" +
                        $"expected: {Excerpt(golden, difference)}\n" +
                        $"actual:   {Excerpt(actual, difference)}");
                }
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        /// <summary>
        /// ビルトインパイプライン方言の TMP_SDF-Mobile はURPの頂点フック対象外です。
        /// 生成用の名前・Properties・タグ・相対includeの移設は別途行われますが、
        /// CGPROGRAM本文は元のまま維持されなければなりません。
        /// </summary>
        [Test]
        public void TmpSdfMobile_NonUrpPassthrough_PreservesCgProgramPayload()
        {
            string source = ReadSource(TmpSdfMobilePath);
            Assert.IsNotNull(source, TmpSdfMobilePath + " が見つかりません");

            OmniShaderPatcher.PatchResult result =
                OmniShaderGenerator.PatchText(source, TmpSdfMobilePath);

            Assert.IsTrue(result.Parsed);
            Assert.AreEqual(0, result.InjectedCount,
                "ビルトインTMPへRadial頂点フックを注入してはいけません");
            Assert.AreEqual(1, result.Diagnostics.Count,
                "TMP_SDF-Mobileの単一CGPROGRAMは診断を1件だけ出す契約です");
            Assert.AreEqual(OmniShaderPatcher.InjectionOutcome.NotUrpPass,
                result.Diagnostics[0].Outcome);
            StringAssert.DoesNotContain(RadialPipelineProfile.Universal.InjectIncludePath,
                result.Text, "非URPパスにRadialVertexInjectを含めてはいけません");
            StringAssert.DoesNotContain(
                "#define " + RadialPipelineProfile.Universal.ExpectActiveMacro + " 1",
                result.Text, "非URPパスにRadial頂点フックのアサーションを含めてはいけません");
            StringAssert.DoesNotContain("RadialPickingPass.hlsl", result.Text,
                "注入されないSubShaderへPicking/Selectionパスを追加してはいけません");

            string inputPayload = ExtractNormalizedTmpSdfMobileCgProgram(source);
            string outputPayload = ExtractNormalizedTmpSdfMobileCgProgram(result.Text);
            Assert.AreEqual(ComputeSha256(inputPayload), ComputeSha256(outputPayload),
                "出力先へ移設するTMP include以外でCGPROGRAM本文を変更してはいけません");
        }

        /// <summary>
        /// URPの手書きShaderへ、camera-relativeの現行schemaが宣言されることを確認します。
        /// </summary>
        [Test]
        public void Patcher_DeclaresCurrentCameraRelativeSchema()
        {
            const string path = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
            string source = ReadSource(path);
            Assert.IsNotNull(source, path + " が見つかりません");

            OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(source, path);
            Assert.IsTrue(result.Parsed);
            Assert.Greater(result.InjectedCount, 0);
            foreach (string property in CurrentRadialSchemaProperties)
                StringAssert.Contains(property + "(", result.Text, property + " が宣言されていません");
            StringAssert.Contains(
                "_RadialGlobal_ViewRow2(\"_RadialGlobal_ViewRow2\", Vector) = (0, 0, -1, 0)",
                result.Text, "ViewRow2のC# view座標既定値がZ反転と一致しません");
        }

        /// <summary>完全Radialの手書きShaderへpropertyと頂点hookを二重注入しません。</summary>
        [Test]
        public void Patcher_CompleteRadialStencil_DoesNotDuplicateOwnedContract()
        {
            const string path =
                "Assets/Omni/Verification/Settings/Stencil/StencilOnly.shader";
            string source = ReadSource(path);
            Assert.IsNotNull(source, path + " が見つかりません");

            OmniShaderPatcher.PatchResult result =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(result.Parsed);
            Assert.AreEqual(0, result.InjectedCount);
            foreach (string property in CurrentRadialSchemaProperties)
            {
                Assert.AreEqual(
                    1,
                    Count(result.Text, property + "("),
                    property + " を二重宣言してはいけません");
            }
            Assert.AreEqual(
                0,
                Count(result.Text, RadialPipelineProfile.Universal.InjectIncludePath),
                "完全Radial passへ自動頂点hookを追加してはいけません");
        }

        /// <summary>
        /// 注入済みのURP MotionVectors/XRMotionVectors passだけは、絶対world行列を読む標準helperではなく
        /// camera-relative helperを参照します。
        /// </summary>
        [Test]
        public void Patcher_ReplacesInjectedMotionVectorIncludes()
        {
            const string path = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
            const string standard =
                "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ObjectMotionVectors.hlsl";
            const string radial = "Assets/Omni/Runtime/Sharders/RadialObjectMotionVectors.hlsl";
            string source = ReadSource(path);
            Assert.IsNotNull(source, path + " が見つかりません");
            int sourceCount = Count(source, standard);
            Assert.Greater(sourceCount, 0, "前提: LitにURP標準MotionVectors helperが必要です");

            OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(source, path);

            Assert.AreEqual(sourceCount, Count(result.Text, radial),
                "注入済みMotionVectors/XRMotionVectors passがcamera-relative helperへ接続されていません");
            Assert.AreEqual(0, Count(result.Text, standard),
                "Litの注入済みMotionVectors passにURP標準helperが残っています");
        }
        /// <summary>
        /// 現行schemaの生成ShaderGraphを再注入しても、内容が変化しないことを確認します。
        /// </summary>
        [Test]
        public void ShaderGraphInjector_CurrentGeneratedGraph_IsIdempotent()
        {
            string generatedPath = Converter.RadialMaterialConverter.GetOmniOutputPath(
                "Assets/Scenes/Garden/Shaders/VegetationSSS_Graph.shadergraph");
            string fullPath = Path.GetFullPath(generatedPath);
            Assert.IsTrue(File.Exists(fullPath), generatedPath + " が見つかりません");

            string before = File.ReadAllText(fullPath);
            Omni.Converter.OmniShaderGraphInjector.InjectRadialWarp(generatedPath);
            Assert.AreEqual(before, File.ReadAllText(fullPath),
                "現行schemaの再注入でShaderGraphが変化しています");
        }
        /// <summary>
        /// <b>ディスク上の生成物</b>が、現在のパッチャの出力と一致していることを確認します。
        /// <para>
        /// 他のテストはすべて「パッチャの出力」しか見ておらず、<c>Assets/Radial/</c> に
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

                // TerrainLit 閉包は Add/Base/Basemap/Picking 参照まで専用規則で
                // 原子的に生成するため、単体パッチャの出力比較対象には含めません。
                // 専用規則の回帰は OmniTerrainShaderClosureGeneratorTests が担当します。
                if (OmniTerrainShaderClosureGenerator.IsTerrainClosureSource(path)) continue;

                string shippedPath=OmniShaderGenerator.GetProductStandardOutputPath(path);
                bool shippedStandard=!string.IsNullOrEmpty(shippedPath)&&
                    File.Exists(Path.GetFullPath(shippedPath));
                string omniPath=shippedStandard
                    ?shippedPath
                    :Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                if (!File.Exists(Path.GetFullPath(omniPath)))
                {
                    if(shippedStandard) stale.Add(omniPath+": 同梱標準Shaderがありません");
                    continue;
                }

                inspected++;
                bool isStale=shippedStandard
                    ?OmniShaderGenerator.IsProductStandardShaderStale(path,out string reason)
                    :OmniShaderGenerator.IsGeneratedShaderStale(path,out reason);
                if (isStale)
                    stale.Add($"{omniPath}: {reason}");
            }

            if (inspected == 0)
                Assert.Ignore("生成物がまだ1つもありません（Generate All SRP Shaders）。");

            Assert.IsEmpty(stale,
                "生成物がパッチャの現在の出力と食い違っています。" +
                "Generate All SRP Shaders を実行してください:\n" +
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

        private static void AssertCurrentShaderGraphSchema(string generatedPath, string entryPoint)
        {
            string fullPath = Path.GetFullPath(generatedPath);
            Assert.IsTrue(File.Exists(fullPath),
                entryPoint + " がShaderGraphを出力していません: " + generatedPath);

            string graph = File.ReadAllText(fullPath);
            foreach (string property in CurrentRadialSchemaProperties)
            {
                StringAssert.Contains(
                    "\"m_DefaultReferenceName\":\"" + property + "\"",
                    graph,
                    entryPoint + " が現行schemaを注入していません: " + property);
            }

            StringAssert.Contains(
                "\"m_FunctionName\":\"RadialKeepObjectPosition\"",
                graph,
                entryPoint + " がObject座標を維持する現行Custom Functionを注入していません");
        }
        private static string Normalize(string text) =>
            text.Replace("\r\n", "\n").Replace("\r", "\n").TrimEnd('\n');

        /// <summary>
        /// TMP_SDF-Mobileの単一CGPROGRAMを、生成先移設によるinclude絶対化だけ戻して取り出します。
        /// ラッパーの名前・Properties・タグはCGPROGRAM外にあり、対象外です。
        /// </summary>
        private static string ExtractNormalizedTmpSdfMobileCgProgram(string text)
        {
            const string begin = "CGPROGRAM";
            const string end = "ENDCG";
            string normalized = Normalize(text).Replace(
                "Assets/SharedAssets/TextMeshPro/Shaders/TMPro_Properties.cginc",
                "TMPro_Properties.cginc");

            int start = normalized.IndexOf(begin, StringComparison.Ordinal);
            Assert.GreaterOrEqual(start, 0, "TMP_SDF-MobileにCGPROGRAMがありません");
            Assert.AreEqual(-1, normalized.IndexOf(begin, start + begin.Length,
                StringComparison.Ordinal), "TMP_SDF-MobileはCGPROGRAMを1つだけ持つ契約です");

            int finish = normalized.IndexOf(end, start + begin.Length,
                StringComparison.Ordinal);
            Assert.GreaterOrEqual(finish, 0, "TMP_SDF-Mobileに対応するENDCGがありません");
            Assert.AreEqual(-1, normalized.IndexOf(end, finish + end.Length,
                StringComparison.Ordinal), "TMP_SDF-MobileはENDCGを1つだけ持つ契約です");

            return normalized.Substring(start, finish + end.Length - start);
        }

        private static string ComputeSha256(string text)
        {
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(text));
                return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        private static string StripRadialSchemaPropertyLines(string text)
        {
            var result = new StringBuilder(text.Length);
            using var reader = new StringReader(text);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                bool schemaLine = false;
                foreach (string property in CurrentRadialSchemaProperties)
                {
                    if (line.IndexOf(property + "(", StringComparison.Ordinal) < 0) continue;
                    schemaLine = true;
                    break;
                }

                if (schemaLine) continue;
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
