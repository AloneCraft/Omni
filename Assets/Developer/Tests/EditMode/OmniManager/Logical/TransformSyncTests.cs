using Omni.Editor.Manager.Tests;
using System.Reflection;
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

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void Reenable_PreservesLogicalPoseBelowFloatUlp(bool componentOnly, bool initiallyInactive)
        {
            m_Target = new GameObject("LargeWorld subpixel gap");
            m_Target.transform.localPosition = new UnityEngine.Vector3(50000f, 0, 0);
            if (initiallyInactive) m_Target.SetActive(false);
            var logical = Omni.Logical.Transform.AddTo(m_Target);
            var expected = Vector("50000.0014", "-2.000000001", "0");
            var scale = Vector("1.000000001", "2", "3");
            logical.LocalPosition = expected;
            logical.LocalScale = scale;
            logical.SyncUnityTransform();
            Assert.That(m_Target.transform.localPosition.x, Is.EqualTo(50000f));
            for (int i = 0; i < 2; ++i)
            {
                if (componentOnly)
                {
                    logical.enabled = false;
                    logical.enabled = true;
                }
                else
                {
                    m_Target.SetActive(false);
                    m_Target.SetActive(true);
                }
                Assert.That(logical.LocalPosition, Is.EqualTo(expected));
                Assert.That(logical.LocalScale, Is.EqualTo(scale));
            }
        }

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
        public void OnAfterDeserialize_MissingWorldCachePayload_RecomputesBeforeNativeSync()
        {
            m_Target = new GameObject("Reloaded Logical pose without a Renderer");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            Omni.Logical.Vector3 expectedPosition = Vector("2e18", "0", "0");
            Omni.Logical.Vector3 expectedScale = Vector("9.4607304725808e20", "9.4607304725808e20", "9.4607304725808e20");
            logical.LocalPosition = expectedPosition;
            logical.LocalScale = expectedScale;
            Assert.That(logical.TryGetWorldAffine(out _, out _), Is.True);

            // Hot Reloadはprivateなキャッシュ管理値を保持しても、Unityがserializeできない
            // readonlyな計算結果は保持しません。その部分状態だけを再現し、公開結果を検証します。
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(Omni.Logical.Transform).GetField("m_WorldCoreCachePosition", flags)!
                .SetValue(logical, default(Omni.Logical.Position3));
            typeof(Omni.Logical.Transform).GetField("m_WorldCoreCacheBasis", flags)!
                .SetValue(logical, default(Omni.Logical.Matrix3x3));

            logical.OnAfterDeserialize();
            logical.SyncUnityTransform();

            Assert.That(logical.IsUnityTransformPlaceholder, Is.True);
            Assert.That(m_Target.transform.localPosition, Is.EqualTo(global::UnityEngine.Vector3.zero));
            Assert.That(m_Target.transform.localScale, Is.EqualTo(global::UnityEngine.Vector3.one));
            Assert.That(logical.LocalPosition, Is.EqualTo(expectedPosition));
            Assert.That(logical.LocalScale, Is.EqualTo(expectedScale));
        }

        [Test]
        public void ChildOfAPlaceholderAncestorKeepsItsLogicalWorldPosition()
        {
            //祖先がUnityネイティブの限界(1e18)を超えて中立の代理値(原点)に置き換わっても、
            //自分の論理ワールド位置が限界に収まる子孫は、Unity のワールド位置が論理ワールド位置になることのテスト。
            //(以前は論理ローカル値をそのまま書いたため、子孫が祖先の分だけ遠くへずれ、Invalid worldAABB になっていた。CosmicHierarchy の太陽系)
            m_Target = new GameObject("Far ancestor");
            Omni.Logical.Transform parent = m_Target.AddComponent<Omni.Logical.Transform>();
            parent.LocalPosition = Vector("3e20", "0", "0");
            parent.SyncUnityTransform();
            var childObject = new GameObject("Near child");
            childObject.transform.SetParent(m_Target.transform, false);
            Omni.Logical.Transform child = childObject.AddComponent<Omni.Logical.Transform>();
            child.LocalPosition = Vector("-299999999999999999995", "2", "0");
            child.SyncUnityTransform();
            var grandchildObject = new GameObject("Grandchild");
            grandchildObject.transform.SetParent(childObject.transform, false);
            Omni.Logical.Transform grandchild = grandchildObject.AddComponent<Omni.Logical.Transform>();
            grandchild.LocalPosition = Vector("1", "0", "0");
            grandchild.SyncUnityTransform();

            Assert.That(parent.IsUnityTransformPlaceholder, Is.True);
            Assert.That(m_Target.transform.position.x, Is.EqualTo(0f));
            Assert.That(child.IsUnityTransformPlaceholder, Is.False);
            Assert.That(childObject.transform.position.x, Is.EqualTo(5f).Within(1e-3f));
            Assert.That(childObject.transform.position.y, Is.EqualTo(2f).Within(1e-3f));
            Assert.That(grandchildObject.transform.position.x, Is.EqualTo(6f).Within(1e-3f), "the grandchild follows the compensated child");
        }

        [Test]
        public void DescendantsOfAPlaceholderAncestorDoNotDependOnTheSyncOrder()
        {
            //子孫から先に同期しても(Scene を開いたときの OnEnable の順番など)、親の Unity 姿勢が変わると子が書き直され、
            //最後は論理のワールド位置になることのテスト。
            m_Target = new GameObject("Far ancestor");
            Omni.Logical.Transform parent = m_Target.AddComponent<Omni.Logical.Transform>();
            var childObject = new GameObject("Near child");
            childObject.transform.SetParent(m_Target.transform, false);
            Omni.Logical.Transform child = childObject.AddComponent<Omni.Logical.Transform>();
            var grandchildObject = new GameObject("Grandchild");
            grandchildObject.transform.SetParent(childObject.transform, false);
            Omni.Logical.Transform grandchild = grandchildObject.AddComponent<Omni.Logical.Transform>();
            parent.LocalPosition = Vector("3e20", "0", "0");
            child.LocalPosition = Vector("-299999999999999999995", "0", "0");
            grandchild.LocalPosition = Vector("1", "0", "0");
            grandchild.SyncUnityTransform();
            child.SyncUnityTransform();
            parent.SyncUnityTransform();

            Assert.That(childObject.transform.position.x, Is.EqualTo(5f).Within(1e-3f));
            Assert.That(grandchildObject.transform.position.x, Is.EqualTo(6f).Within(1e-3f));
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

        /// <summary>proxyが必要な状態を保ったままplaceholderだけが変わる場合も、一度だけ収集を失効させます。</summary>
        [Test]
        public void PlaceholderClassification_TransitionsInvalidateOnce_StableClassificationDoesNot()
        {
            m_Target = new GameObject("Logical placeholder classification transitions");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("123456.5", "0", "0");
            logical.SyncUnityTransform();
            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
            Assert.That(logical.IsUnityTransformPlaceholder, Is.False);
            RadialGlobalRenderSystem.EnsureTargetsCollected();

            var beforeEntry = OmniRenderCacheCoherency.Capture();
            logical.LocalPosition = Vector("2e18", "0", "0");
            logical.SyncUnityTransform();

            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
            Assert.That(logical.IsUnityTransformPlaceholder, Is.True);
            Assert.That(m_Target.transform.localPosition, Is.EqualTo(global::UnityEngine.Vector3.zero));
            var afterEntry = OmniRenderCacheCoherency.Capture();
            Assert.That(afterEntry.RendererCompatibility,
                Is.EqualTo(beforeEntry.RendererCompatibility + 1UL));
            Assert.That(afterEntry.RendererState, Is.EqualTo(beforeEntry.RendererState + 1UL));

            // placeholder内の通常移動で全体収集を増やさない契約を同じ境界で確認します。
            logical.LocalPosition = Vector("3e18", "0", "0");
            logical.SyncUnityTransform();
            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
            Assert.That(logical.IsUnityTransformPlaceholder, Is.True);
            Assert.That(OmniRenderCacheCoherency.IsCurrent(
                in afterEntry,
                OmniRenderCacheDomain.RendererCompatibility | OmniRenderCacheDomain.RendererState),
                Is.True);

            var beforeExit = OmniRenderCacheCoherency.Capture();
            logical.LocalPosition = Vector("223456.5", "0", "0");
            logical.SyncUnityTransform();

            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
            Assert.That(logical.IsUnityTransformPlaceholder, Is.False);
            Assert.That(m_Target.transform.localPosition.x, Is.EqualTo(223456.5f));
            var afterExit = OmniRenderCacheCoherency.Capture();
            Assert.That(afterExit.RendererCompatibility,
                Is.EqualTo(beforeExit.RendererCompatibility + 1UL));
            Assert.That(afterExit.RendererState, Is.EqualTo(beforeExit.RendererState + 1UL));
        }

        /// <summary>分類変更は姿勢通知と区別し、新しい分類を公開してからnative姿勢の書込み前に失効を配送します。</summary>
        [Test]
        public void ProxyClassificationInvalidation_SeesNewFlagsBeforeNativePoseWrite()
        {
            m_Target = new GameObject("Logical proxy classification notification order");
            Omni.Logical.Transform logical = m_Target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("123456.5", "0", "0");
            logical.SyncUnityTransform();
            Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
            Assert.That(logical.IsUnityTransformPlaceholder, Is.False);
            RadialGlobalRenderSystem.EnsureTargetsCollected();
            global::UnityEngine.Vector3 nativeBefore = m_Target.transform.localPosition;

            var notifications = new System.Collections.Generic.List<string>();
            bool placeholderDuringPoseNotification = true;
            bool proxyDuringInvalidation = false;
            bool placeholderDuringInvalidation = false;
            global::UnityEngine.Vector3 nativeDuringInvalidation = default;
            int hierarchyNotifications = 0;
            System.Action<Omni.Logical.Transform> poseObserver = changed =>
            {
                if (changed == logical)
                {
                    notifications.Add("pose");
                    placeholderDuringPoseNotification = logical.IsUnityTransformPlaceholder;
                }
            };
            System.Action<Omni.Logical.Transform> hierarchyObserver = changed =>
            {
                if (changed == logical)
                {
                    hierarchyNotifications++;
                }
            };
            System.Action invalidationObserver = () =>
            {
                // 再収集やAssertをcallback内で行わず、現在の状態だけを記録します。
                notifications.Add("invalidation");
                proxyDuringInvalidation = logical.IsPoseNeutralizedForFiniteProxy;
                placeholderDuringInvalidation = logical.IsUnityTransformPlaceholder;
                nativeDuringInvalidation = m_Target.transform.localPosition;
            };

            Omni.Logical.Transform.RenderPoseChanged += poseObserver;
            Omni.Logical.Transform.RenderHierarchyChanged += hierarchyObserver;
            RadialGlobalRenderSystem.ViewportVetoInvalidated += invalidationObserver;
            try
            {
                logical.LocalPosition = Vector("2e18", "0", "0");
                logical.SyncUnityTransform();
            }
            finally
            {
                RadialGlobalRenderSystem.ViewportVetoInvalidated -= invalidationObserver;
                Omni.Logical.Transform.RenderHierarchyChanged -= hierarchyObserver;
                Omni.Logical.Transform.RenderPoseChanged -= poseObserver;
            }

            Assert.That(notifications, Is.EqualTo(new[] { "pose", "invalidation" }));
            Assert.That(placeholderDuringPoseNotification, Is.False,
                "raw姿勢通知の時点ではSyncによる分類更新はまだ行われていません。");
            Assert.That(hierarchyNotifications, Is.Zero,
                "proxy分類だけの変化を親子関係の変更通知へ流してはいけません。");
            Assert.That(proxyDuringInvalidation, Is.True);
            Assert.That(placeholderDuringInvalidation, Is.True);
            Assert.That(nativeDuringInvalidation, Is.EqualTo(nativeBefore),
                "分類更新後の失効は、既存どおりnative姿勢を書き換える前に配送します。");
            Assert.That(m_Target.transform.localPosition, Is.EqualTo(global::UnityEngine.Vector3.zero));
            Assert.That(logical.LocalPosition, Is.EqualTo(Vector("2e18", "0", "0")));
        }

        private static Omni.Logical.Vector3 Vector(string x, string y, string z) => Omni.Editor.Manager.Tests.LogicalTestValues.Vector(x, y, z);
    }
}
