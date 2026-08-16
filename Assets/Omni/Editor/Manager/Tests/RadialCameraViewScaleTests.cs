using System;
using System.Reflection;
using NUnit.Framework;
using ScaleSpace;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="RadialCamera"/> の Clipping Planes（論理 Near / Far）と、そこから導出される
    /// View Scale (M) のテストです。
    /// <para>
    /// 旧構成は「Camera.nearClipPlane に対する比」(<c>nearClipScale</c>) と、Fractional Bits から
    /// M を自動算出する <c>ViewScaleMode</c> / <c>TargetRenderSizeMode</c> 系を持っていました。
    /// 比ではなく論理距離そのものを持つ <see cref="RadialCamera.nearClip"/> へ移行したため、
    /// 旧フィールドを検証していたテストはここへ置き換わっています。
    /// </para>
    /// </summary>
    /// <remarks>
    /// 比較の許容誤差が相対 1e-6 なのは、<c>Camera.nearClipPlane</c> が float だからです。
    /// 例えば <c>0.3f</c> は double では 0.30000001192092896 であり、論理 Near に厳密な
    /// 0.3 を入れると M は 1 ではなく 1.0000000397 になります。これは実装の誤差ではなく
    /// Unity 側の型に由来する差なので、絶対誤差で締めてはいけません。
    /// </remarks>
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
                UnityEngine.Object.DestroyImmediate(m_GameObject);
            }
        }

        [Test]
        public void EffectiveViewScale_IsCameraNearClipPlaneOverLogicalNearClip()
        {
            {
                // 論理 Near が Camera の Near Clip と等しければ等倍。
                m_Camera.nearClipPlane = 0.3f;
                m_Driver.nearClip = 0.3;
                Assert.AreEqual(1.0, m_Driver.EffectiveViewScale, 1e-6);
                Assert.AreEqual(0.0, m_Driver.EffectiveLog2ViewScale, 1e-6);
            }
            {
                // 論理 Near を 1/4 にすると M は 4 倍。
                m_Camera.nearClipPlane = 0.3f;
                m_Driver.nearClip = 0.075;
                Assert.AreEqual(4.0, m_Driver.EffectiveViewScale, 4.0 * 1e-6);
                Assert.AreEqual(2.0, m_Driver.EffectiveLog2ViewScale, 1e-6);
            }
            {
                // 仕様の代表例。nearClipPlane=0.1、論理 Near=1e-9 なら M=1e8。
                m_Camera.nearClipPlane = 0.1f;
                m_Driver.nearClip = 1.0e-9;
                Assert.AreEqual(1.0e8, m_Driver.EffectiveViewScale, 1.0e8 * 1e-6);
            }
        }

        [Test]
        public void EffectiveViewScale_ExtremeNearClip_NeverNaNOrInfinity()
        {
            double[] nearClips = { 1.0e-30, 1.0e-9, 1.0, 1.0e30 };
            foreach (double nearClip in nearClips)
            {
                m_Camera.nearClipPlane = 0.3f;
                m_Driver.nearClip = nearClip;

                double m = m_Driver.EffectiveViewScale;
                double log2M = m_Driver.EffectiveLog2ViewScale;

                Assert.IsFalse(double.IsNaN(m) || double.IsInfinity(m), $"nearClip={nearClip}: M が NaN/Infinity");
                Assert.Greater(m, 0.0, $"nearClip={nearClip}: M が正ではありません");
                Assert.IsFalse(
                    double.IsNaN(log2M) || double.IsInfinity(log2M), $"nearClip={nearClip}: log2(M) が NaN/Infinity");
            }
        }

        [Test]
        public void EffectiveLog2ViewScale_DoesNotMaterializeHugeViewScale()
        {
            // 2^-173 の論理 Near は M ≈ 1.2e52 を意味します。M そのものは double なら表現できますが、
            // log2 側は 173 前後という素直な値になり、GPUへ渡す経路が壊れないことを固定します。
            m_Camera.nearClipPlane = 1f;
            m_Driver.nearClip = Math.Pow(2.0, -173);

            Assert.AreEqual(173.0, m_Driver.EffectiveLog2ViewScale, 1e-6);
        }

        [Test]
        public void EffectiveNearClip_And_EffectiveFarClip_FallBackOnInvalidValues()
        {
            {
                m_Driver.nearClip = 0.0;
                Assert.AreEqual(RadialCamera.DefaultNearClip, m_Driver.EffectiveNearClip, 1e-12);
            }
            {
                m_Driver.nearClip = double.NaN;
                Assert.AreEqual(RadialCamera.DefaultNearClip, m_Driver.EffectiveNearClip, 1e-12);
            }
            {
                m_Driver.farClip = -1.0;
                Assert.AreEqual(RadialCamera.DefaultFarClip, m_Driver.EffectiveFarClip, 1e-12);
            }
            {
                m_Driver.farClip = double.PositiveInfinity;
                Assert.AreEqual(RadialCamera.DefaultFarClip, m_Driver.EffectiveFarClip, 1e-12);
            }
        }

        [Test]
        public void SetIdentityViewScale_MakesViewScaleExactlyOne()
        {
            m_Camera.nearClipPlane = 0.42f;
            m_Driver.nearClip = 1.0e-9;

            m_Driver.SetIdentityViewScale();

            Assert.AreEqual(0.42, m_Driver.nearClip, 1e-7);
            Assert.AreEqual(1.0, m_Driver.EffectiveViewScale, 1e-6);
        }

        /// <summary>
        /// 旧 <c>nearClipScale</c>（比）から論理 Near（距離）への自動移行を検証します。
        /// </summary>
        /// <remarks>
        /// 移行が壊れると、既存シーンの拡大率が黙って変わります。実データでは
        /// <c>nearClipPlane = 0.3</c> に対して <c>nearClipScale</c> が 1 / 0.1 / 0.01 なので、
        /// 論理 Near は 0.3 / 0.03 / 0.003 になり、M は 1 / 10 / 100 のまま変わらないはずです。
        /// </remarks>
        [Test]
        public void MigrateClippingPlanes_ConvertsLegacyNearClipScale()
        {
            {
                // nearClipScale=0.1、nearClipPlane=0.3 → 論理 Near=0.03、M=10。
                SetLegacyState(nearClipScale: 0.1f, schemaVersion: 0);
                m_Camera.nearClipPlane = 0.3f;

                InvokeMigration();

                Assert.AreEqual(0.03, m_Driver.nearClip, 0.03 * 1e-6);
                Assert.AreEqual(10.0, m_Driver.EffectiveViewScale, 1e-6);
                Assert.AreEqual(RadialCamera.DefaultFarClip, m_Driver.farClip, 1e-12);
            }
            {
                // 二度実行しても二重に適用されない（刻印済みなので素通し）。
                double nearAfterFirst = m_Driver.nearClip;
                InvokeMigration();
                Assert.AreEqual(nearAfterFirst, m_Driver.nearClip, 1e-12);
            }
            {
                // 既に新スキーマなら、旧値が残っていても書き換えない。
                SetLegacyState(nearClipScale: 0.5f, schemaVersion: 1);
                m_Driver.nearClip = 1.0e-9;

                InvokeMigration();

                Assert.AreEqual(1.0e-9, m_Driver.nearClip, 1e-18);
            }
        }

        [Test]
        public void MigrateClippingPlanes_WithoutCamera_DoesNotStampSchema()
        {
            // Cameraが無い間に刻印してしまうと、二度と正しい値へ移行できなくなります。
            var bare = new GameObject("RadialCameraViewScaleTests_NoCamera");
            try
            {
                var driver = bare.AddComponent<RadialCamera>();
                SetLegacyState(driver, nearClipScale: 0.1f, schemaVersion: 0);

                InvokeMigration(driver);

                Assert.AreEqual(0, GetSchemaVersion(driver), "Cameraが無いのにスキーマ版を刻印しています。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bare);
            }
        }

        private void SetLegacyState(float nearClipScale, int schemaVersion)
        {
            SetLegacyState(m_Driver, nearClipScale, schemaVersion);
        }

        private static void SetLegacyState(RadialCamera driver, float nearClipScale, int schemaVersion)
        {
            FindField("m_LegacyNearClipScale").SetValue(driver, nearClipScale);
            FindField("m_ClippingSchemaVersion").SetValue(driver, schemaVersion);
        }

        private static int GetSchemaVersion(RadialCamera driver)
        {
            return (int)FindField("m_ClippingSchemaVersion").GetValue(driver);
        }

        private void InvokeMigration()
        {
            InvokeMigration(m_Driver);
        }

        /// <summary>
        /// 移行はEdit ModeではOnValidate、RuntimeではAwakeから走ります。テストからは
        /// どちらの入口も直接呼べないため、実体をリフレクションで叩きます。
        /// </summary>
        private static void InvokeMigration(RadialCamera driver)
        {
            MethodInfo method = typeof(RadialCamera).GetMethod(
                "MigrateClippingPlanesIfNeeded", BindingFlags.Instance | BindingFlags.NonPublic) ??
                throw new MissingMethodException(nameof(RadialCamera), "MigrateClippingPlanesIfNeeded");
            method.Invoke(driver, null);
        }

        private static FieldInfo FindField(string name)
        {
            return typeof(RadialCamera).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ??
                throw new MissingFieldException(nameof(RadialCamera), name);
        }
    }
}
