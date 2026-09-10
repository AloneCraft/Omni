using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Material import中の一時状態と恒久的な非対応診断を分離できることを検証します。</summary>
    [TestFixture]
    public sealed class RadialMaterialPreparationStateTests
    {
        [SetUp]
        public void SetUp()
        {
            RadialMaterialPreparationState.ResetForTests();
            RadialGlobalRenderSystem.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            RadialMaterialPreparationState.ResetForTests();
            RadialGlobalRenderSystem.ClearAll();
        }

        /// <summary>入れ子になった生成処理は最後のscopeが終了するまでPendingを維持します。</summary>
        [Test]
        public void NestedScopes_ReleasePendingStateOnlyAfterLastDispose()
        {
            System.IDisposable outer = RadialMaterialPreparationState.Begin();
            System.IDisposable inner = RadialMaterialPreparationState.Begin();

            Assert.That(RadialMaterialPreparationState.IsExplicitlyPending, Is.True);
            inner.Dispose();
            Assert.That(RadialMaterialPreparationState.IsExplicitlyPending, Is.True);
            outer.Dispose();
            Assert.That(RadialMaterialPreparationState.IsExplicitlyPending, Is.False);
        }

        /// <summary>
        /// Import中に観測した非対応状態は警告済みとして消費せず、終了後も非対応なら
        /// 通常の一度限り警告を出せることを保証します。
        /// </summary>
        [Test]
        public void CompatibilityWarning_IsDeferredDuringPreparationAndEmittedAfterwards()
        {
            var owner = new GameObject("Radial preparation warning target");
            MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
            try
            {
                using (RadialMaterialPreparationState.Begin())
                {
                    RadialGlobalRenderSystem
                        .WarnNonRadialRendererCompatibilityForTests(renderer);
                    Assert.That(
                        RadialGlobalRenderSystem.CompatibilityWarningCallbackCount,
                        Is.Zero);
                }

                LogAssert.Expect(
                    LogType.Warning,
                    new Regex("Radialに非対応|not compatible with Radial"));
                RadialGlobalRenderSystem
                    .WarnNonRadialRendererCompatibilityForTests(renderer);
                Assert.That(
                    RadialGlobalRenderSystem.CompatibilityWarningCallbackCount,
                    Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }
    }
}
