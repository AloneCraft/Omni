using System;

namespace Omni.Diagnostics{
    /// <summary>
    /// 性能計測が対象とするコンテンツ種別を表します。
    /// </summary>
    public enum OmniBenchmarkKind{
        /// <summary>シーン固有の計測種別が未指定です。</summary>
        Unspecified,

        /// <summary>Galaxyの画像・性能回帰計測です。</summary>
        GalaxyRegression,

        /// <summary>Scaleシーンの性能計測です。</summary>
        Scale,

        /// <summary>TerminalSceneの性能計測です。</summary>
        Terminal,

        /// <summary>Saturn Standard 180秒ショーの計測です。</summary>
        SaturnStandard,

        /// <summary>Saturn LargeのResident 100万粒子計測です。</summary>
        SaturnLargeResident,

        /// <summary>Saturnの固定時刻列Streaming計測です。</summary>
        SaturnStreaming,
    }

    /// <summary>
    /// ベンチマーク中に適用する粒子カリング方式を表します。
    /// </summary>
    public enum OmniBenchmarkCullingMode{
        /// <summary>シーン固有の既定値を使用します。</summary>
        Unspecified,

        /// <summary>通常の錐台判定だけを使用します。</summary>
        FrustumOnly,

        /// <summary>Omniの時間窓セル・shell判定を使用します。</summary>
        Omni,

        /// <summary>Resident全件を表示する診断専用方式です。</summary>
        AllResidentVisible,
    }

    /// <summary>
    /// ベンチマーク中に適用する粒子常駐方式を表します。
    /// </summary>
    public enum OmniBenchmarkResidencyMode{
        /// <summary>シーン固有の既定値を使用します。</summary>
        Unspecified,

        /// <summary>全対象粒子を常駐させます。</summary>
        Resident,

        /// <summary>時刻窓に応じて粒子資源をストリーミングします。</summary>
        Streaming,
    }

    /// <summary>
    /// Runnerが計測開始前にシーンへ一度だけ渡す、不変のベンチマーク要求です。
    /// </summary>
    /// <remarks>
    /// この値はコマンドラインを正規化したスナップショットです。Scene Controllerは
    /// <see cref="IOmniBenchmarkSceneController.TryPrepareBenchmark"/>内でのみ適用し、
    /// warmup以降に設定を変更してはなりません。
    /// </remarks>
    public readonly struct OmniBenchmarkRequest{
        /// <summary>コマンドラインから要求されたシーン名です。</summary>
        public string RequestedScene{get;}

        /// <summary>測定種別です。</summary>
        public OmniBenchmarkKind BenchmarkKind{get;}

        /// <summary>比較対象となるカリング方式です。</summary>
        public OmniBenchmarkCullingMode CullingMode{get;}

        /// <summary>比較対象となる常駐方式です。</summary>
        public OmniBenchmarkResidencyMode ResidencyMode{get;}

        /// <summary>固定評価時刻（秒）です。<see cref="HasSequenceTime"/>がfalseなら未指定です。</summary>
        public double SequenceTimeSeconds{get;}

        /// <summary>固定評価時刻が有限値として指定された場合にtrueです。</summary>
        public bool HasSequenceTime{get;}

        /// <summary>Streaming評価の開始時刻（秒）です。<see cref="HasStreamingRange"/>がfalseなら未指定です。</summary>
        public double StreamingStartSequenceTimeSeconds{get;}

        /// <summary>Streaming評価の終了時刻（秒）です。<see cref="HasStreamingRange"/>がfalseなら未指定です。</summary>
        public double StreamingEndSequenceTimeSeconds{get;}

        /// <summary>有限かつ昇順のStreaming時刻範囲が指定された場合にtrueです。</summary>
        public bool HasStreamingRange{get;}

        /// <summary>採取前に評価するwarmupフレーム数です。</summary>
        public int WarmupFrames{get;}

        /// <summary>採取するフレーム数です。</summary>
        public int SampleFrames{get;}

        /// <summary>診断専用のカリング方式かを返します。</summary>
        public bool IsDiagnosticOnly{
            get{
                return this.CullingMode==OmniBenchmarkCullingMode.AllResidentVisible;
            }
        }

        /// <summary>
        /// 不変のベンチマーク要求を作成します。
        /// </summary>
        /// <param name="requestedScene">要求シーン名。nullは空文字列へ正規化します。</param>
        /// <param name="benchmarkKind">計測種別です。</param>
        /// <param name="cullingMode">カリング方式です。</param>
        /// <param name="residencyMode">常駐方式です。</param>
        /// <param name="sequenceTimeSeconds">固定評価時刻です。</param>
        /// <param name="hasSequenceTime">固定評価時刻を使用する場合はtrueです。</param>
        /// <param name="streamingStartSequenceTimeSeconds">Streaming開始時刻です。</param>
        /// <param name="streamingEndSequenceTimeSeconds">Streaming終了時刻です。</param>
        /// <param name="hasStreamingRange">Streaming時刻範囲を使用する場合はtrueです。</param>
        /// <param name="warmupFrames">warmupフレーム数です。</param>
        /// <param name="sampleFrames">採取フレーム数です。</param>
        public OmniBenchmarkRequest(
            string requestedScene,
            OmniBenchmarkKind benchmarkKind,
            OmniBenchmarkCullingMode cullingMode,
            OmniBenchmarkResidencyMode residencyMode,
            double sequenceTimeSeconds,
            bool hasSequenceTime,
            double streamingStartSequenceTimeSeconds,
            double streamingEndSequenceTimeSeconds,
            bool hasStreamingRange,
            int warmupFrames,
            int sampleFrames){
            this.RequestedScene=NormalizeString(requestedScene);
            this.BenchmarkKind=benchmarkKind;
            this.CullingMode=cullingMode;
            this.ResidencyMode=residencyMode;
            this.HasSequenceTime=hasSequenceTime&&IsFinite(sequenceTimeSeconds);
            this.SequenceTimeSeconds=this.HasSequenceTime?sequenceTimeSeconds:0.0;
            this.HasStreamingRange=hasStreamingRange&&
                IsFinite(streamingStartSequenceTimeSeconds)&&
                IsFinite(streamingEndSequenceTimeSeconds)&&
                streamingStartSequenceTimeSeconds<=streamingEndSequenceTimeSeconds;
            this.StreamingStartSequenceTimeSeconds=this.HasStreamingRange?
                streamingStartSequenceTimeSeconds:0.0;
            this.StreamingEndSequenceTimeSeconds=this.HasStreamingRange?
                streamingEndSequenceTimeSeconds:0.0;
            this.WarmupFrames=warmupFrames<0?0:warmupFrames;
            this.SampleFrames=sampleFrames<0?0:sampleFrames;
        }

        private static bool IsFinite(double value){
            return !double.IsNaN(value)&&!double.IsInfinity(value);
        }

        private static string NormalizeString(string value){
            return value??string.Empty;
        }
    }

    /// <summary>
    /// シーンが確定した描画backendと比較可能性をRunnerへ返す不変の記述子です。
    /// </summary>
    public readonly struct OmniBenchmarkSceneDescriptor{
        /// <summary>実際に使用する描画backend名です。例: BRG、MacroOnly、Fallback。</summary>
        public string Backend{get;}

        /// <summary>同一のDefinition、Seed、アセット内容から計算した固定fingerprintです。</summary>
        public string ContentFingerprint{get;}

        /// <summary>シーン側の前提が比較可能ならtrueです。</summary>
        public bool ValidForComparison{get;}

        /// <summary>比較不能な場合の機械可読な理由です。比較可能なら空文字列です。</summary>
        public string ComparisonInvalidReason{get;}

        /// <summary>
        /// シーン記述子を作成します。
        /// </summary>
        /// <param name="backend">実際の描画backend名です。</param>
        /// <param name="contentFingerprint">固定コンテンツのfingerprintです。</param>
        /// <param name="validForComparison">シーン固有の比較可能性です。</param>
        /// <param name="comparisonInvalidReason">比較不能理由です。</param>
        public OmniBenchmarkSceneDescriptor(
            string backend,
            string contentFingerprint,
            bool validForComparison,
            string comparisonInvalidReason){
            this.Backend=NormalizeString(backend);
            this.ContentFingerprint=NormalizeString(contentFingerprint);
            this.ValidForComparison=validForComparison;
            this.ComparisonInvalidReason=NormalizeString(comparisonInvalidReason);
        }

        private static string NormalizeString(string value){
            return value??string.Empty;
        }
    }

    /// <summary>
    /// シーンが各採取フレームで返す、累積ではないカリング・描画カウンターです。
    /// </summary>
    /// <remarks>
    /// 実装側はこの値をallocationなしで取得できるようにし、使用しない値は0を返します。
    /// すべての値はそのフレームの実値であり、前フレームから加算してはいけません。
    /// </remarks>
    public readonly struct OmniBenchmarkCounters{
        /// <summary>詳細判定に渡した候補粒子数です。</summary>
        public long CullingCandidateCount{get;}

        /// <summary>通常の錐台判定を通過した粒子数です。</summary>
        public long FrustumVisibleCount{get;}

        /// <summary>最終的に可視と判定した粒子数です。</summary>
        public long VisibleInstanceCount{get;}

        /// <summary>Omni追加判定で除外した粒子数です。</summary>
        public long OmniRejectedCount{get;}

        /// <summary>カリング候補ワーキングセットへ書き込んだinstance slot数です。最終可視ID数は<see cref="VisibleInstanceCount"/>を使います。</summary>
        public long InstanceWriteCount{get;}

        /// <summary>提出したdraw command数です。</summary>
        public long DrawCommandCount{get;}

        /// <summary>このフレームに完了したepoch索引再構築数です。</summary>
        public long EpochRebuildCount{get;}

        /// <summary>非有限値等によりfail-openした判定数です。</summary>
        public long FailOpenCount{get;}

        /// <summary>staleなview contextを検出した回数です。</summary>
        public long StaleViewContextCount{get;}

        /// <summary>shell関係がIndeterminateとなった回数です。</summary>
        public long IndeterminateShellRelationCount{get;}

        /// <summary>
        /// フレーム単位のベンチマークカウンターを作成します。
        /// </summary>
        public OmniBenchmarkCounters(
            long cullingCandidateCount,
            long frustumVisibleCount,
            long visibleInstanceCount,
            long omniRejectedCount,
            long instanceWriteCount,
            long drawCommandCount,
            long epochRebuildCount,
            long failOpenCount,
            long staleViewContextCount,
            long indeterminateShellRelationCount){
            this.CullingCandidateCount=ClampNonNegative(cullingCandidateCount);
            this.FrustumVisibleCount=ClampNonNegative(frustumVisibleCount);
            this.VisibleInstanceCount=ClampNonNegative(visibleInstanceCount);
            this.OmniRejectedCount=ClampNonNegative(omniRejectedCount);
            this.InstanceWriteCount=ClampNonNegative(instanceWriteCount);
            this.DrawCommandCount=ClampNonNegative(drawCommandCount);
            this.EpochRebuildCount=ClampNonNegative(epochRebuildCount);
            this.FailOpenCount=ClampNonNegative(failOpenCount);
            this.StaleViewContextCount=ClampNonNegative(staleViewContextCount);
            this.IndeterminateShellRelationCount=ClampNonNegative(indeterminateShellRelationCount);
        }

        private static long ClampNonNegative(long value){
            return value<0L?0L:value;
        }
    }

    /// <summary>
    /// Benchmark Runnerからシーン固有の設定・実測カウンターを取得する公開契約です。
    /// </summary>
    /// <remarks>
    /// Saturnなどのシーンは、このインターフェースを実装する単一の<see cref="UnityEngine.MonoBehaviour"/>
    /// をScene内へ置きます。Runnerはwarmup前に一度だけ要求を渡し、採取フレームごとに
    /// <see cref="CaptureBenchmarkCounters"/>を呼びます。
    /// </remarks>
    public interface IOmniBenchmarkSceneController{
        /// <summary>
        /// 計測開始前に要求を適用し、実際に成立したbackend・content情報を返します。
        /// </summary>
        /// <param name="request">不変のベンチマーク要求です。</param>
        /// <param name="descriptor">適用後の不変シーン記述子です。</param>
        /// <param name="rejectionReason">適用不能な場合の機械可読な理由です。</param>
        /// <returns>要求を計測前に完全適用できた場合はtrueです。</returns>
        bool TryPrepareBenchmark(
            OmniBenchmarkRequest request,
            out OmniBenchmarkSceneDescriptor descriptor,
            out string rejectionReason);

        /// <summary>
        /// 現フレームのカリング・描画カウンターをallocationなしで返します。
        /// </summary>
        /// <returns>現フレームの実測カウンターです。</returns>
        OmniBenchmarkCounters CaptureBenchmarkCounters();
    }

    /// <summary>
    /// warmup後や採取フレームの開始時に、実際に成立している描画backendと比較可能性を再取得する任意契約です。
    /// </summary>
    /// <remarks>
    /// <see cref="IOmniBenchmarkSceneController"/>の初回準備時点では、非同期の派生キャッシュやCamera別BRG viewが
    /// まだ準備中であることがあります。Runnerはこの任意契約を実装したControllerに対してだけ、設定を変更せず
    /// 実状態を再照会します。準備未完了を比較可能として返してはいけません。
    /// </remarks>
    public interface IOmniBenchmarkDescriptorProvider{
        /// <summary>
        /// 現在の不変コンテンツと実backendから、比較可能性を再計算します。
        /// </summary>
        /// <param name="descriptor">成功時の現在のScene記述子。失敗時は比較不能な値を返します。</param>
        /// <param name="rejectionReason">再照会不能な場合の機械可読な理由。成功時は空文字列です。</param>
        /// <returns>記述子を安全に取得できた場合はtrueです。</returns>
        bool TryGetBenchmarkDescriptor(
            out OmniBenchmarkSceneDescriptor descriptor,
            out string rejectionReason);
    }

    /// <summary>
    /// 採取フレームの開始境界で、シーン側の累積診断値を差分計測用に固定する任意契約です。
    /// </summary>
    /// <remarks>
    /// RunnerはSequence Driverを呼んだ直後にこのメソッドを一度だけ呼び、EndOfFrameの
    /// <see cref="IOmniBenchmarkSceneController.CaptureBenchmarkCounters"/>までを一標本とします。
    /// </remarks>
    public interface IOmniBenchmarkSampleFrameController{
        /// <summary>
        /// 次の一採取フレームのカウンター基準値を固定します。
        /// </summary>
        void BeginBenchmarkSampleFrame();
    }

    /// <summary>
    /// 固定SequenceTimeまたはStreamingの時刻列を、採取フレーム単位で適用する任意契約です。
    /// </summary>
    /// <remarks>
    /// 時刻適用はRunnerが採取フレーム開始時にだけ要求します。実装はseekとして評価し、音声などの
    /// 前進副作用を発火してはいけません。
    /// </remarks>
    public interface IOmniBenchmarkSequenceDriver{
        /// <summary>
        /// 指定標本のSequenceTimeをSceneへ適用します。
        /// </summary>
        /// <param name="request">開始前に固定したベンチマーク要求です。</param>
        /// <param name="sampleIndex">0始まりの採取標本番号です。</param>
        /// <param name="sampleCount">採取予定総数。1以上です。</param>
        /// <param name="sequenceTimeSeconds">実際に適用できた有限のSequenceTime（秒）です。</param>
        /// <param name="rejectionReason">適用不能な場合の機械可読な理由。成功時は空文字列です。</param>
        /// <returns>指定時刻を安全に適用できた場合はtrueです。</returns>
        bool TryDriveBenchmarkSequence(
            OmniBenchmarkRequest request,
            int sampleIndex,
            int sampleCount,
            out double sequenceTimeSeconds,
            out string rejectionReason);
    }

    /// <summary>
    /// ベンチマークの完走・中断・Runner破棄時に、Scene固有の一時構成を復帰する任意契約です。
    /// </summary>
    /// <remarks>
    /// 実装は複数回呼ばれても安全でなければなりません。既存Scene Controllerは本契約を実装しなくても、
    /// Runnerとの互換性を維持します。
    /// </remarks>
    public interface IOmniBenchmarkCompletionController
    {
        /// <summary>
        /// ベンチマーク用に一時変更したCamera、再生状態、その他のScene構成を通常状態へ復帰します。
        /// </summary>
        void EndBenchmark();
    }
}
