using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    public sealed class RadialForwardPhysicalBoundsTests
    {
        private Camera camera;
        private MeshRenderer renderer;
        private Bounds physical;
        private Bounds coverage;

        [SetUp]
        public void SetUp()
        {
            camera = new GameObject("Forward bounds camera").AddComponent<Camera>();
            camera.enabled = false;
            camera.farClipPlane = 100f;
            renderer = GameObject.CreatePrimitive(PrimitiveType.Cube).GetComponent<MeshRenderer>();
            renderer.transform.position = Vector3.forward * 10f;
            physical = renderer.bounds;
            coverage = new Bounds(Vector3.zero, Vector3.one * 20000f);
        }

        [TearDown]
        public void TearDown()
        {
            RadialRendererBoundsRegistry.RestoreForwardPhysicalBounds();
            RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
            RadialRendererBoundsRegistry.Restore(renderer);
            Object.DestroyImmediate(renderer.gameObject);
            Object.DestroyImmediate(camera.gameObject);
        }

        [Test]
        public void CameraLocalBoundsKeepImplicitLightProbeCenterAndCoverMappedGeometry()
        {
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            Assert.IsTrue(RadialRendererBoundsRegistry.TryApply(renderer, in coverage));
            Assert.AreEqual(physical.center, renderer.bounds.center);
            Assert.That(renderer.bounds.Contains(coverage.min), Is.True);
            Assert.That(renderer.bounds.Contains(coverage.max), Is.True);

            RadialRendererBoundsRegistry.Restore(renderer);
            Assert.AreEqual(physical, renderer.bounds);
        }

        [Test]
        public void VisibleMeshUsesPhysicalBoundsAndFarMeshKeepsCoverage()
        {
            Assert.IsTrue(RadialRendererBoundsRegistry.TryApplySharedFailOpen(renderer, in coverage));
            var expanded = renderer.bounds;
            RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
            Assert.AreEqual(physical, renderer.bounds);
            RadialRendererBoundsRegistry.RestoreForwardPhysicalBounds();
            Assert.AreEqual(expanded, renderer.bounds);

            camera.transform.position = Vector3.back * 1000f;
            RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
            Assert.AreEqual(expanded, renderer.bounds);
        }

        // 影用に Camera Far だけを戻しても、カリングは短い距離のままです。その奥の箱を物理範囲へ戻すと、
        // 写像で手前に描かれる物を Unity が捨てます（cinemachine の RunningRace で奥の台が消えた不具合）。
        // Unity が返す層の距離はワールドの原点が基準なので、カメラを原点から前後へ離しても同じ結果になることも確かめます。
        [TestCase(20f, 1f, true, 0f)]
        [TestCase(50f, 30f, true, 0f)]
        [TestCase(80f, 1f, false, 0f)]
        [TestCase(20f, 1f, true, -60f)]
        [TestCase(50f, 30f, true, -60f)]
        [TestCase(80f, 1f, false, -60f)]
        [TestCase(50f, 30f, true, 5000f)]
        [TestCase(80f, 1f, false, 5000f)]
        public void MeshBeyondShortenedCullingFarKeepsCoverage(float distance, float depth, bool expectPhysical, float origin)
        {
            const float cullingFar = 50f;
            camera.aspect = 16f / 9f;
            camera.farClipPlane = 1000f;
            camera.transform.position = Vector3.forward * origin;
            renderer.transform.position = Vector3.forward * (origin + distance);
            renderer.transform.localScale = new Vector3(1f, 1f, depth);
            physical = renderer.bounds;
            Assert.IsTrue(RadialRendererBoundsRegistry.TryApplySharedFailOpen(renderer, in coverage));
            var expanded = renderer.bounds;
            try
            {
                RadialCameraProjectionOverrides.ApplySynchronized(camera, camera.nearClipPlane, cullingFar,
                    Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, camera.nearClipPlane, cullingFar));
                Assert.IsTrue(RadialCameraProjectionOverrides.TryUsePhysicalShadowProjection(camera, out _, cullingFar));
                Assert.AreEqual(1000f, camera.farClipPlane);
                Assert.AreEqual(cullingFar, RadialCameraProjectionOverrides.GetCullingFar(camera));

                RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
                Assert.AreEqual(expectPhysical ? physical : expanded, renderer.bounds);
                Assert.IsTrue(GeometryUtility.TestPlanesAABB(
                    GeometryUtility.CalculateFrustumPlanes(camera.cullingMatrix), renderer.bounds));
            }
            finally
            {
                RadialCameraProjectionOverrides.Restore(camera);
            }
        }

        [TestCase(-60f)]
        [TestCase(0f)]
        [TestCase(60f)]
        public void MeshBeyondItsLayerDistanceKeepsCoverage(float origin)
        {
            camera.transform.position = Vector3.forward * origin;
            renderer.transform.position = Vector3.forward * (origin + 20f);
            physical = renderer.bounds;
            Assert.IsTrue(RadialRendererBoundsRegistry.TryApplySharedFailOpen(renderer, in coverage));
            var expanded = renderer.bounds;
            var distances = new float[32];
            foreach (float layerDistance in new[] { 10f, 40f, 0f })
            {
                distances[renderer.gameObject.layer] = layerDistance;
                camera.layerCullDistances = distances;
                RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
                Assert.AreEqual(layerDistance == 10f ? expanded : physical, renderer.bounds, $"layer distance {layerDistance}");
                RadialRendererBoundsRegistry.RestoreForwardPhysicalBounds();
            }
        }

        [Test]
        public void RemovingSharedRecordDuringCameraDoesNotReapplyCoverage()
        {
            Assert.IsTrue(RadialRendererBoundsRegistry.TryApplySharedFailOpen(renderer, in coverage));
            RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
            RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
            RadialRendererBoundsRegistry.RestoreForwardPhysicalBounds();
            renderer.transform.position += Vector3.right;
            Assert.AreEqual(physical.center + Vector3.right, renderer.bounds.center);
        }

        [Test]
        public void ForwardDoesNotReleaseTransientBoundsOwnedByAnotherPath()
        {
            // 精密経路が local Bounds を作れず、world Bounds で保護した対象は維持する。
            var skin = new GameObject("Fallback skin").AddComponent<SkinnedMeshRenderer>();
            try
            {
                skin.bounds = physical;
                Assert.IsTrue(RadialRendererBoundsRegistry.TryApplyTransientWorld(skin, in coverage));
                RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
                Assert.AreEqual(coverage, skin.bounds);
                RadialRendererBoundsRegistry.RestoreAllTransientWorldBounds();
                Assert.AreEqual(physical, skin.bounds);
            }
            finally
            {
                RadialRendererBoundsRegistry.RestoreAllTransientWorldBounds();
                Object.DestroyImmediate(skin.gameObject);
            }
        }

        [Test]
        public void CameraCompletionPreservesExternalWorldBounds()
        {
            Assert.IsTrue(RadialRendererBoundsRegistry.TryApplySharedFailOpen(renderer, in coverage));
            RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
            var external = new Bounds(Vector3.right * 7f, Vector3.one * 2f);
            renderer.bounds = external;
            RadialRendererBoundsRegistry.RestoreForwardPhysicalBounds();
            RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
            Assert.AreEqual(external, renderer.bounds);
        }
    }
}
