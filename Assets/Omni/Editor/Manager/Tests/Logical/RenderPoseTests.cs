using Omni.Editor.Manager.Tests;
using NUnit.Framework;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>LogicalRenderPoseとLogicalAabbのLogical正本契約を検証します。</summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalRenderPoseTests")]
    public sealed class RenderPoseTests
    {
        [Test]
        public void OwnerChild_PreservesHugePositionAndLocalOffset()
        {
            var ownerObject = new GameObject("RenderPose Owner");
            var childObject = new GameObject("RenderPose Child");
            try
            {
                Omni.Logical.Transform owner = ownerObject.AddComponent<Omni.Logical.Transform>();
                owner.LocalPosition = new Omni.Logical.Vector3(
                    Logical("1e20"), Logical("-1e20"), Logical("1e20"));
                owner.LocalRotation = Omni.Logical.Quaternion.Identity;
                owner.LocalScale = Omni.Logical.Vector3.One;

                childObject.transform.SetParent(ownerObject.transform, false);
                childObject.transform.localPosition = new global::UnityEngine.Vector3(1f, 2f, 3f);

                Assert.That(
                    Omni.Logical.RenderPose.TryResolve(
                        childObject.transform, out Omni.Logical.RenderPose pose),
                    Is.True);
                Assert.That(pose.PrecisionGuaranteed, Is.True);
                Assert.That(
                    pose.TryGetRelative(
                        new Omni.Logical.Position3(owner.LocalPosition),
                        out Omni.Logical.Vector3 relative),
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
        public void FloatFallback_ConvertsPositionAndBasisAtBoundary()
        {
            var target = new GameObject("RenderPose Fallback");
            try
            {
                target.transform.position = new global::UnityEngine.Vector3(10f, -20f, 30f);
                target.transform.rotation = global::UnityEngine.Quaternion.identity;
                target.transform.localScale = new global::UnityEngine.Vector3(2f, 3f, 4f);

                Assert.That(
                    Omni.Logical.RenderPose.TryResolve(
                        target.transform, out Omni.Logical.RenderPose pose),
                    Is.True);
                Assert.That(pose.PrecisionGuaranteed, Is.False);
                Assert.That(
                    pose.TryGetWorldPosition(out Omni.Logical.Position3 position),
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
        public void TryGetWorldAabb_TransformsCenterAndExtentsly()
        {
            var target = new GameObject("RenderPose AABB");
            try
            {
                target.transform.position = new global::UnityEngine.Vector3(10f, 20f, 30f);
                target.transform.rotation = global::UnityEngine.Quaternion.identity;
                target.transform.localScale = new global::UnityEngine.Vector3(2f, 3f, 4f);
                Assert.That(
                    Omni.Logical.RenderPose.TryResolve(
                        target.transform, out Omni.Logical.RenderPose pose),
                    Is.True);

                var localBounds = new Bounds(
                    new global::UnityEngine.Vector3(1f, -1f, 0.5f),
                    new global::UnityEngine.Vector3(2f, 4f, 6f));
                Assert.That(
                    pose.TryGetWorldAabb(localBounds, out Omni.Logical.Aabb world),
                    Is.True);
                Assert.That(
                    world.Center.Value,
                    Is.EqualTo(Vector(12f, 17f, 32f)));
                Assert.That(
                    world.Extents,
                    Is.EqualTo(Vector(2f, 6f, 12f)));
                Assert.That(world.TryGetMinimum(out Omni.Logical.Position3 minimum), Is.True);
                Assert.That(world.TryGetMaximum(out Omni.Logical.Position3 maximum), Is.True);
                Assert.That(minimum.Value, Is.EqualTo(Vector(10f, 11f, 20f)));
                Assert.That(maximum.Value, Is.EqualTo(Vector(14f, 23f, 44f)));
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        private static Omni.Logical.Scalar Logical(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True);
            return value;
        }

        private static Omni.Logical.Scalar Logical(float value)
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(value, out Omni.Logical.Scalar logical), Is.True);
            return logical;
        }

        private static Omni.Logical.Vector3 Vector(float x, float y, float z)
        {
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(x, y, z), out Omni.Logical.Vector3 value),
                Is.True);
            return value;
        }
    }
}
