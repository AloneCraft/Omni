using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>LogicalRenderPoseとLogicalAabbのLogical正本契約を検証します。</summary>
    [TestFixture]
    public sealed class LogicalRenderPoseTests
    {
        [Test]
        public void LogicalOwnerChild_PreservesHugePositionAndLocalOffset()
        {
            var ownerObject = new GameObject("LogicalRenderPose Owner");
            var childObject = new GameObject("LogicalRenderPose Child");
            try
            {
                LogicalTransform owner = ownerObject.AddComponent<LogicalTransform>();
                owner.LocalPosition = new LogicalVector3(
                    Logical("1e20"), Logical("-1e20"), Logical("1e20"));
                owner.LocalRotation = LogicalQuaternion.Identity;
                owner.LocalScale = LogicalVector3.One;

                childObject.transform.SetParent(ownerObject.transform, false);
                childObject.transform.localPosition = new Vector3(1f, 2f, 3f);

                Assert.That(
                    LogicalRenderPose.TryResolve(
                        childObject.transform, out LogicalRenderPose pose),
                    Is.True);
                Assert.That(pose.PrecisionGuaranteed, Is.True);
                Assert.That(
                    pose.TryGetRelative(
                        new LogicalPosition3(owner.LocalPosition),
                        out LogicalVector3 relative),
                    Is.True);
                Assert.That(relative, Is.EqualTo(Vector(1f, 2f, 3f)));
            }
            finally
            {
                Object.DestroyImmediate(childObject);
                Object.DestroyImmediate(ownerObject);
            }
        }

        [Test]
        public void FloatFallback_ConvertsPositionAndBasisAtLogicalBoundary()
        {
            var target = new GameObject("LogicalRenderPose Fallback");
            try
            {
                target.transform.position = new Vector3(10f, -20f, 30f);
                target.transform.rotation = Quaternion.identity;
                target.transform.localScale = new Vector3(2f, 3f, 4f);

                Assert.That(
                    LogicalRenderPose.TryResolve(
                        target.transform, out LogicalRenderPose pose),
                    Is.True);
                Assert.That(pose.PrecisionGuaranteed, Is.False);
                Assert.That(
                    pose.TryGetWorldPosition(out LogicalPosition3 position),
                    Is.True);
                Assert.That(position.Value, Is.EqualTo(Vector(10f, -20f, 30f)));
                Assert.That(pose.Basis.M00, Is.EqualTo(Logical(2f)));
                Assert.That(pose.Basis.M11, Is.EqualTo(Logical(3f)));
                Assert.That(pose.Basis.M22, Is.EqualTo(Logical(4f)));
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void TryGetWorldAabb_TransformsCenterAndExtentsLogically()
        {
            var target = new GameObject("LogicalRenderPose AABB");
            try
            {
                target.transform.position = new Vector3(10f, 20f, 30f);
                target.transform.rotation = Quaternion.identity;
                target.transform.localScale = new Vector3(2f, 3f, 4f);
                Assert.That(
                    LogicalRenderPose.TryResolve(
                        target.transform, out LogicalRenderPose pose),
                    Is.True);

                var localBounds = new Bounds(
                    new Vector3(1f, -1f, 0.5f),
                    new Vector3(2f, 4f, 6f));
                Assert.That(
                    pose.TryGetWorldAabb(localBounds, out LogicalAabb world),
                    Is.True);
                Assert.That(
                    world.Center.Value,
                    Is.EqualTo(Vector(12f, 17f, 32f)));
                Assert.That(
                    world.Extents,
                    Is.EqualTo(Vector(2f, 6f, 12f)));
                Assert.That(world.TryGetMinimum(out LogicalPosition3 minimum), Is.True);
                Assert.That(world.TryGetMaximum(out LogicalPosition3 maximum), Is.True);
                Assert.That(minimum.Value, Is.EqualTo(Vector(10f, 11f, 20f)));
                Assert.That(maximum.Value, Is.EqualTo(Vector(14f, 23f, 44f)));
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        private static LogicalScalar Logical(string text)
        {
            Assert.That(LogicalScalar.TryParse(text, out LogicalScalar value), Is.True);
            return value;
        }

        private static LogicalScalar Logical(float value)
        {
            Assert.That(LogicalScalar.TryFromFloat(value, out LogicalScalar logical), Is.True);
            return logical;
        }

        private static LogicalVector3 Vector(float x, float y, float z)
        {
            Assert.That(
                LogicalVector3.TryFromFloat3(
                    new float3(x, y, z), out LogicalVector3 value),
                Is.True);
            return value;
        }
    }
}
