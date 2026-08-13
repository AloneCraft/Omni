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
    }
}
