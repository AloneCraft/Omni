using NUnit.Framework;
using Omni.Editor.SceneViewLogical;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// BRGが所有する元Rendererの描画抑止を、旧カリング／Scene Viewの一時復元が
    /// 解除しないことを固定します。
    /// </summary>
    [TestFixture]
    public sealed class BrgRendererOwnershipIsolationTests
    {
        private GameObject m_Owner;
        private MeshRenderer m_Renderer;
        private RadialRendererSuppressionLease m_Lease;

        [SetUp]
        public void SetUp()
        {
            m_Owner = new GameObject("BRG ownership isolation test");
            m_Renderer = m_Owner.AddComponent<MeshRenderer>();
            RadialGlobalRenderSystem.SetWarpExcluded(m_Renderer, true);
            m_Lease = RadialRendererSuppressionRegistry.AcquirePersistent(m_Renderer);
        }

        [TearDown]
        public void TearDown()
        {
            RadialCullingSystem.ClearAll();
            OmniEditorSpatialBoundary.RestoreHiddenRenderersForTests();
            RadialGlobalRenderSystem.RestoreCameraScopedVisibilityForTests();
            RadialRendererSuppressionRegistry.ReleasePersistent(m_Lease);
            RadialGlobalRenderSystem.SetWarpExcluded(m_Renderer, false);
            if (m_Owner != null) Object.DestroyImmediate(m_Owner);
        }

        [Test]
        public void LegacyShellClear_DoesNotReleaseBrgOwnership()
        {
            RadialCullingSystem.TrackManagedRendererForTests(m_Renderer);

            RadialCullingSystem.ClearAll();

            Assert.That(m_Renderer.forceRenderingOff, Is.True);
        }

        [Test]
        public void SceneViewBoundaryRestore_DoesNotReleaseBrgOwnership()
        {
            OmniEditorSpatialBoundary.TrackHiddenRendererForTests(m_Renderer);

            OmniEditorSpatialBoundary.RestoreHiddenRenderersForTests();

            Assert.That(m_Renderer.forceRenderingOff, Is.True);
        }

        [Test]
        public void CameraCompatibilityRestore_DoesNotReleaseBrgOwnership()
        {
            RadialGlobalRenderSystem.TrackCameraHiddenLogicalRendererForTests(m_Renderer);

            RadialGlobalRenderSystem.RestoreCameraScopedVisibilityForTests();

            Assert.That(m_Renderer.forceRenderingOff, Is.True);
        }
    }
}
