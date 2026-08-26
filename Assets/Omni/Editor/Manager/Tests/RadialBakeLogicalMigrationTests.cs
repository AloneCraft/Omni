using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Omni.Bake;
using Omni.Core;

using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Bake/CullingのLogical正本化で、巨大座標・不明Binding・全表示モードを
    /// fail-openに保つための回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class RadialBakeLogicalMigrationTests
    {
        private static readonly MethodInfo ComputeSceneContentHashMethod =
            typeof(RadialBaker).GetMethod(
                "ComputeSceneContentHash",
                BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo AreCullingCentersAlignedMethod =
            typeof(RadialGlobalRenderSystem).GetMethod(
                "AreCullingCentersAligned",
                BindingFlags.Static | BindingFlags.NonPublic);

        private readonly List<Object> m_CreatedObjects = new();

        private bool m_DisableCullingSaved;

        [SetUp]
        public void SetUp()
        {
            m_DisableCullingSaved = OmniCullingDebug.DisableCulling;
            OmniCullingDebug.DisableCulling = false;
            RadialCullingSystem.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            RadialCullingSystem.ClearAll();
            OmniCullingDebug.DisableCulling = this.m_DisableCullingSaved;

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
        public void ContentHash_DistinguishesLogicalDeltaBeyondFloatProxyPrecision()
        {
            GameObject gameObject = new("Radial Bake Logical Hash");
            m_CreatedObjects.Add(gameObject);
            gameObject.AddComponent<MeshFilter>();
            Renderer renderer = gameObject.AddComponent<MeshRenderer>();
            LogicalTransform logicalTransform = gameObject.AddComponent<LogicalTransform>();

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
        public void StaleCheck_DetectsLogicalDeltaBeyondFloatProxyPrecision()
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
            LogicalTransform logicalTransform = target.AddComponent<LogicalTransform>();
            logicalTransform.LocalPosition = Vector("100000000000000000000", "0", "0");
            float floatProxyBefore = target.transform.position.x;

            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null, "Radial対象の収集には生成済みOmni/RadialGlobalLitが必要です。");
            Material material = new(shader);
            this.m_CreatedObjects.Add(material);
            target.GetComponent<MeshRenderer>().sharedMaterial = material;

            RadialGlobalRenderSystem.MarkDirty();
            string bakedHash = RadialBaker.ComputeCurrentSceneContentHash(scene);
            Assert.That(LogicalAabb.TryCreate(
                LogicalPosition3.Zero, LogicalVector3.Zero, out LogicalAabb emptyRegion), Is.True);
            RadialBakeData data = ScriptableObject.CreateInstance<RadialBakeData>();
            this.m_CreatedObjects.Add(data);
            data.SetData(
                string.Empty,
                RadialSettings.FromDriver(driver),
                emptyRegion,
                false,
                bakedHash,
                new[] { new RadialBakeEntry() },
                System.Array.Empty<RadialFarFieldGroup>());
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
        public void CullingCentersAligned_RequiresIdenticalLogicalPosition()
        {
            GameObject cameraObject = new("Logical Culling Camera");
            m_CreatedObjects.Add(cameraObject);
            Camera camera = cameraObject.AddComponent<Camera>();
            LogicalTransform cameraLogical = cameraObject.AddComponent<LogicalTransform>();

            GameObject driverObject = new("Logical Culling Driver");
            m_CreatedObjects.Add(driverObject);
            RadialCamera driver = driverObject.AddComponent<RadialCamera>();
            LogicalTransform driverLogical = driverObject.AddComponent<LogicalTransform>();

            LogicalVector3 shared = Vector("100000000000000000000", "-3", "7");
            cameraLogical.LocalPosition = shared;
            driverLogical.LocalPosition = shared;
            Assert.That(InvokeAreCullingCentersAligned(camera, driver), Is.True);

            driverLogical.LocalPosition = Vector("100000000000000000001", "-3", "7");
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
            OmniCullingDebug.DisableCulling = true;

            RadialCullingSystem.ApplyShellCulling(camera, driver);

            Assert.That(
                renderer.forceRenderingOff,
                Is.False,
                "全表示モードでは過去のforceRenderingOffを必ず解除します。");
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

        private static bool InvokeAreCullingCentersAligned(Camera camera, RadialCamera driver)
        {
            Assert.That(AreCullingCentersAlignedMethod, Is.Not.Null);
            return (bool)AreCullingCentersAlignedMethod.Invoke(null, new object[] { camera, driver });
        }

        private static string ComputeSceneContentHash(Renderer renderer)
        {
            Assert.That(ComputeSceneContentHashMethod, Is.Not.Null);
            return (string)ComputeSceneContentHashMethod.Invoke(
                null, new object[] { new List<Renderer> { renderer } });
        }

        private static LogicalVector3 Vector(string x, string y, string z) =>
            new LogicalVector3(Scalar(x), Scalar(y), Scalar(z));

        private static LogicalScalar Scalar(string text)
        {
            Assert.That(LogicalScalar.TryParse(text, out LogicalScalar value), Is.True);
            return value;
        }
    }
}
