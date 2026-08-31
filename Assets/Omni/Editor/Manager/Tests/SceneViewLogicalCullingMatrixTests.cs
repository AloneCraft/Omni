using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class SceneViewLogicalCullingMatrixTests
    {
        private GameObject m_CameraObject;
        private System.Func<Camera, RadialWarpSource> m_DriverProvider;
        private System.Func<Camera, SceneViewLogicalRenderContext> m_ContextProvider;

        [SetUp]
        public void SetUp()
        {
            m_DriverProvider = RadialGlobalRenderSystem.SceneViewDriverProvider;
            m_ContextProvider = RadialGlobalRenderSystem.SceneViewLogicalContextProvider;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.SceneViewDriverProvider = m_DriverProvider;
            RadialGlobalRenderSystem.SceneViewLogicalContextProvider = m_ContextProvider;
            OmniCullingDebug.ResetDefaults();
            if (m_CameraObject != null)
            {
                RadialGlobalRenderSystem.RestoreCameraOverrides(m_CameraObject.GetComponent<Camera>());
                Object.DestroyImmediate(m_CameraObject);
            }
        }

        [Test]
        public void LogicalSceneView_UsesFiniteUnityStandardCullingMatrix()
        {
            m_CameraObject = new GameObject();
            Camera camera = m_CameraObject.AddComponent<Camera>();
            Matrix4x4 standard = camera.cullingMatrix;
            Assert.That(LogicalScalar.TryFromFloat(5_000_000.0f, out LogicalScalar largeX), Is.True);
            var context = new SceneViewLogicalRenderContext(
                new LogicalPosition3(new LogicalVector3(largeX, LogicalScalar.Zero, LogicalScalar.Zero)),
                Vector3.zero,
                false);
            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.None;
            RadialGlobalRenderSystem.SceneViewLogicalContextProvider = _ => context;
            Assert.DoesNotThrow(() => RadialGlobalRenderSystem.ApplyForCamera(camera));
            Assert.That(MatricesAreApproximatelyEqual(camera.cullingMatrix, standard), Is.True);
            Assert.That(IsFinite(camera.cullingMatrix), Is.True);
            Assert.That(camera.TryGetCullingParameters(false, out _), Is.True);
        }

        [Test]
        public void BuildPhysicalWorldToCameraMatrix_UsesPhysicalTransform()
        {
            m_CameraObject = new GameObject();
            Camera camera = m_CameraObject.AddComponent<Camera>();
            camera.transform.position = new Vector3(-787.73f, 4314.06f, 1757.06f);
            camera.transform.rotation = Quaternion.Euler(20.7670f, 8.1837f, 0.0f);
            Matrix4x4 actual = RadialGlobalRenderSystem.BuildPhysicalWorldToCameraMatrix(camera);
            Matrix4x4 expected = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(camera.transform.position, camera.transform.rotation, Vector3.one).inverse;
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    Assert.That(actual[row, column], Is.EqualTo(expected[row, column]).Within(1e-4f));
                }
            }
        }

        private static bool IsFinite(Matrix4x4 matrix)
        {
            for (int i = 0; i < 16; i++)
            {
                if (!float.IsFinite(matrix[i])) return false;
            }
            return true;
        }

        private static bool MatricesAreApproximatelyEqual(Matrix4x4 a, Matrix4x4 b)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!Mathf.Approximately(a[row, column], b[row, column])) return false;
                }
            }
            return true;
        }
    }
}
