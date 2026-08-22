using NUnit.Framework;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniApproachDriver"/>の回帰テストです。
    /// </summary>
    public sealed class OmniApproachDriverTests
    {
        private GameObject m_Target;

        [TearDown]
        public void TearDown()
        {
            if (m_Target != null)
            {
                Object.DestroyImmediate(m_Target);
            }
        }

        [Test]
        public void TryResolveApproachFocus()
        {
            {
                //LogicalTransformを持つ選択対象は、正確な論理位置と合成スケールの半分を
                //半径として返すことのテスト
                m_Target = new GameObject("Approach focus with LogicalTransform");
                LogicalTransform logical = m_Target.AddComponent<LogicalTransform>();
                logical.LogicalLocalPosition = new double3(1.0e10, 2.0e10, 3.0e10);
                logical.LogicalLocalScale = new double3(8.0, 8.0, 8.0);

                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out LogicalPosition3 focus, out double radius);

                Assert.That(ok, Is.True);
                Assert.That(focus.Value.X.ToDouble(), Is.EqualTo(1.0e10).Within(1.0));
                Assert.That(focus.Value.Y.ToDouble(), Is.EqualTo(2.0e10).Within(1.0));
                Assert.That(focus.Value.Z.ToDouble(), Is.EqualTo(3.0e10).Within(1.0));
                Assert.That(radius, Is.EqualTo(4.0).Within(1e-6));

                Object.DestroyImmediate(m_Target);
                m_Target = null;
            }
            {
                //LogicalTransformを持たずRendererのみの対象は、ローカルBoundsから
                //半径を導出することのテスト（Rayを使わない簡略化の直接確認）
                m_Target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                m_Target.transform.position = new Vector3(10.0f, 0.0f, 0.0f);
                m_Target.transform.localScale = Vector3.one * 2.0f;

                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out LogicalPosition3 _, out double radius);

                Assert.That(ok, Is.True);
                Assert.That(radius, Is.GreaterThan(0.0));
                Assert.That(double.IsFinite(radius), Is.True);

                Object.DestroyImmediate(m_Target);
                m_Target = null;
            }
            {
                //選択なし(null)なら失敗することのテスト
                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    null, out LogicalPosition3 _, out double _);

                Assert.That(ok, Is.False);
            }
            {
                //LogicalTransformもRendererも持たない対象は失敗することのテスト
                m_Target = new GameObject("Approach focus with nothing resolvable");

                bool ok = OmniApproachDriver.TryResolveApproachFocus(
                    m_Target, out LogicalPosition3 _, out double _);

                Assert.That(ok, Is.False);
            }
        }
    }
}
