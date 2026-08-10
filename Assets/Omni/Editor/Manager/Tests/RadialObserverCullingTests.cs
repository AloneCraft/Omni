using System.Collections.Generic;
using NUnit.Framework;
using ScaleSpace;
using ScaleSpace.Render;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 基準カメラを描画カメラと別にしたObserver経路のカリング回帰テストです。
    /// 実行中の外部観察カメラは保守的なcullingMatrixを使い、Scene Viewの比較表示は
    /// RenderSystem側でfail-openへ切り替えられることを保証します。
    /// </summary>
    [TestFixture]
    public sealed class RadialObserverCullingTests
    {
        private readonly List<GameObject> m_CreatedObjects = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();
        }

        [Test]
        public void ObserverCullingMatrix_RetainsPointVisibleAfterRadialWarp()
        {
            Camera renderCamera = CreateCamera(Vector3.zero);
            RadialCamera driver = CreateDriver(new Vector3(0f, 0f, 100f));

            Assert.That(
                RadialObserverCulling.TryBuildCullingMatrix(
                    renderCamera, driver, out Matrix4x4 observerMatrix),
                Is.True);

            Plane[] standardPlanes = GeometryUtility.CalculateFrustumPlanes(renderCamera);
            Plane[] observerPlanes = GeometryUtility.CalculateFrustumPlanes(observerMatrix);

            Vector3 sourcePoint = new(80f, 0f, -10f);
            Vector3 mappedPoint = MapPoint(sourcePoint, driver, out RadialSettings settings);

            Assert.That(
                GeometryUtility.TestPlanesAABB(standardPlanes, new Bounds(sourcePoint, Vector3.zero)),
                Is.False,
                "変形前の点はScene Viewの通常視錘台外であること");
            Assert.That(
                GeometryUtility.TestPlanesAABB(observerPlanes, new Bounds(sourcePoint, Vector3.zero)),
                Is.True,
                "変形後に見える可能性がある点をObserver cullingが落としてはいけない");
            Assert.That(
                GeometryUtility.TestPlanesAABB(
                    standardPlanes, new Bounds(mappedPoint, Vector3.zero)),
                Is.True,
                $"Radial変形後の点はScene View内に入ること: {mappedPoint}");
            Assert.That(settings.TryMapDistance(1.0, out _), Is.True);
        }

        [Test]
        public void ObserverCullingMatrix_ContainsInverseMappedFrustumCorners()
        {
            Camera renderCamera = CreateCamera(new Vector3(4f, 2f, -3f));
            renderCamera.fieldOfView = 52f;
            renderCamera.nearClipPlane = 0.2f;
            renderCamera.farClipPlane = 250f;
            renderCamera.transform.rotation = Quaternion.Euler(17f, 28f, 0f);

            RadialCamera driver = CreateDriver(new Vector3(-80f, 25f, 120f));

            Assert.That(
                RadialObserverCulling.TryBuildCullingMatrix(
                    renderCamera, driver, out Matrix4x4 observerMatrix),
                Is.True);

            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(observerMatrix);
            RadialSettings settings = RadialSettings.FromDriver(driver);
            Vector3 warpCenter = driver.transform.position;

            foreach (Vector3 mappedCorner in GetFrustumCorners(renderCamera))
            {
                Vector3 relativeMapped = mappedCorner - warpCenter;
                double mappedDistance = relativeMapped.magnitude;
                Assert.That(
                    settings.TryUnmapDistance(mappedDistance, out double sourceDistance),
                    Is.True,
                    $"逆写像できない描画距離: {mappedDistance}");

                Vector3 sourceCorner = warpCenter + relativeMapped.normalized * (float)sourceDistance;
                Assert.That(
                    GeometryUtility.TestPlanesAABB(planes, new Bounds(sourceCorner, Vector3.zero)),
                    Is.True,
                    $"逆写像した視錘台頂点がObserver volume外: {sourceCorner}");
            }
        }

        [Test]
        public void ObserverCullingMatrix_UnionContainsUnwarpedFrustumCorners()
        {
            Camera renderCamera = CreateCamera(new Vector3(4f, 2f, -3f));
            renderCamera.fieldOfView = 52f;
            renderCamera.nearClipPlane = 0.2f;
            renderCamera.farClipPlane = 250f;
            renderCamera.transform.rotation = Quaternion.Euler(17f, 28f, 0f);

            RadialCamera driver = CreateDriver(new Vector3(-80f, 25f, 120f));

            Assert.That(
                RadialObserverCulling.TryBuildCullingMatrix(
                    renderCamera,
                    driver,
                    includeUnwarpedCullingVolume: true,
                    out Matrix4x4 unionMatrix),
                Is.True);

            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(unionMatrix);
            foreach (Vector3 unwarpedCorner in GetFrustumCorners(renderCamera))
            {
                Assert.That(
                    GeometryUtility.TestPlanesAABB(
                        planes,
                        new Bounds(unwarpedCorner, Vector3.zero)),
                    Is.True,
                    $"通常視錘台頂点が和集合Observer volume外: {unwarpedCorner}");
            }
        }

        [Test]
        public void ObserverCullingMatrix_ExtremeViewScaleRemainsFinite()
        {
            Camera renderCamera = CreateCamera(Vector3.zero);
            RadialCamera driver = CreateDriver(new Vector3(100f, 20f, 200f));
            driver.nearClipScale = 1.0e-20f;

            bool built = RadialObserverCulling.TryBuildCullingMatrix(
                renderCamera, driver, out Matrix4x4 observerMatrix);
            observerMatrix = built
                ? observerMatrix
                : RadialObserverCulling.BuildFailOpenCullingMatrix(renderCamera, driver);

            Assert.That(observerMatrix, Is.Not.EqualTo(default(Matrix4x4)));

            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    float value = observerMatrix[row, column];
                    Assert.That(
                        float.IsNaN(value) || float.IsInfinity(value),
                        Is.False,
                        $"cullingMatrix non-finite: [{row},{column}]={value}");
                }
            }
        }

        [Test]
        public void ObserverCullingMatrix_SmoothLinearLogWithLargeViewScaleRemainsFinite()
        {
            Camera renderCamera = CreateCamera(Vector3.zero);
            RadialCamera driver = CreateDriver(new Vector3(-100f, 30f, 150f));
            driver.mode = RadialMode.SmoothLinearLog;
            driver.nearClipScale = 1.0e-20f;

            bool built = RadialObserverCulling.TryBuildCullingMatrix(
                renderCamera, driver, out Matrix4x4 observerMatrix);
            observerMatrix = built
                ? observerMatrix
                : RadialObserverCulling.BuildFailOpenCullingMatrix(renderCamera, driver);

            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    float value = observerMatrix[row, column];
                    Assert.That(
                        float.IsNaN(value) || float.IsInfinity(value),
                        Is.False,
                        $"cullingMatrix non-finite: [{row},{column}]={value}");
                }
            }
        }

        [Test]
        public void ObserverCullingMatrix_OrthographicCameraUsesConservativeVolume()
        {
            Camera renderCamera = CreateCamera(new Vector3(3f, 4f, -5f));
            renderCamera.orthographic = true;
            renderCamera.orthographicSize = 80f;
            RadialCamera driver = CreateDriver(new Vector3(-40f, 15f, 90f));

            Assert.That(
                RadialObserverCulling.TryBuildCullingMatrix(
                    renderCamera, driver, out Matrix4x4 observerMatrix),
                Is.True);

            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    float value = observerMatrix[row, column];
                    Assert.That(
                        float.IsNaN(value) || float.IsInfinity(value),
                        Is.False,
                        $"cullingMatrixに非有限値: [{row},{column}]={value}");
                }
            }
        }

        [Test]
        public void WarpSource_ObserverUsesConservativeCullingOnly()
        {
            RadialCamera driver = CreateDriver(Vector3.zero);

            RadialWarpSource owner = RadialWarpSource.Owner(driver);
            RadialWarpSource selfCentered = RadialWarpSource.SelfCentered(driver, false);
            RadialWarpSource observer = RadialWarpSource.Observer(driver);
            RadialWarpSource sceneViewObserver = RadialWarpSource.Observer(
                driver,
                includeUnwarpedCullingVolume: true);

            Assert.That(owner.ApplyCullingMatrixOverride, Is.True);
            Assert.That(owner.ApplyConservativeObserverCulling, Is.False);
            Assert.That(selfCentered.ApplyCullingMatrixOverride, Is.True);
            Assert.That(selfCentered.ApplyConservativeObserverCulling, Is.False);
            Assert.That(observer.ApplyCullingMatrixOverride, Is.False);
            Assert.That(observer.ApplyConservativeObserverCulling, Is.True);
            Assert.That(observer.IncludeUnwarpedCullingVolume, Is.False);
            Assert.That(observer.ApplyShellCulling, Is.False);
            Assert.That(sceneViewObserver.ApplyConservativeObserverCulling, Is.True);
            Assert.That(sceneViewObserver.IncludeUnwarpedCullingVolume, Is.True);
            Assert.That(sceneViewObserver.ApplyShellCulling, Is.False);
        }

        private Camera CreateCamera(Vector3 position)
        {
            GameObject gameObject = new("Observer Culling Test Camera");
            m_CreatedObjects.Add(gameObject);
            Camera camera = gameObject.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 300f;
            camera.transform.position = position;
            return camera;
        }

        private RadialCamera CreateDriver(Vector3 position)
        {
            GameObject gameObject = new("Observer Culling Test Driver");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = position;
            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = false;
            driver.octaveStep = 1f;
            driver.linearRadius = 1f;
            driver.viewScaleMode = ViewScaleMode.Manual;
            driver.nearClipScale = 1f;
            return driver;
        }

        private static Vector3 MapPoint(
            Vector3 sourcePoint, RadialCamera driver, out RadialSettings settings)
        {
            settings = RadialSettings.FromDriver(driver);
            Vector3 relative = sourcePoint - driver.transform.position;
            Assert.That(
                settings.TryMap(
                    new Unity.Mathematics.double3(relative.x, relative.y, relative.z),
                    out Unity.Mathematics.double3 mapped),
                Is.True);
            return driver.transform.position + new Vector3(
                (float)mapped.x, (float)mapped.y, (float)mapped.z);
        }

        private static IEnumerable<Vector3> GetFrustumCorners(Camera camera)
        {
            float[] depths = { camera.nearClipPlane, camera.farClipPlane };
            for (int depthIndex = 0; depthIndex < depths.Length; depthIndex++)
            {
                float depth = depths[depthIndex];
                yield return camera.ViewportToWorldPoint(new Vector3(0f, 0f, depth));
                yield return camera.ViewportToWorldPoint(new Vector3(1f, 0f, depth));
                yield return camera.ViewportToWorldPoint(new Vector3(1f, 1f, depth));
                yield return camera.ViewportToWorldPoint(new Vector3(0f, 1f, depth));
            }
        }
    }
}
