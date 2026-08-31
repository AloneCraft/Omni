using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Core;
using Omni.Localization;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// LogicalTransformが安全域外でもUnity Transformへ実値を書くようになったこと
    /// （プレースホルダとの切り替え、外部書き換えの検出）の回帰テストです。
    /// </summary>
    public sealed class LogicalTransformSyncTests
    {
        private GameObject m_Target;
        private string m_PreviousLocale;

        [SetUp]
        public void SetUp()
        {
            m_PreviousLocale = OmniL10n.CurrentLocale;
            OmniL10n.SetLocale("en");
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Target != null)
            {
                Object.DestroyImmediate(m_Target);
            }

            OmniL10n.SetLocale(m_PreviousLocale);
        }

        [Test]
        public void SyncUnityTransform()
        {
            {
                //安全域は超えるがUnityネイティブが表現できる範囲内では、Scaleも含めて
                //実値が書かれることのテスト。
                m_Target = new GameObject("Sync real value");
                LogicalTransform logical = m_Target.AddComponent<LogicalTransform>();
                logical.LocalPosition = Vector("123456.5", "0", "0");
                logical.LocalScale = Vector("654321.5", "1", "1");
                logical.SyncUnityTransform();

                Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
                Assert.That(logical.IsUnityTransformPlaceholder, Is.False);
                Assert.That(m_Target.transform.localPosition.x, Is.EqualTo(123456.5f).Within(1.0f));
                Assert.That(m_Target.transform.localScale.x, Is.EqualTo(654321.5f).Within(1.0f));
            }
            {
                //Unityネイティブが実際に破綻する限界(WorldPoseNativeLimit=1e18)を超える場合は、
                //従来どおりプレースホルダ(0/1)が書かれることのテスト。
                Object.DestroyImmediate(m_Target);
                m_Target = new GameObject("Sync placeholder");
                LogicalTransform logical = m_Target.AddComponent<LogicalTransform>();
                logical.LocalPosition = Vector("2e18", "0", "0");
                logical.SyncUnityTransform();

                Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
                Assert.That(logical.IsUnityTransformPlaceholder, Is.True);
                Assert.That(m_Target.transform.localPosition, Is.EqualTo(Vector3.zero));
                Assert.That(m_Target.transform.localScale, Is.EqualTo(Vector3.one));
            }
        }

        [Test]
        public void HasDetectedConflictingWriter()
        {
            {
                //安全域外で精度を落とした実値が書かれている状態でも、SyncUnityTransform以外の
                //経路でTransformが書き換えられれば検出することのテスト。実値であっても
                //単一書き手の不変条件（正本はLogicalTransformだけ）は変わらないことの確認。
                m_Target = new GameObject("Conflicting writer on real value");
                LogicalTransform logical = m_Target.AddComponent<LogicalTransform>();
                logical.LocalPosition = Vector("123456.5", "0", "0");
                logical.SyncUnityTransform();
                Assert.That(logical.HasDetectedConflictingWriter, Is.False);

                m_Target.transform.localPosition = new Vector3(1.0f, 2.0f, 3.0f);
                LogAssert.Expect(LogType.Error, new Regex("Transform was modified through a path other than.*"));
                logical.SyncUnityTransform();

                Assert.That(logical.HasDetectedConflictingWriter, Is.True);
                Assert.That(m_Target.transform.localPosition.x, Is.EqualTo(123456.5f).Within(1.0f),
                    "外部の書き換え後も、次の同期で論理値からTransformが書き戻されるべきです。");
            }
            {
                //通常どおりLogicalTransform経由でだけ値を変えている間は、意図した変化であり
                //検出してはいけないことのテスト。
                Object.DestroyImmediate(m_Target);
                m_Target = new GameObject("No conflict");
                LogicalTransform logical = m_Target.AddComponent<LogicalTransform>();
                logical.LocalPosition = Vector("10", "0", "0");
                logical.SyncUnityTransform();
                logical.LocalPosition = Vector("20", "0", "0");
                logical.SyncUnityTransform();

                Assert.That(logical.HasDetectedConflictingWriter, Is.False);
            }
        }

        [Test]
        public void DisabledLogicalTransform_OnValidate_DoesNotRewriteNativeProxy()
        {
            m_Target = new GameObject("Disabled native proxy");
            LogicalTransform logical = m_Target.AddComponent<LogicalTransform>();
            logical.LocalPosition = Vector("7622290", "0", "0");
            logical.LocalScale = Vector("4879400", "4879400", "4879400");
            logical.SyncUnityTransform();
            logical.enabled = false;

            var proxyPosition = new Vector3(0f, 0f, 2.0e9f);
            var proxyScale = new Vector3(10f, 10f, 10f);
            m_Target.transform.localPosition = proxyPosition;
            m_Target.transform.localScale = proxyScale;

            System.Reflection.MethodInfo onValidate = typeof(LogicalTransform).GetMethod(
                "OnValidate",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);
            Assert.That(onValidate, Is.Not.Null);
            onValidate.Invoke(logical, null);

            Assert.That(m_Target.transform.localPosition, Is.EqualTo(proxyPosition));
            Assert.That(m_Target.transform.localScale, Is.EqualTo(proxyScale));
            Assert.That(logical.LocalPosition, Is.EqualTo(Vector("7622290", "0", "0")));
            Assert.That(logical.LocalScale,
                Is.EqualTo(Vector("4879400", "4879400", "4879400")));
        }

        private static LogicalVector3 Vector(string x, string y, string z)
        {
            Assert.That(LogicalScalar.TryParse(x, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryParse(y, out LogicalScalar sy), Is.True);
            Assert.That(LogicalScalar.TryParse(z, out LogicalScalar sz), Is.True);
            return new LogicalVector3(sx, sy, sz);
        }
    }
}
