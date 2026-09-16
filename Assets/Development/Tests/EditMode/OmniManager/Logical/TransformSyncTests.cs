using Omni.Editor.Manager.Tests;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Core;
using Omni.Localization;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalTransformSyncTests")]
    /// <summary>
    /// LogicalTransformが安全域外でもUnity Transformへ実値を書くようになったこと
    /// （プレースホルダとの切り替え、外部書き換えの検出）の回帰テストです。
    /// </summary>
    public sealed class TransformSyncTests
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
                Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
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
                Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("2e18", "0", "0");
                logical.SyncUnityTransform();

                Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
                Assert.That(logical.IsUnityTransformPlaceholder, Is.True);
                Assert.That(m_Target.transform.localPosition, Is.EqualTo(global::UnityEngine.Vector3.zero));
                Assert.That(m_Target.transform.localScale, Is.EqualTo(global::UnityEngine.Vector3.one));
            }
        }

        [Test]
        public void RadialCameraOutsidePhysicalSafety_NeutralizesOnlyNativePosition()
        {
            m_Target = new GameObject("Radial camera native position proxy");
            m_Target.AddComponent<Camera>();
            m_Target.AddComponent<RadialCamera>();
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("123456.5", "-65432.25", "77777.75");

            global::UnityEngine.Quaternion expectedRotation = global::UnityEngine.Quaternion.Euler(17.0f, 123.0f, -8.0f);
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                expectedRotation.x,
                expectedRotation.y,
                expectedRotation.z,
                expectedRotation.w,
                out Omni.Logical.Quaternion logicalRotation), Is.True);
            logical.LocalRotation = logicalRotation;

            logical.SyncUnityTransform();

            Assert.That(logical.LocalPosition,
                Is.EqualTo(Vector("123456.5", "-65432.25", "77777.75")),
                "native proxyへ狭小化しても論理Camera位置を変更してはいけません。");
            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
            Assert.That(logical.IsUnityTransformPlaceholder, Is.False,
                "Radial Camera原点proxyはfloat表現不能のplaceholderとは区別します。");
            Assert.That(m_Target.transform.localPosition, Is.EqualTo(global::UnityEngine.Vector3.zero),
                "安全域外のRadial Camera位置をUnity native Cameraへ渡してはいけません。");
            Assert.That(global::UnityEngine.Quaternion.Angle(
                m_Target.transform.localRotation, expectedRotation), Is.LessThan(0.01f),
                "Camera-relative描画でもnative Camera回転は維持する必要があります。");

            logical.LocalPosition = Vector("25", "-10", "5");
            logical.SyncUnityTransform();

            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.False);
            Assert.That(
                m_Target.transform.localPosition,
                Is.EqualTo(new global::UnityEngine.Vector3(25.0f, -10.0f, 5.0f)),
                "安全域内へ戻ったRadial Cameraは通常native位置へ復帰する必要があります。");
        }

        [Test]
        public void RadialCameraOutsidePhysicalSafety_SmallRotationUpdatesEverySync()
        {
            // 月距離でnative位置が原点proxyになっていても、0.01度の回転差を省略してはいけません。
            // UnityのQuaternion == / != は近似比較なので、ここで使うと数フレーム止まってから視線が跳びます。
            m_Target = new GameObject("Radial camera exact rotation proxy");
            m_Target.AddComponent<Camera>();
            m_Target.AddComponent<RadialCamera>();
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("384400000", "0", "0");
            logical.LocalRotation = Omni.Logical.Quaternion.Identity;
            logical.SyncUnityTransform();

            global::UnityEngine.Quaternion expected =
                global::UnityEngine.Quaternion.Euler(0.0f, 0.01f, 0.0f);
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                expected.x,
                expected.y,
                expected.z,
                expected.w,
                out Omni.Logical.Quaternion smallRotation), Is.True);

            logical.LocalRotation = smallRotation;
            logical.SyncUnityTransform();

            Assert.That(m_Target.transform.localPosition,
                Is.EqualTo(global::UnityEngine.Vector3.zero),
                "Radial Cameraは巨大論理位置をnative Cameraへ渡してはいけません。");
            Assert.That(m_Target.transform.localRotation.x,
                Is.EqualTo(expected.x).Within(1.0e-7f));
            Assert.That(m_Target.transform.localRotation.y,
                Is.EqualTo(expected.y).Within(1.0e-7f),
                "近似Quaternion比較で0.01度の回転同期を省略してはいけません。");
            Assert.That(m_Target.transform.localRotation.z,
                Is.EqualTo(expected.z).Within(1.0e-7f));
            Assert.That(m_Target.transform.localRotation.w,
                Is.EqualTo(expected.w).Within(1.0e-7f));
        }

        [Test]
        public void RepeatedProxyPoseSync_InvalidatesTargetCacheOnlyOnClassificationTransition()
        {
            m_Target = new GameObject("Stable logical proxy classification");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("123456.5", "0", "0");
            logical.SyncUnityTransform();
            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);

            OmniRenderCacheStamp stableProxyStamp = OmniRenderCacheCoherency.Capture();
            logical.LocalPosition = Vector("223456.5", "100", "-50");
            logical.SyncUnityTransform();

            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
            Assert.That(OmniRenderCacheCoherency.IsCurrent(
                in stableProxyStamp,
                OmniRenderCacheDomain.RendererCompatibility |
                OmniRenderCacheDomain.RendererState), Is.True,
                "同じproxy分類内の論理姿勢更新で全Renderer target cacheをdirtyにしてはいけません。");

            OmniRenderCacheStamp beforeExitStamp = OmniRenderCacheCoherency.Capture();
            logical.LocalPosition = Vector("1", "2", "3");
            logical.SyncUnityTransform();

            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.False);
            Assert.That(OmniRenderCacheCoherency.IsCurrent(
                in beforeExitStamp,
                OmniRenderCacheDomain.RendererCompatibility |
                OmniRenderCacheDomain.RendererState), Is.False,
                "proxy分類を抜ける遷移ではtarget cacheを必ずdirtyにする必要があります。");
        }

        [Test]
        public void HasDetectedConflictingWriter()
        {
            {
                //安全域外で精度を落とした実値が書かれている状態でも、SyncUnityTransform以外の
                //経路でTransformが書き換えられれば検出することのテスト。実値であっても
                //単一書き手の不変条件（正本はLogicalTransformだけ）は変わらないことの確認。
                m_Target = new GameObject("Conflicting writer on real value");
                Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("123456.5", "0", "0");
                logical.SyncUnityTransform();
                Assert.That(logical.HasDetectedConflictingWriter, Is.False);

                m_Target.transform.localPosition = new global::UnityEngine.Vector3(1.0f, 2.0f, 3.0f);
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
                Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
                logical.LocalPosition = Vector("10", "0", "0");
                logical.SyncUnityTransform();
                logical.LocalPosition = Vector("20", "0", "0");
                logical.SyncUnityTransform();

                Assert.That(logical.HasDetectedConflictingWriter, Is.False);
            }
        }

        [Test]
        public void DisabledTransform_OnValidate_DoesNotRewriteNativeProxy()
        {
            m_Target = new GameObject("Disabled native proxy");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("7622290", "0", "0");
            logical.LocalScale = Vector("4879400", "4879400", "4879400");
            logical.SyncUnityTransform();
            logical.enabled = false;

            var proxyPosition = new global::UnityEngine.Vector3(0f, 0f, 2.0e9f);
            var proxyScale = new global::UnityEngine.Vector3(10f, 10f, 10f);
            m_Target.transform.localPosition = proxyPosition;
            m_Target.transform.localScale = proxyScale;

            System.Reflection.MethodInfo onValidate = typeof(Omni.Logical.Transform).GetMethod(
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

        private static Omni.Logical.Vector3 Vector(string x, string y, string z)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(x, out Omni.Logical.Scalar sx), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse(y, out Omni.Logical.Scalar sy), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse(z, out Omni.Logical.Scalar sz), Is.True);
            return new Omni.Logical.Vector3(sx, sy, sz);
        }
    }
}
