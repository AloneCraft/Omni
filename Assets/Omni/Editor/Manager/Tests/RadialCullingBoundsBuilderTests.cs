using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial標準カリング用Boundsの保守性と一時復元を固定するEditMode回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class RadialCullingBoundsBuilderTests
    {
        private readonly List<Object> m_CreatedObjects = new();

        [TearDown]
        public void TearDown()
        {
            RadialRendererBoundsRegistry.RestoreAll();
            for (int i = this.m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (this.m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(this.m_CreatedObjects[i]);
                }
            }

            this.m_CreatedObjects.Clear();
        }

        [Test]
        public void TryBuild_ContainsEveryMappedAabbCorner()
        {
            Assert.That(LogicalPosition3.TryFromFloat3(new float3(120.0f, -40.0f, 70.0f), out LogicalPosition3 center), Is.True);
            Assert.That(LogicalVector3.TryFromFloat3(new float3(12.0f, 8.0f, 20.0f), out LogicalVector3 extents), Is.True);
            Assert.That(LogicalAabb.TryCreate(center, extents, out LogicalAabb logicalBounds), Is.True);

            RadialSettings settings = new RadialSettings(
                RadialMode.ThresholdLinearLog,
                8.0f,
                10.0f);
            Assert.That(
                RadialCullingBoundsBuilder.TryBuild(
                    logicalBounds,
                    LogicalPosition3.Zero,
                    new Vector3(3.0f, -2.0f, 5.0f),
                    settings,
                    false,
                    11UL,
                    23UL,
                    out RadialCullingBoundsResult result),
                Is.True);
            Assert.That(result.Status, Is.EqualTo(RadialCullingBoundsStatus.Ready));
            Assert.That(result.CameraRevision, Is.EqualTo(11UL));
            Assert.That(result.ContentRevision, Is.EqualTo(23UL));

            Assert.That(logicalBounds.TryGetMinimum(out LogicalPosition3 minimum), Is.True);
            Assert.That(logicalBounds.TryGetMaximum(out LogicalPosition3 maximum), Is.True);
            for (int x = 0; x < 2; x++)
            {
                for (int y = 0; y < 2; y++)
                {
                    for (int z = 0; z < 2; z++)
                    {
                        Assert.That(
                            LogicalPosition3.TryFromFloat3(
                                new float3(
                                    x == 0 ? GetComponent(minimum, 0) : GetComponent(maximum, 0),
                                    y == 0 ? GetComponent(minimum, 1) : GetComponent(maximum, 1),
                                    z == 0 ? GetComponent(minimum, 2) : GetComponent(maximum, 2)),
                                out LogicalPosition3 corner),
                            Is.True);
                        Assert.That(
                            LogicalPosition3.TryDifference(corner, LogicalPosition3.Zero, out LogicalVector3 relative),
                            Is.True);
                        Assert.That(settings.TryMap(relative, out float3 mapped), Is.True);

                        Vector3 mappedWorld = new Vector3(mapped.x + 3.0f, mapped.y - 2.0f, mapped.z + 5.0f);
                        AssertBoundsContains(result.WorldBounds, mappedWorld);
                    }
                }
            }
        }

        [Test]
        public void TryBuild_ObserverEyeOffsetContainsCameraRelativeMappedPoint()
        {
            Assert.That(
                LogicalPosition3.TryFromFloat3(
                    new float3(120.0f, 25.0f, -10.0f),
                    out LogicalPosition3 objectCenter),
                Is.True);
            Assert.That(
                LogicalVector3.TryFromFloat3(
                    new float3(2.0f, 3.0f, 4.0f),
                    out LogicalVector3 objectExtents),
                Is.True);
            Assert.That(LogicalAabb.TryCreate(objectCenter, objectExtents, out LogicalAabb logicalBounds), Is.True);
            Assert.That(
                LogicalPosition3.TryFromFloat3(
                    new float3(80.0f, -10.0f, 5.0f),
                    out LogicalPosition3 logicalEye),
                Is.True);

            RadialSettings settings = new RadialSettings(
                RadialMode.ThresholdLinearLog,
                8.0f,
                10.0f);
            Vector3 physicalCamera = new Vector3(3.0f, -2.0f, 5.0f);
            Assert.That(
                RadialCullingBoundsBuilder.TryBuild(
                    logicalBounds,
                    LogicalPosition3.Zero,
                    logicalEye,
                    physicalCamera,
                    settings,
                    false,
                    17UL,
                    29UL,
                    out RadialCullingBoundsResult result),
                Is.True);

            Assert.That(
                LogicalPosition3.TryDifference(objectCenter, LogicalPosition3.Zero, out LogicalVector3 objectRelative),
                Is.True);
            Assert.That(
                LogicalPosition3.TryDifference(logicalEye, LogicalPosition3.Zero, out LogicalVector3 eyeRelative),
                Is.True);
            Assert.That(settings.TryMap(objectRelative, out float3 objectMapped), Is.True);
            Assert.That(settings.TryMap(eyeRelative, out float3 eyeMapped), Is.True);
            Vector3 expected = physicalCamera + new Vector3(
                objectMapped.x - eyeMapped.x,
                objectMapped.y - eyeMapped.y,
                objectMapped.z - eyeMapped.z);

            AssertBoundsContains(result.WorldBounds, expected);
            Assert.That(result.CameraRevision, Is.EqualTo(17UL));
            Assert.That(result.ContentRevision, Is.EqualTo(29UL));
        }
        [Test]
        public void TryBuild_InvalidPhysicalCenter_ReturnsFiniteFailOpenBounds()
        {
            Assert.That(LogicalAabb.TryCreate(LogicalPosition3.Zero, LogicalVector3.One, out LogicalAabb logicalBounds), Is.True);
            RadialSettings settings = RadialSettings.Default;

            Assert.That(
                RadialCullingBoundsBuilder.TryBuild(
                    logicalBounds,
                    LogicalPosition3.Zero,
                    new Vector3(float.NaN, 0.0f, 0.0f),
                    settings,
                    false,
                    out RadialCullingBoundsResult result),
                Is.False);
            Assert.That(result.Status, Is.EqualTo(RadialCullingBoundsStatus.FailOpen));
            Assert.That(result.Failure, Is.EqualTo(RadialCullingBoundsFailure.InvalidPhysicalWarpCenter));
            Assert.That(IsFinite(result.WorldBounds.center), Is.True);
            Assert.That(IsFinite(result.WorldBounds.extents), Is.True);
            Assert.That(result.WorldBounds.extents.x, Is.GreaterThan(0.0f));
        }

        [Test]
        public void RendererBoundsScope_RestoresBoundsThatWerePresentAtApplyTime()
        {
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            this.m_CreatedObjects.Add(target);
            target.transform.position = new Vector3(10.0f, -4.0f, 7.0f);
            target.transform.rotation = Quaternion.Euler(15.0f, 35.0f, -20.0f);
            target.transform.localScale = new Vector3(2.0f, 3.0f, 4.0f);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            renderer.localBounds = new Bounds(new Vector3(2.0f, 3.0f, 4.0f), new Vector3(5.0f, 6.0f, 7.0f));
            Bounds original = renderer.localBounds;
            Bounds desiredWorldBounds = new Bounds(
                new Vector3(40.0f, 50.0f, 60.0f),
                new Vector3(8.0f, 10.0f, 12.0f));

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, desiredWorldBounds), Is.True);
            Assert.That(RadialRendererBoundsRegistry.IsApplied(renderer), Is.True);
            Assert.That(RadialRendererBoundsRegistry.TryGetAppliedBounds(renderer, out Bounds applied), Is.True);
            Assert.That(applied.center, Is.EqualTo(desiredWorldBounds.center));
            Assert.That(applied.extents, Is.EqualTo(desiredWorldBounds.extents));

            AssertBoundsContains(renderer.bounds, desiredWorldBounds.min);
            AssertBoundsContains(renderer.bounds, desiredWorldBounds.max);

            RadialRendererBoundsRegistry.EndScope();
            Assert.That(RadialRendererBoundsRegistry.IsApplied(renderer), Is.False);
            Assert.That(renderer.localBounds.center, Is.EqualTo(original.center));
            Assert.That(renderer.localBounds.extents, Is.EqualTo(original.extents));
        }

        private static float GetComponent(LogicalPosition3 position, int axis)
        {
            Assert.That(position.TryToFloat3(out float3 value), Is.True);
            return axis == 0 ? value.x : axis == 1 ? value.y : value.z;
        }

        private static void AssertBoundsContains(Bounds bounds, Vector3 point)
        {
            const float tolerance = 0.02f;
            Vector3 minimum = bounds.min - Vector3.one * tolerance;
            Vector3 maximum = bounds.max + Vector3.one * tolerance;
            Assert.That(point.x, Is.InRange(minimum.x, maximum.x));
            Assert.That(point.y, Is.InRange(minimum.y, maximum.y));
            Assert.That(point.z, Is.InRange(minimum.z, maximum.z));
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
