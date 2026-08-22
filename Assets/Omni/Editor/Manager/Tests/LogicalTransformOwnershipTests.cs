using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// LogicalTransformとUnity Transformの所有権移譲、および非均一Scaleの回帰テストです。
    /// </summary>
    public sealed class LogicalTransformOwnershipTests
    {
        private GameObject m_Root;

        [TearDown]
        public void TearDown()
        {
            if (m_Root != null)
            {
                Object.DestroyImmediate(m_Root);
            }
        }

        [Test]
        public void AddLogicalTransform_CapturesSignedNonUniformLocalScale()
        {
            m_Root = new GameObject("Logical ownership test");
            m_Root.transform.localPosition = new Vector3(12.5f, -3.25f, 7.75f);
            m_Root.transform.localRotation = Quaternion.Euler(10f, 20f, 30f);
            m_Root.transform.localScale = new Vector3(-2f, 0f, 4f);

            LogicalTransform logical = m_Root.AddComponent<LogicalTransform>();

            Assert.That(logical.LogicalLocalPosition, Is.EqualTo(new double3(12.5, -3.25, 7.75)));
            Assert.That(logical.LogicalLocalScale, Is.EqualTo(new double3(-2.0, 0.0, 4.0)));
        }

        [Test]
        public void LogicalHierarchy_ComposesNonUniformScaleAsAffineBasis()
        {
            m_Root = new GameObject("Logical parent");
            LogicalTransform parent = m_Root.AddComponent<LogicalTransform>();
            parent.LogicalLocalRotation = quaternion.EulerXYZ(math.radians(new float3(0f, 0f, 45f)));
            parent.LogicalLocalScale = new double3(2.0, 1.0, 1.0);

            var childObject = new GameObject("Logical child");
            childObject.transform.SetParent(m_Root.transform, false);
            LogicalTransform child = childObject.AddComponent<LogicalTransform>();
            child.LogicalLocalRotation = quaternion.EulerXYZ(math.radians(new float3(0f, 30f, 0f)));
            child.LogicalLocalScale = new double3(1.0, 3.0, -1.0);

            Assert.That(child.TryGetWorldLogicalAffine(out _, out LogicalMatrix3x3 basis), Is.True);
            Assert.That(basis, Is.Not.EqualTo(LogicalMatrix3x3.Identity));
            Assert.That(child.TryGetWorldLogicalTrs(out _, out _, out double3 scale), Is.True);
            Assert.That(math.all(math.isfinite(scale)), Is.True);
        }

        [Test]
        public void TryDetach_RepresentablePose_BakesAndRemovesComponent()
        {
            m_Root = new GameObject("Detach test");
            LogicalTransform logical = m_Root.AddComponent<LogicalTransform>();
            logical.LogicalLocalPosition = new double3(1_000_000.25, -2.5, 3.0);
            logical.LogicalLocalScale = new double3(-2.0, 0.0, 4.0);

            bool detached = logical.TryDetach(out LogicalDetachResult result);

            Assert.That(detached, Is.True, result.Message);
            Assert.That(m_Root.GetComponent<LogicalTransform>(), Is.Null);
            Assert.That(m_Root.transform.localScale, Is.EqualTo(new Vector3(-2f, 0f, 4f)));
            Assert.That(float.IsFinite(m_Root.transform.localPosition.x), Is.True);
        }

        [Test]
        public void TryDetach_OutOfFloatRange_FailsWithoutRemovingComponent()
        {
            m_Root = new GameObject("Detach overflow test");
            LogicalTransform logical = m_Root.AddComponent<LogicalTransform>();
            Assert.That(LogicalScalar.TryParseExact(
                "100000000000000000000000000000000000000000000000000",
                out LogicalScalar huge), Is.True);
            logical.ExactLocalPosition = new LogicalVector3(huge, LogicalScalar.Zero, LogicalScalar.Zero);

            bool detached = logical.TryDetach(out LogicalDetachResult result);

            Assert.That(detached, Is.False);
            Assert.That(result.Status, Is.EqualTo(LogicalDetachStatus.FloatRangeExceeded));
            Assert.That(m_Root.GetComponent<LogicalTransform>(), Is.SameAs(logical));
            Assert.That(float.IsFinite(m_Root.transform.localPosition.x), Is.True);
        }

        [Test]
        public void RadialTransform_HugePositionAndSmallerHugeScale_KeepIndependentExponents()
        {
            m_Root = new GameObject("Radial center");

            var targetObject = new GameObject("Radial target");
            LogicalTransform target = targetObject.AddComponent<LogicalTransform>();
            Assert.That(LogicalScalar.TryParseExact(
                "100000000000000000000000000000000000000000000000000",
                out LogicalScalar position), Is.True);
            Assert.That(LogicalScalar.TryParseExact(
                "10000000000000000000000000000000000000000",
                out LogicalScalar scale), Is.True);
            target.ExactLocalPosition =
                new LogicalVector3(position, LogicalScalar.Zero, LogicalScalar.Zero);
            target.ExactLocalScale = new LogicalVector3(scale, scale, scale);

            Assert.That(
                RadialTransform.TryCreate(m_Root.transform, targetObject.transform, out RadialTransform radial),
                Is.True);
            Assert.That(radial.PrecisionGuaranteed, Is.True);
            Assert.That(radial.RelativePositionExponent, Is.GreaterThan(radial.BasisExponent));
            Assert.That(radial.RelativePositionMantissa.x, Is.Not.Zero);
            Assert.That(radial.BasisRow0.x, Is.Not.Zero);

            Object.DestroyImmediate(targetObject);
        }

        [Test]
        public void IsPoseNeutralizedForFiniteProxy()
        {
            {
                //安全域内では中立化しないことのテスト
                m_Root = new GameObject("Neutralize inside");
                LogicalTransform logical = m_Root.AddComponent<LogicalTransform>();
                logical.LogicalLocalPosition = new double3(1234.5, 0.0, 0.0);
                logical.SyncUnityTransform();

                Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.False);
                Assert.That(m_Root.transform.localPosition.x, Is.EqualTo(1234.5f).Within(0.01f));
            }
            {
                //安全域外だがUnityネイティブが表現できる範囲内では、正本ではない扱いに
                //なりつつも、プレースホルダ(0/1)ではなく精度を落とした実値が書かれることのテスト。
                LogicalTransform logical = m_Root.GetComponent<LogicalTransform>();
                logical.LogicalLocalPosition = new double3(12289.5, 0.0, 0.0);
                logical.SyncUnityTransform();

                Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
                Assert.That(logical.IsUnityTransformPlaceholder, Is.False);
                Assert.That(m_Root.transform.localPosition.x, Is.EqualTo(12289.5f).Within(0.01f));
            }
            {
                //Unityネイティブが実際に破綻する限界を超える場合だけ、プレースホルダ(0/1)が
                //書かれることのテスト。
                LogicalTransform logical = m_Root.GetComponent<LogicalTransform>();
                logical.LogicalLocalPosition = new double3(5.0e19, 0.0, 0.0);
                logical.SyncUnityTransform();

                Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
                Assert.That(logical.IsUnityTransformPlaceholder, Is.True);
                Assert.That(m_Root.transform.localPosition, Is.EqualTo(Vector3.zero));
            }
        }

        [Test]
        public void Update()
        {
            {
                //祖先が動いただけでは論理姿勢を取り込まないことのテスト。
                //以前はRecordWrittenPoseがワールドで記録していたため、親の移動を
                //「Scene Viewでドラッグされた」と誤検出し、論理姿勢を上書きしていた。
                m_Root = new GameObject("Ancestor move");
                m_Root.AddComponent<LogicalTransform>();

                var childObject = new GameObject("Ancestor move child");
                childObject.transform.SetParent(m_Root.transform, false);
                LogicalTransform child = childObject.AddComponent<LogicalTransform>();
                child.LogicalLocalPosition = new double3(3.0, 0.0, 0.0);
                child.SyncUnityTransform();

                m_Root.transform.position = new Vector3(500f, 250f, 125f);
                InvokeUpdate(child);

                Assert.That(child.LogicalLocalPosition, Is.EqualTo(new double3(3.0, 0.0, 0.0)),
                    "祖先の移動で子の論理姿勢が書き換わってはいけません。");
            }
            {
                //プレースホルダ(0/1)になった対象のTransformを外部から書き換えても、
                //論理姿勢が保持され書き戻されることのテスト。中立値(0/1)を取り込むと
                //真の姿勢が消えるため。
                Object.DestroyImmediate(m_Root);
                m_Root = new GameObject("Placeholder write");
                LogicalTransform logical = m_Root.AddComponent<LogicalTransform>();
                logical.LogicalLocalPosition = new double3(5.0e19, 0.0, 0.0);
                logical.SyncUnityTransform();
                Assert.That(logical.IsUnityTransformPlaceholder, Is.True);

                m_Root.transform.localPosition = new Vector3(5f, 6f, 7f);
                InvokeUpdate(logical);

                Assert.That(logical.LogicalLocalPosition, Is.EqualTo(new double3(5.0e19, 0.0, 0.0)),
                    "プレースホルダのTransformの値を論理姿勢へ取り込んではいけません。");
                Assert.That(m_Root.transform.localPosition, Is.EqualTo(Vector3.zero),
                    "外部の書き換えは論理値から書き戻して打ち消すべきです。");
            }
            {
                //安全域外だが精度を落とした実値が書かれている対象のTransformを外部から
                //書き換えても、論理姿勢が保持され実値へ書き戻されることのテスト
                //（実値であってもドラッグ取り込みを許すと固定小数点の正本が壊れるため）。
                Object.DestroyImmediate(m_Root);
                m_Root = new GameObject("Real value write");
                LogicalTransform logical = m_Root.AddComponent<LogicalTransform>();
                logical.LogicalLocalPosition = new double3(12289.5, 0.0, 0.0);
                logical.SyncUnityTransform();
                Assert.That(logical.IsUnityTransformPlaceholder, Is.False);

                m_Root.transform.localPosition = new Vector3(5f, 6f, 7f);
                InvokeUpdate(logical);

                Assert.That(logical.LogicalLocalPosition, Is.EqualTo(new double3(12289.5, 0.0, 0.0)),
                    "精度を落とした実値のTransformの値を論理姿勢へ取り込んではいけません。");
                Assert.That(m_Root.transform.localPosition.x, Is.EqualTo(12289.5f).Within(0.01f),
                    "外部の書き換えは論理値から書き戻して打ち消すべきです。");
            }
        }

        /// <summary>Unityメッセージの<c>Update</c>はEdit Modeテストでは自動で呼ばれないため直接叩きます。</summary>
        private static void InvokeUpdate(LogicalTransform logical)
        {
            System.Reflection.MethodInfo update = typeof(LogicalTransform).GetMethod(
                "Update",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(update, Is.Not.Null, "LogicalTransform.Updateが見つかりません。");
            update.Invoke(logical, null);
        }
    }
}
