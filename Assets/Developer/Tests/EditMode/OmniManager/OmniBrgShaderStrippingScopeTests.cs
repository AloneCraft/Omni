using System;
using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>BRG の variant を残す一時設定が、元の値へ確実に戻ることを検証します。</summary>
    [TestFixture]
    public sealed class OmniBrgShaderStrippingScopeTests
    {
        private OmniBrgStrippingStubSettings m_Stub;

        [SetUp]
        public void SetUp()
        {
            this.m_Stub = ScriptableObject.CreateInstance<OmniBrgStrippingStubSettings>();
        }

        [TearDown]
        public void TearDown()
        {
            if (this.m_Stub != null)
            {
                UnityEngine.Object.DestroyImmediate(this.m_Stub);
            }
        }

        /// <summary>設定を Keep All（2）にし、すでに Keep All のときは何も書きません。</summary>
        [Test]
        public void Begin()
        {
            {
                // 既定（0: Entities Graphics があれば残す）から Keep All へ書き換える
                this.m_Stub.m_BrgStripping = 0;
                using (OmniBrgShaderStrippingScope scope = OmniBrgShaderStrippingScope.Begin(new SerializedObject(this.m_Stub)))
                {
                    Assert.That(scope.Original, Is.EqualTo(0));
                    Assert.That(this.m_Stub.m_BrgStripping, Is.EqualTo(OmniBrgShaderStrippingScope.KeepAllValue));
                }
            }
            {
                // すでに Keep All なら、そのまま（元の値も Keep All）
                this.m_Stub.m_BrgStripping = OmniBrgShaderStrippingScope.KeepAllValue;
                using (OmniBrgShaderStrippingScope scope = OmniBrgShaderStrippingScope.Begin(new SerializedObject(this.m_Stub)))
                {
                    Assert.That(scope.Original, Is.EqualTo(OmniBrgShaderStrippingScope.KeepAllValue));
                    Assert.That(this.m_Stub.m_BrgStripping, Is.EqualTo(OmniBrgShaderStrippingScope.KeepAllValue));
                }
                Assert.That(this.m_Stub.m_BrgStripping, Is.EqualTo(OmniBrgShaderStrippingScope.KeepAllValue));
            }
            {
                // 設定の保存名が無い対象は、黙って進めず例外にする
                var other = new Texture2D(1, 1);
                try
                {
                    Assert.Throws<InvalidOperationException>(
                        () => OmniBrgShaderStrippingScope.Begin(new SerializedObject(other)));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(other);
                }
                Assert.Throws<InvalidOperationException>(() => OmniBrgShaderStrippingScope.Begin(null));
            }
        }

        /// <summary>元の値へ戻し、2 回目は何もしません。</summary>
        [Test]
        public void Dispose()
        {
            {
                // 0（既定）へ戻る
                this.m_Stub.m_BrgStripping = 0;
                OmniBrgShaderStrippingScope scope = OmniBrgShaderStrippingScope.Begin(new SerializedObject(this.m_Stub));
                scope.Dispose();
                Assert.That(this.m_Stub.m_BrgStripping, Is.EqualTo(0));
            }
            {
                // 1（Strip All）へ戻る（利用者の設定を Keep All のまま残さない）
                this.m_Stub.m_BrgStripping = 1;
                OmniBrgShaderStrippingScope scope = OmniBrgShaderStrippingScope.Begin(new SerializedObject(this.m_Stub));
                Assert.That(this.m_Stub.m_BrgStripping, Is.EqualTo(OmniBrgShaderStrippingScope.KeepAllValue));
                scope.Dispose();
                Assert.That(this.m_Stub.m_BrgStripping, Is.EqualTo(1));
            }
            {
                // 2 回目の Dispose は何もしない（戻した後に別の値へ変えても、書き戻さない）
                this.m_Stub.m_BrgStripping = 0;
                OmniBrgShaderStrippingScope scope = OmniBrgShaderStrippingScope.Begin(new SerializedObject(this.m_Stub));
                scope.Dispose();
                this.m_Stub.m_BrgStripping = 1;
                scope.Dispose();
                Assert.That(this.m_Stub.m_BrgStripping, Is.EqualTo(1));
            }
        }
    }
}
