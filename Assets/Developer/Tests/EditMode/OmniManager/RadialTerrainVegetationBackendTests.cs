using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 植生backendは、組み立てられない木のprototypeだけをFail Closedで外し、
    /// 他のprototypeは描画対象として残します（1つの非対応素材で全植生を消さない）。
    /// </summary>
    public class RadialTerrainVegetationBackendTests
    {
        private readonly System.Collections.Generic.List<Object> m_Objects = new();

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = false;
            foreach (Object item in m_Objects)
                if (item != null) Object.DestroyImmediate(item);
            m_Objects.Clear();
        }

        /// <summary>
        /// インスタンスを使わない Vertex Lit の小物は、標準と同じ小物のShaderの対数版で描きます。
        /// 材質はPrefabの主テクスチャだけを持ち、影を落としません。インスタンス有りは、Prefabの材質の対数版のままです。
        /// </summary>
        [Test]
        public void Apply_DrawsVertexLitDetailWithTheConvertedDetailShader()
        {
            const string folder = "Assets/OmniTests_DetailLit";
            var generated = new System.Collections.Generic.List<string>();
            UnityEditor.AssetDatabase.DeleteAsset(folder);
            UnityEditor.AssetDatabase.CreateFolder("Assets", "OmniTests_DetailLit");
            try
            {
                var texture = new Texture2D(4, 4) { name = "DetailTexture" };
                UnityEditor.AssetDatabase.CreateAsset(texture, folder + "/DetailTexture.asset");
                var mesh = new Mesh
                {
                    vertices = new[] { new Vector3(0, 0, 0), new Vector3(0, 1, 0), new Vector3(1, 0, 0) },
                    uv = new[] { Vector2.zero, Vector2.up, Vector2.right },
                    triangles = new[] { 0, 1, 2 },
                };
                mesh.RecalculateNormals();
                UnityEditor.AssetDatabase.CreateAsset(mesh, folder + "/DetailMesh.asset");
                var source = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                source.SetTexture("_BaseMap", texture);
                UnityEditor.AssetDatabase.CreateAsset(source, folder + "/DetailMaterial.mat");
                var owner = new GameObject("DetailPrefab");
                owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                owner.AddComponent<MeshRenderer>().sharedMaterial = source;
                GameObject prefab = UnityEditor.PrefabUtility.SaveAsPrefabAsset(owner, folder + "/DetailPrefab.prefab");
                Object.DestroyImmediate(owner);

                var data = Track(new TerrainData { heightmapResolution = 33 });
                data.size = new Vector3(20f, 5f, 20f);
                data.SetDetailResolution(32, 8);
                data.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
                DetailPrototype Prototype(bool instancing) => new DetailPrototype
                {
                    usePrototypeMesh = true, prototype = prefab, renderMode = DetailRenderMode.VertexLit,
                    useInstancing = instancing, density = 1f,
                };
                data.detailPrototypes = new[] { Prototype(false), Prototype(true) };
                var density = new int[data.detailHeight, data.detailWidth];
                for (int z = 0; z < data.detailHeight; z++)
                    for (int x = 0; x < data.detailWidth; x++) density[z, x] = 16;
                data.SetDetailLayer(0, 0, 0, density);
                data.SetDetailLayer(0, 0, 1, density);
                Terrain terrain = Track(Terrain.CreateTerrainGameObject(data)).GetComponent<Terrain>();

                var result = OmniTerrainVegetationBinder.Apply(new[] { terrain });

                Assert.That(result.Diagnostics, Is.Empty);
                var binding = terrain.GetComponent<RadialTerrainVegetationBinding>();
                Material lit = binding.GetDetailMaterial(0);
                Material instanced = binding.GetDetailMaterial(1);
                generated.Add(UnityEditor.AssetDatabase.GetAssetPath(lit));
                generated.Add(UnityEditor.AssetDatabase.GetAssetPath(instanced));
                Assert.That(lit, Is.Not.SameAs(instanced));
                Assert.That(UnityEditor.AssetDatabase.GetAssetPath(lit.shader), Is.EqualTo(
                    Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(Omni.Converter.OmniStandardUrpSources.TerrainDetailLit)));
                Assert.That(UnityEditor.AssetDatabase.GetAssetPath(lit.GetTexture("_MainTex")),
                    Is.EqualTo(folder + "/DetailTexture.asset"));
                Assert.That(instanced.shader.name, Does.Not.Contain("Detail"));
                Assert.That(RadialTerrainVegetationBackend.UsesDetailLit(data.detailPrototypes[0]), Is.True);
                Assert.That(RadialTerrainVegetationBackend.UsesDetailLit(data.detailPrototypes[1]), Is.False);
                for (int pass = 0; pass < lit.passCount; pass++) UnityEditor.ShaderUtil.CompilePass(lit, pass, true);
                Assert.That(UnityEditor.ShaderUtil.GetShaderMessages(lit.shader)
                    .Where(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                    .Select(m => m.message), Is.Empty);

                // 個体ごとの行列を持つのは「Use GPU Instancing」の小物だけです。Vertex Lit の小物は、標準もまとめたmeshで描きます。
                var renderers = new System.Collections.Generic.List<MeshRenderer>();
                Assert.That(RadialTerrainVegetationBackend.TryPrepare(terrain, renderers, out string reason), Is.True, reason);
                try
                {
                    Assert.That(renderers.Select(r => r.sharedMaterial).Distinct(), Is.EquivalentTo(new[] { lit, instanced }));
                    foreach (MeshRenderer renderer in renderers)
                        Assert.That(RadialTerrainVegetationBackend.HasDetailInstances(renderer),
                            Is.EqualTo(renderer.sharedMaterial == instanced), renderer.name);
                }
                finally { RadialTerrainVegetationBackend.Release(terrain); }
                Assert.That(renderers.Any(RadialTerrainVegetationBackend.HasDetailInstances), Is.False);
            }
            finally
            {
                UnityEditor.AssetDatabase.DeleteAsset(folder);
                foreach (string path in generated)
                    if (!string.IsNullOrEmpty(path)) UnityEditor.AssetDatabase.DeleteAsset(path);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TryPrepare_SkipsOnlyTreePrototypeWithoutRadialMaterial(bool withLogicalTransform)
        {
            // TerrainData.treePrototypes は、Nature/Soft Occlusion 以外の木のShaderをErrorログで知らせます。
            // この試験は木のShaderではなくMaterialの対応表を検証するので、そのログだけを許容します。
            LogAssert.ignoreFailingMessages = true;
            Material supported = Track(new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "Supported" });
            Material radialSupported = Track(new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "SupportedRadial" });
            Material unsupported = Track(new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "Unsupported" });

            var data = Track(new TerrainData { heightmapResolution = 33 });
            data.size = new Vector3(100f, 10f, 100f);
            data.treePrototypes = new[]
            {
                new TreePrototype { prefab = CreateTreePrefab("TreeSupported", supported) },
                new TreePrototype { prefab = CreateTreePrefab("TreeUnsupported", unsupported) },
            };
            data.SetTreeInstances(new[]
            {
                new TreeInstance { prototypeIndex = 0, position = new Vector3(.2f, 0f, .2f), widthScale = 1f, heightScale = 1f, color = Color.white, lightmapColor = Color.white },
                new TreeInstance { prototypeIndex = 1, position = new Vector3(.4f, 0f, .4f), widthScale = 1f, heightScale = 1f, color = Color.white, lightmapColor = Color.white },
                new TreeInstance { prototypeIndex = 0, position = new Vector3(.6f, 0f, .6f), widthScale = 1f, heightScale = 1f, color = Color.white, lightmapColor = Color.white },
            }, true);

            GameObject terrainObject = Track(Terrain.CreateTerrainGameObject(data));
            Terrain terrain = terrainObject.GetComponent<Terrain>();
            if (withLogicalTransform) terrainObject.AddComponent<Omni.Logical.Transform>();
            var binding = terrainObject.AddComponent<RadialTerrainVegetationBinding>();
            binding.Configure(data,
                new[] { new RadialTerrainVegetationBinding.MaterialPair { Source = supported, Radial = radialSupported } },
                new Material[0]);

            var renderers = new System.Collections.Generic.List<MeshRenderer>();
            bool ready = RadialTerrainVegetationBackend.TryPrepare(terrain, renderers, out string reason);
            try
            {
                Assert.That(ready, Is.True, reason);
                Assert.That(renderers.Count, Is.EqualTo(2), "対応済みprototypeの2本だけが残ります");
                Assert.That(renderers.All(r => r.sharedMaterial == radialSupported), Is.True);
                Assert.That(RadialTerrainVegetationBackend.GetDiagnostics(terrain).Any(d => d.Contains("tree prototype 1")),
                    Is.True, "外したprototypeの理由が診断に残ります");
            }
            finally
            {
                RadialTerrainVegetationBackend.Release(terrain);
            }
        }

        [Test]
        public void TryPrepare_WithoutLogicalTransform_AllowsEmptyVegetation()
        {
            var data = Track(new TerrainData { heightmapResolution = 33 });
            GameObject terrainObject = Track(Terrain.CreateTerrainGameObject(data));
            Terrain terrain = terrainObject.GetComponent<Terrain>();
            terrainObject.AddComponent<RadialTerrainVegetationBinding>().Configure(
                data, new RadialTerrainVegetationBinding.MaterialPair[0], new Material[0]);
            var renderers = new System.Collections.Generic.List<MeshRenderer>();
            try
            {
                Assert.That(RadialTerrainVegetationBackend.TryPrepare(terrain, renderers, out string reason), Is.True, reason);
                Assert.That(renderers, Is.Empty);
            }
            finally { RadialTerrainVegetationBackend.Release(terrain); }
        }

        private GameObject CreateTreePrefab(string name, Material material)
        {
            GameObject tree = GameObject.CreatePrimitive(PrimitiveType.Cube);
            tree.name = name;
            tree.GetComponent<MeshRenderer>().sharedMaterial = material;
            tree.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.On;
            return Track(tree);
        }

        private T Track<T>(T value) where T : Object
        {
            m_Objects.Add(value);
            return value;
        }
    }
}
