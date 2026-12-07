using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Bake;
using Omni.Converter;
using Omni.Rendering.Radial;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>標準復帰で参照を外した後のベイク再接続と、物理入力変更時の再生成を検証します。</summary>
    public sealed class RadialBakeReuseTests
    {
        [Test]
        public void RegisteredBake_RoundTripReusesAssetsAndRebakesWhenSameMeshBoundsChange()
        {
            string fixtureId = Guid.NewGuid().ToString("N");
            string folder = "Assets/OmniBakeReuseFixture_" + fixtureId;
            string scenePath = folder + "/BakeReuse_" + fixtureId + ".unity";
            string dataPath = folder + "/Bake.asset";
            string registryPath = folder + "/Registry.asset";
            Scene previousScene = SceneManager.GetActiveScene();
            Scene scene = default;
            Renderer explicitlyExcluded = null;
            Renderer brgSource = null;
            RadialRendererSuppressionLease ownership = default;
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            try
            {
                // 未保存のテストランナーSceneが開いていても、固有名の空Sceneを追加で開けます。
                File.WriteAllText(scenePath,
                    "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n" +
                    "--- !u!1660057539 &9223372036854775807\nSceneRoots:\n  m_Roots: []\n");
                AssetDatabase.ImportAsset(scenePath, ImportAssetOptions.ForceSynchronousImport);
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                GameObject cameraHost = CreateObject(scene, "Bake Camera");
                Camera camera = cameraHost.AddComponent<Camera>();
                camera.enabled = false;
                RadialCamera driver = RadialCamera.GetOrAdd(camera);
                Shader shader = Shader.Find("Omni/RadialGlobalLit");
                Assert.That(shader, Is.Not.Null);
                var material = new Material(shader);
                AssetDatabase.CreateAsset(material, folder + "/Material.mat");
                var mesh = new Mesh
                {
                    name = "Bake Reuse Mesh",
                    vertices = new[] { UnityEngine.Vector3.zero, UnityEngine.Vector3.right, UnityEngine.Vector3.up },
                    triangles = new[] { 0, 1, 2 },
                    bounds = new Bounds(UnityEngine.Vector3.zero, UnityEngine.Vector3.one),
                };
                AssetDatabase.CreateAsset(mesh, folder + "/Mesh.asset");
                CreateTarget(scene, mesh, material, UnityEngine.Vector3.zero);
                CreateTarget(scene, mesh, material, UnityEngine.Vector3.right * 3f);
                explicitlyExcluded = CreateTarget(scene, mesh, material, UnityEngine.Vector3.right * 6f,
                    "Explicitly Excluded Bake Target");
                Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);
                RadialGlobalRenderSystem.SetWarpExcluded(explicitlyExcluded, true);

                string sceneGuid = AssetDatabase.AssetPathToGUID(scenePath);
                Assert.That(sceneGuid, Is.Not.Empty);
                RadialBakeRegistry registry = ScriptableObject.CreateInstance<RadialBakeRegistry>();
                AssetDatabase.CreateAsset(registry, registryPath);
                RadialBaker.UpdateSceneBakeAfterSwitch(scene, driver, registry, bakeUnregisteredScene: false);
                Assert.That(FindBinding(scene), Is.Null, "未登録Sceneの初回生成はLoaded Scenesの切替で行いません。");

                // 一意なScene GUIDと独立のRegistryを使い、製品のベイク資産にテスト結果を登録しません。
                var data = ScriptableObject.CreateInstance<BakeData>();
                data.SetData(sceneGuid, RadialSettings.FromDriver(driver), default, false,
                    "legacy hash", Array.Empty<BakeEntry>(), Array.Empty<FarFieldGroup>());
                AssetDatabase.CreateAsset(data, dataPath);
                registry.SetData(sceneGuid, data);
                EditorUtility.SetDirty(registry);
                AssetDatabase.SaveAssetIfDirty(registry);

                RadialBaker.UpdateSceneBakeAfterSwitch(scene, driver, registry, bakeUnregisteredScene: false);
                RadialBakeBinding initial = FindBinding(scene);
                Assert.That(initial, Is.Not.Null);
                Assert.That(initial.Data, Is.SameAs(data));
                Assert.That(initial.RendererCount, Is.EqualTo(2));
                Assert.That(data.Entries.Length, Is.EqualTo(2));
                Assert.That(data.SpatialNodes, Is.Not.Empty);
                Assert.That(RadialBakeSpatialQuery.HasValidSpatialIndex(initial), Is.True);
                Assert.That(RadialBaker.IsBakeStale(scene, driver, out _, out _), Is.False);
                Renderer[] initialOrder = { initial.GetRenderer(0), initial.GetRenderer(1) };
                string originalHash = data.SceneContentHash;
                Assert.That(data.Entries[0].TryGetBounds(out Omni.Logical.Aabb originalBounds), Is.True);

                byte[] dataBytes = File.ReadAllBytes(dataPath);
                byte[] registryBytes = File.ReadAllBytes(registryPath);
                DateTime dataWriteTime = File.GetLastWriteTimeUtc(dataPath);
                DateTime registryWriteTime = File.GetLastWriteTimeUtc(registryPath);
                RadialBakeReuseImportObserver.Watch(dataPath, registryPath);

                RestoreStandard(scene, driver);
                Assert.That(FindBinding(scene), Is.Null);
                // 実Decalの床がBRGに移管されたときと同じ状態を、同じ物理入力のまま作ります。
                brgSource = initialOrder[0];
                RadialGlobalRenderSystem.SetWarpExcluded(brgSource, true);
                ownership = RadialRendererSuppressionRegistry.AcquirePersistent(brgSource);
                Assert.That(RadialGlobalRenderSystem.Targets.Contains(brgSource), Is.False);
                driver.enabled = true;
                RadialBaker.UpdateSceneBakeAfterSwitch(scene, driver, registry, bakeUnregisteredScene: false);
                RadialBakeBinding reconnected = FindBinding(scene);
                Assert.That(reconnected, Is.Not.Null);
                Assert.That(reconnected.Data, Is.SameAs(data));
                Assert.That(reconnected.RendererCount, Is.EqualTo(2));
                Assert.That(reconnected.GetRenderer(0), Is.SameAs(initialOrder[0]));
                Assert.That(reconnected.GetRenderer(1), Is.SameAs(initialOrder[1]));
                Assert.That(brgSource.forceRenderingOff, Is.True);
                Assert.That(RadialBakeSpatialQuery.HasValidSpatialIndex(reconnected), Is.True);
                Assert.That(EditorUtility.IsDirty(data), Is.False);
                Assert.That(EditorUtility.IsDirty(registry), Is.False);
                Assert.That(File.ReadAllBytes(dataPath), Is.EqualTo(dataBytes));
                Assert.That(File.ReadAllBytes(registryPath), Is.EqualTo(registryBytes));
                Assert.That(File.GetLastWriteTimeUtc(dataPath), Is.EqualTo(dataWriteTime));
                Assert.That(File.GetLastWriteTimeUtc(registryPath), Is.EqualTo(registryWriteTime));
                Assert.That(RadialBakeReuseImportObserver.ImportCount, Is.Zero);
                RadialBakeReuseImportObserver.Stop();

                RestoreStandard(scene, driver);
                mesh.bounds = new Bounds(UnityEngine.Vector3.zero, UnityEngine.Vector3.one * 2f);
                Assert.That(initialOrder[0].GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                driver.enabled = true;
                RadialBaker.UpdateSceneBakeAfterSwitch(scene, driver, registry, bakeUnregisteredScene: false);
                RadialBakeBinding rebaked = FindBinding(scene);
                Assert.That(rebaked, Is.Not.Null);
                Assert.That(rebaked.Data, Is.SameAs(data));
                Assert.That(data.SceneContentHash, Is.Not.EqualTo(originalHash));
                Assert.That(data.Entries[0].TryGetBounds(out Omni.Logical.Aabb updatedBounds), Is.True);
                Assert.That(updatedBounds.Extents, Is.Not.EqualTo(originalBounds.Extents));
                Assert.That(RadialBakeSpatialQuery.HasValidSpatialIndex(rebaked), Is.True);
                Assert.That(File.ReadAllBytes(dataPath), Is.Not.EqualTo(dataBytes));
                Assert.That(File.ReadAllBytes(registryPath), Is.EqualTo(registryBytes));
            }
            finally
            {
                RadialBakeReuseImportObserver.Stop();
                RadialRendererSuppressionRegistry.ReleasePersistent(in ownership);
                RadialGlobalRenderSystem.SetWarpExcluded(brgSource, false);
                RadialGlobalRenderSystem.SetWarpExcluded(explicitlyExcluded, false);
                if (scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
                if (previousScene.IsValid() && previousScene.isLoaded &&
                    SceneManager.GetActiveScene() != previousScene)
                {
                    SceneManager.SetActiveScene(previousScene);
                }
                AssetDatabase.DeleteAsset(folder);
                RadialGlobalRenderSystem.MarkDirty();
            }
        }

        private static GameObject CreateObject(Scene scene, string name)
        {
            var gameObject = new GameObject(name);
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            return gameObject;
        }

        private static Renderer CreateTarget(
            Scene scene, Mesh mesh, Material material, UnityEngine.Vector3 position, string name = "Bake Target")
        {
            // ヒエラルキーパスが同じRenderer間の安定した順序も確認します。
            GameObject target = CreateObject(scene, name);
            target.transform.position = position;
            target.isStatic = true;
            target.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = target.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static RadialBakeBinding FindBinding(Scene scene) =>
            scene.GetRootGameObjects()
                .Select(root => root.GetComponent<RadialBakeBinding>())
                .FirstOrDefault(binding => binding != null);

        private static void RestoreStandard(Scene scene, RadialCamera driver)
        {
            driver.enabled = false;
            using (RadialSwitchSceneScope.Limit(new[] { scene }))
            {
                RadialRenderingSwitch.ClearLoadedSceneBakeReferences();
            }
        }
    }

    /// <summary>fixtureのベイク資産とRegistryだけのインポートを観測します。</summary>
    public sealed class RadialBakeReuseImportObserver : AssetPostprocessor
    {
        private static readonly HashSet<string> s_Paths = new(StringComparer.Ordinal);

        internal static int ImportCount { get; private set; }

        internal static void Watch(string dataPath, string registryPath)
        {
            s_Paths.Add(dataPath);
            s_Paths.Add(registryPath);
            ImportCount = 0;
        }

        internal static void Stop()
        {
            s_Paths.Clear();
        }

        private static void OnPostprocessAllAssets(
            string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            ImportCount += imported.Count(s_Paths.Contains);
        }
    }
}
