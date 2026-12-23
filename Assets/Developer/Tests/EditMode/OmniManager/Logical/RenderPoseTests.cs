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
        public void NativeChild_TranslationPreservesAncestorBasisAndTinyEdits()
        {
            var root = new GameObject("Logical root");
            try
            {
                var owner = Omni.Logical.Transform.AddTo(root);
                owner.LocalPosition = new Omni.Logical.Vector3(Logical("1e20"), Logical("-1e20"), Logical("1e20"));
                owner.LocalScale = Vector(-2, 3, 4);
                var parent = new GameObject("Rotated parent").transform;
                parent.SetParent(root.transform, false);
                parent.localRotation = global::UnityEngine.Quaternion.Euler(21, -33, 15);
                var child = new GameObject("Translated child").transform;
                child.SetParent(parent, false);
                child.localPosition = new global::UnityEngine.Vector3(1, -2, 3);

                foreach (float x in new[] { -2f, 5f })
                {
                    owner.LocalScale = Vector(x, 3, 4);
                    Assert.That(RenderPose.TryResolve(parent, out var ancestor), Is.True);
                    Assert.That(ancestor.TryGetWorldPosition(out var origin), Is.True);
                    Assert.That(Matrix3x3.TryMultiplyVector(ancestor.Basis, Vector(1, -2, 3), out var offset), Is.True);
                    foreach (float sign in new[] { 1f, -1f })
                    {
                        child.localRotation = new global::UnityEngine.Quaternion(0, 0, 0, sign);
                        child.localScale = global::UnityEngine.Vector3.one;
                        Assert.That(RenderPose.TryResolve(child, out var pose), Is.True);
                        Assert.That(pose.PrecisionGuaranteed, Is.True);
                        Assert.That(pose.Basis, Is.EqualTo(ancestor.Basis));
                        Assert.That(pose.TryGetRelative(origin, out var delta), Is.True);
                        Assert.That(delta, Is.EqualTo(offset));
                        child.localScale = new global::UnityEngine.Vector3(1.0000001192092896f, 1, 1);
                        Assert.That(RenderPose.TryResolve(child, out var scaled), Is.True);
                        Assert.That(scaled.Basis, Is.Not.EqualTo(ancestor.Basis));
                        child.localScale = global::UnityEngine.Vector3.one;
                        child.localRotation = new global::UnityEngine.Quaternion(0, 0, 1e-6f, sign);
                        Assert.That(RenderPose.TryResolve(child, out var rotated), Is.True);
                        Assert.That(rotated.Basis, Is.Not.EqualTo(ancestor.Basis));
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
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
        public void WorldGeneratedVertex_UsesNativeTransformOnceAndRetainsLogicalOrigin()
        {
            var target = new GameObject("World-generated vertex");
            try
            {
                target.transform.SetPositionAndRotation(new UnityEngine.Vector3(8f, -4f, 3f),
                    UnityEngine.Quaternion.Euler(12f, 37f, 17f));
                target.transform.localScale = new UnityEngine.Vector3(2f, 3f, 4f);
                var origin = new Position3(new Omni.Logical.Vector3(Logical("1e20"), Logical("-1e20"), Logical("1e20")));
                Assert.That(RenderPose.TryCreate(origin, Matrix3x3.Identity, true, out RenderPose source), Is.True);
                Assert.That(source.TryForUnityWorldVertices(target.transform, out RenderPose draw), Is.True);
                var nativeVertex = target.transform.TransformPoint(new UnityEngine.Vector3(0.25f, -0.5f, 0.75f));
                Assert.That(draw.TryGetWorldAabb(new Bounds(nativeVertex, UnityEngine.Vector3.zero), out Aabb mapped), Is.True);
                Assert.That(Position3.TryDifference(mapped.Center, origin, out Omni.Logical.Vector3 relative), Is.True);
                Assert.That(relative.TryToFloat3(out float3 offset), Is.True);
                Assert.That(math.distance(offset, new float3(0.25f, -0.5f, 0.75f)), Is.LessThan(1e-5f));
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

        private static Omni.Logical.Scalar Logical(string text) => Omni.Editor.Manager.Tests.LogicalTestValues.Scalar(text);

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
