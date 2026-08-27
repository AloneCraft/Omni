using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// cullingMatrixをゲーム/Scene/Observer相当の経路で標準化する
    /// 変更に対する回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class RadialStandardCullingRegressionTests
    {
        private readonly List<GameObject> m_CreatedObjects = new();
        private bool m_WarpEnabledSaved;
        private bool m_HasWarpEnabled;
        private bool m_UseCullingSaved;
        private bool m_DisableCullingSaved;
        private bool m_HasCullingDebug;

        /// <summary>
        /// 他のEditModeテストが残した静的フラグに依存せず、実際に非恒等Radial経路を検証します。
        /// 退避はNUnitのSetUp失敗時にもTearDownで安全に戻せるよう、各値より先に有効化します。
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            m_WarpEnabledSaved = RadialGlobalRenderSystem.WarpEnabled;
            m_HasWarpEnabled = true;
            m_UseCullingSaved = OmniCullingDebug.UseCulling;
            m_DisableCullingSaved = OmniCullingDebug.DisableCulling;
            m_HasCullingDebug = true;

            RadialGlobalRenderSystem.WarpEnabled = true;
            OmniCullingDebug.UseCulling = true;
            OmniCullingDebug.DisableCulling = false;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.SceneViewDriverProvider = null;
            RadialGlobalRenderSystem.SceneViewLogicalContextProvider = null;
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();

            if (m_HasCullingDebug)
            {
                OmniCullingDebug.UseCulling = m_UseCullingSaved;
                OmniCullingDebug.DisableCulling = m_DisableCullingSaved;
            }

            if (m_HasWarpEnabled)
            {
                RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabledSaved;
            }
        }

        [Test]
        public void GameCamera_UsesFiniteStandardCullingMatrix()
        {
            Camera gameCamera = CreateOwnerDriverAndCamera(
                out RadialCamera driver,
                fieldOfView: 60f,
                logicalNear: "1",
                linearRadius: 10f,
                autoRadialScale: false);
            ConfigureNonLinearProjection(driver);

            AssertApplyUsesUnityStandardCullingAndRestores(gameCamera);
        }
        /// <summary>
        /// Scene View相当のSelfCentered経路も、旧Owner用cullingMatrixを再利用せず
        /// 現在のnear/farと投影からUnity標準のカリング行列を構成することを確認します。
        /// </summary>
        [Test]
        public void SelfCenteredCamera_UsesFiniteStandardCullingMatrix()
        {
            Camera driverCamera = CreateOwnerDriverAndCamera(
                out RadialCamera driver,
                logicalNear: "1",
                linearRadius: 10f,
                autoRadialScale: false,
                name: "RadialStandardCullingRegressionTests_SelfCenteredDriver");
            ConfigureNonLinearProjection(driver);
            Camera selfCentered = CreateCameraObject(
                "RadialStandardCullingRegressionTests_SelfCenteredCamera");
            selfCentered.transform.SetPositionAndRotation(
                driverCamera.transform.position + new Vector3(35f, 5f, -20f),
                Quaternion.Euler(8f, -24f, 0f));
            RadialGlobalRenderSystem.SceneViewDriverProvider =
                _ => RadialWarpSource.SelfCentered(driver, applyShellCulling: false);
            RadialGlobalRenderSystem.SceneViewLogicalContextProvider =
                _ => SceneViewLogicalRenderContext.None;

            AssertApplyUsesUnityStandardCullingAndRestores(selfCentered);
        }
        [Test]
        public void ObserverCamera_UsesFiniteStandardCullingMatrix()
        {
            Camera observer = CreateObserverCamera(
                out RadialCamera driver,
                logicalNear: "1",
                linearRadius: 10f,
                autoRadialScale: false);
            ConfigureNonLinearProjection(driver);
            observer.transform.position += new Vector3(150f, -40f, 85f);
            observer.transform.rotation = Quaternion.Euler(12f, 37f, 0f);
            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.Observer(driver);
            RadialGlobalRenderSystem.SceneViewLogicalContextProvider =
                _ => SceneViewLogicalRenderContext.None;

            AssertApplyUsesUnityStandardCullingAndRestores(observer);
        }
        [Test]
        public void SceneViewLogicalContext_UsesStandardCullingAndCanTryGetCullingParameters()
        {
            Camera sceneLikeCamera = CreateOwnerDriverAndCamera(
                out RadialCamera driver,
                logicalNear: "1",
                linearRadius: 10f,
                autoRadialScale: false);
            ConfigureNonLinearProjection(driver);

            LogicalScalar.TryFromFloat(0f, out LogicalScalar pivotValue);
            var context = new SceneViewLogicalRenderContext(
                new LogicalPosition3(new LogicalVector3(pivotValue, pivotValue, pivotValue)),
                Vector3.zero,
                false);
            RadialGlobalRenderSystem.SceneViewLogicalContextProvider = _ => context;
            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.Owner(driver);

            AssertApplyUsesUnityStandardCullingAndRestores(sceneLikeCamera);
        }
        [Test]
        public void ProjectionOverride_IsRestoredPerCamera_WhenStateReturnsToSameCamera()
        {
            Camera cameraA = CreateOwnerDriverAndCamera(
                out RadialCamera driverA,
                logicalNear: "0.3",
                linearRadius: 0.05f,
                autoRadialScale: false);
            Camera cameraB = CreateOwnerDriverAndCamera(
                out RadialCamera driverB,
                logicalNear: "1",
                linearRadius: 0.3f,
                autoRadialScale: false);

            float aNearOriginal = cameraA.nearClipPlane;
            float aFarOriginal = cameraA.farClipPlane;
            Matrix4x4 aProjectionOriginal = cameraA.projectionMatrix;
            Matrix4x4 aCullingOriginal = cameraA.cullingMatrix;

            float bNearOriginal = cameraB.nearClipPlane;
            float bFarOriginal = cameraB.farClipPlane;
            Matrix4x4 bProjectionOriginal = cameraB.projectionMatrix;
            Matrix4x4 bCullingOriginal = cameraB.cullingMatrix;

            ConfigureNonLinearProjection(driverA);
            ConfigureNonLinearProjection(driverB);
            RadialGlobalRenderSystem.ApplyForCamera(cameraA);
            AssertUsesUnityStandardCullingAndSynchronizedProjection(cameraA);
            Matrix4x4 aProjectionBeforeB = cameraA.projectionMatrix;
            Matrix4x4 aCullingBeforeB = cameraA.cullingMatrix;
            float aNearBeforeB = cameraA.nearClipPlane;
            float aFarBeforeB = cameraA.farClipPlane;

            RadialGlobalRenderSystem.ApplyForCamera(cameraB);
            AssertUsesUnityStandardCullingAndSynchronizedProjection(cameraB);
            float bNearAfterApply = cameraB.nearClipPlane;
            float bFarAfterApply = cameraB.farClipPlane;
            Matrix4x4 bProjectionAfterApply = cameraB.projectionMatrix;
            Matrix4x4 bCullingAfterApply = cameraB.cullingMatrix;

            Assert.That(aProjectionBeforeB, Is.Not.EqualTo(aProjectionOriginal));
            Assert.That(bProjectionAfterApply, Is.Not.EqualTo(bProjectionOriginal));

            RadialGlobalRenderSystem.ApplyForCamera(cameraA);
            AssertUsesUnityStandardCullingAndSynchronizedProjection(cameraA);
            Assert.That(cameraA.nearClipPlane, Is.EqualTo(aNearBeforeB));
            Assert.That(cameraA.farClipPlane, Is.EqualTo(aFarBeforeB));
            Assert.That(MatricesAreApproximatelyEqual(cameraA.projectionMatrix, aProjectionBeforeB), Is.True);
            Assert.That(MatricesAreApproximatelyEqual(cameraA.cullingMatrix, aCullingBeforeB), Is.True);

            RadialGlobalRenderSystem.RestoreCameraOverrides(cameraA);
            Assert.That(cameraA.nearClipPlane, Is.EqualTo(aNearOriginal));
            Assert.That(cameraA.farClipPlane, Is.EqualTo(aFarOriginal));
            Assert.That(MatricesAreApproximatelyEqual(cameraA.projectionMatrix, aProjectionOriginal), Is.True);
            Assert.That(MatricesAreApproximatelyEqual(cameraA.cullingMatrix, aCullingOriginal), Is.True);

            Assert.That(cameraB.nearClipPlane, Is.EqualTo(bNearAfterApply));
            Assert.That(cameraB.farClipPlane, Is.EqualTo(bFarAfterApply));
            Assert.That(MatricesAreApproximatelyEqual(cameraB.projectionMatrix, bProjectionAfterApply), Is.True);
            Assert.That(MatricesAreApproximatelyEqual(cameraB.cullingMatrix, bCullingAfterApply), Is.True);

            RadialGlobalRenderSystem.RestoreCameraOverrides(cameraB);
            Assert.That(cameraB.nearClipPlane, Is.EqualTo(bNearOriginal));
            Assert.That(cameraB.farClipPlane, Is.EqualTo(bFarOriginal));
            Assert.That(MatricesAreApproximatelyEqual(cameraB.projectionMatrix, bProjectionOriginal), Is.True);
            Assert.That(MatricesAreApproximatelyEqual(cameraB.cullingMatrix, bCullingOriginal), Is.True);
        }

        [Test]
        public void A_to_B_to_A_ShouldKeepCameraA_Independent()
        {
            Camera cameraA = CreateOwnerDriverAndCamera(
                out RadialCamera driverA,
                logicalNear: "0.3",
                linearRadius: 0.05f,
                autoRadialScale: false,
                name: "CullingRegression_A");
            Camera cameraB = CreateOwnerDriverAndCamera(
                out RadialCamera driverB,
                logicalNear: "1",
                linearRadius: 0.5f,
                autoRadialScale: false,
                name: "CullingRegression_B");

            ConfigureNonLinearProjection(driverA);
            ConfigureNonLinearProjection(driverB);

            RadialGlobalRenderSystem.ApplyForCamera(cameraA);
            AssertUsesUnityStandardCullingAndSynchronizedProjection(cameraA);
            float aNearFirst = cameraA.nearClipPlane;
            float aFarFirst = cameraA.farClipPlane;
            Matrix4x4 aProjectionFirst = cameraA.projectionMatrix;
            Matrix4x4 aCullingFirst = cameraA.cullingMatrix;

            RadialGlobalRenderSystem.ApplyForCamera(cameraB);
            AssertUsesUnityStandardCullingAndSynchronizedProjection(cameraB);
            float bNearFirst = cameraB.nearClipPlane;
            float bFarFirst = cameraB.farClipPlane;
            Matrix4x4 bProjectionFirst = cameraB.projectionMatrix;
            Matrix4x4 bCullingFirst = cameraB.cullingMatrix;

            RadialGlobalRenderSystem.ApplyForCamera(cameraA);
            AssertUsesUnityStandardCullingAndSynchronizedProjection(cameraA);
            Assert.That(cameraA.nearClipPlane, Is.EqualTo(aNearFirst));
            Assert.That(cameraA.farClipPlane, Is.EqualTo(aFarFirst));
            Assert.That(MatricesAreApproximatelyEqual(cameraA.projectionMatrix, aProjectionFirst), Is.True);
            Assert.That(MatricesAreApproximatelyEqual(cameraA.cullingMatrix, aCullingFirst), Is.True);

            Assert.That(cameraB.nearClipPlane, Is.EqualTo(bNearFirst));
            Assert.That(cameraB.farClipPlane, Is.EqualTo(bFarFirst));
            Assert.That(MatricesAreApproximatelyEqual(cameraB.projectionMatrix, bProjectionFirst), Is.True);
            Assert.That(MatricesAreApproximatelyEqual(cameraB.cullingMatrix, bCullingFirst), Is.True);

            RadialGlobalRenderSystem.RestoreCameraOverrides(cameraA);
            RadialGlobalRenderSystem.RestoreCameraOverrides(cameraB);
        }

        /// <summary>
        /// 対数区間に入るnear clip設定へそろえ、投影上書きの同期・復元を必ず実行する状態を作ります。
        /// </summary>
        private static void ConfigureNonLinearProjection(RadialCamera driver)
        {
            driver.mode = RadialMode.SmoothLinearLog;
            driver.autoRadialScale = false;
            driver.octaveStep = 1f;
        }

        /// <summary>
        /// 実描画と同じ<see cref="RadialGlobalRenderSystem.ApplyForCamera"/>／Restoreの公開経路で、
        /// 標準cullingMatrix、near/farと投影の同期、TryGetCullingParameters、完全復元をまとめて検査します。
        /// </summary>
        private static void AssertApplyUsesUnityStandardCullingAndRestores(Camera camera)
        {
            float originalNear = camera.nearClipPlane;
            float originalFar = camera.farClipPlane;
            Matrix4x4 originalProjection = camera.projectionMatrix;
            Matrix4x4 originalCulling = camera.cullingMatrix;

            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(camera.nearClipPlane, Is.Not.EqualTo(originalNear),
                "この非線形near設定では投影・カリング双方を同じnear/farへ同期する必要があります。");
            Assert.That(MatricesAreApproximatelyEqual(camera.projectionMatrix, originalProjection), Is.False,
                "nearが変わったのにGPU投影行列が更新されていません。");
            AssertUsesUnityStandardCullingAndSynchronizedProjection(camera);

            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);

            Assert.That(camera.nearClipPlane, Is.EqualTo(originalNear));
            Assert.That(camera.farClipPlane, Is.EqualTo(originalFar));
            Assert.That(MatricesAreApproximatelyEqual(camera.projectionMatrix, originalProjection), Is.True);
            Assert.That(MatricesAreApproximatelyEqual(camera.cullingMatrix, originalCulling), Is.True);
        }

        /// <summary>
        /// 現在のCameraプロパティからUnityが作る標準行列と、適用後のcullingMatrix／投影が一致することを検査します。
        /// </summary>
        private static void AssertUsesUnityStandardCullingAndSynchronizedProjection(Camera camera)
        {
            Assert.That(float.IsFinite(camera.nearClipPlane), Is.True);
            Assert.That(float.IsFinite(camera.farClipPlane), Is.True);
            Assert.That(camera.nearClipPlane, Is.GreaterThan(0f));
            Assert.That(camera.farClipPlane, Is.GreaterThan(camera.nearClipPlane));

            Matrix4x4 expectedProjection = Matrix4x4.Perspective(
                camera.fieldOfView,
                camera.aspect,
                camera.nearClipPlane,
                camera.farClipPlane);
            Matrix4x4 expectedCulling = camera.projectionMatrix * camera.worldToCameraMatrix;
            Assert.That(MatricesAreApproximatelyEqual(camera.projectionMatrix, expectedProjection), Is.True,
                "near/farプロパティとGPU投影行列が同期していません。");
            Assert.That(MatricesAreApproximatelyEqual(camera.cullingMatrix, expectedCulling), Is.True,
                "Camera.cullingMatrixがUnity標準のprojection × worldToCameraと一致しません。");
            Assert.That(IsFinite(camera.cullingMatrix), Is.True);
            Assert.That(camera.TryGetCullingParameters(false, out _), Is.True,
                "同期済みnear/farと標準cullingMatrixでCullingParametersを取得できません。");
        }
        private Camera CreateObserverCamera(
            out RadialCamera driver,
            string logicalNear,
            float linearRadius,
            bool autoRadialScale)
        {
            Camera driverCamera = CreateOwnerDriverAndCamera(
                out driver,
                logicalNear: logicalNear,
                linearRadius: linearRadius,
                autoRadialScale: autoRadialScale,
                name: "RadialStandardCullingRegressionTests_ObserverDriver");
            Camera observer = CreateCameraObject("RadialStandardCullingRegressionTests_ObserverCamera");
            observer.transform.position = driverCamera.transform.position;
            observer.transform.rotation = driverCamera.transform.rotation;
            return observer;
        }

        private Camera CreateOwnerDriverAndCamera(
            out RadialCamera driver,
            float fieldOfView = 60f,
            string logicalNear = "0.03",
            float linearRadius = 10f,
            bool autoRadialScale = true,
            string name = "RadialStandardCullingRegressionTests_Owner")
        {
            var root = new GameObject(name);
            m_CreatedObjects.Add(root);

            Camera camera = root.AddComponent<Camera>();
            camera.fieldOfView = fieldOfView;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;

            driver = root.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = autoRadialScale;
            driver.linearRadius = linearRadius;
            driver.octaveStep = 1f;
            Assert.That(LogicalScalar.TryParse(logicalNear, out LogicalScalar parsed), Is.True);
            driver.nearClip = parsed;
            driver.farClip = RadialCamera.DefaultFarClip;
            return camera;
        }

        private Camera CreateCameraObject(string name)
        {
            var root = new GameObject(name);
            m_CreatedObjects.Add(root);
            return root.AddComponent<Camera>();
        }

        private static bool IsFinite(Matrix4x4 matrix)
        {
            for (int i = 0; i < 16; i++)
            {
                if (!float.IsFinite(matrix[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool MatricesAreApproximatelyEqual(Matrix4x4 a, Matrix4x4 b)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!Mathf.Approximately(a[row, column], b[row, column]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }
}
