using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Rendererの恒久抑止所有権が、一時的なカメラ処理やbackend世代交代で
    /// 失われないことを固定します。
    /// </summary>
    [TestFixture]
    public sealed class RadialRendererSuppressionRegistryTests
    {
        private GameObject m_Owner;
        private MeshRenderer m_Renderer;

        [SetUp]
        public void SetUp()
        {
            RadialRendererSuppressionRegistry.ResetForTests();
            m_Owner = new GameObject("Renderer suppression registry test");
            m_Renderer = m_Owner.AddComponent<MeshRenderer>();
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            RadialRendererSuppressionRegistry.ResetForTests();
            if (m_Owner != null) Object.DestroyImmediate(m_Owner);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Release_RestoresStateBeforeFirstOwnership(bool originalState)
        {
            m_Renderer.forceRenderingOff = originalState;
            RadialRendererSuppressionLease lease =
                RadialRendererSuppressionRegistry.AcquirePersistent(m_Renderer);

            Assert.That(m_Renderer.forceRenderingOff, Is.True);

            RadialRendererSuppressionRegistry.ReleasePersistent(lease);

            Assert.That(m_Renderer.forceRenderingOff, Is.EqualTo(originalState));
        }

        [Test]
        public void RestoreTransient_WhilePersistentOwnershipExists_KeepsRendererSuppressed()
        {
            RadialRendererSuppressionLease lease =
                RadialRendererSuppressionRegistry.AcquirePersistent(m_Renderer);

            RadialRendererSuppressionRegistry.RestoreTransient(m_Renderer, false);

            Assert.That(m_Renderer.forceRenderingOff, Is.True);
            RadialRendererSuppressionRegistry.ReleasePersistent(lease);
        }

        [Test]
        public void Transfer_ReassertsSuppression_AndRejectsStaleRelease()
        {
            RadialRendererSuppressionLease oldLease =
                RadialRendererSuppressionRegistry.AcquirePersistent(m_Renderer);
            m_Renderer.forceRenderingOff = false;

            RadialRendererSuppressionLease newLease =
                RadialRendererSuppressionRegistry.TransferPersistent(oldLease, m_Renderer);

            Assert.That(m_Renderer.forceRenderingOff, Is.True);
            RadialRendererSuppressionRegistry.ReleasePersistent(oldLease);
            Assert.That(m_Renderer.forceRenderingOff, Is.True);

            RadialRendererSuppressionRegistry.ReleasePersistent(newLease);
            Assert.That(m_Renderer.forceRenderingOff, Is.False);
        }

        [Test]
        public void RestoreAllCameraOverrides_RestoresTrackedCompatibilitySuppression()
        {
            m_Renderer.forceRenderingOff = true;
            RadialGlobalRenderSystem.TrackCameraHiddenLogicalRendererForTests(m_Renderer);

            RadialGlobalRenderSystem.RestoreAllCameraOverrides();

            Assert.That(
                m_Renderer.forceRenderingOff,
                Is.False,
                "Domain Reload前にCamera一時抑止の追跡集合を失ってはいけません。");
        }

        [Test]
        public void CameraCompatibilityBeforePersistentOwnership_DoesNotBecomeAuthoringState()
        {
            // Camera描画中だけのfalse→true変更を再現します。この瞬間にBRG rebuildが重なっても、
            // trueを作者の元値として記録してはいけません。
            m_Renderer.forceRenderingOff = true;
            RadialGlobalRenderSystem.TrackCameraHiddenLogicalRendererForTests(m_Renderer);
            RadialRendererSuppressionLease lease =
                RadialRendererSuppressionRegistry.AcquirePersistent(m_Renderer);

            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            Assert.That(m_Renderer.forceRenderingOff, Is.True);

            RadialRendererSuppressionRegistry.ReleasePersistent(lease);

            Assert.That(
                m_Renderer.forceRenderingOff,
                Is.False,
                "Camera一時抑止をBRGのAuthoring復元値へ昇格させてはいけません。");
        }
    }
}
