using System.Collections;
using System.Reflection;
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
        public void TransientOwnershipBeforePersistent_DoesNotBecomeAuthoringState()
        {
            RadialRendererTransientSuppressionLease transientLease =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer,
                    RadialTransientSuppressionOwner.EditorBoundary);
            RadialRendererSuppressionLease lease =
                RadialRendererSuppressionRegistry.AcquirePersistent(m_Renderer);

            RadialRendererSuppressionRegistry.ReleaseTransient(transientLease);
            Assert.That(
                m_Renderer.forceRenderingOff,
                Is.True,
                "一時所有権だけを解放してもBRG所有中は元Rendererを表示してはいけません。");

            RadialRendererSuppressionRegistry.ReleasePersistent(lease);
            Assert.That(
                m_Renderer.forceRenderingOff,
                Is.False,
                "境界の一時trueをBRGのAuthoring復元値として保存してはいけません。");
        }

        [Test]
        public void TransientLease_StaleReleaseCannotReleaseNewFrameOwnership()
        {
            RadialRendererTransientSuppressionLease oldLease =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer,
                    RadialTransientSuppressionOwner.EditorBoundary);
            RadialRendererSuppressionRegistry.ReleaseTransient(oldLease);
            RadialRendererTransientSuppressionLease currentLease =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer,
                    RadialTransientSuppressionOwner.EditorBoundary);

            RadialRendererSuppressionRegistry.ReleaseTransient(oldLease);

            Assert.That(m_Renderer.forceRenderingOff, Is.True,
                "前フレームの遅延解放が現フレームの所有権を解除してはいけません。");
            RadialRendererSuppressionRegistry.ReleaseTransient(currentLease);
            Assert.That(m_Renderer.forceRenderingOff, Is.False);
        }

        [Test]
        public void TransientLease_DifferentOwnersReleaseIndependently()
        {
            RadialRendererTransientSuppressionLease boundaryLease =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer,
                    RadialTransientSuppressionOwner.EditorBoundary);
            RadialRendererTransientSuppressionLease diagnosticLease =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer,
                    RadialTransientSuppressionOwner.Diagnostics);

            RadialRendererSuppressionRegistry.ReleaseTransient(boundaryLease);
            Assert.That(m_Renderer.forceRenderingOff, Is.True);

            RadialRendererSuppressionRegistry.ReleaseTransient(diagnosticLease);
            Assert.That(m_Renderer.forceRenderingOff, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FiniteSkinnedTransient_PreservesExternalEnabledAndAuthoringForceOff(bool originalEnabled)
        {
            m_Renderer.enabled = originalEnabled;
            m_Renderer.forceRenderingOff = true;
            RadialRendererTransientSuppressionLease finite =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer, RadialTransientSuppressionOwner.FiniteSkinned);

            m_Renderer.enabled = !originalEnabled;
            RadialRendererSuppressionRegistry.ReleaseTransient(finite);

            Assert.That(m_Renderer.enabled, Is.EqualTo(!originalEnabled));
            Assert.That(m_Renderer.forceRenderingOff, Is.True,
                "作者のforceRenderingOff=trueは有限骨格ownerの解除で失われません。");
        }

        [Test]
        public void FiniteSkinnedTransient_ReleasesOnlyOwnOwnerBit()
        {
            RadialRendererTransientSuppressionLease finite =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer, RadialTransientSuppressionOwner.FiniteSkinned);
            RadialRendererTransientSuppressionLease other =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer, RadialTransientSuppressionOwner.Diagnostics);

            RadialRendererSuppressionRegistry.ReleaseTransient(finite);
            Assert.That(m_Renderer.forceRenderingOff, Is.True);
            RadialRendererSuppressionRegistry.ReleaseTransient(other);
            Assert.That(m_Renderer.forceRenderingOff, Is.False);
        }

        [Test]
        public void DestroyedRenderer_ReleaseWithAnotherOwner_RemovesTransientRecord()
        {
            RadialRendererTransientSuppressionLease finite =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer, RadialTransientSuppressionOwner.FiniteSkinned);
            RadialRendererTransientSuppressionLease other =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer, RadialTransientSuppressionOwner.Diagnostics);
            Object.DestroyImmediate(m_Renderer);

            Assert.DoesNotThrow(() => RadialRendererSuppressionRegistry.ReleaseTransient(finite));
            Assert.DoesNotThrow(() => RadialRendererSuppressionRegistry.ReleaseTransient(other));
            FieldInfo field = typeof(RadialRendererSuppressionRegistry).GetField(
                "s_TransientEntries", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            Assert.That(((IDictionary)field.GetValue(null)).Count, Is.Zero,
                "破棄済みRendererのmanaged keyを保持しません。");
        }

        [Test]
        public void TransientLease_DoesNotInvalidatePersistentOwnershipCaches()
        {
            OmniRenderCacheStamp before = OmniRenderCacheCoherency.Capture();

            RadialRendererSuppressionRegistry.AdvanceTransientFrameScope();
            RadialRendererTransientSuppressionLease lease =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    m_Renderer,
                    RadialTransientSuppressionOwner.EditorBoundary);
            RadialRendererSuppressionRegistry.ReleaseTransient(lease);

            Assert.That(
                OmniRenderCacheCoherency.IsCurrent(
                    before,
                    OmniRenderCacheDomain.PersistentOwnership),
                Is.True,
                "フレーム内の境界hideで常駐Renderer候補を再走査してはいけません。");
            Assert.That(
                OmniRenderCacheCoherency.IsCurrent(
                    before,
                    OmniRenderCacheDomain.FrameTransient),
                Is.False,
                "一時状態の世代だけは進め、フレーム外へ再利用できないようにします。");
        }

        [Test]
        public void PersistentLease_InvalidatesPersistentOwnershipCaches()
        {
            OmniRenderCacheStamp before = OmniRenderCacheCoherency.Capture();

            RadialRendererSuppressionLease lease =
                RadialRendererSuppressionRegistry.AcquirePersistent(m_Renderer);

            Assert.That(
                OmniRenderCacheCoherency.IsCurrent(
                    before,
                    OmniRenderCacheDomain.PersistentOwnership),
                Is.False);
            RadialRendererSuppressionRegistry.ReleasePersistent(lease);
        }

        [Test]
        public void TransientLeases_DoNotAdvanceGlobalFrameGenerationPerRenderer()
        {
            RadialRendererSuppressionRegistry.AdvanceTransientFrameScope();
            OmniRenderCacheStamp scopeStamp = OmniRenderCacheCoherency.Capture();

            for (int index = 0; index < 4096; index++)
            {
                RadialRendererTransientSuppressionLease lease =
                    RadialRendererSuppressionRegistry.AcquireTransient(
                        m_Renderer,
                        RadialTransientSuppressionOwner.EditorBoundary);
                RadialRendererSuppressionRegistry.ReleaseTransient(lease);
            }

            Assert.That(
                OmniRenderCacheCoherency.IsCurrent(
                    scopeStamp,
                    OmniRenderCacheDomain.FrameTransient),
                Is.True,
                "Renderer件数に比例して中央世代のatomic更新を行ってはいけません。");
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
            RadialGlobalRenderSystem.TrackCameraHiddenRendererForTests(m_Renderer);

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
            RadialGlobalRenderSystem.TrackCameraHiddenRendererForTests(m_Renderer);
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
