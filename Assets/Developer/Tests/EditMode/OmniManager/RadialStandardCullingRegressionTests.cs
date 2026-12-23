using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Diagnostics;
using UnityEngine;
using UnityEngine.TestTools;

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
        private System.Func<Camera, RadialWarpSource> m_DriverProvider;
        private System.Func<Camera, Omni.Logical.SceneViewRenderContext> m_ContextProvider;
        private System.Func<Camera, float> m_AdditionalProjectionFarRequirementProvider;

        /// <summary>
        /// 他のEditModeテストが残した静的フラグに依存せず、実際に非恒等Radial経路を検証します。
        /// 退避はNUnitのSetUp失敗時にもTearDownで安全に戻せるよう、各値より先に有効化します。
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            m_DriverProvider = RadialGlobalRenderSystem.SceneViewDriverProvider;
            m_ContextProvider = RadialGlobalRenderSystem.SceneViewContextProvider;
            m_AdditionalProjectionFarRequirementProvider =
                RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider;
            m_WarpEnabledSaved = RadialGlobalRenderSystem.WarpEnabled;
            m_HasWarpEnabled = true;
            m_UseCullingSaved = Omni.Logical.OmniCullingDebug.UseCulling;
            m_DisableCullingSaved = Omni.Logical.OmniCullingDebug.DisableCulling;
            m_HasCullingDebug = true;

            RadialGlobalRenderSystem.WarpEnabled = true;
            Omni.Logical.OmniCullingDebug.UseCulling = true;
            Omni.Logical.OmniCullingDebug.DisableCulling = false;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.SceneViewDriverProvider = m_DriverProvider;
            RadialGlobalRenderSystem.SceneViewContextProvider = m_ContextProvider;
            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider =
                m_AdditionalProjectionFarRequirementProvider;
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
                Omni.Logical.OmniCullingDebug.UseCulling = m_UseCullingSaved;
                Omni.Logical.OmniCullingDebug.DisableCulling = m_DisableCullingSaved;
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
                logicalNear: "1");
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
                name: "RadialStandardCullingRegressionTests_SelfCenteredDriver");
            ConfigureNonLinearProjection(driver);
            Camera selfCentered = CreateCameraObject(
                "RadialStandardCullingRegressionTests_SelfCenteredCamera");
            selfCentered.transform.SetPositionAndRotation(
                driverCamera.transform.position + new Vector3(35f, 5f, -20f),
                Quaternion.Euler(8f, -24f, 0f));
            RadialGlobalRenderSystem.SceneViewDriverProvider =
                _ => RadialWarpSource.SelfCentered(driver, applyShellCulling: false);
            RadialGlobalRenderSystem.SceneViewContextProvider =
                _ => Omni.Logical.SceneViewRenderContext.None;

            AssertApplyUsesUnityStandardCullingAndRestores(selfCentered, physicalCameraPreserved: false);
        }

        [Test]
        public void ExternalGlobalPacketTarget_DoesNotEnableBrgCameraRelativeInstanceData()
        {
            Camera camera = CreateOwnerDriverAndCamera(
                out RadialCamera driver,
                logicalNear: "1",
                name: "ExternalGlobalPacketTarget_Camera");
            ConfigureNonLinearProjection(driver);
            System.Func<bool> previous =
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider;
            System.IDisposable globalTarget = null;
            System.IDisposable cameraRelativeTarget = null;
            try
            {
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider =
                    () => false;
                globalTarget = RadialGlobalRenderSystem
                    .RegisterAdditionalSharedCameraPacketTargetProvider(() =>
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .GlobalShaderPacket |
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .SceneViewViewportContent);

                RadialGlobalRenderSystem.ApplyForCamera(camera);
                Assert.That(RadialGlobalRenderSystem.LastSharedCameraPacket.Enabled,
                    Is.True);
                Assert.That(
                    RadialGlobalRenderSystem.LastSharedCameraPacket
                        .UsesCameraRelativeInstanceData,
                    Is.False,
                    "Entities Graphicsのplain global参加をBRG resident upload扱いしてはいけません。");

                cameraRelativeTarget = RadialGlobalRenderSystem
                    .RegisterAdditionalSharedCameraPacketTargetProvider(() =>
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .GlobalShaderPacket |
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .CameraRelativeInstanceData);
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                Assert.That(
                    RadialGlobalRenderSystem.LastSharedCameraPacket
                        .UsesCameraRelativeInstanceData,
                    Is.True,
                    "Scene BRG要件がある場合だけcamera-relative instance dataを有効にします。");
            }
            finally
            {
                cameraRelativeTarget?.Dispose();
                globalTarget?.Dispose();
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider = previous;
                RadialGlobalRenderSystem.MarkDirty();
            }
        }
        [Test]
        public void ObserverCamera_UsesFiniteStandardCullingMatrix()
        {
            Camera observer = CreateObserverCamera(
                out RadialCamera driver,
                logicalNear: "1");
            ConfigureNonLinearProjection(driver);
            observer.transform.position += new Vector3(150f, -40f, 85f);
            observer.transform.rotation = Quaternion.Euler(12f, 37f, 0f);
            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.Observer(driver);
            RadialGlobalRenderSystem.SceneViewContextProvider =
                _ => Omni.Logical.SceneViewRenderContext.None;

            AssertApplyUsesUnityStandardCullingAndRestores(observer, physicalCameraPreserved: false);
        }
        [Test]
        public void SceneViewContext_UsesStandardCullingAndCanTryGetCullingParameters()
        {
            Camera sceneLikeCamera = CreateOwnerDriverAndCamera(
                out RadialCamera driver,
                logicalNear: "1");
            ConfigureNonLinearProjection(driver);

            Omni.Logical.Scalar.TryFromFloat(0f, out Omni.Logical.Scalar pivotValue);
            var context = new Omni.Logical.SceneViewRenderContext(
                new Omni.Logical.Position3(new Omni.Logical.Vector3(pivotValue, pivotValue, pivotValue)),
                Vector3.zero,
                false);
            RadialGlobalRenderSystem.SceneViewContextProvider = _ => context;
            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.Owner(driver);

            AssertApplyUsesUnityStandardCullingAndRestores(sceneLikeCamera);
        }
        [Test]
        public void ProjectionOverride_IsRestoredPerCamera_WhenStateReturnsToSameCamera()
        {
            Camera cameraA = CreateOwnerDriverAndCamera(
                out RadialCamera driverA,
                logicalNear: "0.3");
            Camera cameraB = CreateOwnerDriverAndCamera(
                out RadialCamera driverB,
                logicalNear: "1");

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
            AssertSafeRenderNearWasResolved(cameraA, aNearOriginal);
            AssertUsesUnityStandardCullingAndSynchronizedProjection(cameraA);
            Matrix4x4 aProjectionBeforeB = cameraA.projectionMatrix;
            Matrix4x4 aCullingBeforeB = cameraA.cullingMatrix;
            float aNearBeforeB = cameraA.nearClipPlane;
            float aFarBeforeB = cameraA.farClipPlane;

            RadialGlobalRenderSystem.ApplyForCamera(cameraB);
            AssertSafeRenderNearWasResolved(cameraB, bNearOriginal);
            AssertUsesUnityStandardCullingAndSynchronizedProjection(cameraB);
            float bNearAfterApply = cameraB.nearClipPlane;
            float bFarAfterApply = cameraB.farClipPlane;
            Matrix4x4 bProjectionAfterApply = cameraB.projectionMatrix;
            Matrix4x4 bCullingAfterApply = cameraB.cullingMatrix;

            // 物理カメラの投影は適用中も元のまま。Camera別の写像後nearは記録（OmniNearClip）で分離される。
            Assert.That(MatricesAreApproximatelyEqual(aProjectionBeforeB, aProjectionOriginal), Is.True);
            Assert.That(MatricesAreApproximatelyEqual(bProjectionAfterApply, bProjectionOriginal), Is.True);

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
                name: "CullingRegression_A");
            Camera cameraB = CreateOwnerDriverAndCamera(
                out RadialCamera driverB,
                logicalNear: "1",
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

        [Test]
        public void ParticleSimulationSpaceChange_ReclassifiesDynamicCandidateWithoutFullTargetRefresh()
        {
            Camera camera = CreateOwnerDriverAndCamera(
                out RadialCamera driver,
                logicalNear: "1",
                name: "RadialDynamicParticleClassificationCamera");
            ConfigureNonLinearProjection(driver);
            var particleObject = new GameObject("RadialDynamicParticleClassification");
            m_CreatedObjects.Add(particleObject);
            ParticleSystem particle = particleObject.AddComponent<ParticleSystem>();
            ParticleSystemRenderer renderer = particle.GetComponent<ParticleSystemRenderer>();
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null);
            var material = new Material(shader);
            try
            {
                renderer.sharedMaterial = material;
                ParticleSystem.MainModule main = particle.main;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                LogAssert.Expect(
                    LogType.Warning,
                    new Regex(@"\[Omni\].*world-space Renderer", RegexOptions.CultureInvariant));
                RadialGlobalRenderSystem.MarkDirty();
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                Assert.That(RadialGlobalRenderSystem.IsDedicatedWorldSpaceFallback(renderer), Is.True);

                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                Assert.That(RadialGlobalRenderSystem.IsDedicatedWorldSpaceFallback(renderer), Is.False,
                    "World→Local変更は全Renderer再収集なしで小集合から除去する必要があります。");

                main.simulationSpace = ParticleSystemSimulationSpace.World;
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                Assert.That(RadialGlobalRenderSystem.IsDedicatedWorldSpaceFallback(renderer), Is.True,
                    "Local→World変更も次Cameraで専用fallbackへ戻す必要があります。");
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }

        /// <summary>
        /// 対数区間に入るnear clip設定へそろえ、投影上書きの同期・復元を必ず実行する状態を作ります。
        /// </summary>
        private static void ConfigureNonLinearProjection(RadialCamera driver)
        {
        }

        /// <summary>
        /// 実描画と同じ<see cref="RadialGlobalRenderSystem.ApplyForCamera"/>／Restoreの公開経路で、
        /// 標準cullingMatrix、near/farと投影の同期、TryGetCullingParameters、完全復元をまとめて検査します。
        /// </summary>
        /// <param name="physicalCameraPreserved">
        /// ワープ中心とカメラ位置が一致する経路（Owner）はsplit projectionを使い、物理カメラのnear/投影を保つ。
        /// 一致しない経路（観察カメラ、自己中心）は従来どおり写像後のnear/投影をCameraへ同期する。
        /// </param>
        private static void AssertApplyUsesUnityStandardCullingAndRestores(
            Camera camera, bool physicalCameraPreserved = true)
        {
            float originalNear = camera.nearClipPlane;
            float originalFar = camera.farClipPlane;
            Matrix4x4 originalProjection = camera.projectionMatrix;
            Matrix4x4 originalCulling = camera.cullingMatrix;

            RadialGlobalRenderSystem.ApplyForCamera(camera);

            // URPでは物理カメラのnear/far/投影をUnity標準のカリングと影へそのまま渡し、写像後の深度は
            // split projection（共有camera packet）でGPUへ渡す（5e8f0f629）。そのためCameraのnear・投影行列は
            // 適用中も元のままで、写像後の安全nearは記録（OmniNearClip）に残る。
            if (physicalCameraPreserved)
            {
                Assert.That(camera.nearClipPlane, Is.EqualTo(originalNear),
                    "物理カメラのnearはUnity標準の影・カリングのため適用中も保つ必要があります。");
                Assert.That(camera.farClipPlane, Is.EqualTo(originalFar));
                Assert.That(MatricesAreApproximatelyEqual(camera.projectionMatrix, originalProjection), Is.True,
                    "物理カメラの投影行列は適用中も元のまま保つ必要があります。");
                AssertSafeRenderNearWasResolved(camera, originalNear);
            }
            else
            {
                Assert.That(camera.nearClipPlane, Is.Not.EqualTo(originalNear),
                    "ワープ中心とカメラ位置が異なる経路では、投影・カリング双方を同じnear/farへ同期する必要があります。");
                Assert.That(MatricesAreApproximatelyEqual(camera.projectionMatrix, originalProjection), Is.False,
                    "nearが変わったのにGPU投影行列が更新されていません。");
            }
            AssertUsesUnityStandardCullingAndSynchronizedProjection(camera);

            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);

            Assert.That(camera.nearClipPlane, Is.EqualTo(originalNear));
            Assert.That(camera.farClipPlane, Is.EqualTo(originalFar));
            Assert.That(MatricesAreApproximatelyEqual(camera.projectionMatrix, originalProjection), Is.True);
            Assert.That(MatricesAreApproximatelyEqual(camera.cullingMatrix, originalCulling), Is.True);
        }

        /// <summary>
        /// 論理Nearから安全な描画空間nearを解決でき、Cameraのnearとは異なる値が記録されていることを検査します。
        /// split projectionでは、この値がGPUへ渡す写像後の深度の元になります。
        /// </summary>
        private static float AssertSafeRenderNearWasResolved(Camera camera, float cameraNear)
        {
            Assert.That(
                Omni.Logical.OmniCullingDebug.TryGetPendingNearClip(
                    camera, out Omni.Logical.OmniNearClip nearClip),
                Is.True, "適用した論理Nearの解決結果が記録されていません。");
            Assert.That(nearClip.Resolved, Is.True);
            Assert.That(float.IsFinite(nearClip.RenderNear) && nearClip.RenderNear > 0f, Is.True);
            Assert.That(nearClip.RenderNear, Is.Not.EqualTo(cameraNear),
                "この非線形near設定では、写像後の安全nearがCameraのnearと異なる必要があります。");
            return nearClip.RenderNear;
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
            // 方向光の影のために Camera の Far だけを戻す経路でも、カリングは元の距離を使う。
            float cullingFar = RadialCameraProjectionOverrides.GetCullingFar(camera);
            Matrix4x4 expectedCulling = Matrix4x4.Perspective(
                camera.fieldOfView, camera.aspect, camera.nearClipPlane, cullingFar) * camera.worldToCameraMatrix;
            Assert.That(MatricesAreApproximatelyEqual(camera.projectionMatrix, expectedProjection), Is.True,
                "near/farプロパティとGPU投影行列が同期していません。");
            Assert.That(MatricesAreApproximatelyEqual(camera.cullingMatrix, expectedCulling), Is.True,
                "Camera.cullingMatrix がカリング距離で作った標準透視投影 × worldToCamera と一致しません。");
            Assert.That(IsFinite(camera.cullingMatrix), Is.True);
            Assert.That(camera.TryGetCullingParameters(false, out _), Is.True,
                "同期済みnear/farと標準cullingMatrixでCullingParametersを取得できません。");
        }

        [Test]
        public void DriverlessIdentity_AdditionalSceneViewRequirementExtendsFarWithoutRendererBounds()
        {
            Camera camera = CreateCameraObject(
                "Identity_AdditionalProjectionFar_StandardCamera");
            camera.cameraType = CameraType.SceneView;
            camera.nearClipPlane = 1.0f;
            camera.farClipPlane = 10000.0f;

            RadialGlobalRenderSystem.SceneViewDriverProvider =
                _ => RadialWarpSource.None;
            RadialGlobalRenderSystem.SceneViewContextProvider =
                _ => Omni.Logical.SceneViewRenderContext.None;
            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider =
                candidate => candidate == camera ? 20000.0f : 0.0f;
            Omni.Logical.OmniCullingDebug.DisableCulling = false;

            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(
                camera.farClipPlane,
                Is.EqualTo(20000.0f).Within(0.01f),
                "Renderer boundsが0件でも、Editor補助描画自身のfar要件を共通Camera投影へ反映する必要があります。");
            Assert.That(
                Omni.Logical.OmniCullingDebug.TryGetPendingProjectionClip(
                    camera,
                    out Omni.Logical.OmniProjectionClip projectionClip),
                Is.True);
            Assert.That(projectionClip.NeededFar, Is.EqualTo(20000.0f).Within(0.01f));
            Assert.That(projectionClip.Overridden, Is.True);
        }

        [TestCase(5.408898f, 259.35961f, 6.431941f)]
        [TestCase(25.0f, 313.0f, 0.0f)]
        public void DriverlessIdentity_HugeSceneView_CullingRemainsValidDuringFarOverride(
            float pitch, float yaw, float roll)
        {
            Camera camera = CreateCameraObject("HugeSceneView_CullingRegression");
            camera.cameraType = CameraType.SceneView;
            camera.transform.SetPositionAndRotation(
                new Vector3(130000000f, -4440000f, 42400000f),
                Quaternion.Euler(pitch, yaw, roll));
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 10000f;
            camera.ResetProjectionMatrix();
            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.None;
            RadialGlobalRenderSystem.SceneViewContextProvider = _ => Omni.Logical.SceneViewRenderContext.None;
            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider =
                candidate => candidate == camera ? 1000000f : 0f;

            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(camera.nearClipPlane, Is.EqualTo(0.01f));
            Assert.That(camera.farClipPlane, Is.EqualTo(1000000f));
            Assert.That(camera.TryGetCullingParameters(false, out var parameters), Is.True);
            for (int i = 0; i < parameters.cullingPlaneCount; i++)
            {
                Plane plane = parameters.GetCullingPlane(i);
                Assert.That(float.IsFinite(plane.distance), Is.True);
                Assert.That(float.IsFinite(plane.normal.sqrMagnitude), Is.True);
            }
            LogAssert.NoUnexpectedReceived();

            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            Assert.That(camera.nearClipPlane, Is.EqualTo(0.01f));
            Assert.That(camera.farClipPlane, Is.EqualTo(10000f));
            LogAssert.NoUnexpectedReceived();
        }

        private Camera CreateObserverCamera(
            out RadialCamera driver,
            string logicalNear)
        {
            Camera driverCamera = CreateOwnerDriverAndCamera(
                out driver,
                logicalNear: logicalNear,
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
            Assert.That(Omni.Logical.Scalar.TryParse(logicalNear, out Omni.Logical.Scalar parsed), Is.True);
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

        private static bool IsFinite(Matrix4x4 matrix) => Omni.Editor.Manager.Tests.LogicalTestValues.IsFinite(matrix);

        private static bool MatricesAreApproximatelyEqual(Matrix4x4 a, Matrix4x4 b) => Omni.Editor.Manager.Tests.LogicalTestValues.MatricesAreApproximatelyEqual(a, b);
    }
    /// <summary>ordinary Unity Transform共有packet fast-pathの分類・hot-path・復元回帰です。</summary>
    [TestFixture]
    public sealed class RadialSharedUnityTransformFastPathTests
    {
        private readonly List<GameObject> m_Objects = new();
        private readonly List<Object> m_Assets = new();
        private bool m_OriginalWarpEnabled;
        private bool m_PreciseBasisResidentCacheEnabled;

        [SetUp]
        public void SetUp()
        {
            m_OriginalWarpEnabled = RadialGlobalRenderSystem.WarpEnabled;
            m_PreciseBasisResidentCacheEnabled =
                RadialGlobalRenderSystem.PreciseBasisResidentCacheEnabledForDebug;
            RadialGlobalRenderSystem.SetPreciseBasisResidentCacheEnabledForDebug(true);
            RadialGlobalRenderSystem.WarpEnabled = true;
            RadialGlobalRenderSystem.ClearAll();
            RadialRendererBoundsRegistry.RestoreAll();
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.ClearAll();
            RadialRendererBoundsRegistry.RestoreAll();
            for (int i = m_Objects.Count - 1; i >= 0; i--)
            {
                if (m_Objects[i] != null)
                {
                    Object.DestroyImmediate(m_Objects[i]);
                }
            }
            for (int i = m_Assets.Count - 1; i >= 0; i--)
            {
                if (m_Assets[i] != null)
                {
                    Object.DestroyImmediate(m_Assets[i]);
                }
            }
            m_Objects.Clear();
            m_Assets.Clear();
            RadialGlobalRenderSystem.WarpEnabled = m_OriginalWarpEnabled;
            RadialGlobalRenderSystem.SetPreciseBasisResidentCacheEnabledForDebug(
                m_PreciseBasisResidentCacheEnabled);
        }

        [Test]
        public void Classification_OpaqueNonUniformUsesFastPath_TransparentUsesTransientSharedPath()
        {
            Mesh mesh = CreateMesh();
            Material opaque = CreateRadialMaterial();
            MeshRenderer ordinary = CreateMeshRenderer("Fast_Opaque", mesh, opaque);
            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformCandidate(ordinary), Is.True);
            RadialGlobalRenderSystem.WarpEnabled = false;
            Assert.That(
                RadialGlobalRenderSystem.IsFastUnityTransformCandidate(ordinary),
                Is.True,
                "Warpの実行状態でordinary Rendererの構造的fast適格性を変えてはいけません。");
            RadialGlobalRenderSystem.WarpEnabled = true;

            Material transparent = CreateRadialMaterial();
            transparent.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            MeshRenderer transparentRenderer =
                CreateMeshRenderer("Fallback_Transparent", mesh, transparent);
            Assert.That(
                RadialGlobalRenderSystem.IsFastUnityTransformCandidate(transparentRenderer),
                Is.False, "透明物はopaque/indexed fast集合へ入れてはいけません。");
            Assert.That(
                RadialGlobalRenderSystem.IsSharedUnityTransformCandidate(transparentRenderer),
                Is.True, "transparent ordinary MeshはCamera別mapped Bounds経路へ入る必要があります。");

            MeshRenderer nonUniform = CreateMeshRenderer("Fast_NonUniform", mesh, opaque);
            nonUniform.transform.localScale = new Vector3(1f, 2f, 1f);
            Assert.That(
                RadialGlobalRenderSystem.IsFastUnityTransformCandidate(nonUniform), Is.True,
                "world Bounds overrideは非一様scale/shearでもopaque fast-pathを維持する必要があります。");
            Assert.That(
                RadialGlobalRenderSystem.IsSharedUnityTransformCandidate(nonUniform), Is.True,
                "非一様scale/shearもshared camera packetを利用できる必要があります。");

            MeshRenderer logical = CreateMeshRenderer("Fallback_Logical", mesh, opaque);
            logical.gameObject.AddComponent<Omni.Logical.Transform>();
            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformCandidate(logical), Is.False);

            MeshRenderer rigid = CreateMeshRenderer("Fallback_Rigid", mesh, opaque);
            RadialGlobalRenderSystem.SetRigidAnchorWarp(rigid, true);
            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformCandidate(rigid), Is.False);

            var skinnedObject = new GameObject("Fallback_Skinned");
            m_Objects.Add(skinnedObject);
            SkinnedMeshRenderer skinned = skinnedObject.AddComponent<SkinnedMeshRenderer>();
            skinned.sharedMesh = mesh;
            skinned.sharedMaterial = opaque;
            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformCandidate(skinned), Is.False);
        }

        /// <summary>
        /// 通常の階層にある骨格は、Unity の骨格計算をそのまま使い、共有のカメラ情報で頂点を写す。
        /// 骨格を自前で組み直す経路へ送ると、Cinemachine の人型が崩れた（周回1、92,857画素）。
        /// 骨や rootBone が Logical Transform の下にある骨格は、共有経路へ入れてはいけない。
        /// </summary>
        [Test]
        public void Classification_OrdinarySkinUsesSharedPath_LogicalBonesDoNot()
        {
            Mesh mesh = CreateMesh();
            Material opaque = CreateRadialMaterial();

            SkinnedMeshRenderer ordinary = CreateSkin("Shared_Skin", mesh, opaque, out Transform ordinaryBone);
            Assert.That(RadialGlobalRenderSystem.IsSharedUnityTransformCandidate(ordinary), Is.True,
                "通常の階層の骨格は共有経路へ入る必要があります。");
            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformCandidate(ordinary), Is.False,
                "骨格は毎フレーム Bounds が変わるので、MeshRenderer 用の高速経路へは入れません。");

            SkinnedMeshRenderer noRoot = CreateSkin("NoRoot_Skin", mesh, opaque, out _);
            noRoot.rootBone = null;
            Assert.That(RadialGlobalRenderSystem.IsSharedUnityTransformCandidate(noRoot), Is.False);

            SkinnedMeshRenderer noBones = CreateSkin("NoBones_Skin", mesh, opaque, out _);
            noBones.bones = new Transform[0];
            Assert.That(RadialGlobalRenderSystem.IsSharedUnityTransformCandidate(noBones), Is.False);

            // 親を持つ物へ Logical Transform を付けると Editor が確認ダイアログを出して止まるので、
            // 親の無い別のルートへ付けてから、骨だけをその下へ移す。
            SkinnedMeshRenderer logicalBone = CreateSkin("LogicalBone_Skin", mesh, opaque, out Transform bone);
            var logicalRoot = new GameObject("LogicalBone_Root");
            m_Objects.Add(logicalRoot);
            logicalRoot.AddComponent<Omni.Logical.Transform>();
            bone.SetParent(logicalRoot.transform, false);
            Assert.That(RadialGlobalRenderSystem.IsSharedUnityTransformCandidate(logicalBone), Is.False,
                "Logical Transform の下の骨は、共有経路の Unity 座標では表せません。");

            SkinnedMeshRenderer missingBone = CreateSkin("MissingBone_Skin", mesh, opaque, out _);
            missingBone.bones = new Transform[] { ordinaryBone, null };
            Assert.That(RadialGlobalRenderSystem.IsSharedUnityTransformCandidate(missingBone), Is.False);
        }

        /// <summary>Forward の照明選択には、骨の移動後も各 Camera の描画時の物理範囲を渡す。</summary>
        [UnityTest]
        public System.Collections.IEnumerator ForwardSkin_UsesCurrentBoneBoundsAndKeepsDistantCameraCoverage()
        {
            var mesh = CreateMesh();
            var weight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.boneWeights = new[] { weight, weight, weight };
            var skin = CreateSkin("ForwardSkin", mesh, CreateRadialMaterial(), out var bone);
            // 初期 Mesh は平面。スキニング用の範囲は奥行きがあり、中心も異なる。
            skin.localBounds = new Bounds(Vector3.up, Vector3.one * 2f);
            bone.position = Vector3.forward * 10f;
            var near = CreateOwnerCamera("SkinNear");
            var far = CreateOwnerCamera("SkinFar");
            near.enabled = far.enabled = false;
            RadialGlobalRenderSystem.MarkDirty();
            var original = skin.bounds;
            CheckCamera(near, true);
            bone.position += Vector3.right * 2f;
            // 次のフレームで Unity が骨の移動を自動 Bounds へ反映する。
            yield return null;
            Assert.That(skin.bounds.center, Is.EqualTo(original.center + Vector3.right * 2f));
            far.transform.position = Vector3.back * 2000f;
            CheckCamera(far, false);
            // 同じ Camera が物理カリングの Far 内に戻ると、一時 Bounds は解放できる。
            far.transform.position = Vector3.back * 5f;
            CheckCamera(far, true);
            CheckCamera(near, true);

            void CheckCamera(Camera camera, bool expectPhysical)
            {
                var physical = skin.bounds;
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                float depth = physical.max.z - camera.transform.position.z;
                float farClip = Mathf.Min(camera.farClipPlane, RadialCameraProjectionOverrides.GetCullingFar(camera));
                Assert.That(depth < farClip, Is.EqualTo(expectPhysical), "テスト対象の骨格が想定した Far の内外にあること");
                Assert.That(RadialGlobalRenderSystem.IsSharedUnityTransformBoundsTarget(skin), Is.True);
                var mapped = skin.bounds;
                Assert.That(mapped, Is.Not.EqualTo(physical));
                RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
                Assert.That(skin.bounds, Is.EqualTo(expectPhysical ? physical : mapped));
                RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
                Assert.That(skin.bounds, Is.EqualTo(physical));
            }
        }

        /// <summary>透明材質が一つでもある場合はソート用の写像中心を保ち、外部の所有権を守る。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ForwardSkin_CustomBoundsRespectTransparentSlotsAndExternalOwner(bool transparent)
        {
            var skin = CreateSkin("CustomSkin", CreateMesh(), CreateRadialMaterial(), out _);
            if (transparent)
            {
                var second = CreateRadialMaterial();
                second.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                skin.sharedMaterials = new[] { skin.sharedMaterial, second };
            }
            var camera = CreateOwnerCamera("SkinCamera");
            var physical = new Bounds(Vector3.forward * 8f, Vector3.one);
            skin.bounds = physical;
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            var mapped = skin.bounds;
            Assert.That(mapped, Is.Not.EqualTo(physical));
            RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
            Assert.That(skin.bounds, Is.EqualTo(transparent ? mapped : physical));
            // 終了通知を待たずに次の描画が始まっても、保守範囲を元の範囲として取り込まない。
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialRendererBoundsRegistry.ApplyForwardPhysicalBounds(camera);
            Assert.That(skin.bounds, Is.EqualTo(transparent ? mapped : physical));
            var external = new Bounds(Vector3.up * 3f, Vector3.one * 2f);
            skin.bounds = external;
            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            Assert.That(skin.bounds, Is.EqualTo(external));
        }

        private SkinnedMeshRenderer CreateSkin(string name, Mesh mesh, Material material, out Transform bone)
        {
            var root = new GameObject(name);
            m_Objects.Add(root);
            bone = new GameObject(name + "_Bone").transform;
            bone.SetParent(root.transform, false);
            SkinnedMeshRenderer skin = root.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = mesh;
            skin.sharedMaterial = material;
            skin.rootBone = bone;
            skin.bones = new[] { bone };
            skin.localBounds = mesh.bounds;
            return skin;
        }

        /// <summary>
        /// CameraCombinationVerificationのようにCameraごとに専用Layerを持つSceneでは、
        /// cullingMask外のRendererを多倍長姿勢評価より前に除外する必要があります。
        /// </summary>
        [Test]
        public void CameraLayerMask_RejectsUnrelatedRendererBeforePreciseWork()
        {
            var cameraObject = new GameObject("LayerGate_Camera");
            m_Objects.Add(cameraObject);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.cullingMask = 1 << 14;

            var rendererObject = new GameObject("LayerGate_Renderer");
            m_Objects.Add(rendererObject);
            MeshRenderer renderer = rendererObject.AddComponent<MeshRenderer>();
            rendererObject.layer = 15;

            Assert.That(
                RadialGlobalRenderSystem.IsRendererLayerVisibleToCamera(camera, renderer),
                Is.False,
                "Cameraが描かないLayerを論理姿勢・Bounds・MPB処理へ渡してはいけません。");

            rendererObject.layer = 14;
            Assert.That(
                RadialGlobalRenderSystem.IsRendererLayerVisibleToCamera(camera, renderer),
                Is.True);

            camera.cullingMask = 0;
            Assert.That(
                RadialGlobalRenderSystem.IsRendererLayerVisibleToCamera(camera, renderer),
                Is.False);
        }

        [TestCase(5.2f, 10f, false, true)]
        [TestCase(0.6f, 10f, false, false)]
        [TestCase(9.8f, 10f, false, false)]
        [TestCase(5.2f, 10f, true, false)]
        [TestCase(20000f, 40000f, false, false)]
        public void NativeVfxSort_UsesWholePhysicalBoxOnlyInsideTheFrustumDepthRange(
            float distance, float far, bool orthographic, bool restore)
        {
            var material = CreateRadialMaterial();
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            var mesh = CreateMeshRenderer("TransparentCover", CreateMesh(), material);
            mesh.localBounds = new Bounds(Vector3.zero, Vector3.one);
            mesh.transform.position = Vector3.forward * distance;
            var camera = CreateOwnerCamera("NativeVfxSort");
            var physical = mesh.bounds;

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            var mapped = mesh.bounds;
            Assert.That(mapped.center, Is.Not.EqualTo(physical.center));
            camera.farClipPlane = far;
            camera.orthographic = orthographic;
            RadialRendererBoundsRegistry.RestorePhysicalMeshBoundsForVfx(camera);

            Assert.That(mesh.bounds, Is.EqualTo(restore ? physical : mapped));
            if (restore)
                Assert.That(mesh.bounds.center.z, Is.GreaterThan(4.7f), "VFX より奥にあるカバーのソート中心");
            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            if (distance > Omni.Logical.PhysicalSafety.Limit)
            {
                // 安全域外の precise 対象は標準カメラへの切り替えで物理 Bounds に戻る。
                Assert.That(RadialGlobalRenderSystem.IsPreciseTarget(mesh), Is.True);
                var owner = new GameObject("StandardAfterNativeVfxSort");
                m_Objects.Add(owner);
                var standard = owner.AddComponent<Camera>();
                standard.farClipPlane = far;
                RadialGlobalRenderSystem.ApplyForCamera(standard);
                Assert.That(mesh.bounds, Is.EqualTo(physical));
                RadialGlobalRenderSystem.RestoreCameraOverrides(standard);
            }
            Assert.That(mesh.bounds, Is.EqualTo(physical));
        }

        [Test]
        public void NativeVfxSort_PreservesBoundsReplacedByAnExternalOwner()
        {
            var material = CreateRadialMaterial();
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            var mesh = CreateMeshRenderer("ExternalCover", CreateMesh(), material);
            mesh.bounds = new Bounds(Vector3.forward * 5f, Vector3.one);
            var camera = CreateOwnerCamera("ExternalVfxSort");
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            var external = new Bounds(Vector3.forward * 7f, Vector3.one * 2f);
            mesh.bounds = external;
            RadialRendererBoundsRegistry.RestorePhysicalMeshBoundsForVfx(camera);
            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            Assert.That(mesh.bounds, Is.EqualTo(external));
        }


        [Test]
        public void TransparentOrdinaryMesh_UsesSharedPacket_WithoutSteadyMpbRewrite()
        {
            Material transparent = CreateRadialMaterial();
            transparent.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            MeshRenderer renderer =
                CreateMeshRenderer("SharedBounds_Transparent", CreateMesh(), transparent);
            renderer.transform.position = new Vector3(100f, -12f, 25f);
            Camera camera = CreateOwnerCamera("SharedBounds_Transparent_Camera");
            Bounds originalLocalBounds = new(
                new Vector3(0.25f, -0.5f, 0.75f), new Vector3(3f, 4f, 5f));
            renderer.localBounds = originalLocalBounds;
            Bounds originalWorldBounds = renderer.bounds;

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(
                RadialGlobalRenderSystem.IsSharedUnityTransformBoundsTarget(renderer), Is.True);
            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformTarget(renderer), Is.False);
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(-1f));
            Assert.That(renderer.localBounds, Is.EqualTo(originalLocalBounds),
                "Camera別sorting中心はlocalBoundsを所有してはいけません。");
            Assert.That(renderer.bounds.center, Is.Not.EqualTo(originalWorldBounds.center),
                "非線形warp中は透明sorting中心をGPU mapped位置へ移す必要があります。");
            RadialGlobalRenderSystem.SharedCameraPacket packet =
                RadialGlobalRenderSystem.LastSharedCameraPacket;
            Assert.That(packet.Enabled, Is.True);

            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            Assert.That(renderer.localBounds, Is.EqualTo(originalLocalBounds));
            Assert.That(renderer.bounds, Is.EqualTo(originalWorldBounds),
                "Camera終了時はcustom local/native world所有権へ戻す必要があります。");
            Assert.That(
                RadialGlobalRenderSystem.TryBuildSharedTransientWorldBounds(
                    renderer, camera, in packet, out Bounds expectedTransientWorldBounds),
                Is.True);

            Vector4 sentinel = new(17f, 23f, 31f, 47f);
            block.SetVector("_RadialGlobal_RadialTransformRelative", sentinel);
            renderer.SetPropertyBlock(block);
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            renderer.GetPropertyBlock(block);
            Assert.That(
                block.GetVector("_RadialGlobal_RadialTransformRelative"), Is.EqualTo(sentinel),
                "steady Cameraはtransparent RendererのMPBを再配布してはいけません。");
            Assert.That(renderer.localBounds, Is.EqualTo(originalLocalBounds));
            Assert.That(renderer.bounds, Is.EqualTo(expectedTransientWorldBounds),
                "Camera hot-pathはGPUと同じshared packetから一時world Boundsを再現する必要があります。");

            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            Assert.That(renderer.localBounds, Is.EqualTo(originalLocalBounds));
            Assert.That(renderer.bounds, Is.EqualTo(originalWorldBounds));
        }

        [TestCase(-90f, false)]
        [TestCase(-90f, true)]
        [TestCase(-96f, false)]
        [TestCase(-96f, true)]
        public void SharedTransientBounds_ZeroAdditionPreservesScaledCenter(float exponent, bool presentationEye)
        {
            var renderer = CreateMeshRenderer("SharedBounds_ZeroAddition", CreateMesh(), CreateRadialMaterial());
            renderer.bounds = new Bounds(Vector3.zero, Vector3.zero);
            Camera camera = CreateOwnerCamera("SharedBounds_ZeroAddition_Camera");
            var parameters = new RadialGlobalRenderSystem.WarpParameters
            {
                Log2ViewScale = -exponent,
                EyeRelative = new Vector4(0f, 0f, 0f, presentationEye ? 1f : 0f),
            };
            var origin = new Vector4(0f, 0f, 1f, exponent);
            var packet = new RadialGlobalRenderSystem.SharedCameraPacket(true, true, in parameters, in origin);

            Assert.That(RadialGlobalRenderSystem.TryBuildSharedTransientWorldBounds(
                renderer, camera, in packet, out Bounds bounds), Is.True);
            // 距離 2^exponent に逆倍率を掛けると q = 1 になり、log2(1 + q) = 1 になります。
            Assert.That(bounds.center.z, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(bounds.Contains(camera.transform.position), Is.True);
        }

        [Test]
        public void SharedOnlyTargetSet_StillEnablesCameraPacket()
        {
            Material transparent = CreateRadialMaterial();
            transparent.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            MeshRenderer renderer =
                CreateMeshRenderer("SharedOnly_Transparent", CreateMesh(), transparent);
            renderer.transform.position = new Vector3(64f, 0f, 16f);
            Camera camera = CreateOwnerCamera("SharedOnly_Camera");
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);

            System.Reflection.FieldInfo fastTargetsField =
                typeof(RadialGlobalRenderSystem).GetField(
                    "s_FastUnityTransformTargets",
                    System.Reflection.BindingFlags.Static |
                    System.Reflection.BindingFlags.NonPublic);
            Assert.That(fastTargetsField, Is.Not.Null);
            var fastTargets = fastTargetsField.GetValue(null) as List<Renderer>;
            Assert.That(fastTargets, Is.Not.Null);
            fastTargets.Clear();

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(RadialGlobalRenderSystem.FastUnityTransformTargetCount, Is.Zero,
                "fixture外のopaque fast対象を除いたshared-only条件を作る必要があります。");
            Assert.That(RadialGlobalRenderSystem.IsSharedUnityTransformBoundsTarget(renderer), Is.True);
            Assert.That(RadialGlobalRenderSystem.LastSharedCameraPacket.Enabled, Is.True,
                "透明物だけのSceneでもshared camera packetを無効化してはいけません。");
        }

        [Test]
        public void SharedFailOpenBounds_NonUniformHierarchy_RemainsConservativeAfterRotation()
        {
            var parent = new GameObject("SharedBounds_NonUniform_Parent");
            m_Objects.Add(parent);
            parent.transform.localScale = new Vector3(0.5f, 2f, 3f);
            parent.transform.rotation = Quaternion.Euler(17f, 29f, 43f);

            MeshRenderer renderer = CreateMeshRenderer(
                "SharedBounds_NonUniform", CreateMesh(), CreateRadialMaterial());
            renderer.transform.SetParent(parent.transform, false);
            renderer.transform.localScale = new Vector3(2f, 0.75f, 1.25f);
            renderer.transform.localRotation = Quaternion.Euler(11f, 37f, 19f);
            Bounds original = new(
                new Vector3(0.25f, -0.5f, 0.75f), new Vector3(3f, 4f, 5f));
            renderer.localBounds = original;

            Bounds nativeWorldBounds = renderer.bounds;
            float coverageExtent = Omni.Logical.PhysicalSafety.Limit + 8f;
            Assert.That(
                RadialGlobalRenderSystem.TryBuildSharedFailOpenWorldBounds(
                    coverageExtent, out Bounds sharedBounds),
                Is.True);
            Assert.That(sharedBounds.center, Is.EqualTo(Vector3.zero));
            Assert.That(
                RadialRendererBoundsRegistry.TryApplySharedFailOpen(renderer, in sharedBounds),
                Is.True);

            Assert.That(renderer.localBounds, Is.EqualTo(original),
                "opaque fast-pathの永続world BoundsはlocalBoundsを変更してはいけません。");
            Bounds applied = renderer.bounds;
            AssertBoundsContain(applied, sharedBounds);
            Assert.That(applied.center, Is.EqualTo(nativeWorldBounds.center),
                "world Boundsの中心はLight Probeを引く位置なので、適用前の中心を保つ必要があります。");
            AssertWorldExtentsContain(applied.extents, Omni.Logical.PhysicalSafety.Limit);

            parent.transform.rotation = Quaternion.Euler(71f, -13f, 101f);
            renderer.transform.localRotation = Quaternion.Euler(-23f, 83f, 7f);
            Assert.That(renderer.bounds, Is.EqualTo(applied),
                "world overrideは非一様階層の回転で過大化・縮小してはいけません。");

            RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
            Assert.That(renderer.localBounds, Is.EqualTo(original));
            Assert.That(renderer.bounds, Is.Not.EqualTo(applied));
            Assert.That(IsFinite(renderer.bounds.center), Is.True);

            Vector3 restoredCenter = renderer.bounds.center;
            Vector3 translation = new(7f, -3f, 11f);
            parent.transform.position += translation;
            Assert.That(
                Vector3.Distance(renderer.bounds.center, restoredCenter + translation),
                Is.LessThan(0.001f),
                "復元後はnative world BoundsがTransformへ再追従する必要があります。");
            Assert.That(nativeWorldBounds.extents.sqrMagnitude, Is.GreaterThan(0f));
        }

        [Test]
        public void ParticlePaths_LocalUsesSharedPacket_WorldUsesOneTimeNativeFallback()
        {
            Camera camera = CreateOwnerCamera("Particle_Shared_Camera");
            Material material = CreateRadialMaterial();
            var localObject = new GameObject("Particle_Local_Shared");
            m_Objects.Add(localObject);
            ParticleSystem localParticle = localObject.AddComponent<ParticleSystem>();
            ParticleSystemRenderer localRenderer =
                localObject.GetComponent<ParticleSystemRenderer>();
            localRenderer.sharedMaterial = material;
            ParticleSystem.MainModule localMain = localParticle.main;
            localMain.simulationSpace = ParticleSystemSimulationSpace.Local;

            var worldObject = new GameObject("Particle_World_Native");
            m_Objects.Add(worldObject);
            ParticleSystem worldParticle = worldObject.AddComponent<ParticleSystem>();
            ParticleSystemRenderer worldRenderer =
                worldObject.GetComponent<ParticleSystemRenderer>();
            worldRenderer.sharedMaterial = material;
            ParticleSystem.MainModule worldMain = worldParticle.main;
            worldMain.simulationSpace = ParticleSystemSimulationSpace.World;

            LogAssert.Expect(
                LogType.Warning,
                new Regex(@"\[Omni\].*world-space Renderer", RegexOptions.CultureInvariant));
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(
                RadialGlobalRenderSystem.IsSharedUnityTransformBoundsTarget(localRenderer), Is.True);
            Assert.That(
                RadialGlobalRenderSystem.IsDedicatedWorldSpaceFallback(worldRenderer), Is.True);
            var block = new MaterialPropertyBlock();
            localRenderer.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(-1f));
            worldRenderer.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.Zero);

            block.SetVector(
                "_RadialGlobal_RadialTransformRelative", new Vector4(3f, 5f, 7f, 11f));
            worldRenderer.SetPropertyBlock(block);
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            worldRenderer.GetPropertyBlock(block);
            Assert.That(
                block.GetVector("_RadialGlobal_RadialTransformRelative"),
                Is.EqualTo(new Vector4(3f, 5f, 7f, 11f)),
                "world-space native fallbackをCameraごとに再配布してはいけません。");
        }

        [Test]
        public void DriverlessIdentity_RestoresNativeBoundsAndExtendsPhysicalFar()
        {
            Material material = CreateRadialMaterial();
            MeshRenderer renderer =
                CreateMeshRenderer("Identity_PhysicalFar", CreateMesh(), material);
            renderer.transform.position = new Vector3(0f, 0f, 20000f);
            renderer.transform.localScale = Vector3.one * 2000f;

            Camera radialCamera =
                CreateOwnerCamera("Identity_PhysicalFar_RadialCamera");
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(radialCamera);
            Assert.That(
                RadialGlobalRenderSystem.IsFastUnityTransformCandidate(renderer),
                Is.False,
                "20kmの対象はRadial viewでもprecise経路である必要があります。");
            Assert.That(
                Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer),
                Is.True,
                "Indexed BoundsからLogical Proxyへ所有権を移した実際のCamera経路を再現します。");

            var standardOwner = new GameObject("Identity_PhysicalFar_StandardCamera");
            m_Objects.Add(standardOwner);
            Camera standardCamera = standardOwner.AddComponent<Camera>();
            standardCamera.nearClipPlane = 0.01f;
            standardCamera.farClipPlane = 10000f;
            System.Func<Camera, RadialWarpSource> savedDriver =
                RadialGlobalRenderSystem.SceneViewDriverProvider;
            System.Func<Camera, Omni.Logical.SceneViewRenderContext> savedContext =
                RadialGlobalRenderSystem.SceneViewContextProvider;
            bool savedDisableCulling = Omni.Logical.OmniCullingDebug.DisableCulling;
            try
            {
                RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.None;
                RadialGlobalRenderSystem.SceneViewContextProvider =
                    _ => Omni.Logical.SceneViewRenderContext.None;
                Omni.Logical.OmniCullingDebug.DisableCulling = true;

                Assert.That(
                    RadialGlobalRenderSystem.TryGetRadialIdentityFarRequirement(
                        standardCamera,out float identityFar),
                    Is.True);
                Assert.That(
                    identityFar,
                    Is.GreaterThan(21000f),
                    "Scene View cameraSettingsも実座標頂点を包むFarへ同期できる必要があります。");

                RadialGlobalRenderSystem.ApplyForCamera(standardCamera);

                Assert.That(
                    Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer),
                    Is.False,
                    "driverなし恒等表示はRadial用custom Boundsを保持してはいけません。");
                Assert.That(
                    RadialGlobalRenderSystem.IsFastUnityTransformCandidate(renderer),
                    Is.False,
                    "20kmの対象は±10km物理安全域外なのでprecise経路を維持します。");
                Assert.That(
                    RadialGlobalRenderSystem.IsPreciseTarget(renderer),
                    Is.True,
                    "安全域外対象はnativeIdentityで復元されるprecise小集合へ残る必要があります。");
                Assert.That(renderer.bounds.center.z, Is.EqualTo(20000f).Within(0.01f));
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                Assert.That(
                    block.GetFloat("_RadialGlobal_UseRadialTransform"),
                    Is.Zero,
                    "driverなしUnity標準表示は実Transformをそのまま描画し、前CameraのRadial頂点変換を残してはいけません。");
                Assert.That(
                    standardCamera.farClipPlane,
                    Is.GreaterThan(21000f),
                    "実座標頂点より手前のFar Clipへ戻してはいけません。");
            }
            finally
            {
                RadialGlobalRenderSystem.SceneViewDriverProvider = savedDriver;
                RadialGlobalRenderSystem.SceneViewContextProvider = savedContext;
                Omni.Logical.OmniCullingDebug.DisableCulling = savedDisableCulling;
            }
        }

        [Test]
        public void DirtyRefresh_RestoresStaleProxyBeforeFastClassification()
        {
            MeshRenderer renderer = CreateMeshRenderer(
                "Refresh_StaleProxy", CreateMesh(), CreateRadialMaterial());
            renderer.transform.position = new Vector3(0f, 0f, 100f);
            Camera radialCamera =
                CreateOwnerCamera("Refresh_StaleProxy_Camera");
            Omni.Logical.PhysicalSafetyMode savedMode = Omni.Logical.PhysicalSafety.Mode;
            try
            {
                Omni.Logical.PhysicalSafety.Mode = Omni.Logical.PhysicalSafetyMode.ForceProxy;
                Assert.That(
                    Omni.Logical.RenderPose.TryResolve(
                        renderer.transform, out Omni.Logical.RenderPose pose),
                    Is.True);
                Assert.That(
                    Omni.Logical.RenderProxyRegistry.TryPrepare(
                        renderer, radialCamera, in pose, out _, out _),
                    Is.True);
                Assert.That(
                    Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer),
                    Is.True);

                Omni.Logical.PhysicalSafety.Mode = Omni.Logical.PhysicalSafetyMode.Auto;
                Assert.That(
                    RadialGlobalRenderSystem.IsFastUnityTransformCandidate(renderer),
                    Is.False,
                    "古いProxy ownershipを分類入力にするとfast適格性が循環して失われます。");

                RadialGlobalRenderSystem.RefreshTargets();

                Assert.That(
                    Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer),
                    Is.False,
                    "dirty再収集は前Cameraの一時Proxy Boundsをnativeへ戻す必要があります。");
                Assert.That(
                    RadialGlobalRenderSystem.IsFastUnityTransformCandidate(renderer),
                    Is.True,
                    "一時Proxyを解除した安全域内opaque Meshはfast経路へ戻る必要があります。");
                Assert.That(
                    RadialGlobalRenderSystem.IsFastUnityTransformTarget(renderer),
                    Is.True,
                    "構造上の適格性だけでなく実分類もfast集合へ戻る必要があります。");
                Assert.That(
                    RadialGlobalRenderSystem.IsPreciseTarget(renderer),
                    Is.False);
            }
            finally
            {
                Omni.Logical.PhysicalSafety.Mode = savedMode;
            }
        }

        [Test]
        public void WarpDisabled_SharedRendererIdentityIsTransitionOnly()
        {
            Material transparent = CreateRadialMaterial();
            transparent.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            MeshRenderer renderer =
                CreateMeshRenderer("WarpOff_Shared", CreateMesh(), transparent);
            Camera camera = CreateOwnerCamera("WarpOff_Shared_Camera");
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            RadialGlobalRenderSystem.WarpEnabled = false;
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.Zero);

            Vector4 sentinel = new(13f, 17f, 19f, 29f);
            block.SetVector("_RadialGlobal_RadialTransformRelative", sentinel);
            renderer.SetPropertyBlock(block);
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            renderer.GetPropertyBlock(block);
            Assert.That(
                block.GetVector("_RadialGlobal_RadialTransformRelative"), Is.EqualTo(sentinel),
                "Warp OFF steady repaintはRenderer MPBを更新してはいけません。");
            Assert.That(RadialGlobalRenderSystem.LastCameraWork.Mpb, Is.Zero);
            Assert.That(RadialGlobalRenderSystem.LastCameraWork.Pose, Is.Zero);
        }

        [Test]
        public void FourThousandFastTargets_AfterWarmupHaveZeroPerCameraRendererWork()
        {
            // Test Runnerが開いているSceneのRadial対象はfixture外です。まず同じCameraで
            // そのprecise仕事量を測り、追加した4000件の増分だけが0であることを固定します。
            Camera camera = CreateOwnerCamera("Fast_4000_Camera");
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            int baselineFastCount = RadialGlobalRenderSystem.FastUnityTransformTargetCount;
            int baselinePreciseCount = RadialGlobalRenderSystem.PreciseTargetCount;
            var baselineWork = RadialGlobalRenderSystem.LastCameraWork;
            RadialGlobalRenderSystem.WarpEnabled = false;
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            var baselineDisabledWork = RadialGlobalRenderSystem.LastCameraWork;
            RadialGlobalRenderSystem.WarpEnabled = true;
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Mesh mesh = CreateMesh();
            Material material = CreateRadialMaterial();
            const int TargetCount = 4000;
            MeshRenderer representative = null;
            Bounds representativeOriginal = new Bounds(
                new Vector3(0.25f, -0.5f, 0.75f), new Vector3(3f, 4f, 5f));
            for (int i = 0; i < TargetCount; i++)
            {
                MeshRenderer renderer = CreateMeshRenderer("Fast_" + i, mesh, material);
                if (i == 0)
                {
                    representative = renderer;
                    renderer.localBounds = representativeOriginal;
                }
            }
            Bounds representativeNativeWorldBounds = representative.bounds;

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(
                RadialGlobalRenderSystem.FastUnityTransformTargetCount,
                Is.EqualTo(baselineFastCount + TargetCount));
            Assert.That(
                RadialGlobalRenderSystem.PreciseTargetCount,
                Is.EqualTo(baselinePreciseCount),
                "4000件のordinary Rendererをprecise hot-pathへ追加してはいけません。");

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            var work = RadialGlobalRenderSystem.LastCameraWork;
            Assert.That(work.Pose, Is.EqualTo(baselineWork.Pose));
            Assert.That(work.Mpb, Is.EqualTo(baselineWork.Mpb));
            Assert.That(work.Bounds, Is.EqualTo(baselineWork.Bounds));
            Assert.That(work.Precise, Is.EqualTo(baselineWork.Precise));
            Assert.That(RadialGlobalRenderSystem.LastSharedCameraPacket.Enabled, Is.True);

            var block = new MaterialPropertyBlock();
            representative.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(-1f));
            Assert.That(representative.localBounds, Is.EqualTo(representativeOriginal),
                "4000件のopaque fast-pathはlocalBoundsを一件も書き換えてはいけません。");
            Assert.That(representative.bounds, Is.Not.EqualTo(representativeNativeWorldBounds));
            Assert.That(
                representative.bounds.Contains(
                    Vector3.one * (Omni.Logical.PhysicalSafety.Limit - 1f)),
                Is.True);

            RadialGlobalRenderSystem.WarpEnabled = false;
            representative.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.Zero);
            Assert.That(representative.localBounds, Is.EqualTo(representativeOriginal));
            Assert.That(representative.bounds, Is.EqualTo(representativeNativeWorldBounds),
                "Warp OFF遷移はnative world Bounds所有権へ一度だけ戻す必要があります。");

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(
                RadialGlobalRenderSystem.FastUnityTransformTargetCount,
                Is.EqualTo(baselineFastCount + TargetCount),
                "Warp OFFでもordinary fast集合を保持する必要があります。");
            Assert.That(RadialGlobalRenderSystem.PreciseTargetCount, Is.EqualTo(baselinePreciseCount));
            var disabledWork = RadialGlobalRenderSystem.LastCameraWork;
            Assert.That(disabledWork.Pose, Is.EqualTo(baselineDisabledWork.Pose));
            Assert.That(disabledWork.Mpb, Is.EqualTo(baselineDisabledWork.Mpb));
            Assert.That(disabledWork.Bounds, Is.EqualTo(baselineDisabledWork.Bounds));
            Assert.That(disabledWork.Precise, Is.EqualTo(baselineDisabledWork.Precise));
            Assert.That(RadialGlobalRenderSystem.LastSharedCameraPacket.Enabled, Is.False);
            representative.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.Zero);
            Assert.That(representative.localBounds, Is.EqualTo(representativeOriginal));
            Assert.That(representative.bounds, Is.EqualTo(representativeNativeWorldBounds));

            RadialGlobalRenderSystem.WarpEnabled = true;
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            representative.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(-1f));
            Bounds preparedWorldBounds = representative.bounds;
            Assert.That(representative.localBounds, Is.EqualTo(representativeOriginal));
            Assert.That(preparedWorldBounds, Is.Not.EqualTo(representativeNativeWorldBounds));
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            representative.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(-1f));
            Assert.That(representative.localBounds, Is.EqualTo(representativeOriginal));
            Assert.That(representative.bounds, Is.EqualTo(preparedWorldBounds),
                "steady Cameraでは4000件のpersistent world Boundsを書き直してはいけません。");
        }

        [Test]
        public void FastTransition_ClearsLegacyMpbOnce_AndTransformChangeNeedsNoCpuRewrite()
        {
            Camera camera = CreateOwnerCamera("Fast_Transition_Camera");
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            int baselineFastCount = RadialGlobalRenderSystem.FastUnityTransformTargetCount;
            var baselineWork = RadialGlobalRenderSystem.LastCameraWork;

            Mesh mesh = CreateMesh();
            Material material = CreateRadialMaterial();
            MeshRenderer renderer = CreateMeshRenderer("Fast_Transition", mesh, material);
            var block = new MaterialPropertyBlock();
            block.SetFloat("_RadialGlobal_UseRadialTransform", 1f);
            block.SetVector("_RadialGlobal_RadialTransformRelative", new Vector4(9f, 8f, 7f, 0f));
            renderer.SetPropertyBlock(block);

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(
                RadialGlobalRenderSystem.FastUnityTransformTargetCount,
                Is.EqualTo(baselineFastCount + 1));
            renderer.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(-1f));
            Assert.That(
                block.GetVector("_RadialGlobal_RadialTransformRelative"), Is.EqualTo(Vector4.zero));

            renderer.transform.SetPositionAndRotation(
                new Vector3(7f, -3f, 11f), Quaternion.Euler(13f, 37f, -9f));
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            var work = RadialGlobalRenderSystem.LastCameraWork;
            Assert.That(work.Pose, Is.EqualTo(baselineWork.Pose));
            Assert.That(work.Mpb, Is.EqualTo(baselineWork.Mpb));
            Assert.That(work.Bounds, Is.EqualTo(baselineWork.Bounds));
            Assert.That(work.Precise, Is.EqualTo(baselineWork.Precise));
            renderer.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(-1f));
        }

        [Test]
        public void DirtyRefresh_AfterExternalMpbChange_ReassertsFastMode()
        {
            MeshRenderer renderer =
                CreateMeshRenderer("Fast_ExternalMpb", CreateMesh(), CreateRadialMaterial());
            Camera camera = CreateOwnerCamera("Fast_ExternalMpb_Camera");
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            block.SetFloat("_RadialGlobal_UseRadialTransform", -1f);
            block.SetFloat("_RadialGlobal_UseRigidAnchor", 0f);
            block.SetVector(
                "_RadialGlobal_RadialTransformRelative", new Vector4(9f, 8f, 7f, 6f));
            renderer.SetPropertyBlock(block);

            RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(renderer);
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            renderer.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(-1f));
            Assert.That(block.GetFloat("_RadialGlobal_UseRigidAnchor"), Is.Zero);
            Assert.That(
                block.GetVector("_RadialGlobal_RadialTransformRelative"), Is.EqualTo(Vector4.zero));
            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformTarget(renderer), Is.True);
        }

        [Test]
        public void PreciseRendererWithoutProvider_NegativeCacheAvoidsRepeatedHierarchySearch()
        {
            Material transparent = CreateRadialMaterial();
            transparent.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            MeshRenderer renderer =
                CreateMeshRenderer("Precise_NoProvider", CreateMesh(), transparent);
            Camera camera = CreateOwnerCamera("Precise_NoProvider_Camera");
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            long searchesAfterRefresh = RadialGlobalRenderSystem.PoseProviderSearchCount;
            Omni.Logical.SceneViewRenderContext context = default;

            Assert.That(
                RadialGlobalRenderSystem.TryResolveRenderPose(
                    renderer, camera, in context, out _),
                Is.True);
            Assert.That(
                RadialGlobalRenderSystem.TryResolveRenderPose(
                    renderer, camera, in context, out _),
                Is.True);
            Assert.That(RadialGlobalRenderSystem.PoseProviderSearchCount, Is.EqualTo(searchesAfterRefresh));
            Assert.That(RadialGlobalRenderSystem.NegativePoseProviderTargetCount, Is.GreaterThan(0));
        }
        [Test]
        public void CameraIndependentState_ReusesPoseAndSafetyAcrossCameras()
        {
            Material transparent = CreateRadialMaterial();
            transparent.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            MeshRenderer renderer =
                CreateMeshRenderer("Precise_SharedLogicalState", CreateMesh(), transparent);
            Camera cameraA = CreateOwnerCamera("Precise_SharedState_A");
            Camera cameraB = CreateOwnerCamera("Precise_SharedState_B", viewScale: 2f);
            Omni.Logical.SceneViewRenderContext context = default;
            var before = RadialGlobalRenderSystem.CameraIndependentRenderStateCacheWork;

            Assert.That(
                RadialGlobalRenderSystem.TryResolveRenderState(
                    renderer,cameraA,in context,out _,out _,out bool firstSafety),
                Is.True);
            var afterFirst = RadialGlobalRenderSystem.CameraIndependentRenderStateCacheWork;
            Assert.That(firstSafety, Is.True);
            Assert.That(afterFirst.Misses, Is.EqualTo(before.Misses + 1));

            Assert.That(
                RadialGlobalRenderSystem.TryResolveRenderState(
                    renderer,cameraB,in context,out _,out _,out bool secondSafety),
                Is.True);
            var afterSecond = RadialGlobalRenderSystem.CameraIndependentRenderStateCacheWork;
            Assert.That(secondSafety, Is.True);
            Assert.That(afterSecond.Hits, Is.EqualTo(afterFirst.Hits + 1));
            Assert.That(afterSecond.Misses, Is.EqualTo(afterFirst.Misses));

            renderer.transform.position += Vector3.right;
            Assert.That(
                RadialGlobalRenderSystem.TryResolveRenderState(
                    renderer,cameraB,in context,out _,out _,out _),
                Is.True);
            var afterMove = RadialGlobalRenderSystem.CameraIndependentRenderStateCacheWork;
            Assert.That(afterMove.Misses, Is.EqualTo(afterSecond.Misses + 1),
                "Transform変更後に古いCamera非依存poseを再利用してはいけません。");
        }

        [Test]
        public void PreciseBasisResident_ReusesAcrossCamerasAndRefreshesAfterBasisChange()
        {
            Material transparent = CreateRadialMaterial();
            transparent.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            MeshRenderer renderer =
                CreateMeshRenderer("Precise_BasisResident", CreateMesh(), transparent);
            Assert.That(
                Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose firstPose),
                Is.True);

            var before = RadialGlobalRenderSystem.RadialBasisResidentCacheWork;
            Assert.That(
                RadialGlobalRenderSystem.TryGetRadialBasisResident(
                    renderer, in firstPose, out Omni.Rendering.Radial.BasisPacket firstPacket),
                Is.True);
            var first = RadialGlobalRenderSystem.RadialBasisResidentCacheWork;
            Assert.That(first.Misses, Is.EqualTo(before.Misses + 1));
            Assert.That(first.Count, Is.EqualTo(before.Count + 1));

            Assert.That(
                RadialGlobalRenderSystem.TryGetRadialBasisResident(
                    renderer, in firstPose, out Omni.Rendering.Radial.BasisPacket reusedPacket),
                Is.True);
            var second = RadialGlobalRenderSystem.RadialBasisResidentCacheWork;
            Assert.That(second.Hits, Is.EqualTo(first.Hits + 1));
            Assert.That(second.Misses, Is.EqualTo(first.Misses));
            Assert.That(reusedPacket.Equals(firstPacket), Is.True);

            renderer.transform.rotation = Quaternion.Euler(13f, 27f, -9f);
            Assert.That(
                Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose changedPose),
                Is.True);
            Assert.That(
                RadialGlobalRenderSystem.TryGetRadialBasisResident(
                    renderer, in changedPose, out Omni.Rendering.Radial.BasisPacket changedPacket),
                Is.True);
            var changed = RadialGlobalRenderSystem.RadialBasisResidentCacheWork;
            Assert.That(changed.Misses, Is.EqualTo(second.Misses + 1));
            Assert.That(changed.Count, Is.EqualTo(second.Count),
                "Basis変更は同一Renderer residentを置換し、重複entryを増やしてはいけません。");
            Assert.That(changedPacket.Equals(reusedPacket), Is.False);
        }

        [Test]
        public void PreciseBasisResident_DebugDisabled_DoesNotRetainRendererEntry()
        {
            Material transparent = CreateRadialMaterial();
            transparent.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            MeshRenderer renderer =
                CreateMeshRenderer("Precise_BasisResident_Disabled", CreateMesh(), transparent);
            Assert.That(
                Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose),
                Is.True);
            RadialGlobalRenderSystem.SetPreciseBasisResidentCacheEnabledForDebug(false);

            Assert.That(
                RadialGlobalRenderSystem.TryGetRadialBasisResident(
                    renderer, in pose, out _),
                Is.True);
            Assert.That(
                RadialGlobalRenderSystem.TryGetRadialBasisResident(
                    renderer, in pose, out _),
                Is.True);

            var work = RadialGlobalRenderSystem.RadialBasisResidentCacheWork;
            Assert.That(work.Count, Is.Zero);
            Assert.That(work.Hits, Is.Zero);
            Assert.That(work.Misses, Is.EqualTo(2));
        }
        [Test]
        public void SharedPacket_AtoBtoA_IsBitExactAndCameraScoped()
        {
            MeshRenderer renderer =
                CreateMeshRenderer("Fast_Packet", CreateMesh(), CreateRadialMaterial());
            Camera cameraA = CreateOwnerCamera("Fast_Packet_A");
            Camera cameraB = CreateOwnerCamera("Fast_Packet_B", viewScale: 4f);
            RadialGlobalRenderSystem.MarkDirty();

            RadialGlobalRenderSystem.ApplyForCamera(cameraA);
            RadialGlobalRenderSystem.SharedCameraPacket packetA =
                RadialGlobalRenderSystem.LastSharedCameraPacket;
            EntityId cameraAId = RadialGlobalRenderSystem.LastSharedPacketCameraId;
            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformTarget(renderer), Is.True);

            RadialGlobalRenderSystem.ApplyForCamera(cameraB);
            RadialGlobalRenderSystem.SharedCameraPacket packetB =
                RadialGlobalRenderSystem.LastSharedCameraPacket;
            Assert.That(packetB.Equals(packetA), Is.False);

            RadialGlobalRenderSystem.ApplyForCamera(cameraA);
            Assert.That(RadialGlobalRenderSystem.LastSharedCameraPacket.Equals(packetA), Is.True);
            Assert.That(RadialGlobalRenderSystem.LastSharedPacketCameraId, Is.EqualTo(cameraAId));
        }

        [Test]
        public void WarpDisableAndTeardown_RestoreNativeModeAndExactOriginalBounds()
        {
            MeshRenderer renderer =
                CreateMeshRenderer("Fast_Restore", CreateMesh(), CreateRadialMaterial());
            Bounds originalLocal = new(
                new Vector3(0.25f, -0.5f, 0.75f), new Vector3(3f, 4f, 5f));
            Bounds originalCustomWorld = new(
                new Vector3(12f, -8f, 5f), new Vector3(7f, 9f, 11f));
            renderer.localBounds = originalLocal;
            renderer.bounds = originalCustomWorld;
            Camera camera = CreateOwnerCamera("Fast_Restore_Camera");
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(renderer.localBounds, Is.EqualTo(originalLocal));
            Assert.That(renderer.bounds, Is.Not.EqualTo(originalCustomWorld));

            RadialGlobalRenderSystem.WarpEnabled = false;
            Assert.That(renderer.localBounds, Is.EqualTo(originalLocal));
            Assert.That(renderer.bounds, Is.EqualTo(originalCustomWorld),
                "Warp OFFはcustom world Bounds値とcustom所有権を完全復元する必要があります。");
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(0f));

            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(RadialGlobalRenderSystem.LastSharedCameraPacket.Enabled, Is.False);

            RadialGlobalRenderSystem.WarpEnabled = true;
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(renderer.bounds, Is.Not.EqualTo(originalCustomWorld));
            RadialGlobalRenderSystem.ClearAll();
            Assert.That(renderer.localBounds, Is.EqualTo(originalLocal));
            Assert.That(renderer.bounds, Is.EqualTo(originalCustomWorld),
                "teardownもcustom world Boundsを上書きせず元所有者へ返す必要があります。");
            renderer.GetPropertyBlock(block);
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.Zero);
        }

        [Test]
        public void SharedFailOpenBounds_AreFiniteAndContainSafeCameraDomain()
        {
            MeshRenderer renderer =
                CreateMeshRenderer("Fast_Bounds", CreateMesh(), CreateRadialMaterial());
            renderer.transform.SetPositionAndRotation(
                new Vector3(100f, -200f, 300f), Quaternion.Euler(19f, 41f, 7f));
            Bounds originalLocal = renderer.localBounds;
            Bounds nativeWorld = renderer.bounds;
            float coverageExtent = Omni.Logical.PhysicalSafety.Limit + 8f;
            Assert.That(
                RadialGlobalRenderSystem.TryBuildSharedFailOpenWorldBounds(
                    coverageExtent, out Bounds world),
                Is.True);
            Assert.That(
                RadialRendererBoundsRegistry.TryApplySharedFailOpen(renderer, in world),
                Is.True);
            float limit = Omni.Logical.PhysicalSafety.Limit - 1f;
            Assert.That(IsFinite(world.center), Is.True);
            Assert.That(IsFinite(world.extents), Is.True);
            Assert.That(world.Contains(new Vector3(limit, limit, limit)), Is.True);
            Assert.That(world.Contains(new Vector3(-limit, -limit, -limit)), Is.True);
            Assert.That(renderer.localBounds, Is.EqualTo(originalLocal));
            AssertBoundsContain(renderer.bounds, world);
            Assert.That(renderer.bounds.center, Is.EqualTo(nativeWorld.center));

            RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
            Assert.That(renderer.localBounds, Is.EqualTo(originalLocal));
            Assert.That(renderer.bounds, Is.EqualTo(nativeWorld));
        }

        [Test]
        public void SharedFailOpenBounds_KeepAuthoringCenterForLightProbeSampling()
        {
            // Unity は probeAnchor の無い Renderer の Light Probe を world Bounds の中心で引く。
            // 保守Boundsが中心を原点へ動かすと、原点の Probe を読んで照明が変わる（Garden で観測）。
            MeshRenderer renderer =
                CreateMeshRenderer("Fast_ProbeCenter", CreateMesh(), CreateRadialMaterial());
            renderer.transform.SetPositionAndRotation(
                new Vector3(-11f, 3f, 74f), Quaternion.Euler(19f, 41f, 7f));
            Bounds nativeWorld = renderer.bounds;
            float coverageExtent = Omni.Logical.PhysicalSafety.Limit + 8f;
            Assert.That(
                RadialGlobalRenderSystem.TryBuildSharedFailOpenWorldBounds(
                    coverageExtent, out Bounds world),
                Is.True);
            Assert.That(
                RadialRendererBoundsRegistry.TryApplySharedFailOpen(renderer, in world),
                Is.True);

            Bounds applied = renderer.bounds;
            Assert.That(applied.center, Is.EqualTo(nativeWorld.center),
                "保守Boundsは Light Probe を引く位置（Bounds中心）を動かしてはいけません。");
            AssertBoundsContain(applied, world);

            RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
            Assert.That(renderer.bounds, Is.EqualTo(nativeWorld));
        }

        private static void AssertBoundsContain(Bounds container, Bounds content)
        {
            Vector3 containerMin = container.min, containerMax = container.max;
            Vector3 contentMin = content.min, contentMax = content.max;
            Assert.That(
                containerMin.x <= contentMin.x && containerMin.y <= contentMin.y &&
                containerMin.z <= contentMin.z && containerMax.x >= contentMax.x &&
                containerMax.y >= contentMax.y && containerMax.z >= contentMax.z,
                Is.True,
                $"適用したBounds {container} は要求された保守Bounds {content} を包む必要があります。");
        }

        [Test]
        public void SceneTopologyChange_RestoresSharedFailOpenBoundsAndCoverage()
        {
            MeshRenderer renderer =
                CreateMeshRenderer("Fast_SceneTopology", CreateMesh(), CreateRadialMaterial());
            renderer.transform.position = new Vector3(11f, -7f, 3f);
            Bounds nativeWorld = renderer.bounds;
            const float expandedExtent = 2.86148e8f;
            Assert.That(
                RadialGlobalRenderSystem.TryBuildSharedFailOpenWorldBounds(
                    expandedExtent, out Bounds expandedWorld),
                Is.True);
            Assert.That(
                RadialRendererBoundsRegistry.TryApplySharedFailOpen(
                    renderer, in expandedWorld),
                Is.True);

            System.Reflection.FieldInfo coverageField = typeof(RadialGlobalRenderSystem).GetField(
                "s_SharedFailOpenCoverageExtent",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.That(coverageField, Is.Not.Null);
            coverageField.SetValue(null, expandedExtent);
            Assert.That(RadialRendererBoundsRegistry.SharedFailOpenCount, Is.EqualTo(1));
            AssertBoundsContain(renderer.bounds, expandedWorld);
            Assert.That(renderer.bounds.center, Is.EqualTo(nativeWorld.center));

            RadialGlobalRenderSystem.ResetForSceneTopologyChangeForTesting();

            Assert.That(RadialRendererBoundsRegistry.SharedFailOpenCount, Is.Zero);
            Assert.That(renderer.bounds, Is.EqualTo(nativeWorld),
                "Scene境界では前Sceneの巨大な共有BoundsをAuthoring Boundsへ戻す必要があります。");
            Assert.That(
                RadialGlobalRenderSystem.TryBuildCurrentSharedFailOpenWorldBounds(
                    out Bounds resetWorld),
                Is.True);
            Assert.That(resetWorld.extents.x,
                Is.EqualTo(Omni.Logical.PhysicalSafety.Limit + 8f).Within(0.001f),
                "遠距離Cameraが拡張したcoverageを次Sceneへ持ち越してはいけません。");
        }

        [Test]
        public void EditorSceneOpenAndClose_UseSceneTopologyResetInsteadOfDirtyOnly()
        {
            string root = System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.dataPath, "../"));
            string source = System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs"));

            StringAssert.Contains(
                "EditorSceneManager.sceneOpened += OnEditorSceneOpened", source);
            StringAssert.Contains(
                "EditorSceneManager.sceneClosed += OnEditorSceneClosed", source);
            StringAssert.Contains(
                "private static void OnEditorSceneOpened", source);
            StringAssert.Contains(
                "private static void OnEditorSceneClosed", source);
            StringAssert.DoesNotContain(
                "EditorSceneManager.sceneOpened += (_, _) => MarkDirty()", source);
        }

        [Test]
        public void SharedFailOpenBounds_CustomLocalCenterIsValidatedButNeverOverwritten()
        {
            MeshRenderer renderer =
                CreateMeshRenderer("Fast_CustomBoundsCenter", CreateMesh(), CreateRadialMaterial());
            float safeOffset = Omni.Logical.PhysicalSafety.Limit * 0.25f;
            Bounds source = new Bounds(
                new Vector3(safeOffset, -safeOffset * 0.5f, safeOffset * 0.125f),
                new Vector3(2f, 4f, 6f));
            renderer.localBounds = source;

            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformCandidate(renderer), Is.True);
            float coverageExtent = Omni.Logical.PhysicalSafety.Limit + 8f;
            Assert.That(
                RadialGlobalRenderSystem.TryBuildSharedFailOpenWorldBounds(
                    coverageExtent, out Bounds world),
                Is.True);
            Assert.That(
                RadialRendererBoundsRegistry.TryApplySharedFailOpen(renderer, in world),
                Is.True);
            Assert.That(renderer.localBounds, Is.EqualTo(source),
                "persistent world Boundsは安全性判定に使ったcustom local正本を変更してはいけません。");
            float limit = Omni.Logical.PhysicalSafety.Limit - 1f;
            Assert.That(world.Contains(new Vector3(limit, limit, limit)), Is.True);
            Assert.That(world.Contains(new Vector3(-limit, -limit, -limit)), Is.True);
            RadialRendererBoundsRegistry.RestoreSharedFailOpen(renderer);
            Assert.That(renderer.localBounds, Is.EqualTo(source));

            renderer.localBounds = new Bounds(
                Vector3.one * (Omni.Logical.PhysicalSafety.Limit * 4f), Vector3.one);
            Assert.That(RadialGlobalRenderSystem.IsFastUnityTransformCandidate(renderer), Is.False,
                "生成中心と異なるmesh.boundsだけを検証してsafe判定してはいけません。");
            Assert.That(
                RadialGlobalRenderSystem.TryBuildSharedFailOpenWorldBounds(
                    coverageExtent, out _),
                Is.True,
                "Camera coverage Boundsの生成可否とRenderer local安全性判定を混同してはいけません。");
        }
        [Test]
        public void HlslFastPath_UsesNativeObjectMatrixAndExplicitCameraGate()
        {
            string root = System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.dataPath, "../"));
            string inject = System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"));
            string hooks = System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl"));
            StringAssert.Contains("_OmniRadialCamera_State", inject);
            StringAssert.Contains("TransformObjectToWorld(positionOS)", inject);
            StringAssert.Contains("OmniRadialUsesSharedUnityTransform", inject);
            StringAssert.Contains("OmniRadialUsesAnyTransform()", hooks);
            // r62 以降、無効時の戻り先は precise 修飾子付きの OmniRadialInvariantObjectClip で、
            // 定義は TransformObjectToHClip(positionOS)（Unity native object matrix）そのものです。
            StringAssert.Contains("return OmniRadialInvariantObjectClip(positionOS);", hooks,
                "disabled shared packetはUnity native object matrix経路へ戻る必要があります。");
            Assert.That(
                Regex.IsMatch(inject,
                    @"float4\s+OmniRadialInvariantObjectClip\(float3 positionOS\)\s*\{[^}]*TransformObjectToHClip\(positionOS\)"),
                Is.True,
                "無効時の戻り先はUnity標準のTransformObjectToHClipでなければいけません。");
            StringAssert.Contains(
                "OmniRadialObjectMappedRelativeFromSample(positionOS, sample)", hooks);
            Assert.That(
                Regex.Matches(hooks, "OmniRadialObjectSample\\(positionOS\\)").Count,
                Is.EqualTo(1), "保存済みsampleを同一vertex内で再計算してはいけません。");

            string global = System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Assets/Omni/Core/Runtime/Render/RadialGlobalRenderSystem.cs"));
            string proxy = System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Assets/Omni/Core/Runtime/Render/Logical/RenderProxyRegistry.cs"));
            int begin = global.IndexOf("private static void OnBeginCameraRenderingCore", System.StringComparison.Ordinal);
            int end = global.IndexOf("private static void ApplyMaterialCompatibility", begin, System.StringComparison.Ordinal);
            Assert.That(begin, Is.GreaterThanOrEqualTo(0));
            Assert.That(end, Is.GreaterThan(begin));
            string hotPath = global.Substring(begin, end - begin);
            StringAssert.Contains("for (int i = s_PreciseTargets.Count", hotPath);
            StringAssert.Contains(
                "for (int i = s_SharedUnityTransformBoundsTargets.Count - 1", hotPath,
                "Camera別mapped Boundsは透明物/Local Particleの小集合だけを走査する必要があります。");
            StringAssert.DoesNotContain("for (int i = s_Targets.Count", hotPath,
                "Camera callbackがfastを含む全Renderer集合へ戻ってはいけません。");
            StringAssert.DoesNotContain("for (int i = s_FastUnityTransformTargets.Count", hotPath,
                "opaque fast集合をCameraごとに走査してはいけません。");
            StringAssert.DoesNotContain("BigInteger", hotPath,
                "shared transient hot-pathへ多倍長演算を持ち込んではいけません。");
            StringAssert.DoesNotContain("RadialDistanceBounds.TryGetRange", hotPath,
                "shared transient hot-pathでLogical AABB全評価へ戻ってはいけません。");
            StringAssert.Contains("TryBuildSharedTransientWorldBounds", hotPath);

            int sharedLoop = hotPath.IndexOf(
                "for (int i = s_SharedUnityTransformBoundsTargets.Count - 1",
                System.StringComparison.Ordinal);
            int sharedLayerGate = hotPath.IndexOf(
                "IsRendererLayerVisibleToCamera(camera, sharedRenderer)",
                sharedLoop,
                System.StringComparison.Ordinal);
            int sharedBoundsBuild = hotPath.IndexOf(
                "TryBuildSharedTransientWorldBounds",
                sharedLoop,
                System.StringComparison.Ordinal);
            Assert.That(sharedLayerGate, Is.GreaterThan(sharedLoop));
            Assert.That(sharedLayerGate, Is.LessThan(sharedBoundsBuild),
                "共有Bounds対象もLayer不一致ならBounds生成より前に除外する必要があります。");

            int preciseLoop = hotPath.IndexOf(
                "for (int i = s_PreciseTargets.Count",
                System.StringComparison.Ordinal);
            int preciseLayerGate = hotPath.IndexOf(
                "IsRendererLayerVisibleToCamera(camera, r)",
                preciseLoop,
                System.StringComparison.Ordinal);
            int precisePoseResolve = hotPath.IndexOf(
                "TryResolveRenderState",
                preciseLoop,
                System.StringComparison.Ordinal);
            Assert.That(preciseLayerGate, Is.GreaterThan(preciseLoop));
            Assert.That(preciseLayerGate, Is.LessThan(precisePoseResolve),
                "Layer不一致Rendererは多倍長Logical pose評価より前に除外する必要があります。");
            StringAssert.Contains("in cachedSafety", hotPath,
                "複数CameraでCamera非依存の安全性評価を再実行してはいけません。");

            int compatibilityBegin = global.IndexOf(
                "private static void ApplyMaterialCompatibility",
                System.StringComparison.Ordinal);
            int rendererHideBegin = global.IndexOf(
                "private static bool HideRendererForCamera(",
                compatibilityBegin,
                System.StringComparison.Ordinal);
            int terrainHideBegin = global.IndexOf(
                "private static bool HideTerrainForCamera(",
                rendererHideBegin,
                System.StringComparison.Ordinal);
            int compatibilityEnd = global.IndexOf(
                "private static bool RequiresDedicatedWorldSpaceConversion",
                terrainHideBegin,
                System.StringComparison.Ordinal);
            Assert.That(rendererHideBegin, Is.GreaterThan(compatibilityBegin));
            Assert.That(terrainHideBegin, Is.GreaterThan(rendererHideBegin));
            Assert.That(compatibilityEnd, Is.GreaterThan(terrainHideBegin));
            string rendererHide = global.Substring(
                rendererHideBegin, terrainHideBegin - rendererHideBegin);
            string terrainHide = global.Substring(
                terrainHideBegin, compatibilityEnd - terrainHideBegin);
            StringAssert.Contains("Camera camera", rendererHide);
            StringAssert.Contains(
                "IsRendererLayerVisibleToCamera(camera, renderer)", rendererHide,
                "互換性非表示の入口でもCamera Layerを必ず検証する必要があります。");
            StringAssert.Contains("Camera camera", terrainHide);
            StringAssert.Contains(
                "IsTerrainLayerVisibleToCamera(camera, terrain)", terrainHide,
                "Terrain互換性非表示の入口でもCamera Layerを必ず検証する必要があります。");
            StringAssert.DoesNotContain("TryBuildSharedFailOpenLocalBounds", global);
            StringAssert.DoesNotContain("TryBuildFastFailOpenLocalBounds", global);

            int packetFactoryBegin = global.IndexOf(
                "internal static bool TryCreateSharedCameraPacket",
                System.StringComparison.Ordinal);
            int packetFactoryEnd = global.IndexOf(
                "private static SharedCameraPacket CreateDisabledSharedCameraPacket",
                packetFactoryBegin,
                System.StringComparison.Ordinal);
            Assert.That(packetFactoryBegin, Is.GreaterThanOrEqualTo(0));
            Assert.That(packetFactoryEnd, Is.GreaterThan(packetFactoryBegin));
            string packetFactory = global.Substring(
                packetFactoryBegin, packetFactoryEnd - packetFactoryBegin);
            StringAssert.Contains(
                "s_SharedUnityTransformBoundsTargets.Count > 0", packetFactory,
                "shared-only Sceneでもcamera packetを有効化する必要があります。");

            StringAssert.Contains(
                "GetComponentsInParent<MonoBehaviour>(true, s_PoseProviderScratch)", global);
            StringAssert.DoesNotContain("MonoBehaviour[] behaviours", global);
            int warningStart = global.IndexOf(
                "private static void WarnCompatibilityOnce", System.StringComparison.Ordinal);
            int warningReservation = global.IndexOf(
                "s_CompatibilityWarnings.Add(context.GetEntityId())",
                warningStart,
                System.StringComparison.Ordinal);
            int warningKindReservation = global.IndexOf(
                "s_CompatibilityWarningKinds.Add(warningKind)",
                warningStart,
                System.StringComparison.Ordinal);
            int warningMessageBuild = global.IndexOf(
                "BuildCompatibilityWarningMessage(context, warningKind)",
                warningStart,
                System.StringComparison.Ordinal);
            Assert.That(warningReservation, Is.GreaterThan(warningStart));
            Assert.That(warningKindReservation, Is.GreaterThan(warningReservation));
            Assert.That(warningMessageBuild, Is.GreaterThan(warningKindReservation),
                "種類ごとの既報判定より前に翻訳済み警告messageを生成してはいけません。");
            StringAssert.Contains("LogOption.NoStacktrace", global);
            StringAssert.Contains("TryPrepareCameraDependentPose", hotPath);
            StringAssert.Contains("s_NeutralizedButSafeWarningScenes", proxy);
            StringAssert.DoesNotContain("s_NeutralizedButSafeWarnings", proxy);
            StringAssert.Contains(
                "Debug.LogFormat(LogType.Warning,LogOption.NoStacktrace,source",
                proxy);
            StringAssert.Contains(
                "if(!hasPrecomputedSafety&&",
                proxy,
                "Camera非依存段階で安全性を評価済みなら、CameraごとにMesh/Boundsを再取得してはいけません。");
            StringAssert.Contains(
                "mesh==null||mesh.vertexCount==0||text.havePropertiesChanged",
                proxy,
                "生成済みTextMeshPro MeshをCamera callbackごとに強制再生成してはいけません。");

            int tmpLookup = proxy.IndexOf(
                "TextMeshPro text=source.GetComponent<TextMeshPro>()",
                System.StringComparison.Ordinal);
            int tmpDirtyGate = proxy.IndexOf(
                "mesh==null||mesh.vertexCount==0||text.havePropertiesChanged",
                tmpLookup,
                System.StringComparison.Ordinal);
            int tmpForceMeshUpdate = proxy.IndexOf(
                "text.ForceMeshUpdate(ignoreActiveState:true,forceTextReparsing:false)",
                tmpLookup,
                System.StringComparison.Ordinal);
            Assert.That(tmpLookup, Is.GreaterThanOrEqualTo(0));
            Assert.That(tmpDirtyGate, Is.GreaterThan(tmpLookup));
            Assert.That(tmpForceMeshUpdate, Is.GreaterThan(tmpDirtyGate),
                "ForceMeshUpdateは未生成/dirty判定の後にだけ置く必要があります。");

            Assert.That(OmniPerformanceMarkers.RadialFastCandidatesCounterName, Is.Not.Empty);
            Assert.That(OmniPerformanceMarkers.RadialFastWarmupWritesCounterName, Is.Not.Empty);
            Assert.That(OmniPerformanceMarkers.RadialPreciseFallbackCounterName, Is.Not.Empty);
            Assert.That(OmniPerformanceMarkers.RadialSharedPacketWritesCounterName, Is.Not.Empty);
        }

        private Mesh CreateMesh()
        {
            var mesh = new Mesh
            {
                name = "FastPathTestMesh",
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

        private MeshRenderer CreateMeshRenderer(string name, Mesh mesh, Material material)
        {
            var gameObject = new GameObject(name);
            m_Objects.Add(gameObject);
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        /// <summary>写像は Smooth Log（S = 1）だけなので、Camera どうしの写像の違いは View Scale（M）で作ります。</summary>
        private Camera CreateOwnerCamera(string name, float viewScale = 1f)
        {
            var gameObject = new GameObject(name);
            m_Objects.Add(gameObject);
            Camera camera = gameObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;
            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.SetViewScale(viewScale);
            return camera;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static void AssertWorldExtentsContain(Vector3 extents, float required)
        {
            Assert.That(extents.x, Is.GreaterThanOrEqualTo(required * 0.999f));
            Assert.That(extents.y, Is.GreaterThanOrEqualTo(required * 0.999f));
            Assert.That(extents.z, Is.GreaterThanOrEqualTo(required * 0.999f));
        }
    }
}
