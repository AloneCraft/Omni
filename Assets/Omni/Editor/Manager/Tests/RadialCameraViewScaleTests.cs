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
        public void EffectiveLog2ViewScale_IsRenderNearLogMinusNearLog()
        {
            m_Camera.nearClipPlane = 0.5f;
            m_Driver.nearClip = Logical("0.5");
            Assert.That(m_Driver.EffectiveLog2ViewScale, Is.EqualTo(0f).Within(1.0e-6f));

            m_Driver.nearClip = Logical("0.125");
            Assert.That(m_Driver.EffectiveLog2ViewScale, Is.EqualTo(2f).Within(1.0e-6f));

            m_Camera.nearClipPlane = 1f;
            Assert.That(
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    Omni.Logical.Scalar.One,
                    -Omni.Logical.Scalar.FractionalBits,
                    out Omni.Logical.Scalar tiny),
                Is.True);
            m_Driver.nearClip = tiny;
            Assert.That(
                m_Driver.EffectiveLog2ViewScale,
                Is.EqualTo(Omni.Logical.Scalar.FractionalBits).Within(1.0e-5f));
        }

        [Test]
        public void EffectiveLog2ViewScale_ExtremesRemainFinite()
        {
            m_Camera.nearClipPlane = 0.3f;
            Assert.That(
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                    Omni.Logical.Scalar.One,
                    -Omni.Logical.Scalar.FractionalBits,
                    out Omni.Logical.Scalar minimumQuantum),
                Is.True);
            foreach (Omni.Logical.Scalar near in new[]
                     {
                         minimumQuantum,
                         Logical("1e-9"),
                         Omni.Logical.Scalar.One,
                         Omni.Logical.Scalar.MaxValue,
                     })
            {
                m_Driver.nearClip = near;
                Assert.That(float.IsFinite(m_Driver.EffectiveLog2ViewScale), Is.True);
            }
        }

        [Test]
        public void EffectiveNearAndFar_FallBackOnNonPositiveValues()
        {
            m_Driver.nearClip = Omni.Logical.Scalar.Zero;
            Assert.That(m_Driver.EffectiveNearClip, Is.EqualTo(RadialCamera.DefaultNearClip));

            Assert.That(
                Omni.Logical.Scalar.TryNegate(Omni.Logical.Scalar.One, out Omni.Logical.Scalar negative),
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

        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True);
            return value;
        }
    }
}
