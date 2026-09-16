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
            RadialRendererBoundsRegistry.ResetDiagnostics();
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
            Assert.That(Omni.Logical.Position3.TryFromFloat3(new float3(120.0f, -40.0f, 70.0f), out Omni.Logical.Position3 center), Is.True);
            Assert.That(Omni.Logical.Vector3.TryFromFloat3(new float3(12.0f, 8.0f, 20.0f), out Omni.Logical.Vector3 extents), Is.True);
            Assert.That(Omni.Logical.Aabb.TryCreate(center, extents, out Omni.Logical.Aabb logicalBounds), Is.True);

            RadialSettings settings = new RadialSettings(
                RadialMode.ThresholdLinearLog,
                8.0f,
                10.0f);
            Assert.That(
                RadialCullingBoundsBuilder.TryBuild(
                    logicalBounds,
                    Omni.Logical.Position3.Zero,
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

            Assert.That(logicalBounds.TryGetMinimum(out Omni.Logical.Position3 minimum), Is.True);
            Assert.That(logicalBounds.TryGetMaximum(out Omni.Logical.Position3 maximum), Is.True);
            for (int x = 0; x < 2; x++)
            {
                for (int y = 0; y < 2; y++)
                {
                    for (int z = 0; z < 2; z++)
                    {
                        Assert.That(
                            Omni.Logical.Position3.TryFromFloat3(
                                new float3(
                                    x == 0 ? GetComponent(minimum, 0) : GetComponent(maximum, 0),
                                    y == 0 ? GetComponent(minimum, 1) : GetComponent(maximum, 1),
                                    z == 0 ? GetComponent(minimum, 2) : GetComponent(maximum, 2)),
                                out Omni.Logical.Position3 corner),
                            Is.True);
                        Assert.That(
                            Omni.Logical.Position3.TryDifference(corner, Omni.Logical.Position3.Zero, out Omni.Logical.Vector3 relative),
                            Is.True);
                        Assert.That(settings.TryMap(relative, out float3 mapped), Is.True);

                        Vector3 mappedWorld = new Vector3(mapped.x + 3.0f, mapped.y - 2.0f, mapped.z + 5.0f);
                        AssertBoundsContains(result.WorldBounds, mappedWorld);
                    }
                }
            }
        }

        [Test]
        public void MaximumDistanceUpperBound_IsNeverSmallerThanExactMaximum()
        {
            Assert.That(
                Omni.Logical.Position3.TryFromFloat3(
                    new float3(120.0f, -40.0f, 70.0f),
                    out Omni.Logical.Position3 center),
                Is.True);
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(12.0f, 8.0f, 20.0f),
                    out Omni.Logical.Vector3 extents),
                Is.True);
            Assert.That(Omni.Logical.Aabb.TryCreate(center, extents, out Omni.Logical.Aabb bounds), Is.True);
            Assert.That(
                Omni.Logical.Position3.TryFromFloat3(
                    new float3(-15.0f, 11.0f, 4.0f),
                    out Omni.Logical.Position3 eye),
                Is.True);

            Assert.That(
                RadialDistanceBounds.TryGetRange(
                    eye,
                    bounds,
                    out Omni.Logical.Scalar _,
                    out Omni.Logical.Scalar exactMaximum),
                Is.True);
            Assert.That(
                RadialDistanceBounds.TryGetMaximumDistanceUpperBound(
                    eye,
                    bounds,
                    out Omni.Logical.Scalar upperBound),
                Is.True);
            Assert.That(upperBound, Is.GreaterThanOrEqualTo(exactMaximum));
        }

        [Test]
        public void TryBuild_ObserverEyeOffsetContainsCameraRelativeMappedPoint()
        {
            Assert.That(
                Omni.Logical.Position3.TryFromFloat3(
                    new float3(120.0f, 25.0f, -10.0f),
                    out Omni.Logical.Position3 objectCenter),
                Is.True);
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(2.0f, 3.0f, 4.0f),
                    out Omni.Logical.Vector3 objectExtents),
                Is.True);
            Assert.That(Omni.Logical.Aabb.TryCreate(objectCenter, objectExtents, out Omni.Logical.Aabb logicalBounds), Is.True);
            Assert.That(
                Omni.Logical.Position3.TryFromFloat3(
                    new float3(80.0f, -10.0f, 5.0f),
                    out Omni.Logical.Position3 logicalEye),
                Is.True);

            RadialSettings settings = new RadialSettings(
                RadialMode.ThresholdLinearLog,
                8.0f,
                10.0f);
            Vector3 physicalCamera = new Vector3(3.0f, -2.0f, 5.0f);
            Assert.That(
                RadialCullingBoundsBuilder.TryBuild(
                    logicalBounds,
                    Omni.Logical.Position3.Zero,
                    logicalEye,
                    physicalCamera,
                    settings,
                    false,
                    17UL,
                    29UL,
                    out RadialCullingBoundsResult result),
                Is.True);

            Assert.That(
                Omni.Logical.Position3.TryDifference(objectCenter, Omni.Logical.Position3.Zero, out Omni.Logical.Vector3 objectRelative),
                Is.True);
            Assert.That(
                Omni.Logical.Position3.TryDifference(logicalEye, Omni.Logical.Position3.Zero, out Omni.Logical.Vector3 eyeRelative),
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
        public void TryBuildWithMappedEyeDistance_MatchesObserverOverload()
        {
            Assert.That(
                Omni.Logical.Position3.TryFromFloat3(
                    new float3(120.0f, 25.0f, -10.0f),
                    out Omni.Logical.Position3 objectCenter),
                Is.True);
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(2.0f, 3.0f, 4.0f),
                    out Omni.Logical.Vector3 objectExtents),
                Is.True);
            Assert.That(
                Omni.Logical.Aabb.TryCreate(objectCenter, objectExtents, out Omni.Logical.Aabb logicalBounds),
                Is.True);
            Assert.That(
                Omni.Logical.Position3.TryFromFloat3(
                    new float3(80.0f, -10.0f, 5.0f),
                    out Omni.Logical.Position3 logicalEye),
                Is.True);

            RadialSettings settings = new RadialSettings(
                RadialMode.ThresholdLinearLog,
                8.0f,
                10.0f);
            Vector3 physicalCamera = new Vector3(3.0f, -2.0f, 5.0f);
            Assert.That(
                RadialCullingBoundsBuilder.TryBuild(
                    logicalBounds,
                    Omni.Logical.Position3.Zero,
                    logicalEye,
                    physicalCamera,
                    settings,
                    false,
                    17UL,
                    29UL,
                    out RadialCullingBoundsResult observerResult),
                Is.True);
            Assert.That(
                RadialCullingBoundsBuilder.TryGetMappedEyeDistance(
                    Omni.Logical.Position3.Zero,
                    logicalEye,
                    settings,
                    out float mappedEyeDistance),
                Is.True);
            Assert.That(
                RadialCullingBoundsBuilder.TryBuildWithMappedEyeDistance(
                    logicalBounds,
                    Omni.Logical.Position3.Zero,
                    mappedEyeDistance,
                    physicalCamera,
                    settings,
                    false,
                    17UL,
                    29UL,
                    out RadialCullingBoundsResult precomputedResult),
                Is.True);

            Assert.That(precomputedResult.Status, Is.EqualTo(observerResult.Status));
            Assert.That(precomputedResult.Failure, Is.EqualTo(observerResult.Failure));
            Assert.That(precomputedResult.WorldBounds.center, Is.EqualTo(observerResult.WorldBounds.center));
            Assert.That(precomputedResult.WorldBounds.extents, Is.EqualTo(observerResult.WorldBounds.extents));
            Assert.That(precomputedResult.CameraRevision, Is.EqualTo(observerResult.CameraRevision));
            Assert.That(precomputedResult.ContentRevision, Is.EqualTo(observerResult.ContentRevision));
        }
        [Test]
        public void TryBuild_InvalidPhysicalCenter_ReturnsFiniteFailOpenBounds()
        {
            Assert.That(Omni.Logical.Aabb.TryCreate(Omni.Logical.Position3.Zero, Omni.Logical.Vector3.One, out Omni.Logical.Aabb logicalBounds), Is.True);
            RadialSettings settings = RadialSettings.Default;

            Assert.That(
                RadialCullingBoundsBuilder.TryBuild(
                    logicalBounds,
                    Omni.Logical.Position3.Zero,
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
        public void RendererBoundsScope_KeepsTouchedBoundsAndRestoresOnlyMissingRenderer()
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
            Assert.That(RadialRendererBoundsRegistry.IsApplied(renderer), Is.True,
                "通常のCamera終了で全件復元すると、次のRepaintまで安全Boundsを失い、毎CameraのNative writeも倍増します。");
            Assert.That(RadialRendererBoundsRegistry.TryGetAppliedBounds(renderer, out Bounds retained), Is.True);
            Assert.That(retained.center, Is.EqualTo(desiredWorldBounds.center));
            Assert.That(retained.extents, Is.EqualTo(desiredWorldBounds.extents));

            RadialRendererBoundsRegistry.BeginScope();
            RadialRendererBoundsRegistry.EndScope();
            Assert.That(RadialRendererBoundsRegistry.IsApplied(renderer), Is.False,
                "次のviewで触られなかったRendererだけは元Boundsへ差分復元する必要があります。");
            Assert.That(renderer.localBounds.center, Is.EqualTo(original.center));
            Assert.That(renderer.localBounds.extents, Is.EqualTo(original.extents));
        }

        /// <summary>
        /// Camera A→B→Aで現viewの可視集合だけを保持し、別CameraのBoundsを残さないことを確認します。
        /// </summary>
        [Test]
        public void RendererBoundsScope_CameraA_B_A_DoesNotMixBoundsOrVisibleSets()
        {
            GameObject firstObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            GameObject secondObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            this.m_CreatedObjects.Add(firstObject);
            this.m_CreatedObjects.Add(secondObject);
            firstObject.name = "CameraA_B_A_First";
            secondObject.name = "CameraA_B_A_Second";
            MeshRenderer first = firstObject.GetComponent<MeshRenderer>();
            MeshRenderer second = secondObject.GetComponent<MeshRenderer>();
            Bounds firstOriginal = first.localBounds;
            Bounds secondOriginal = second.localBounds;
            Bounds firstA = new Bounds(new Vector3(10.0f, 20.0f, 30.0f), new Vector3(4.0f, 6.0f, 8.0f));
            Bounds secondA = new Bounds(new Vector3(-20.0f, 5.0f, 40.0f), new Vector3(10.0f, 12.0f, 14.0f));
            Bounds firstB = new Bounds(new Vector3(100.0f, -30.0f, 7.0f), new Vector3(16.0f, 18.0f, 20.0f));

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(first, firstA), Is.True);
            Assert.That(RadialRendererBoundsRegistry.TryApply(second, secondA), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            AssertAppliedBounds(first, firstA);
            AssertAppliedBounds(second, secondA);

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(first, firstB), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            AssertAppliedBounds(first, firstB);
            Assert.That(RadialRendererBoundsRegistry.IsApplied(second), Is.False,
                "Camera Bで不可視のRendererへCamera AのBoundsを残してはいけません。");
            Assert.That(second.localBounds.center, Is.EqualTo(secondOriginal.center));
            Assert.That(second.localBounds.extents, Is.EqualTo(secondOriginal.extents));

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(first, firstA), Is.True);
            Assert.That(RadialRendererBoundsRegistry.TryApply(second, secondA), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            AssertAppliedBounds(first, firstA);
            AssertAppliedBounds(second, secondA);

            RadialRendererBoundsRegistry.RestoreAll();
            Assert.That(first.localBounds.center, Is.EqualTo(firstOriginal.center));
            Assert.That(first.localBounds.extents, Is.EqualTo(firstOriginal.extents));
            Assert.That(second.localBounds.center, Is.EqualTo(secondOriginal.center));
            Assert.That(second.localBounds.extents, Is.EqualTo(secondOriginal.extents));
        }

        [Test]
        public void RendererBoundsScope_ReusesRecordAndSkipsExactBoundsWrite()
        {
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            this.m_CreatedObjects.Add(target);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            Bounds desired = new Bounds(
                new Vector3(70.0f, -11.0f, 13.0f),
                new Vector3(12.0f, 14.0f, 16.0f));
            RadialRendererBoundsRegistry.RestoreAll();
            RadialRendererBoundsRegistry.ResetDiagnostics();

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, desired), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            RadialRendererBoundsRegistry.Diagnostics first =
                RadialRendererBoundsRegistry.GetDiagnostics();
            Assert.That(first.CachedRecordCount, Is.EqualTo(1));
            Assert.That(first.RecordCreationCount, Is.EqualTo(1));
            Assert.That(first.BoundsWriteCount, Is.EqualTo(1));
            Assert.That(first.BoundsWriteSkipCount, Is.EqualTo(0));
            Assert.That(first.RestoreWriteCount, Is.EqualTo(0));

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, desired), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            RadialRendererBoundsRegistry.Diagnostics second =
                RadialRendererBoundsRegistry.GetDiagnostics();
            Assert.That(second.CachedRecordCount, Is.EqualTo(1));
            Assert.That(second.RecordCreationCount, Is.EqualTo(1),
                "CameraごとにRecordを生成してはいけません。");
            Assert.That(second.BoundsWriteCount, Is.EqualTo(1),
                "bit一致するBoundsをRendererへ再書込みしてはいけません。");
            Assert.That(second.BoundsWriteSkipCount, Is.EqualTo(1));
            Assert.That(second.RestoreWriteCount, Is.EqualTo(0));
        }

        [Test]
        public void RendererBoundsScope_NormalProxyNormal_PreservesNewestProxyBounds()
        {
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            this.m_CreatedObjects.Add(target);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            Bounds normalCameraA = new Bounds(
                new Vector3(20.0f, 30.0f, 40.0f),
                new Vector3(8.0f, 10.0f, 12.0f));
            Bounds proxyCameraBLocal = new Bounds(
                new Vector3(-4.0f, 6.0f, 8.0f),
                new Vector3(14.0f, 16.0f, 18.0f));
            Bounds normalCameraASecond = new Bounds(
                new Vector3(21.0f, 31.0f, 41.0f),
                new Vector3(9.0f, 11.0f, 13.0f));
            RadialRendererBoundsRegistry.RestoreAll();

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, normalCameraA), Is.True);
            RadialRendererBoundsRegistry.EndScope();

            RadialRendererBoundsRegistry.BeginScope();
            renderer.localBounds = proxyCameraBLocal;
            RadialRendererBoundsRegistry.RelinquishPreservingCurrent(renderer);
            RadialRendererBoundsRegistry.EndScope();
            Assert.That(renderer.localBounds, Is.EqualTo(proxyCameraBLocal),
                "proxyが新Camera用に同期したBoundsを前CameraのOriginalBoundsで上書きしてはいけません。");
            Assert.That(RadialRendererBoundsRegistry.IsApplied(renderer), Is.False);

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, normalCameraASecond), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            AssertAppliedBounds(renderer, normalCameraASecond);
            RadialRendererBoundsRegistry.RestoreActiveBounds();
            Assert.That(renderer.localBounds, Is.EqualTo(proxyCameraBLocal),
                "safe↔unsafe遷移後の復元先は最後にproxyが所有したBoundsである必要があります。");
        }

        [Test]
        public void RendererBoundsScope_TransformChangeRebuildsExactWorldBounds()
        {
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            this.m_CreatedObjects.Add(target);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            Bounds desired = new Bounds(
                new Vector3(30.0f, 40.0f, 50.0f),
                new Vector3(6.0f, 8.0f, 10.0f));
            RadialRendererBoundsRegistry.RestoreAll();
            RadialRendererBoundsRegistry.ResetDiagnostics();

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, desired), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            target.transform.SetPositionAndRotation(
                new Vector3(100.0f, -30.0f, 7.0f),
                Quaternion.Euler(17.0f, 31.0f, 43.0f));

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, desired), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            RadialRendererBoundsRegistry.Diagnostics diagnostics =
                RadialRendererBoundsRegistry.GetDiagnostics();
            Assert.That(diagnostics.BoundsWriteCount, Is.EqualTo(2),
                "Transformだけが変化した場合も逆変換を再計算する必要があります。");
            Assert.That(diagnostics.BoundsWriteSkipCount, Is.Zero);
            AssertBoundsContains(renderer.bounds, desired.min);
            AssertBoundsContains(renderer.bounds, desired.max);
        }

        [Test]
        public void RendererBoundsScope_IdentityTransitionAndAbortRestoreOriginalBounds()
        {
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            this.m_CreatedObjects.Add(target);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            renderer.localBounds = new Bounds(
                new Vector3(2.0f, 4.0f, 6.0f),
                new Vector3(8.0f, 10.0f, 12.0f));
            Bounds original = renderer.localBounds;
            Bounds desired = new Bounds(
                new Vector3(80.0f, 90.0f, 100.0f),
                new Vector3(20.0f, 22.0f, 24.0f));
            RadialRendererBoundsRegistry.RestoreAll();
            RadialRendererBoundsRegistry.ResetDiagnostics();

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, desired), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            RadialRendererBoundsRegistry.RestoreActiveBounds();
            Assert.That(renderer.localBounds, Is.EqualTo(original));
            Assert.That(RadialRendererBoundsRegistry.AppliedCount, Is.Zero);
            Assert.That(RadialRendererBoundsRegistry.CachedRecordCount, Is.EqualTo(1),
                "identity遷移ではRecord容量を再利用します。");

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, desired), Is.True);
            RadialRendererBoundsRegistry.AbortScope();
            Assert.That(renderer.localBounds, Is.EqualTo(original));
            Assert.That(RadialRendererBoundsRegistry.AppliedCount, Is.Zero);
            Assert.That(RadialRendererBoundsRegistry.CachedRecordCount, Is.Zero,
                "例外・Scene unload・Assembly Reload・Editor終了相当のAbortではRecordも破棄します。");
        }

        [Test]
        public void RendererBoundsScope_ConversionFailureRestoresAppliedBoundsWithoutTouchingView()
        {
            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            this.m_CreatedObjects.Add(target);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            renderer.localBounds = new Bounds(
                new Vector3(2.0f, -3.0f, 4.0f), new Vector3(6.0f, 8.0f, 10.0f));
            Bounds original = renderer.localBounds;
            Bounds first = new Bounds(Vector3.one * 20.0f, Vector3.one * 12.0f);
            Bounds second = new Bounds(Vector3.one * 40.0f, Vector3.one * 16.0f);

            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, first), Is.True);
            RadialRendererBoundsRegistry.EndScope();
            Assert.That(RadialRendererBoundsRegistry.IsApplied(renderer), Is.True);

            target.transform.localScale = Vector3.zero;
            RadialRendererBoundsRegistry.BeginScope();
            Assert.That(RadialRendererBoundsRegistry.TryApply(renderer, second), Is.False);
            Assert.That(RadialRendererBoundsRegistry.IsApplied(renderer), Is.False,
                "逆変換失敗時に前CameraのBoundsを適用済みのまま残してはいけません。");
            Assert.That(renderer.localBounds, Is.EqualTo(original));
            RadialRendererBoundsRegistry.EndScope();

            RadialRendererBoundsRegistry.Diagnostics diagnostics =
                RadialRendererBoundsRegistry.GetDiagnostics();
            Assert.That(diagnostics.LastScopeTouchedCount, Is.Zero,
                "変換に失敗したRendererを現viewで触った扱いにしてはいけません。");
            Assert.That(renderer.localBounds, Is.EqualTo(original));
        }
        private static void AssertAppliedBounds(Renderer renderer, Bounds expected)
        {
            Assert.That(RadialRendererBoundsRegistry.IsApplied(renderer), Is.True);
            Assert.That(RadialRendererBoundsRegistry.TryGetAppliedBounds(renderer, out Bounds actual), Is.True);
            Assert.That(actual.center, Is.EqualTo(expected.center));
            Assert.That(actual.extents, Is.EqualTo(expected.extents));
        }

        private static float GetComponent(Omni.Logical.Position3 position, int axis)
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
