using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Omni;
using Omni.BatchRendering;
using LogicalScalar = Omni.Logical.Scalar;
using Omni.Units;
using System.Globalization;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Saturn
{
    /// <summary>
    /// Saturn Coreの不変粒子recordをCamera別BRG viewへ接続するMesoリング描画Controllerです。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の <c>Saturn Meso BRG</c>。GameObject:
    /// 同名の空オブジェクト。Builder: <c>SaturnSceneBuilder</c>。Macroリングは本Componentの外で
    /// 常時描画し、BRG資源・RadialViewSnapshot・DOTS対応Materialのいずれかが不足した場合は
    /// MacroOnlyを公開してv1完成・性能比較の対象外にします。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SaturnRingRenderer : MonoBehaviour
    {
        private const float DefaultMetersPerRenderUnit = 29116500.0f;
        private const float DefaultSafetyMarginRenderUnits = 0.0025f;
        private const float MinimumParticleCullingRadiusRenderUnits = 0.001f;

        [SerializeField] private SaturnDemoDefinitionAsset m_DefinitionAsset;
        [SerializeField] private Mesh m_ParticleMesh;
        [SerializeField] private Material m_ParticleMaterial;
        [SerializeField] private Transform m_OrbitOrigin;
        [SerializeField] private Camera[] m_Cameras = Array.Empty<Camera>();
        [SerializeField] private float m_MetersPerRenderUnit = DefaultMetersPerRenderUnit;
        [SerializeField] private float m_CullingSafetyMarginRenderUnits = DefaultSafetyMarginRenderUnits;
        [SerializeField] private SaturnRingCullingMode m_CullingMode = SaturnRingCullingMode.Omni;
        [SerializeField] private SaturnRingResidencyMode m_ResidencyMode = SaturnRingResidencyMode.Resident;
        [SerializeField, Range(0.1f, 0.95f)] private float m_EpochPrefetchThreshold = 0.75f;
        [SerializeField, Range(0, 31)] private int m_Layer;
        [SerializeField] private uint m_RenderingLayerMask = 1U;
        [SerializeField, Min(0)] private int m_SubmeshIndex;

        private readonly HashSet<ulong> m_RegisteredViewKeys = new HashSet<ulong>();
        private readonly List<uint> m_CandidateScratch = new List<uint>();

        private SaturnDemoDefinition m_Definition;
        private SaturnFrameState m_LastFrameState;
        private SaturnRadialBatchContentProvider m_ContentProvider;
        private RadialBatchRendererAdapter m_BatchAdapter;
        private NativeArray<SaturnParticleRecord> m_GpuParticleRecords;
        private SaturnEpochCellIndex m_CurrentEpochIndex;
        private SaturnEpochCellIndex m_PrefetchedEpochIndex;
        private Task<SaturnEpochCellIndex> m_EpochBuildTask;
        private long m_EpochBuildTaskKey = long.MinValue;
        private SaturnRingRuntimeState m_RuntimeState = SaturnRingRuntimeState.Disabled;
        private string m_LastFailureReason = string.Empty;
        private bool m_IsEpochFallbackActive;
        private bool m_HasInitialized;
        private long m_EpochRebuildCount;
        private long m_EpochFallbackCount;
        private long m_StaleViewContextCount;
        private long m_MacroOnlyCount;
        private long m_ExtraFailOpenCount;
        private long m_IndeterminateShellRelationCount;
        private RadialBatchRuntimeCounters m_FrameAdapterCountersAtBegin;
        private RadialBatchRuntimeCounters m_BenchmarkAdapterCountersAtSampleBegin;
        private long m_TotalEpochRebuildCount;
        private long m_TotalEpochFallbackCount;
        private long m_TotalStaleViewContextCount;
        private long m_TotalMacroOnlyCount;
        private long m_TotalExtraFailOpenCount;
        private long m_TotalIndeterminateShellRelationCount;
        private long m_BenchmarkEpochRebuildCountAtSampleBegin;
        private long m_BenchmarkEpochFallbackCountAtSampleBegin;
        private long m_BenchmarkStaleViewContextCountAtSampleBegin;
        private long m_BenchmarkMacroOnlyCountAtSampleBegin;
        private long m_BenchmarkExtraFailOpenCountAtSampleBegin;
        private long m_BenchmarkIndeterminateShellRelationCountAtSampleBegin;
        private bool m_HasBenchmarkSampleBaseline;
        private long m_LastOmniCandidatePreflightCount = -1L;
        private int m_LastOmniCandidatePreflightForceAll;

        /// <summary>現在のMeso描画到達状態です。</summary>
        public SaturnRingRuntimeState RuntimeState
        {
            get
            {
                return this.m_RuntimeState;
            }
        }

        /// <summary>最後にBRG初期化またはview更新で検出した理由です。正常時は空文字列です。</summary>
        public string LastFailureReason
        {
            get
            {
                return this.m_LastFailureReason;
            }
        }

        /// <summary>現在適用するMesoカリング方式です。</summary>
        public SaturnRingCullingMode CullingMode
        {
            get
            {
                return this.m_CullingMode;
            }
        }

        /// <summary>現在適用するResident／Streaming方針です。</summary>
        public SaturnRingResidencyMode ResidencyMode
        {
            get
            {
                return this.m_ResidencyMode;
            }
        }

        /// <summary>初期化済みの純粋Core定義です。未初期化時はnullです。</summary>
        public SaturnDemoDefinition Definition
        {
            get
            {
                return this.m_Definition;
            }
        }

        /// <summary>最後に適用した純粋FrameStateです。</summary>
        public SaturnFrameState LastFrameState
        {
            get
            {
                return this.m_LastFrameState;
            }
        }

        /// <summary>BRG adapterが公開するbackend状態です。未初期化時はDisabledです。</summary>
        public RadialBatchBackendState BatchBackendState
        {
            get
            {
                return this.m_BatchAdapter == null
                    ? RadialBatchBackendState.Disabled
                    : this.m_BatchAdapter.BackendState;
            }
        }

        /// <summary>epoch索引未準備で精密全数判定へ倒している間はtrueです。</summary>
        public bool IsEpochFallbackActive
        {
            get
            {
                return this.m_IsEpochFallbackActive;
            }
        }

        /// <summary>
        /// Streamingモードが実GPU常駐数を削減するbackendとして成立しているかを返します。
        /// </summary>
        /// <remarks>
        /// v1のadapterは固定Resident数の32 byte recordを要求します。Streamingは同じIDのepoch索引を
        /// 先読みする方針までを実装し、メモリ削減backendとしては比較対象にしません。
        /// </remarks>
        public bool IsTrueStreamingBackend
        {
            get
            {
                return false;
            }
        }

        /// <summary>BRG描画が成立し、性能比較に使えるResident構成かを返します。</summary>
        public bool IsValidForComparison
        {
            get
            {
                return this.m_BatchAdapter != null &&
                    this.m_BatchAdapter.BackendState == RadialBatchBackendState.Active &&
                    this.m_CullingMode != SaturnRingCullingMode.AllResidentVisible &&
                    this.m_ResidencyMode == SaturnRingResidencyMode.Resident &&
                    !this.m_IsEpochFallbackActive;
            }
        }

        /// <summary>JSON v4のbackend欄へ出す安定した状態名です。</summary>
        public string BackendName
        {
            get
            {
                if (this.m_BatchAdapter == null)
                {
                    return "MacroOnly";
                }

                return this.m_BatchAdapter.BackendState == RadialBatchBackendState.Active
                    ? "BRG"
                    : this.m_BatchAdapter.BackendState.ToString();
            }
        }

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += this.OnBeginCameraRendering;
            if (Application.isPlaying)
            {
                this.TryInitialize(out _);
            }
        }

        private void Update()
        {
            // 固定SequenceTimeの性能計測でも、完了したepoch TaskをMain Threadで採用します。
            this.PumpDerivedCaches();
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= this.OnBeginCameraRendering;
            this.DisposeBackend();
        }

        private void OnDestroy()
        {
            this.DisposeBackend();
        }

        private void OnValidate()
        {
            if (!float.IsFinite(this.m_MetersPerRenderUnit) || this.m_MetersPerRenderUnit <= 0.0f)
            {
                this.m_MetersPerRenderUnit = DefaultMetersPerRenderUnit;
            }

            if (!float.IsFinite(this.m_CullingSafetyMarginRenderUnits) || this.m_CullingSafetyMarginRenderUnits < 0.0f)
            {
                this.m_CullingSafetyMarginRenderUnits = DefaultSafetyMarginRenderUnits;
            }

            this.m_EpochPrefetchThreshold = Mathf.Clamp(this.m_EpochPrefetchThreshold, 0.1f, 0.95f);
            this.m_Layer = Mathf.Clamp(this.m_Layer, 0, 31);
            this.m_SubmeshIndex = Mathf.Max(0, this.m_SubmeshIndex);
            if (this.m_RenderingLayerMask == 0U)
            {
                this.m_RenderingLayerMask = 1U;
            }
        }

        /// <summary>
        /// Saturn Scene BuilderがBRG専用のDefinition・quad・DOTS Instancing Material・原点を配線します。
        /// </summary>
        /// <param name="definitionAsset">共有天体カタログを含むSaturn Demo Definition。nullではMacroOnlyへ縮退します。</param>
        /// <param name="particleMesh">BRG専用のquadまたはlow-poly粒子Mesh。MacroリングMeshは渡しません。</param>
        /// <param name="particleMaterial">Shader <c>Omni/Radial/BRG Particle</c> を使うDOTS対応Material。nullでは縮退します。</param>
        /// <param name="orbitOrigin">Mesoリング平面の位置・回転を持ち、scale=1のTransformです。Saturn Bodyは渡しません。</param>
        /// <param name="cameras">描画対象Camera一覧。空配列またはnullならMainCameraだけを対象にします。</param>
        /// <param name="metersPerRenderUnit">orbitOriginローカル1unitに対応する実メートル。正の有限値を渡します。</param>
        public void Configure(
            SaturnDemoDefinitionAsset definitionAsset,
            Mesh particleMesh,
            Material particleMaterial,
            Transform orbitOrigin,
            Camera[] cameras,
            float metersPerRenderUnit)
        {
            this.DisposeBackend();
            this.m_DefinitionAsset = definitionAsset;
            this.m_ParticleMesh = particleMesh;
            this.m_ParticleMaterial = particleMaterial;
            this.m_OrbitOrigin = orbitOrigin;
            this.m_Cameras = cameras ?? Array.Empty<Camera>();
            this.m_MetersPerRenderUnit = float.IsFinite(metersPerRenderUnit) && metersPerRenderUnit > 0.0f
                ? metersPerRenderUnit
                : DefaultMetersPerRenderUnit;
            this.m_LastFailureReason = string.Empty;
            this.m_RuntimeState = SaturnRingRuntimeState.Disabled;
            Interlocked.Exchange(ref this.m_LastOmniCandidatePreflightCount, -1L);
            Interlocked.Exchange(ref this.m_LastOmniCandidatePreflightForceAll, 0);
            if (Application.isPlaying)
            {
                this.TryInitialize(out _);
            }
        }

        /// <summary>
        /// 現在の描画対象Cameraを複製して返します。
        /// </summary>
        /// <returns>内部配列を公開しないCamera配列。空配列はMainCamera既定を表します。</returns>
        public Camera[] GetRenderingCameras()
        {
            if (this.m_Cameras == null || this.m_Cameras.Length == 0)
            {
                return Array.Empty<Camera>();
            }

            var cameras = new Camera[this.m_Cameras.Length];
            Array.Copy(this.m_Cameras, cameras, cameras.Length);
            return cameras;
        }

        /// <summary>
        /// 次の描画から使用するCamera集合を切り替え、旧view資源を安全に破棄します。
        /// </summary>
        /// <param name="cameras">描画対象Camera。nullまたは空配列は通常のMainCamera既定へ戻します。</param>
        public void SetRenderingCameras(Camera[] cameras)
        {
            Camera[] next = cameras == null || cameras.Length == 0
                ? Array.Empty<Camera>()
                : (Camera[])cameras.Clone();
            this.RemoveAllCameraViews();
            this.m_Cameras = next;
            Interlocked.Exchange(ref this.m_LastOmniCandidatePreflightCount, -1L);
            Interlocked.Exchange(ref this.m_LastOmniCandidatePreflightForceAll, 0);
        }

        /// <summary>
        /// Inspector配線済みの参照からBRG backendを初期化します。
        /// </summary>
        /// <param name="error">失敗時の日本語理由。成功時は空文字列です。</param>
        /// <returns>固定粒子recordとBRG adapterを初期化できた場合はtrueです。</returns>
        public bool TryInitialize(out string error)
        {
            error = string.Empty;
            if (this.m_HasInitialized)
            {
                return this.m_BatchAdapter != null && this.m_BatchAdapter.IsReady;
            }
            if (this.m_RuntimeState == SaturnRingRuntimeState.MacroOnly ||
                this.m_RuntimeState == SaturnRingRuntimeState.Faulted)
            {
                error = this.m_LastFailureReason;
                return false;
            }

            this.m_RuntimeState = SaturnRingRuntimeState.Initializing;
            if (this.m_DefinitionAsset == null)
            {
                return this.EnterMacroOnly("SaturnDemoDefinitionAssetが未設定です。", out error);
            }

            if (this.m_ParticleMesh == null || this.m_ParticleMaterial == null)
            {
                return this.EnterMacroOnly("BRG専用の粒子MeshまたはDOTS Instancing Materialが未設定です。", out error);
            }

            if (this.m_OrbitOrigin == null)
            {
                return this.EnterMacroOnly("Saturn Meso Orbit Originが未設定です。", out error);
            }

            if (!this.m_DefinitionAsset.TryCreateCoreDefinition(out SaturnDemoDefinition definition, out string definitionError))
            {
                return this.EnterMacroOnly(definitionError, out error);
            }

            try
            {
                this.m_Definition = definition;
                this.m_ContentProvider = new SaturnRadialBatchContentProvider(definition.ResidentParticleCount);
                this.m_GpuParticleRecords = new NativeArray<SaturnParticleRecord>(
                    definition.ResidentParticleCount + 1,
                    Allocator.Persistent,
                    NativeArrayOptions.ClearMemory);
                this.PopulateImmutableParticleRecords(definition);
                this.ApplyMaterialParameters(definition, Duration.Zero);

                Bounds globalBounds = this.CreateConservativeGlobalBounds(definition);
                var configuration = new RadialBatchRendererConfiguration(
                    this.m_ParticleMesh,
                    this.m_ParticleMaterial,
                    globalBounds,
                    definition.ResidentParticleCount,
                    this.m_SubmeshIndex,
                    (byte)this.m_Layer,
                    this.m_RenderingLayerMask);
                this.m_BatchAdapter = new RadialBatchRendererAdapter(in configuration, this.m_ContentProvider);
                if (!this.m_BatchAdapter.Initialize())
                {
                    this.DisposeBackend();
                    return this.EnterMacroOnly("BatchRendererGroupを初期化できませんでした。", out error);
                }

                this.m_HasInitialized = true;
                this.m_RuntimeState = SaturnRingRuntimeState.Ready;
                this.m_LastFailureReason = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                this.DisposeBackend();
                string failureReason = $"Saturn Meso BRG初期化に失敗しました: {exception.Message}";
                return this.EnterMacroOnly(failureReason, out error);
            }
        }

        /// <summary>
        /// 次フレームから使うカリング方式を設定します。
        /// </summary>
        /// <param name="cullingMode">AllResidentVisible、FrustumOnly、Omniのいずれかです。</param>
        public void SetCullingMode(SaturnRingCullingMode cullingMode)
        {
            this.m_CullingMode = cullingMode;
            Interlocked.Exchange(ref this.m_LastOmniCandidatePreflightCount, -1L);
            Interlocked.Exchange(ref this.m_LastOmniCandidatePreflightForceAll, 0);
        }

        /// <summary>
        /// 次フレームから使う常駐方針を設定します。
        /// </summary>
        /// <param name="residencyMode">ResidentまたはStreamingです。Streamingでも固定recordのID値は変化しません。</param>
        public void SetResidencyMode(SaturnRingResidencyMode residencyMode)
        {
            this.m_ResidencyMode = residencyMode;
        }

        /// <summary>
        /// 純粋<see cref="SaturnSequenceEvaluator"/>の結果をMeso描画の時刻として適用します。
        /// </summary>
        /// <param name="frameState">DefinitionとSequenceTimeから評価した不変FrameState。無効ならMacroOnlyへ縮退します。</param>
        /// <returns>BRG描画へ有効な時刻を適用できた場合はtrueです。epoch未準備時も精密全数判定へ倒してtrueを返します。</returns>
        public bool ApplyFrame(in SaturnFrameState frameState)
        {
            this.BeginFrameCounters();
            if (!frameState.IsValid)
            {
                this.MarkMacroOnly("無効なSaturnFrameStateを受け取りました。");
                return false;
            }

            if (!this.m_HasInitialized && !this.TryInitialize(out _))
            {
                return false;
            }

            if (this.m_Definition == null || frameState.ContentFingerprint != this.m_Definition.ContentFingerprint)
            {
                this.MarkMacroOnly("FrameStateと固定粒子内容fingerprintが一致しません。");
                return false;
            }

            this.m_LastFrameState = frameState;
            this.ApplyMaterialParameters(this.m_Definition, frameState.MissionTime);
            this.PumpDerivedCaches();
            return this.m_BatchAdapter != null && this.m_BatchAdapter.IsReady;
        }

        /// <summary>
        /// 完了済みのepoch派生Taskを現在のFrameStateへatomic swapし、次の描画へ反映します。
        /// </summary>
        /// <remarks>
        /// Scene: <c>Saturn.unity</c> の <c>Saturn Meso BRG</c>。固定SequenceTimeのbenchmarkは
        /// <see cref="ApplyFrame"/>を繰り返さないため、Directorの再評価前にもこのpumpを呼びます。
        /// </remarks>
        public void PumpDerivedCaches()
        {
            if (!this.m_HasInitialized || !this.m_LastFrameState.IsValid)
            {
                return;
            }

            this.UpdateEpochIndex(in this.m_LastFrameState);
            this.RefreshRuntimeState();
        }

        private void ApplyMaterialParameters(SaturnDemoDefinition definition, Duration missionTime)
        {
            if (this.m_ParticleMaterial == null || definition == null)
            {
                return;
            }

            if (!LogicalScalar.TryParse(
                    this.m_MetersPerRenderUnit.ToString("R", CultureInfo.InvariantCulture),
                    out LogicalScalar metersPerRenderUnit) ||
                !LogicalScalar.TryDivide(definition.Ring.InnerRadius, metersPerRenderUnit, out LogicalScalar innerFixed) ||
                !LogicalScalar.TryDivide(definition.Ring.OuterRadius, metersPerRenderUnit, out LogicalScalar outerFixed) ||
                !LogicalScalar.TryDivide(definition.Ring.VerticalHalfHeight, metersPerRenderUnit, out LogicalScalar heightFixed) ||
                !TryToFloat(innerFixed, out float innerRadius) ||
                !TryToFloat(outerFixed, out float outerRadius) ||
                !TryToFloat(heightFixed, out float verticalHalfHeight) ||
                !missionTime.TryToSecondsFloat(out float missionTimeSeconds) ||
                innerRadius <= 0.0f || outerRadius <= innerRadius || verticalHalfHeight < 0.0f)
            {
                throw new InvalidOperationException("BRG shader\u3078\u6709\u9650\u306aSaturn\u30ea\u30f3\u30b0\u5b9a\u6570\u3092\u8a2d\u5b9a\u3067\u304d\u307e\u305b\u3093\u3002");
            }

            this.m_ParticleMaterial.SetFloat("_RadialBrgInnerRadius", innerRadius);
            this.m_ParticleMaterial.SetFloat("_RadialBrgOuterRadius", outerRadius);
            this.m_ParticleMaterial.SetFloat("_RadialBrgVerticalHalfHeight", verticalHalfHeight);
            this.m_ParticleMaterial.SetInt("_RadialBrgSectorCount", definition.Ring.SectorCount);
            this.m_ParticleMaterial.SetFloat("_RadialBrgParticleSizeScale", 1.0f / this.m_MetersPerRenderUnit);
            this.m_ParticleMaterial.SetFloat("_RadialBrgMissionTime", missionTimeSeconds);
        }

        /// <summary>
        /// 新しいFrameState適用の開始時点で、ベンチマークへ返す診断値をフレーム単位に初期化します。
        /// </summary>
        private void BeginFrameCounters()
        {
            this.m_FrameAdapterCountersAtBegin = this.m_BatchAdapter == null ? default : this.m_BatchAdapter.Counters;
            Interlocked.Exchange(ref this.m_EpochRebuildCount, 0L);
            Interlocked.Exchange(ref this.m_EpochFallbackCount, 0L);
            Interlocked.Exchange(ref this.m_StaleViewContextCount, 0L);
            Interlocked.Exchange(ref this.m_MacroOnlyCount, 0L);
            Interlocked.Exchange(ref this.m_ExtraFailOpenCount, 0L);
            Interlocked.Exchange(ref this.m_IndeterminateShellRelationCount, 0L);
        }


        /// <summary>
        /// 現在のprovider、epoch、BRG状態をベンチマーク用に集約します。
        /// </summary>
        /// <param name="completePendingCullingJobs">trueならCamera culling Job完了を待ち、確定値を取得します。</param>
        /// <returns>JSON v4へ直接写せる非負カウンターです。</returns>
        public SaturnRingRuntimeCounters CaptureRuntimeCounters(bool completePendingCullingJobs)
        {
            SaturnRingRuntimeCounters providerCounters = this.m_ContentProvider == null
                ? SaturnRingRuntimeCounters.Empty
                : this.m_ContentProvider.CaptureCounters(completePendingCullingJobs);
            RadialBatchRuntimeCounters adapterCounters = this.m_BatchAdapter == null
                ? default
                : this.m_BatchAdapter.Counters;
            long adapterFailOpenCount = SubtractNonNegative(adapterCounters.FailOpenCount, this.m_FrameAdapterCountersAtBegin.FailOpenCount);
            long adapterStaleViewCount = SubtractNonNegative(adapterCounters.StaleViewCount, this.m_FrameAdapterCountersAtBegin.StaleViewCount);
            long adapterMacroOnlyCount = SubtractNonNegative(adapterCounters.MacroOnlyCount, this.m_FrameAdapterCountersAtBegin.MacroOnlyCount);
            // 性能比較のinstance writeは、最終可視ID数ではなく、Mark/Compactが扱った候補working-set数です。
            long instanceWriteCount = providerCounters.InstanceWriteCount;
            long drawCommandCount = SubtractNonNegative(adapterCounters.DrawCommandCount, this.m_FrameAdapterCountersAtBegin.DrawCommandCount);
            return new SaturnRingRuntimeCounters(
                providerCounters.CullingCandidateCount,
                providerCounters.FrustumVisibleCount,
                providerCounters.VisibleInstanceCount,
                providerCounters.OmniRejectedCount,
                instanceWriteCount,
                drawCommandCount,
                Interlocked.Read(ref this.m_EpochRebuildCount),
                providerCounters.FailOpenCount + adapterFailOpenCount + Interlocked.Read(ref this.m_ExtraFailOpenCount),
                adapterStaleViewCount + Interlocked.Read(ref this.m_StaleViewContextCount),
                providerCounters.IndeterminateShellRelationCount + Interlocked.Read(ref this.m_IndeterminateShellRelationCount),
                Interlocked.Read(ref this.m_EpochFallbackCount),
                adapterMacroOnlyCount + Interlocked.Read(ref this.m_MacroOnlyCount));
        }

        /// <summary>
        /// 次のbenchmark採取フレームだけに対応する差分カウンターの基準値を固定します。
        /// </summary>
        public void BeginBenchmarkSampleFrame()
        {
            this.PumpDerivedCaches();
            this.m_BenchmarkAdapterCountersAtSampleBegin = this.m_BatchAdapter == null
                ? default
                : this.m_BatchAdapter.Counters;
            this.m_BenchmarkEpochRebuildCountAtSampleBegin = Interlocked.Read(ref this.m_TotalEpochRebuildCount);
            this.m_BenchmarkEpochFallbackCountAtSampleBegin = Interlocked.Read(ref this.m_TotalEpochFallbackCount);
            this.m_BenchmarkStaleViewContextCountAtSampleBegin = Interlocked.Read(ref this.m_TotalStaleViewContextCount);
            this.m_BenchmarkMacroOnlyCountAtSampleBegin = Interlocked.Read(ref this.m_TotalMacroOnlyCount);
            this.m_BenchmarkExtraFailOpenCountAtSampleBegin = Interlocked.Read(ref this.m_TotalExtraFailOpenCount);
            this.m_BenchmarkIndeterminateShellRelationCountAtSampleBegin = Interlocked.Read(ref this.m_TotalIndeterminateShellRelationCount);
            this.m_HasBenchmarkSampleBaseline = true;
        }

        /// <summary>
        /// 現在のbenchmark標本だけに発生したカリング・描画差分を返します。
        /// </summary>
        /// <param name="completePendingCullingJobs">trueならCamera culling Job完了を待って確定値を取得します。</param>
        /// <returns>前標本から累積しない、EndOfFrame時点の非負カウンターです。</returns>
        public SaturnRingRuntimeCounters CaptureBenchmarkRuntimeCounters(bool completePendingCullingJobs)
        {
            SaturnRingRuntimeCounters providerCounters = this.m_ContentProvider == null
                ? SaturnRingRuntimeCounters.Empty
                : this.m_ContentProvider.CaptureCounters(completePendingCullingJobs);
            RadialBatchRuntimeCounters adapterCounters = this.m_BatchAdapter == null
                ? default
                : this.m_BatchAdapter.Counters;
            RadialBatchRuntimeCounters adapterBaseline = this.m_HasBenchmarkSampleBaseline
                ? this.m_BenchmarkAdapterCountersAtSampleBegin
                : adapterCounters;
            long epochRebuildBaseline = this.m_HasBenchmarkSampleBaseline
                ? this.m_BenchmarkEpochRebuildCountAtSampleBegin
                : Interlocked.Read(ref this.m_TotalEpochRebuildCount);
            long epochFallbackBaseline = this.m_HasBenchmarkSampleBaseline
                ? this.m_BenchmarkEpochFallbackCountAtSampleBegin
                : Interlocked.Read(ref this.m_TotalEpochFallbackCount);
            long staleViewBaseline = this.m_HasBenchmarkSampleBaseline
                ? this.m_BenchmarkStaleViewContextCountAtSampleBegin
                : Interlocked.Read(ref this.m_TotalStaleViewContextCount);
            long macroOnlyBaseline = this.m_HasBenchmarkSampleBaseline
                ? this.m_BenchmarkMacroOnlyCountAtSampleBegin
                : Interlocked.Read(ref this.m_TotalMacroOnlyCount);
            long extraFailOpenBaseline = this.m_HasBenchmarkSampleBaseline
                ? this.m_BenchmarkExtraFailOpenCountAtSampleBegin
                : Interlocked.Read(ref this.m_TotalExtraFailOpenCount);
            long indeterminateBaseline = this.m_HasBenchmarkSampleBaseline
                ? this.m_BenchmarkIndeterminateShellRelationCountAtSampleBegin
                : Interlocked.Read(ref this.m_TotalIndeterminateShellRelationCount);
            long adapterFailOpenCount = SubtractNonNegative(adapterCounters.FailOpenCount, adapterBaseline.FailOpenCount);
            long adapterStaleViewCount = SubtractNonNegative(adapterCounters.StaleViewCount, adapterBaseline.StaleViewCount);
            long adapterMacroOnlyCount = SubtractNonNegative(adapterCounters.MacroOnlyCount, adapterBaseline.MacroOnlyCount);
            long drawCommandCount = SubtractNonNegative(adapterCounters.DrawCommandCount, adapterBaseline.DrawCommandCount);
            // benchmark標本も通常の診断と同じく候補working-set writeを公開します。
            long instanceWriteCount = providerCounters.InstanceWriteCount;
            var counters = new SaturnRingRuntimeCounters(
                providerCounters.CullingCandidateCount,
                providerCounters.FrustumVisibleCount,
                providerCounters.VisibleInstanceCount,
                providerCounters.OmniRejectedCount,
                instanceWriteCount,
                drawCommandCount,
                SubtractNonNegative(Interlocked.Read(ref this.m_TotalEpochRebuildCount), epochRebuildBaseline),
                providerCounters.FailOpenCount + adapterFailOpenCount + SubtractNonNegative(
                    Interlocked.Read(ref this.m_TotalExtraFailOpenCount), extraFailOpenBaseline),
                adapterStaleViewCount + SubtractNonNegative(
                    Interlocked.Read(ref this.m_TotalStaleViewContextCount), staleViewBaseline),
                providerCounters.IndeterminateShellRelationCount + SubtractNonNegative(
                    Interlocked.Read(ref this.m_TotalIndeterminateShellRelationCount), indeterminateBaseline),
                SubtractNonNegative(Interlocked.Read(ref this.m_TotalEpochFallbackCount), epochFallbackBaseline),
                adapterMacroOnlyCount + SubtractNonNegative(
                    Interlocked.Read(ref this.m_TotalMacroOnlyCount), macroOnlyBaseline));
            this.m_HasBenchmarkSampleBaseline = false;
            return counters;
        }

        /// <summary>
        /// 指定CameraのBRG direct draw、可視ID順序、Radial near/farを同一revisionで取得します。
        /// </summary>
        /// <param name="camera">Saturn Meso BRGを描画したCamera。nullならfalseを返します。</param>
        /// <param name="completePendingCullingJob">trueなら当該viewのculling Job完了を待機します。GPU比較採取時だけtrueを渡します。</param>
        /// <param name="diagnostics">成功時の不変診断値。失敗時はdefaultです。</param>
        /// <returns>providerとadapterの結果が同一Camera view・同一Snapshot revisionで一致する場合trueです。</returns>
        public bool TryCaptureViewDiagnostics(
            Camera camera,
            bool completePendingCullingJob,
            out SaturnRingViewDiagnosticsSnapshot diagnostics)
        {
            diagnostics = default;
            if (camera == null)
            {
                return false;
            }

            RadialBatchViewKey viewKey = RadialBatchViewKey.FromCamera(camera);
            return this.TryCaptureViewDiagnostics(in viewKey, completePendingCullingJob, out diagnostics);
        }

        /// <summary>
        /// 指定viewキーのBRG direct draw、可視ID順序、Radial near/farを同一revisionで取得します。
        /// </summary>
        /// <param name="viewKey">Camera EntityId由来のviewキーです。</param>
        /// <param name="completePendingCullingJob">trueなら当該viewのculling Job完了を待機します。GPU比較採取時だけtrueを渡します。</param>
        /// <param name="diagnostics">成功時の不変診断値。失敗時はdefaultです。</param>
        /// <returns>view別culling結果と実Direct draw出力が同じSnapshot revisionの場合trueです。</returns>
        public bool TryCaptureViewDiagnostics(
            in RadialBatchViewKey viewKey,
            bool completePendingCullingJob,
            out SaturnRingViewDiagnosticsSnapshot diagnostics)
        {
            diagnostics = default;
            if (!viewKey.IsValid || this.m_ContentProvider == null || this.m_BatchAdapter == null)
            {
                return false;
            }

            if (!this.m_ContentProvider.TryCaptureViewCullingSnapshot(
                in viewKey,
                completePendingCullingJob,
                out SaturnMesoViewCullingSnapshot culling) ||
                !this.m_BatchAdapter.TryGetViewDrawDiagnostics(
                    in viewKey,
                    out RadialBatchViewDrawDiagnostics directDraw))
            {
                return false;
            }

            if (!directDraw.ViewKey.IsValid || directDraw.ViewKey.Value != viewKey.Value ||
                directDraw.FrameRevision != culling.FrameRevision ||
                directDraw.LastDirectDrawCommandCount < 0)
            {
                return false;
            }

            diagnostics = new SaturnRingViewDiagnosticsSnapshot(
                in culling,
                directDraw.LastDirectDrawCommandCount,
                isRevisionSynchronized: true);
            return diagnostics.IsRevisionSynchronized;
        }



        /// <summary>
        /// RuntimeテストとBenchmark Controllerが、指定epochが実際に採用済みかを確認するフックです。
        /// </summary>
        /// <param name="epochKey">確認するepochキーです。</param>
        /// <returns>現在採用している派生epoch索引と一致する場合はtrueです。</returns>
        public bool IsCurrentEpoch(long epochKey)
        {
            SaturnEpochCellIndex current = Volatile.Read(ref this.m_CurrentEpochIndex);
            return current != null && current.EpochKey == epochKey;
        }

        /// <summary>
        /// 現在のOmni候補working-setが、比較用Cameraで実際にmaterialize済みかを返します。
        /// </summary>
        /// <param name="candidateCount">最後にBRG providerへ渡した候補粒子数です。</param>
        /// <param name="residentCount">固定DefinitionのResident粒子数です。</param>
        /// <param name="reason">取得不能な場合の機械可読な理由。成功時は空文字列です。</param>
        /// <returns>専用CameraのOmni候補数を安全に比較できる場合はtrueです。</returns>
        public bool TryGetOmniCandidatePreflight(
            out long candidateCount,
            out long residentCount,
            out string reason)
        {
            this.PumpDerivedCaches();
            candidateCount = 0L;
            residentCount = this.m_Definition == null ? 0L : this.m_Definition.ResidentParticleCount;
            reason = string.Empty;
            if (this.m_CullingMode != SaturnRingCullingMode.Omni)
            {
                reason = "omni-candidate-preflight-requires-omni";
                return false;
            }

            if (residentCount <= 0L || this.m_RegisteredViewKeys.Count == 0)
            {
                reason = "benchmark-camera-view-not-materialized";
                return false;
            }

            candidateCount = Interlocked.Read(ref this.m_LastOmniCandidatePreflightCount);
            if (candidateCount < 0L)
            {
                candidateCount = 0L;
                reason = "benchmark-candidate-working-set-not-materialized";
                return false;
            }

            if (Volatile.Read(ref this.m_LastOmniCandidatePreflightForceAll) != 0)
            {
                reason = "benchmark-candidate-force-all";
                return false;
            }
            return true;
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            _ = context;
            if (camera == null || !this.ShouldRenderCamera(camera) || this.m_BatchAdapter == null || !this.m_BatchAdapter.IsReady)
            {
                return;
            }

            if (!this.m_LastFrameState.IsValid)
            {
                return;
            }

            RadialBatchViewKey viewKey = RadialBatchViewKey.FromCamera(camera);
            if (!viewKey.IsValid || !RadialViewRegistry.TryGetCurrent(viewKey.Value, out Omni.Rendering.Radial.ViewSnapshot snapshot) || !snapshot.IsBatchCameraView)
            {
                this.IncrementStaleViewContextCounters();
                this.RemoveCameraView(in viewKey);
                return;
            }

            if (!this.TryCreateViewHeader(camera, in snapshot, out RadialBrgViewHeader header))
            {
                this.IncrementExtraFailOpenCounters();
                this.RemoveCameraView(in viewKey);
                return;
            }

            IReadOnlyList<uint> candidates = this.PrepareOmniCandidates(camera, in snapshot, out ulong candidateFingerprint, out bool forceAllCandidates);
            if (this.m_CullingMode == SaturnRingCullingMode.Omni && this.m_Definition != null)
            {
                long candidateCount = forceAllCandidates || candidates == null
                    ? this.m_Definition.ResidentParticleCount
                    : candidates.Count;
                Interlocked.Exchange(ref this.m_LastOmniCandidatePreflightCount, candidateCount);
                Interlocked.Exchange(ref this.m_LastOmniCandidatePreflightForceAll, forceAllCandidates ? 1 : 0);
            }

            var parameters = new SaturnMesoViewCullingParameters(
                this.m_CullingMode,
                this.m_LastFrameState.MissionTime,
                this.m_OrbitOrigin.localToWorldMatrix,
                this.m_CullingSafetyMarginRenderUnits,
                forceAllCandidates,
                !snapshot.IsRadialActive && snapshot.IsCullingDataUsable);
            if (!this.m_ContentProvider.PrepareView(in viewKey, in parameters, candidates, candidateFingerprint))
            {
                this.IncrementExtraFailOpenCounters();
                this.RemoveCameraView(in viewKey);
                return;
            }
            if (!this.m_ContentProvider.PublishViewSnapshot(in viewKey, in snapshot))
            {
                this.IncrementExtraFailOpenCounters();
                this.RemoveCameraView(in viewKey);
                return;
            }



            this.m_BatchAdapter.SetExpectedFrameRevision(snapshot.FrameRevision);
            bool updated = this.m_BatchAdapter.TryUpdateViewHeader(in viewKey, snapshot.FrameRevision, in header);
            bool ready = updated || this.m_BatchAdapter.TryCreateOrReplaceView(
                in viewKey,
                snapshot.FrameRevision,
                in header,
                this.m_GpuParticleRecords);
            if (!ready)
            {
                this.MarkMacroOnly("Camera別BRG viewを更新できませんでした。");
                return;
            }

            this.m_RegisteredViewKeys.Add(viewKey.Value);
            this.RefreshRuntimeState();
        }

        private void PopulateImmutableParticleRecords(SaturnDemoDefinition definition)
        {
            NativeArray<SaturnMesoCullingRecord> cullingRecords = this.m_ContentProvider.BeginRecordWrite();
            this.m_GpuParticleRecords[0] = default;
            if(!LogicalScalar.TryParse(
                    this.m_MetersPerRenderUnit.ToString("R",CultureInfo.InvariantCulture),
                    out LogicalScalar metersPerRenderUnit)){
                throw new InvalidOperationException("描画単位を固定小数点へ変換できません。");
            }

            for (uint particleId = 0U; particleId < (uint)definition.ResidentParticleCount; particleId++)
            {
                SaturnParticleRecord record = SaturnParticleGenerator.Generate(definition, particleId);
                SaturnParticleState state = SaturnOrbitEvaluator.Evaluate(
                    definition,
                    in record,
                    Duration.Zero);
                if (!state.IsValid)
                {
                    throw new InvalidOperationException("有効なSaturn粒子を初期軌道へ評価できません。");
                }

                int recordIndex = (int)particleId + 1;
                this.m_GpuParticleRecords[recordIndex] = record;
                float baseRadius = Mathf.Max(
                    MinimumParticleCullingRadiusRenderUnits,
                    (record.SizeMeters * 0.5f) / this.m_MetersPerRenderUnit);
                if(!LogicalScalar.TryDivide(state.Radius,metersPerRenderUnit,out LogicalScalar radiusUnits)||
                    !LogicalScalar.TryDivide(state.Height,metersPerRenderUnit,out LogicalScalar heightUnits)){
                    throw new InvalidOperationException("CPUカリング値を描画単位へ変換できません。");
                }

                cullingRecords[(int)particleId] = new SaturnMesoCullingRecord
                {
                    RadiusRenderUnits = radiusUnits,
                    HeightRenderUnits = heightUnits,
                    InitialPhase = state.Phase,
                    AngularVelocity = state.AngularVelocity,
                    BaseRadiusRenderUnits = baseRadius,
                };
            }
        }

        private Bounds CreateConservativeGlobalBounds(SaturnDemoDefinition definition)
        {
            if(!LogicalScalar.TryParse(
                    this.m_MetersPerRenderUnit.ToString("R",CultureInfo.InvariantCulture),
                    out LogicalScalar metersPerRenderUnit)||
                !LogicalScalar.TryDivide(definition.Ring.OuterRadius,metersPerRenderUnit,out LogicalScalar outerFixed)||
                !LogicalScalar.TryDivide(definition.Ring.VerticalHalfHeight,metersPerRenderUnit,out LogicalScalar heightFixed)||
                !TryToFloat(outerFixed,out float outerUnits)||
                !TryToFloat(heightFixed,out float heightUnits)||
                outerUnits<=0.0f||heightUnits<0.0f)
            {
                throw new InvalidOperationException("Saturnリングのglobal boundsを有限な描画単位へ変換できません。");
            }

            Vector3 scale = this.m_OrbitOrigin.lossyScale;
            float maximumScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            if (!float.IsFinite(maximumScale) || maximumScale <= 0.0f)
            {
                throw new InvalidOperationException("Saturn Meso Orbit Originのscaleが無効です。");
            }

            float radialExtent = (outerUnits + this.m_CullingSafetyMarginRenderUnits + MinimumParticleCullingRadiusRenderUnits) * maximumScale;
            float verticalExtent = (heightUnits + this.m_CullingSafetyMarginRenderUnits + MinimumParticleCullingRadiusRenderUnits) * maximumScale;
            float extent = Mathf.Max(radialExtent, verticalExtent);
            Vector3 center = this.m_OrbitOrigin.TransformPoint(Vector3.zero);
            if (!IsFinite(center) || !float.IsFinite(extent) || extent <= 0.0f)
            {
                throw new InvalidOperationException("Saturnリングのglobal boundsが退化しています。");
            }

            return new Bounds(center, Vector3.one * (extent * 2.0f));
        }

        private void UpdateEpochIndex(in SaturnFrameState frameState)
        {
            this.PollEpochBuildTask(frameState.EpochKey);
            if (this.m_CullingMode != SaturnRingCullingMode.Omni)
            {
                this.m_IsEpochFallbackActive = false;
                return;
            }

            SaturnEpochCellIndex current = Volatile.Read(ref this.m_CurrentEpochIndex);
            if (current == null || current.EpochKey != frameState.EpochKey)
            {
                if (this.m_PrefetchedEpochIndex != null && this.m_PrefetchedEpochIndex.EpochKey == frameState.EpochKey)
                {
                    Interlocked.Exchange(ref this.m_CurrentEpochIndex, this.m_PrefetchedEpochIndex);
                    this.m_PrefetchedEpochIndex = null;
                    this.m_IsEpochFallbackActive = false;
                    return;
                }

                if (this.m_EpochBuildTask == null)
                {
                    this.StartEpochBuild(frameState.EpochKey);
                }

                this.m_IsEpochFallbackActive = true;
                this.IncrementEpochFallbackCounters();
                return;
            }

            this.m_IsEpochFallbackActive = false;
            if (Duration.TrySubtract(
                    frameState.MissionTime,
                    current.WindowStartMissionTime,
                    out Duration elapsed) &&
                TimeScale.TryParse(
                    this.m_EpochPrefetchThreshold.ToString("R",CultureInfo.InvariantCulture),
                    out TimeScale prefetchThreshold) &&
                Duration.TryScale(
                    current.WindowMissionTime,
                    prefetchThreshold,
                    out Duration prefetchTime) &&
                elapsed >= prefetchTime &&
                this.m_EpochBuildTask == null)
            {
                this.StartEpochBuild(current.EpochKey + 1L);
            }
        }

        private void PollEpochBuildTask(long desiredEpochKey)
        {
            Task<SaturnEpochCellIndex> task = this.m_EpochBuildTask;
            if (task == null || !task.IsCompleted)
            {
                return;
            }

            this.m_EpochBuildTask = null;
            this.m_EpochBuildTaskKey = long.MinValue;
            if (task.IsCanceled || task.IsFaulted)
            {
                this.IncrementExtraFailOpenCounters();
                return;
            }

            SaturnEpochCellIndex completed = task.Result;
            if (completed == null)
            {
                this.IncrementExtraFailOpenCounters();
                return;
            }

            this.IncrementEpochRebuildCounters();
            if (completed.EpochKey == desiredEpochKey)
            {
                Interlocked.Exchange(ref this.m_CurrentEpochIndex, completed);
            }
            else
            {
                this.m_PrefetchedEpochIndex = completed;
            }
        }

        private void StartEpochBuild(long epochKey)
        {
            SaturnDemoDefinition definition = this.m_Definition;
            if (definition == null || this.m_EpochBuildTask != null)
            {
                return;
            }

            this.m_EpochBuildTaskKey = epochKey;
            this.m_EpochBuildTask = Task.Run(() => SaturnEpochCellIndex.Build(definition, epochKey));
        }

        private IReadOnlyList<uint> PrepareOmniCandidates(
            Camera camera,
            in Omni.Rendering.Radial.ViewSnapshot snapshot,
            out ulong candidateFingerprint,
            out bool forceAllCandidates)
        {
            candidateFingerprint = 0UL;
            forceAllCandidates = true;
            if (this.m_CullingMode != SaturnRingCullingMode.Omni)
            {
                return null;
            }

            SaturnEpochCellIndex index = Volatile.Read(ref this.m_CurrentEpochIndex);
            if (index == null || index.EpochKey != this.m_LastFrameState.EpochKey)
            {
                return null;
            }

            // Radial warpが有効な場合、通常Unity錐台からセル全体を除外するとfalse negativeを
            // 証明できません。ここは全候補としてproviderの精密Jobへ渡します。
            if (snapshot.IsRadialActive || this.m_OrbitOrigin == null)
            {
                this.IncrementIndeterminateShellRelationCounters();
                return null;
            }

            candidateFingerprint = ComputeCandidateFingerprint(index.ContentFingerprint, camera, this.m_OrbitOrigin);
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera);
            if (planes == null || planes.Length == 0)
            {
                this.IncrementExtraFailOpenCounters();
                return null;
            }

            this.m_CandidateScratch.Clear();
            double cellWidth = SaturnMath.TwoPi / index.CellCount;
            for (int cellIndex = 0; cellIndex < index.CellCount; cellIndex++)
            {
                if (!this.TryCreateConservativeCellBounds(cellIndex, cellWidth, out Bounds cellBounds))
                {
                    this.IncrementExtraFailOpenCounters();
                    return null;
                }

                if (!GeometryUtility.TestPlanesAABB(planes, cellBounds))
                {
                    continue;
                }

                int count = index.GetCellParticleCount(cellIndex);
                for (int particleIndex = 0; particleIndex < count; particleIndex++)
                {
                    this.m_CandidateScratch.Add(index.GetCellParticleId(cellIndex, particleIndex));
                }
            }

            forceAllCandidates = false;
            return this.m_CandidateScratch;
        }

        private bool TryCreateConservativeCellBounds(int cellIndex, double cellWidth, out Bounds bounds)
        {
            bounds = default;
            if (this.m_Definition == null || this.m_OrbitOrigin == null || cellIndex < 0 || cellWidth <= 0.0)
            {
                return false;
            }

            double start = (cellIndex * cellWidth) - (cellWidth * 0.5);
            double end = ((cellIndex + 1) * cellWidth) + (cellWidth * 0.5);
            double inner = this.m_Definition.Ring.InnerRadiusMeters / this.m_MetersPerRenderUnit;
            double outer = this.m_Definition.Ring.OuterRadiusMeters / this.m_MetersPerRenderUnit;
            double height = this.m_Definition.Ring.VerticalHalfHeightMeters / this.m_MetersPerRenderUnit;
            if (!double.IsFinite(start) || !double.IsFinite(end) || !double.IsFinite(inner) ||
                !double.IsFinite(outer) || !double.IsFinite(height) || inner < 0.0 || outer < inner || height < 0.0)
            {
                return false;
            }

            bool hasPoint = false;
            for (int cardinal = -4; cardinal <= 8; cardinal++)
            {
                double angle = cardinal * (Math.PI * 0.5);
                if (angle < start || angle > end)
                {
                    continue;
                }

                if (!this.EncapsulateCellAngle(angle, inner, outer, height, ref bounds, ref hasPoint))
                {
                    return false;
                }
            }

            if (!this.EncapsulateCellAngle(start, inner, outer, height, ref bounds, ref hasPoint) ||
                !this.EncapsulateCellAngle(end, inner, outer, height, ref bounds, ref hasPoint) ||
                !hasPoint)
            {
                return false;
            }

            bounds.Expand((this.m_CullingSafetyMarginRenderUnits + MinimumParticleCullingRadiusRenderUnits) * 2.0f);
            return IsFinite(bounds.center) && IsFinite(bounds.extents) && bounds.extents.sqrMagnitude > 0.0f;
        }

        private bool EncapsulateCellAngle(
            double angle,
            double innerRadius,
            double outerRadius,
            double verticalHalfHeight,
            ref Bounds bounds,
            ref bool hasPoint)
        {
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            if (!double.IsFinite(cos) || !double.IsFinite(sin))
            {
                return false;
            }

            for (int radiusIndex = 0; radiusIndex < 2; radiusIndex++)
            {
                double radius = radiusIndex == 0 ? innerRadius : outerRadius;
                for (int heightIndex = 0; heightIndex < 2; heightIndex++)
                {
                    double height = heightIndex == 0 ? -verticalHalfHeight : verticalHalfHeight;
                    Vector3 local = new Vector3((float)(cos * radius), (float)height, (float)(sin * radius));
                    if (!IsFinite(local))
                    {
                        return false;
                    }

                    Vector3 world = this.m_OrbitOrigin.TransformPoint(local);
                    if (!IsFinite(world))
                    {
                        return false;
                    }

                    if (!hasPoint)
                    {
                        bounds = new Bounds(world, Vector3.zero);
                        hasPoint = true;
                    }
                    else
                    {
                        bounds.Encapsulate(world);
                    }
                }
            }

            return true;
        }

        private bool TryCreateViewHeader(
            Camera camera,
            in Omni.Rendering.Radial.ViewSnapshot snapshot,
            out RadialBrgViewHeader header)
        {
            header = default;
            if (camera == null || this.m_OrbitOrigin == null)
            {
                return false;
            }

            return RadialBrgViewHeader.TryCreate(
                in snapshot,
                GL.GetGPUProjectionMatrix(camera.projectionMatrix, true),
                this.m_OrbitOrigin.localToWorldMatrix,
                out header);
        }

        private bool ShouldRenderCamera(Camera camera)
        {
            if (this.m_Cameras == null || this.m_Cameras.Length == 0)
            {
                return camera == Camera.main;
            }

            for (int index = 0; index < this.m_Cameras.Length; index++)
            {
                if (this.m_Cameras[index] == camera)
                {
                    return true;
                }
            }

            return false;
        }

        private void RemoveCameraView(in RadialBatchViewKey viewKey)
        {
            if (!viewKey.IsValid)
            {
                return;
            }

            this.m_BatchAdapter?.RemoveView(in viewKey);
            this.m_ContentProvider?.RemoveView(in viewKey);
            this.m_RegisteredViewKeys.Remove(viewKey.Value);
        }

        /// <summary>
        /// Camera集合の切替時に、旧Cameraに紐づくBRG viewとprovider資源をすべて解除します。
        /// </summary>
        private void RemoveAllCameraViews()
        {
            if (this.m_RegisteredViewKeys.Count == 0)
            {
                return;
            }

            var keys = new List<ulong>(this.m_RegisteredViewKeys);
            for (int index = 0; index < keys.Count; index++)
            {
                var viewKey = new RadialBatchViewKey(keys[index]);
                this.m_BatchAdapter?.RemoveView(in viewKey);
                this.m_ContentProvider?.RemoveView(in viewKey);
            }

            this.m_RegisteredViewKeys.Clear();
        }

        private bool EnterMacroOnly(string reason, out string error)
        {
            this.MarkMacroOnly(reason);
            error = this.m_LastFailureReason;
            return false;
        }

        private void MarkMacroOnly(string reason)
        {
            this.m_RuntimeState = SaturnRingRuntimeState.MacroOnly;
            this.m_LastFailureReason = string.IsNullOrWhiteSpace(reason) ? "Saturn Meso BRGがMacroOnlyへ縮退しました。" : reason;
            this.IncrementMacroOnlyCounters();
        }

        private void RefreshRuntimeState()
        {
            if (this.m_BatchAdapter == null)
            {
                this.m_RuntimeState = SaturnRingRuntimeState.MacroOnly;
                return;
            }

            switch (this.m_BatchAdapter.BackendState)
            {
                case RadialBatchBackendState.Active:
                    this.m_RuntimeState = SaturnRingRuntimeState.Active;
                    break;
                case RadialBatchBackendState.Ready:
                    this.m_RuntimeState = SaturnRingRuntimeState.Ready;
                    break;
                case RadialBatchBackendState.Initializing:
                    this.m_RuntimeState = SaturnRingRuntimeState.Initializing;
                    break;
                case RadialBatchBackendState.Rebuilding:
                    this.m_RuntimeState = SaturnRingRuntimeState.Rebuilding;
                    break;
                case RadialBatchBackendState.Faulted:
                    this.m_RuntimeState = SaturnRingRuntimeState.Faulted;
                    break;
                case RadialBatchBackendState.MacroOnly:
                case RadialBatchBackendState.Disabled:
                default:
                    this.m_RuntimeState = SaturnRingRuntimeState.MacroOnly;
                    break;
            }
        }

        private void DisposeBackend()
        {
            foreach (ulong rawViewKey in this.m_RegisteredViewKeys)
            {
                var viewKey = new RadialBatchViewKey(rawViewKey);
                this.m_BatchAdapter?.RemoveView(in viewKey);
                this.m_ContentProvider?.RemoveView(in viewKey);
            }

            this.m_RegisteredViewKeys.Clear();
            this.m_BatchAdapter?.Dispose();
            this.m_BatchAdapter = null;
            this.m_ContentProvider?.Dispose();
            this.m_ContentProvider = null;
            if (this.m_GpuParticleRecords.IsCreated)
            {
                this.m_GpuParticleRecords.Dispose();
            }

            this.m_Definition = null;
            this.m_CurrentEpochIndex = null;
            this.m_PrefetchedEpochIndex = null;
            this.m_EpochBuildTask = null;
            this.m_EpochBuildTaskKey = long.MinValue;
            this.m_HasInitialized = false;
            this.m_IsEpochFallbackActive = false;
        }

        private static ulong ComputeCandidateFingerprint(ulong epochFingerprint, Camera camera, Transform origin)
        {
            ulong hash = epochFingerprint ^ 1469598103934665603UL;
            ulong cameraEntityKey = EntityId.ToULong(camera.GetEntityId());
            hash = MixFingerprint(hash, (uint)cameraEntityKey);
            hash = MixFingerprint(hash, (uint)(cameraEntityKey >> 32));
            Matrix4x4 cameraMatrix = camera.worldToCameraMatrix;
            Matrix4x4 projection = camera.projectionMatrix;
            Matrix4x4 originMatrix = origin.localToWorldMatrix;
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    hash = MixFingerprint(hash, unchecked((uint)BitConverter.SingleToInt32Bits(cameraMatrix[row, column])));
                    hash = MixFingerprint(hash, unchecked((uint)BitConverter.SingleToInt32Bits(projection[row, column])));
                    hash = MixFingerprint(hash, unchecked((uint)BitConverter.SingleToInt32Bits(originMatrix[row, column])));
                }
            }

            return hash;
        }

        private static ulong MixFingerprint(ulong hash, uint value)
        {
            unchecked
            {
                hash ^= value;
                return hash * 1099511628211UL;
            }
        }

        /// <summary>
        /// 累積BRGカウンターを現在フレームの非負差分へ変換します。
        /// </summary>
        private static long SubtractNonNegative(long current, long baseline)
        {
            if (current <= baseline)
            {
                return 0L;
            }

            return current - baseline;
        }


        /// <summary>
        /// GPU診断用の現フレーム値と、benchmark標本差分用の単調総数を同時に加算します。
        /// </summary>
        private void IncrementEpochRebuildCounters()
        {
            Interlocked.Increment(ref this.m_EpochRebuildCount);
            Interlocked.Increment(ref this.m_TotalEpochRebuildCount);
        }

        private void IncrementEpochFallbackCounters()
        {
            Interlocked.Increment(ref this.m_EpochFallbackCount);
            Interlocked.Increment(ref this.m_TotalEpochFallbackCount);
        }

        private void IncrementStaleViewContextCounters()
        {
            Interlocked.Increment(ref this.m_StaleViewContextCount);
            Interlocked.Increment(ref this.m_TotalStaleViewContextCount);
        }

        private void IncrementMacroOnlyCounters()
        {
            Interlocked.Increment(ref this.m_MacroOnlyCount);
            Interlocked.Increment(ref this.m_TotalMacroOnlyCount);
        }

        private void IncrementExtraFailOpenCounters()
        {
            Interlocked.Increment(ref this.m_ExtraFailOpenCount);
            Interlocked.Increment(ref this.m_TotalExtraFailOpenCount);
        }

        private void IncrementIndeterminateShellRelationCounters()
        {
            Interlocked.Increment(ref this.m_IndeterminateShellRelationCount);
            Interlocked.Increment(ref this.m_TotalIndeterminateShellRelationCount);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }

        private static bool TryToFloat(LogicalScalar value,out float result)
        {
            return float.TryParse(
                value.ToString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out result)&&float.IsFinite(result);
        }
    }
}
