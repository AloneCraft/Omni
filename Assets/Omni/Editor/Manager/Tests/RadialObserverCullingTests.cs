using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 基準カメラを描画カメラと別にしたObserver向け旧cullingMatrix構築の数学回帰テストです。
    /// ここで扱う行列は診断・互換用の純粋関数であり、実行時のRenderSystemは全Cameraを
    /// 保守BoundsとUnity標準cullingMatrixへ統一します。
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

            Matrix4x4 observerMatrix = BuildConservativeCullingMatrix(renderCamera, driver);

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
            Assert.That(
                settings.TryMapDistance(Omni.Logical.Scalar.One, out _),
                Is.True);
        }

        /// <summary>
        /// ワープ中心（driverの位置＝ボリュームの幾何学的中心）自身は、どんな設定でも
        /// 必ずカリングボリューム内に無ければならないという最小不変条件です。
        /// </summary>
        /// <remarks>
        /// Unityのカメラ空間はOpenGL規約で「前方が-Z」ですが、view行列を
        /// <c>Matrix4x4.TRS(...).inverse</c>で組むと「前方が+Z」のままになります
        /// （回転の逆は転置なだけでZ軸の向きは反転しないため）。この反転を挟まずに
        /// <c>Matrix4x4.Ortho</c>（-Z前方を前提）と組み合わせると、生成されるボリュームが
        /// <c>center - 2*extent*forward</c>付近へまるごとずれ、driver自身も含めてほぼ全てが
        /// カリングされます。これは実際に Scene View で Shading 表示が全消えする回帰として
        /// 顕在化しました。<c>ObserverCullingMatrix_ContainsInverseMappedFrustumCorners</c>等の
        /// 既存テストは、たまたま driver からある程度離れた点だけを検証していたため、
        /// このシフトを検出できていませんでした。
        /// </remarks>
        [Test]
        public void ObserverCullingMatrix_ContainsWarpCenterItself()
        {
            Camera renderCamera = CreateCamera(new Vector3(4f, 2f, -3f));
            renderCamera.transform.rotation = Quaternion.Euler(17f, 28f, 0f);
            RadialCamera driver = CreateDriver(new Vector3(-80f, 25f, 120f));
            driver.octaveStep = 32f;

            Assert.That(
                RadialObserverCulling.TryBuildCullingMatrix(
                    renderCamera, driver, includeUnwarpedCullingVolume: true,
                    out Matrix4x4 observerMatrix),
                Is.True,
                $"Observer行列の構築に失敗: {observerMatrix}");

            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(observerMatrix);
            Assert.That(
                GeometryUtility.TestPlanesAABB(
                    planes, new Bounds(driver.transform.position, Vector3.zero)),
                Is.True,
                "ワープ中心自身がカリングボリューム外になっている（view行列のZ反転漏れ）。");

            // fail-open行列も同じBuildBoxCullingMatrixを経由するので併せて検証する。
            Plane[] failOpenPlanes = GeometryUtility.CalculateFrustumPlanes(
                RadialObserverCulling.BuildFailOpenCullingMatrix(renderCamera, driver));
            Assert.That(
                GeometryUtility.TestPlanesAABB(
                    failOpenPlanes, new Bounds(driver.transform.position, Vector3.zero)),
                Is.True,
                "fail-open行列でもワープ中心が落ちている。");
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
            // S=1のままfar隅を逆写像すると約10^150となり、テスト側のVector3変換で
            // Infinityになります。Observer行列はfloat空間なので、同じ対数カーブを
            // 保ちながら逆写像点がfloatで表現可能なSを使います。
            driver.octaveStep = 32f;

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
                float mappedDistance = relativeMapped.magnitude;
                Assert.That(
                    settings.TryUnmapDistance(
                        mappedDistance,out Omni.Logical.Scalar sourceDistance),
                    Is.True,
                    $"逆写像できない描画距離: {mappedDistance}");
                Assert.That(sourceDistance.TryToFloat(out float sourceDistanceFloat),Is.True);

                Vector3 sourceCorner =
                    warpCenter+relativeMapped.normalized*sourceDistanceFloat;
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

            Matrix4x4 unionMatrix = BuildConservativeCullingMatrix(
                renderCamera, driver, includeUnwarpedCullingVolume: true);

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
            // Camera.nearClipPlane = 1（CreateDriver）なので nearClip がそのまま 1/M です。
            driver.nearClip = Logical("1e-20");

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
            // Camera.nearClipPlane = 1（CreateDriver）なので nearClip がそのまま 1/M です。
            driver.nearClip = Logical("1e-20");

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

            Matrix4x4 observerMatrix = BuildConservativeCullingMatrix(renderCamera, driver);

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

        /// <summary>
        /// 旧設定値はAsset・診断互換のため保持しますが、実描画入口がこれらをCamera.cullingMatrixへ
        /// 適用しないことはRadialStandardCullingRegressionTestsで別途検査します。
        /// </summary>
        [Test]
        public void WarpSource_PreservesLegacyCullingPreferencesForCompatibility()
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
            // View Scale (M) は Camera.nearClipPlane / RadialCamera.nearClip なので、
            // Mを指定したいテストのために Camera を付けて Near Clip を 1 に固定します。
            // こうしておくと nearClip がそのまま 1/M になります。
            Camera camera = gameObject.AddComponent<Camera>();
            camera.nearClipPlane = 1f;

            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = false;
            driver.octaveStep = 1f;
            driver.linearRadius = 1f;
            driver.nearClip = Omni.Logical.Scalar.One;
            return driver;
        }

        /// <summary>
        /// 逆写像不能時も、実行時と同じfail-open行列で可視性を検証します。
        /// </summary>
        private static Matrix4x4 BuildConservativeCullingMatrix(
            Camera renderCamera,
            RadialCamera driver,
            bool includeUnwarpedCullingVolume = false)
        {
            return RadialObserverCulling.TryBuildCullingMatrix(
                renderCamera,
                driver,
                includeUnwarpedCullingVolume,
                out Matrix4x4 cullingMatrix)
                ? cullingMatrix
                : RadialObserverCulling.BuildFailOpenCullingMatrix(renderCamera, driver);
        }

        private static Vector3 MapPoint(
            Vector3 sourcePoint, RadialCamera driver, out RadialSettings settings)
        {
            settings = RadialSettings.FromDriver(driver);
            Vector3 relative = sourcePoint - driver.transform.position;
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(relative.x,relative.y,relative.z),
                    out Omni.Logical.Vector3 logicalRelative),
                Is.True);
            Assert.That(
                settings.TryMap(logicalRelative,out float3 mapped),
                Is.True);
            return driver.transform.position + new Vector3(
                mapped.x,mapped.y,mapped.z);
        }

        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(
                Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar value),
                Is.True);
            return value;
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
