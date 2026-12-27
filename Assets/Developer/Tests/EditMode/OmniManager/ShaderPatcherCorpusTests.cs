using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;
using Omni.Editor.Manager.ShaderLab;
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
        private const string GoldenDir = "Assets/Developer/Tests/EditMode/OmniManager/Goldens";
        private const string TmpSdfMobilePath =
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile.shader";
        private const string ShaderGraphTestRoot =
            "Assets/Developer/Tests/Temp/ShaderGraphCorpus";

        [OneTimeTearDown]
        public void RemoveShaderGraphTestOutputs()
        {
            AssetDatabase.DeleteAsset(ShaderGraphTestRoot);
        }

        private static readonly string[] CurrentRadialSchemaProperties =
        {
            "_RadialGlobal_EyeRelative", "_RadialGlobal_EyeRelativeExponent",
            "_RadialGlobal_ViewRow0", "_RadialGlobal_ViewRow1", "_RadialGlobal_ViewRow2",
            "_RadialGlobal_Mode", "_RadialGlobal_Log2ViewScale",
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

        private static string ReadSource(string logicalPath) => Omni.Editor.Manager.Tests.TestSourceText.ReadOrNull(logicalPath);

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
            const string path = "Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl";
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
        /// URPがまだ描画していない（Shader.globalRenderPipelineが空の）Editorでも、生成したDecal Graphの
        /// Projector Passを読めること。クリーンなプロジェクトのbatchmodeでRadial切替が誤って止まった回帰です。
        /// </summary>
        [Test]
        public void ImportedDecalGraphValidation_DoesNotDependOnTheActivePipelineTag()
        {
            string shippedPath = RadialTestShaders.Path("Shaders/Decal.shadergraph");
            string previous = UnityEngine.Shader.globalRenderPipeline;
            try
            {
                {
                    // URPが描画する前と同じく、パイプラインのタグが空
                    UnityEngine.Shader.globalRenderPipeline = string.Empty;
                    Assert.IsTrue(Converter.RadialMaterialConverter.TryValidateImportedShaderGraph(
                        shippedPath, true, out string reason), reason);
                    CollectionAssert.Contains(Converter.RadialMaterialConverter.ReadShaderPassNames(
                        AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(shippedPath)), "DBufferProjector");
                }
                {
                    // URPが描画した後のタグでも同じPassを読む
                    UnityEngine.Shader.globalRenderPipeline = "UniversalPipeline";
                    Assert.IsTrue(Converter.RadialMaterialConverter.TryValidateImportedShaderGraph(
                        shippedPath, true, out string reason), reason);
                }
            }
            finally
            {
                UnityEngine.Shader.globalRenderPipeline = previous;
            }
        }

        /// <summary>
        /// URP既定のDecal Graphは対数版の生成一覧に入り、生成したGraphはDecal Projectorの復元契約を満たし、元GraphのPass構成を変えません。
        /// Shader名はURP原本（Shader Graphs/Decal）と衝突しない名前にします。
        /// </summary>
        [Test]
        public void GeneratedDecalShaderGraph_IsRegisteredAndKeepsTheProjectorContract()
        {
            CollectionAssert.Contains(
                OmniSrpShaderBatchGenerator.StandardShaderGraphPaths, DecalPackageGraphPath);
            string generatedPath = RadialTestShaders.Path("Shaders/Decal.shadergraph");
            Assert.AreEqual(
                Converter.RadialMaterialConverter.GetOmniOutputPath(DecalPackageGraphPath), generatedPath);
            var source = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(DecalPackageGraphPath);
            var generated = RadialTestShaders.Load("Shaders/Decal.shadergraph");
            Assert.IsNotNull(source);

            // 元Graphの実参照と、生成したGraphが結ばれる
            Assert.IsTrue(Converter.OmniShaderCatalogResolver.TryResolve(
                source, out UnityEngine.Shader resolved, out string reason), reason);
            Assert.That(resolved, Is.SameAs(generated));
            Assert.IsTrue(Converter.OmniShaderCatalogResolver.TryResolveSource(
                generated, out UnityEngine.Shader resolvedSource, out reason), reason);
            Assert.That(resolvedSource, Is.SameAs(source));

            // 生成名はURP原本と衝突しない
            Assert.AreEqual("Omni/Radial/com.unity.render-pipelines.universal/Shaders/Decal", generated.name);
            Assert.AreNotEqual(source.name, generated.name);

            // Decal Projectorの復元契約を満たし、元GraphのPass構成を変えない
            Assert.IsTrue(Converter.OmniShaderGraphInjector.TryValidateDecalProjectorGraph(
                File.ReadAllText(Path.GetFullPath(generatedPath)), out string contractReason), contractReason);
            CollectionAssert.AreEqual(ReadPassNames(source), ReadPassNames(generated));
        }

        /// <summary>
        /// 利用者の環境で生成した対数のShader（Assets/Radial）と、Omniが自分で書いた対数のShader
        /// （Assets/Omni/Core/RadialDiagnostics）は、利用者のShaderとして作り直しません。作り直すと同名の写しができ、衝突します。
        /// </summary>
        [Test]
        public void GeneratedAndOmniOwnedRadialShaders_AreNeverRegeneratedAsUserShaders()
        {
            Assert.IsTrue(Converter.RadialMaterialConverter.ShouldSkip(
                "Assets/Omni/Core/RadialDiagnostics/UnsupportedConversion.shader"));
            Assert.IsTrue(Converter.RadialMaterialConverter.ShouldSkip(
                Converter.OmniStandardUrpSources.GetGeneratedShaderPath("Shaders/Lit.shader")));
            Assert.IsFalse(Converter.RadialMaterialConverter.ShouldSkip(
                "Assets/SharedAssets/Shaders/Water.shadergraph"));
        }

        private static List<string> ReadPassNames(UnityEngine.Shader shader)
        {
            var names = new List<string>();
            ShaderData data = ShaderUtil.GetShaderData(shader);
            for (int subShader = 0; subShader < data.SubshaderCount; subShader++)
            {
                ShaderData.Subshader current = data.GetSubshader(subShader);
                for (int pass = 0; pass < current.PassCount; pass++)
                {
                    names.Add(current.GetPass(pass).Name);
                }
            }
            return names;
        }

        /// <summary>
        /// Radial化したURP既定のDecal Graphは、Projector用だけでなくMesh用Pass（DBufferMesh、
        /// DecalScreenSpaceMesh、DecalGBufferMesh）もコンパイルできなければいけません（RENDER-DECAL-001）。
        /// Mesh用PassではRadialの頂点フックが有効なため、Graph側に_RadialGlobal_*の宣言が要ります。
        /// </summary>
        [Test]
        public void PackageDecalShaderGraph_AllPassesCompileAfterRadialConversion()
        {
            string converterPath = ShaderGraphTestRoot + "/PackageDecalAllPasses.shadergraph";
            Assert.AreEqual(converterPath,
                Converter.RadialMaterialConverter.ConvertShaderGraphForTests(
                    DecalPackageGraphPath, converterPath));
            var shader = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(converterPath);
            Assert.IsNotNull(shader);
            var material = new UnityEngine.Material(shader);
            // CompilePass は Shader.globalRenderPipeline で選ばれた SubShader の Pass 番号を使う。URP が描画した後と同じ
            // タグにして URP 用 SubShader の全 Pass を対象にする（タグが空の場合は
            // ImportedDecalGraphValidation_DoesNotDependOnTheActivePipelineTag が確かめる）。
            string previousPipeline = UnityEngine.Shader.globalRenderPipeline;
            UnityEngine.Shader.globalRenderPipeline = "UniversalPipeline";
            try
            {
                var passNames = new List<string>();
                for (int pass = 0; pass < material.passCount; pass++)
                {
                    passNames.Add(material.GetPassName(pass));
                    ShaderUtil.CompilePass(material, pass, true);
                }
                CollectionAssert.IsSupersetOf(passNames,
                    new[] { "DBufferMesh", "DecalScreenSpaceMesh", "DecalGBufferMesh" });
                var errors = new StringBuilder();
                foreach (ShaderMessage message in ShaderUtil.GetShaderMessages(shader))
                {
                    if (message.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                        errors.AppendLine(message.message + " (" + message.file + ":" + message.line + ")");
                }
                Assert.AreEqual(string.Empty, errors.ToString());
            }
            finally
            {
                UnityEngine.Shader.globalRenderPipeline = previousPipeline;
                UnityEngine.Object.DestroyImmediate(material);
            }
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

        /// <summary>未接続AlphaのUI編集値を継承し、再注入でGraphを変更しません。</summary>
        [Test]
        public void DecalGraphInjector_PreservesAlphaValueAndIsIdempotent()
        {
            WithTemporaryDecalGraph(CreateDecalContractGraph(), path =>
            {
                Converter.OmniShaderGraphInjector.InjectRadialWarp(path);
                string generated = File.ReadAllText(path);
                StringAssert.IsMatch(
                    "\"m_DisplayName\":\"OriginalAlpha\"[^}]*\"m_Value\":0\\.25", generated);
                Assert.IsTrue(Converter.OmniShaderGraphInjector.TryValidateDecalProjectorGraph(
                    generated, out string reason), reason);
                Converter.OmniShaderGraphInjector.InjectRadialWarp(path);
                Assert.AreEqual(generated, File.ReadAllText(path));
            });
        }

        /// <summary>Alphaが無効、または参照が壊れたGraphは書換え前に拒否します。</summary>
        [TestCase("inactive", "has no active supported fragment output")]
        [TestCase("missing-slot", "Alpha slot")]
        [TestCase("missing-fragment-block", "fragment context")]
        [TestCase("invalid-source", "Alpha source")]
        public void DecalGraphInjector_RejectsUnsupportedAlphaContract(string damage, string expectedReason)
        {
            string source = CreateDecalContractGraph();
            switch (damage)
            {
                case "inactive":
                    source = source.Replace("\"affectsAlbedo\":true", "\"affectsAlbedo\":false");
                    break;
                case "missing-slot":
                    source = source.Replace("\"m_Slots\":[{\"m_Id\":\"alpha-slot\"}]", "\"m_Slots\":[]");
                    break;
                case "missing-fragment-block":
                    source = source.Replace("\"m_Blocks\":[{\"m_Id\":\"alpha\"}]", "\"m_Blocks\":[]");
                    break;
                case "invalid-source":
                    source = source.Replace("\"m_Edges\":[]", "\"m_Edges\":[" +
                        "{\"m_OutputSlot\":{\"m_Node\":{\"m_Id\":\"missing\"},\"m_SlotId\":0}," +
                        "\"m_InputSlot\":{\"m_Node\":{\"m_Id\":\"alpha\"},\"m_SlotId\":0}}]");
                    break;
            }
            WithTemporaryDecalGraph(source, path =>
            {
                InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
                    Converter.OmniShaderGraphInjector.InjectRadialWarp(path));
                StringAssert.Contains(expectedReason, error.Message);
                Assert.AreEqual(source, File.ReadAllText(path), "拒否したGraphを変更してはいけません");
            });
        }

        /// <summary>専用CFNの文字列だけでは契約成立とせず、接続とroot登録を検証します。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DecalGraphInjector_RejectsBrokenExistingInjection(bool unregistered)
        {
            WithTemporaryDecalGraph(CreateDecalContractGraph(), path =>
            {
                Converter.OmniShaderGraphInjector.InjectRadialWarp(path);
                string generated = File.ReadAllText(path);
                string damaged = unregistered
                    ? Regex.Replace(generated, "\"m_Nodes\"\\s*:\\s*\\[[^\\]]*\\]",
                        "\"m_Nodes\":[{\"m_Id\":\"alpha\"}]")
                    : Regex.Replace(generated, "\"m_Edges\"\\s*:\\s*\\[[^\\]]*\\]", "\"m_Edges\":[]");
                File.WriteAllText(path, damaged);
                Assert.IsFalse(Converter.OmniShaderGraphInjector.TryValidateDecalProjectorGraph(
                    damaged, out string reason));
                StringAssert.Contains(unregistered ? "registered" : "connect", reason);
                Assert.Throws<InvalidDataException>(() =>
                    Converter.OmniShaderGraphInjector.InjectRadialWarp(path));
                Assert.AreEqual(damaged, File.ReadAllText(path));
            });
        }

        /// <summary>再変換が失敗しても、参照中の生成assetとmetaを保持します。</summary>
        [Test]
        public void DecalGraphConverter_FailedReplacementPreservesAssetAndGuid()
        {
            const string sourcePath = "Packages/com.unity.render-pipelines.universal/Shaders/Decal.shadergraph";
            string destination = ShaderGraphTestRoot + "/DecalProtectedReplacement.shadergraph";
            Assert.AreEqual(destination,
                Converter.RadialMaterialConverter.ConvertShaderGraphForTests(sourcePath, destination));
            byte[] before = File.ReadAllBytes(destination);
            byte[] metaBefore = File.ReadAllBytes(destination + ".meta");
            string guidBefore = AssetDatabase.AssetPathToGUID(destination);
            WithTemporaryDecalGraph(CreateDecalContractGraph().Replace(
                "\"affectsAlbedo\":true", "\"affectsAlbedo\":false"), invalidSource =>
            {
                LogAssert.Expect(UnityEngine.LogType.Error,
                    new Regex(@"\[RadialConverter\][\s\S]*System\.IO\.InvalidDataException:[\s\S]*has no active supported fragment output"));
                Assert.IsNull(Converter.RadialMaterialConverter.ConvertShaderGraphForTests(
                    invalidSource, destination));
                CollectionAssert.AreEqual(before, File.ReadAllBytes(destination));
                CollectionAssert.AreEqual(metaBefore, File.ReadAllBytes(destination + ".meta"));
                Assert.AreEqual(guidBefore, AssetDatabase.AssetPathToGUID(destination));
            });
        }

        /// <summary>元Graphが変わる実再生成でもGUID、Material参照と元Graphの全Passを保ちます。</summary>
        [Test]
        public void DecalGraphConverter_RegenerationPreservesMaterialAndPassContract()
        {
            DecalGeneratedSnapshot before = PrepareDecalGeneratedSnapshot("DecalSuccessfulReplacement");
            string source = File.ReadAllText(Converter.UnityAssetPathResolver.GetFullPath(DecalPackageGraphPath));
            string changed = source.Replace("\"m_Value\": 0.5,", "\"m_Value\": 0.625,");
            Assert.AreNotEqual(source, changed, "実再生成には異なる元Graphが必要です");
            WithTemporaryDecalGraph(changed, changedSource =>
                Assert.AreEqual(before.ShaderPath,
                    Converter.RadialMaterialConverter.ConvertShaderGraphForTests(
                        changedSource, before.ShaderPath)));
            CollectionAssert.AreNotEqual(before.GraphBytes, File.ReadAllBytes(before.ShaderPath));
            AssertDecalSnapshotPreserved(before, requireSameGraphBytes: false);
        }

        [Test]
        public void DecalGraphConverter_UnchangedOutputPreservesFileAndLoadedShader()
        {
            DecalGeneratedSnapshot before = PrepareDecalGeneratedSnapshot("DecalUnchangedOutput");
            UnityEngine.Shader loaded = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(before.ShaderPath);
            DateTime writeTime = File.GetLastWriteTimeUtc(before.ShaderPath);
            Assert.AreEqual(before.ShaderPath,
                Converter.RadialMaterialConverter.ConvertShaderGraphForTests(
                    DecalPackageGraphPath, before.ShaderPath));
            Assert.AreEqual(writeTime, File.GetLastWriteTimeUtc(before.ShaderPath),
                "同じ出力のためにGraphを破棄・書き換えてはいけません");
            Assert.AreSame(loaded, AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(before.ShaderPath));
            AssertDecalSnapshotPreserved(before, requireSameGraphBytes: true);
        }

        /// <summary>import完了後の例外でも、ディスクだけでなくロード済みMaterialのShaderを復旧します。</summary>
        [Test]
        public void DecalGraphConverter_PostImportFailureRestoresLoadedMaterial()
        {
            DecalGeneratedSnapshot before = PrepareDecalGeneratedSnapshot("DecalPostImportRollback");
            string source = File.ReadAllText(Converter.UnityAssetPathResolver.GetFullPath(DecalPackageGraphPath));
            string changed = source.Replace("\"m_Value\": 0.5,", "\"m_Value\": 0.625,");
            Assert.AreNotEqual(source, changed, "故障前に生成内容が実際に変化する検体が必要です");
            int callbackCount = 0;
            WithTemporaryDecalGraph(changed, changedSource =>
            {
                LogAssert.Expect(UnityEngine.LogType.Error,
                    new Regex(@"\[RadialConverter\][\s\S]*System\.IO\.IOException: Forced post-import Decal failure"));
                Assert.IsNull(Converter.RadialMaterialConverter.ConvertShaderGraphForTests(
                    changedSource, before.ShaderPath, importedPath =>
                    {
                        callbackCount++;
                        Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(importedPath));
                        CollectionAssert.AreNotEqual(before.GraphBytes, File.ReadAllBytes(importedPath),
                            "import前の失敗ではなく、異なるGraphがimportされた後に故障させます");
                        throw new IOException("Forced post-import Decal failure");
                    }));
            });
            Assert.AreEqual(1, callbackCount, "復旧importで故障注入を再実行してはいけません");
            AssertDecalSnapshotPreserved(before, requireSameGraphBytes: true);
        }

        /// <summary>
        /// Alpha契約が正常でも、使用中CFNのincludeが欠落したGraphのimportログエラーを成功扱いしません。
        /// 故意の壊れたimportが出す複数diagnosticsだけを、この同期呼出しの間に収集します。
        /// </summary>
        [Test]
        public void DecalGraphConverter_LoggedImportFailureRestoresPreviousAsset()
        {
            DecalGeneratedSnapshot before = PrepareDecalGeneratedSnapshot("DecalLoggedImportRollback");
            string source = File.ReadAllText(Converter.UnityAssetPathResolver.GetFullPath(DecalPackageGraphPath));
            string missingIncludeGuid = Guid.NewGuid().ToString("N");
            Assert.IsEmpty(AssetDatabase.GUIDToAssetPath(missingIncludeGuid));
            // 未知ノード型はURPが通常Shaderへ回復できるため、故障注入には使いません。
            // 最初の使用中Sampleノードのslots/edgesを保ち、欠落includeを参照する既知CFNへ替えます。
            var sampleType = new Regex(Regex.Escape("\"m_Type\": \"UnityEditor.ShaderGraph.SampleTexture2DNode\""));
            string broken = sampleType.Replace(source,
                "\"m_Type\": \"UnityEditor.ShaderGraph.CustomFunctionNode\"," +
                "\"m_SourceType\": 0,\"m_FunctionName\": \"OmniMissingIncludeProbe\"," +
                "\"m_FunctionSource\": \"" + missingIncludeGuid + "\"", 1);
            Assert.AreNotEqual(source, broken, "使用中のSampleTexture2DNodeが検体に必要です");
            WithTemporaryDecalGraph(broken, brokenSource =>
            {
                // 失敗位置をschema検査と混同しないため、共通Alpha契約は先に成功させます。
                Converter.OmniShaderGraphInjector.InjectRadialWarp(brokenSource);
                Assert.IsTrue(Converter.OmniShaderGraphInjector.TryValidateDecalProjectorGraph(
                    File.ReadAllText(brokenSource), out string schemaReason), schemaReason);
                var errors = new List<string>();
                UnityEngine.Application.LogCallback recordError = (message, stack, type) =>
                {
                    if (type == UnityEngine.LogType.Error || type == UnityEngine.LogType.Exception ||
                        type == UnityEngine.LogType.Assert) errors.Add(message);
                };
                bool previousIgnore = LogAssert.ignoreFailingMessages;
                int importedCount = 0;
                bool importedWasValid = true;
                bool importLoggedError = false;
                bool importedHasProjectorPass = true;
                string importedReason = string.Empty;
                string generated;
                UnityEngine.Application.logMessageReceived += recordError;
                LogAssert.ignoreFailingMessages = true;
                try
                {
                    generated = Converter.RadialMaterialConverter.ConvertShaderGraphForTests(
                        brokenSource, before.ShaderPath, importedPath =>
                        {
                            importedCount++;
                            importedWasValid = Converter.RadialMaterialConverter.TryValidateImportedShaderGraph(
                                importedPath, true, out importedReason);
                            UnityEditor.AssetImporters.ImportLog importLog = AssetImporter.GetImportLog(importedPath);
                            if (importLog != null)
                            {
                                foreach (UnityEditor.AssetImporters.ImportLog.ImportLogEntry entry in importLog.logEntries)
                                    importLoggedError |= (entry.flags & UnityEditor.AssetImporters.ImportLogFlags.Error) != 0;
                            }
                            UnityEngine.Shader imported = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(importedPath);
                            Assert.IsNotNull(imported, "missing Shaderではなくimport済みfallback Shaderを検査します");
                            importedHasProjectorPass =
                                Converter.OmniUrpSubshader.FindPass(imported, "DBufferProjector") >= 0 ||
                                Converter.OmniUrpSubshader.FindPass(imported, "DecalProjectorForwardEmissive") >= 0 ||
                                Converter.OmniUrpSubshader.FindPass(imported, "DecalScreenSpaceProjector") >= 0 ||
                                Converter.OmniUrpSubshader.FindPass(imported, "DecalGBufferProjector") >= 0;
                        });
                }
                finally
                {
                    LogAssert.ignoreFailingMessages = previousIgnore;
                    UnityEngine.Application.logMessageReceived -= recordError;
                }
                Assert.AreEqual(1, importedCount,
                    "import前の例外ではログのみのimport失敗を検査できません");
                Assert.IsTrue(importLoggedError, "Graph validation Errorがimportログに記録されていません");
                Assert.IsFalse(importedHasProjectorPass, "故障検体がErrorShaderへfallbackしていません");
                Assert.IsFalse(importedWasValid, "importログまたはProjector Passの欠落を拒否していません");
                Assert.IsNotEmpty(importedReason, "失敗の一次理由が必要です");
                Assert.IsNotEmpty(errors, "故意のGraph importエラーが記録されていません");
                Assert.IsTrue(errors.Exists(message =>
                    message.StartsWith("[RadialConverter]", StringComparison.Ordinal) &&
                    message.Contains("System.IO.InvalidDataException:") && message.Contains(importedReason)),
                    "Converterがログのみの失敗を変換失敗として報告していません");
                Assert.IsNull(generated);
            });
            AssertDecalSnapshotPreserved(before, requireSameGraphBytes: true);
        }

        private const string DecalPackageGraphPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Decal.shadergraph";

        /// <summary>再importを挟んでも検査対象の参照を持ち続ける、生成物だけのスナップショットです。</summary>
        private sealed class DecalGeneratedSnapshot
        {
            internal string ShaderPath;
            internal string MaterialPath;
            internal string ShaderGuid;
            internal byte[] GraphBytes;
            internal byte[] MetaBytes;
            internal byte[] SourceBytes;
            internal UnityEngine.Material HeldMaterial;
            internal string[] Keywords;
            internal string[] PassNames;
            internal int RenderQueue;
            internal float NormalBlend;
            internal UnityEngine.Texture BaseMap;
        }

        private static DecalGeneratedSnapshot PrepareDecalGeneratedSnapshot(string name)
        {
            string shaderPath = ShaderGraphTestRoot + "/" + name + ".shadergraph";
            string materialPath = ShaderGraphTestRoot + "/" + name + ".mat";
            Assert.AreEqual(shaderPath, Converter.RadialMaterialConverter.ConvertShaderGraphForTests(
                DecalPackageGraphPath, shaderPath));
            UnityEngine.Shader generated = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(shaderPath);
            Assert.IsNotNull(generated);
            var material = new UnityEngine.Material(generated);
            Assert.IsTrue(material.HasProperty("Normal_Blend"));
            Assert.IsTrue(material.HasProperty("Base_Map"));
            material.renderQueue = 2679;
            material.SetFloat("Normal_Blend", 0.37f);
            material.SetTexture("Base_Map", UnityEngine.Texture2D.whiteTexture);
            material.EnableKeyword("_DECAL_LAYERS");
            AssetDatabase.CreateAsset(material, materialPath);
            AssetDatabase.SaveAssetIfDirty(material);
            var snapshot = new DecalGeneratedSnapshot
            {
                ShaderPath = shaderPath, MaterialPath = materialPath,
                ShaderGuid = AssetDatabase.AssetPathToGUID(shaderPath),
                GraphBytes = File.ReadAllBytes(shaderPath), MetaBytes = File.ReadAllBytes(shaderPath + ".meta"),
                SourceBytes = File.ReadAllBytes(Converter.UnityAssetPathResolver.GetFullPath(DecalPackageGraphPath)),
                HeldMaterial = material, Keywords = material.shaderKeywords, RenderQueue = material.renderQueue,
                NormalBlend = material.GetFloat("Normal_Blend"), BaseMap = material.GetTexture("Base_Map"),
            };
            var sourceMaterial = new UnityEngine.Material(
                AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(DecalPackageGraphPath));
            try
            {
                snapshot.PassNames = ReadDecalPassNames(sourceMaterial);
                Assert.GreaterOrEqual(Converter.OmniUrpSubshader.FindPass(sourceMaterial.shader, "DBufferProjector"), 0,
                    "packageの正例がProjector Passを持つことを先に確認します");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sourceMaterial);
            }
            AssertDecalSnapshotPreserved(snapshot, requireSameGraphBytes: true);
            return snapshot;
        }

        // Material.passCount／GetPassName は Shader.globalRenderPipeline で選ばれた SubShader を見るため、
        // URP がまだ描画していない batchmode では Fallback の名前の無い Pass になる。URP 用 SubShader を直接読む。
        private static string[] ReadDecalPassNames(UnityEngine.Material material) =>
            Converter.OmniUrpSubshader.PassNames(material.shader);

        private static void AssertDecalSnapshotPreserved(DecalGeneratedSnapshot before, bool requireSameGraphBytes)
        {
            CollectionAssert.AreEqual(before.SourceBytes,
                File.ReadAllBytes(Converter.UnityAssetPathResolver.GetFullPath(DecalPackageGraphPath)),
                "元Graphを変更してはいけません");
            CollectionAssert.AreEqual(before.MetaBytes, File.ReadAllBytes(before.ShaderPath + ".meta"));
            if (requireSameGraphBytes)
                CollectionAssert.AreEqual(before.GraphBytes, File.ReadAllBytes(before.ShaderPath));
            Assert.AreEqual(before.ShaderGuid, AssetDatabase.AssetPathToGUID(before.ShaderPath));
            UnityEngine.Shader restored = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(before.ShaderPath);
            Assert.IsNotNull(restored, "復旧後のShaderをAssetDatabaseからロードできません");
            Assert.IsTrue(Converter.RadialMaterialConverter.TryValidateImportedShaderGraph(
                before.ShaderPath, true, out string reason), reason);
            Assert.IsNotNull(before.HeldMaterial, "保持中のMaterial参照が失われました");
            Assert.AreEqual(restored, before.HeldMaterial.shader,
                "保持中のMaterial.shaderが復旧後のShaderに戻っていません");
            UnityEngine.Material persisted = AssetDatabase.LoadAssetAtPath<UnityEngine.Material>(before.MaterialPath);
            Assert.IsNotNull(persisted);
            Assert.AreEqual(restored, persisted.shader);
            CollectionAssert.AreEquivalent(before.Keywords, before.HeldMaterial.shaderKeywords);
            Assert.AreEqual(before.RenderQueue, before.HeldMaterial.renderQueue);
            Assert.AreEqual(before.NormalBlend, before.HeldMaterial.GetFloat("Normal_Blend"));
            Assert.AreEqual(before.BaseMap, before.HeldMaterial.GetTexture("Base_Map"));
            CollectionAssert.AreEqual(before.PassNames, ReadDecalPassNames(before.HeldMaterial),
                "元GraphのPass名と件数を維持する必要があります");
        }

        private static void WithTemporaryDecalGraph(string text, Action<string> action)
        {
            string path = Path.Combine(Path.GetTempPath(), "OmniDecalContract-" + Guid.NewGuid().ToString("N") + ".shadergraph");
            try
            {
                File.WriteAllText(path, text);
                action(path);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        // 初期Alpha=1と編集値=0.25を区別する、GraphのUI設定と参照だけの最小検体です。
        private static string CreateDecalContractGraph() =>
            "{\"m_Type\":\"UnityEditor.ShaderGraph.GraphData\",\"m_ObjectId\":\"root\"," +
            "\"m_Nodes\":[{\"m_Id\":\"alpha\"}],\"m_Edges\":[]," +
            "\"m_FragmentContext\":{\"m_Blocks\":[{\"m_Id\":\"alpha\"}]}," +
            "\"m_ActiveTargets\":[{\"m_Id\":\"target\"}]}\n\n" +
            "{\"m_Type\":\"UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget\",\"m_ObjectId\":\"target\"," +
            "\"m_ActiveSubTarget\":{\"m_Id\":\"decal\"}}\n\n" +
            "{\"m_Type\":\"UnityEditor.Rendering.Universal.ShaderGraph.UniversalDecalSubTarget\",\"m_ObjectId\":\"decal\"," +
            "\"m_DecalData\":{\"affectsAlbedo\":true,\"affectsEmission\":false}}\n\n" +
            "{\"m_Type\":\"UnityEditor.ShaderGraph.BlockNode\",\"m_ObjectId\":\"alpha\"," +
            "\"m_SerializedDescriptor\":\"SurfaceDescription.Alpha\",\"m_Slots\":[{\"m_Id\":\"alpha-slot\"}]}\n\n" +
            "{\"m_Type\":\"UnityEditor.ShaderGraph.Vector1MaterialSlot\",\"m_ObjectId\":\"alpha-slot\"," +
            "\"m_Id\":0,\"m_SlotType\":0,\"m_StageCapability\":2,\"m_Value\":0.25,\"m_DefaultValue\":1.0}";

        [Test]
        public void RadialWarp_ProvidesFiniteInverseForDecalProjectorDepthReconstruction()
        {
            string warp = ReadSource("Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl");
            string inject = ReadSource("Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl");
            string graphNode = ReadSource("Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl");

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

        /// <summary>
        /// 検証用の変換済みの写しは、変換の対象に集めないこと。もう一度変換しようとした場合は、
        /// 対数の変換を二重に入れず、エラーとして断ること。
        /// </summary>
        [Test]
        public void ConvertedVerificationCopies_AreNotTargets_AndRefuseSecondInjection()
        {
            List<string> targets = CollectTargetsQuietly(out _);
            foreach (string path in OmniSrpShaderBatchGenerator.ConvertedVerificationCopies)
            {
                string source = ReadSource(path);
                Assert.That(source, Is.Not.Null, path + ": 一覧にあるシェーダーが見つかりません");
                int convertedPasses = Count(source, "/RadialVertexInject.hlsl\"");
                Assert.That(convertedPasses, Is.GreaterThan(0), path + ": 変換済みの写しではありません");
                CollectionAssert.DoesNotContain(targets, path);

                OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(source, path);
                int refused = result.Diagnostics.Count(diagnostic =>
                    diagnostic.Outcome == OmniShaderPatcher.InjectionOutcome.ConflictingHookRedefinition);
                Assert.That(refused, Is.EqualTo(convertedPasses),
                    path + ": 変換済みのPassの一部で、二重の変換を断っていません\n" + string.Join("\n", result.Diagnostics));
            }
        }

        [Test]
        public void HandWrittenCompleteRadialShader_DoesNotReceiveSecondVertexInjection()
        {
            // 手書きの完全Radial Shaderの代表として、6Passを持つLunarRockLitを読みます（旧ProceduralSurfaceは削除済み）。
            const string path =
                "Assets/Omni/Demos/Shared/Moon/Shaders/LunarRockLit.shader";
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

                // 注入診断は交点方式の複製前の件数。複製側も各 Pass の位置アサーションを保持する。
                List<SubShaderNode> subShaders = ParseSubShaders(r.Text);
                for (int index = 0; index < subShaders.Count; index++)
                {
                    SubShaderNode copy = subShaders[index];
                    if (!IsFacePlane(copy)) continue;

                    Assert.That(index + 1, Is.LessThan(subShaders.Count), path);
                    SubShaderNode original = subShaders[index + 1];
                    Assert.That(IsFacePlane(original), Is.False, path);
                    Assert.That(copy.Passes.Count, Is.EqualTo(original.Passes.Count), path);
                    for (int passIndex = 0; passIndex < copy.Passes.Count; passIndex++)
                    {
                        PassNode pass = copy.Passes[passIndex];
                        PassNode originalPass = original.Passes[passIndex];
                        string copyText = new TextSpan(pass.OpenBrace, pass.CloseBrace + 1).Of(r.Text);
                        string originalText = new TextSpan(originalPass.OpenBrace, originalPass.CloseBrace + 1)
                            .Of(r.Text);
                        int copyIncludes = Count(copyText, include);
                        int copyDefines = Count(copyText, expect);
                        Assert.That(copyIncludes, Is.EqualTo(Count(originalText, include)),
                            $"{path}: FacePlane {pass.Label} の注入 include");
                        Assert.That(copyDefines, Is.EqualTo(Count(originalText, expect)),
                            $"{path}: FacePlane {pass.Label} の位置アサーション");
                        includes -= copyIncludes;
                        defines -= copyDefines;
                    }
                }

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
                "Assets/SharedAssets/Shaders/HLSL/StencilOnly.shader";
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
        public void Patcher_ReplacesInjectedMotionVectorIncludes(
            [Values("Lit", "SimpleLit", "ComplexLit", "Unlit", "BakedLit")] string name)
        {
            string path = UrpRoot + "Shaders/" + name + ".shader";
            string source = ReadSource(path);
            Assert.IsNotNull(source, path + " が見つかりません");
            Assert.That(Count(source, UrpMotionVectors), Is.EqualTo(2), "前提: 標準の動きの計算を読む Pass が 2 つあります");

            // URP 17.6 までの置き場所(17.7 では中継ぎ)を読む自作 Shader も、同じように置き換えます。
            foreach (string location in new[] { UrpMotionVectors, UrpRoot + "ShaderLibrary/ObjectMotionVectors.hlsl" })
            {
                OmniShaderPatcher.PatchResult result =
                    OmniShaderGenerator.PatchText(source.Replace(UrpMotionVectors, location), path);

                Assert.That(result.Diagnostics.Any(diagnostic => diagnostic.IsError), Is.False);
                int replaced = Count(result.Text, "Assets/Omni/Core/Runtime/Sharders/RadialObjectMotionVectors.hlsl");
                Assert.That(replaced, Is.GreaterThanOrEqualTo(2), location);
                Assert.That(replaced % 2, Is.Zero, "SubShader ごとに 2 つの Pass があります: " + location);
                Assert.That(Count(result.Text, "/ObjectMotionVectors.hlsl"), Is.Zero,
                    "変換した Pass に、標準の動きの計算が残っています: " + location);
            }
        }

        /// <summary>URP が動きの計算をまた別の場所へ移したときに、黙って標準の計算を残さず、エラーで知らせること。</summary>
        [Test]
        public void Patcher_ReportsAnUnknownMotionVectorInclude()
        {
            const string path = UrpRoot + "Shaders/Unlit.shader";
            const string moved = UrpRoot + "Shaders/Moved/ObjectMotionVectors.hlsl";
            string source = ReadSource(path).Replace(UrpMotionVectors, moved);

            OmniShaderPatcher.PatchResult result = OmniShaderPatcher.Patch(source, path, "Tests/MovedMotionVectors",
                new MovedFileSystem(moved, UrpMotionVectors), RadialPipelineProfile.Universal);

            Assert.That(result.Diagnostics.Count(diagnostic => diagnostic.IsError && diagnostic.Detail != null &&
                diagnostic.Detail.Contains(moved)), Is.EqualTo(2), "MotionVectors と XRMotionVectors の 2 つの Pass");
        }

        /// <summary>実在するファイルを、別の置き場所にあるように見せます。</summary>
        private sealed class MovedFileSystem : IShaderFileSystem
        {
            private readonly UnityShaderFileSystem m_Files = new();
            private readonly string m_Moved, m_Actual;

            internal MovedFileSystem(string moved, string actual) => (m_Moved, m_Actual) = (moved, actual);

            public bool Exists(string logicalPath) => m_Files.Exists(Map(logicalPath));
            public string ReadAllText(string logicalPath) => m_Files.ReadAllText(Map(logicalPath));
            public bool IsEngineInclude(string rawIncludePath) => m_Files.IsEngineInclude(rawIncludePath);
            private string Map(string path) => path == m_Moved ? m_Actual : path;
        }

        private const string UrpRoot = "Packages/com.unity.render-pipelines.universal/";
        private const string UrpMotionVectors = UrpRoot + "Shaders/Utils/ObjectMotionVectors.hlsl";

        /// <summary>
        /// 注入済みSubShaderのShadowCaster passは、影受けと同じ物理world位置でcasterを焼く
        /// helperを参照します。標準helperのままだと、安全域外でUnity Transformがproxyになったときに
        /// casterだけがproxy空間に残り、影が消えるか別の場所へ落ちます。
        /// </summary>
        [Test]
        public void Patcher_ReplacesInjectedShadowCasterInclude()
        {
            const string path = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
            const string standard =
                "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl";
            const string radial = "Assets/Omni/Core/Runtime/Sharders/RadialShadowCasterPass.hlsl";
            string source = ReadSource(path);
            Assert.IsNotNull(source, path + " が見つかりません");
            int sourceCount = Count(source, standard);
            Assert.Greater(sourceCount, 0, "前提: LitにURP標準ShadowCaster helperが必要です");

            OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(source, path);

            Assert.Greater(result.InjectedCount, 0, "前提: Litへ頂点フックが注入されていません");
            foreach (string subShader in GetLitDepthVariants(result.Text))
            {
                Assert.AreEqual(sourceCount, Count(subShader, radial),
                    "注入済みShadowCaster passが物理位置helperへ接続されていません");
                Assert.AreEqual(0, Count(subShader, standard),
                    "Litの注入済みShadowCaster passにURP標準helperが残っています");
            }
        }
        /// <summary>
        /// 独自ShaderのShadowCaster passが本文で TransformObjectToWorld を直接呼ぶ場合、Core.hlslの直後に
        /// 影用の物理位置フックを挿入します。Forward passには挿入しません。
        /// </summary>
        [Test]
        public void Patcher_InsertsShadowCasterHooksIntoCustomShadowCasterPass()
        {
            const string core = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl";
            const string hooks = "Assets/Omni/Core/Runtime/Sharders/RadialShadowCasterHooks.hlsl";
            string source =
                "Shader \"Test/CustomShadow\" { SubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                "Pass { Name \"Forward\" Tags { \"LightMode\" = \"UniversalForward\" }\n" +
                "HLSLPROGRAM\n" +
                "#pragma vertex vert\n" +
                "#pragma fragment frag\n" +
                "#include \"" + core + "\"\n" +
                "struct A { float4 positionOS : POSITION; }; struct V { float4 positionCS : SV_POSITION; };\n" +
                "V vert(A i) { V o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); return o; }\n" +
                "half4 frag(V i) : SV_Target { return 1; }\n" +
                "ENDHLSL\n" +
                "}\n" +
                "Pass { Name \"ShadowCaster\" Tags { \"LightMode\" = \"ShadowCaster\" }\n" +
                "HLSLPROGRAM\n" +
                "#pragma vertex vert\n" +
                "#pragma fragment frag\n" +
                "#include \"" + core + "\"\n" +
                "struct A { float4 positionOS : POSITION; }; struct V { float4 positionCS : SV_POSITION; };\n" +
                "V vert(A i) { V o; float3 wp = TransformObjectToWorld(i.positionOS.xyz); o.positionCS = TransformWorldToHClip(wp); return o; }\n" +
                "half4 frag(V i) : SV_Target { return 0; }\n" +
                "ENDHLSL\n" +
                "}\n" +
                "} }\n";

            OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(source, "Assets/Tests/CustomShadow.shader");

            Assert.Greater(result.InjectedCount, 0, "前提: Forward passへ頂点フックが注入されること");
            // 可視パスが 1 つなので、交点方式の SubShader が先頭に足され、ShadowCaster も複製される。
            // 描画時にどちらの SubShader が選ばれても、影は同じ物理位置で描く必要がある。
            IEnumerable<string> variants = GetDepthVariants(result.Text, out List<SubShaderNode> nodes);
            foreach (string subShader in variants)
                Assert.AreEqual(1, Count(subShader, hooks), "SubShaderごとに、フックは1つだけ必要です");
            foreach (SubShaderNode subShader in nodes)
            {
                CollectionAssert.IsSupersetOf(
                    subShader.Passes.Select(pass => pass.LightMode), new[] { "UniversalForward", "ShadowCaster" });
                foreach (PassNode pass in subShader.Passes)
                {
                    string passText = new TextSpan(pass.OpenBrace, pass.CloseBrace + 1).Of(result.Text);
                    Assert.AreEqual(pass.LightMode == "ShadowCaster" ? 1 : 0, Count(passText, hooks),
                        "フックはShadowCaster passの中にだけ入れます: " + pass.Label);
                }
            }
        }

        /// <summary>
        /// URP以外のパイプラインを明示したSubShader（UnityToon.shaderのHDRP用など）は、URPでは選ばれないため
        /// 対象外として通し、URPに無いパッケージのincludeを未解決エラーにしません。URP用SubShaderは変換します。
        /// </summary>
        [Test]
        public void Patcher_SkipsSubShaderTaggedForAnotherPipeline()
        {
            const string core = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl";
            string Pass(string include) =>
                "Pass { Name \"Forward\"\nHLSLPROGRAM\n#pragma vertex vert\n#pragma fragment frag\n" +
                "#include \"Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl\"\n" +
                "#include \"" + include + "\"\n" +
                "struct A { float4 positionOS : POSITION; }; struct V { float4 positionCS : SV_POSITION; };\n" +
                "V vert(A i) { V o; float3 wp = TransformObjectToWorld(i.positionOS.xyz); o.positionCS = TransformWorldToHClip(wp); return o; }\n" +
                "half4 frag(V i) : SV_Target { return 0; }\nENDHLSL\n}\n";
            string source =
                "Shader \"Tests/MultiPipeline\" {\n" +
                "SubShader { Tags { \"RenderPipeline\"=\"HDRenderPipeline\" }\n" +
                Pass("Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl") + "}\n" +
                "SubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" + Pass(core) + "}\n" +
                "}\n";

            OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(source, "Assets/Tests/MultiPipeline.shader");

            var hdrp = result.Diagnostics.Where(d => d.SubShaderIndex == 0).ToList();
            Assert.IsNotEmpty(hdrp, "前提: HDRP用SubShaderのPassが診断に出ること");
            Assert.That(hdrp.All(d => d.Outcome == OmniShaderPatcher.InjectionOutcome.NotUrpPass), Is.True,
                "HDRP用SubShaderは対象外として通します: " + string.Join("; ", hdrp));
            Assert.That(result.Diagnostics.Any(d => d.IsError), Is.False, "未解決includeのエラーを出しません");
            Assert.That(result.Diagnostics.Any(d => d.SubShaderIndex == 1 && d.Outcome == OmniShaderPatcher.InjectionOutcome.Injected),
                Is.True, "URP用SubShaderは従来どおり変換します: " + string.Join("; ", result.Diagnostics));
        }

        /// <summary>
        /// SpeedTreeのShadowCaster passは、共有Passファイルの SHADOW_CASTER 分岐で位置を作ります。
        /// そのPassファイルのincludeの直前へ影用の物理位置フックを挿入し、casterを影受けと同じ位置へ揃えます。
        /// </summary>
        [Test]
        public void Patcher_InsertsShadowCasterHooksBeforeSpeedTreePassFile()
        {
            const string path = "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8.shader";
            const string hooks = "Assets/Omni/Core/Runtime/Sharders/RadialShadowCasterHooks.hlsl";
            string source = ReadSource(path);
            Assert.IsNotNull(source, path + " が見つかりません");

            OmniShaderPatcher.PatchResult result = OmniShaderGenerator.PatchText(source, path);

            Assert.AreEqual(1, Count(result.Text, hooks), "ShadowCaster passにだけフックを入れます");
            int casterPass = result.Text.IndexOf("Name \"ShadowCaster\"", StringComparison.Ordinal);
            int hooksIndex = result.Text.IndexOf(hooks, StringComparison.Ordinal);
            int passFileIndex = result.Text.IndexOf("SpeedTree8Passes.hlsl", hooksIndex, StringComparison.Ordinal);
            Assert.Greater(hooksIndex, casterPass, "フックはShadowCaster passの中");
            Assert.Greater(passFileIndex, hooksIndex, "フックはPassファイルのincludeより前");
        }

        /// <summary>
        /// SpeedTreeのShadowCasterへフックを入れた生成物が、実際にコンパイルできることを確認します。
        /// </summary>
        [Test]
        public void GeneratedSpeedTreeShaders_CompileWithShadowHooks()
        {
            string[] sources =
            {
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8.shader",
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7.shader",
                "Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Billboard.shader",
            };
            foreach (string source in sources)
            {
                string generated = Converter.RadialMaterialConverter.GetOmniOutputPath(source);
                UnityEngine.Shader shader = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(generated);
                Assert.IsNotNull(shader, generated + " がありません。Generate All SRP Shaders を実行してください");
                StringAssert.Contains("RadialShadowCasterHooks.hlsl", File.ReadAllText(Path.GetFullPath(generated)));
                Assert.IsFalse(ShaderUtil.ShaderHasError(shader), generated + " がコンパイルエラーです");
            }
        }

        /// <summary>
        /// ShadowCasterへ影用の物理位置フックを挿入した独自Shaderの生成物が、実際にコンパイルできることを確認します
        /// （フックのマクロとRadialInject.hlslの取り込み順の誤りは、文字列の検査では見つかりません）。
        /// </summary>
        [Test]
        public void GeneratedCustomShadowCasterShader_CompilesWithShadowHooks()
        {
            const string folder = "Assets/Developer/Tests/Temp";
            const string path = folder + "/CustomShadowCompile.shader";
            string source =
                "Shader \"Omni/Tests/CustomShadowCompile\" { SubShader { Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
                "Pass { Name \"Forward\" Tags { \"LightMode\" = \"UniversalForward\" }\n" +
                "HLSLPROGRAM\n" +
                "#pragma vertex vert\n" +
                "#pragma fragment frag\n" +
                "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
                "struct A { float4 positionOS : POSITION; }; struct V { float4 positionCS : SV_POSITION; };\n" +
                "V vert(A i) { V o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); return o; }\n" +
                "half4 frag(V i) : SV_Target { return half4(1, 1, 1, 1); }\n" +
                "ENDHLSL\n" +
                "}\n" +
                "Pass { Name \"ShadowCaster\" Tags { \"LightMode\" = \"ShadowCaster\" }\n" +
                "ZWrite On ZTest LEqual ColorMask 0\n" +
                "HLSLPROGRAM\n" +
                "#pragma vertex vert\n" +
                "#pragma fragment frag\n" +
                "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
                "struct A { float4 positionOS : POSITION; }; struct V { float4 positionCS : SV_POSITION; };\n" +
                "V vert(A i) { V o; float3 wp = TransformObjectToWorld(i.positionOS.xyz); o.positionCS = TransformWorldToHClip(wp); return o; }\n" +
                "half4 frag(V i) : SV_Target { return 0; }\n" +
                "ENDHLSL\n" +
                "}\n" +
                "} }\n";

            string generated = null;
            try
            {
                Directory.CreateDirectory(Path.GetFullPath(folder));
                File.WriteAllText(Path.GetFullPath(path), source);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

                generated = OmniShaderGenerator.Generate(path);
                Assert.IsFalse(string.IsNullOrEmpty(generated), "独自Shaderの生成に失敗しました");
                UnityEngine.Shader shader = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(generated);
                Assert.IsNotNull(shader, generated);
                StringAssert.Contains("RadialShadowCasterHooks.hlsl", File.ReadAllText(Path.GetFullPath(generated)));
                Assert.IsFalse(ShaderUtil.ShaderHasError(shader), "ShadowCasterフックを入れた生成物がコンパイルエラーです");
            }
            finally
            {
                if (!string.IsNullOrEmpty(generated)) AssetDatabase.DeleteAsset(generated);
                AssetDatabase.DeleteAsset(path);
            }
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

                string omniPath=Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                if (!File.Exists(Path.GetFullPath(omniPath))) continue;

                inspected++;
                if (OmniShaderGenerator.IsGeneratedShaderStale(path,out string reason))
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
            const string dotsPragmas =
                "#include_with_pragmas \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl\"";
            const string pickingPlatformTargetsAndDots =
                "#if UNITY_PLATFORM_ANDROID || (UNITY_PLATFORM_WEBGL && !SHADER_API_WEBGPU) || UNITY_PLATFORM_UWP\n" +
                "                #pragma target 3.5\n" +
                "            #else\n" +
                "                #pragma target 4.5\n" +
                "            #endif\n" +
                "            #include_with_pragmas \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl\"";
            foreach (string subShader in GetLitDepthVariants(r.Text))
            {
                Assert.AreEqual(1, Count(subShader, "\"LightMode\" = \"Picking\""),
                    "各 SubShader に ScenePickingPass が1つ必要です");
                Assert.AreEqual(1, Count(subShader, "\"LightMode\" = \"SceneSelectionPass\""),
                    "各 SubShader に SceneSelectionPass が1つ必要です");
                Assert.AreEqual(2, Count(subShader, "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"));
                Assert.AreEqual(Count(source, dotsPragmas) + 2, Count(subShader, dotsPragmas),
                    "PickingとSceneSelectionの両方にEntities Graphics用DOTS variantが必要です");
                Assert.AreEqual(2, Count(subShader, pickingPlatformTargetsAndDots),
                    "URP DOTS.hlslと同じプラットフォーム別Shader ModelとDOTS variantが両選択パスに必要です");
            }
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

        /// <summary>
        /// SpeedTree 7/8は上流がSceneSelectionPassだけを持ちます。片側の存在を理由に
        /// Pickingまで追加済みとみなすと、Radial表示位置でのクリック選択だけが欠落します。
        /// </summary>
        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7.shader")]
        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8.shader")]
        public void MissingPickingPass_IsAddedWithoutDuplicatingExistingSceneSelectionPass(
            string path)
        {
            string source = ReadSource(path);
            Assert.IsNotNull(source, path);
            int pickingInSource = Count(source, "\"LightMode\" = \"Picking\"");
            int selectionInSource = Count(
                source, "\"LightMode\" = \"SceneSelectionPass\"");
            Assert.AreEqual(0, pickingInSource, "前提: 上流SpeedTreeにはPickingがありません");
            Assert.Greater(selectionInSource, 0,
                "前提: 上流SpeedTreeはSceneSelectionPassを持ちます");

            OmniShaderPatcher.PatchResult result =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(result.Parsed);
            Assert.Greater(result.InjectedCount, 0);
            Assert.AreEqual(1, Count(result.Text, "\"LightMode\" = \"Picking\""),
                "欠けていたScenePickingPassを追加する必要があります");
            Assert.AreEqual(
                selectionInSource,
                Count(result.Text, "\"LightMode\" = \"SceneSelectionPass\""),
                "既存SceneSelectionPassを重複させてはいけません");
            string normalized = result.Text.Replace("\r\n", "\n");
            StringAssert.DoesNotContain(
                "\n    \n        Pass\n",
                normalized,
                "SubShader閉じ括弧のindentを合成pass直前の空白行へ残してはいけません");
        }

        /// <summary>
        /// 公式Terrain closureのPickingは穴マスクとAdd/Base/Basemap参照を扱う専用generatorが
        /// 所有し、汎用passを先に合成して専用処理を短絡させないことを確認します。
        /// </summary>
        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit.shader")]
        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitAdd.shader")]
        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitBase.shader")]
        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitBasemapGen.shader")]
        public void TerrainClosureSources_DoNotReceiveGenericScenePickingPass(string path)
        {
            string source = ReadSource(path);
            Assert.IsNotNull(source, path);

            OmniShaderPatcher.PatchResult result =
                OmniShaderGenerator.PatchText(source, path);

            Assert.IsTrue(result.Parsed);
            Assert.AreEqual(
                Count(source, "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"),
                Count(result.Text, "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"),
                "Terrain専用generatorより先に汎用Scene View passを合成してはいけません");
            Assert.AreEqual(
                Count(source, "\"LightMode\" = \"Picking\""),
                Count(result.Text, "\"LightMode\" = \"Picking\""),
                "Terrain closureのPicking所有数は汎用Patcherで変更しません");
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

        /// <summary>Lit の交点方式とフォールバックを描画時の選択順で取得します。</summary>
        private static IEnumerable<string> GetLitDepthVariants(string text) => GetDepthVariants(text, out _);

        private static IEnumerable<string> GetDepthVariants(string text, out List<SubShaderNode> subShaders)
        {
            subShaders = ParseSubShaders(text);
            Assert.That(subShaders, Has.Count.EqualTo(2));
            Assert.That(IsFacePlane(subShaders[0]), Is.True, "交点方式は先頭に必要です");
            Assert.That(IsFacePlane(subShaders[1]), Is.False, "従来方式へのフォールバックが必要です");
            return subShaders.Select(subShader =>
                new TextSpan(subShader.OpenBrace, subShader.CloseBrace + 1).Of(text));
        }

        private static List<SubShaderNode> ParseSubShaders(string text)
        {
            bool parsed = ShaderLabParser.TryParse(
                text, out ShaderLabDocument document, out string error, out int errorOffset);
            Assert.That(parsed, Is.True, $"ShaderLab の解析に失敗しました ({errorOffset}): {error}");
            return document.Shader.SubShaders;
        }

        private static bool IsFacePlane(SubShaderNode subShader) =>
            subShader.Tags?.Find(HlslRadialFacePlaneRewrite.FacePlaneTagName) ==
                HlslRadialFacePlaneRewrite.FacePlaneTagValue;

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
