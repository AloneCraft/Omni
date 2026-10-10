using System;
using NUnit.Framework;
using Omni.Editor.Manager;
using UnityEngine;

namespace Omni.Editor.Tests
{
    /// <summary>
    /// 標準URP Shaderの比較Module Sceneの撮影で、3列の境界が撮影画像（640x360）の縦横比で決まることを固定します。
    /// <para>
    /// 撮影の前のCameraには出力先のRenderTextureが無く、<see cref="Camera.aspect"/>はGame Viewの大きさ（環境で変わる）になります。
    /// その縦横比で境界を投影すると、境界が3つの物体のうち端の物体の中へ入り込み、同じ大きさの3つの物体の画素数が列ごとに食い違いました
    /// （Game Viewが640x480のとき、Terrainの列が3898/5398/3898、Occlusionが5634/11000/5634。変換保証表の採点が
    /// 「identity/URP pixels ratio」で落ちていた。2026-10-09）。
    /// </para>
    /// </summary>
    public sealed class OmniStandardUrpVerificationColumnBoundaryTests
    {
        private const int CaptureWidth = 640;
        private const int CaptureHeight = 360;
        private const float FieldOfView = 52f;

        private GameObject m_CameraObject;
        private GameObject m_Root;
        private Camera m_Camera;

        [SetUp]
        public void SetUp()
        {
            m_CameraObject = new GameObject("ColumnBoundaryTestCamera") { hideFlags = HideFlags.HideAndDontSave };
            m_CameraObject.transform.position = new Vector3(0f, 2f, -5f);
            m_Camera = m_CameraObject.AddComponent<Camera>();
            m_Camera.fieldOfView = FieldOfView;
            m_Camera.nearClipPlane = 0.1f;
            m_Camera.farClipPlane = 200f;

            m_Root = new GameObject("ColumnBoundaryTestRoot") { hideFlags = HideFlags.HideAndDontSave };
            AddAnchor("Source - test", -3.2f);
            AddAnchor("Identity - test", 0f);
            AddAnchor("Omni - test", 3.2f);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Root != null) UnityEngine.Object.DestroyImmediate(m_Root);
            if (m_CameraObject != null) UnityEngine.Object.DestroyImmediate(m_CameraObject);
        }

        private void AddAnchor(string name, float x)
        {
            var anchor = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            anchor.transform.SetParent(m_Root.transform, false);
            anchor.transform.position = new Vector3(x, 1.1f, 21f);
        }

        // カメラは (0,2,-5) で +Z を向くので、アンカー（z=21）の奥行きは26。画像の横位置 = 0.5 + 0.5 * x / (26 * tan(fov/2) * aspect)。
        private static float ExpectedBoundary(float leftX, float rightX, float aspect)
        {
            float halfHeight = 26f * Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad);
            float left = 0.5f + 0.5f * leftX / (halfHeight * aspect);
            float right = 0.5f + 0.5f * rightX / (halfHeight * aspect);
            return (left + right) * 0.5f;
        }

        [Test]
        public void ColumnBoundaries_UseTheCaptureAspect_NotTheCameraAspect()
        {
            const float captureAspect = CaptureWidth / (float)CaptureHeight;
            float expectedFirst = ExpectedBoundary(-3.2f, 0f, captureAspect);
            float expectedSecond = ExpectedBoundary(0f, 3.2f, captureAspect);

            // Game Viewが4:3のとき（出力先の無いCameraの縦横比）。
            m_Camera.aspect = 4f / 3f;
            Assert.That(ExpectedBoundary(-3.2f, 0f, 4f / 3f), Is.Not.EqualTo(expectedFirst).Within(0.01f),
                "前提: Cameraの縦横比が違えば、境界は撮影画像の縦横比のものと違う位置になる。");
            Assert.That(m_Camera.WorldToViewportPoint(new Vector3(-3.2f, 1.1f, 21f)).x,
                Is.EqualTo(0.5f + 0.5f * -3.2f / (26f * Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad) * (4f / 3f))).Within(1e-4f),
                "前提: Camera.aspectが4:3のとき、WorldToViewportPointは4:3で投影する。");

            float[] boundaries = OmniStandardUrpShaderVerificationBuilder.ComputeColumnBoundaries(
                m_Camera, m_Root, CaptureWidth, CaptureHeight);

            Assert.That(boundaries, Is.Not.Null);
            Assert.That(boundaries[0], Is.EqualTo(expectedFirst).Within(1e-4f));
            Assert.That(boundaries[1], Is.EqualTo(expectedSecond).Within(1e-4f));
        }

        [Test]
        public void ColumnBoundaries_DoNotDependOnTheCameraAspect()
        {
            float[] reference = null;
            foreach (float cameraAspect in new[] { 4f / 3f, 1f, 16f / 9f, 2.4f })
            {
                m_Camera.aspect = cameraAspect;
                float[] boundaries = OmniStandardUrpShaderVerificationBuilder.ComputeColumnBoundaries(
                    m_Camera, m_Root, CaptureWidth, CaptureHeight);
                reference = reference ?? boundaries;
                Assert.That(boundaries[0], Is.EqualTo(reference[0]).Within(1e-5f), "aspect " + cameraAspect);
                Assert.That(boundaries[1], Is.EqualTo(reference[1]).Within(1e-5f), "aspect " + cameraAspect);
            }
        }

        [Test]
        public void ProjectViewportX_MatchesUnityWhenTheAspectIsTheSame()
        {
            Vector3[] points = { new Vector3(-3.2f, 1.1f, 21f), new Vector3(7f, 0f, 3f), new Vector3(-12f, 4f, 40f) };
            foreach (float aspect in new[] { 4f / 3f, 16f / 9f })
            {
                m_Camera.aspect = aspect;
                foreach (Vector3 point in points)
                {
                    Assert.That(OmniStandardUrpShaderVerificationBuilder.ProjectViewportX(m_Camera, point, aspect),
                        Is.EqualTo(m_Camera.WorldToViewportPoint(point).x).Within(1e-4f), point + " @" + aspect);
                }
            }

            m_Camera.orthographic = true;
            m_Camera.orthographicSize = 5f;
            m_Camera.aspect = 16f / 9f;
            Assert.That(OmniStandardUrpShaderVerificationBuilder.ProjectViewportX(m_Camera, new Vector3(3f, 0f, 10f), 16f / 9f),
                Is.EqualTo(m_Camera.WorldToViewportPoint(new Vector3(3f, 0f, 10f)).x).Within(1e-4f), "orthographic");
        }

        [Test]
        public void ColumnBoundaries_WithoutAnAnchor_ReturnNull()
        {
            UnityEngine.Object.DestroyImmediate(m_Root.transform.Find("Omni - test").gameObject);
            Assert.That(OmniStandardUrpShaderVerificationBuilder.ComputeColumnBoundaries(
                m_Camera, m_Root, CaptureWidth, CaptureHeight), Is.Null);
        }

        [Test]
        public void ProjectViewportX_PhysicalCamera_FailsClosed()
        {
            m_Camera.usePhysicalProperties = true;
            Assert.Throws<InvalidOperationException>(() =>
                OmniStandardUrpShaderVerificationBuilder.ProjectViewportX(m_Camera, new Vector3(0f, 1f, 21f), 16f / 9f));
        }
    }
}
