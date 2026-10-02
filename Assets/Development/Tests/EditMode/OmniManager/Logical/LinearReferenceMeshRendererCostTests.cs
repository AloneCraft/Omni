using NUnit.Framework;
using Omni.Editor.Overlay;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// 比較表示の候補収集を速くするために置き換えた判定が、従来の判定と同じ結果を返すことを固定します。
    /// </summary>
    [TestFixture]
    public sealed class LinearReferenceMeshRendererCostTests
    {
        /// <summary>管理側のAABB視錐台判定は、UnityのTestPlanesAABBと全件一致します。</summary>
        [Test]
        public void TestFrustum_MatchesGeometryUtilityTestPlanesAABB()
        {
            var cameraObject = new GameObject("Cost test camera");
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new global::UnityEngine.Vector3(3.0f, 2.0f, -5.0f);
                camera.transform.rotation = UnityEngine.Quaternion.Euler(10.0f, 25.0f, 0.0f);
                camera.fieldOfView = 60.0f;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 500.0f;
                var planes = new Plane[6];
                GeometryUtility.CalculateFrustumPlanes(camera, planes);

                var random = new System.Random(12345);
                int inside = 0;
                for (int i = 0; i < 3000; i++)
                {
                    var center = new global::UnityEngine.Vector3(
                        (float)((random.NextDouble() * 400.0) - 200.0),
                        (float)((random.NextDouble() * 100.0) - 50.0),
                        (float)((random.NextDouble() * 600.0) - 100.0));
                    var size = new global::UnityEngine.Vector3(
                        (float)(random.NextDouble() * 20.0),
                        (float)(random.NextDouble() * 20.0),
                        (float)(random.NextDouble() * 20.0));
                    var bounds = new Bounds(center, size);
                    bool expected = GeometryUtility.TestPlanesAABB(planes, bounds);
                    inside += expected ? 1 : 0;
                    Assert.That(
                        LinearReferenceMeshRenderer.TestFrustumForTesting(camera, in bounds),
                        Is.EqualTo(expected),
                        $"bounds={bounds}");
                }

                Assert.That(inside, Is.GreaterThan(100).And.LessThan(2900), "fixture must cover both outcomes");
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
            }
        }

        /// <summary>floatで求めるワープ後境界は、従来のLogical TryProject経路と一致します。</summary>
        [TestCase(RadialMode.ThresholdLinearLog)]
        [TestCase(RadialMode.SmoothLinearLog)]
        public void TryGetWarpedBounds_FloatPathMatchesLogicalProjection(RadialMode mode)
        {
            var curve = new RadialSettings(mode, 10.0f, 10.0f);
            var warpCenter = new global::UnityEngine.Vector3(1.5f, 2.5f, -3.5f);
            var random = new System.Random(777);
            for (int i = 0; i < 500; i++)
            {
                double distance = System.Math.Pow(10.0, (random.NextDouble() * 4.0) - 1.0);
                var direction = new float3(
                    (float)(random.NextDouble() - 0.5),
                    (float)(random.NextDouble() - 0.5),
                    (float)(random.NextDouble() - 0.5));
                direction = math.normalize(direction);
                float3 offset = direction * (float)distance;
                var source = new Bounds(
                    warpCenter + new global::UnityEngine.Vector3(offset.x, offset.y, offset.z),
                    new global::UnityEngine.Vector3(2.0f, 3.0f, 4.0f));

                bool ok = LinearReferenceMeshRenderer.TryGetWarpedBoundsForTesting(
                    in source, warpCenter, in curve, out Bounds warped);

                float3 relative = new float3(
                    source.center.x - warpCenter.x,
                    source.center.y - warpCenter.y,
                    source.center.z - warpCenter.z);
                Assert.That(Omni.Logical.Vector3.TryFromFloat3(relative, out Omni.Logical.Vector3 logical), Is.True);
                Assert.That(curve.TryProject(logical, out float3 mapped, out float log2Scale), Is.True);
                float expectedDiameter = source.extents.magnitude * 2.0f * Mathf.Pow(2.0f, log2Scale);
                var expectedCenter = warpCenter + new global::UnityEngine.Vector3(mapped.x, mapped.y, mapped.z);

                Assert.That(ok, Is.True);
                Assert.That(
                    global::UnityEngine.Vector3.Distance(warped.center, expectedCenter),
                    Is.LessThanOrEqualTo(1e-3f * Mathf.Max(1.0f, expectedCenter.magnitude)),
                    $"center mismatch at distance {distance}");
                Assert.That(
                    warped.size.x,
                    Is.EqualTo(expectedDiameter).Within(1e-3f * Mathf.Max(1.0f, expectedDiameter)),
                    $"diameter mismatch at distance {distance}");
            }
        }

        /// <summary>安全な物理Boundsはキャッシュされても、Rendererの移動に追従します。</summary>
        [Test]
        public void TryGetSafePhysicalBounds_FollowsRendererMovementThroughTheCache()
        {
            GameObject owner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                Renderer renderer = owner.GetComponent<Renderer>();
                owner.transform.position = new global::UnityEngine.Vector3(10.0f, 0.0f, 0.0f);

                Assert.That(
                    LinearReferenceMeshRenderer.TryGetSafePhysicalBoundsForTesting(renderer, out Bounds first),
                    Is.True);
                Assert.That(
                    LinearReferenceMeshRenderer.TryGetSafePhysicalBoundsForTesting(renderer, out Bounds again),
                    Is.True);
                Assert.That(again.center, Is.EqualTo(first.center));
                Assert.That(first.center.x, Is.EqualTo(10.0f).Within(0.01f));

                owner.transform.position = new global::UnityEngine.Vector3(25.0f, 0.0f, 0.0f);
                Assert.That(
                    LinearReferenceMeshRenderer.TryGetSafePhysicalBoundsForTesting(renderer, out Bounds moved),
                    Is.True);
                Assert.That(moved.center.x, Is.EqualTo(25.0f).Within(0.01f));

                owner.transform.localScale = new global::UnityEngine.Vector3(4.0f, 1.0f, 1.0f);
                Assert.That(
                    LinearReferenceMeshRenderer.TryGetSafePhysicalBoundsForTesting(renderer, out Bounds scaled),
                    Is.True);
                Assert.That(scaled.size.x, Is.EqualTo(4.0f).Within(0.01f));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }
    }
}
