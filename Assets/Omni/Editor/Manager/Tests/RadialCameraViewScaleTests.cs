using NUnit.Framework;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>RadialCameraのLogical Near/Farとfloat log2(M)契約を検証します。</summary>
    [TestFixture]
    public sealed class RadialCameraViewScaleTests
    {
        private GameObject m_GameObject;
        private Camera m_Camera;
        private RadialCamera m_Driver;

        [SetUp]
        public void SetUp()
        {
            m_GameObject = new GameObject("RadialCameraViewScaleTests");
            m_Camera = m_GameObject.AddComponent<Camera>();
            m_Driver = m_GameObject.AddComponent<RadialCamera>();
        }

        [TearDown]
        public void TearDown()
        {
            if (m_GameObject != null)
            {
                UnityEngine.Object.DestroyImmediate(m_GameObject);
            }
        }

        [Test]
        public void EffectiveLog2ViewScale_IsRenderNearLogMinusLogicalNearLog()
        {
            m_Camera.nearClipPlane = 0.5f;
            m_Driver.nearClip = Logical("0.5");
            Assert.That(m_Driver.EffectiveLog2ViewScale, Is.EqualTo(0f).Within(1.0e-6f));

            m_Driver.nearClip = Logical("0.125");
            Assert.That(m_Driver.EffectiveLog2ViewScale, Is.EqualTo(2f).Within(1.0e-6f));

            m_Camera.nearClipPlane = 1f;
            Assert.That(
                LogicalScalar.TryScaleByPowerOfTwo(
                    LogicalScalar.One, -173, out LogicalScalar tiny),
                Is.True);
            m_Driver.nearClip = tiny;
            Assert.That(m_Driver.EffectiveLog2ViewScale, Is.EqualTo(173f).Within(1.0e-5f));
        }

        [Test]
        public void EffectiveLog2ViewScale_LogicalExtremesRemainFinite()
        {
            m_Camera.nearClipPlane = 0.3f;
            Assert.That(
                LogicalScalar.TryScaleByPowerOfTwo(
                    LogicalScalar.One,
                    -LogicalScalar.FractionalBits,
                    out LogicalScalar minimumQuantum),
                Is.True);
            foreach (LogicalScalar near in new[]
                     {
                         minimumQuantum,
                         Logical("1e-9"),
                         LogicalScalar.One,
                         LogicalScalar.MaxValue,
                     })
            {
                m_Driver.nearClip = near;
                Assert.That(float.IsFinite(m_Driver.EffectiveLog2ViewScale), Is.True);
            }
        }

        [Test]
        public void EffectiveNearAndFar_FallBackOnNonPositiveValues()
        {
            m_Driver.nearClip = LogicalScalar.Zero;
            Assert.That(m_Driver.EffectiveNearClip, Is.EqualTo(RadialCamera.DefaultNearClip));

            Assert.That(
                LogicalScalar.TryNegate(LogicalScalar.One, out LogicalScalar negative),
                Is.True);
            m_Driver.farClip = negative;
            Assert.That(m_Driver.EffectiveFarClip, Is.EqualTo(RadialCamera.DefaultFarClip));
        }

        [Test]
        public void SetIdentityViewScale_MakesLog2ScaleZero()
        {
            m_Camera.nearClipPlane = 0.125f;
            m_Driver.nearClip = Logical("1e-9");

            m_Driver.SetIdentityViewScale();

            Assert.That(m_Driver.EffectiveLog2ViewScale, Is.EqualTo(0f).Within(1.0e-6f));
            Assert.That(m_Driver.EffectiveNearClip.TryToFloat(out float near), Is.True);
            Assert.That(near, Is.EqualTo(0.125f));
        }

        private static LogicalScalar Logical(string text)
        {
            Assert.That(LogicalScalar.TryParse(text, out LogicalScalar value), Is.True);
            return value;
        }
    }
}
