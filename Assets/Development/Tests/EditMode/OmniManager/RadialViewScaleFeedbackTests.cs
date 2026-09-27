using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ViewSnapshot = Omni.Rendering.Radial.ViewSnapshot;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Terminal の OctaveStep 往復で hardware near が入力 View Scale へ再入力されないことを検証します。</summary>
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

        /// <summary>hardware near は Step で変わっても、元 Camera near 由来の M は入力設定・CPU・GPUで共通のままです。</summary>
        [Test]
        public void OctaveRoundTrip_PreservesAuthoredScaleAndConservativeNear()
        {
            Camera camera = CreateCamera("ViewScaleRoundTrip", .2f, "0.3", out RadialCamera driver);
            float expectedLog2Scale = driver.EffectiveLog2ViewScale;
            float originalNear = camera.nearClipPlane;
            float originalFar = camera.farClipPlane;
            Matrix4x4 originalProjection = camera.projectionMatrix;
            ulong lastRevision = 0;
            var appliedNear = new List<float>();
            foreach (float step in new[] { .01f, 1f, .01f })
            {
                driver.octaveStep = step;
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
            Assert.That(appliedNear[0], Is.Not.EqualTo(appliedNear[1]), "Step の効果を無効化してはなりません。");
            Assert.That(appliedNear[2], Is.EqualTo(appliedNear[0]));
            Assert.That(driver.autoRadialScale, Is.True, "Smooth の検証で autoScale を無効化してはいけません。");
        }

        /// <summary>A/B/A の一時 projection が別 Camera の入力 M に漏れず、restore 後の新しい authored near を取り込めます。</summary>
        [Test]
        public void InterleavedCameras_PreserveOwnScaleAndReleaseSavedNear()
        {
            Camera cameraA = CreateCamera("ViewScale_A", .2f, "0.3", out RadialCamera driverA);
            Camera cameraB = CreateCamera("ViewScale_B", .8f, "2", out RadialCamera driverB);
            driverA.octaveStep = .01f;
            driverB.octaveStep = 1f;
            float scaleA = driverA.EffectiveLog2ViewScale;
            float scaleB = driverB.EffectiveLog2ViewScale;
            ViewSnapshot firstA = ApplyAndAssert(cameraA, driverA, scaleA);
            ViewSnapshot firstB = ApplyAndAssert(cameraB, driverB, scaleB);
            Assert.That(driverA.EffectiveLog2ViewScale, Is.EqualTo(scaleA).Within(1e-6f));
            ViewSnapshot secondA = ApplyAndAssert(cameraA, driverA, scaleA);
            Assert.That(secondA.FrameRevision, Is.GreaterThan(firstA.FrameRevision));
            Assert.That(secondA.RenderNearClip, Is.EqualTo(firstA.RenderNearClip));
            Assert.That(cameraB.nearClipPlane, Is.EqualTo(firstB.RenderNearClip));
            Assert.That(driverB.EffectiveLog2ViewScale, Is.EqualTo(scaleB).Within(1e-6f));

            RadialGlobalRenderSystem.RestoreCameraOverrides(cameraA);
            Assert.That(cameraA.nearClipPlane, Is.EqualTo(.2f));
            Assert.That(driverA.EffectiveLog2ViewScale, Is.EqualTo(scaleA).Within(1e-6f));
            Assert.That(cameraB.nearClipPlane, Is.EqualTo(firstB.RenderNearClip));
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
            driver.mode = RadialMode.SmoothLinearLog;
            driver.autoRadialScale = true;
            Assert.That(Omni.Logical.Scalar.TryParse(logicalNear, out Omni.Logical.Scalar near), Is.True);
            driver.nearClip = near;
            return camera;
        }

        private static ViewSnapshot ApplyAndAssert(Camera camera, RadialCamera driver, float authoredLog2Scale)
        {
            var expectedSettings = new RadialSettings(driver.mode, driver.EffectiveRadialScale,
                driver.linearRadius, authoredLog2Scale, driver.EffectiveFarClip);
            Assert.That(Omni.Logical.NearClipMath.TryGetPerspectiveCosMinAngle(
                camera.fieldOfView, camera.aspect, out float cosMin), Is.True);
            Assert.That(Omni.Logical.NearClipMath.TryGetSafeRenderNear(
                in expectedSettings, driver.EffectiveNearClip, cosMin, out float expectedHardwareNear), Is.True);
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Assert.That(RadialViewRegistry.TryGetCurrent(camera.GetEntityId(), out ViewSnapshot snapshot), Is.True);
            Assert.That(snapshot.IsRadialActive, Is.True);
            Assert.That(snapshot.ViewId, Is.EqualTo(camera.GetEntityId()));
            Assert.That(snapshot.CameraInstanceId, Is.EqualTo(camera.GetEntityId()));
            {
                Assert.That(snapshot.GpuFrame.RadialScale, Is.EqualTo(driver.octaveStep));
                Assert.That(driver.EffectiveLog2ViewScale, Is.EqualTo(authoredLog2Scale).Within(1e-6f),
                    "一時 hardware near を入力 M へ再入力しています。");
                Assert.That(snapshot.Settings.Log2ViewScale, Is.EqualTo(authoredLog2Scale).Within(1e-6f), "CPU 設定の入力 M。");
                Assert.That(snapshot.GpuFrame.Log2ViewScale, Is.EqualTo(authoredLog2Scale).Within(1e-6f), "GPU frame の入力 M。");
                Assert.That(snapshot.Settings.Log2ViewScale, Is.EqualTo(snapshot.GpuFrame.Log2ViewScale));
                Assert.That(Shader.GetGlobalFloat("_RadialGlobal_Log2ViewScale"), Is.EqualTo(authoredLog2Scale).Within(1e-6f));
                Assert.That(snapshot.RenderNearClip, Is.EqualTo(expectedHardwareNear).Within(expectedHardwareNear * 2e-6f));
                Assert.That(camera.nearClipPlane, Is.EqualTo(snapshot.RenderNearClip), "同期 hardware near 自体は維持します。");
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
}
