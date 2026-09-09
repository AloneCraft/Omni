using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Logical
{
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "SceneViewLogicalCullingTests")]
    public sealed class SceneViewCullingTests
    {
        private GameObject m_CameraObject;
        private System.Func<Camera, RadialWarpSource> m_DriverProvider;
        private System.Func<Camera, Omni.Logical.SceneViewRenderContext> m_ContextProvider;

        [SetUp]
        public void SetUp()
        {
            m_DriverProvider = RadialGlobalRenderSystem.SceneViewDriverProvider;
            m_ContextProvider = RadialGlobalRenderSystem.SceneViewContextProvider;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.SceneViewDriverProvider = m_DriverProvider;
            RadialGlobalRenderSystem.SceneViewContextProvider = m_ContextProvider;
            Omni.Logical.OmniCullingDebug.ResetDefaults();
            if (m_CameraObject != null)
            {
                RadialGlobalRenderSystem.RestoreCameraOverrides(m_CameraObject.GetComponent<Camera>());
                Object.DestroyImmediate(m_CameraObject);
            }
        }

        [Test]
        public void SceneView_DoesNotOverrideCullingMatrix()
        {
            m_CameraObject = new GameObject();
            Camera camera = m_CameraObject.AddComponent<Camera>();
            Matrix4x4 standard = camera.cullingMatrix;
            Assert.That(Omni.Logical.Scalar.TryFromFloat(5_000_000.0f, out Omni.Logical.Scalar largeX), Is.True);
            var context = new Omni.Logical.SceneViewRenderContext(
                new Omni.Logical.Position3(new Omni.Logical.Vector3(largeX, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero)),
                global::UnityEngine.Vector3.zero,
                false);
            RadialGlobalRenderSystem.SceneViewDriverProvider = _ => RadialWarpSource.None;
            RadialGlobalRenderSystem.SceneViewContextProvider = _ => context;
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
