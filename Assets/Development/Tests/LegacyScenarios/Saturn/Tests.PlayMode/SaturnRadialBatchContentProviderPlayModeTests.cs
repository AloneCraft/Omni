using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.BatchRendering;
using Omni.Core;
using LogicalScalar=Omni.Logical.Scalar;
using Omni.Units;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Omni.Saturn.PlayMode.Tests
{
    /// <summary>
    /// Saturn Meso BRGの候補ID compact cullingを、実Sceneへ依存せずJob単位で検証します。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の <c>Saturn Meso BRG</c> と同じ
    /// provider契約を使い、Omni候補のC件処理、full referenceとの可視ID一致、view別Native領域の
    /// 解放を確認します。
    /// </para>
    /// </summary>
    public sealed class SaturnRadialBatchContentProviderPlayModeTests
    {
        private const int ResidentCount = 5;

        /// <summary>
        /// Omniの非昇順候補をcompact Native配列へ正規化し、full referenceと同じID昇順結果を返すことを検証します。
        /// </summary>
        [Test, Category("PlayMode")]
        public void OmniCompactCandidates_UnorderedSetMatchesFullReferenceAndUsesOnlyCandidateWorkingSet()
        {
            NativeArray<Plane> cullingPlanes = CreatePositiveXPlane();
            SaturnRadialBatchContentProvider compactProvider = CreateProvider();
            SaturnRadialBatchContentProvider fullProvider = CreateProvider();
            try
            {
                RadialBatchViewKey compactKey = new RadialBatchViewKey(0xC0A1UL);
                RadialBatchViewKey fullKey = new RadialBatchViewKey(0xF001UL);
                SaturnMesoViewCullingParameters compactParameters = CreateParameters(SaturnRingCullingMode.Omni);
                SaturnMesoViewCullingParameters fullParameters = CreateParameters(SaturnRingCullingMode.FrustumOnly);
                IReadOnlyList<uint> unorderedConservativeIds = new uint[] { 3U, 0U, 2U };

                Assert.That(compactProvider.PrepareView(in compactKey, in compactParameters, unorderedConservativeIds, 0x1UL), Is.True);
                RadialBatchCullingInput compactInput = CreateInput(in compactKey, cullingPlanes);
                int[] compactVisibleIds = Execute(compactProvider, in compactInput);
                SaturnRingRuntimeCounters compactCounters = compactProvider.CaptureCounters(true);

                Assert.That(fullProvider.PrepareView(in fullKey, in fullParameters, null, 0UL), Is.True);
                RadialBatchCullingInput fullInput = CreateInput(in fullKey, cullingPlanes);
                int[] fullVisibleIds = Execute(fullProvider, in fullInput);
                SaturnRingRuntimeCounters fullCounters = fullProvider.CaptureCounters(true);

                CollectionAssert.AreEqual(new[] { 1, 3, 4 }, compactVisibleIds,
                    "Omniの最終BRG IDはcandidate入力順ではなくID昇順でなければなりません。");
                CollectionAssert.AreEqual(fullVisibleIds, compactVisibleIds,
                    "保守的なOmni候補の最終可視IDはfull referenceと完全一致しなければなりません。");
                Assert.That(compactCounters.CullingCandidateCount, Is.EqualTo(3L));
                Assert.That(compactCounters.OmniRejectedCount, Is.EqualTo(2L));
                Assert.That(compactCounters.InstanceWriteCount, Is.EqualTo(3L),
                    "InstanceWriteCountは最終可視ID数ではなくC件のworking-set書き込み数です。");
                Assert.That(compactCounters.VisibleInstanceCount, Is.EqualTo(3L));
                Assert.That(fullCounters.CullingCandidateCount, Is.EqualTo(ResidentCount));
                Assert.That(fullCounters.InstanceWriteCount, Is.EqualTo(ResidentCount));
            }
            finally
            {
                compactProvider.Dispose();
                fullProvider.Dispose();
                cullingPlanes.Dispose();
            }
        }

        /// <summary>
        /// null、重複、範囲外の候補が一件でもあれば、欠落を起こさずN件full referenceへ倒すことを検証します。
        /// </summary>
        [TestCaseSource(nameof(InvalidCandidateCases)), Category("PlayMode")]
        public void InvalidOmniCandidates_FallBackToFullReference(IReadOnlyList<uint> invalidCandidates)
        {
            NativeArray<Plane> cullingPlanes = CreateAllVisiblePlane();
            SaturnRadialBatchContentProvider provider = CreateProvider();
            try
            {
                RadialBatchViewKey viewKey = new RadialBatchViewKey(0xBAD1UL);
                SaturnMesoViewCullingParameters parameters = CreateParameters(SaturnRingCullingMode.Omni);
                Assert.That(provider.PrepareView(in viewKey, in parameters, invalidCandidates, 0xBAD2UL), Is.True);

                RadialBatchCullingInput input = CreateInput(in viewKey, cullingPlanes);
                int[] visibleIds = Execute(provider, in input);
                SaturnRingRuntimeCounters counters = provider.CaptureCounters(true);

                CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, visibleIds,
                    "不正候補時は可視粒子を落とさないN件full referenceへ倒さなければなりません。");
                Assert.That(counters.CullingCandidateCount, Is.EqualTo(ResidentCount));
                Assert.That(counters.OmniRejectedCount, Is.EqualTo(0L));
                Assert.That(counters.InstanceWriteCount, Is.EqualTo(ResidentCount));
                Assert.That(counters.FailOpenCount, Is.GreaterThanOrEqualTo(1L));
            }
            finally
            {
                provider.Dispose();
                cullingPlanes.Dispose();
            }
        }

        /// <summary>
        /// A/Bの候補Native領域を分離し、Aを破棄してもBの再実行・最終Disposeが安全なことを検証します。
        /// </summary>
        [Test, Category("PlayMode")]
        public void ViewSpecificCompactNativeBuffers_RemainIndependentAndDisposeSafely()
        {
            NativeArray<Plane> cullingPlanes = CreateAllVisiblePlane();
            SaturnRadialBatchContentProvider provider = CreateProvider();
            try
            {
                RadialBatchViewKey viewA = new RadialBatchViewKey(0xAA01UL);
                RadialBatchViewKey viewB = new RadialBatchViewKey(0xBB01UL);
                SaturnMesoViewCullingParameters parameters = CreateParameters(SaturnRingCullingMode.Omni);
                Assert.That(provider.PrepareView(in viewA, in parameters, new uint[] { 0U }, 0xAA02UL), Is.True);
                Assert.That(provider.PrepareView(in viewB, in parameters, new uint[] { 2U }, 0xBB02UL), Is.True);

                RadialBatchCullingInput inputA = CreateInput(in viewA, cullingPlanes);
                RadialBatchCullingInput inputB = CreateInput(in viewB, cullingPlanes);
                CollectionAssert.AreEqual(new[] { 1 }, Execute(provider, in inputA));
                CollectionAssert.AreEqual(new[] { 3 }, Execute(provider, in inputB));

                provider.RemoveView(in viewA);
                CollectionAssert.AreEqual(new[] { 3 }, Execute(provider, in inputB),
                    "AのNative領域破棄がBの候補・visibility領域へ影響してはいけません。");
                provider.RemoveView(in viewB);
            }
            finally
            {
                provider.Dispose();
                cullingPlanes.Dispose();
            }
        }

        /// <summary>不正候補の代表値を返します。nullもfail-open対象です。</summary>
        private static IEnumerable<IReadOnlyList<uint>> InvalidCandidateCases()
        {
            yield return null;
            yield return new uint[] { 0U, 0U };
            yield return new uint[] { 0U, (uint)ResidentCount };
        }

        /// <summary>テスト用に解析軌道recordを固定したproviderを作ります。</summary>
        private static SaturnRadialBatchContentProvider CreateProvider()
        {
            var provider = new SaturnRadialBatchContentProvider(ResidentCount);
            NativeArray<SaturnMesoCullingRecord> records = provider.BeginRecordWrite();
            Assert.IsTrue(LogicalScalar.TryParse("10",out LogicalScalar radius));
            Angle[] phases = {
                Angle.FromSector(0,0U,4),
                Angle.FromSector(2,0U,4),
                Angle.FromSector(1,0U,4),
                Angle.FromSector(3,0U,4),
                Angle.FromSector(2,0U,4),
            };
            for (int index = 0; index < records.Length; index++)
            {
                records[index] = new SaturnMesoCullingRecord
                {
                    RadiusRenderUnits = radius,
                    HeightRenderUnits = LogicalScalar.Zero,
                    InitialPhase = phases[index],
                    AngularVelocity = AngularVelocity.Zero,
                    BaseRadiusRenderUnits = 0.001f,
                };
            }

            return provider;
        }

        /// <summary>テストで使う有限な物理錐台設定を作ります。</summary>
        private static SaturnMesoViewCullingParameters CreateParameters(SaturnRingCullingMode mode)
        {
            return new SaturnMesoViewCullingParameters(
                mode,
                missionTime: Duration.Zero,
                orbitLocalToWorld: Matrix4x4.identity,
                cullingSafetyMarginRenderUnits: 0.0f,
                forceAllCandidates: false,
                usePhysicalFrustumPlanes: true);
        }

        /// <summary>正のX半空間だけを可視とするテスト平面を返します。</summary>
        private static NativeArray<Plane> CreatePositiveXPlane()
        {
            var result = new NativeArray<Plane>(1, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            result[0] = new Plane(Vector3.right, Vector3.zero);
            return result;
        }

        /// <summary>全Residentを通す安全なテスト平面を返します。</summary>
        private static NativeArray<Plane> CreateAllVisiblePlane()
        {
            var result = new NativeArray<Plane>(1, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            result[0] = new Plane(Vector3.right, new Vector3(-100.0f, 0.0f, 0.0f));
            return result;
        }

        /// <summary>providerへ渡す有限なCamera culling入力を作ります。</summary>
        private static RadialBatchCullingInput CreateInput(
            in RadialBatchViewKey viewKey,
            NativeArray<Plane> cullingPlanes)
        {
            Omni.Logical.Position3 origin = Omni.Logical.Position3.Zero;
            var logicalFrustum = new Omni.Rendering.Radial.Frustum(
                in origin,
                Vector3.forward,
                Vector3.up,
                verticalFieldOfViewDegrees: 60.0f,
                aspect: 1.0f,
                isOrthographic: false,
                orthographicSize: 0.0f,
                isValid: true);
            Omni.Logical.Scalar nearClip = Omni.Logical.Scalar.One;
            Omni.Logical.Scalar farClip = Omni.Logical.Scalar.One;
            return new RadialBatchCullingInput(
                in viewKey,
                frameRevision: 1UL,
                in logicalFrustum,
                in nearClip,
                in farClip,
                cullingPlanes,
                default,
                default,
                Matrix4x4.identity,
                forceAllVisible: false);
        }

        /// <summary>Jobを完了し、adapterへ渡す1始まりの可視ID列だけを返します。</summary>
        private static int[] Execute(SaturnRadialBatchContentProvider provider, in RadialBatchCullingInput input)
        {
            var visibleIds = new NativeArray<int>(ResidentCount, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var visibleCount = new NativeReference<int>(Allocator.TempJob);
            try
            {
                JobHandle handle = provider.ScheduleCulling(in input, visibleIds, visibleCount, default);
                handle.Complete();
                var result = new int[visibleCount.Value];
                for (int index = 0; index < result.Length; index++)
                {
                    result[index] = visibleIds[index];
                }

                return result;
            }
            finally
            {
                visibleIds.Dispose();
                visibleCount.Dispose();
            }
        }
    }
}
