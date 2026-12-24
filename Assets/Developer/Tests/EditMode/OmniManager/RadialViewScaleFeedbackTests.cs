using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using ViewSnapshot = Omni.Rendering.Radial.ViewSnapshot;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>描画のたびの hardware near の一時上書きが、入力 View Scale へ再入力されないことを検証します。</summary>
    [TestFixture]
    public sealed class RadialViewScaleFeedbackTests
    {
        private readonly List<Camera> cameras = new();
        private bool saved;
        private bool warpEnabled;
        private bool useCulling;
        private bool disableCulling;
        private float globalLog2Scale;
        private Func<Camera, RadialWarpSource> driverProvider;
        private Func<Camera, Omni.Logical.SceneViewRenderContext> contextProvider;
        private Func<Camera, float> farProvider;

        [SetUp]
        public void SetUp()
        {
            warpEnabled = RadialGlobalRenderSystem.WarpEnabled;
            useCulling = Omni.Logical.OmniCullingDebug.UseCulling;
            disableCulling = Omni.Logical.OmniCullingDebug.DisableCulling;
            driverProvider = RadialGlobalRenderSystem.SceneViewDriverProvider;
            contextProvider = RadialGlobalRenderSystem.SceneViewContextProvider;
            farProvider = RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider;
            globalLog2Scale = Shader.GetGlobalFloat("_RadialGlobal_Log2ViewScale");
            saved = true;
            RadialGlobalRenderSystem.WarpEnabled = true;
            Omni.Logical.OmniCullingDebug.UseCulling = true;
            Omni.Logical.OmniCullingDebug.DisableCulling = false;
            RadialGlobalRenderSystem.SceneViewDriverProvider = null;
            RadialGlobalRenderSystem.SceneViewContextProvider = null;
            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider = null;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Camera camera in cameras)
            {
                if (camera == null)
                {
                    continue;
                }
                RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
                RadialViewRegistry.Remove(camera.GetEntityId());
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }
            cameras.Clear();
            if (saved)
            {
                RadialGlobalRenderSystem.SceneViewDriverProvider = driverProvider;
                RadialGlobalRenderSystem.SceneViewContextProvider = contextProvider;
                RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider = farProvider;
                RadialGlobalRenderSystem.WarpEnabled = warpEnabled;
                Omni.Logical.OmniCullingDebug.UseCulling = useCulling;
                Omni.Logical.OmniCullingDebug.DisableCulling = disableCulling;
                Shader.SetGlobalFloat("_RadialGlobal_Log2ViewScale", globalLog2Scale);
            }
        }

        /// <summary>
        /// 描画のたびに hardware near を一時的に上書きしても、元 Camera near 由来の M は入力設定・CPU・GPUで共通のままで、
        /// 同じ設定なら毎回同じ安全側の near になります（写像は S = 1 の Smooth Log だけ）。
        /// </summary>
        [Test]
        public void RepeatedApply_PreservesAuthoredScaleAndConservativeNear()
        {
            Camera camera = CreateCamera("ViewScaleRoundTrip", .2f, "0.3", out RadialCamera driver);
            float expectedLog2Scale = driver.EffectiveLog2ViewScale;
            float originalNear = camera.nearClipPlane;
            float originalFar = camera.farClipPlane;
            Matrix4x4 originalProjection = camera.projectionMatrix;
            ulong lastRevision = 0;
            var appliedNear = new List<float>();
            for (int round = 0; round < 3; round++)
            {
                ViewSnapshot snapshot = ApplyAndAssert(camera, driver, expectedLog2Scale);
                Assert.That(snapshot.FrameRevision, Is.GreaterThan(lastRevision));
                lastRevision = snapshot.FrameRevision;
                appliedNear.Add(snapshot.RenderNearClip);
                RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
                Assert.That(camera.nearClipPlane, Is.EqualTo(originalNear));
                Assert.That(camera.farClipPlane, Is.EqualTo(originalFar));
                Assert.That(driver.EffectiveLog2ViewScale, Is.EqualTo(expectedLog2Scale).Within(1e-6f));
                AssertMatrixEqual(camera.projectionMatrix, originalProjection);
            }
            Assert.That(appliedNear[0], Is.Not.EqualTo(originalNear), "Smooth Log では安全側の near へ上書きします。");
            Assert.That(appliedNear[1], Is.EqualTo(appliedNear[0]));
            Assert.That(appliedNear[2], Is.EqualTo(appliedNear[0]));
        }

        /// <summary>A/B/A の一時 projection が別 Camera の入力 M に漏れず、restore 後の新しい authored near を取り込めます。</summary>
        [Test]
        public void InterleavedCameras_PreserveOwnScaleAndReleaseSavedNear()
        {
            Camera cameraA = CreateCamera("ViewScale_A", .2f, "0.3", out RadialCamera driverA);
            Camera cameraB = CreateCamera("ViewScale_B", .8f, "2", out RadialCamera driverB);
            float scaleA = driverA.EffectiveLog2ViewScale;
            float scaleB = driverB.EffectiveLog2ViewScale;
            ViewSnapshot firstA = ApplyAndAssert(cameraA, driverA, scaleA);
            ViewSnapshot firstB = ApplyAndAssert(cameraB, driverB, scaleB);
            Assert.That(driverA.EffectiveLog2ViewScale, Is.EqualTo(scaleA).Within(1e-6f));
            ViewSnapshot secondA = ApplyAndAssert(cameraA, driverA, scaleA);
            Assert.That(secondA.FrameRevision, Is.GreaterThan(firstA.FrameRevision));
            Assert.That(secondA.RenderNearClip, Is.EqualTo(firstA.RenderNearClip));
            Assert.That(firstB.RenderNearClip, Is.LessThan(.8f), "B は写像の near が作者の near より手前にある例です。");
            Assert.That(cameraB.nearClipPlane, Is.EqualTo(.8f));
            Assert.That(RadialClipObservation.CullingNear(cameraB), Is.EqualTo(firstB.RenderNearClip).Within(1e-4f));
            Assert.That(driverB.EffectiveLog2ViewScale, Is.EqualTo(scaleB).Within(1e-6f));

            RadialGlobalRenderSystem.RestoreCameraOverrides(cameraA);
            Assert.That(cameraA.nearClipPlane, Is.EqualTo(.2f));
            Assert.That(driverA.EffectiveLog2ViewScale, Is.EqualTo(scaleA).Within(1e-6f));
            Assert.That(RadialClipObservation.CullingNear(cameraB), Is.EqualTo(firstB.RenderNearClip).Within(1e-4f));
            cameraA.nearClipPlane = .4f;
            float newScaleA = driverA.EffectiveLog2ViewScale;
            Assert.That(newScaleA, Is.EqualTo(scaleA + 1f).Within(1e-6f), "解除済みの保存 near を使い続けてはいけません。");
            ApplyAndAssert(cameraA, driverA, newScaleA);
            RadialGlobalRenderSystem.RestoreCameraOverrides(cameraA);
            Assert.That(cameraA.nearClipPlane, Is.EqualTo(.4f));
            Assert.That(driverA.EffectiveLog2ViewScale, Is.EqualTo(newScaleA).Within(1e-6f));
            RadialGlobalRenderSystem.RestoreCameraOverrides(cameraB);
            Assert.That(cameraB.nearClipPlane, Is.EqualTo(.8f));
            Assert.That(driverB.EffectiveLog2ViewScale, Is.EqualTo(scaleB).Within(1e-6f));
        }

        private Camera CreateCamera(string name, float authoredNear, string logicalNear, out RadialCamera driver)
        {
            var gameObject = new GameObject(name);
            Camera camera = gameObject.AddComponent<Camera>();
            cameras.Add(camera);
            camera.enabled = false;
            camera.cullingMask = 0;
            camera.fieldOfView = 60f;
            camera.aspect = 1768f / 1021f;
            camera.nearClipPlane = authoredNear;
            camera.farClipPlane = 3000f;
            driver = gameObject.AddComponent<RadialCamera>();
            Assert.That(Omni.Logical.Scalar.TryParse(logicalNear, out Omni.Logical.Scalar near), Is.True);
            driver.nearClip = near;
            return camera;
        }

        [Test]
        public void AutomaticFar_TracksLogicalNearAndKeepsAdditionalRequirements()
        {
            Camera camera = CreateCamera("AutomaticFar", 0.1f, "0.3", out RadialCamera driver);
            camera.farClipPlane = 100000f;
            Matrix4x4 authoredProjection = camera.projectionMatrix;
            driver.farClip = Omni.Logical.ScalarField.FromString("879847933950014400000000000");

            Assert.That(RadialGlobalRenderSystem.TryGetRadialFarRequirement(driver, out float firstFar), Is.True);
            Assert.That(firstFar, Is.EqualTo(92.32f).Within(0.02f));
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialClipObservation.AssertFar(camera, 100000f, firstFar);
            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            Assert.That(camera.farClipPlane, Is.EqualTo(100000f));
            AssertMatrixEqual(camera.projectionMatrix, authoredProjection);

            driver.nearClip = Omni.Logical.ScalarField.FromString("0.001");
            Assert.That(RadialGlobalRenderSystem.TryGetRadialFarRequirement(driver, out float secondFar), Is.True);
            Assert.That(secondFar, Is.EqualTo(100.96f).Within(0.02f));
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialClipObservation.AssertFar(camera, 100000f, secondFar);
            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);

            RadialGlobalRenderSystem.AdditionalProjectionFarRequirementProvider = item => item == camera ? 150f : 0f;
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialClipObservation.AssertFar(camera, 100000f, 150f);
            RadialGlobalRenderSystem.RestoreCameraOverrides(camera);
            driver.enabled = false;
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(camera.farClipPlane, Is.EqualTo(100000f));
        }

        private static ViewSnapshot ApplyAndAssert(Camera camera, RadialCamera driver, float authoredLog2Scale)
        {
            var expectedSettings = new RadialSettings(authoredLog2Scale, driver.EffectiveFarClip);
            Assert.That(Omni.Logical.NearClipMath.TryGetPerspectiveCosMinAngle(
                camera.fieldOfView, camera.aspect, out float cosMin), Is.True);
            Assert.That(Omni.Logical.NearClipMath.TryGetSafeRenderNear(
                in expectedSettings, driver.EffectiveNearClip, cosMin, out float expectedHardwareNear), Is.True);
            float authoredNear = camera.nearClipPlane;
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot snapshot), Is.True);
            Assert.That(snapshot.IsRadialActive, Is.True);
            Assert.That(snapshot.ViewId, Is.EqualTo(camera.GetEntityId()));
            Assert.That(snapshot.CameraInstanceId, Is.EqualTo(camera.GetEntityId()));
            {
                Assert.That(driver.EffectiveLog2ViewScale, Is.EqualTo(authoredLog2Scale).Within(1e-6f),
                    "一時 hardware near を入力 M へ再入力しています。");
                Assert.That(snapshot.Settings.Log2ViewScale, Is.EqualTo(authoredLog2Scale).Within(1e-6f), "CPU 設定の入力 M。");
                Assert.That(snapshot.GpuFrame.Log2ViewScale, Is.EqualTo(authoredLog2Scale).Within(1e-6f), "GPU frame の入力 M。");
                Assert.That(snapshot.Settings.Log2ViewScale, Is.EqualTo(snapshot.GpuFrame.Log2ViewScale));
                Assert.That(Shader.GetGlobalFloat("_RadialGlobal_Log2ViewScale"), Is.EqualTo(authoredLog2Scale).Within(1e-6f));
                Assert.That(snapshot.RenderNearClip, Is.EqualTo(expectedHardwareNear).Within(expectedHardwareNear * 2e-6f));
                // 自動投影は投影分離(DevelopmentDocs/Plans/RadialPhysicalShadowProjection.md)になり、Camera の near は作者の値のまま。
                // 写像の near は RenderNearClip と GPU の深度行で渡し、作者の near より手前ならカリング行列だけを写像の near まで広げる。
                Assert.That(camera.nearClipPlane, Is.EqualTo(authoredNear));
                Assert.That(RadialClipObservation.CullingNear(camera),
                    Is.EqualTo(Mathf.Min(authoredNear, snapshot.RenderNearClip)).Within(1e-4f));
                Assert.That(Omni.Logical.NearClipMath.TryGetSafeRenderNear(
                    snapshot.Settings, driver.EffectiveNearClip, cosMin, out float safeNearForPublishedMapping), Is.True);
                Assert.That(snapshot.RenderNearClip, Is.LessThanOrEqualTo(safeNearForPublishedMapping * 1.000002f),
                    "投影 near が公開された写像の安全 near より奥にあると、Logical Near より奥の角方向を切ります。");
            }
            return snapshot;
        }

        private static void AssertMatrixEqual(Matrix4x4 actual, Matrix4x4 expected)
        {
            for (int index = 0; index < 16; index++)
            {
                Assert.That(actual[index], Is.EqualTo(expected[index]).Within(1e-6f));
            }
        }
    }

    /// <summary>描画の準備をした透視 Camera の、カリングに使う範囲と Camera に見える値を確かめます。</summary>
    internal static class RadialClipObservation
    {
        internal static float CullingNear(Camera camera)
        {
            Matrix4x4 projection = CullingProjection(camera);
            return projection.m23 / (projection.m22 - 1f);
        }

        /// <summary>
        /// カリングは必ず描画用の Far を使います。Camera の Far は、主光源の影の範囲が変わらないときだけ作者の値へ戻ります。
        /// </summary>
        internal static void AssertFar(Camera camera, float authoredFar, float renderFar)
        {
            Matrix4x4 projection = CullingProjection(camera);
            Assert.That(projection.m23 / (projection.m22 + 1f), Is.EqualTo(renderFar).Within(renderFar * 1e-3f), "カリングの Far");
            float shadowDistance = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp &&
                urp.supportsMainLightShadows ? urp.shadowDistance : 0f;
            bool keepsAuthored = shadowDistance > 0f && shadowDistance <= renderFar;
            Assert.That(camera.farClipPlane, Is.EqualTo(keepsAuthored ? authoredFar : renderFar), "Camera の Far");
        }

        private static Matrix4x4 CullingProjection(Camera camera) => camera.cullingMatrix * camera.worldToCameraMatrix.inverse;
    }
}
