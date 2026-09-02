using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni Manager の表示更新と重いシーン走査が分離されていることを確認します。
    /// </summary>
    public sealed class RadialSwitchStateCacheTests
    {
        private Queue<Action> m_Delayed;
        private int m_ScanCount;
        private int m_RepaintCount;
        private RadialRenderingSwitch.State m_NextState;
        private RadialSwitchStateCache m_Cache;

        [SetUp]
        public void SetUp()
        {
            m_ScanCount = 0;
            m_RepaintCount = 0;
            m_Delayed = new Queue<Action>();
            m_NextState = ReliableState(appliedSlots: 1);
            m_Cache = new RadialSwitchStateCache(
                () =>
                {
                    m_ScanCount++;
                    return m_NextState;
                },
                action => m_Delayed.Enqueue(action),
                () => m_RepaintCount++);
        }

        [TearDown]
        public void TearDown()
        {
            m_Cache?.Dispose();
        }

        [Test]
        public void RepeatedDisplayReads_DoNotRescan()
        {
            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.True);

            for (int i = 0; i < 100; i++)
            {
                _ = m_Cache.State;
            }

            Assert.That(m_ScanCount, Is.EqualTo(1));
        }

        [Test]
        public void RepeatedInvalidations_CoalesceIntoOneDelayedScan()
        {
            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.True);
            m_ScanCount = 0;

            for (int i = 0; i < 20; i++)
            {
                m_Cache.Invalidate();
            }

            Assert.That(m_Delayed.Count, Is.EqualTo(1));
            m_Delayed.Dequeue().Invoke();
            Assert.That(m_ScanCount, Is.EqualTo(1));
        }

        [Test]
        public void ViewGeneration_DoesNotInvalidateManagerSceneScan()
        {
            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.True);
            m_ScanCount = 0;

            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.View,
                OmniRenderCacheChangeReason.ViewPublished);
            for (int index = 0; index < 100; index++)
            {
                _ = m_Cache.State;
            }

            Assert.That(m_Delayed, Is.Empty);
            Assert.That(m_ScanCount, Is.Zero);
        }

        [Test]
        public void CompatibilityGeneration_CoalescesManagerRefreshWithoutScanningOnRead()
        {
            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.True);
            m_ScanCount = 0;

            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.RendererCompatibility,
                OmniRenderCacheChangeReason.MaterialReferenceChanged);
            for (int index = 0; index < 100; index++)
            {
                _ = m_Cache.State;
            }

            Assert.That(m_Delayed.Count, Is.EqualTo(1));
            Assert.That(m_ScanCount, Is.Zero,
                "OnGUIのState読み取り中にScene走査を実行してはいけません。");
            m_Delayed.Dequeue().Invoke();
            Assert.That(m_ScanCount, Is.EqualTo(1));
        }

        [Test]
        public void ReliableUnchangedState_DoesNotRequestRepaint()
        {
            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.True);
            m_RepaintCount = 0;

            m_Cache.Invalidate();
            m_Delayed.Dequeue().Invoke();

            Assert.That(m_RepaintCount, Is.Zero);
        }

        [Test]
        public void UnreliableState_DoesNotOverwriteLastReliableState()
        {
            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.True);
            RadialRenderingSwitch.State reliable = m_Cache.State;
            m_RepaintCount = 0;
            m_NextState = UnreliableState();

            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.False);

            Assert.That(m_Cache.State.Materials.AppliedSlots,
                Is.EqualTo(reliable.Materials.AppliedSlots));
            Assert.That(m_Cache.State.Materials.Unreliable, Is.False);
            Assert.That(m_RepaintCount, Is.Zero);
        }

        [Test]
        public void UnreliableRetry_StopsAfterTwoDelayedRescans()
        {
            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.True);
            m_NextState = UnreliableState();
            m_ScanCount = 0;

            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.False);
            Assert.That(m_Delayed.Count, Is.EqualTo(1));
            m_Delayed.Dequeue().Invoke();
            Assert.That(m_Delayed.Count, Is.EqualTo(1));
            m_Delayed.Dequeue().Invoke();

            Assert.That(m_ScanCount, Is.EqualTo(3),
                "即時確認1回と遅延再確認2回だけに制限します。");
            Assert.That(m_Delayed, Is.Empty);
            Assert.That(m_Cache.HasPendingRefresh, Is.False);
            Assert.That(m_Cache.HasUnreliableWarning, Is.True);
        }

        [Test]
        public void ReliableRetry_UpdatesOnceAndRequestsOneRepaint()
        {
            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.True);
            m_RepaintCount = 0;
            m_NextState = UnreliableState();
            Assert.That(m_Cache.TryRefreshImmediately(out _), Is.False);

            m_NextState = ReliableState(appliedSlots: 2);
            m_Delayed.Dequeue().Invoke();

            Assert.That(m_Cache.State.Materials.AppliedSlots, Is.EqualTo(2));
            Assert.That(m_RepaintCount, Is.EqualTo(1));
            Assert.That(m_Delayed, Is.Empty);
        }

        private static RadialRenderingSwitch.State ReliableState(int appliedSlots)
        {
            return new RadialRenderingSwitch.State
            {
                CamerasTotal = 1,
                CamerasWithRadialEnabled = 1,
                Materials = new RadialSceneState
                {
                    AppliedSlots = appliedSlots,
                    Unresolved = new List<string>(),
                },
            };
        }

        private static RadialRenderingSwitch.State UnreliableState()
        {
            RadialRenderingSwitch.State state = ReliableState(appliedSlots: 0);
            state.Materials.Unreliable = true;
            state.Materials.Unresolved.Add("temporary material");
            return state;
        }
    }
}
