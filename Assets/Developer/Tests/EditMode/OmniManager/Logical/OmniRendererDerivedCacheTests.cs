using NUnit.Framework;
using Omni.Editor.Overlay;
using Omni.Editor.Viewport;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// Rendererの導出値キャッシュが、入力の変更を取りこぼさず、変更が無い間だけ再利用することを固定します。
    /// </summary>
    [TestFixture]
    public sealed class OmniRendererDerivedCacheTests
    {
        private GameObject m_Owner;
        private Renderer m_Renderer;
        private int m_ComputeCount;
        private OmniRendererDerivedCache<float> m_Cache;
        private bool m_PreviousVerify;
        private int m_PreviousFailures;

        [SetUp]
        public void SetUp()
        {
            m_Owner = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_Renderer = m_Owner.GetComponent<Renderer>();
            m_ComputeCount = 0;
            // 値は位置のx。計算回数を数え、鍵が変わらない間は呼ばれないことを確かめます。
            m_Cache = new OmniRendererDerivedCache<float>(
                (Renderer renderer, in Bounds _, out float value) =>
                {
                    m_ComputeCount++;
                    value = renderer.transform.position.x;
                    return true;
                });
            m_PreviousVerify = OmniRendererDerivedCaches.VerifyHits;
            m_PreviousFailures = OmniRendererDerivedCaches.VerificationFailures;
        }

        [TearDown]
        public void TearDown()
        {
            m_Cache.Clear();
            OmniRendererDerivedCaches.VerifyHits = m_PreviousVerify;
            OmniRendererDerivedCaches.VerificationFailures = m_PreviousFailures;
            Omni.Logical.PhysicalSafety.ResetDefaults();
            if (m_Owner != null)
            {
                Object.DestroyImmediate(m_Owner);
            }
        }

        private Bounds LocalBounds => new(UnityEngine.Vector3.zero, UnityEngine.Vector3.one);

        private float Get(in Bounds bounds)
        {
            Assert.That(m_Cache.TryGet(m_Renderer, in bounds, out float value), Is.True);
            return value;
        }

        [Test]
        public void UnchangedInputs_ReuseTheValue()
        {
            Bounds bounds = LocalBounds;
            Get(in bounds);
            Get(in bounds);
            Get(in bounds);
            Assert.That(m_ComputeCount, Is.EqualTo(1));
            Assert.That(m_Cache.HitCount, Is.EqualTo(2));
        }

        [Test]
        public void EveryKeyedInput_TriggersARecompute()
        {
            Bounds bounds = LocalBounds;
            int expected = 1;
            Get(in bounds);
            Assert.That(m_ComputeCount, Is.EqualTo(expected));

            void Step(string label, System.Action change)
            {
                change();
                Bounds current = LocalBounds;
                Get(in current);
                expected++;
                Assert.That(m_ComputeCount, Is.EqualTo(expected), label);
            }

            Step("position", () => m_Owner.transform.position = new UnityEngine.Vector3(3.0f, 0.0f, 0.0f));
            Step("rotation", () => m_Owner.transform.rotation = UnityEngine.Quaternion.Euler(0.0f, 30.0f, 0.0f));
            Step("scale", () => m_Owner.transform.localScale = new UnityEngine.Vector3(2.0f, 1.0f, 1.0f));

            var parent = new GameObject("cache test parent");
            try
            {
                Step("reparent", () => m_Owner.transform.SetParent(parent.transform, true));
                Step("parent moved", () => parent.transform.position = new UnityEngine.Vector3(0.0f, 5.0f, 0.0f));
            }
            finally
            {
                m_Owner.transform.SetParent(null, true);
                Object.DestroyImmediate(parent);
            }

            // 局所Boundsは呼び出し側が選ぶ正本の値で、変わったら鍵が変わります。
            m_Cache.Clear();
            Get(in bounds);
            int before = m_ComputeCount;
            var changed = new Bounds(UnityEngine.Vector3.zero, new UnityEngine.Vector3(4.0f, 1.0f, 1.0f));
            Get(in changed);
            Assert.That(m_ComputeCount, Is.EqualTo(before + 1), "local bounds");

            // 物理安全域の設定も判定結果を変えるので鍵に含まれます。
            before = m_ComputeCount;
            Omni.Logical.PhysicalSafety.Limit = 123.0f;
            Get(in changed);
            Assert.That(m_ComputeCount, Is.EqualTo(before + 1), "safety limit");
        }

        [Test]
        public void LogicalValueChange_TriggersARecomputeEvenWhenTheUnityTransformIsUnchanged()
        {
            var logical = m_Owner.AddComponent<Omni.Logical.Transform>();
            Bounds bounds = LocalBounds;
            Get(in bounds);
            int before = m_ComputeCount;

            Assert.That(Omni.Logical.Scalar.TryFromDouble(250.0d, out Omni.Logical.Scalar x), Is.True);
            logical.LocalPosition = new Omni.Logical.Vector3(
                x, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
            Get(in bounds);
            Assert.That(m_ComputeCount, Is.EqualTo(before + 1));
        }

        [Test]
        public void StructuralEvents_ClearEveryCache()
        {
            Bounds bounds = LocalBounds;
            Get(in bounds);
            Assert.That(m_Cache.Count, Is.EqualTo(1));

            OmniRendererDerivedCaches.ClearAll();
            Assert.That(m_Cache.Count, Is.EqualTo(0));
            Get(in bounds);
            Assert.That(m_ComputeCount, Is.EqualTo(2));
        }

        [Test]
        public void TrimTo_DropsEntriesOfDestroyedRenderersWhenTheTableOutgrowsTheScene()
        {
            Bounds bounds = LocalBounds;
            for (int i = 0; i < 70; i++)
            {
                GameObject temporary = GameObject.CreatePrimitive(PrimitiveType.Cube);
                m_Cache.TryGet(temporary.GetComponent<Renderer>(), in bounds, out _);
                Object.DestroyImmediate(temporary);
            }

            Assert.That(m_Cache.Count, Is.EqualTo(70));
            m_Cache.TrimTo(1);
            Assert.That(m_Cache.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// 実際の導出（安全な物理Bounds）を検証モードで使い、あらゆる変更の後に命中値が再計算と
        /// 一致すること（＝鍵の入れ忘れが無いこと）を確認します。
        /// </summary>
        [Test]
        public void SafeBoundsCache_NeverReturnsAStaleValueUnderVerification()
        {
            OmniRendererDerivedCaches.VerifyHits = true;
            OmniRendererDerivedCaches.VerificationFailures = 0;
            var logical = m_Owner.AddComponent<Omni.Logical.Transform>();
            var parent = new GameObject("verify parent");
            try
            {
                for (int step = 0; step < 40; step++)
                {
                    switch (step % 6)
                    {
                        case 0:
                            m_Owner.transform.position = new UnityEngine.Vector3(step, 0.0f, 0.0f);
                            break;
                        case 1:
                            m_Owner.transform.localScale = new UnityEngine.Vector3(1.0f + step, 1.0f, 1.0f);
                            break;
                        case 2:
                            m_Owner.transform.SetParent(step % 12 == 2 ? parent.transform : null, true);
                            break;
                        case 3:
                            Assert.That(
                                Omni.Logical.Scalar.TryFromDouble(10.0d * step, out Omni.Logical.Scalar value),
                                Is.True);
                            logical.LocalPosition = new Omni.Logical.Vector3(
                                value, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
                            break;
                        case 4:
                            parent.transform.position = new UnityEngine.Vector3(0.0f, step, 0.0f);
                            break;
                        default:
                            Omni.Logical.PhysicalSafety.Limit = step % 12 == 5 ? 50.0f : 10000.0f;
                            break;
                    }

                    // 同じ状態を2回引き、2回目が命中して検証される。
                    LinearReferenceMeshRenderer.TryGetSafePhysicalBoundsForTesting(m_Renderer, out _);
                    LinearReferenceMeshRenderer.TryGetSafePhysicalBoundsForTesting(m_Renderer, out _);
                }

                Assert.That(OmniRendererDerivedCaches.VerificationFailures, Is.EqualTo(0));
            }
            finally
            {
                m_Owner.transform.SetParent(null, true);
                Object.DestroyImmediate(parent);
            }
        }
    }
}
