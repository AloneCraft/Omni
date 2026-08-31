using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    [TestFixture]
    public sealed class SceneViewLogicalCullingTests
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
        public void LogicalSceneView_DoesNotOverrideCullingMatrix()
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
            Assert.That(camera.TryGetCullingParameters(false, out _), Is.True);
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
