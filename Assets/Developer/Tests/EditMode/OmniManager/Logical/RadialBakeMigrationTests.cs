using Omni.Editor.Manager.Tests;
using Omni.Editor.Manager;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Omni.Bake;
using Omni.Core;

using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Logical
{
    /// <summary>
    /// Bake/CullingのLogical正本化で、巨大座標・不明Binding・全表示モードを
    /// fail-openに保つための回帰テストです。
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "RadialBakeLogicalMigrationTests")]
    public sealed class RadialBakeMigrationTests
    {
        private static readonly MethodInfo AreCullingCentersAlignedMethod =
            typeof(RadialGlobalRenderSystem).GetMethod(
                "AreCullingCentersAligned",
                BindingFlags.Static | BindingFlags.NonPublic);

        private readonly List<Object> m_CreatedObjects = new();

        private bool m_DisableCullingSaved;

        [SetUp]
        public void SetUp()
        {
            m_DisableCullingSaved = Omni.Logical.OmniCullingDebug.DisableCulling;
            Omni.Logical.OmniCullingDebug.DisableCulling = false;
            RadialCullingSystem.ClearAll();
            RadialFarFieldCache.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            RadialCullingSystem.ClearAll();
            RadialFarFieldCache.ClearAll();
            Omni.Logical.OmniCullingDebug.DisableCulling = this.m_DisableCullingSaved;

            for (int i = this.m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (this.m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(this.m_CreatedObjects[i]);
                }
            }

            this.m_CreatedObjects.Clear();
            RadialGlobalRenderSystem.MarkDirty();
        }

        [Test]
        public void ContentHash_DistinguishesDeltaBeyondFloatProxyPrecision()
        {
            GameObject gameObject = new("Radial Bake Logical Hash");
            m_CreatedObjects.Add(gameObject);
            gameObject.AddComponent<MeshFilter>();
            Renderer renderer = gameObject.AddComponent<MeshRenderer>();
            Omni.Logical.Transform logicalTransform = gameObject.AddComponent<Omni.Logical.Transform>();

            logicalTransform.LocalPosition = Vector("100000000000000000000", "0", "0");
            float floatProxyBefore = renderer.transform.position.x;
            string before = ComputeSceneContentHash(renderer);

            logicalTransform.LocalPosition = Vector("100000000000000000001", "0", "0");
            Assert.That(renderer.transform.position.x, Is.EqualTo(floatProxyBefore));
            string after = ComputeSceneContentHash(renderer);

            Assert.That(
                after,
                Is.Not.EqualTo(before),
                "Unity floatプロキシでは失われる1m差分も、Logical姿勢ハッシュでは陳腐化として検出します。");
        }

        [Test]
        public void ContentHash_ChangesWhenSameMeshBoundsChange()
        {
            var target = new GameObject("Radial Bake Bounds Hash");
            this.m_CreatedObjects.Add(target);
            var mesh = new Mesh
            {
                name = "Bounds Hash Mesh",
                bounds = new Bounds(UnityEngine.Vector3.zero, UnityEngine.Vector3.one),
            };
            this.m_CreatedObjects.Add(mesh);
            MeshFilter filter = target.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = target.AddComponent<MeshRenderer>();

            string before = ComputeSceneContentHash(renderer);

            // Cameraごとの表示用Boundsと、同一Meshの物理Boundsを別々に変える。
            renderer.bounds = new Bounds(UnityEngine.Vector3.one, UnityEngine.Vector3.one * 100f);
            Assert.That(ComputeSceneContentHash(renderer), Is.EqualTo(before));
            mesh.bounds = new Bounds(UnityEngine.Vector3.zero, UnityEngine.Vector3.one * 2f);
            Assert.That(filter.sharedMesh, Is.SameAs(mesh));
            Assert.That(ComputeSceneContentHash(renderer), Is.Not.EqualTo(before));
        }

        [Test]
        public void StaleCheck_DetectsDeltaBeyondFloatProxyPrecision()
        {
            Scene scene = SceneManager.GetActiveScene();
            Assert.That(scene.IsValid() && scene.isLoaded, Is.True);
            GameObject host = CreateGameObject("Logical Stale Driver", scene);
            Camera camera = host.AddComponent<Camera>();
            RadialCamera driver = RadialCamera.GetOrAdd(camera);
            RadialBakeBinding binding = host.AddComponent<RadialBakeBinding>();

            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(target, scene);
            this.m_CreatedObjects.Add(target);
            Omni.Logical.Transform logicalTransform = target.AddComponent<Omni.Logical.Transform>();
            logicalTransform.LocalPosition = Vector("100000000000000000000", "0", "0");
            float floatProxyBefore = target.transform.position.x;

            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null, "Radial対象の収集には生成済みOmni/RadialGlobalLitが必要です。");
            Material material = new(shader);
            this.m_CreatedObjects.Add(material);
            target.GetComponent<MeshRenderer>().sharedMaterial = material;

            RadialGlobalRenderSystem.MarkDirty();
            string bakedHash = RadialBaker.ComputeCurrentSceneContentHash(scene);
            Assert.That(Omni.Logical.Aabb.TryCreate(
                Omni.Logical.Position3.Zero, Omni.Logical.Vector3.Zero, out Omni.Logical.Aabb emptyRegion), Is.True);
            Omni.Rendering.Radial.BakeData data = ScriptableObject.CreateInstance<Omni.Rendering.Radial.BakeData>();
            this.m_CreatedObjects.Add(data);
            data.SetData(
                string.Empty,
                RadialSettings.FromDriver(driver),
                emptyRegion,
                false,
                bakedHash,
                new[] { new Omni.Rendering.Radial.BakeEntry() },
                System.Array.Empty<Omni.Rendering.Radial.FarFieldGroup>());
            binding.SetData(data, new[] { target.GetComponent<MeshRenderer>() });

            logicalTransform.LocalPosition = Vector("100000000000000000001", "0", "0");
            Assert.That(target.transform.position.x, Is.EqualTo(floatProxyBefore));
            RadialGlobalRenderSystem.MarkDirty();

            Assert.That(
                RadialBaker.IsBakeStale(
                    scene, driver, out RadialBakeStaleReason reason, out string _),
                Is.True);
            Assert.That(reason, Is.EqualTo(RadialBakeStaleReason.ContentChanged));
        }

        [Test]
        public void CullingCentersAligned_RequiresIdenticalPosition()
        {
            GameObject cameraObject = new("Logical Culling Camera");
            m_CreatedObjects.Add(cameraObject);
            Camera camera = cameraObject.AddComponent<Camera>();
            Omni.Logical.Transform cameraPose = cameraObject.AddComponent<Omni.Logical.Transform>();

            GameObject driverObject = new("Logical Culling Driver");
            m_CreatedObjects.Add(driverObject);
            RadialCamera driver = driverObject.AddComponent<RadialCamera>();
            Omni.Logical.Transform driverPose = driverObject.AddComponent<Omni.Logical.Transform>();

            Omni.Logical.Vector3 shared = Vector("100000000000000000000", "-3", "7");
            cameraPose.LocalPosition = shared;
            driverPose.LocalPosition = shared;
            Assert.That(InvokeAreCullingCentersAligned(camera, driver), Is.True);

            driverPose.LocalPosition = Vector("100000000000000000001", "-3", "7");
            Assert.That(
                InvokeAreCullingCentersAligned(camera, driver),
                Is.False,
                "Logical差分が1量子でも残るObserverはOwner cullingへ入れてはいけません。");
        }

        [Test]
        public void ApplyShellCulling_MissingBindingClearsPreviousManagedRenderer()
        {
            (Camera camera, RadialCamera driver) = CreateCameraAndDriver();
            Renderer renderer = CreateRenderer("Missing Binding Renderer");
            renderer.forceRenderingOff = true;
            GetManagedRenderers().Add(renderer);

            RadialCullingSystem.ApplyShellCulling(camera, driver);

            Assert.That(
                renderer.forceRenderingOff,
                Is.False,
                "Bindingが消えたフレームに前回のShell culling結果を残してはいけません。");
        }

        [Test]
        public void ApplyShellCulling_DisableCullingClearsPreviousManagedRenderer()
        {
            (Camera camera, RadialCamera driver) = CreateCameraAndDriver();
            Renderer renderer = CreateRenderer("Disable Culling Renderer");
            renderer.forceRenderingOff = true;
            GetManagedRenderers().Add(renderer);
            Omni.Logical.OmniCullingDebug.DisableCulling = true;

            RadialCullingSystem.ApplyShellCulling(camera, driver);

            Assert.That(
                renderer.forceRenderingOff,
                Is.False,
                "全表示モードでは過去のforceRenderingOffを必ず解除します。");
        }


        [TestCase(false, true)]
        [TestCase(true, false)]
        public void CameraPreCullFallback_UsesOnlyBuiltInPath(
            bool hasScriptableRenderPipeline, bool expected)
        {
            Assert.That(
                RadialGlobalRenderSystem.ShouldUseCameraPreCullFallback(
                    hasScriptableRenderPipeline),
                Is.EqualTo(expected));
        }

        [Test]
        public void FarFieldCache_FirstGroupPopulation_DoesNotSkipSecondRenderer()
        {
            (Camera camera, RadialCamera driver) = CreateCameraAndDriver();
            Renderer first = CreateRenderer("Far Field First Renderer");
            Renderer second = CreateRenderer("Far Field Second Renderer");
            CreateFarFieldCacheBinding(SceneManager.GetActiveScene(), first, second);

            Omni.Logical.Position3 cameraPosition = Omni.Logical.Position3.Zero;
            int curveKey = RadialFarFieldCache.MakeCurveKey(1f, 0f, 10f, 0f);

            Assert.That(
                RadialFarFieldCache.ShouldSkipUpdate(
                    first, in cameraPosition, camera, driver, curveKey),
                Is.False,
                "The first renderer in a group must receive the initial packet.");
            RadialFarFieldCache.MarkApplied(first);

            Assert.That(
                RadialFarFieldCache.ShouldSkipUpdate(
                    second, in cameraPosition, camera, driver, curveKey),
                Is.False,
                "The second renderer must not be skipped before its own initial packet is applied.");
            RadialFarFieldCache.MarkApplied(second);

            Assert.That(
                RadialFarFieldCache.ShouldSkipUpdate(
                    first, in cameraPosition, camera, driver, curveKey),
                Is.True);
            Assert.That(
                RadialFarFieldCache.ShouldSkipUpdate(
                    second, in cameraPosition, camera, driver, curveKey),
                Is.True);
        }

        [Test]
        public void FarFieldCache_ChangedRendererTransform_DoesNotSkipItsPacket()
        {
            (Camera camera, RadialCamera driver) = CreateCameraAndDriver();
            Renderer first = CreateRenderer("Far Field Changed Renderer");
            Renderer second = CreateRenderer("Far Field Stable Renderer");
            CreateFarFieldCacheBinding(SceneManager.GetActiveScene(), first, second);

            Omni.Logical.Position3 cameraPosition = Omni.Logical.Position3.Zero;
            int curveKey = RadialFarFieldCache.MakeCurveKey(1f, 0f, 10f, 0f);
            Assert.That(
                RadialFarFieldCache.ShouldSkipUpdate(
                    first, in cameraPosition, camera, driver, curveKey),
                Is.False);
            RadialFarFieldCache.MarkApplied(first);
            Assert.That(
                RadialFarFieldCache.ShouldSkipUpdate(
                    second, in cameraPosition, camera, driver, curveKey),
                Is.False);
            RadialFarFieldCache.MarkApplied(second);

            first.transform.position = global::UnityEngine.Vector3.right;

            Assert.That(
                RadialFarFieldCache.ShouldSkipUpdate(
                    first, in cameraPosition, camera, driver, curveKey),
                Is.False,
                "A renderer whose physical transform changed must receive a new packet.");
            RadialFarFieldCache.MarkApplied(first);
            Assert.That(
                RadialFarFieldCache.ShouldSkipUpdate(
                    first, in cameraPosition, camera, driver, curveKey),
                Is.True);
        }

        private GameObject CreateGameObject(string name, Scene scene)
        {
            GameObject gameObject = new(name);
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            this.m_CreatedObjects.Add(gameObject);
            return gameObject;
        }

        private (Camera Camera, RadialCamera Driver) CreateCameraAndDriver()
        {
            GameObject gameObject = new("Radial Culling Test Camera");
            m_CreatedObjects.Add(gameObject);
            Camera camera = gameObject.AddComponent<Camera>();
            camera.orthographic = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            return (camera, driver);
        }

        private Renderer CreateRenderer(string name)
        {
            GameObject gameObject = new(name);
            m_CreatedObjects.Add(gameObject);
            gameObject.AddComponent<MeshFilter>();
            return gameObject.AddComponent<MeshRenderer>();
        }

        private static HashSet<Renderer> GetManagedRenderers()
        {
            FieldInfo field = typeof(RadialCullingSystem).GetField(
                "s_ManagedRenderers",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            HashSet<Renderer> managed = field.GetValue(null) as HashSet<Renderer>;
            Assert.That(managed, Is.Not.Null);
            return managed;
        }

        private void CreateFarFieldCacheBinding(
            Scene scene, Renderer first, Renderer second)
        {
            GameObject host = CreateGameObject("Far Field Cache Binding", scene);
            RadialBakeBinding binding = host.AddComponent<RadialBakeBinding>();
            Omni.Rendering.Radial.BakeData data = ScriptableObject.CreateInstance<Omni.Rendering.Radial.BakeData>();
            m_CreatedObjects.Add(data);

            Assert.That(
                Omni.Logical.Aabb.TryCreate(
                    Omni.Logical.Position3.Zero, Omni.Logical.Vector3.Zero, out Omni.Logical.Aabb cameraRegion),
                Is.True);

            data.SetData(
                string.Empty,
                RadialSettings.Default,
                cameraRegion,
                hasCameraRegion: false,
                string.Empty,
                new[]
                {
                    new Omni.Rendering.Radial.BakeEntry { IsStatic = true, FarFieldGroup = 0 },
                    new Omni.Rendering.Radial.BakeEntry { IsStatic = true, FarFieldGroup = 0 },
                },
                new[]
                {
                    new Omni.Rendering.Radial.FarFieldGroup
                    {
                        HasInvalidationDistance = true,
                        InvalidationDistance = Scalar("10"),
                        EntryIndices = new[] { 0, 1 },
                    },
                });
            binding.SetData(data, new[] { first, second });
        }

        private static bool InvokeAreCullingCentersAligned(Camera camera, RadialCamera driver)
        {
            Assert.That(AreCullingCentersAlignedMethod, Is.Not.Null);
            return (bool)AreCullingCentersAlignedMethod.Invoke(null, new object[] { camera, driver });
        }

        private static string ComputeSceneContentHash(Renderer renderer) =>
            RadialBaker.ComputeSceneContentHash(new[] { renderer }, string.Empty, out _);

        private static Omni.Logical.Vector3 Vector(string x, string y, string z) => Omni.Editor.Manager.Tests.LogicalTestValues.Vector(x, y, z);

        private static Omni.Logical.Scalar Scalar(string text) => Omni.Editor.Manager.Tests.LogicalTestValues.Scalar(text);
    }
}
