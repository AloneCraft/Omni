using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Bake;
using Omni.Core;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Garden/Galaxyのordinary static Renderer用BVHが、side-plane false-negativeと
    /// Camera間Bounds混線を発生させないことをPreview Sceneで確認します。
    /// </summary>
    [TestFixture]
    public sealed class RadialIndexedRendererCullingTests
    {
        private readonly List<Scene> m_PreviewScenes = new();
        private readonly List<UnityEngine.Object> m_TransientObjects = new();

        [SetUp]
        public void SetUp()
        {
            RadialIndexedRendererCulling.ClearAll();
            RadialRendererBoundsRegistry.RestoreAll();
        }

        [TearDown]
        public void TearDown()
        {
            RadialIndexedRendererCulling.ClearAll();
            RadialRendererBoundsRegistry.RestoreAll();
            for (int index = this.m_PreviewScenes.Count - 1; index >= 0; index--)
            {
                Scene scene = this.m_PreviewScenes[index];
                if (scene.IsValid())
                {
                    EditorSceneManager.ClosePreviewScene(scene);
                }
            }

            for (int index = this.m_TransientObjects.Count - 1; index >= 0; index--)
            {
                if (this.m_TransientObjects[index] != null)
                {
                    UnityEngine.Object.DestroyImmediate(this.m_TransientObjects[index]);
                }
            }

            this.m_PreviewScenes.Clear();
            this.m_TransientObjects.Clear();
        }

        [Test]
        public void SidePlaneEvaluator_VisibleSamplesAndBoundary_AreNeverOutside()
        {
            Scene scene = this.CreatePreviewScene();
            Camera camera = CreateCamera(scene, "Indexed Side Plane Camera", Quaternion.identity);
            var planes = new Plane[6];
            Assert.That(
                RadialSidePlaneEvaluator.TryCreate(
                    camera,
                    in Omni.Logical.Position3.Zero,
                    planes,
                    out RadialSidePlaneEvaluator evaluator),
                Is.True);

            for (int y = -4; y <= 4; y++)
            {
                for (int x = -4; x <= 4; x++)
                {
                    Omni.Logical.Aabb visible = CreateBounds(
                        x, y, 10.0f, 0.01f);
                    Assert.That(
                        evaluator.Evaluate(in visible),
                        Is.Not.EqualTo(RadialBakeSpatialRelation.Outside),
                        $"GPU可視方向のsample ({x},{y},10) がBVHで除外されました。");
                }
            }

            float boundaryX = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f) * 10.0f;
            Omni.Logical.Aabb boundary = CreateBounds(boundaryX, 0.0f, 10.0f, 0.001f);
            Omni.Logical.Aabb outside = CreateBounds(100.0f, 0.0f, 10.0f, 0.01f);
            Assert.That(
                evaluator.Evaluate(in boundary),
                Is.Not.EqualTo(RadialBakeSpatialRelation.Outside));
            Assert.That(
                evaluator.Evaluate(in outside),
                Is.EqualTo(RadialBakeSpatialRelation.Outside));
        }

        [Test]
        public void ApplyForCamera_AThenBThenA_RestoresMissingBoundsBeforeNextView()
        {
            Scene scene = this.CreatePreviewScene();
            MeshRenderer forwardZ = this.CreateRenderer(scene, "Indexed Forward Z");
            MeshRenderer forwardX = this.CreateRenderer(scene, "Indexed Forward X");
            forwardZ.transform.position = new Vector3(0.0f, 0.0f, 10.0f);
            forwardX.transform.position = new Vector3(10.0f, 0.0f, 0.0f);
            Bounds originalZ = forwardZ.localBounds;
            Bounds originalX = forwardX.localBounds;
            RadialBakeBinding binding = this.CreateBinding(
                scene,
                new[]
                {
                    StaticEntry(0.0f, 0.0f, 10.0f),
                    StaticEntry(10.0f, 0.0f, 0.0f),
                },
                forwardZ,
                forwardX);
            RadialIndexedRendererCulling.RebuildForTests(
                new Renderer[] { forwardZ, forwardX }, binding);
            Camera cameraA = CreateCamera(scene, "Indexed Camera A", Quaternion.identity);
            Camera cameraB = CreateCamera(
                scene, "Indexed Camera B", Quaternion.Euler(0.0f, 90.0f, 0.0f));
            RadialSettings settings = RadialSettings.Default;

            RadialIndexedCullingResult firstA = Apply(cameraA, in settings);
            Bounds firstABounds = forwardZ.localBounds;
            Assert.That(firstA, Is.EqualTo(RadialIndexedCullingResult.Indexed));
            Assert.That(firstABounds, Is.Not.EqualTo(originalZ));
            Assert.That(forwardX.localBounds, Is.EqualTo(originalX));

            RadialIndexedCullingResult b = Apply(cameraB, in settings);
            Assert.That(b, Is.EqualTo(RadialIndexedCullingResult.Indexed));
            Assert.That(forwardZ.localBounds, Is.EqualTo(originalZ),
                "Camera B開始前にCamera A候補を復元する必要があります。");
            Assert.That(forwardX.localBounds, Is.Not.EqualTo(originalX));

            RadialIndexedCullingResult secondA = Apply(cameraA, in settings);
            Assert.That(secondA, Is.EqualTo(RadialIndexedCullingResult.Indexed));
            Assert.That(forwardX.localBounds, Is.EqualTo(originalX));
            Assert.That(forwardZ.localBounds, Is.EqualTo(firstABounds));

            bool dirtyBeforeEnd = scene.isDirty;
            RadialIndexedRendererCulling.EndCamera(cameraA);
            Assert.That(forwardZ.localBounds, Is.EqualTo(firstABounds),
                "描画後も現候補を保持し、同一Aのnative writeを省略する必要があります。");
            RadialIndexedRendererCulling.ClearAll();
            Assert.That(forwardZ.localBounds, Is.EqualTo(originalZ));
            Assert.That(scene.isDirty, Is.EqualTo(dirtyBeforeEnd),
                "一時localBoundsの復元だけでPreview Sceneをdirtyにしてはいけません。");
        }

        [Test]
        public void ApplyForCamera_StaleContext_UsesAllRendererSharedFailOpenAndClearRestores()
        {
            Scene scene = this.CreatePreviewScene();
            MeshRenderer renderer = this.CreateRenderer(scene, "Indexed Stale Renderer");
            renderer.transform.position = new Vector3(0.0f, 0.0f, 10.0f);
            Bounds original = renderer.localBounds;
            Bounds originalWorld = renderer.bounds;
            RadialBakeBinding binding = this.CreateBinding(
                scene,
                new[] { StaticEntry(0.0f, 0.0f, 10.0f) },
                renderer);
            RadialIndexedRendererCulling.RebuildForTests(
                new Renderer[] { renderer }, binding);
            Renderer[] renderers = { renderer };
            binding.SetData(binding.Data, renderers);
            Camera camera = CreateCamera(scene, "Indexed Stale Camera", Quaternion.identity);
            RadialSettings settings = RadialSettings.Default;

            RadialIndexedCullingResult result = Apply(camera, in settings);

            Assert.That(result, Is.EqualTo(RadialIndexedCullingResult.FailOpen));
            Bounds failOpenWorldBounds = renderer.bounds;
            Assert.That(failOpenWorldBounds, Is.Not.EqualTo(originalWorld),
                "stale時はlocalBoundsを壊さず、有限なworld fail-open Boundsへ切り替える必要があります。");
            Assert.That(renderer.localBounds, Is.EqualTo(original));
            Assert.That(RadialRendererBoundsRegistry.SharedFailOpenCount, Is.EqualTo(1));
            RadialIndexedRendererCulling.ClearAll();
            Assert.That(renderer.localBounds, Is.EqualTo(original));
            Assert.That(renderer.bounds, Is.EqualTo(originalWorld));
            Assert.That(RadialRendererBoundsRegistry.SharedFailOpenCount, Is.Zero);
        }

        [Test]
        public void Rebuild_CustomRendererLocalBounds_IsExcludedFromIndexedMembership()
        {
            Scene scene = this.CreatePreviewScene();
            MeshRenderer renderer = this.CreateRenderer(scene, "Indexed Custom Bounds");
            renderer.transform.position = new Vector3(0.0f, 0.0f, 10.0f);
            renderer.localBounds = new Bounds(Vector3.zero, Vector3.one * 3.0f);
            RadialBakeBinding binding = this.CreateBinding(
                scene,
                new[] { StaticEntry(0.0f, 0.0f, 10.0f) },
                renderer);

            RadialIndexedRendererCulling.RebuildForTests(
                new Renderer[] { renderer }, binding);

            Assert.That(RadialIndexedRendererCulling.IsIndexedStatic(renderer), Is.False,
                "Bakerがmesh.boundsを正本にする間はcustom localBoundsをindexed除外する必要があります。");
        }

        [Test]
        public void Rebuild_AlreadyMovedStaticRenderer_MarksBindingStaleAndFailsOpen()
        {
            Scene scene = this.CreatePreviewScene();
            MeshRenderer renderer = this.CreateRenderer(scene, "Indexed Initial Stale");
            renderer.transform.position = new Vector3(0.0f, 0.0f, 10.0f);
            RadialBakeBinding binding = this.CreateBinding(
                scene,
                new[] { StaticEntry(0.0f, 0.0f, 10.0f) },
                renderer);
            renderer.transform.position = new Vector3(0.0f, 0.0f, 20.0f);
            RadialIndexedRendererCulling.RebuildForTests(
                new Renderer[] { renderer }, binding);
            Camera camera = CreateCamera(scene, "Indexed Initial Stale Camera", Quaternion.identity);
            RadialSettings settings = RadialSettings.Default;

            RadialIndexedCullingResult result = Apply(camera, in settings);

            Assert.That(result, Is.EqualTo(RadialIndexedCullingResult.FailOpen));
            Assert.That(RadialRendererBoundsRegistry.SharedFailOpenCount, Is.EqualTo(1));
        }

        [Test]
        public void ApplyForCamera_BoundsBuilderFailure_UsesHugeSharedFailOpenNotEightMeterBounds()
        {
            Scene scene = this.CreatePreviewScene();
            MeshRenderer renderer = this.CreateRenderer(scene, "Indexed Builder Failure");
            renderer.transform.position = new Vector3(0.0f, 0.0f, 10.0f);
            RadialBakeBinding binding = this.CreateBinding(
                scene,
                new[] { StaticEntry(0.0f, 0.0f, 10.0f) },
                renderer);
            RadialIndexedRendererCulling.RebuildForTests(
                new Renderer[] { renderer }, binding);
            Camera camera = CreateCamera(scene, "Indexed Builder Failure Camera", Quaternion.identity);
            camera.nearClipPlane = 100.0f;
            camera.farClipPlane = 1000.0f;
            RadialSettings settings = RadialSettings.Default;

            RadialIndexedCullingResult result = Apply(
                camera, in settings, new Vector3(float.NaN, 0.0f, 0.0f));

            Assert.That(result, Is.EqualTo(RadialIndexedCullingResult.FailOpen));
            Assert.That(RadialRendererBoundsRegistry.SharedFailOpenCount, Is.EqualTo(1));
            Assert.That(renderer.localBounds.extents.x, Is.EqualTo(0.5f),
                "world fail-open経路はAuthoring localBoundsを上書きしてはいけません。");
            Assert.That(renderer.bounds.extents.x, Is.GreaterThan(camera.nearClipPlane),
                "TryBuild=false時もnearより大きいworld fail-open Boundsを使い、false-negativeを防ぐ必要があります。");
        }

        [Test]
        public void ApplyForCamera_WarmedSameView_AllocatesZeroManagedBytes()
        {
            Scene scene = this.CreatePreviewScene();
            MeshRenderer renderer = this.CreateRenderer(scene, "Indexed GC Renderer");
            renderer.transform.position = new Vector3(0.0f, 0.0f, 10.0f);
            RadialBakeBinding binding = this.CreateBinding(
                scene,
                new[] { StaticEntry(0.0f, 0.0f, 10.0f) },
                renderer);
            RadialIndexedRendererCulling.RebuildForTests(
                new Renderer[] { renderer }, binding);
            Camera camera = CreateCamera(scene, "Indexed GC Camera", Quaternion.identity);
            RadialSettings settings = RadialSettings.Default;
            for (int index = 0; index < 16; index++)
            {
                Apply(camera, in settings);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 100; index++)
            {
                Apply(camera, in settings);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.Zero);
        }

        /// <summary>
        /// 透明のMeshやLocal ParticleのRendererを作っては壊しても、一時的なworld Boundsの記録が
        /// 増え続けないこと。dirty時の掃除（RestoreMissing）が、壊れたRendererの記録を捨てます。
        /// </summary>
        [Test]
        public void RestoreMissing_DestroyedTransientWorldRenderers_DropsTheirRecords()
        {
            Scene scene = this.CreatePreviewScene();
            MeshRenderer kept = this.CreateRenderer(scene, "Transient Kept");
            var active = new HashSet<Renderer> { kept };
            Bounds transientBounds = new(new Vector3(0.0f, 0.0f, 10.0f), Vector3.one * 20.0f);
            Assert.That(RadialRendererBoundsRegistry.TransientWorldRecordCount, Is.Zero);

            for (int index = 0; index < 4; index++)
            {
                MeshRenderer transient = this.CreateRenderer(scene, "Transient Destroyed " + index);
                Assert.That(
                    RadialRendererBoundsRegistry.TryApplyTransientWorld(transient, in transientBounds),
                    Is.True);
                // 偶数番は描画の終わりの復元を済ませてから、奇数番は適用中のまま壊します。
                if ((index & 1) == 0)
                {
                    RadialRendererBoundsRegistry.RestoreAllTransientWorldBounds();
                }

                UnityEngine.Object.DestroyImmediate(transient.gameObject);
            }

            Assert.That(RadialRendererBoundsRegistry.TransientWorldRecordCount, Is.EqualTo(4),
                "前提: 壊す前に、一時的なworld Boundsの記録が作られている必要があります。");

            RadialRendererBoundsRegistry.RestoreMissing(active);

            Assert.That(RadialRendererBoundsRegistry.TransientWorldRecordCount, Is.Zero,
                "壊れたRendererの一時的なworld Boundsの記録が残っています。");
            Assert.DoesNotThrow(RadialRendererBoundsRegistry.RestoreAllTransientWorldBounds);
        }

        /// <summary>
        /// 集めた集合から外れた（生きている）Rendererは、適用中の一時的なworld Boundsを元へ戻してから
        /// 記録を捨てます。集合に残るRendererの適用中の値と記録は触りません。
        /// </summary>
        [Test]
        public void RestoreMissing_TransientWorldRendererOutsideActiveSet_RestoresBoundsAndDropsRecord()
        {
            Scene scene = this.CreatePreviewScene();
            MeshRenderer kept = this.CreateRenderer(scene, "Transient Kept");
            MeshRenderer missing = this.CreateRenderer(scene, "Transient Missing");
            Bounds keptOriginal = kept.bounds;
            Bounds missingOriginal = missing.bounds;
            Bounds transientBounds = new(new Vector3(0.0f, 0.0f, 10.0f), Vector3.one * 20.0f);
            Assert.That(
                RadialRendererBoundsRegistry.TryApplyTransientWorld(kept, in transientBounds), Is.True);
            Assert.That(
                RadialRendererBoundsRegistry.TryApplyTransientWorld(missing, in transientBounds), Is.True);
            Bounds keptApplied = kept.bounds;
            Assert.That(keptApplied, Is.Not.EqualTo(keptOriginal));
            Assert.That(missing.bounds, Is.Not.EqualTo(missingOriginal));

            RadialRendererBoundsRegistry.RestoreMissing(new HashSet<Renderer> { kept });

            Assert.That(missing.bounds, Is.EqualTo(missingOriginal),
                "集合から外れたRendererへ、一時的なworld Boundsを残してはいけません。");
            Assert.That(kept.bounds, Is.EqualTo(keptApplied));
            Assert.That(RadialRendererBoundsRegistry.TransientWorldRecordCount, Is.EqualTo(1));

            RadialRendererBoundsRegistry.RestoreAllTransientWorldBounds();
            Assert.That(kept.bounds, Is.EqualTo(keptOriginal));
        }

        [Test]
        public void IndexedGate_SelfCenteredView_DoesNotRequireLegacyShellPermission()
        {
            bool previous = Omni.Logical.OmniCullingDebug.UseCulling;
            try
            {
                Omni.Logical.OmniCullingDebug.UseCulling = true;
                Omni.Logical.Position3 center = Omni.Logical.Position3.Zero;
                Assert.That(
                    RadialGlobalRenderSystem.ShouldUseIndexedStaticCulling(
                        true, true, in center, true, in center),
                    Is.True);
            }
            finally
            {
                Omni.Logical.OmniCullingDebug.UseCulling = previous;
            }
        }

        private static RadialIndexedCullingResult Apply(
            Camera camera,
            in RadialSettings settings)
        {
            return Apply(camera, in settings, camera.transform.position);
        }

        private static RadialIndexedCullingResult Apply(
            Camera camera,
            in RadialSettings settings,
            Vector3 physicalCameraCenter)
        {
            RadialRendererBoundsRegistry.BeginScope();
            try
            {
                return RadialIndexedRendererCulling.ApplyForCamera(
                    camera,
                    in Omni.Logical.Position3.Zero,
                    in Omni.Logical.Position3.Zero,
                    physicalCameraCenter,
                    in settings,
                    includeUnwarpedCullingVolume: false,
                    EntityId.ToULong(camera.GetEntityId()));
            }
            finally
            {
                RadialRendererBoundsRegistry.EndScope();
            }
        }

        private Scene CreatePreviewScene()
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            this.m_PreviewScenes.Add(scene);
            return scene;
        }

        private RadialBakeBinding CreateBinding(
            Scene scene,
            Omni.Rendering.Radial.BakeEntry[] entries,
            params Renderer[] renderers)
        {
            RadialBakeSpatialIndex spatialIndex = RadialBakeSpatialIndexBuilder.Build(entries);
            Omni.Rendering.Radial.BakeData data = ScriptableObject.CreateInstance<Omni.Rendering.Radial.BakeData>();
            this.m_TransientObjects.Add(data);
            Omni.Logical.Aabb emptyRegion = CreateBounds(0.0f, 0.0f, 0.0f, 0.0f);
            data.SetData(
                "indexed-test-scene",
                RadialSettings.Default,
                in emptyRegion,
                false,
                "indexed-test-content",
                entries,
                Array.Empty<Omni.Rendering.Radial.FarFieldGroup>(),
                in spatialIndex);
            var host = new GameObject("Indexed Bake Binding");
            SceneManager.MoveGameObjectToScene(host, scene);
            RadialBakeBinding binding = host.AddComponent<RadialBakeBinding>();
            binding.SetData(data, renderers);
            return binding;
        }

        private static Camera CreateCamera(Scene scene, string name, Quaternion rotation)
        {
            var cameraObject = new GameObject(name);
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            cameraObject.transform.SetPositionAndRotation(Vector3.zero, rotation);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 60.0f;
            camera.aspect = 1.0f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 1000.0f;
            return camera;
        }

        private MeshRenderer CreateRenderer(Scene scene, string name)
        {
            var rendererObject = new GameObject(name);
            SceneManager.MoveGameObjectToScene(rendererObject, scene);
            rendererObject.isStatic = true;
            MeshFilter filter = rendererObject.AddComponent<MeshFilter>();
            var mesh = new Mesh
            {
                name = name + " Mesh",
                bounds = new Bounds(Vector3.zero, Vector3.one),
            };
            this.m_TransientObjects.Add(mesh);
            filter.sharedMesh = mesh;
            MeshRenderer renderer = rendererObject.AddComponent<MeshRenderer>();
            renderer.localBounds = mesh.bounds;
            return renderer;
        }

        private static Omni.Rendering.Radial.BakeEntry StaticEntry(float x, float y, float z)
        {
            return new Omni.Rendering.Radial.BakeEntry
            {
                IsStatic = true,
                FarFieldGroup = -1,
                Bounds = Omni.Rendering.Radial.Aabb.From(CreateBounds(x, y, z, 0.5f)),
            };
        }

        private static Omni.Logical.Aabb CreateBounds(
            float x,
            float y,
            float z,
            float extent)
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(x, out Omni.Logical.Scalar logicalX), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(y, out Omni.Logical.Scalar logicalY), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(z, out Omni.Logical.Scalar logicalZ), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(extent, out Omni.Logical.Scalar logicalExtent), Is.True);
            Assert.That(
                Omni.Logical.Aabb.TryCreate(
                    new Omni.Logical.Position3(new Omni.Logical.Vector3(
                        logicalX, logicalY, logicalZ)),
                    new Omni.Logical.Vector3(
                        logicalExtent, logicalExtent, logicalExtent),
                    out Omni.Logical.Aabb bounds),
                Is.True);
            return bounds;
        }
    }
}
