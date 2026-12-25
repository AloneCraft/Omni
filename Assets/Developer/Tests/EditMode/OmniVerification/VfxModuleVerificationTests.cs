using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Converter;
using Omni.Verification.Editor;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.VFX;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// VFX の出力を1つずつ分離した Module Scene（<see cref="VfxModuleDefinitions"/>）の構成と、GPU で撮影した採点を確かめます。
    /// 採点（<see cref="VfxModuleVerification.Score"/>）は、近い群で標準と Radial が一致し、遠い群で VFX と参照メッシュの
    /// 形と明るさが一致することを求めます（照明に写像後の位置が入ると、Lit の出力で一致しなくなる）。
    /// </summary>
    public sealed class VfxModuleVerificationTests
    {
        private const string TemporaryFolder = "Assets/__OmniVfxModuleTest";

        private static IEnumerable<string> Modules() => VfxModuleDefinitions.All.Select(definition => definition.Name);

        [TearDown]
        public void TearDown()
        {
            if (AssetDatabase.IsValidFolder(TemporaryFolder)) AssetDatabase.DeleteAsset(TemporaryFolder);
        }

        [Test]
        public void Manifest_全ての出力の作成の結果を持つ()
        {
            Assert.That(File.Exists(VfxModuleDefinitions.ManifestPath), Is.True,
                "一覧がありません。author-vfx-module-fixtures で作ります。");
            string text = File.ReadAllText(VfxModuleDefinitions.ManifestPath);
            foreach (VfxModuleDefinition definition in VfxModuleDefinitions.All)
            {
                StringAssert.Contains("\"name\": \"" + definition.Name + "\"", text);
            }
            foreach ((string name, string _) in VfxModuleDefinitions.Unavailable)
            {
                StringAssert.Contains("\"name\": \"" + name + "\"", text);
            }
        }

        [TestCaseSource(nameof(Modules))]
        public void Scene_fixtureのある出力はSceneと部品がそろう(string module)
        {
            VfxModuleDefinition definition = VfxModuleDefinitions.Find(module);
            var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(VfxModuleDefinitions.FixturePath(definition));
            if (asset == null)
            {
                Assert.Ignore(module + " は fixture が無い出力（一覧の理由を参照）。");
            }
            Assert.That(RadialVfxBackend.GenerateForAssetPaths(new[] { AssetDatabase.GetAssetPath(asset) }, out string copyError), Is.True, copyError);
            RadialVfxBackend.CountPreparedShaders(asset, out int renderShaders, out int preparedShaders);
            if (definition.Context != "VFXStaticMeshOutput") Assert.That(renderShaders, Is.GreaterThan(0));
            Assert.That(preparedShaders, Is.EqualTo(renderShaders), "対数用の写しがない");

            WithScene(definition, fixture =>
            {
                Assert.That(fixture.Module, Is.EqualTo(module));
                Assert.That(fixture.Camera, Is.Not.Null);
                Assert.That(fixture.Camera.GetComponent<RadialCamera>(), Is.Not.Null);
                // 対数用の写しの表示になっていることがあります。写しは元と同じ名前です。
                Assert.That(fixture.NearEffect.visualEffectAsset.name, Is.EqualTo(asset.name));
                Assert.That(fixture.FarEffect.visualEffectAsset.name, Is.EqualTo(asset.name));
                int expected = !definition.HasReference ? 0 : definition.Context == "VFXStaticMeshOutput" ? 1 : VfxModuleDefinitions.ParticleCount;
                Assert.That(fixture.NearReference.Count, Is.EqualTo(expected));
                Assert.That(fixture.FarReference.Count, Is.EqualTo(expected));
                Assert.That(fixture.FarReference.All(renderer => !renderer.enabled), Is.True, "遠い群の参照は既定で隠す（VFX と重なるため）");
            });
        }

        /// <summary>GPU で撮影して採点します（近い群: 標準 ↔ Radial、遠い群: 参照 ↔ VFX）。撮影の前に Editor の更新を進めます。</summary>
        [UnityTest]
        public IEnumerator Score_標準とRadialと参照メッシュが一致する([ValueSource(nameof(ModuleNames))] string module)
        {
            VfxModuleDefinition definition = VfxModuleDefinitions.Find(module);
            string path = VfxModuleDefinitions.ScenePath(definition);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
            {
                Assert.Ignore(module + " は Scene が無い出力。");
            }
            Scene scene = SceneManager.GetSceneByPath(path);
            bool openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            VfxModuleVerification.ModuleResult result = null;
            try
            {
                VfxModuleVerificationFixture fixture = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<VfxModuleVerificationFixture>(true)).Single();
                yield return VfxModuleVerification.ScoreRoutine(fixture, "editmode-test", value => result = value);
            }
            finally
            {
                if (openedForTest) EditorSceneManager.CloseScene(scene, true);
            }
            string detail = string.Join("\n", result.comparisons.Select(comparison =>
                $"{comparison.name}: passed={comparison.passed} agreement={comparison.maskAgreement:0.000} " +
                $"ratio={comparison.meanLuminanceRatio:0.000} p95={comparison.rgbErrorP95:0.000} " +
                $"fg={comparison.referenceForeground}/{comparison.candidateForeground} {comparison.failureReason}"));
            TestContext.WriteLine(detail);
            // Edit Mode では、Unity が前面（アクティブ）でないと Editor が VFX を更新しない（全ての撮影で粒子数 0・culled のまま）ことがある。
            // 製品の描画の合否とは別なので、その場合は不合格にせず、Play Mode での採点（run-vfx-module-verification:play）を案内する。
            string[] vfxNotes = result.captures.Where(note => note.Contains("vfxAlive=")).ToArray();
            if (!result.passed && vfxNotes.Length > 0 && vfxNotes.All(note => note.Contains("vfxAlive=0 vfxCulled=True")))
            {
                Assert.Inconclusive("Edit Mode の Editor が VFX を更新していません（Unity が前面でないときに起きる）。" +
                    "Play Mode で採点してください: run-vfx-module-verification:play\n" + detail);
            }
            if (!result.passed && definition.KnownIssue != null)
            {
                Assert.Ignore("既知の問題: " + definition.KnownIssue + "\n" + detail);
            }
            Assert.That(result.passed, Is.True, detail);
        }

        private static IEnumerable<string> ModuleNames() => Modules();

        /// <summary>生成器を一時フォルダで動かし、作れた出力は全て対数用の写しを作れることを確かめます。</summary>
        [Test]
        public void Authoring_一時フォルダへ作れて全て写しを作れる()
        {
            string summary = VfxModuleFixtureAuthoring.AuthorAllTo(TemporaryFolder, writeManifest: false);
            TestContext.WriteLine(summary);
            int authored = 0;
            foreach (VfxModuleDefinition definition in VfxModuleDefinitions.All)
            {
                var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(TemporaryFolder + "/" + definition.Name + ".vfx");
                if (asset == null) continue;
                authored++;
                Assert.That(RadialVfxBackend.GenerateForAssetPaths(new[] { AssetDatabase.GetAssetPath(asset) }, out string copyError), Is.True, copyError);
            }
            Assert.That(authored, Is.GreaterThan(0), summary);
        }

        private static void WithScene(VfxModuleDefinition definition, System.Action<VfxModuleVerificationFixture> action)
        {
            string path = VfxModuleDefinitions.ScenePath(definition);
            Scene scene = SceneManager.GetSceneByPath(path);
            bool openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                VfxModuleVerificationFixture fixture = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<VfxModuleVerificationFixture>(true))
                    .Single();
                action(fixture);
            }
            finally
            {
                if (openedForTest) EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
