using NUnit.Framework;
using UnityEngine;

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
            Object.DestroyImmediate(renderer.gameObject);
            Object.DestroyImmediate(camera.gameObject);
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
