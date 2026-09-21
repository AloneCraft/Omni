using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 基準カメラ（Observer）描画で使用するcamera-relative GPU frameを検証します。
    /// 描画カメラの絶対float位置やworldToCameraMatrixを上書きせず、Logicalな
    /// <c>eye - warpCenter</c>だけを仮数・指数でGPUへ配布する契約です。
    /// </summary>
    [TestFixture]
    public sealed class RadialGlobalRenderSystemObserverEyeTests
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
        public void OwnerAndSelfCentered_EyeRelativeIsZero()
        {
            RadialCamera driver = CreateDriver(new Vector3(1f, 2f, 3f), linearRadius: 10f);
            Camera owner = driver.GetComponent<Camera>();
            RadialWarpSource ownerSource = RadialWarpSource.Owner(driver);
            Omni.Logical.SceneViewRenderContext noContext = Omni.Logical.SceneViewRenderContext.None;

            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                owner, in ownerSource, in noContext, identity: false,
                out RadialGlobalRenderSystem.WarpParameters ownerParameters));
            Assert.That(ownerParameters.EyeRelative, Is.EqualTo(Vector4.zero));
            Assert.That(ownerParameters.EyeRelativeExponent, Is.EqualTo(0f));

            // 自己中心Scene Viewはdriverが別Transformでも意味として eye=center です。
            Camera selfCenteredEye = CreateEye(new Vector3(-8f, 9f, 10f));
            RadialWarpSource selfCenteredSource =
                RadialWarpSource.SelfCentered(driver, applyShellCulling: true);
            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                selfCenteredEye, in selfCenteredSource, in noContext, identity: false,
                out RadialGlobalRenderSystem.WarpParameters selfCenteredParameters));
            Assert.That(selfCenteredParameters.EyeRelative, Is.EqualTo(Vector4.zero));
            Assert.That(selfCenteredParameters.EyeRelativeExponent, Is.EqualTo(0f));
        }

        [Test]
        public void Observer_EyeRelativeEncodesDifferenceWithoutFloatWorldRecovery()
        {
            RadialCamera driver = CreateDriver(Vector3.zero, linearRadius: 10f);
            Omni.Logical.Transform driverPose = driver.gameObject.AddComponent<Omni.Logical.Transform>();
            driverPose.LocalPosition = Vector("100000000000000000000", "-200000000000000000000", "300000000000000000000");

            Camera eye = CreateEye(Vector3.zero);
            Omni.Logical.Transform eyePose = eye.gameObject.AddComponent<Omni.Logical.Transform>();
            eyePose.LocalPosition = Vector("100000000000000000001", "-200000000000000000002", "300000000000000000003");

            RadialWarpSource observerSource = RadialWarpSource.Observer(driver);
            Omni.Logical.SceneViewRenderContext noContext = Omni.Logical.SceneViewRenderContext.None;
            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                eye, in observerSource, in noContext, identity: false,
                out RadialGlobalRenderSystem.WarpParameters parameters));

            Vector3 decoded = Decode(parameters.EyeRelative, parameters.EyeRelativeExponent);
            Assert.That(decoded.x, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(decoded.y, Is.EqualTo(-2f).Within(1e-5f));
            Assert.That(decoded.z, Is.EqualTo(3f).Within(1e-5f));
            Assert.That(parameters.EyeRelativeExponent, Is.LessThanOrEqualTo(2f),
                "巨大な共通平行移動をpacketの指数へ混入させてはいけません。");
        }

        [Test]
        public void ComparisonObserver_KeepsSceneViewEyeInPhysicalSpace()
        {
            RadialCamera driver = CreateDriver(Vector3.zero, linearRadius: 10f);
            Camera eye = CreateEye(Vector3.zero);
            RadialWarpSource source = RadialWarpSource.Observer(
                driver,
                includeUnwarpedCullingVolume: true);
            Omni.Logical.Position3 center = Position("0", "0", "0");
            Omni.Logical.Position3 logicalEye = Position("100", "-200", "300");

            var comparisonContext = new Omni.Logical.SceneViewRenderContext(
                center,
                Vector3.zero,
                isComparisonMode: true,
                logicalEye);
            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                eye, in source, in comparisonContext, identity: false,
                out RadialGlobalRenderSystem.WarpParameters comparison));

            Assert.That(comparison.EyeRelative.w, Is.EqualTo(-1f),
                "Comparison Scene View eye must remain in physical space.");
            Vector3 decodedComparison = Decode(
                comparison.EyeRelative,
                comparison.EyeRelativeExponent);
            Assert.That(decodedComparison.x, Is.EqualTo(100f).Within(1e-5f));
            Assert.That(decodedComparison.y, Is.EqualTo(-200f).Within(1e-5f));
            Assert.That(decodedComparison.z, Is.EqualTo(300f).Within(1e-5f));

            var regularContext = new Omni.Logical.SceneViewRenderContext(
                center,
                Vector3.zero,
                isComparisonMode: false,
                logicalEye);
            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                eye, in source, in regularContext, identity: false,
                out RadialGlobalRenderSystem.WarpParameters regular));
            Assert.That(regular.EyeRelative.w, Is.EqualTo(0f),
                "A regular observer keeps the radial-mapped eye contract.");
        }

        [Test]
        public void ViewRows_UseOnlyCameraRotationAndUnityZFlip()
        {
            Camera eye = CreateEye(new Vector3(17f, -23f, 31f));
            eye.transform.rotation = Quaternion.Euler(17f, -41f, 29f);

            RadialWarpSource source = RadialWarpSource.None;
            Omni.Logical.SceneViewRenderContext noContext = Omni.Logical.SceneViewRenderContext.None;
            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                eye, in source, in noContext, identity: true,
                out RadialGlobalRenderSystem.WarpParameters before));

            Matrix4x4 expected = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.Rotate(Quaternion.Inverse(eye.transform.rotation));
            AssertRow(before.ViewRow0, expected.GetRow(0));
            AssertRow(before.ViewRow1, expected.GetRow(1));
            AssertRow(before.ViewRow2, expected.GetRow(2));

            // 位置だけを巨大に変えてもtranslation-freeなViewRowsは変化しません。
            eye.transform.position = new Vector3(1.0e20f, -2.0e20f, 3.0e20f);
            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                eye, in source, in noContext, identity: true,
                out RadialGlobalRenderSystem.WarpParameters after));
            AssertRow(after.ViewRow0, before.ViewRow0);
            AssertRow(after.ViewRow1, before.ViewRow1);
            AssertRow(after.ViewRow2, before.ViewRow2);
        }

        [Test]
        public void Observer_ViewRowsUseObserverRotationAndIgnoreSourceRotation()
        {
            RadialCamera driver = CreateDriver(new Vector3(4f, 5f, 6f), linearRadius: 10f);
            driver.transform.rotation = Quaternion.Euler(73f, -121f, 38f);
            Camera observer = CreateEye(new Vector3(17f, -23f, 31f));
            observer.transform.rotation = Quaternion.Euler(-19f, 47f, -11f);
            RadialWarpSource source = RadialWarpSource.Observer(driver);
            Omni.Logical.SceneViewRenderContext noContext =
                Omni.Logical.SceneViewRenderContext.None;

            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                observer, in source, in noContext, identity: false,
                out RadialGlobalRenderSystem.WarpParameters before));
            Matrix4x4 expected = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.Rotate(Quaternion.Inverse(observer.transform.rotation));
            AssertRow(before.ViewRow0, expected.GetRow(0));
            AssertRow(before.ViewRow1, expected.GetRow(1));
            AssertRow(before.ViewRow2, expected.GetRow(2));

            driver.transform.rotation = Quaternion.Euler(-33f, 14f, 166f);
            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                observer, in source, in noContext, identity: false,
                out RadialGlobalRenderSystem.WarpParameters afterSourceRotation));
            AssertRow(afterSourceRotation.ViewRow0, before.ViewRow0);
            AssertRow(afterSourceRotation.ViewRow1, before.ViewRow1);
            AssertRow(afterSourceRotation.ViewRow2, before.ViewRow2);

            observer.transform.rotation = Quaternion.Euler(31f, -62f, 24f);
            Assert.IsTrue(RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                observer, in source, in noContext, identity: false,
                out RadialGlobalRenderSystem.WarpParameters afterObserverRotation));
            Matrix4x4 movedExpected = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.Rotate(Quaternion.Inverse(observer.transform.rotation));
            AssertRow(afterObserverRotation.ViewRow0, movedExpected.GetRow(0));
            AssertRow(afterObserverRotation.ViewRow1, movedExpected.GetRow(1));
            AssertRow(afterObserverRotation.ViewRow2, movedExpected.GetRow(2));
            Assert.That(afterObserverRotation.ViewRow0, Is.Not.EqualTo(before.ViewRow0));
        }

        private RadialCamera CreateDriver(Vector3 position, float linearRadius)
        {
            var gameObject = new GameObject("Observer Eye Test Driver");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = position;

            gameObject.AddComponent<Camera>();
            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            driver.mode = RadialMode.ThresholdLinearLog;
            driver.autoRadialScale = true;
            driver.linearRadius = linearRadius;
            return driver;
        }

        private Camera CreateEye(Vector3 position)
        {
            var gameObject = new GameObject("Observer Eye Test Camera");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = position;
            return gameObject.AddComponent<Camera>();
        }

        private static Omni.Logical.Vector3 Vector(string x, string y, string z) =>
            new(Parse(x), Parse(y), Parse(z));

        private static Omni.Logical.Position3 Position(string x, string y, string z) =>
            new(new Omni.Logical.Vector3(Parse(x), Parse(y), Parse(z)));

        private static Omni.Logical.Scalar Parse(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True, text);
            return value;
        }

        private static Vector3 Decode(Vector4 mantissa, float exponent)
        {
            float scale = Mathf.Pow(2f, exponent);
            return new Vector3(mantissa.x * scale, mantissa.y * scale, mantissa.z * scale);
        }

        private static void AssertRow(Vector4 actual, Vector4 expected)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(1e-6f));
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(1e-6f));
            Assert.That(actual.z, Is.EqualTo(expected.z).Within(1e-6f));
            Assert.That(actual.w, Is.EqualTo(0f));
        }
    }
}
