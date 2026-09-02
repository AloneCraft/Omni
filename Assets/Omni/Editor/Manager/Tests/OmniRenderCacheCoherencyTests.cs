#if UNITY_EDITOR
using NUnit.Framework;
using GC = System.GC;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni描画キャッシュが、正本の異なる変更を混線させず世代で鮮度判定する契約です。
    /// </summary>
    public sealed class OmniRenderCacheCoherencyTests
    {
        [Test]
        public void Invalidate_UnrelatedDomain_DoesNotExpireSnapshot()
        {
            var versions = new OmniRenderCacheVersionVector();
            OmniRenderCacheStamp stamp = versions.Capture();

            versions.Invalidate(
                OmniRenderCacheDomain.View,
                OmniRenderCacheChangeReason.ViewPublished);

            Assert.That(
                versions.IsCurrent(
                    stamp,
                    OmniRenderCacheDomain.SceneTopology |
                    OmniRenderCacheDomain.RendererCompatibility),
                Is.True,
                "Camera移動だけでRenderer/Material一覧を失効させてはいけません。");
            Assert.That(
                versions.IsCurrent(stamp, OmniRenderCacheDomain.View),
                Is.False,
                "Viewへ依存する派生値はCamera更新後にstaleでなければなりません。");
        }

        [Test]
        public void Invalidate_DependencyDomain_ExpiresOnlyMatchingSnapshots()
        {
            var versions = new OmniRenderCacheVersionVector();
            OmniRenderCacheStamp stamp = versions.Capture();

            versions.Invalidate(
                OmniRenderCacheDomain.RendererCompatibility,
                OmniRenderCacheChangeReason.MaterialReferenceChanged);

            Assert.That(
                versions.IsCurrent(stamp, OmniRenderCacheDomain.RendererCompatibility),
                Is.False);
            Assert.That(
                versions.IsCurrent(stamp, OmniRenderCacheDomain.SceneTopology),
                Is.True);
            Assert.That(
                versions.LastReason,
                Is.EqualTo(OmniRenderCacheChangeReason.MaterialReferenceChanged));
        }

        [Test]
        public void Invalidate_MultipleDomains_AdvancesEverySelectedGeneration()
        {
            var versions = new OmniRenderCacheVersionVector();
            OmniRenderCacheStamp before = versions.Capture();

            versions.Invalidate(
                OmniRenderCacheDomain.SceneTopology |
                OmniRenderCacheDomain.BackendOwnership,
                OmniRenderCacheChangeReason.SceneTopologyChanged);
            OmniRenderCacheStamp after = versions.Capture();

            Assert.That(after.SceneTopology, Is.Not.EqualTo(before.SceneTopology));
            Assert.That(after.BackendOwnership, Is.Not.EqualTo(before.BackendOwnership));
            Assert.That(after.RendererState, Is.EqualTo(before.RendererState));
            Assert.That(after.View, Is.EqualTo(before.View));
        }

        [Test]
        public void NextGeneration_MaxValue_WrapsToOneAndNeverZero()
        {
            Assert.That(
                OmniRenderCacheVersionVector.NextGenerationForTesting(ulong.MaxValue),
                Is.EqualTo(1UL));
            Assert.That(
                OmniRenderCacheVersionVector.NextGenerationForTesting(0UL),
                Is.EqualTo(1UL));
        }

        [Test]
        public void StableCaptureAndComparison_AllocateZeroBytes()
        {
            var versions = new OmniRenderCacheVersionVector();
            OmniRenderCacheStamp stamp = versions.Capture();
            const OmniRenderCacheDomain dependencies =
                OmniRenderCacheDomain.SceneTopology |
                OmniRenderCacheDomain.RendererCompatibility |
                OmniRenderCacheDomain.BackendOwnership;

            for (int index = 0; index < 32; index++)
            {
                _ = versions.IsCurrent(stamp, dependencies);
                stamp = versions.Capture();
            }

            bool allCurrent = true;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 4096; index++)
            {
                allCurrent &= versions.IsCurrent(stamp, dependencies);
                stamp = versions.Capture();
            }
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(allCurrent, Is.True);
            Assert.That(after - before, Is.Zero,
                "通常Repaint相当のstamp比較でManaged GCを発生させてはいけません。");
        }

        [Test]
        public void RadialTargetCache_OneHundredViewChangesDoNotRescanRenderers()
        {
            try
            {
                RadialGlobalRenderSystem.ClearAll();
                RadialGlobalRenderSystem.EnsureTargetsCollected();
                long refreshesBefore =
                    RadialGlobalRenderSystem.LogicalViewportVetoCacheWork.Refreshes;

                for (int index = 0; index < 100; index++)
                {
                    OmniRenderCacheCoherency.Invalidate(
                        OmniRenderCacheDomain.View,
                        OmniRenderCacheChangeReason.ViewPublished);
                    RadialGlobalRenderSystem.EnsureTargetsCollected();
                }

                Assert.That(
                    RadialGlobalRenderSystem.LogicalViewportVetoCacheWork.Refreshes,
                    Is.EqualTo(refreshesBefore),
                    "Scene View移動・描画だけでRenderer/Materialを再走査してはいけません。");

                OmniRenderCacheCoherency.Invalidate(
                    OmniRenderCacheDomain.RendererCompatibility,
                    OmniRenderCacheChangeReason.MaterialReferenceChanged);
                RadialGlobalRenderSystem.EnsureTargetsCollected();
                Assert.That(
                    RadialGlobalRenderSystem.LogicalViewportVetoCacheWork.Refreshes,
                    Is.EqualTo(refreshesBefore + 1),
                    "Material互換世代の変更は次の参照で一度だけ再収集する必要があります。");
            }
            finally
            {
                RadialGlobalRenderSystem.ClearAll();
            }
        }
    }
}
#endif
