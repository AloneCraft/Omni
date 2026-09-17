using System;
using System.Collections.Generic;
using System.Threading;
using Omni;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Diagnostics;
using LogicalScalar = Omni.Logical.Scalar;
using Omni.Units;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Omni.Saturn
{
    /// <summary>
    /// Meso粒子1件をJob内で解析軌道へ戻すための不変culling recordです。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の <c>Saturn Meso BRG</c>。GPUへ渡す
    /// 32 byte <see cref="SaturnParticleRecord"/> は別に保持し、この型はCamera別可視判定に必要な
    /// 初期位相・角速度・表示倍率だけを保持します。
    /// </para>
    /// </summary>
    public struct SaturnMesoCullingRecord
    {
        /// <summary>軌道半径（render unit）です。</summary>
        public LogicalScalar RadiusRenderUnits;

        /// <summary>リング平面からの高さ（render unit）です。</summary>
        public LogicalScalar HeightRenderUnits;

        /// <summary>mission time 0における位相（rad）です。</summary>
        public Angle InitialPhase;

        /// <summary>解析軌道の角速度（rad/mission秒）です。</summary>
        public AngularVelocity AngularVelocity;

        /// <summary>粒子半径と安全余白を除く基本の表示半径（render unit）です。</summary>
        public float BaseRadiusRenderUnits;

        /// <summary>すべての数値を有限な描画入力として使えるかを返します。</summary>
        public bool IsFinite
        {
            get
            {
                return !this.RadiusRenderUnits.IsNegative &&
                    float.IsFinite(this.BaseRadiusRenderUnits) &&
                    this.BaseRadiusRenderUnits >= 0.0f;
            }
        }
    }

    /// <summary>
    /// Camera viewごとにproviderへ渡す不変のculling設定です。
    /// <para>
    /// ここにはUnity Objectを入れません。Matrixと数値だけをコピーするため、BRG callbackから
    /// scheduleするJobがScene View・Game View・比較用Cameraの状態を共有しません。
    /// </para>
    /// </summary>
    public readonly struct SaturnMesoViewCullingParameters
    {
        /// <summary>適用する比較モードです。</summary>
        public readonly SaturnRingCullingMode CullingMode;

        /// <summary>CoreのFrameStateに対応するmission time（秒）です。</summary>
        public readonly Duration MissionTime;

        /// <summary>リングローカル座標をUnity world座標へ写す行列です。</summary>
        public readonly Matrix4x4 OrbitLocalToWorld;

        /// <summary>float変換・境界丸めでの欠落を避ける加算半径（render unit）です。</summary>
        public readonly float CullingSafetyMarginRenderUnits;

        /// <summary>epoch候補の準備不能時に全候補へ倒す場合はtrueです。</summary>
        public readonly bool ForceAllCandidates;

        /// <summary>Unity物理Planeによる除外を許可する場合はtrueです。Radial有効または論理入力不全ではfalseにし、全Resident可視へ倒します。</summary>
        public readonly bool UsePhysicalFrustumPlanes;

        /// <summary>
        /// view別のculling設定を作ります。
        /// </summary>
        /// <param name="cullingMode">AllResidentVisible、FrustumOnly、Omniのいずれかです。</param>
        /// <param name="missionTimeSeconds">Coreで評価済みのmission time（秒）。非有限ならproviderはfail-openします。</param>
        /// <param name="orbitLocalToWorld">リング中心からworld座標への有限行列です。</param>
        /// <param name="cullingSafetyMarginRenderUnits">境界でのfalse negativeを防ぐ非負の安全余白です。</param>
        /// <param name="forceAllCandidates">epoch未準備などで候補を全件に倒す場合はtrueです。</param>
        /// <param name="usePhysicalFrustumPlanes">Unity物理Planeを使う場合はtrueです。Radial有効または論理入力不全ならfalseを渡します。</param>
        public SaturnMesoViewCullingParameters(
            SaturnRingCullingMode cullingMode,
            Duration missionTime,
            Matrix4x4 orbitLocalToWorld,
            float cullingSafetyMarginRenderUnits,
            bool forceAllCandidates,
            bool usePhysicalFrustumPlanes)
        {
            this.CullingMode = cullingMode;
            this.MissionTime = missionTime;
            this.OrbitLocalToWorld = orbitLocalToWorld;
            this.CullingSafetyMarginRenderUnits = cullingSafetyMarginRenderUnits;
            this.ForceAllCandidates = forceAllCandidates;
            this.UsePhysicalFrustumPlanes = usePhysicalFrustumPlanes;
        }

        /// <summary>Jobで精密判定に使える有限設定かを返します。</summary>
        public bool IsFinite
        {
            get
            {
                return float.IsFinite(this.CullingSafetyMarginRenderUnits) &&
                    this.CullingSafetyMarginRenderUnits >= 0.0f &&
                    IsFiniteMatrix(this.OrbitLocalToWorld);
            }
        }

        private static bool IsFiniteMatrix(Matrix4x4 value)
        {
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    if (!float.IsFinite(value[row, column]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    /// <summary>
    /// providerが1つのCamera viewについて最後に確定した可視件数です。
    /// </summary>
    public struct SaturnMesoCullingMetrics
    {
        /// <summary>詳細判定の候補数です。</summary>
        public int CullingCandidateCount;

        /// <summary>
        /// Mark/Compact Jobが実際に書いたview別visibility working-setの件数です。
        /// <para>
        /// FrustumOnlyとAllResidentVisibleではResident数、Omniの有効なepoch候補では
        /// compact candidate数です。最終BRG IDの書き込み件数とは混同しません。
        /// </para>
        /// </summary>
        public int CullingWorkingSetWriteCount;

        /// <summary>錐台を通過した件数です。</summary>
        public int FrustumVisibleCount;

        /// <summary>最終可視ID数です。</summary>
        public int VisibleInstanceCount;

        /// <summary>
        /// adapter所有の<see cref="IRadialBatchContentProvider"/>出力へ実際に書いた最終可視ID数です。
        /// 現在のBRG契約では<see cref="VisibleInstanceCount"/>と一致しますが、性能比較用の
        /// working-set書き込みとは別の監査値として保持します。
        /// </summary>
        public int FinalVisibleIdWriteCount;

        /// <summary>Omni候補外として除外した件数です。</summary>
        public int OmniRejectedCount;

        /// <summary>不確定な値を可視側へ倒した件数です。</summary>
        public int IndeterminateCount;

        /// <summary>view単位のfail-openが発生した場合は1です。</summary>
        public int FailOpenCount;
    }
    /// <summary>
    /// Camera viewごとに完了したSaturn Meso cullingの不変診断値です。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> のGPU比較suite。可視IDは常に
    /// 粒子ID昇順で出力されるため、<see cref="VisibleIdFingerprint"/>はA→B→Aの
    /// 同一view・同一時刻の順序まで含めた一致確認に使えます。
    /// </para>
    /// </summary>
    public readonly struct SaturnMesoViewCullingSnapshot
    {
        /// <summary>Camera EntityId由来のviewキーです。</summary>
        public readonly ulong ViewKey;

        /// <summary>可視IDを確定したRadialViewSnapshotのframe revisionです。</summary>
        public readonly ulong FrameRevision;

        /// <summary>RadialViewSnapshotを公開したUnity frame番号です。</summary>
        public readonly int UnityFrameIndex;

        /// <summary>RadialViewSnapshot由来の論理near clipです。</summary>
        public readonly Omni.Logical.Scalar NearClip;

        /// <summary>RadialViewSnapshot由来の論理far clipです。</summary>
        public readonly Omni.Logical.Scalar FarClip;

        /// <summary>RadialViewSnapshot由来の描画near clipです。</summary>
        public readonly float RenderNearClip;

        /// <summary>RadialViewSnapshot由来の描画far clipです。</summary>
        public readonly float RenderFarClip;

        /// <summary>このviewでRadialワープが有効ならtrueです。</summary>
        public readonly bool IsRadialActive;

        /// <summary>cullingがfail-open契約へ倒れた入力ならtrueです。</summary>
        public readonly bool IsFailOpen;

        /// <summary>出力順を含む可視粒子IDの64 bit fingerprintです。</summary>
        public readonly ulong VisibleIdFingerprint;

        /// <summary>完了したproviderのview別culling件数です。</summary>
        public readonly SaturnMesoCullingMetrics Metrics;

        /// <summary>保持するculling結果とSnapshot revisionが一致するときtrueです。</summary>
        public readonly bool IsRevisionSynchronized;

        /// <summary>
        /// GPU比較に使うview別診断値を作ります。
        /// </summary>
        /// <param name="viewKey">Camera EntityId由来の非ゼロキーです。</param>
        /// <param name="frameRevision">可視IDを生成したRadialViewSnapshot revisionです。</param>
        /// <param name="unityFrameIndex">Snapshot公開時のUnity frame番号です。</param>
        /// <param name="logicalNearClip">RadialViewSnapshotからそのまま転記する論理near clipです。</param>
        /// <param name="logicalFarClip">RadialViewSnapshotからそのまま転記する論理far clipです。</param>
        /// <param name="renderNearClip">RadialViewSnapshotからそのまま転記する描画near clipです。</param>
        /// <param name="renderFarClip">RadialViewSnapshotからそのまま転記する描画far clipです。</param>
        /// <param name="isRadialActive">Radialワープ有効時はtrueです。</param>
        /// <param name="isFailOpen">fail-open入力時はtrueです。</param>
        /// <param name="visibleIdFingerprint">可視ID列の順序を含むfingerprintです。</param>
        /// <param name="metrics">完了済みのview別culling件数です。</param>
        /// <param name="isRevisionSynchronized">Snapshotとculling結果のrevisionが一致するときtrueです。</param>
        public SaturnMesoViewCullingSnapshot(
            ulong viewKey,
            ulong frameRevision,
            int unityFrameIndex,
            in Omni.Logical.Scalar logicalNearClip,
            in Omni.Logical.Scalar logicalFarClip,
            float renderNearClip,
            float renderFarClip,
            bool isRadialActive,
            bool isFailOpen,
            ulong visibleIdFingerprint,
            in SaturnMesoCullingMetrics metrics,
            bool isRevisionSynchronized)
        {
            this.ViewKey = viewKey;
            this.FrameRevision = frameRevision;
            this.UnityFrameIndex = unityFrameIndex;
            this.NearClip = logicalNearClip;
            this.FarClip = logicalFarClip;
            this.RenderNearClip = renderNearClip;
            this.RenderFarClip = renderFarClip;
            this.IsRadialActive = isRadialActive;
            this.IsFailOpen = isFailOpen;
            this.VisibleIdFingerprint = visibleIdFingerprint;
            this.Metrics = metrics;
            this.IsRevisionSynchronized = isRevisionSynchronized;
        }
    }



    /// <summary>
    /// Saturnの32 byte粒子recordを所有せず、BRG callback向けに可視IDだけをJobで生成します。
    /// <para>
    /// draw command、Native pointer、GraphicsBuffer、BatchIDは所有しません。ID 0はadapter専用の
    /// sentinelであるため、本providerは常に <c>1..ResidentInstanceCount</c> だけを出力します。
    /// 各viewは候補mask・可視mask・metricsを別々に持つため、Camera A→B→Aで状態を混在させません。
    /// </para>
    /// </summary>
    public sealed class SaturnRadialBatchContentProvider : IRadialBatchContentProvider, IDisposable
    {
        private readonly object m_Gate = new object();
        private readonly Dictionary<ulong, ViewState> m_ViewStates = new Dictionary<ulong, ViewState>();
        private NativeArray<SaturnMesoCullingRecord> m_Records;
        private bool m_Disposed;
        private int m_FailOpenScheduleCount;

        /// <summary>
        /// 固定Resident数のproviderを作ります。
        /// </summary>
        /// <param name="residentInstanceCount">sentinelを除く粒子数。Large/Residentでは1,000,000を渡します。</param>
        public SaturnRadialBatchContentProvider(int residentInstanceCount)
        {
            if (residentInstanceCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(residentInstanceCount));
            }

            this.ResidentInstanceCount = residentInstanceCount;
            this.m_Records = new NativeArray<SaturnMesoCullingRecord>(
                residentInstanceCount,
                Allocator.Persistent,
                NativeArrayOptions.ClearMemory);
        }

        /// <inheritdoc />
        public int ResidentInstanceCount { get; }

        /// <summary>
        /// Rendererが初期recordを一括設定するためのNativeArrayを返します。
        /// </summary>
        /// <remarks>
        /// Scene: <c>Saturn Meso BRG</c> の初期化時だけに使います。返却後の配列はprovider所有であり、
        /// 呼び出し側はDisposeせず、次のBRG culling callbackをscheduleする前にだけ書き込みます。
        /// </remarks>
        /// <returns>Resident数と同じ長さの書き込み可能なrecord配列です。</returns>
        public NativeArray<SaturnMesoCullingRecord> BeginRecordWrite()
        {
            lock (this.m_Gate)
            {
                this.ThrowIfDisposed();
                this.CompleteAllViewJobsLocked();
                return this.m_Records;
            }
        }

        /// <summary>
        /// Camera別のepoch候補と時刻設定を準備します。
        /// </summary>
        /// <param name="viewKey">CameraのEntityId由来キー。無効ならfalseを返します。</param>
        /// <param name="parameters">mission time、world変換、culling方式を含む不変設定です。</param>
        /// <param name="candidateParticleIds">Omni候補の0始まり粒子ID。nullなら安全のため全候補へ倒します。</param>
        /// <param name="candidateFingerprint">epochと可視角範囲を表す安定キー。view別候補Native領域の監査用に保存します。</param>
        /// <returns>view固有のNative領域を準備できた場合はtrueです。</returns>
        public bool PrepareView(
            in RadialBatchViewKey viewKey,
            in SaturnMesoViewCullingParameters parameters,
            IReadOnlyList<uint> candidateParticleIds,
            ulong candidateFingerprint)
        {
            if (!viewKey.IsValid || this.m_Disposed)
            {
                return false;
            }

            lock (this.m_Gate)
            {
                if (this.m_Disposed)
                {
                    return false;
                }

                ViewState state = this.GetOrCreateViewStateLocked(viewKey.Value);
                this.CompleteViewJobLocked(state);

                bool shouldUseCompactCandidates = parameters.CullingMode == SaturnRingCullingMode.Omni &&
                    !parameters.ForceAllCandidates &&
                    candidateParticleIds != null;
                bool candidateFallback = parameters.CullingMode == SaturnRingCullingMode.Omni &&
                    !shouldUseCompactCandidates;
                if (shouldUseCompactCandidates)
                {
                    if (!this.TryApplyCompactCandidatesLocked(state, candidateParticleIds, candidateFingerprint))
                    {
                        shouldUseCompactCandidates = false;
                        candidateFallback = true;
                    }
                }

                state.Parameters = parameters;
                state.UseCompactCandidates = shouldUseCompactCandidates;
                state.CandidateFallback = candidateFallback;
                state.IsPrepared = true;
                state.Metrics.Value = default;
                return true;
            }
        }
        /// <summary>
        /// 現在準備済みのCamera viewへRadialViewSnapshotを関連付けます。
        /// </summary>
        /// <param name="viewKey">Camera EntityId由来のviewキーです。</param>
        /// <param name="snapshot">同じviewキーでRegistryが公開した不変Snapshotです。</param>
        /// <returns>準備済みviewへ対応する有限Snapshotを記録できた場合trueです。</returns>
        public bool PublishViewSnapshot(in RadialBatchViewKey viewKey, in Omni.Rendering.Radial.ViewSnapshot snapshot)
        {
            if (!viewKey.IsValid || snapshot.ViewKey != viewKey.Value || !snapshot.IsBatchCameraView)
            {
                return false;
            }

            lock (this.m_Gate)
            {
                if (this.m_Disposed || !this.m_ViewStates.TryGetValue(viewKey.Value, out ViewState state) ||
                    !state.IsPrepared)
                {
                    return false;
                }

                state.ViewSnapshot = snapshot;
                state.HasViewSnapshot = true;
                state.HasCullingResult = false;
                state.CullingFrameRevision = 0UL;
                return true;
            }
        }

        /// <summary>
        /// 指定Camera viewの完了済み可視ID順序、件数、Radial near/farを不変値として取得します。
        /// </summary>
        /// <param name="viewKey">確認するCamera EntityId由来のviewキーです。</param>
        /// <param name="completePendingJob">trueなら当該viewのculling Job完了を待機します。GPU比較採取時にだけtrueを渡します。</param>
        /// <param name="snapshot">成功時のview別culling診断値。失敗時はdefaultです。</param>
        /// <returns>Snapshot revisionと完了済み可視結果が一致する場合trueです。</returns>
        public bool TryCaptureViewCullingSnapshot(
            in RadialBatchViewKey viewKey,
            bool completePendingJob,
            out SaturnMesoViewCullingSnapshot snapshot)
        {
            snapshot = default;
            if (!viewKey.IsValid)
            {
                return false;
            }

            lock (this.m_Gate)
            {
                if (this.m_Disposed || !this.m_ViewStates.TryGetValue(viewKey.Value, out ViewState state) ||
                    !state.HasViewSnapshot || !state.HasCullingResult)
                {
                    return false;
                }

                if (state.HasScheduledHandle)
                {
                    if (!completePendingJob && !state.LastScheduledHandle.IsCompleted)
                    {
                        return false;
                    }

                    this.CompleteViewJobLocked(state);
                }

                if (state.CullingFrameRevision != state.ViewSnapshot.FrameRevision)
                {
                    return false;
                }

                SaturnMesoCullingMetrics metrics = state.Metrics.Value;
                int visibleCount;
                ulong fingerprint;
                if (state.LastCullingUsedCompactCandidates)
                {
                    NativeArray<int> candidateParticleIds = state.CandidateParticleIds.AsArray();
                    NativeArray<byte> candidateVisibility = state.CandidateVisibility.AsArray();
                    if (candidateParticleIds.Length != candidateVisibility.Length)
                    {
                        return false;
                    }

                    fingerprint = ComputeVisibleIdFingerprint(
                        candidateParticleIds,
                        candidateVisibility,
                        out visibleCount);
                }
                else
                {
                    fingerprint = ComputeVisibleIdFingerprint(state.FullVisibility, out visibleCount);
                }
                if (metrics.VisibleInstanceCount != visibleCount)
                {
                    return false;
                }

                Omni.Rendering.Radial.ViewSnapshot radialSnapshot = state.ViewSnapshot;
                snapshot = new SaturnMesoViewCullingSnapshot(
                    viewKey.Value,
                    radialSnapshot.FrameRevision,
                    radialSnapshot.UnityFrameIndex,
                    in radialSnapshot.NearClip,
                    in radialSnapshot.FarClip,
                    radialSnapshot.RenderNearClip,
                    radialSnapshot.RenderFarClip,
                    radialSnapshot.IsRadialActive,
                    radialSnapshot.IsFailOpen,
                    fingerprint,
                    in metrics,
                    isRevisionSynchronized: true);
                return true;
            }
        }

        private static ulong ComputeVisibleIdFingerprint(NativeArray<byte> visibility, out int visibleCount)
        {
            const ulong offsetBasis = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            ulong hash = offsetBasis;
            visibleCount = 0;
            for (int index = 0; index < visibility.Length; index++)
            {
                byte result = visibility[index];
                if (result != 2 && result != 3)
                {
                    continue;
                }

                hash ^= (uint)(index + 1);
                hash *= prime;
                visibleCount++;
            }

            hash ^= (uint)visibleCount;
            return hash * prime;
        }

        private static ulong ComputeVisibleIdFingerprint(
            NativeArray<int> candidateParticleIds,
            NativeArray<byte> candidateVisibility,
            out int visibleCount)
        {
            const ulong offsetBasis = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            ulong hash = offsetBasis;
            visibleCount = 0;
            for (int index = 0; index < candidateParticleIds.Length; index++)
            {
                byte result = candidateVisibility[index];
                if (result != 2 && result != 3)
                {
                    continue;
                }

                // ProviderがPrepareViewでID順へ正規化するため、fingerprintも常にBRG出力順です。
                hash ^= (uint)(candidateParticleIds[index] + 1);
                hash *= prime;
                visibleCount++;
            }

            hash ^= (uint)visibleCount;
            return hash * prime;
        }


        /// <summary>
        /// CameraのBRG view資源が不要になったとき、provider側のview固有Native領域を解放します。
        /// </summary>
        /// <param name="viewKey">破棄するCameraのEntityId由来キー。無効値なら何もしません。</param>
        public void RemoveView(in RadialBatchViewKey viewKey)
        {
            if (!viewKey.IsValid)
            {
                return;
            }

            lock (this.m_Gate)
            {
                if (!this.m_ViewStates.Remove(viewKey.Value, out ViewState state))
                {
                    return;
                }

                state.Dispose();
            }
        }

        /// <summary>
        /// 最後に完了したview別metricsを集約します。
        /// </summary>
        /// <param name="completePendingJobs">trueなら全viewのculling Job完了を待ってから読み取ります。benchmark採取時にだけtrueを渡します。</param>
        /// <returns>全Camera viewを合計した非負のmetricsです。</returns>
        public SaturnRingRuntimeCounters CaptureCounters(bool completePendingJobs)
        {
            lock (this.m_Gate)
            {
                long candidateCount = 0L;
                long frustumVisibleCount = 0L;
                long workingSetWriteCount = 0L;
                long visibleInstanceCount = 0L;
                long omniRejectedCount = 0L;
                long failOpenCount = Interlocked.Exchange(ref this.m_FailOpenScheduleCount, 0);
                long indeterminateCount = 0L;
                foreach (ViewState state in this.m_ViewStates.Values)
                {
                    if (completePendingJobs)
                    {
                        this.CompleteViewJobLocked(state);
                    }

                    SaturnMesoCullingMetrics metrics = state.Metrics.Value;
                    candidateCount += metrics.CullingCandidateCount;
                    workingSetWriteCount += metrics.CullingWorkingSetWriteCount;
                    frustumVisibleCount += metrics.FrustumVisibleCount;
                    visibleInstanceCount += metrics.VisibleInstanceCount;
                    omniRejectedCount += metrics.OmniRejectedCount;
                    failOpenCount += metrics.FailOpenCount;
                    indeterminateCount += metrics.IndeterminateCount;
                }

                return new SaturnRingRuntimeCounters(
                    candidateCount,
                    frustumVisibleCount,
                    visibleInstanceCount,
                    omniRejectedCount,
                    workingSetWriteCount,
                    0L,
                    0L,
                    failOpenCount,
                    0L,
                    indeterminateCount,
                    0L,
                    0L);
            }
        }

        /// <inheritdoc />
        public JobHandle ScheduleCulling(
            in RadialBatchCullingInput input,
            NativeArray<int> visibleInstanceIndices,
            NativeReference<int> visibleInstanceCount,
            JobHandle dependency)
        {
            if (this.m_Disposed || !visibleInstanceIndices.IsCreated ||
                visibleInstanceIndices.Length < this.ResidentInstanceCount ||
                !visibleInstanceCount.IsCreated)
            {
                return dependency;
            }

            ViewState state;
            SaturnMesoViewCullingParameters parameters;
            bool useCompactCandidates;
            bool candidateFallback;
            NativeArray<int> candidateParticleIds = default;
            NativeArray<byte> candidateVisibility = default;
            NativeArray<byte> fullVisibility;
            NativeReference<SaturnMesoCullingMetrics> metrics;
            lock (this.m_Gate)
            {
                if (this.m_Disposed || !this.m_ViewStates.TryGetValue(input.ViewKey.Value, out state) || !state.IsPrepared)
                {
                    Interlocked.Increment(ref this.m_FailOpenScheduleCount);
                    return ScheduleAllResidentVisible(
                        this.ResidentInstanceCount,
                        visibleInstanceIndices,
                        visibleInstanceCount,
                        dependency);
                }

                this.CompleteViewJobLocked(state);
                parameters = state.Parameters;
                useCompactCandidates = state.UseCompactCandidates && state.HasCompactCandidateIds;
                candidateFallback = state.CandidateFallback;
                if (useCompactCandidates)
                {
                    candidateParticleIds = state.CandidateParticleIds.AsArray();
                    candidateVisibility = state.CandidateVisibility.AsArray();
                    if (candidateParticleIds.Length != candidateVisibility.Length)
                    {
                        useCompactCandidates = false;
                        candidateFallback = true;
                    }
                }

                fullVisibility = state.FullVisibility;
                metrics = state.Metrics;
                metrics.Value = default;
                state.CullingFrameRevision = input.FrameRevision;
                state.HasCullingResult = true;
            }

            bool forceAllVisible = input.ForceAllVisible ||
                !parameters.UsePhysicalFrustumPlanes ||
                !parameters.IsFinite ||
                !input.Frustum.IsValid ||
                input.NearClip <= Omni.Logical.Scalar.Zero ||
                input.FarClip <= Omni.Logical.Scalar.Zero ||
                !input.CullingPlanes.IsCreated || input.CullingPlanes.Length == 0;
            bool useCompactCandidatePath = useCompactCandidates && !forceAllVisible;
            if (forceAllVisible && parameters.CullingMode == SaturnRingCullingMode.Omni)
            {
                candidateFallback = true;
            }

            JobHandle compactHandle;
            if (useCompactCandidatePath)
            {
                JobHandle markHandle = dependency;
                using (OmniPerformanceMarkers.SaturnBatchCulling.Auto())
                {
                    if (candidateParticleIds.Length > 0)
                    {
                        markHandle = new MarkCandidateVisibilityJob
                        {
                            Records = this.m_Records,
                            CandidateParticleIds = candidateParticleIds,
                            CandidateVisibility = candidateVisibility,
                            CullingPlanes = input.CullingPlanes,
                            Parameters = parameters,
                        }.Schedule(candidateParticleIds.Length, 128, dependency);
                    }
                }

                using (OmniPerformanceMarkers.SaturnInstanceWrite.Auto())
                {
                    compactHandle = new CompactCandidateVisibilityJob
                    {
                        CandidateParticleIds = candidateParticleIds,
                        CandidateVisibility = candidateVisibility,
                        VisibleInstanceIndices = visibleInstanceIndices,
                        VisibleInstanceCount = visibleInstanceCount,
                        Metrics = metrics,
                        ResidentInstanceCount = this.ResidentInstanceCount,
                        CandidateFallback = candidateFallback,
                    }.Schedule(markHandle);
                }
            }
            else
            {
                JobHandle markHandle;
                using (OmniPerformanceMarkers.SaturnBatchCulling.Auto())
                {
                    markHandle = new MarkFullVisibilityJob
                    {
                        Records = this.m_Records,
                        Visibility = fullVisibility,
                        CullingPlanes = input.CullingPlanes,
                        Parameters = parameters,
                        ForceAllVisible = forceAllVisible,
                    }.Schedule(this.ResidentInstanceCount, 128, dependency);
                }

                using (OmniPerformanceMarkers.SaturnInstanceWrite.Auto())
                {
                    compactHandle = new CompactFullVisibilityJob
                    {
                        Visibility = fullVisibility,
                        VisibleInstanceIndices = visibleInstanceIndices,
                        VisibleInstanceCount = visibleInstanceCount,
                        Metrics = metrics,
                        ForceAllVisible = forceAllVisible,
                        CandidateFallback = candidateFallback,
                    }.Schedule(markHandle);
                }
            }

            lock (this.m_Gate)
            {
                if (!this.m_Disposed && this.m_ViewStates.TryGetValue(input.ViewKey.Value, out ViewState current) && ReferenceEquals(current, state))
                {
                    current.LastScheduledHandle = compactHandle;
                    current.HasScheduledHandle = true;
                    current.LastCullingUsedCompactCandidates = useCompactCandidatePath;
                }
            }

            return compactHandle;
        }

        /// <summary>
        /// Native領域と全Camera viewのjobを安全に終了します。
        /// </summary>
        public void Dispose()
        {
            lock (this.m_Gate)
            {
                if (this.m_Disposed)
                {
                    return;
                }

                this.m_Disposed = true;
                foreach (ViewState state in this.m_ViewStates.Values)
                {
                    state.Dispose();
                }

                this.m_ViewStates.Clear();
                if (this.m_Records.IsCreated)
                {
                    this.m_Records.Dispose();
                }
            }
        }

        private static JobHandle ScheduleAllResidentVisible(
            int residentInstanceCount,
            NativeArray<int> visibleInstanceIndices,
            NativeReference<int> visibleInstanceCount,
            JobHandle dependency)
        {
            JobHandle idsHandle = new WriteAllResidentIdsJob
            {
                VisibleInstanceIndices = visibleInstanceIndices,
            }.Schedule(residentInstanceCount, 128, dependency);
            return new SetVisibleCountJob
            {
                VisibleInstanceCount = visibleInstanceCount,
                Count = residentInstanceCount,
            }.Schedule(idsHandle);
        }

        private ViewState GetOrCreateViewStateLocked(ulong viewKey)
        {
            if (this.m_ViewStates.TryGetValue(viewKey, out ViewState existing))
            {
                return existing;
            }

            var created = new ViewState(this.ResidentInstanceCount);
            this.m_ViewStates.Add(viewKey, created);
            return created;
        }

        private bool TryApplyCompactCandidatesLocked(
            ViewState state,
            IReadOnlyList<uint> candidateParticleIds,
            ulong candidateFingerprint)
        {
            state.CandidateParticleIds.Clear();
            state.CandidateVisibility.Clear();
            state.HasCompactCandidateIds = false;
            if (candidateParticleIds == null || candidateParticleIds.Count > this.ResidentInstanceCount)
            {
                return false;
            }

            state.CandidateParticleIds.ResizeUninitialized(candidateParticleIds.Count);
            for (int index = 0; index < candidateParticleIds.Count; index++)
            {
                uint particleId = candidateParticleIds[index];
                if (particleId >= (uint)this.ResidentInstanceCount)
                {
                    state.CandidateParticleIds.Clear();
                    return false;
                }

                state.CandidateParticleIds[index] = (int)particleId;
            }

            // 入力セル列の順番に依存せず、BRGへ渡す最終IDを常に昇順へ正規化します。
            state.CandidateParticleIds.Sort();
            for (int index = 1; index < state.CandidateParticleIds.Length; index++)
            {
                if (state.CandidateParticleIds[index - 1] == state.CandidateParticleIds[index])
                {
                    state.CandidateParticleIds.Clear();
                    return false;
                }
            }

            state.CandidateVisibility.ResizeUninitialized(state.CandidateParticleIds.Length);
            state.CandidateFingerprint = candidateFingerprint;
            state.HasCompactCandidateIds = true;
            return true;
        }

        private void CompleteAllViewJobsLocked()
        {
            foreach (ViewState state in this.m_ViewStates.Values)
            {
                this.CompleteViewJobLocked(state);
            }
        }

        private void CompleteViewJobLocked(ViewState state)
        {
            if (!state.HasScheduledHandle)
            {
                return;
            }

            state.LastScheduledHandle.Complete();
            state.HasScheduledHandle = false;
        }

        private void ThrowIfDisposed()
        {
            if (this.m_Disposed)
            {
                throw new ObjectDisposedException(nameof(SaturnRadialBatchContentProvider));
            }
        }

        private sealed class ViewState : IDisposable
        {
            // Full reference?????Resident???????Omni??????C?NativeList???????
            internal NativeArray<byte> FullVisibility;
            internal NativeList<int> CandidateParticleIds;
            internal NativeList<byte> CandidateVisibility;
            internal NativeReference<SaturnMesoCullingMetrics> Metrics;
            internal SaturnMesoViewCullingParameters Parameters;
            internal JobHandle LastScheduledHandle;
            internal Omni.Rendering.Radial.ViewSnapshot ViewSnapshot;
            internal ulong CullingFrameRevision;
            internal bool HasViewSnapshot;
            internal bool HasCullingResult;
            internal ulong CandidateFingerprint;
            internal bool HasCompactCandidateIds;
            internal bool HasScheduledHandle;
            internal bool IsPrepared;
            internal bool UseCompactCandidates;
            internal bool CandidateFallback;
            internal bool LastCullingUsedCompactCandidates;

            internal ViewState(int residentInstanceCount)
            {
                this.FullVisibility = new NativeArray<byte>(
                    residentInstanceCount,
                    Allocator.Persistent,
                    NativeArrayOptions.ClearMemory);
                this.CandidateParticleIds = new NativeList<int>(Allocator.Persistent);
                this.CandidateVisibility = new NativeList<byte>(Allocator.Persistent);
                this.Metrics = new NativeReference<SaturnMesoCullingMetrics>(Allocator.Persistent);
            }

            public void Dispose()
            {
                if (this.HasScheduledHandle)
                {
                    this.LastScheduledHandle.Complete();
                    this.HasScheduledHandle = false;
                }

                if (this.FullVisibility.IsCreated)
                {
                    this.FullVisibility.Dispose();
                }

                if (this.CandidateParticleIds.IsCreated)
                {
                    this.CandidateParticleIds.Dispose();
                }

                if (this.CandidateVisibility.IsCreated)
                {
                    this.CandidateVisibility.Dispose();
                }

                if (this.Metrics.IsCreated)
                {
                    this.Metrics.Dispose();
                }
            }
        }

        private static byte EvaluateVisibility(
            in SaturnMesoCullingRecord record,
            in SaturnMesoViewCullingParameters parameters,
            NativeArray<Plane> cullingPlanes)
        {
            if (!record.IsFinite || !TryEvaluateWorldPosition(in record, in parameters, out Vector3 position, out float radius))
            {
                return 3;
            }

            for (int planeIndex = 0; planeIndex < cullingPlanes.Length; planeIndex++)
            {
                Plane plane = cullingPlanes[planeIndex];
                float distance = Vector3.Dot(plane.normal, position) + plane.distance;
                if (!float.IsFinite(distance))
                {
                    return 3;
                }

                if (distance < -radius)
                {
                    return 1;
                }
            }

            return 2;
        }

        private static bool TryEvaluateWorldPosition(
            in SaturnMesoCullingRecord record,
            in SaturnMesoViewCullingParameters parameters,
            out Vector3 worldPosition,
            out float radius)
        {
            worldPosition = Vector3.zero;
            radius = 0.0f;
            if (!AngularVelocity.TryMultiply(
                    record.AngularVelocity,
                    parameters.MissionTime,
                    out Angle displacement))
            {
                return false;
            }

            Angle phase=Angle.Add(record.InitialPhase,displacement);
            if (!phase.TrySinCos(out LogicalScalar sine,out LogicalScalar cosine)||
                !LogicalScalar.TryMultiply(cosine,record.RadiusRenderUnits,out LogicalScalar x)||
                !LogicalScalar.TryMultiply(sine,record.RadiusRenderUnits,out LogicalScalar z)||
                !x.TryToFloat(out float xFloat)||
                !record.HeightRenderUnits.TryToFloat(out float heightFloat)||
                !z.TryToFloat(out float zFloat))
            {
                return false;
            }

            Vector3 localPosition = new Vector3(xFloat,heightFloat,zFloat);
            if (!float.IsFinite(localPosition.x) || !float.IsFinite(localPosition.y) || !float.IsFinite(localPosition.z))
            {
                return false;
            }

            worldPosition = parameters.OrbitLocalToWorld.MultiplyPoint3x4(localPosition);
            radius = record.BaseRadiusRenderUnits + parameters.CullingSafetyMarginRenderUnits;
            return float.IsFinite(worldPosition.x) && float.IsFinite(worldPosition.y) &&
                float.IsFinite(worldPosition.z) && float.IsFinite(radius) && radius >= 0.0f;
        }

        private struct MarkFullVisibilityJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<SaturnMesoCullingRecord> Records;
            public NativeArray<byte> Visibility;
            [ReadOnly] public NativeArray<Plane> CullingPlanes;
            public SaturnMesoViewCullingParameters Parameters;
            public bool ForceAllVisible;

            public void Execute(int index)
            {
                if (this.ForceAllVisible || this.Parameters.CullingMode == SaturnRingCullingMode.AllResidentVisible)
                {
                    this.Visibility[index] = 2;
                    return;
                }

                SaturnMesoCullingRecord record = this.Records[index];
                this.Visibility[index] = EvaluateVisibility(in record, in this.Parameters, this.CullingPlanes);
            }
        }

        private struct MarkCandidateVisibilityJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<SaturnMesoCullingRecord> Records;
            [ReadOnly] public NativeArray<int> CandidateParticleIds;
            public NativeArray<byte> CandidateVisibility;
            [ReadOnly] public NativeArray<Plane> CullingPlanes;
            public SaturnMesoViewCullingParameters Parameters;

            public void Execute(int index)
            {
                int particleId = this.CandidateParticleIds[index];
                if ((uint)particleId >= (uint)this.Records.Length)
                {
                    this.CandidateVisibility[index] = 3;
                    return;
                }

                SaturnMesoCullingRecord record = this.Records[particleId];
                this.CandidateVisibility[index] = EvaluateVisibility(in record, in this.Parameters, this.CullingPlanes);
            }
        }

        private struct CompactFullVisibilityJob : IJob
        {
            [ReadOnly] public NativeArray<byte> Visibility;
            public NativeArray<int> VisibleInstanceIndices;
            public NativeReference<int> VisibleInstanceCount;
            public NativeReference<SaturnMesoCullingMetrics> Metrics;
            public bool ForceAllVisible;
            public bool CandidateFallback;

            public void Execute()
            {
                int frustumVisibleCount = 0;
                int visibleCount = 0;
                int indeterminateCount = 0;
                bool hadFailOpen = this.ForceAllVisible || this.CandidateFallback;
                for (int index = 0; index < this.Visibility.Length; index++)
                {
                    byte result = this.Visibility[index];
                    if (result == 1)
                    {
                        continue;
                    }

                    frustumVisibleCount++;
                    if (result != 2)
                    {
                        indeterminateCount++;
                        hadFailOpen = true;
                    }

                    this.VisibleInstanceIndices[visibleCount] = index + 1;
                    visibleCount++;
                }

                this.VisibleInstanceCount.Value = visibleCount;
                this.Metrics.Value = new SaturnMesoCullingMetrics
                {
                    CullingCandidateCount = this.Visibility.Length,
                    CullingWorkingSetWriteCount = this.Visibility.Length,
                    FrustumVisibleCount = frustumVisibleCount,
                    VisibleInstanceCount = visibleCount,
                    FinalVisibleIdWriteCount = visibleCount,
                    OmniRejectedCount = 0,
                    IndeterminateCount = indeterminateCount,
                    FailOpenCount = hadFailOpen ? 1 : 0,
                };
            }
        }

        private struct CompactCandidateVisibilityJob : IJob
        {
            [ReadOnly] public NativeArray<int> CandidateParticleIds;
            [ReadOnly] public NativeArray<byte> CandidateVisibility;
            public NativeArray<int> VisibleInstanceIndices;
            public NativeReference<int> VisibleInstanceCount;
            public NativeReference<SaturnMesoCullingMetrics> Metrics;
            public int ResidentInstanceCount;
            public bool CandidateFallback;

            public void Execute()
            {
                int frustumVisibleCount = 0;
                int visibleCount = 0;
                int indeterminateCount = 0;
                bool hadFailOpen = this.CandidateFallback;
                for (int index = 0; index < this.CandidateParticleIds.Length; index++)
                {
                    byte result = this.CandidateVisibility[index];
                    if (result == 1)
                    {
                        continue;
                    }

                    frustumVisibleCount++;
                    if (result != 2)
                    {
                        indeterminateCount++;
                        hadFailOpen = true;
                    }

                    // CandidateParticleIdsはPrepareViewで昇順に正規化済みです。
                    this.VisibleInstanceIndices[visibleCount] = this.CandidateParticleIds[index] + 1;
                    visibleCount++;
                }

                int candidateCount = this.CandidateParticleIds.Length;
                this.VisibleInstanceCount.Value = visibleCount;
                this.Metrics.Value = new SaturnMesoCullingMetrics
                {
                    CullingCandidateCount = candidateCount,
                    CullingWorkingSetWriteCount = candidateCount,
                    FrustumVisibleCount = frustumVisibleCount,
                    VisibleInstanceCount = visibleCount,
                    FinalVisibleIdWriteCount = visibleCount,
                    OmniRejectedCount = this.ResidentInstanceCount - candidateCount,
                    IndeterminateCount = indeterminateCount,
                    FailOpenCount = hadFailOpen ? 1 : 0,
                };
            }
        }

        private struct WriteAllResidentIdsJob : IJobParallelFor
        {
            public NativeArray<int> VisibleInstanceIndices;

            public void Execute(int index)
            {
                this.VisibleInstanceIndices[index] = index + 1;
            }
        }

        private struct SetVisibleCountJob : IJob
        {
            public NativeReference<int> VisibleInstanceCount;
            public int Count;

            public void Execute()
            {
                this.VisibleInstanceCount.Value = this.Count;
            }
        }
    }
}
