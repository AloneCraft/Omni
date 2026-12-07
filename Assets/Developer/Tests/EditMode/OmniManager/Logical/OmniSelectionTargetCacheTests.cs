using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>選択対象の接近対象キャッシュが、従来の解決と同じ値を返し、古い値を残さないことを固定します。</summary>
    [TestFixture]
    public sealed class OmniSelectionTargetCacheTests
    {
        private GameObject m_Root;
        private GameObject m_Child;

        [SetUp]
        public void SetUp()
        {
            OmniSelectionTargetCache.Clear();
            m_Root = new GameObject("selection cache root");
            m_Child = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_Child.transform.SetParent(m_Root.transform, false);
            m_Child.transform.position = new UnityEngine.Vector3(10.0f, 0.0f, 0.0f);
        }

        [TearDown]
        public void TearDown()
        {
            OmniSelectionTargetCache.Clear();
            Object.DestroyImmediate(m_Root);
        }

        [Test]
        public void MatchesTheDirectResolutionAndReusesTheValue()
        {
            Assert.That(OmniApproachDriver.TryResolveNavigationTarget(m_Root, out OmniNavigationTarget direct), Is.True);
            int before = OmniSelectionTargetCache.ComputeCount;
            Assert.That(OmniSelectionTargetCache.TryGet(m_Root, out OmniNavigationTarget first), Is.True);
            Assert.That(OmniSelectionTargetCache.TryGet(m_Root, out OmniNavigationTarget second), Is.True);
            Assert.That(OmniSelectionTargetCache.ComputeCount - before, Is.EqualTo(1));
            Assert.That(first.Position.Equals(direct.Position), Is.True);
            Assert.That(first.Diameter.Equals(direct.Diameter), Is.True);
            Assert.That(second.Position.Equals(direct.Position), Is.True);
        }

        [Test]
        public void ClearingOrAnotherObjectOrExpiryRecomputes()
        {
            OmniSelectionTargetCache.TryGet(m_Root, out OmniNavigationTarget before);
            m_Child.transform.position = new UnityEngine.Vector3(500.0f, 0.0f, 0.0f);

            // 通知（選択・階層・Undoなど）で作り直す。
            OmniSelectionTargetCache.Clear();
            OmniSelectionTargetCache.TryGet(m_Root, out OmniNavigationTarget cleared);
            Assert.That(cleared.Position.Equals(before.Position), Is.False);

            // 別のGameObjectは別の値。
            Assert.That(OmniSelectionTargetCache.TryGet(m_Child, out OmniNavigationTarget other), Is.True);

            // 最大の古さを過ぎたら、通知が無くても作り直す。
            m_Child.transform.position = new UnityEngine.Vector3(900.0f, 0.0f, 0.0f);
            OmniSelectionTargetCache.TryGet(m_Root, out _);
            System.Threading.Thread.Sleep((int)((OmniSelectionTargetCache.MaxAgeSeconds + 0.1) * 1000.0));
            OmniSelectionTargetCache.TryGet(m_Root, out OmniNavigationTarget expired);
            Assert.That(OmniApproachDriver.TryResolveNavigationTarget(m_Root, out OmniNavigationTarget direct), Is.True);
            Assert.That(expired.Position.Equals(direct.Position), Is.True);
        }
    }
}
