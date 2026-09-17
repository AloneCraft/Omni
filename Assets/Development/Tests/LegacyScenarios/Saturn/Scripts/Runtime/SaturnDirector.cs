using System;
using System.Globalization;
using Omni.Diagnostics;
using Omni.Units;
using UnityEngine;

namespace Omni.Saturn
{
    /// <summary>
    /// 純粋な<see cref="SaturnSequenceEvaluator"/>をMacro、Meso BRG、Presentationへ適用するScene統合点です。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の <c>Saturn Demo</c>。GameObject: Scene root。
    /// Builder: <c>SaturnSceneBuilder</c>。本Controllerは前フレーム状態をCoreへ渡さず、任意seek・
    /// 逆順評価・captureに対して同じFrameStateを再現します。PresentationはdoubleのSequenceTimeだけを
    /// 依存注入し、音声の発火可否は前進再生かどうかを明示して分離します。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SaturnDirector : MonoBehaviour, IOmniBenchmarkSceneController, IOmniBenchmarkDescriptorProvider, IOmniBenchmarkSampleFrameController, IOmniBenchmarkSequenceDriver, IOmniBenchmarkCompletionController
    {
        private const double LargeResidentDefaultSequenceTime = 156.0;
        private const double StreamingDefaultStartSequenceTime = 116.0;
        private const double StreamingDefaultEndSequenceTime = 146.0;

        [SerializeField] private SaturnDemoDefinitionAsset m_DefinitionAsset;
        [SerializeField] private SaturnPresentationController m_PresentationController;
        [SerializeField] private SaturnMacroRingController m_MacroRingController;
        [SerializeField] private SaturnRingRenderer m_RingRenderer;
        [SerializeField] private SaturnBenchmarkCameraRig m_BenchmarkCameraRig;
        [SerializeField] private bool m_PlayOnEnable = true;
        [SerializeField] private string m_InitialSequenceTimeSeconds = "0";
        [SerializeField] private string m_PlaybackRate = "1";

        private SaturnDemoDefinition m_Definition;
        private SaturnFrameState m_CurrentFrameState;
        private Duration m_CurrentSequenceTime;
        private Duration m_PreviousSequenceTime;
        private TimeScale m_PlaybackTimeScale = TimeScale.One;
        private string m_LastError = string.Empty;
        private bool m_HasInitialized;
        private bool m_IsPlaying;
        private OmniBenchmarkRequest m_BenchmarkRequest;
        private bool m_HasBenchmarkRequest;

        /// <summary>初期化済みの純粋Saturn定義です。未初期化時はnullです。</summary>
        public SaturnDemoDefinition Definition
        {
            get
            {
                return this.m_Definition;
            }
        }

        /// <summary>最後にSceneへ適用したFrameStateです。</summary>
        public SaturnFrameState CurrentFrameState
        {
            get
            {
                return this.m_CurrentFrameState;
            }
        }

        /// <summary>現在のショー時刻（秒）です。</summary>
        public double CurrentSequenceTime
        {
            get
            {
                return this.m_CurrentSequenceTime.TryToSeconds(out double value) ? value : 0.0;
            }
        }

        /// <summary>現在のショー時刻を表すCPU側の固定精度値です。</summary>
        public Duration CurrentSequenceTimeValue => this.m_CurrentSequenceTime;

        /// <summary>直前に適用したショー時刻（秒）です。</summary>
        public double PreviousSequenceTime
        {
            get
            {
                return this.m_PreviousSequenceTime.TryToSeconds(out double value) ? value : 0.0;
            }
        }

        /// <summary>直前のショー時刻を表すCPU側の固定精度値です。</summary>
        public Duration PreviousSequenceTimeValue => this.m_PreviousSequenceTime;

        /// <summary>通常再生が有効ならtrueです。</summary>
        public bool IsPlaying
        {
            get
            {
                return this.m_IsPlaying;
            }
        }

        /// <summary>初期化またはFrame適用で検出した最新の理由です。正常時は空文字列です。</summary>
        public string LastError
        {
            get
            {
                return this.m_LastError;
            }
        }

        private void OnEnable()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            if (!this.TryInitialize(out _))
            {
                return;
            }

            if (!Duration.TryFromSeconds(this.m_InitialSequenceTimeSeconds, out Duration initialSequenceTime))
            {
                this.m_LastError = "初期SequenceTimeを固定小数点値として解釈できません。";
                return;
            }

            if (this.m_PlayOnEnable)
            {
                this.BeginPlayback(initialSequenceTime);
            }
            else
            {
                this.SeekAndEvaluate(initialSequenceTime);
            }
        }

        private void OnDisable()
        {
            this.m_IsPlaying = false;
            this.EndBenchmark();
        }

        private void Update()
        {
            if (!this.m_IsPlaying || !this.m_HasInitialized)
            {
                return;
            }

            if (!Duration.TryFromSeconds(
                    Time.unscaledDeltaTime.ToString("R", CultureInfo.InvariantCulture),
                    out Duration frameDelta) ||
                !Duration.TryScale(frameDelta, this.m_PlaybackTimeScale, out Duration delta) ||
                delta.IsZero)
            {
                return;
            }

            if (!Duration.TryAdd(this.m_CurrentSequenceTime, delta, out Duration nextSequenceTime))
            {
                this.m_LastError = "SequenceTimeの固定小数点加算が範囲外になりました。";
                this.m_IsPlaying = false;
                return;
            }

            bool isForwardPlayback = !delta.IsNegative;
            this.ApplySequenceTime(nextSequenceTime, isForwardPlayback, PresentationApplyMode.Evaluate);
            if (this.m_CurrentSequenceTime <= Duration.Zero ||
                this.m_CurrentSequenceTime >= this.m_Definition.Show.Duration)
            {
                this.m_IsPlaying = false;
            }
        }

        /// <summary>
        /// Saturn Scene BuilderがDefinition、表示、BRG、通信Presentationを注入します。
        /// </summary>
        /// <param name="definitionAsset">Seed、軌道、ショー、共有天体カタログを持つAuthoring SoTです。</param>
        /// <param name="presentationController">字幕・立ち絵・音声をdouble時刻で評価するController。nullは通信なしの診断Sceneとして許可します。</param>
        /// <param name="macroRingController">Macroリング回転を適用するController。nullでもMeso診断は続行できます。</param>
        /// <param name="ringRenderer">Meso BRGとepoch索引を所有するRenderer。nullではMacroOnlyベンチ結果になります。</param>
        public void Configure(
            SaturnDemoDefinitionAsset definitionAsset,
            SaturnPresentationController presentationController,
            SaturnMacroRingController macroRingController,
            SaturnRingRenderer ringRenderer)
        {
            this.EndBenchmark();
            this.m_DefinitionAsset = definitionAsset;
            this.m_PresentationController = presentationController;
            this.m_MacroRingController = macroRingController;
            this.m_RingRenderer = ringRenderer;
            this.m_HasInitialized = false;
            this.m_Definition = null;
            this.m_CurrentFrameState = default;
            this.m_LastError = string.Empty;
            if (Application.isPlaying)
            {
                this.TryInitialize(out _);
            }
        }

        /// <summary>
        /// Saturn Scene Builderが専用benchmark Camera Rigを配線します。
        /// </summary>
        /// <param name="benchmarkCameraRig">Large Resident比較中だけ通常ショーCameraを差し替えるRig。nullなら通常再生だけを許可します。</param>
        public void ConfigureBenchmarkCameraRig(SaturnBenchmarkCameraRig benchmarkCameraRig)
        {
            this.EndBenchmark();
            this.m_BenchmarkCameraRig = benchmarkCameraRig;
        }

        /// <summary>
        /// Authoring Assetを一度だけ不変Core定義へ変換します。
        /// </summary>
        /// <param name="error">失敗時の日本語理由。成功時は空文字列です。</param>
        /// <returns>純粋Evaluatorを使える状態まで到達した場合はtrueです。</returns>
        public bool TryInitialize(out string error)
        {
            error = string.Empty;
            if (this.m_HasInitialized)
            {
                return true;
            }

            if (this.m_DefinitionAsset == null)
            {
                return this.Fail("SaturnDemoDefinitionAssetが未設定です。", out error);
            }

            if (!this.m_DefinitionAsset.TryCreateCoreDefinition(out SaturnDemoDefinition definition, out string definitionError))
            {
                return this.Fail(definitionError, out error);
            }

            this.m_Definition = definition;
            if (!TimeScale.TryParse(this.m_PlaybackRate, out this.m_PlaybackTimeScale))
            {
                return this.Fail("PlaybackRateを固定小数点値として解釈できません。", out error);
            }

            this.m_HasInitialized = true;
            this.m_CurrentSequenceTime = Duration.Zero;
            this.m_PreviousSequenceTime = Duration.Zero;
            this.m_MacroRingController?.SetVisible(true);
            if (this.m_RingRenderer != null)
            {
                this.m_RingRenderer.TryInitialize(out _);
            }

            this.m_LastError = string.Empty;
            return true;
        }

        /// <summary>
        /// 新しい前進再生を開始します。開始時刻の通信キューは1回だけ発火できます。
        /// </summary>
        /// <param name="sequenceTime">開始するショー時刻（秒）。範囲外は0〜ショー尺へクランプします。</param>
        /// <returns>有効なFrameStateを適用できた場合はtrueです。</returns>
        public bool BeginPlayback(double sequenceTime = 0.0)
        {
            return TryConvertSequenceTime(sequenceTime, out Duration fixedTime) &&
                this.BeginPlayback(fixedTime);
        }

        /// <summary>固定精度のショー時刻から新しい前進再生を開始します。</summary>
        public bool BeginPlayback(Duration sequenceTime)
        {
            this.EndBenchmark();
            if (!this.TryInitialize(out _))
            {
                return false;
            }

            if (!this.ApplySequenceTime(sequenceTime, true, PresentationApplyMode.BeginPlayback))
            {
                return false;
            }

            this.m_IsPlaying = true;
            return true;
        }

        /// <summary>
        /// 指定時刻へseekし、字幕・立ち絵・BGMだけを同期します。通信WAVは再発火しません。
        /// </summary>
        /// <param name="sequenceTime">seek先のショー時刻（秒）。範囲外は0〜ショー尺へクランプします。</param>
        /// <returns>有効なFrameStateを適用できた場合はtrueです。</returns>
        public bool SeekAndEvaluate(double sequenceTime)
        {
            return TryConvertSequenceTime(sequenceTime, out Duration fixedTime) &&
                this.SeekAndEvaluate(fixedTime);
        }

        /// <summary>固定精度のショー時刻へseekします。</summary>
        public bool SeekAndEvaluate(Duration sequenceTime)
        {
            this.ExitBenchmarkIfActive();
            if (!this.TryInitialize(out _))
            {
                return false;
            }

            this.m_IsPlaying = false;
            return this.ApplySequenceTime(sequenceTime, false, PresentationApplyMode.Seek);
        }

        /// <summary>
        /// Runtimeテストやcaptureが再生状態を変えず、指定時刻を明示した前進／逆順意味で評価するフックです。
        /// </summary>
        /// <param name="sequenceTime">評価するショー時刻（秒）。範囲外は0〜ショー尺へクランプします。</param>
        /// <param name="isForwardPlayback">実時間の前進再生ならtrue。seek・逆順・captureはfalseです。</param>
        /// <returns>有効なFrameStateを適用できた場合はtrueです。</returns>
        public bool EvaluateSequenceTime(double sequenceTime, bool isForwardPlayback)
        {
            return TryConvertSequenceTime(sequenceTime, out Duration fixedTime) &&
                this.EvaluateSequenceTime(fixedTime, isForwardPlayback);
        }

        /// <summary>固定精度のショー時刻を明示した再現可能な評価フックです。</summary>
        public bool EvaluateSequenceTime(Duration sequenceTime, bool isForwardPlayback)
        {
            // 通常のcapture／テスト評価では再生を止めず、benchmark中だけCamera Rigを復帰します。
            this.ExitBenchmarkIfActive();
            if (!this.TryInitialize(out _))
            {
                return false;
            }

            return this.ApplySequenceTime(sequenceTime, isForwardPlayback, PresentationApplyMode.Evaluate);
        }

        /// <inheritdoc />
        public bool TryPrepareBenchmark(
            OmniBenchmarkRequest request,
            out OmniBenchmarkSceneDescriptor descriptor,
            out string rejectionReason)
        {
            descriptor = default;
            rejectionReason = string.Empty;
            this.EndBenchmark();
            if (!this.TryInitialize(out string initializationError))
            {
                rejectionReason = string.IsNullOrWhiteSpace(initializationError)
                    ? "saturn-core-initialization-failed"
                    : initializationError;
                return false;
            }

            if (!IsSupportedBenchmarkKind(request.BenchmarkKind))
            {
                rejectionReason = "unsupported-saturn-benchmark-kind";
                return false;
            }

            if (!TryMapCullingMode(request.CullingMode, this.m_RingRenderer == null ? SaturnRingCullingMode.Omni : this.m_RingRenderer.CullingMode, out SaturnRingCullingMode cullingMode) ||
                !TryMapResidencyMode(request.ResidencyMode, this.m_RingRenderer == null ? SaturnRingResidencyMode.Resident : this.m_RingRenderer.ResidencyMode, out SaturnRingResidencyMode residencyMode))
            {
                rejectionReason = "unsupported-saturn-benchmark-mode";
                return false;
            }

            if (request.BenchmarkKind == OmniBenchmarkKind.SaturnLargeResident && residencyMode != SaturnRingResidencyMode.Resident)
            {
                rejectionReason = "large-requires-resident";
                return false;
            }

            if (request.BenchmarkKind == OmniBenchmarkKind.SaturnStreaming)
            {
                residencyMode = SaturnRingResidencyMode.Streaming;
            }

            if (RequiresDedicatedBenchmarkCamera(request))
            {
                if (this.m_BenchmarkCameraRig == null)
                {
                    rejectionReason = "benchmark-camera-rig-missing";
                    return false;
                }

                if (!this.m_BenchmarkCameraRig.TryEnterBenchmark(out string cameraError))
                {
                    rejectionReason = string.IsNullOrWhiteSpace(cameraError)
                        ? "benchmark-camera-rig-rejected"
                        : cameraError;
                    return false;
                }
            }
            else
            {
                this.m_BenchmarkCameraRig?.ExitBenchmark();
            }

            this.m_RingRenderer?.SetCullingMode(cullingMode);
            this.m_RingRenderer?.SetResidencyMode(residencyMode);
            this.m_BenchmarkRequest = request;
            this.m_HasBenchmarkRequest = true;
            double sequenceTime = ResolveBenchmarkSequenceTime(request);
            if (!this.ApplySequenceTime(sequenceTime, false, PresentationApplyMode.Seek))
            {
                rejectionReason = "saturn-sequence-evaluation-failed";
                this.EndBenchmark();
                return false;
            }

            this.m_RingRenderer?.PumpDerivedCaches();
            if (!this.TryGetBenchmarkDescriptor(out descriptor, out string descriptorReason))
            {
                rejectionReason = string.IsNullOrWhiteSpace(descriptorReason)
                    ? "saturn-benchmark-descriptor-unavailable"
                    : descriptorReason;
                this.EndBenchmark();
                return false;
            }

            return true;
        }

        /// <inheritdoc />
        public OmniBenchmarkCounters CaptureBenchmarkCounters()
        {
            SaturnRingRuntimeCounters counters = this.m_RingRenderer == null
                ? SaturnRingRuntimeCounters.Empty
                : this.m_RingRenderer.CaptureBenchmarkRuntimeCounters(true);
            return new OmniBenchmarkCounters(
                counters.CullingCandidateCount,
                counters.FrustumVisibleCount,
                counters.VisibleInstanceCount,
                counters.OmniRejectedCount,
                counters.InstanceWriteCount,
                counters.DrawCommandCount,
                counters.EpochRebuildCount,
                counters.FailOpenCount,
                counters.StaleViewContextCount,
                counters.IndeterminateShellRelationCount);
        }

        /// <inheritdoc />
        public bool TryGetBenchmarkDescriptor(
            out OmniBenchmarkSceneDescriptor descriptor,
            out string rejectionReason)
        {
            rejectionReason = string.Empty;
            if (!this.m_HasBenchmarkRequest)
            {
                rejectionReason = "benchmark-request-not-prepared";
                descriptor = this.CreateUnavailableBenchmarkDescriptor(rejectionReason);
                return false;
            }

            this.m_RingRenderer?.PumpDerivedCaches();
            descriptor = this.CreateBenchmarkDescriptor(this.m_BenchmarkRequest);
            return true;
        }

        /// <inheritdoc />
        public void BeginBenchmarkSampleFrame()
        {
            if (!this.m_HasBenchmarkRequest)
            {
                return;
            }

            this.m_RingRenderer?.PumpDerivedCaches();
            this.m_RingRenderer?.BeginBenchmarkSampleFrame();
        }

        /// <inheritdoc />
        public bool TryDriveBenchmarkSequence(
            OmniBenchmarkRequest request,
            int sampleIndex,
            int sampleCount,
            out double sequenceTimeSeconds,
            out string rejectionReason)
        {
            sequenceTimeSeconds = 0.0;
            rejectionReason = string.Empty;
            if (!this.m_HasBenchmarkRequest)
            {
                rejectionReason = "benchmark-request-not-prepared";
                return false;
            }

            if (!TryResolveBenchmarkSampleSequenceTime(
                request,
                sampleIndex,
                sampleCount,
                out double requestedSequenceTime))
            {
                rejectionReason = "benchmark-sample-sequence-time-invalid";
                return false;
            }

            if (!this.ApplySequenceTime(requestedSequenceTime, false, PresentationApplyMode.Seek))
            {
                rejectionReason = "saturn-sequence-evaluation-failed";
                return false;
            }

            this.m_RingRenderer?.PumpDerivedCaches();
            sequenceTimeSeconds = this.CurrentSequenceTime;
            if (!double.IsFinite(sequenceTimeSeconds))
            {
                rejectionReason = "benchmark-sample-sequence-time-nonfinite";
                return false;
            }

            return true;
        }

        /// <inheritdoc />
        public void EndBenchmark()
        {
            this.m_IsPlaying = false;
            this.m_HasBenchmarkRequest = false;
            this.m_BenchmarkRequest = default;
            this.m_BenchmarkCameraRig?.ExitBenchmark();
        }

        /// <summary>
        /// benchmark要求または専用Camera Rigが有効な場合だけbenchmark状態を終了します。
        /// </summary>
        /// <remarks>
        /// <see cref="EvaluateSequenceTime"/> は通常再生の状態を保持する公開契約のため、
        /// 常時 <see cref="EndBenchmark"/> を呼び出してはいけません。
        /// </remarks>
        private void ExitBenchmarkIfActive()
        {
            if (this.m_HasBenchmarkRequest ||
                (this.m_BenchmarkCameraRig != null && this.m_BenchmarkCameraRig.IsBenchmarkActive))
            {
                this.EndBenchmark();
            }
        }

        private bool ApplySequenceTime(double sequenceTime, bool isForwardPlayback, PresentationApplyMode presentationApplyMode)
        {
            return TryConvertSequenceTime(sequenceTime, out Duration fixedTime) &&
                this.ApplySequenceTime(fixedTime, isForwardPlayback, presentationApplyMode);
        }

        private bool ApplySequenceTime(Duration sequenceTime, bool isForwardPlayback, PresentationApplyMode presentationApplyMode)
        {
            if (!this.TryClampSequenceTime(sequenceTime, out Duration clampedSequenceTime))
            {
                this.m_LastError = "SequenceTimeを固定小数点範囲へクランプできません。";
                return false;
            }

            SaturnFrameState frameState = SaturnSequenceEvaluator.Evaluate(
                this.m_Definition,
                new SaturnSequenceTime(clampedSequenceTime));
            if (!frameState.IsValid)
            {
                this.m_LastError = "SaturnSequenceEvaluatorが有効なFrameStateを返しませんでした。";
                return false;
            }

            Duration previousSequenceTime = this.m_CurrentSequenceTime;
            this.m_MacroRingController?.Apply(in frameState);
            this.m_RingRenderer?.ApplyFrame(in frameState);
            if (!previousSequenceTime.TryToSeconds(out double previousSeconds) ||
                !clampedSequenceTime.TryToSeconds(out double sequenceSeconds))
            {
                this.m_LastError = "Presentation境界へSequenceTimeを変換できません。";
                return false;
            }

            this.ApplyPresentation(previousSeconds, sequenceSeconds, isForwardPlayback, presentationApplyMode);
            this.m_PreviousSequenceTime = previousSequenceTime;
            this.m_CurrentSequenceTime = clampedSequenceTime;
            this.m_CurrentFrameState = frameState;
            this.m_LastError = string.Empty;
            return true;
        }

        private void ApplyPresentation(
            double previousSequenceTime,
            double sequenceTime,
            bool isForwardPlayback,
            PresentationApplyMode presentationApplyMode)
        {
            if (this.m_PresentationController == null)
            {
                return;
            }

            switch (presentationApplyMode)
            {
                case PresentationApplyMode.BeginPlayback:
                    this.m_PresentationController.BeginNewPlayback(sequenceTime);
                    break;
                case PresentationApplyMode.Seek:
                    this.m_PresentationController.SeekAndEvaluate(sequenceTime);
                    break;
                default:
                    this.m_PresentationController.Evaluate(previousSequenceTime, sequenceTime, isForwardPlayback);
                    break;
            }
        }

        private bool TryClampSequenceTime(Duration sequenceTime, out Duration clampedSequenceTime)
        {
            clampedSequenceTime = Duration.Zero;
            if (this.m_Definition == null)
            {
                return false;
            }

            clampedSequenceTime = sequenceTime < Duration.Zero
                ? Duration.Zero
                : sequenceTime > this.m_Definition.Show.Duration
                    ? this.m_Definition.Show.Duration
                    : sequenceTime;
            return true;
        }

        private static bool TryConvertSequenceTime(double sequenceTime, out Duration result)
        {
            result = Duration.Zero;
            return double.IsFinite(sequenceTime) && Duration.TryFromSeconds(sequenceTime, out result);
        }

        private bool Fail(string reason, out string error)
        {
            this.m_LastError = string.IsNullOrWhiteSpace(reason) ? "Saturn Directorの初期化に失敗しました。" : reason;
            error = this.m_LastError;
            return false;
        }

        private static bool IsSupportedBenchmarkKind(OmniBenchmarkKind benchmarkKind)
        {
            return benchmarkKind == OmniBenchmarkKind.Unspecified ||
                benchmarkKind == OmniBenchmarkKind.SaturnStandard ||
                benchmarkKind == OmniBenchmarkKind.SaturnLargeResident ||
                benchmarkKind == OmniBenchmarkKind.SaturnStreaming;
        }

        private static bool TryMapCullingMode(
            OmniBenchmarkCullingMode benchmarkMode,
            SaturnRingCullingMode currentMode,
            out SaturnRingCullingMode cullingMode)
        {
            cullingMode = currentMode;
            switch (benchmarkMode)
            {
                case OmniBenchmarkCullingMode.Unspecified:
                    return true;
                case OmniBenchmarkCullingMode.AllResidentVisible:
                    cullingMode = SaturnRingCullingMode.AllResidentVisible;
                    return true;
                case OmniBenchmarkCullingMode.FrustumOnly:
                    cullingMode = SaturnRingCullingMode.FrustumOnly;
                    return true;
                case OmniBenchmarkCullingMode.Omni:
                    cullingMode = SaturnRingCullingMode.Omni;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryMapResidencyMode(
            OmniBenchmarkResidencyMode benchmarkMode,
            SaturnRingResidencyMode currentMode,
            out SaturnRingResidencyMode residencyMode)
        {
            residencyMode = currentMode;
            switch (benchmarkMode)
            {
                case OmniBenchmarkResidencyMode.Unspecified:
                    return true;
                case OmniBenchmarkResidencyMode.Resident:
                    residencyMode = SaturnRingResidencyMode.Resident;
                    return true;
                case OmniBenchmarkResidencyMode.Streaming:
                    residencyMode = SaturnRingResidencyMode.Streaming;
                    return true;
                default:
                    return false;
            }
        }

        private static double ResolveBenchmarkSequenceTime(OmniBenchmarkRequest request)
        {
            if (request.BenchmarkKind == OmniBenchmarkKind.SaturnStreaming && request.HasStreamingRange)
            {
                return request.StreamingStartSequenceTimeSeconds;
            }

            if (request.HasSequenceTime)
            {
                return request.SequenceTimeSeconds;
            }

            return request.BenchmarkKind == OmniBenchmarkKind.SaturnLargeResident
                ? LargeResidentDefaultSequenceTime
                : request.BenchmarkKind == OmniBenchmarkKind.SaturnStreaming
                    ? StreamingDefaultStartSequenceTime
                    : 0.0;
        }

        private static bool RequiresDedicatedBenchmarkCamera(OmniBenchmarkRequest request)
        {
            return request.BenchmarkKind == OmniBenchmarkKind.SaturnLargeResident;
        }

        private static bool TryResolveBenchmarkSampleSequenceTime(
            OmniBenchmarkRequest request,
            int sampleIndex,
            int sampleCount,
            out double sequenceTimeSeconds)
        {
            sequenceTimeSeconds = 0.0;
            if (sampleIndex < 0 || sampleCount <= 0 || sampleIndex >= sampleCount)
            {
                return false;
            }

            if (request.BenchmarkKind == OmniBenchmarkKind.SaturnStreaming && !request.HasStreamingRange)
            {
                request = new OmniBenchmarkRequest(
                    request.RequestedScene,
                    request.BenchmarkKind,
                    request.CullingMode,
                    request.ResidencyMode,
                    request.SequenceTimeSeconds,
                    request.HasSequenceTime,
                    StreamingDefaultStartSequenceTime,
                    StreamingDefaultEndSequenceTime,
                    true,
                    request.WarmupFrames,
                    request.SampleFrames);
            }

            if (OmniPerformanceBenchmarkRunner.TryResolveRequestedSampleSequenceTime(
                request,
                sampleIndex,
                sampleCount,
                out sequenceTimeSeconds))
            {
                return true;
            }

            sequenceTimeSeconds = ResolveBenchmarkSequenceTime(request);
            return double.IsFinite(sequenceTimeSeconds);
        }

        private OmniBenchmarkSceneDescriptor CreateUnavailableBenchmarkDescriptor(string reason)
        {
            return new OmniBenchmarkSceneDescriptor(
                this.m_RingRenderer == null ? "MacroOnly" : this.m_RingRenderer.BackendName,
                this.m_Definition == null ? string.Empty : this.m_Definition.ContentFingerprint.ToString("X16"),
                false,
                reason);
        }

        private OmniBenchmarkSceneDescriptor CreateBenchmarkDescriptor(OmniBenchmarkRequest request)
        {
            SaturnRingRenderer ringRenderer = this.m_RingRenderer;
            SaturnRingCullingMode cullingMode = ringRenderer == null
                ? SaturnRingCullingMode.Omni
                : ringRenderer.CullingMode;
            SaturnRingResidencyMode residencyMode = ringRenderer == null
                ? SaturnRingResidencyMode.Resident
                : ringRenderer.ResidencyMode;
            bool validForComparison = ringRenderer != null &&
                ringRenderer.IsValidForComparison &&
                cullingMode != SaturnRingCullingMode.AllResidentVisible &&
                (residencyMode != SaturnRingResidencyMode.Streaming || ringRenderer.IsTrueStreamingBackend) &&
                (request.BenchmarkKind != OmniBenchmarkKind.SaturnLargeResident ||
                    (this.m_Definition != null && this.m_Definition.ResidentParticleCount == 1000000));
            string invalidReason = this.ResolveComparisonInvalidReason(
                cullingMode,
                residencyMode,
                request.BenchmarkKind,
                validForComparison);

            if (validForComparison && RequiresDedicatedBenchmarkCamera(request) &&
                (this.m_BenchmarkCameraRig == null || !this.m_BenchmarkCameraRig.IsBenchmarkActive))
            {
                validForComparison = false;
                invalidReason = "benchmark-camera-rig-not-active";
            }

            if (validForComparison && RequiresDedicatedBenchmarkCamera(request) &&
                cullingMode == SaturnRingCullingMode.Omni)
            {
                if (!ringRenderer.TryGetOmniCandidatePreflight(
                    out long candidateCount,
                    out long residentCount,
                    out string preflightReason))
                {
                    validForComparison = false;
                    invalidReason = string.IsNullOrWhiteSpace(preflightReason)
                        ? "omni-candidate-preflight-unavailable"
                        : preflightReason;
                }
                else if (candidateCount > residentCount / 2L)
                {
                    validForComparison = false;
                    invalidReason = "omni-candidate-preflight-exceeds-half-resident";
                }
            }

            return new OmniBenchmarkSceneDescriptor(
                ringRenderer == null ? "MacroOnly" : ringRenderer.BackendName,
                this.m_Definition == null ? string.Empty : this.m_Definition.ContentFingerprint.ToString("X16"),
                validForComparison,
                invalidReason);
        }

        private string ResolveComparisonInvalidReason(
            SaturnRingCullingMode cullingMode,
            SaturnRingResidencyMode residencyMode,
            OmniBenchmarkKind benchmarkKind,
            bool validForComparison)
        {
            if (validForComparison)
            {
                return string.Empty;
            }

            if (cullingMode == SaturnRingCullingMode.AllResidentVisible)
            {
                return "diagnostic-all-resident-visible";
            }

            if (residencyMode == SaturnRingResidencyMode.Streaming &&
                (this.m_RingRenderer == null || !this.m_RingRenderer.IsTrueStreamingBackend))
            {
                return "streaming-backend-not-materialized";
            }

            if (benchmarkKind == OmniBenchmarkKind.SaturnLargeResident &&
                (this.m_Definition == null || this.m_Definition.ResidentParticleCount != 1000000))
            {
                return "large-resident-count-mismatch";
            }

            if (this.m_RingRenderer == null)
            {
                return "meso-brg-renderer-missing";
            }

            if (this.m_RingRenderer.IsEpochFallbackActive)
            {
                return "epoch-rebuild-fallback-active";
            }

            return "brg-backend-not-active";
        }

        private enum PresentationApplyMode
        {
            Evaluate,
            Seek,
            BeginPlayback,
        }
    }
}
