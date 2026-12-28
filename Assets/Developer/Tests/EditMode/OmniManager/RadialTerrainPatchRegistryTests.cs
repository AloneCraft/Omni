using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Omni;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// TerrainDataを正本にした、非保存のRadial Terrainパッチ基盤を検証します。
    /// Galaxy/Saturnの実Sceneを保存せずに、Native Terrainとの切替と更新通知を確認します。
    /// </summary>
    [TestFixture]
    public sealed class RadialTerrainPatchRegistryTests
    {
        private readonly List<GameObject> m_CreatedObjects = new();
        private readonly List<TerrainData> m_CreatedData = new();
        private readonly List<Object> m_CreatedAssets = new();

        [TearDown]
        public void TearDown()
        {
            RadialTerrainPatchRegistry.ReleaseAll();

            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();

            for (int i = m_CreatedData.Count - 1; i >= 0; i--)
            {
                if (m_CreatedData[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedData[i]);
                }
            }

            m_CreatedData.Clear();

            foreach (Object asset in m_CreatedAssets)
            {
                if (asset != null)
                {
                    Object.DestroyImmediate(asset);
                }
            }

            m_CreatedAssets.Clear();
        }

        [Test]
        public void BakedLightmap_AllPatchesFollowTerrainAcrossReassignmentAndRemoval()
        {
            Terrain terrain = CreateTerrain("Baked terrain", 65);
            var patches = new List<MeshRenderer>();
            foreach (int index in new[] { 0, 1, -1 })
            {
                terrain.lightmapIndex = index;
                terrain.lightmapScaleOffset = new Vector4(0.5f, 0.25f, 0.125f, index == 0 ? 0f : 0.5f);
                Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out _), Is.True);
                patches.Clear();
                Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches), Is.True);
                Assert.That(patches.Count, Is.GreaterThan(1));
                foreach (var renderer in patches)
                {
                    Assert.That(renderer.lightmapIndex, Is.EqualTo(terrain.lightmapIndex));
                    Assert.That(renderer.lightmapScaleOffset, Is.EqualTo(terrain.lightmapScaleOffset));
                }
            }
        }

        [Test]
        public void TryActivate_ReadyThenRelease_HidesOnlyNativeSurfaceAndRestoresIt()
        {
            Terrain terrain = CreateTerrain("Terrain patch ready", 33);
            terrain.drawHeightmap = true;
            terrain.drawTreesAndFoliage = true;
            float detailDensity = terrain.detailObjectDensity;

            Assert.That(
                RadialTerrainPatchRegistry.TryActivate(terrain, out RadialTerrainPatchDiagnostics ready),
                Is.True);
            Assert.That(ready.State, Is.EqualTo(RadialTerrainBackendState.Ready));
            Assert.That(ready.PatchCount, Is.EqualTo(1));
            Assert.That(ready.NativeHeightmapSuppressed, Is.True);
            Assert.That(ready.TreesAndDetailsUntouched, Is.True);
            Assert.That(terrain.drawHeightmap, Is.False,
                "パッチbackendがReadyになった後だけNative surfaceを止めます。");
            Assert.That(terrain.drawTreesAndFoliage, Is.True,
                "v1ではTree/Detailの描画設定を変更しません。");
            Assert.That(terrain.detailObjectDensity, Is.EqualTo(detailDensity));

            var patches = new List<MeshRenderer>();
            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches), Is.True);
            Assert.That(patches, Has.Count.EqualTo(1));
            Assert.That(patches[0].transform.IsChildOf(terrain.transform), Is.True);
            Assert.That((patches[0].gameObject.hideFlags & HideFlags.DontSave) != 0, Is.True,
                "生成patchはScene/Prefabへ保存してはいけません。");
            Assert.That(patches[0].GetComponent<MeshFilter>().sharedMesh.vertexCount,
                Is.EqualTo(33 * 33));

            RadialTerrainPatchRegistry.Release(terrain);

            Assert.That(terrain.drawHeightmap, Is.True,
                "backendを解除したら元のNative Terrain表示を復元します。");
            Assert.That(RadialTerrainPatchRegistry.TryGetDiagnostics(terrain, out _), Is.False);
        }

        [TestCase(PlayModeStateChange.ExitingEditMode, true)]
        [TestCase(PlayModeStateChange.ExitingEditMode, false)]
        [TestCase(PlayModeStateChange.ExitingPlayMode, true)]
        [TestCase(PlayModeStateChange.ExitingPlayMode, false)]
        public void PlayModeBoundary_ReleasesTerrainPatchesAndRestoresAuthoredVisibility(
            PlayModeStateChange change, bool authoredDrawHeightmap)
        {
            Terrain terrain = CreateTerrain("Terrain before Play Mode boundary", 33);
            terrain.drawHeightmap = authoredDrawHeightmap;
            Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out _), Is.True);
            Assert.That(terrain.drawHeightmap, Is.False);

            MethodInfo transition = typeof(RadialGlobalRenderSystem).GetMethod(
                "OnPlayModeStateChanged", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(transition, Is.Not.Null);
            transition.Invoke(null, new object[] { change });

            Assert.That(terrain.drawHeightmap, Is.EqualTo(authoredDrawHeightmap));
            Assert.That(RadialTerrainPatchRegistry.TryGetDiagnostics(terrain, out _), Is.False);
            Assert.That(terrain.transform.childCount, Is.Zero);

            // 所有を返した後は、次の境界でも利用者が設定した値を保持します。
            terrain.drawHeightmap = !authoredDrawHeightmap;
            transition.Invoke(null, new object[] { change });
            Assert.That(terrain.drawHeightmap, Is.EqualTo(!authoredDrawHeightmap));
        }

        [Test]
        public void MarkHeightmapDirty_RebuildDirty_UpdatesOnlyIntersectingPatchState()
        {
            Terrain terrain = CreateTerrain("Terrain patch dirty", 65);
            Assert.That(
                RadialTerrainPatchRegistry.TryActivate(terrain, out RadialTerrainPatchDiagnostics initial),
                Is.True);
            Assert.That(initial.PatchCount, Is.EqualTo(4));
            Assert.That(initial.DirtyPatchCount, Is.Zero);

            // 左上の小領域だけを変更した通知として渡し、全Terrainを無条件にdirtyにしません。
            RadialTerrainPatchRegistry.MarkHeightmapDirty(terrain, new RectInt(1, 1, 2, 2));

            Assert.That(RadialTerrainPatchRegistry.TryGetDiagnostics(terrain, out RadialTerrainPatchDiagnostics dirty),
                Is.True);
            Assert.That(dirty.DirtyPatchCount, Is.EqualTo(1));

            Assert.That(RadialTerrainPatchRegistry.RebuildDirty(terrain, out RadialTerrainPatchDiagnostics rebuilt),
                Is.True);
            Assert.That(rebuilt.State, Is.EqualTo(RadialTerrainBackendState.Ready));
            Assert.That(rebuilt.DirtyPatchCount, Is.Zero);
            Assert.That(terrain.drawHeightmap, Is.False);
        }

        /// <summary>
        /// 穴を塗ったら、Unityの通知（textureChanged、名前は"holes"）を受けて、重なるpatchだけを作り直します。
        /// 作り直したpatchは穴のquadの三角形を持ちません（CORE-F4-01）。
        /// </summary>
        [Test]
        public void SetHoles_NextActivate_RebuildsOnlyIntersectingPatchWithoutHoleTriangles()
        {
            Terrain terrain = CreateTerrain("Terrain patch holes", 65);
            Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out _), Is.True);
            var patches = new List<MeshRenderer>();
            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches), Is.True);
            Assert.That(patches, Has.Count.EqualTo(4));
            var meshesBefore = new Mesh[patches.Count];
            for (int index = 0; index < patches.Count; index++)
            {
                meshesBefore[index] = patches[index].GetComponent<MeshFilter>().sharedMesh;
            }
            uint fullIndexCount = (uint)(RadialTerrainPatchRegistry.PatchQuadResolution *
                RadialTerrainPatchRegistry.PatchQuadResolution * 6);
            Assert.That(meshesBefore[0].GetIndexCount(0), Is.EqualTo(fullIndexCount));

            // 左下のpatch（quad 0〜31）の内側だけに、2×2 quadの穴を開けます。falseが穴です。
            var holeRegion = new RectInt(2, 3, 2, 2);
            string notifiedName = null;
            RectInt notifiedRegion = default;
            TerrainCallbacks.TextureChangedCallback probe = (changed, textureName, texelRegion, synched) =>
            {
                if (changed == terrain)
                {
                    notifiedName = textureName;
                    notifiedRegion = texelRegion;
                }
            };
            TerrainCallbacks.textureChanged += probe;
            try
            {
                terrain.terrainData.SetHoles(
                    holeRegion.xMin, holeRegion.yMin, new bool[holeRegion.height, holeRegion.width]);
            }
            finally
            {
                TerrainCallbacks.textureChanged -= probe;
            }

            Assert.That(notifiedName, Is.EqualTo(TerrainData.HolesTextureName),
                "Unityは穴の変更をTerrainCallbacks.textureChangedで知らせます。");
            Assert.That(notifiedRegion, Is.EqualTo(holeRegion));

            Assert.That(RadialTerrainPatchRegistry.TryGetDiagnostics(terrain, out RadialTerrainPatchDiagnostics dirty),
                Is.True);
            Assert.That(dirty.DirtyPatchCount, Is.EqualTo(1),
                "穴の変更範囲に重なるpatchだけを作り直しの対象にします。");

            // 描画のたびに呼ばれる有効化が、次の更新として作り直します。
            Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out RadialTerrainPatchDiagnostics rebuilt),
                Is.True);
            Assert.That(rebuilt.DirtyPatchCount, Is.Zero);
            patches.Clear();
            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches), Is.True);
            Assert.That(patches[0].GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0),
                Is.EqualTo(fullIndexCount - (uint)(holeRegion.width * holeRegion.height * 6)),
                "穴のquadは三角形を出しません。");
            for (int index = 1; index < patches.Count; index++)
            {
                Assert.That(patches[index].GetComponent<MeshFilter>().sharedMesh, Is.SameAs(meshesBefore[index]),
                    "穴に重ならないpatchは作り直しません。");
            }
        }

        /// <summary>
        /// patchはTerrainの外で描くため、TerrainLitの基本Passが読む制御テクスチャとレイヤーの値を自分で持ちます。
        /// GetSplatMaterialPropertyBlockは利用者の値しか返さず、写さないとRadial時の地形が黒くなりました。
        /// </summary>
        [Test]
        public void TryActivate_WritesBasePassSplatInputs()
        {
            {
                //2レイヤーのTerrainでは、制御テクスチャと各レイヤーのテクスチャ・タイリングをpatchへ写します
                Terrain terrain = CreateTerrain("Terrain patch splat", 33);
                TerrainLayer first = CreateLayer("Layer A", new Vector2(8.0f, 4.0f), new Vector2(2.0f, 1.0f));
                TerrainLayer second = CreateLayer("Layer B", new Vector2(16.0f, 16.0f), Vector2.zero);
                first.smoothnessSource = TerrainLayerSmoothnessSource.DiffuseAlphaChannel;
                second.smoothnessSource = TerrainLayerSmoothnessSource.ConstantOnly;
                terrain.terrainData.terrainLayers = new[] { first, second };

                Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out _), Is.True);
                MaterialPropertyBlock block = PatchBlock(terrain);
                Assert.That(block.GetTexture("_Control"), Is.SameAs(terrain.terrainData.alphamapTextures[0]));
                Assert.That(block.GetTexture("_Splat0"), Is.SameAs(first.diffuseTexture));
                Assert.That(block.GetTexture("_Splat1"), Is.SameAs(second.diffuseTexture));
                Vector3 size = terrain.terrainData.size;
                Assert.That(block.GetVector("_Splat0_ST"),
                    Is.EqualTo(new Vector4(size.x / 8.0f, size.z / 4.0f, 2.0f / 8.0f, 1.0f / 4.0f)));
                Assert.That(block.GetFloat("_NumLayersCount"), Is.EqualTo(2.0f));
                Assert.That(block.GetFloat("_SmoothnessSource0"), Is.EqualTo((float)first.smoothnessSource));
                Assert.That(block.GetFloat("_SmoothnessSource1"), Is.EqualTo((float)second.smoothnessSource));

                //レイヤーを差し替えたら、次の有効化でpatchを作り直して新しい値を写します
                TerrainLayer replacement = CreateLayer("Layer C", new Vector2(4.0f, 4.0f), Vector2.zero);
                terrain.terrainData.terrainLayers = new[] { replacement, second };
                Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out _), Is.True);
                Assert.That(PatchBlock(terrain).GetTexture("_Splat0"), Is.SameAs(replacement.diffuseTexture));
            }
            {
                //5レイヤー以上は追加Passが必要なため、patchを作らずNative Terrainの表示を保ちます
                Terrain terrain = CreateTerrain("Terrain patch too many layers", 33);
                terrain.drawHeightmap = true;
                var layers = new TerrainLayer[5];
                for (int index = 0; index < layers.Length; index++)
                {
                    layers[index] = CreateLayer("Layer " + index, new Vector2(8.0f, 8.0f), Vector2.zero);
                }
                terrain.terrainData.terrainLayers = layers;

                Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out RadialTerrainPatchDiagnostics faulted),
                    Is.False);
                Assert.That(faulted.State, Is.EqualTo(RadialTerrainBackendState.Faulted));
                Assert.That(faulted.FaultReason, Does.Contain("4"));
                Assert.That(terrain.drawHeightmap, Is.True);
            }
        }

        [TestCase(TextureFormat.RGBA32, TerrainLayerSmoothnessSource.DiffuseAlphaChannel, 1f)]
        [TestCase(TextureFormat.RGB24, TerrainLayerSmoothnessSource.DiffuseAlphaChannel, 0.35f)]
        [TestCase(TextureFormat.RGBA32, TerrainLayerSmoothnessSource.ConstantOnly, 0.35f)]
        [TestCase(TextureFormat.RGBA32, TerrainLayerSmoothnessSource.ConstantMultipliedByDiffuseAlpha, 0.35f)]
        public void TryActivate_TerrainLitGraphUsesNativeSmoothnessCoefficient(
            TextureFormat format, TerrainLayerSmoothnessSource source, float expected)
        {
            const string graphPath = "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/GraphTemplates/Terrain Standard 4 Layers URP.shadergraph";
            Shader graph = AssetDatabase.LoadAssetAtPath<Shader>(graphPath);
            Assert.That(graph, Is.Not.Null);
            var material = new Material(graph);
            m_CreatedAssets.Add(material);
            Terrain terrain = CreateTerrain("Terrain Lit Graph smoothness", 33);
            terrain.materialTemplate = material;

            TerrainLayer layer = CreateLayer("Graph layer", Vector2.one, Vector2.zero);
            var diffuse = new Texture2D(2, 2, format, false);
            m_CreatedAssets.Add(diffuse);
            layer.diffuseTexture = diffuse;
            layer.smoothness = 0.35f;
            layer.smoothnessSource = source;
            terrain.terrainData.terrainLayers = new[] { layer };

            Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out _), Is.True);
            Assert.That(PatchBlock(terrain).GetFloat("_Smoothness0"), Is.EqualTo(expected));
        }

        [Test]
        public void TryActivate_InstancedTerrainLitGraphKeepsNativeSettingsAndDisablesPatchInstancing()
        {
            const string graphPath = "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/GraphTemplates/Terrain Standard 4 Layers URP.shadergraph";
            Shader graph = AssetDatabase.LoadAssetAtPath<Shader>(graphPath);
            Assert.That(graph, Is.Not.Null);
            var material = new Material(graph) { enableInstancing = false };
            m_CreatedAssets.Add(material);
            Terrain terrain = CreateTerrain("Instanced Terrain Lit Graph", 33);
            terrain.materialTemplate = material;
            terrain.drawInstanced = true;

            Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out _), Is.True);
            var patches = new List<MeshRenderer>();
            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches), Is.True);
            Assert.That(patches, Has.Count.EqualTo(1));
            Assert.That(patches[0].sharedMaterial, Is.SameAs(material));

            material.enableInstancing = true;
            Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out _), Is.True);
            Assert.That(patches[0].sharedMaterial.shader, Is.SameAs(graph));
            Assert.That(patches[0].sharedMaterial.enableInstancing, Is.False);
            Assert.That(terrain.materialTemplate, Is.SameAs(material));
            Assert.That(material.enableInstancing, Is.True);
            Assert.That(terrain.drawInstanced, Is.True);

            RadialTerrainPatchRegistry.Release(terrain);
            Assert.That(terrain.drawHeightmap, Is.True);
            Assert.That(terrain.drawInstanced, Is.True);
            Assert.That(terrain.materialTemplate, Is.SameAs(material));
        }

        [Test]
        public void GeneratedTerrainGraphDeclaresPatchPixelNormalVariantWithoutModifyingSource()
        {
            const string sourcePath = "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/GraphTemplates/Terrain Standard 4 Layers URP.shadergraph";
            const string keyword = "ENABLE_TERRAIN_PERPIXEL_NORMAL";
            var source = AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
            Assert.That(source, Is.Not.Null);
            Assert.That(source.keywordSpace.FindKeyword(keyword).isValid, Is.False);

            string folderName = "__OmniTerrainGraphTest-" + System.Guid.NewGuid().ToString("N");
            string folder = "Assets/" + folderName;
            Assert.That(AssetDatabase.CreateFolder("Assets", folderName), Is.Not.Empty);
            try
            {
                string destination = folder + "/TerrainPatch.shadergraph";
                Assert.That(OmniShaderGenerator.GenerateShaderGraphForTests(sourcePath, destination), Is.EqualTo(destination));
                var generated = AssetDatabase.LoadAssetAtPath<Shader>(destination);
                Assert.That(generated, Is.Not.Null);
                Assert.That(generated.keywordSpace.FindKeyword(keyword).isValid, Is.True);
                Assert.That(ShaderUtil.ShaderHasError(generated), Is.False);
                Assert.That(source.keywordSpace.FindKeyword(keyword).isValid, Is.False);

                string guid = AssetDatabase.AssetPathToGUID(destination);
                Assert.That(OmniShaderGenerator.GenerateShaderGraphForTests(sourcePath, destination), Is.EqualTo(destination));
                Assert.That(AssetDatabase.AssetPathToGUID(destination), Is.EqualTo(guid));
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }

        /// <summary>
        /// URP のグラフの地形は、Base Map Distance より遠い区画を、写像しない固定の Shader で描きます。
        /// 対数の Camera が描く間だけ全区画をグラフで描き、終わったら利用者の値へ戻します。
        /// </summary>
        [Test]
        public void ApplyForCamera_RadialTerrainGraphIgnoresBaseMapDistanceOnlyWhileTheCameraDraws()
        {
            const string sourcePath = "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/GraphTemplates/Terrain Standard 4 Layers URP.shadergraph";
            string folderName = "__OmniTerrainGraphTest-" + System.Guid.NewGuid().ToString("N");
            string folder = "Assets/" + folderName;
            Assert.That(AssetDatabase.CreateFolder("Assets", folderName), Is.Not.Empty);
            bool warpEnabled = RadialGlobalRenderSystem.WarpEnabled;
            try
            {
                string graphPath = OmniShaderGenerator.GenerateShaderGraphForTests(sourcePath, folder + "/Terrain.shadergraph");
                var graph = new Material(AssetDatabase.LoadAssetAtPath<Shader>(graphPath));
                var lit = new Material(Shader.Find("Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit"));
                m_CreatedAssets.Add(graph);
                m_CreatedAssets.Add(lit);
                Terrain graphTerrain = CreateTerrain("Base Map graph", 33);
                Terrain litTerrain = CreateTerrain("Base Map lit", 33);
                graphTerrain.materialTemplate = graph;
                litTerrain.materialTemplate = lit;
                graphTerrain.basemapDistance = litTerrain.basemapDistance = 12f;

                var cameraObject = new GameObject("Base Map camera");
                m_CreatedObjects.Add(cameraObject);
                Camera camera = cameraObject.AddComponent<Camera>();
                cameraObject.AddComponent<RadialCamera>();
                RadialGlobalRenderSystem.WarpEnabled = true;
                for (int draw = 0; draw < 2; draw++)
                {
                    RadialGlobalRenderSystem.MarkDirty();
                    RadialGlobalRenderSystem.ApplyForCamera(camera);
                    Assert.That(graphTerrain.basemapDistance, Is.GreaterThan(1e6f));
                    Assert.That(litTerrain.basemapDistance, Is.EqualTo(12f), "TerrainLit は変換した Base Pass を持ちます");

                    RadialGlobalRenderSystem.RestoreCameraScopedVisibilityForTests();
                    Assert.That(graphTerrain.basemapDistance, Is.EqualTo(12f));
                }
            }
            finally
            {
                RadialGlobalRenderSystem.RestoreAllCameraOverrides();
                RadialGlobalRenderSystem.WarpEnabled = warpEnabled;
                RadialGlobalRenderSystem.MarkDirty();
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void TryActivate_TerrainLitUsesLayerSmoothnessWhenDiffuseHasNoAlpha()
        {
            Terrain terrain = CreateTerrain("TerrainLit RGB smoothness", 33);
            TerrainLayer layer = CreateLayer("RGB layer", Vector2.one, Vector2.zero);
            var diffuse = new Texture2D(2, 2, TextureFormat.RGB24, false);
            m_CreatedAssets.Add(diffuse);
            layer.diffuseTexture = diffuse;
            layer.smoothness = 0.35f;
            layer.smoothnessSource = TerrainLayerSmoothnessSource.DiffuseAlphaChannel;
            terrain.terrainData.terrainLayers = new[] { layer };

            Assert.That(RadialTerrainPatchRegistry.TryActivate(terrain, out _), Is.True);
            MaterialPropertyBlock block = PatchBlock(terrain);
            Assert.That(block.GetFloat("_Smoothness0"), Is.EqualTo(layer.smoothness));
            Assert.That(block.GetFloat("_SmoothnessSource0"),
                Is.EqualTo((float)TerrainLayerSmoothnessSource.ConstantOnly));
            Assert.That(layer.smoothnessSource, Is.EqualTo(TerrainLayerSmoothnessSource.DiffuseAlphaChannel));
        }

        private static MaterialPropertyBlock PatchBlock(Terrain terrain)
        {
            var patches = new List<MeshRenderer>();
            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches), Is.True);
            Assert.That(patches, Is.Not.Empty);
            var block = new MaterialPropertyBlock();
            patches[0].GetPropertyBlock(block);
            return block;
        }

        private TerrainLayer CreateLayer(string name, Vector2 tileSize, Vector2 tileOffset)
        {
            var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = name + " Diffuse" };
            var layer = new TerrainLayer
            {
                name = name,
                diffuseTexture = texture,
                tileSize = tileSize,
                tileOffset = tileOffset,
            };
            this.m_CreatedAssets.Add(texture);
            this.m_CreatedAssets.Add(layer);
            return layer;
        }

        private Terrain CreateTerrain(string name, int heightmapResolution)
        {
            var data = new TerrainData
            {
                heightmapResolution = heightmapResolution,
                size = new Vector3(heightmapResolution - 1, 40.0f, heightmapResolution - 1),
            };
            this.m_CreatedData.Add(data);

            data.SetHeights(0, 0, new float[heightmapResolution, heightmapResolution]);
            GameObject gameObject = Terrain.CreateTerrainGameObject(data);
            gameObject.name = name;
            this.m_CreatedObjects.Add(gameObject);
            return gameObject.GetComponent<Terrain>();
        }
    }
}
