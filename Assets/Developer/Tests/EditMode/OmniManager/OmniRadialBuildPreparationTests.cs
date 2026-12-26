using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Converter;
using Omni.Converter.Guarantees;
using Omni.Editor.Build;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Player Buildの前の準備（<see cref="OmniRadialBuildPreparation"/>）の契約です。
    /// 対数が要らないビルドでは何もせず、要るビルドでは生成物が揃わなければ止めます（Fail Closed）。
    /// 対数が要るかは<see cref="OmniBuildRadialScope"/>の判定です（判定できないSceneは対数とみなす）。
    /// </summary>
    public sealed class OmniRadialBuildPreparationTests
    {
        private const string MissingSource =
            OmniStandardUrpSources.UrpPrefix + "Shaders/OmniBuildPreparationTestMissing.shader";
        private const string SsaoRendererPath = "Assets/Settings/PC/PC_High_Renderer.asset";

        [TearDown]
        public void TearDown()
        {
            // Managerが登録した本来の判定へ戻す。
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => OmniRenderingModeSettings.AutoApplyActive);
        }

        [Test]
        public void RequiresRadial_IsFalseWithoutRadialSignals()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => false);

            // 有効なRadialCameraの無いSceneだけなら、対数は要らない。
            using (OmniBuildRadialScope.OverrideClassifierForTests(
                       _ => new OmniSceneRadialClassification(OmniSceneRadialUsage.Standard, "no RadialCamera")))
            {
                Assert.IsFalse(
                    OmniRadialBuildPreparation.RequiresRadial(new[] { "Assets/StandardScene.unity" }, out string why), why);
                Assert.IsEmpty(why);
            }
        }

        [Test]
        public void RequiresRadial_IsTrueWhenASceneCannotBeJudged()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => false);

            // 存在しないSceneは判定できないので、対数が要るものとみなす（Fail Closed）。理由にSceneを出す。
            Assert.IsTrue(
                OmniRadialBuildPreparation.RequiresRadial(new[] { "Assets/NoSuchScene.unity" }, out string why));
            StringAssert.Contains("Assets/NoSuchScene.unity", why);
        }

        [Test]
        public void RequiresRadial_IsTrueWhenManagerRecordsLogarithmic()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);

            Assert.IsTrue(
                OmniRadialBuildPreparation.RequiresRadial(new[] { "Assets/NoSuchScene.unity" }, out string why));
            StringAssert.Contains("Manager", why);
        }

        [Test]
        public void TryVerify_FailsClosedWhenAGeneratedShaderIsMissing()
        {
            Assert.IsFalse(OmniRadialBuildPreparation.TryVerify(out string reason, new[] { MissingSource }));
            StringAssert.Contains(RadialMaterialConverter.GetOmniOutputPath(MissingSource), reason);
        }

        [Test]
        public void Prepare_DoesNothingWhenRadialIsNotRequired()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => false);

            // 対数を使わないビルドでは、対数版を作り直さない（Omniはそのビルドに関与しない）。
            var requested = new List<string>();
            using (OmniBuildRadialScope.OverrideClassifierForTests(
                       _ => new OmniSceneRadialClassification(OmniSceneRadialUsage.Standard, "no RadialCamera")))
            using (OmniRadialBuildPreparation.OverrideForTests(
                       (string urpRelativePath, out string reason) =>
                       {
                           requested.Add(urpRelativePath);
                           reason = "must not be called";
                           return null;
                       },
                       null))
            {
                Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/StandardScene.unity" }));
            }

            CollectionAssert.IsEmpty(requested);
        }

        [Test]
        public void Prepare_GeneratesTheStandardSetAndThenVerifies()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);

            Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
            Assert.IsTrue(OmniRadialBuildPreparation.TryVerify(out string reason), reason);
        }

        [Test]
        public void Prepare_RegeneratesAMissingShaderWithTheComputedGuid()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);
            Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
            // 参照されることの少ない1本を消し、ビルドの前の準備が、元のGUIDから計算したGUIDで作り直すことを確かめる。
            string source = OmniStandardUrpSources.UrpPrefix + "Shaders/SpatialMappingWireframe.shader";
            string output = RadialMaterialConverter.GetOmniOutputPath(source);
            Assert.IsTrue(OmniGeneratedShaderGuid.TryCompute(output, out string guid), output);
            try
            {
                Assert.IsTrue(AssetDatabase.DeleteAsset(output), output);
                Assert.IsFalse(OmniRadialBuildPreparation.TryVerify(out _));

                Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));

                Assert.IsTrue(OmniRadialBuildPreparation.TryVerify(out string reason), reason);
                Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(output));
            }
            finally
            {
                OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" });
            }
        }

        [Test]
        public void Prepare_SynchronizesAStaleSsaoCacheWithoutRendering()
        {
            // 切替の前に作られたSSAO featureは、URP原本のshaderをcacheに持ち続ける。通常の同期は描画の直前なので、
            // 描画の起きない背面のEditorやbatchmodeでは古いまま残り、ビルドの検査で止まっていた。
            bool wasConnected = OmniSsaoResourceAdapter.IsConnectedToGenerated();
            Assert.That(OmniSsaoResourceAdapter.TryInstall(out string error), Is.True, error);
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(SsaoRendererPath);
            Assert.That(renderer, Is.Not.Null, SsaoRendererPath);
            var feature = (ScreenSpaceAmbientOcclusion)renderer.rendererFeatures.Single(
                candidate => candidate is ScreenSpaceAmbientOcclusion);
            FieldInfo shaderField = typeof(ScreenSpaceAmbientOcclusion).GetField(
                "m_RasterizationShader", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(shaderField, Is.Not.Null);
            try
            {
                feature.Dispose();
                shaderField.SetValue(feature, AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.SourceShaderPath));
                feature.Create();
                Assert.That(OmniSsaoResourceAdapter.TryValidateInstalled(out string stale), Is.False,
                    "前提: 描画を挟まなければcacheは古いままになる。");
                StringAssert.Contains("stale", stale);
                // ビルドの検査は、この状態に Manager の導入ではなく、ビルドの前の準備（Prepare）を案内する。
                Assert.That(OmniSsaoResourceAdapter.DiagnoseInstalled(out string diagnosed),
                    Is.EqualTo(OmniSsaoResourceAdapter.InstallProblem.StaleFeatureCache), diagnosed);
                Assert.That(OmniSsaoResourceAdapter.DiagnoseInstalled(out string scopedError, renderer),
                    Is.EqualTo(OmniSsaoResourceAdapter.InstallProblem.StaleFeatureCache), scopedError);
                var unrelatedRenderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                try
                {
                    Assert.That(OmniSsaoResourceAdapter.DiagnoseInstalled(out scopedError, unrelatedRenderer),
                        Is.EqualTo(OmniSsaoResourceAdapter.InstallProblem.None), scopedError);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(unrelatedRenderer);
                }
                string guidance = OmniForwardRenderingPathValidator.DescribeSsaoBuildFailure(
                    "Main Camera", "Assets/Scenes/A.unity", renderer.name,
                    OmniSsaoResourceAdapter.InstallProblem.StaleFeatureCache, diagnosed);
                StringAssert.Contains("OmniRadialBuildPreparation.Prepare", guidance);
                StringAssert.DoesNotContain(Omni.Localization.OmniL10n.Tr("Install Omni Shader"), guidance);

                OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);
                // この試験が見るのはSSAOのcacheの同期だけです。Prepareは毎回の作り直しと判定で止まり得るので、生成物があれば
                // 作り直さずに使い、判定は全て保証済みに固定します（共有Editorの判定の置き場や生成の結果に依らず決定的にする）。
                using (OmniRadialBuildPreparation.OverrideForTests(
                           (string urpRelativePath, out string reason) =>
                           {
                               Shader existing = AssetDatabase.LoadAssetAtPath<Shader>(
                                   OmniStandardUrpSources.GetGeneratedShaderPath(urpRelativePath));
                               if (existing != null && !ShaderUtil.ShaderHasError(existing))
                               {
                                   reason = string.Empty;
                                   return existing;
                               }

                               return OmniStandardUrpSources.EnsureGenerated(urpRelativePath, out reason);
                           },
                           item => Verdict(item, OmniConversionVerdictKind.Guaranteed)))
                {
                    Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
                }

                Assert.That(OmniSsaoResourceAdapter.TryValidateInstalled(out error), Is.True, error);

                // Prepare 後に Renderer が作り直され、元の shader の Material へ戻る場合を再現する。
                feature.Dispose();
                shaderField.SetValue(feature, AssetDatabase.LoadAssetAtPath<Shader>(OmniSsaoResourceAdapter.SourceShaderPath));
                feature.Create();
                Assert.That(OmniSsaoResourceAdapter.DiagnoseInstalled(out scopedError, renderer),
                    Is.EqualTo(OmniSsaoResourceAdapter.InstallProblem.StaleFeatureCache), scopedError);
                Assert.That(OmniSsaoResourceAdapter.PrepareRendererForBuild(renderer, out scopedError),
                    Is.EqualTo(OmniSsaoResourceAdapter.InstallProblem.None), scopedError);
                Assert.That(OmniSsaoResourceAdapter.DiagnoseInstalled(out scopedError, renderer),
                    Is.EqualTo(OmniSsaoResourceAdapter.InstallProblem.None), scopedError);
            }
            finally
            {
                // 試験の前に接続していなかったときだけ外します（共有Editorの対数表示のSSAOを外したままにしない）。
                if (!wasConnected) OmniSsaoResourceAdapter.TryRestore(out _);
            }
        }

        [Test]
        public void Guard_StopsABuildThatSkippedThePreparation()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);
            Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
            string output = RadialMaterialConverter.GetOmniOutputPath(
                OmniStandardUrpSources.UrpPrefix + "Shaders/SpatialMappingWireframe.shader");
            try
            {
                Assert.IsTrue(AssetDatabase.DeleteAsset(output), output);

                var guard = new OmniRadialBuildPreparationGuard();
                BuildFailedException exception =
                    Assert.Throws<BuildFailedException>(() => guard.OnPreprocessBuild(null));
                StringAssert.Contains(output, exception.Message);
                // ビルドの最中には生成しない。
                Assert.IsNull(AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(output));
            }
            finally
            {
                OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" });
            }

            // Guardは、このテストのPrepareが扱った項目のほかに、Build SettingsのSceneが参照するVFXやGraphの判定も読みます。
            // それらの判定は共有Editorの前の切替の結果（SessionStateに残った「変換不能」など）で変わるので、この確認は
            // Prepareが付けた判定（標準の元と、接続済みのSSAO）だけで行い、他の項目は判定なし（警告だけ）として読みます。
            var prepared = new HashSet<string>(OmniStandardUrpSources.ModuleSources, StringComparer.Ordinal)
            {
                OmniStandardUrpSources.DecalGraph,
            };
            if (OmniSsaoResourceAdapter.IsConnectedToGenerated())
            {
                prepared.Add(OmniStandardUrpSources.Ssao);
            }

            using (OmniRadialBuildPreparation.OverrideForTests(
                       null,
                       item => prepared.Contains(item) &&
                               OmniConversionGuarantee.TryGetVerdict(item, out OmniConversionVerdict verdict)
                           ? verdict
                           : null))
            {
                Assert.DoesNotThrow(() => new OmniRadialBuildPreparationGuard().OnPreprocessBuild(null));
            }
        }

        [Test]
        public void Guard_StopsABuildWhoseSceneRefersToAMissingMaterialCopy()
        {
            const string folder = "Assets/__OmniRadialBuildPreparationTests";
            const string litPath = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Lit.mat";
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);
            OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" });
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            AssetDatabase.DeleteAsset(folder);
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
            try
            {
                string path = folder + "/Missing.unity";
                var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                    UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
                GameObject.CreatePrimitive(PrimitiveType.Cube).GetComponent<Renderer>().sharedMaterial =
                    AssetDatabase.LoadAssetAtPath<Material>(litPath);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, path);
                UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                    UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
                // 元の無い写しへの参照に書き換えます。
                string text = System.IO.File.ReadAllText(path), material = AssetDatabase.AssetPathToGUID(litPath);
                StringAssert.Contains(material, text);
                System.IO.File.WriteAllText(path, text.Replace(material, OmniMaterialCopies.ComputeGuid(
                    OmniMaterialCopies.Kind.Radial, new string('f', 32), 2100000)));
                AssetDatabase.ImportAsset(path);
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(path, true) };
                Assert.IsTrue(OmniRadialBuildPreparation.TryVerify(out string reason), reason);

                BuildFailedException exception = Assert.Throws<BuildFailedException>(
                    () => new OmniRadialBuildPreparationGuard().OnPreprocessBuild(null));
                StringAssert.Contains(path, exception.Message);
            }
            finally
            {
                EditorBuildSettings.scenes = scenes;
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void Prepare_RegeneratesEvenWhenOutputsExist_LogsVerdicts()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);
            Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
            Assert.IsTrue(OmniRadialBuildPreparation.TryVerify(out string ready), ready);

            var expected = new List<string>();
            foreach (string source in OmniStandardUrpSources.ModuleSources)
            {
                expected.Add(source.Substring(OmniStandardUrpSources.UrpPrefix.Length));
            }

            expected.Add(OmniStandardUrpSources.DecalGraph.Substring(OmniStandardUrpSources.UrpPrefix.Length));
            string validatedOnly = OmniStandardUrpSources.UrpPrefix + "Shaders/SpatialMappingWireframe.shader";
            // 共有resourceへ接続したSSAOも、UrpShaderLab の判定に数えます（このEditorの接続の状態に合わせる）。
            int guaranteedShaderLab = 16 + (OmniSsaoResourceAdapter.IsConnectedToGenerated() ? 1 : 0);
            var requested = new List<string>();
            // ビルドログの行は Omni の表示言語へ訳します。日本語の文で確かめるので、言語を日本語に固定します。
            using (new OmniL10nLocaleScope("ja"))
            using (OmniRadialBuildPreparation.OverrideForTests(
                       (string urpRelativePath, out string reason) =>
                       {
                           requested.Add(urpRelativePath);
                           return OmniStandardUrpSources.EnsureGenerated(urpRelativePath, out reason);
                       },
                       item => Verdict(
                           item,
                           item == validatedOnly
                               ? OmniConversionVerdictKind.ValidatedOnly
                               : OmniConversionVerdictKind.Guaranteed)))
            {
                LogAssert.Expect(LogType.Log, new Regex(
                    @"^\[Omni\]\[Build Preparation\] 変換保証 UrpShaderLab: 保証済み " + guaranteedShaderLab +
                    @"／検査のみ合格 1／変換不能 0（Urp\.17_6、検証 6000\.6\.4f1）。"));
                LogAssert.Expect(LogType.Log, new Regex(
                    @"^\[Omni\]\[Build Preparation\] 変換保証 UrpShaderGraph: 保証済み 1／検査のみ合格 0／変換不能 0（UrpGraph\.17_6、"));
                // 「検査のみ合格」ではビルドを止めない。
                Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
            }

            // 生成物が揃っていても、標準の全ての元について作り直しを頼む。
            CollectionAssert.AreEquivalent(expected, requested);
        }

        [Test]
        public void Guard_FailsOnUnconvertible_WarnsWithoutVerdict()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);
            Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
            string broken = OmniStandardUrpSources.UrpPrefix + "Shaders/SpatialMappingWireframe.shader";
            var guard = new OmniRadialBuildPreparationGuard();

            using (OmniRadialBuildPreparation.OverrideForTests(
                       null,
                       item => Verdict(
                           item,
                           item == broken ? OmniConversionVerdictKind.Unconvertible : OmniConversionVerdictKind.Guaranteed)))
            {
                BuildFailedException exception =
                    Assert.Throws<BuildFailedException>(() => guard.OnPreprocessBuild(null));
                StringAssert.Contains(broken, exception.Message);
                StringAssert.Contains("anchor not found", exception.Message);
            }

            // 判定が無い（Prepare を通っていない）ときは、止めずに警告だけ出す（文は日本語に固定して確かめる）。
            using (new OmniL10nLocaleScope("ja"))
            using (OmniRadialBuildPreparation.OverrideForTests(null, item => null))
            {
                LogAssert.Expect(LogType.Warning, new Regex(@"^\[Omni\]\[Build Preparation\] 変換保証の判定がありません"));
                Assert.DoesNotThrow(() => guard.OnPreprocessBuild(null));
            }

            // 「検査のみ合格」だけなら止めない。
            using (OmniRadialBuildPreparation.OverrideForTests(
                       null, item => Verdict(item, OmniConversionVerdictKind.ValidatedOnly)))
            {
                Assert.DoesNotThrow(() => guard.OnPreprocessBuild(null));
            }
        }

        private static OmniConversionVerdict Verdict(string item, OmniConversionVerdictKind kind)
        {
            bool graph = item.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase);
            bool vfx = item.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase);
            var verdict = new OmniConversionVerdict
            {
                kind = kind,
                family = vfx
                    ? OmniConversionFamily.Vfx
                    : graph ? OmniConversionFamily.UrpShaderGraph : OmniConversionFamily.UrpShaderLab,
                item = item,
                rowItem = item,
                ruleId = vfx ? "Vfx.17_6" : graph ? "UrpGraph.17_6" : "Urp.17_6",
                unityVersion = "6000.6.4f1",
                verifiedUnity = "6000.6.4f1",
            };
            if (kind == OmniConversionVerdictKind.Unconvertible)
            {
                verdict.reasons.Add(OmniVerdictReason.ConversionFailed);
                verdict.detail = "anchor not found";
            }

            return verdict;
        }

        /// <summary>
        /// ビルドするSceneが空のとき、準備の判定（Prepare／RequiresRadial）はビルド本体の判定
        /// （<see cref="OmniBuildRadialScope.ForBuild"/>）と同じSceneの集合を使う。空のまま判定すると「判定できない」として
        /// 標準のビルドにも対数の準備が走り、「対数を使わないビルドにOmniは関与しない」に反する（レビューで見つかった回帰）。
        /// </summary>
        [Test]
        public void ResolveScenes_EmptyList_UsesTheSameScenesAsTheBuildDecision()
        {
            Assert.That(OmniRadialBuildPreparation.ResolveScenes(null),
                Is.EqualTo(OmniBuildRadialScope.ResolveRequestedScenes(null)));
            Assert.That(OmniRadialBuildPreparation.ResolveScenes(Array.Empty<string>()),
                Is.EqualTo(OmniBuildRadialScope.ResolveRequestedScenes(null)));
            // 明示したSceneは、そのまま（重複と空は除く）。
            Assert.That(OmniRadialBuildPreparation.ResolveScenes(new[] { "Assets/A.unity", "Assets/A.unity", "" }),
                Is.EqualTo(new List<string> { "Assets/A.unity" }));
        }

        [Test]
        public void BuildPlayerHandler_IsRegisteredByTheEditor()
        {
            bool found = false;
            foreach (FieldInfo field in typeof(BuildPlayerWindow).GetFields(
                         BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (typeof(Delegate).IsAssignableFrom(field.FieldType) && field.GetValue(null) != null &&
                    field.Name.IndexOf("handler", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found = true;
                }
            }

            Assert.IsTrue(found, "BuildPlayerWindowのビルドハンドラが登録されていない。");
        }
    }
}
