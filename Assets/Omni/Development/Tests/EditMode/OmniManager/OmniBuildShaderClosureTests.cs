using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniBuildShaderClosureTests
    {
        private const string UrpTerrainLit = "Universal Render Pipeline/Terrain/Lit";
        private const string UrpComplexLit = "Universal Render Pipeline/Complex Lit";
        private const string UrpSimpleLit = "Universal Render Pipeline/Simple Lit";
        private const string UrpSpeedTree7 = "Universal Render Pipeline/Nature/SpeedTree7";
        private const string TemporaryFolder = "Assets/OmniBuildShaderClosureTestsTemporary";
        private const string TemplateScene = "Assets/Omni/Development/Tests/Fixtures/OmniInteractionStages/Scenes/S00_StandardPrimitive.unity";

        [TearDown]
        public void TearDown()
        {
            if (AssetDatabase.IsValidFolder(TemporaryFolder))
            {
                AssetDatabase.DeleteAsset(TemporaryFolder);
            }
        }

        [Test]
        public void Classify()
        {
            Shader complexLit = Shader.Find(UrpComplexLit);
            Assert.IsNotNull(complexLit, UrpComplexLit);
            {
                // Scene も宣言も参照しない Shader は外す（Unity／URPの版に依らない。除外は最適化で、残す根拠が無いものだけを外す）
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Strip, closure.Classify(complexLit));
            }
            {
                // エンジン内蔵（Assets / Packages の外）は判定しない
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                Shader builtin = Shader.Find("Hidden/InternalErrorShader");
                Assert.IsNotNull(builtin);
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Engine, closure.Classify(builtin));
            }
        }

        [Test]
        public void CanSkipAddPass()
        {
            {
                // 層が4以下の Terrain だけなら、Add Pass は要らない
                Assert.IsTrue(OmniBuildShaderClosure.CanSkipAddPass(new[] { 0, 4 }));
            }
            {
                // 5層以上の Terrain が1つでもあれば、残す
                Assert.IsFalse(OmniBuildShaderClosure.CanSkipAddPass(new[] { 2, 5 }));
            }
            {
                // Terrain が無いときは判断しない（残す）
                Assert.IsFalse(OmniBuildShaderClosure.CanSkipAddPass(Array.Empty<int>()));
            }
        }

        [Test]
        public void CanSkipTerrainDetailShaders()
        {
            {
                // 細部の無い Terrain だけなら、細部・草の Shader は要らない
                Assert.IsTrue(OmniBuildShaderClosure.CanSkipTerrainDetailShaders(new[] { 0, 0 }));
            }
            {
                // 細部のある Terrain が1つでもあれば、残す
                Assert.IsFalse(OmniBuildShaderClosure.CanSkipTerrainDetailShaders(new[] { 0, 3 }));
            }
            {
                // Terrain が無ければ、細部も描かない
                Assert.IsTrue(OmniBuildShaderClosure.CanSkipTerrainDetailShaders(Array.Empty<int>()));
            }
        }

        [Test]
        public void Compute()
        {
            {
                // 残す Shader の Dependency 宣言（URP Terrain の AddPass / BaseMap / BaseMapGen）を名前の手書きなしで辿る
                Shader terrain = Shader.Find(UrpTerrainLit);
                Assert.IsNotNull(terrain, UrpTerrainLit);
                var request = new OmniBuildShaderRequest();
                request.KeepShader(terrain, "test");
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(request);
                foreach (string dependency in new[] { "AddPassShader", "BaseMapShader", "BaseMapGenShader" })
                {
                    Shader declared = terrain.GetDependency(dependency);
                    Assert.IsNotNull(declared, dependency);
                    Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, closure.Classify(declared), dependency);
                }
            }
            {
                // 残した元 Shader の Radial 版を、対応があるだけでは残さない（Player に元 ↔ Radial の切り替えは無い）
                Shader terrain = Shader.Find(UrpTerrainLit);
                var request = new OmniBuildShaderRequest();
                request.KeepShader(terrain, "test");
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(request);
                RadialTestShaders.Load("Shaders/Terrain/TerrainLit.shader");
                Assert.IsTrue(Omni.Converter.OmniShaderCatalogResolver.TryResolve(terrain, out Shader radial, out string reason), reason);
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Strip, closure.Classify(radial), KeepReason(closure, radial));
            }
            {
                // 実行時に名前で探す Shader は、Scene に無くても残す
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                foreach (OmniRuntimeShaderLookups.Lookup lookup in OmniRuntimeShaderLookups.All)
                {
                    Shader shader = Shader.Find(lookup.ShaderName);
                    Assert.IsNotNull(shader, lookup.ShaderName);
                    Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, closure.Classify(shader), lookup.ShaderName);
                }
            }
            {
                // Renderer の PostProcessData（Material 以外の資源）が参照するポストプロセスの Shader は残す
                // （グローバル設定の同じ Shader の写しは Editor 専用で、Player には入らない）
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                foreach (string name in new[] { "Hidden/Universal Render Pipeline/UberPost", "Hidden/Universal Render Pipeline/FinalPost" })
                {
                    Shader post = Shader.Find(name);
                    Assert.IsNotNull(post, name);
                    Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, closure.Classify(post), name);
                }
            }
            {
                // Editor 専用の設定（UniversalRenderPipelineEditorShaders の SpeedTree）の Shader は残さない
                Shader speedTree = Shader.Find(UrpSpeedTree7);
                Assert.IsNotNull(speedTree, UrpSpeedTree7);
                OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Strip, closure.Classify(speedTree), KeepReason(closure, speedTree));
            }
            {
                // Scene 側で上書きした prefab の元の材質の Shader は残さず、上書き後の材質の Shader を残す
                Shader complexLit = Shader.Find(UrpComplexLit);
                Shader simpleLit = Shader.Find(UrpSimpleLit);
                Assert.IsNotNull(simpleLit, UrpSimpleLit);
                OmniBuildShaderClosure empty = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Strip, empty.Classify(simpleLit), "前提: Simple Lit は他の理由で残らない");
                (string plainScene, string overriddenScene) = CreatePrefabOverrideScenes(complexLit, simpleLit);

                var plain = new OmniBuildShaderRequest();
                plain.ScenePaths.Add(plainScene);
                OmniBuildShaderClosure plainClosure = OmniBuildShaderClosure.Compute(plain);
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, plainClosure.Classify(complexLit));

                var overridden = new OmniBuildShaderRequest();
                overridden.ScenePaths.Add(overriddenScene);
                OmniBuildShaderClosure overriddenClosure = OmniBuildShaderClosure.Compute(overridden);
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Strip, overriddenClosure.Classify(complexLit));
                Assert.AreEqual(OmniBuildShaderClosure.Decision.Keep, overriddenClosure.Classify(simpleLit));
            }
        }

        [Test]
        public void RuntimeLookupAssembliesFiltersOnlyLookupReasons()
        {
            const string meshName = "VirtualGeometry/Universal Render Pipeline/Lit";
            const string solarName = "Omni/SolarSystem/SelectedMinor";
            Shader mesh = Shader.Find(meshName);
            Shader solar = Shader.Find(solarName);
            Assert.IsNotNull(mesh, meshName);
            Assert.IsNotNull(solar, solarName);
            var allNames = new HashSet<string>(OmniRuntimeShaderLookups.All.Select(x => x.AssemblyName), StringComparer.Ordinal);
            var defaultClosure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest());
            var allClosure = OmniBuildShaderClosure.Compute(new OmniBuildShaderRequest { RuntimeLookupAssemblies = allNames });
            Assert.AreEqual(KeepReason(defaultClosure, mesh), KeepReason(allClosure, mesh));
            StringAssert.StartsWith("runtime-lookup:", KeepReason(defaultClosure, mesh));
            var empty = new OmniBuildShaderRequest { RuntimeLookupAssemblies = new HashSet<string>(StringComparer.Ordinal) };
            var emptyClosure = OmniBuildShaderClosure.Compute(empty);
            Assert.AreEqual(OmniBuildShaderClosure.Decision.Strip, emptyClosure.Classify(mesh), KeepReason(emptyClosure, mesh));
            Assert.AreEqual(OmniBuildShaderClosure.Decision.Strip, emptyClosure.Classify(solar), KeepReason(emptyClosure, solar));
            var solarRequest = new OmniBuildShaderRequest { RuntimeLookupAssemblies = new HashSet<string>(StringComparer.Ordinal) { "Omni.SolarSystem.Runtime" } };
            var solarClosure = OmniBuildShaderClosure.Compute(solarRequest);
            Assert.AreEqual("runtime-lookup:Omni.SolarSystem.Runtime", KeepReason(solarClosure, solar));
            Assert.AreEqual(OmniBuildShaderClosure.Decision.Strip, solarClosure.Classify(mesh), KeepReason(solarClosure, mesh));

            // 選択外の宣言でも、明示 keep と Scene 参照は独立した理由として保持する。
            empty.KeepShader(mesh, "test");
            Assert.AreEqual("extra:test", KeepReason(OmniBuildShaderClosure.Compute(empty), mesh));
            (string scene, _) = CreatePrefabOverrideScenes(mesh, Shader.Find(UrpSimpleLit));
            var sceneRequest = new OmniBuildShaderRequest { RuntimeLookupAssemblies = new HashSet<string>(StringComparer.Ordinal) };
            sceneRequest.ScenePaths.Add(scene);
            Assert.AreEqual("scene", KeepReason(OmniBuildShaderClosure.Compute(sceneRequest), mesh));
            var rootRequest = new OmniBuildShaderRequest { RuntimeLookupAssemblies = new HashSet<string>(StringComparer.Ordinal) };
            rootRequest.ExtraRootAssetPaths.Add(TemporaryFolder + "/Source.mat");
            Assert.AreEqual("scene", KeepReason(OmniBuildShaderClosure.Compute(rootRequest), mesh));
        }

        [Test]
        public void IsSettingsInPlayer()
        {
            {
                // Editor 専用の設定（isAvailableInPlayerBuild が false で stripper も無い）は Player に入らない
                object editorShaders = CreateUrpSettings("UniversalRenderPipelineEditorShaders");
                Assert.IsFalse(OmniBuildShaderClosure.IsSettingsInPlayer(TypeName(editorShaders), editorShaders, true, true));
            }
            {
                // 2D Renderer が無ければ、2D Renderer の資源は読まない（有れば stripper が決めるので残す）
                object resources = CreateUrpSettings("Renderer2DResources");
                Assert.IsFalse(OmniBuildShaderClosure.IsSettingsInPlayer(TypeName(resources), resources, false, true));
                Assert.IsTrue(OmniBuildShaderClosure.IsSettingsInPlayer(TypeName(resources), resources, true, true));
            }
            {
                // Terrain に細部が無ければ、細部・草の Shader は読まない（有れば Unity の判定に従う）
                var terrainShaders = new UniversalRenderPipelineRuntimeTerrainShaders();
                Assert.IsFalse(OmniBuildShaderClosure.IsSettingsInPlayer(TypeName(terrainShaders), terrainShaders, true, false));
                Assert.AreEqual(((IRenderPipelineGraphicsSettings)terrainShaders).isAvailableInPlayerBuild,
                    OmniBuildShaderClosure.IsSettingsInPlayer(TypeName(terrainShaders), terrainShaders, true, true));
            }
            {
                // Editor アセンブリの型は Player に入らない
                Assert.IsFalse(OmniBuildShaderClosure.IsSettingsInPlayer("Sample.Editor Sample.EditorSettings", null, true, true));
            }
            {
                // 設定でない参照は判断できないので残す
                Assert.IsTrue(OmniBuildShaderClosure.IsSettingsInPlayer("Sample.Runtime Sample.Data", new object(), true, true));
            }
        }

        private static string KeepReason(OmniBuildShaderClosure closure, Shader shader)
        {
            if (closure.KeepReasons.TryGetValue(AssetDatabase.GetAssetPath(shader), out string reason))
            {
                return reason;
            }

            return string.Empty;
        }

        /// <summary>URP の設定の型（internal のものを含む）を名前で作る。</summary>
        private static object CreateUrpSettings(string name)
        {
            Type type = typeof(UniversalRenderPipelineAsset).Assembly.GetType("UnityEngine.Rendering.Universal." + name);
            Assert.IsNotNull(type, name);
            return Activator.CreateInstance(type, true);
        }

        private static string TypeName(object value)
        {
            Type type = value.GetType();
            return type.Assembly.GetName().Name + " " + type.FullName;
        }

        /// <summary>
        /// 元の材質（<paramref name="source"/>）を持つ prefab を置いた Scene と、同じ prefab の材質を Scene 側で
        /// <paramref name="replacement"/> へ上書きした Scene を作る。資産は TearDown で消す。
        /// </summary>
        private static (string plain, string overridden) CreatePrefabOverrideScenes(Shader source, Shader replacement)
        {
            AssetDatabase.CreateFolder("Assets", TemporaryFolder.Substring("Assets/".Length));
            var sourceMaterial = new Material(source);
            AssetDatabase.CreateAsset(sourceMaterial, TemporaryFolder + "/Source.mat");
            var replacementMaterial = new Material(replacement);
            AssetDatabase.CreateAsset(replacementMaterial, TemporaryFolder + "/Replacement.mat");
            GameObject fixture = GameObject.CreatePrimitive(PrimitiveType.Cube);
            GameObject prefab;
            try
            {
                fixture.GetComponent<MeshRenderer>().sharedMaterial = sourceMaterial;
                prefab = PrefabUtility.SaveAsPrefabAsset(fixture, TemporaryFolder + "/Fixture.prefab");
            }
            finally
            {
                Object.DestroyImmediate(fixture);
            }

            // テストランナーの未保存の Scene があると Scene を追加で新規作成できないので、保存済みの小さな Scene を複製して
            // 追加で開き、中身を空にしてから使う。
            string plain = TemporaryFolder + "/Plain.unity";
            string overridden = TemporaryFolder + "/Overridden.unity";
            Assert.IsTrue(AssetDatabase.CopyAsset(TemplateScene, plain), TemplateScene);
            Scene scene = EditorSceneManager.OpenScene(plain, OpenSceneMode.Additive);
            try
            {
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    Object.DestroyImmediate(root);
                }

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                Assert.IsTrue(EditorSceneManager.SaveScene(scene, plain));
                instance.GetComponent<MeshRenderer>().sharedMaterial = replacementMaterial;
                Assert.IsTrue(EditorSceneManager.SaveScene(scene, overridden));
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }

            return (plain, overridden);
        }
    }
}
