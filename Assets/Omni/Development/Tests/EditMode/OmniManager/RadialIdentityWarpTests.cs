using System.Collections.Generic;
using NUnit.Framework;
using Omni.BatchRendering;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="RadialIdentityWarp"/> の印を持つRendererだけが、ワープ中のCameraでも
    /// 恒等写像・実Transform・native Boundsで描かれることを確かめます。
    /// </summary>
    [TestFixture]
    public sealed class RadialIdentityWarpTests
    {
        private const float IdentityMode = -1f;
        private readonly List<GameObject> m_Objects = new();
        private readonly List<Object> m_Assets = new();
        private readonly List<TerrainData> m_TerrainData = new();
        private bool m_WarpEnabledSaved;
        private bool m_HasWarpEnabled;

        [SetUp]
        public void SetUp()
        {
            m_WarpEnabledSaved = RadialGlobalRenderSystem.WarpEnabled;
            m_HasWarpEnabled = true;
            RadialGlobalRenderSystem.WarpEnabled = true;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            RadialTerrainPatchRegistry.ReleaseAll();
            for (int i = m_Objects.Count - 1; i >= 0; i--)
            {
                if (m_Objects[i] != null)
                {
                    Object.DestroyImmediate(m_Objects[i]);
                }
            }
            m_Objects.Clear();
            for (int i = m_Assets.Count - 1; i >= 0; i--)
            {
                if (m_Assets[i] != null)
                {
                    Object.DestroyImmediate(m_Assets[i]);
                }
            }
            m_Assets.Clear();
            for (int i = m_TerrainData.Count - 1; i >= 0; i--)
            {
                if (m_TerrainData[i] != null)
                {
                    Object.DestroyImmediate(m_TerrainData[i]);
                }
            }
            m_TerrainData.Clear();
            if (m_HasWarpEnabled)
            {
                RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabledSaved;
            }
            RadialGlobalRenderSystem.MarkDirty();
        }

        [Test]
        public void IsApplied()
        {
            Material material = CreateRadialMaterial();
            Mesh mesh = CreateMesh();
            {
                //nullは対象外
                Assert.That(RadialIdentityWarp.IsApplied((Renderer)null), Is.False);
            }
            {
                //印の無いRendererは対象外
                MeshRenderer renderer = CreateMeshRenderer("IdentityWarp_None", mesh, material);
                Assert.That(RadialIdentityWarp.IsApplied(renderer), Is.False);
            }
            {
                //有効な印を持つRendererは対象
                MeshRenderer renderer = CreateMeshRenderer("IdentityWarp_Enabled", mesh, material);
                renderer.gameObject.AddComponent<RadialIdentityWarp>();
                Assert.That(RadialIdentityWarp.IsApplied(renderer), Is.True);
            }
            {
                //無効にした印は対象外
                MeshRenderer renderer = CreateMeshRenderer("IdentityWarp_Disabled", mesh, material);
                renderer.gameObject.AddComponent<RadialIdentityWarp>().enabled = false;
                Assert.That(RadialIdentityWarp.IsApplied(renderer), Is.False);
            }
            {
                //Terrainにも印を付けられる
                Terrain terrain = CreateTerrain("IdentityWarp_Terrain", CreateRadialTerrainMaterial());
                Assert.That(RadialIdentityWarp.IsApplied(terrain), Is.False);
                terrain.gameObject.AddComponent<RadialIdentityWarp>();
                Assert.That(RadialIdentityWarp.IsApplied(terrain), Is.True);
                Assert.That(RadialIdentityWarp.IsApplied((Terrain)null), Is.False);
            }
        }

        [Test]
        public void ApplyForCamera_MarkedRendererUsesIdentityWhileNeighbourWarps()
        {
            Material material = CreateRadialMaterial();
            Mesh mesh = CreateMesh();
            // 対照。Logical Transformでprecise経路へ入れ、Rendererごとの値を観測できるようにします。
            MeshRenderer warped = CreateMeshRenderer("IdentityWarp_Log", mesh, material);
            warped.gameObject.AddComponent<Omni.Logical.Transform>();
            warped.transform.position = new Vector3(-2f, 0f, 50f);
            // 恒等。Logical Transformを持たない普通のMeshでも、印があればfast経路へ入れません。
            MeshRenderer identity = CreateMeshRenderer("IdentityWarp_Identity", mesh, material);
            identity.gameObject.AddComponent<RadialIdentityWarp>();
            identity.transform.position = new Vector3(2f, 0f, 50f);
            Bounds nativeBounds = identity.bounds;
            Camera camera = CreateOwnerCamera("IdentityWarp_Camera");

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformTarget(identity), Is.False,
                "恒等はRendererごとの値が要るため、Camera共有packetのfast経路へ入れてはいけません。");
            Assert.That(RadialGlobalRenderSystem.IsSharedUnityTransformBoundsTarget(identity), Is.False);
            Assert.That(RadialGlobalRenderSystem.IsPreciseTarget(identity), Is.True);

            var block = new MaterialPropertyBlock();
            identity.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_Mode"), Is.EqualTo(IdentityMode));
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.Zero,
                "恒等は実Transformで描き、Radial頂点変換を使ってはいけません。");
            Assert.That(identity.bounds, Is.EqualTo(nativeBounds),
                "恒等はURPと同じnative Boundsでカリングする必要があります。");

            warped.GetPropertyBlock(block);
            Assert.That(block.HasFloat("_RadialGlobal_Mode"), Is.True);
            Assert.That(block.GetFloat("_RadialGlobal_Mode"), Is.EqualTo(0f),
                "印の無いRendererは同じCameraで対数のまま描く必要があります。");
        }

        [Test]
        public void ApplyForCamera_MarkedTerrainKeepsNativeSurfaceWhileNeighbourUsesPatches()
        {
            Material material = CreateRadialTerrainMaterial();
            Terrain warped = CreateTerrain("IdentityWarp_Terrain_Log", material);
            warped.transform.position = new Vector3(-40f, -5f, 20f);
            Terrain identity = CreateTerrain("IdentityWarp_Terrain_Identity", material);
            identity.transform.position = new Vector3(8f, -5f, 20f);
            identity.gameObject.AddComponent<RadialIdentityWarp>();
            Camera camera = CreateOwnerCamera("IdentityWarp_Terrain_Camera");

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            var patches = new List<MeshRenderer>();
            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(identity, patches), Is.False,
                "恒等のTerrainは非保存patchを作らず、Terrain本来の描画を使う必要があります。");
            Assert.That(identity.drawHeightmap, Is.True);
            var block = new MaterialPropertyBlock();
            identity.GetSplatMaterialPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_Mode"), Is.EqualTo(IdentityMode));
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.Zero);

            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(warped, patches), Is.True,
                "印の無いTerrainは同じCameraで対数のpatch経路を使う必要があります。");
            warped.GetSplatMaterialPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_Mode"), Is.EqualTo(0f));
        }

        /// <summary>
        /// RadialのCameraと、RadialCameraの無い（恒等の）Cameraが交互に描いても、地形のpatchを作り直しません。
        /// 恒等のCameraの間だけpatchを隠して元の地形を描き、RadialのCameraでは元の地形を描きません（CORE-F4-02）。
        /// </summary>
        [Test]
        public void ApplyForCamera_IdentityCameraBetweenRadialCameras_KeepsTerrainPatchesAndShowsNativeSurface()
        {
            Terrain terrain = CreateTerrain("IdentityWarp_Terrain_Alternating", CreateRadialTerrainMaterial());
            terrain.transform.position = new Vector3(-16f, -5f, 20f);
            Camera radialCamera = CreateOwnerCamera("IdentityWarp_Alternating_Radial");
            var plainObject = new GameObject("IdentityWarp_Alternating_Plain");
            m_Objects.Add(plainObject);
            Camera plainCamera = plainObject.AddComponent<Camera>();

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(radialCamera);

            var patches = new List<MeshRenderer>();
            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches), Is.True);
            Assert.That(patches, Has.Count.EqualTo(1));
            MeshRenderer patch = patches[0];
            Mesh mesh = patch.GetComponent<MeshFilter>().sharedMesh;
            EntityId patchId = patch.GetEntityId();
            EntityId meshId = mesh.GetEntityId();
            Assert.That(terrain.drawHeightmap, Is.False);
            Assert.That(patch.forceRenderingOff, Is.False);

            RadialGlobalRenderSystem.ApplyForCamera(plainCamera);

            Assert.That(patch != null && mesh != null, Is.True,
                "恒等のCameraが描くだけで、patchを壊してはいけません。");
            Assert.That(patch.forceRenderingOff, Is.True,
                "恒等のCameraにpatchが写ってはいけません。");
            Assert.That(terrain.drawHeightmap, Is.True,
                "恒等のCameraは元の地形を描く必要があります。");

            RadialGlobalRenderSystem.ApplyForCamera(radialCamera);

            patches.Clear();
            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches), Is.True);
            Assert.That(patches, Has.Count.EqualTo(1));
            Assert.That(patches[0].GetEntityId(), Is.EqualTo(patchId));
            Assert.That(patches[0].GetComponent<MeshFilter>().sharedMesh.GetEntityId(), Is.EqualTo(meshId),
                "RadialのCameraへ戻ったとき、patchのMeshを作り直してはいけません。");
            Assert.That(patches[0].forceRenderingOff, Is.False);
            Assert.That(terrain.drawHeightmap, Is.False,
                "RadialのCameraに元の地形が写ってはいけません。");

            // 恒等のCameraの描画が終わったら、patchを表示する状態へ戻します。
            RadialGlobalRenderSystem.ApplyForCamera(plainCamera);
            RadialGlobalRenderSystem.RestoreCameraOverrides(plainCamera);
            Assert.That(patches[0].forceRenderingOff, Is.False);
            Assert.That(terrain.drawHeightmap, Is.False);
        }

        /// <summary>
        /// Cameraの位置が有限でないときは、その位置を中心にした保守Boundsを作れません。
        /// 根拠の無い位置の箱へ差し替えず、Rendererの元のBoundsへ戻します（CORE-F4-05）。
        /// </summary>
        [Test]
        public void ApplyForCamera_NonFiniteCameraPosition_RestoresNativeBounds()
        {
            MeshRenderer renderer = CreateMeshRenderer("NonFiniteCamera_Target", CreateMesh(), CreateRadialMaterial());
            renderer.gameObject.AddComponent<Omni.Logical.Transform>();
            renderer.transform.position = new Vector3(0f, 0f, 50f);
            Bounds nativeBounds = renderer.bounds;
            Camera camera = CreateOwnerCamera("NonFiniteCamera_Camera");
            // Logicalの位置を持つCameraは、Unityの位置が壊れてもLogicalの位置から写像を作れます。
            camera.gameObject.AddComponent<Omni.Logical.Transform>();

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(renderer.bounds, Is.Not.EqualTo(nativeBounds),
                "前提: 位置が有限のCameraでは、Camera中心の保守Boundsへ差し替わります。");

            // Unityは有限でない値の代入を断るので、親の拡大率との掛け算で桁あふれさせます。
            var parent = new GameObject("NonFiniteCamera_Parent");
            m_Objects.Add(parent);
            parent.transform.localScale = new Vector3(1.0e30f, 1.0e30f, 1.0e30f);
            camera.transform.SetParent(parent.transform, false);
            camera.transform.localPosition = new Vector3(1.0e30f, 0f, 0f);
            Vector3 position = camera.transform.position;
            Assert.That(float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z),
                Is.False, "前提: Cameraの位置が有限ではありません。");

            RadialGlobalRenderSystem.ApplyForCamera(camera);

            position = camera.transform.position;
            Assert.That(float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z),
                Is.False, "前提: 適用の後もCameraの位置は有限ではありません。");
            Bounds bounds = renderer.bounds;
            Assert.That(float.IsFinite(bounds.center.x) && float.IsFinite(bounds.center.y) &&
                float.IsFinite(bounds.center.z) && float.IsFinite(bounds.extents.x) &&
                float.IsFinite(bounds.extents.y) && float.IsFinite(bounds.extents.z), Is.True);
            Assert.That(bounds, Is.EqualTo(nativeBounds),
                "位置が有限でないCameraでは保守Boundsを使わず、元のBoundsへ戻す必要があります。");
        }

        [Test]
        public void SceneBatchExclusion_MarkedRendererIsExcluded()
        {
            // Editorは「永続資産でないMaterialはsidecarを作れない」として、そのRendererをScene BRGの候補から外す判定を
            // 登録します（RadialSceneBrgUnmappedMaterialRegistration）。このテストが確かめるのは恒等の印による除外だけで、
            // メモリ上のMaterialを使うので、その判定はテスト中だけ外します（RadialSceneBatchRendererServiceTestsと同じ扱い）。
            System.Func<MeshRenderer, int, Material, bool> previous = ReadUnmappedSceneMaterialPredicate();
            RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(null);
            try
            {
                Material material = CreateRadialMaterial();
                MeshRenderer renderer = CreateMeshRenderer("IdentityWarp_Brg", CreateMesh(), material);
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(renderer), Is.False);

                RadialIdentityWarp marker = renderer.gameObject.AddComponent<RadialIdentityWarp>();
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(renderer), Is.True,
                    "Scene BRGにはInstanceごとの恒等が無いため、恒等の印はLegacy経路に残す必要があります。");

                marker.enabled = false;
                Assert.That(RadialSceneBatchRendererExclusion.IsExcluded(renderer), Is.False);
            }
            finally
            {
                RadialSceneBatchRendererExclusion.RegisterUnmappedSceneMaterial(previous);
            }
        }

        private static System.Func<MeshRenderer, int, Material, bool> ReadUnmappedSceneMaterialPredicate()
        {
            System.Reflection.FieldInfo field = typeof(RadialSceneBatchRendererExclusion).GetField(
                "s_UnmappedSceneMaterial",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null,
                "RadialSceneBatchRendererExclusion.s_UnmappedSceneMaterial was not found.");
            return (System.Func<MeshRenderer, int, Material, bool>)field.GetValue(null);
        }

        private Material CreateRadialMaterial()
        {
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null);
            var material = new Material(shader)
            {
                hideFlags = HideFlags.DontSave,
            };
            m_Assets.Add(material);
            return material;
        }

        private Material CreateRadialTerrainMaterial()
        {
            Shader shader = Shader.Find(
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit");
            Assert.That(shader, Is.Not.Null);
            var material = new Material(shader)
            {
                hideFlags = HideFlags.DontSave,
            };
            m_Assets.Add(material);
            return material;
        }

        private Terrain CreateTerrain(string name, Material material)
        {
            const int resolution = 33;
            var data = new TerrainData
            {
                heightmapResolution = resolution,
                size = new Vector3(resolution - 1, 10f, resolution - 1),
            };
            m_TerrainData.Add(data);
            data.SetHeights(0, 0, new float[resolution, resolution]);
            GameObject gameObject = Terrain.CreateTerrainGameObject(data);
            gameObject.name = name;
            m_Objects.Add(gameObject);
            Terrain terrain = gameObject.GetComponent<Terrain>();
            terrain.materialTemplate = material;
            return terrain;
        }

        private Mesh CreateMesh()
        {
            var mesh = new Mesh
            {
                name = "IdentityWarpTestMesh",
                vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3(0.5f, -0.5f, 0f),
                    new Vector3(0f, 0.5f, 0f),
                },
                triangles = new[] { 0, 1, 2 },
            };
            mesh.RecalculateBounds();
            m_Assets.Add(mesh);
            return mesh;
        }

        private MeshRenderer CreateMeshRenderer(string name, Mesh mesh, Material material)
        {
            var gameObject = new GameObject(name);
            m_Objects.Add(gameObject);
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        private Camera CreateOwnerCamera(string name)
        {
            var gameObject = new GameObject(name);
            m_Objects.Add(gameObject);
            Camera camera = gameObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;
            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            return camera;
        }
    }
}
