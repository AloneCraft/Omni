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
