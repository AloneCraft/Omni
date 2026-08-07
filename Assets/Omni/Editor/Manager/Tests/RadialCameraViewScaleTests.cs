using NUnit.Framework;
using Omni.Core;
using ScaleSpace;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="RadialCamera"/> の View Scale (M) 派生プロパティ
    /// （<see cref="RadialCamera.EffectiveViewScale"/> / <see cref="RadialCamera.EffectiveLog2ViewScale"/> /
    /// <see cref="RadialCamera.EffectiveTargetRenderMetersPerQuantum"/>）のテストです。
    /// </summary>
    [TestFixture]
    public class RadialCameraViewScaleTests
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
                Object.DestroyImmediate(m_GameObject);
            }
        }

        [Test]
        public void EffectiveViewScale_ManualMode_ReturnsReciprocalOfNearClipScale()
        {
            m_Driver.viewScaleMode = ViewScaleMode.Manual;
            m_Driver.nearClipScale = 0.25f;

            Assert.AreEqual(4.0, m_Driver.EffectiveViewScale, 1e-6);
        }

        [Test]
        public void EffectiveViewScale_ManualMode_ExtremeNearClipScale_NeverNaNOrInfinity()
        {
            m_Driver.viewScaleMode = ViewScaleMode.Manual;

            m_Driver.nearClipScale = 1e-30f;
            double mLarge = m_Driver.EffectiveViewScale;
            double log2MLarge = m_Driver.EffectiveLog2ViewScale;
            Assert.IsFalse(double.IsNaN(mLarge) || double.IsInfinity(mLarge), "nearClipScaleが極小のときEffectiveViewScaleがNaN/Infinityです。");
            Assert.IsFalse(double.IsNaN(log2MLarge) || double.IsInfinity(log2MLarge), "nearClipScaleが極小のときEffectiveLog2ViewScaleがNaN/Infinityです。");
            Assert.Greater(mLarge, 0.0);

            m_Driver.nearClipScale = float.MaxValue;
            double mSmall = m_Driver.EffectiveViewScale;
            double log2MSmall = m_Driver.EffectiveLog2ViewScale;
            Assert.IsFalse(double.IsNaN(mSmall) || double.IsInfinity(mSmall), "nearClipScaleが極大のときEffectiveViewScaleがNaN/Infinityです。");
            Assert.IsFalse(double.IsNaN(log2MSmall) || double.IsInfinity(log2MSmall), "nearClipScaleが極大のときEffectiveLog2ViewScaleがNaN/Infinityです。");
            Assert.Greater(mSmall, 0.0);
        }

        [Test]
        public void EffectiveViewScale_FromFractionalBits_FixedMeters_MatchesFormula()
        {
            m_Driver.viewScaleMode = ViewScaleMode.FromFractionalBits;
            m_Driver.targetRenderSizeMode = TargetRenderSizeMode.FixedMeters;
            m_Driver.targetRenderMetersPerQuantum = 1f;

            double expectedM = System.Math.Pow(2.0, LogicalPrecision.FractionalBits);
            Assert.AreEqual(expectedM, m_Driver.EffectiveViewScale, expectedM * 1e-9);

            // target=1のときlog2(1)=0なので、期待値はFractionalBitsそのものになる。
            Assert.AreEqual((double)LogicalPrecision.FractionalBits, m_Driver.EffectiveLog2ViewScale, 1e-6);
        }

        [Test]
        public void EffectiveTargetRenderMetersPerQuantum_NearClipRelative_MatchesNearClipTimesMultiplier()
        {
            m_Camera.nearClipPlane = 0.1f;
            m_Driver.targetRenderSizeMode = TargetRenderSizeMode.NearClipRelative;
            m_Driver.nearClipMultiplier = 10f;

            Assert.AreEqual(1.0f, m_Driver.EffectiveTargetRenderMetersPerQuantum, 1e-6f);
        }

        [Test]
        public void EffectiveViewScale_ExtremeFractionalBits_NeverNaNOrInfinity()
        {
            // 現在のLogicalPrecision.FractionalBits（Project Settings > Omniで設定、既定173）を
            // そのまま使う。F=173でもEffectiveViewScale/EffectiveLog2ViewScaleの両方が有限であること。
            m_Driver.viewScaleMode = ViewScaleMode.FromFractionalBits;
            m_Driver.targetRenderSizeMode = TargetRenderSizeMode.FixedMeters;
            m_Driver.targetRenderMetersPerQuantum = 1f;

            double m = m_Driver.EffectiveViewScale;
            double log2M = m_Driver.EffectiveLog2ViewScale;

            Assert.IsFalse(double.IsNaN(m) || double.IsInfinity(m), "EffectiveViewScaleがNaN/Infinityです。");
            Assert.IsFalse(double.IsNaN(log2M) || double.IsInfinity(log2M), "EffectiveLog2ViewScaleがNaN/Infinityです。");
            Assert.Greater(m, 0.0);
        }
    }
}
