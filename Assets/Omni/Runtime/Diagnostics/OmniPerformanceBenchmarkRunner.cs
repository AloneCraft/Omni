using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Diagnostics{
    /// <summary>
    /// コマンドラインで明示したPlayerだけで動作し、フレーム時間とOmniマーカーをJSONへ保存します。
    /// </summary>
    /// <remarks>
    /// 通常のPlayerでは<c>-omni-benchmark</c>がないためGameObject、Recorder、ファイル出力を
    /// 一切作りません。計測を有効にする例は
    /// <c>-omni-benchmark -omni-benchmark-scene Galaxy -omni-benchmark-warmup 120 -omni-benchmark-frames 600 -omni-benchmark-quit</c>です。
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class OmniPerformanceBenchmarkRunner:MonoBehaviour{
        private const string EnableArgument="-omni-benchmark";
        private const string BenchmarkSceneArgument="-omni-benchmark-scene";
        private const string QuitArgument="-omni-benchmark-quit";
        private const string WarmupArgument="-omni-benchmark-warmup";
        private const string FrameCountArgument="-omni-benchmark-frames";
        private const string OutputArgument="-omni-benchmark-output";
        private const string BenchmarkKindArgument="-omni-benchmark-kind";
        private const string CullingModeArgument="-omni-benchmark-culling";
        private const string ResidencyModeArgument="-omni-benchmark-residency";
        private const string SequenceTimeArgument="-omni-benchmark-sequence-time";
        private const string StreamingStartSequenceTimeArgument="-omni-benchmark-stream-start";
        private const string StreamingEndSequenceTimeArgument="-omni-benchmark-stream-end";
        private const int DefaultWarmupFrames=120;
        private const int DefaultSampleFrames=600;
        private const string ExpectedQualityName="PC High";
        private const int ExpectedScreenWidth=1920;
        private const int ExpectedScreenHeight=1080;
        private const int ExpectedVSyncCount=0;
        private const float GateP95LimitMs=16.67f;
        private const float GateMaximumLimitMs=33.3f;

        private BenchmarkOptions m_Options;
        private int m_WarmupFramesRemaining;
        private bool m_Initialized;
        private bool m_RecordersStarted;
        private bool m_FrameTimingFeatureEnabled;
        private bool m_FrameTimingPrimed;
        private IOmniBenchmarkSceneController m_SceneController;
        private IOmniBenchmarkDescriptorProvider m_DescriptorProvider;
        private IOmniBenchmarkSampleFrameController m_SampleFrameController;
        private IOmniBenchmarkSequenceDriver m_SequenceDriver;
        private IOmniBenchmarkCompletionController m_CompletionController;
        private bool m_SceneCompletionNotified;
        private OmniBenchmarkSceneDescriptor m_SceneDescriptor;
        private OmniBenchmarkSceneDescriptor m_CurrentSampleDescriptor;
        private bool m_ScenePreparationSucceeded;
        private string m_ScenePreparationFailure;
        private bool m_CounterCaptureSucceeded;
        private bool m_CounterCaptureFailureLogged;
        private bool m_DescriptorRefreshFailureLogged;
        private bool m_SampleFramePrepared;
        private bool m_CurrentSampleFrameHasSequenceTime;
        private double m_CurrentSampleFrameSequenceTime;
        private bool m_HasCurrentSampleDescriptor;
        private bool m_SampleFramePreparationSucceeded;
        private string m_SampleFramePreparationFailure;
        private bool m_SampleFramePreparationFailureLogged;
        private bool m_HasInvalidCapturedSampleDescriptor;
        private string m_InvalidCapturedSampleDescriptorReason;
        private readonly List<BenchmarkFrame> m_Frames=new List<BenchmarkFrame>();
        private readonly FrameTiming[] m_LatestTimings=new FrameTiming[1];

        private ProfilerRecorder m_LogicalTransformWorldRecorder;
        private ProfilerRecorder m_LogicalRenderPoseRecorder;
        private ProfilerRecorder m_RadialCameraPreparationRecorder;
        private ProfilerRecorder m_RadialCullingRecorder;
        private ProfilerRecorder m_RadialGlobalBindingsRecorder;
        private ProfilerRecorder m_GcAllocatedInFrameRecorder;
        private ProfilerRecorder m_SaturnSequenceEvaluationRecorder;
        private ProfilerRecorder m_SaturnEpochRebuildRecorder;
        private ProfilerRecorder m_SaturnBatchCullingRecorder;
        private ProfilerRecorder m_SaturnInstanceWriteRecorder;
        private ProfilerRecorder m_GalaxyDirectorRecorder;
        private ProfilerRecorder m_GalaxyBodyRegistryRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraResolveTargetRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraSyncTransformRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplyCameraApplyKeyLightRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplySpinRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplySpinResolveRotationRecorder;
        private ProfilerRecorder m_GalaxyDirectorApplySpinSyncTransformRecorder;
        /// <summary>
        /// Player起動時に一度だけコマンドラインを確認し、有効な場合だけ計測用GameObjectを生成します。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateFromCommandLineIfRequested(){
            if(Application.isEditor){
                return;
            }

            string[] arguments=Environment.GetCommandLineArgs();
            if(!IsBenchmarkRequested(arguments)){
                return;
            }

            GameObject gameObject=new GameObject("Omni Performance Benchmark Runner");
            DontDestroyOnLoad(gameObject);
            OmniPerformanceBenchmarkRunner runner=gameObject.AddComponent<OmniPerformanceBenchmarkRunner>();
            runner.Initialize(ParseOptions(arguments));
        }

        /// <summary>
        /// 自動終了スイッチがあるかを返します。
        /// </summary>
        /// <param name="arguments">実行ファイル名を含むコマンドライン引数。nullならfalse。</param>
        /// <returns><c>-omni-benchmark-quit</c>が完全一致で含まれる場合のみtrue。</returns>
        public static bool IsAutoQuitRequested(IReadOnlyList<string> arguments){
            if(arguments==null){
                return false;
            }

            for(int index=0;index<arguments.Count;index++){
                if(string.Equals(arguments[index],QuitArgument,StringComparison.Ordinal)){
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// コマンドラインに性能計測の明示スイッチがあるかを返します。
        /// </summary>
        /// <param name="arguments">実行ファイル名を含むコマンドライン引数。nullならfalse。</param>
        /// <returns><c>-omni-benchmark</c>が完全一致で含まれる場合のみtrue。</returns>
        public static bool IsBenchmarkRequested(IReadOnlyList<string> arguments){
            if(arguments==null){
                return false;
            }

            for(int index=0;index<arguments.Count;index++){
                if(string.Equals(arguments[index],EnableArgument,StringComparison.Ordinal)){
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 固定時刻または明示Streaming範囲から、指定した採取標本の時刻を決定します。
        /// </summary>
        /// <param name="request">開始前に固定したベンチマーク要求です。</param>
        /// <param name="sampleIndex">0始まりの採取標本番号です。</param>
        /// <param name="sampleCount">採取予定総数。1以上を渡します。</param>
        /// <param name="sequenceTimeSeconds">成功時の有限な評価時刻（秒）です。</param>
        /// <returns>要求自身が時刻を明示している場合はtrueです。既定時刻はScene固有Driverが決めます。</returns>
        public static bool TryResolveRequestedSampleSequenceTime(
            OmniBenchmarkRequest request,
            int sampleIndex,
            int sampleCount,
            out double sequenceTimeSeconds){
            sequenceTimeSeconds=0.0;
            if(sampleIndex<0||sampleCount<=0||sampleIndex>=sampleCount){
                return false;
            }

            if(request.BenchmarkKind==OmniBenchmarkKind.SaturnStreaming&&
                request.HasStreamingRange){
                double progress=sampleCount<=1?0.0:(double)sampleIndex/(sampleCount-1);
                double start=request.StreamingStartSequenceTimeSeconds;
                double end=request.StreamingEndSequenceTimeSeconds;
                double resolved=start+((end-start)*progress);
                if(double.IsNaN(resolved)||double.IsInfinity(resolved)){
                    return false;
                }

                sequenceTimeSeconds=resolved;
                return true;
            }

            if(!request.HasSequenceTime){
                return false;
            }

            sequenceTimeSeconds=request.SequenceTimeSeconds;
            return true;
        }
        /// <summary>
        /// 要求した比較が実時刻の適用を必要とする場合にtrueを返します。
        /// </summary>
        public static bool RequiresEffectiveSequenceDriver(OmniBenchmarkRequest request){
            return request.HasSequenceTime||
                request.HasStreamingRange||
                request.BenchmarkKind==OmniBenchmarkKind.SaturnLargeResident||
                request.BenchmarkKind==OmniBenchmarkKind.SaturnStreaming;
        }
        /// <summary>
        /// 描画後の採取条件を満たすかを返します。
        /// </summary>
        /// <param name="initialized">Runnerが初期化済みならtrue。</param>
        /// <param name="warmupFramesRemaining">残りウォームアップフレーム数。</param>
        /// <param name="recordersStarted">Profiler Recorderを開始済みならtrue。</param>
        /// <returns>描画後に一件採取してよい場合はtrue。</returns>
        public static bool ShouldCaptureAtEndOfFrame(
            bool initialized,int warmupFramesRemaining,bool recordersStarted){
            return initialized&&warmupFramesRemaining==0&&recordersStarted;
        }
        /// <summary>
        /// FrameTimingの初回要求を採取に使わず、前フレームの計測結果を待つべきかを返します。
        /// </summary>
        /// <param name="frameTimingFeatureEnabled">FrameTiming機能が有効ならtrue。</param>
        /// <param name="wasFrameTimingPrimed">このEOFより前にFrameTiming要求済みならtrue。</param>
        /// <returns>初回要求をプライミングだけに使う場合はtrue。</returns>
        internal static bool RequiresFrameTimingPrime(
            bool frameTimingFeatureEnabled,bool wasFrameTimingPrimed){
            return frameTimingFeatureEnabled&&!wasFrameTimingPrimed;
        }

        /// <summary>
        /// サンプル、FrameTiming、Recorder、実行品質の必須条件を満たす場合だけ完走と判定します。
        /// </summary>
        public static bool IsBenchmarkComplete(
            int requestedSampleFrames,
            int collectedSampleFrames,
            bool hasRequiredFrameTiming,
            bool hasRequiredRecorders,
            bool hasExpectedRuntimeConfiguration){
            return requestedSampleFrames>0&&
                collectedSampleFrames==requestedSampleFrames&&
                hasRequiredFrameTiming&&
                hasRequiredRecorders&&
                hasExpectedRuntimeConfiguration;
        }

        /// <summary>
        /// 完走済みの測定値が、固定コンテンツと比較可能backendを使う正規比較として利用できるかを返します。
        /// </summary>
        /// <param name="isBenchmarkComplete">必須の測定契約を満たして完走した場合はtrueです。</param>
        /// <param name="request">計測開始前に固定した要求です。</param>
        /// <param name="descriptor">Scene Controllerが返した実backend記述子です。</param>
        /// <returns>比較可能な結果ならtrueです。</returns>
        public static bool IsValidForComparison(
            bool isBenchmarkComplete,
            OmniBenchmarkRequest request,
            OmniBenchmarkSceneDescriptor descriptor){
            if(!isBenchmarkComplete||
                !descriptor.ValidForComparison||
                string.IsNullOrWhiteSpace(descriptor.ContentFingerprint)||
                request.IsDiagnosticOnly){
                return false;
            }

            return !IsNonComparisonBackend(descriptor.Backend);
        }

        private static bool IsNonComparisonBackend(string backend){
            return string.Equals(backend,"MacroOnly",StringComparison.OrdinalIgnoreCase)||
                string.Equals(backend,"Fallback",StringComparison.OrdinalIgnoreCase)||
                string.Equals(backend,"Disabled",StringComparison.OrdinalIgnoreCase)||
                string.Equals(backend,"Faulted",StringComparison.OrdinalIgnoreCase);
        }
        private void Initialize(BenchmarkOptions options){
            this.m_Options=options;
            this.m_WarmupFramesRemaining=options.WarmupFrames;
            this.m_Frames.Capacity=options.SampleFrames;
            this.m_FrameTimingFeatureEnabled=FrameTimingManager.IsFeatureEnabled();
            this.m_ScenePreparationSucceeded=true;
            this.m_CounterCaptureSucceeded=true;
            this.m_SampleFramePreparationSucceeded=true;
            this.m_SceneCompletionNotified=false;
            this.m_SampleFramePreparationFailure=string.Empty;
            this.m_InvalidCapturedSampleDescriptorReason=string.Empty;
            this.m_SampleFramePrepared=false;
            this.m_CurrentSampleFrameHasSequenceTime=false;
            this.m_HasCurrentSampleDescriptor=false;
            this.m_SceneDescriptor=new OmniBenchmarkSceneDescriptor(
                "LegacyRenderer",string.Empty,false,"scene_controller_missing");
            this.PrepareSceneController();
            this.m_Initialized=true;
            this.StartCoroutine(this.CaptureAtEndOfFrame());
            Debug.Log(
                $"[Omni] Performance benchmark started: warmup={options.WarmupFrames},"+
                $"samples={options.SampleFrames},scene={options.RequestedScene},"+
                $"kind={options.Request.BenchmarkKind},culling={options.Request.CullingMode},"+
                $"residency={options.Request.ResidencyMode},quit={options.QuitWhenComplete},"+
                $"frameTiming={this.m_FrameTimingFeatureEnabled},"+
                $"scenePrepared={this.m_ScenePreparationSucceeded}.");
        }

        private void PrepareSceneController(){
            MonoBehaviour[] behaviours=FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include);
            for(int index=0;index<behaviours.Length;index++){
                if(!(behaviours[index] is IOmniBenchmarkSceneController controller)){
                    continue;
                }

                if(this.m_SceneController!=null){
                    this.m_SceneController=null;
                    this.m_ScenePreparationSucceeded=false;
                    this.m_ScenePreparationFailure="multiple_scene_controllers";
                    this.m_SceneDescriptor=new OmniBenchmarkSceneDescriptor(
                        "Unknown",string.Empty,false,this.m_ScenePreparationFailure);
                    return;
                }

                this.m_SceneController=controller;
                this.m_DescriptorProvider=controller as IOmniBenchmarkDescriptorProvider;
                this.m_SampleFrameController=controller as IOmniBenchmarkSampleFrameController;
                this.m_SequenceDriver=controller as IOmniBenchmarkSequenceDriver;
                this.m_CompletionController=controller as IOmniBenchmarkCompletionController;
            }

            if(this.m_SceneController==null){
                if(TryCreateSceneBrgDescriptor(out OmniBenchmarkSceneDescriptor descriptor)){
                    this.m_SceneDescriptor=descriptor;
                }
                return;
            }

            try{
                if(!this.m_SceneController.TryPrepareBenchmark(
                    this.m_Options.Request,
                    out OmniBenchmarkSceneDescriptor descriptor,
                    out string rejectionReason)){
                    this.m_ScenePreparationSucceeded=false;
                    this.m_ScenePreparationFailure=string.IsNullOrWhiteSpace(rejectionReason)?
                        "scene_controller_rejected_request":rejectionReason;
                    this.m_SceneDescriptor=new OmniBenchmarkSceneDescriptor(
                        "Unknown",string.Empty,false,this.m_ScenePreparationFailure);
                    return;
                }

                this.m_SceneDescriptor=descriptor;
            }catch(Exception exception){
                this.m_ScenePreparationSucceeded=false;
                this.m_ScenePreparationFailure="scene_controller_exception";
                this.m_SceneDescriptor=new OmniBenchmarkSceneDescriptor(
                    "Unknown",string.Empty,false,this.m_ScenePreparationFailure);
                Debug.LogException(exception);
            }
        }

        private static bool TryCreateSceneBrgDescriptor(
            out OmniBenchmarkSceneDescriptor descriptor){
            descriptor=default;
            Type service=Type.GetType(
                "Omni.BatchRendering.RadialSceneBatchRendererService, Omni.BatchRendering.Runtime",
                throwOnError:false);
            if(service==null){
                return false;
            }

            const BindingFlags flags=BindingFlags.Public|BindingFlags.Static;
            service.GetMethod("ProcessPendingChanges",flags)?.Invoke(null,null);
            bool active=(bool)(service.GetProperty("IsActive",flags)?.GetValue(null)??false);
            int residents=(int)(service.GetProperty(
                "ResidentInstanceCount",flags)?.GetValue(null)??0);
            string failure=service.GetProperty(
                "LastFailureReason",flags)?.GetValue(null) as string??string.Empty;
            if(!active||residents<=0){
                descriptor=new OmniBenchmarkSceneDescriptor(
                    "Disabled",
                    string.Empty,
                    false,
                    string.IsNullOrWhiteSpace(failure)?
                        "scene_brg_inactive":failure);
                return true;
            }

            Scene scene=SceneManager.GetActiveScene();
            string fingerprint=Application.buildGUID+":"+
                scene.path+":"+residents.ToString(CultureInfo.InvariantCulture);
            descriptor=new OmniBenchmarkSceneDescriptor(
                "BatchRendererGroup",
                fingerprint,
                true,
                string.Empty);
            return true;
        }

        private OmniBenchmarkCounters CaptureSceneCounters(){
            if(this.m_SceneController==null||!this.m_ScenePreparationSucceeded){
                return default;
            }

            try{
                return this.m_SceneController.CaptureBenchmarkCounters();
            }catch(Exception exception){
                this.m_CounterCaptureSucceeded=false;
                if(!this.m_CounterCaptureFailureLogged){
                    this.m_CounterCaptureFailureLogged=true;
                    Debug.LogException(exception);
                }

                return default;
            }
        }

        /// <summary>
        /// Scene側が提供する場合だけ、設定を変更せず現在の比較記述子を再取得します。
        /// </summary>
        /// <param name="descriptor">成功時または失敗時にJSONへ使う比較不能側の記述子です。</param>
        /// <returns>実装済みProviderから安全に記述子を取得できた場合はtrueです。</returns>
        private bool TryRefreshSceneDescriptor(out OmniBenchmarkSceneDescriptor descriptor){
            descriptor=this.m_SceneDescriptor;
            if(this.m_DescriptorProvider==null||!this.m_ScenePreparationSucceeded){
                return this.m_ScenePreparationSucceeded;
            }

            try{
                if(this.m_DescriptorProvider.TryGetBenchmarkDescriptor(
                    out OmniBenchmarkSceneDescriptor refreshed,
                    out string rejectionReason)){
                    this.m_SceneDescriptor=refreshed;
                    descriptor=refreshed;
                    return true;
                }

                string reason=string.IsNullOrWhiteSpace(rejectionReason)?
                    "scene_descriptor_refresh_rejected":rejectionReason;
                this.m_SceneDescriptor=new OmniBenchmarkSceneDescriptor(
                    this.m_SceneDescriptor.Backend,
                    this.m_SceneDescriptor.ContentFingerprint,
                    false,
                    reason);
                descriptor=this.m_SceneDescriptor;
                return false;
            }catch(Exception exception){
                this.m_SceneDescriptor=new OmniBenchmarkSceneDescriptor(
                    this.m_SceneDescriptor.Backend,
                    this.m_SceneDescriptor.ContentFingerprint,
                    false,
                    "scene_descriptor_refresh_exception");
                descriptor=this.m_SceneDescriptor;
                if(!this.m_DescriptorRefreshFailureLogged){
                    this.m_DescriptorRefreshFailureLogged=true;
                    Debug.LogException(exception);
                }

                return false;
            }
        }

        /// <summary>
        /// 次の採取標本を時刻適用、カウンター基準固定、実状態再評価の順で準備します。
        /// </summary>
        private void PrepareNextSampleFrame(){
            this.m_CurrentSampleFrameHasSequenceTime=false;
            this.m_CurrentSampleFrameSequenceTime=0.0;
            this.m_HasCurrentSampleDescriptor=false;
            int sampleIndex=this.m_Frames.Count;
            bool sequenceDriverRequired=RequiresEffectiveSequenceDriver(this.m_Options.Request);
            bool sequenceApplied=!sequenceDriverRequired;
            bool sampleFrameBegun=true;
            string failureReason=string.Empty;
            if(this.m_SequenceDriver!=null){
                try{
                    sequenceApplied=this.m_SequenceDriver.TryDriveBenchmarkSequence(
                        this.m_Options.Request,
                        sampleIndex,
                        this.m_Options.SampleFrames,
                        out double sequenceTimeSeconds,
                        out failureReason)&&
                        !double.IsNaN(sequenceTimeSeconds)&&
                        !double.IsInfinity(sequenceTimeSeconds);
                    if(sequenceApplied){
                        this.m_CurrentSampleFrameHasSequenceTime=true;
                        this.m_CurrentSampleFrameSequenceTime=sequenceTimeSeconds;
                    }
                }catch(Exception exception){
                    sequenceApplied=false;
                    failureReason="scene_sequence_driver_exception";
                    if(!this.m_SampleFramePreparationFailureLogged){
                        this.m_SampleFramePreparationFailureLogged=true;
                        Debug.LogException(exception);
                    }
                }
            }
            else if(sequenceDriverRequired){
                sequenceApplied=false;
                failureReason="scene_sequence_driver_missing";
            }

            if(!sequenceApplied){
                this.MarkSampleFramePreparationFailure(
                    string.IsNullOrWhiteSpace(failureReason)?
                        "scene_sequence_driver_rejected_sample":failureReason);
            }else if(this.m_SampleFrameController!=null){
                try{
                    this.m_SampleFrameController.BeginBenchmarkSampleFrame();
                }catch(Exception exception){
                    sampleFrameBegun=false;
                    this.MarkSampleFramePreparationFailure("scene_sample_frame_begin_exception");
                    if(!this.m_SampleFramePreparationFailureLogged){
                        this.m_SampleFramePreparationFailureLogged=true;
                        Debug.LogException(exception);
                    }
                }
            }

            this.TryRefreshSceneDescriptor(out OmniBenchmarkSceneDescriptor descriptor);
            if(!sequenceApplied||!sampleFrameBegun){
                descriptor=new OmniBenchmarkSceneDescriptor(
                    descriptor.Backend,
                    descriptor.ContentFingerprint,
                    false,
                    this.m_SampleFramePreparationFailure);
            }

            this.m_CurrentSampleDescriptor=descriptor;
            this.m_HasCurrentSampleDescriptor=true;
            this.m_SampleFramePrepared=true;
        }

        /// <summary>
        /// Sequence Driverまたは標本基準固定に失敗した事実を、完走判定とJSONへ一度だけ残します。
        /// </summary>
        /// <param name="reason">機械可読な失敗理由。空なら汎用理由を記録します。</param>
        private void MarkSampleFramePreparationFailure(string reason){
            this.m_SampleFramePreparationSucceeded=false;
            if(string.IsNullOrWhiteSpace(this.m_SampleFramePreparationFailure)){
                this.m_SampleFramePreparationFailure=string.IsNullOrWhiteSpace(reason)?
                    "scene_sample_frame_preparation_failed":reason;
            }
        }

        /// <summary>
        /// 描画後の実backendを再照会し、標本中の劣化を比較可能な結果へ取り込まないようにします。
        /// </summary>
        private void RefreshCurrentSampleDescriptorAfterFrame(){
            this.TryRefreshSceneDescriptor(out OmniBenchmarkSceneDescriptor refreshedDescriptor);
            if(!this.m_HasCurrentSampleDescriptor){
                this.m_CurrentSampleDescriptor=refreshedDescriptor;
                this.m_HasCurrentSampleDescriptor=true;
                return;
            }
            if(this.m_CurrentSampleDescriptor.ValidForComparison){
                this.m_CurrentSampleDescriptor=refreshedDescriptor;
            }
        }
        /// <summary>
        /// EndOfFrameで実際に採取した標本のdescriptorだけを比較可能性へ反映します。
        /// </summary>
        private void RecordCurrentSampleDescriptor(){
            if(!this.m_HasCurrentSampleDescriptor){
                this.RecordInvalidCapturedSampleDescriptor("sample_descriptor_missing");
                return;
            }

            if(!this.m_CurrentSampleDescriptor.ValidForComparison){
                this.RecordInvalidCapturedSampleDescriptor(
                    this.m_CurrentSampleDescriptor.ComparisonInvalidReason);
            }
        }

        /// <summary>
        /// 1件でも比較不能な採取標本があった場合、その理由を保持します。
        /// </summary>
        /// <param name="reason">比較不能理由。空なら汎用理由へ正規化します。</param>
        private void RecordInvalidCapturedSampleDescriptor(string reason){
            this.m_HasInvalidCapturedSampleDescriptor=true;
            if(string.IsNullOrWhiteSpace(this.m_InvalidCapturedSampleDescriptorReason)){
                this.m_InvalidCapturedSampleDescriptorReason=string.IsNullOrWhiteSpace(reason)?
                    "captured_sample_descriptor_invalid":reason;
            }
        }

        /// <summary>
        /// 次フレームを別の標本として準備できるよう、一時状態だけを破棄します。
        /// </summary>
        private void ClearPreparedSampleFrame(){
            this.m_SampleFramePrepared=false;
            this.m_CurrentSampleFrameHasSequenceTime=false;
            this.m_CurrentSampleFrameSequenceTime=0.0;
            this.m_HasCurrentSampleDescriptor=false;
        }

        /// <summary>
        /// 最終descriptorへ、採取中に観測した比較不能状態を反映します。
        /// </summary>
        /// <param name="currentDescriptor">書き込み直前に再取得した現在のdescriptorです。</param>
        /// <returns>一標本でも比較不能なら必ず比較不能を保持したdescriptorです。</returns>
        private OmniBenchmarkSceneDescriptor BuildReportDescriptor(
            OmniBenchmarkSceneDescriptor currentDescriptor){
            if(!this.m_HasInvalidCapturedSampleDescriptor){
                return currentDescriptor;
            }

            return new OmniBenchmarkSceneDescriptor(
                currentDescriptor.Backend,
                currentDescriptor.ContentFingerprint,
                false,
                this.m_InvalidCapturedSampleDescriptorReason);
        }

        private void Update(){
            if(!this.m_Initialized){
                return;
            }

            if(this.m_WarmupFramesRemaining>0){
                this.m_WarmupFramesRemaining--;
                return;
            }

            if(!this.m_RecordersStarted){
                this.StartRecorders();
            }

            if(!this.m_SampleFramePrepared&&this.m_Frames.Count<this.m_Options.SampleFrames){
                this.PrepareNextSampleFrame();
            }
        }

        private IEnumerator CaptureAtEndOfFrame(){
            WaitForEndOfFrame waitForEndOfFrame=new WaitForEndOfFrame();
            while(this.m_Initialized){
                yield return waitForEndOfFrame;
                bool wasFrameTimingPrimed=this.m_FrameTimingPrimed;
                if(this.m_FrameTimingFeatureEnabled){
                    //ウォームアップ中から次フレームのGPU/CPU timingを要求しておく。
                    FrameTimingManager.CaptureFrameTimings();
                    this.m_FrameTimingPrimed=true;
                }

                if(!ShouldCaptureAtEndOfFrame(
                    this.m_Initialized,
                    this.m_WarmupFramesRemaining,
                    this.m_RecordersStarted)){
                    continue;
                }

                if(RequiresFrameTimingPrime(
                    this.m_FrameTimingFeatureEnabled,wasFrameTimingPrimed)){
                    this.ClearPreparedSampleFrame();
                    continue;
                }

                if(!this.m_SampleFramePrepared){
                    this.MarkSampleFramePreparationFailure("sample_frame_not_prepared");
                    continue;
                }

                BenchmarkFrame frame=this.CreateFrame();
                this.RefreshCurrentSampleDescriptorAfterFrame();
                this.m_Frames.Add(frame);
                this.RecordCurrentSampleDescriptor();
                this.ClearPreparedSampleFrame();
                if(this.m_Frames.Count>=this.m_Options.SampleFrames){
                    this.CompleteBenchmark();
                    yield break;
                }
            }
        }
        private void OnDestroy(){
            this.NotifySceneBenchmarkEnded();
            this.DisposeRecorders();
        }

        private void OnApplicationQuit(){
            this.NotifySceneBenchmarkEnded();
        }

        /// <summary>
        /// optional Scene Controllerへ終了を一度だけ通知し、benchmark専用Cameraなどを通常状態へ戻します。
        /// </summary>
        private void NotifySceneBenchmarkEnded(){
            if(this.m_SceneCompletionNotified){
                return;
            }

            this.m_SceneCompletionNotified=true;
            if(this.m_CompletionController==null){
                return;
            }

            try{
                this.m_CompletionController.EndBenchmark();
            }catch(Exception exception){
                this.m_SceneCompletionNotified=false;
                Debug.LogException(exception);
            }
        }

        private void StartRecorders(){
            this.m_LogicalTransformWorldRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.LogicalTransformWorld);
            this.m_LogicalRenderPoseRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.LogicalRenderPose);
            this.m_RadialCameraPreparationRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.RadialCameraPreparation);
            this.m_RadialCullingRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.RadialCulling);
            this.m_RadialGlobalBindingsRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.RadialGlobalBindings);
            this.m_GcAllocatedInFrameRecorder=ProfilerRecorder.StartNew(
                ProfilerCategory.Memory,"GC Allocated In Frame");
            this.m_SaturnSequenceEvaluationRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.SaturnSequenceEvaluation);
            this.m_SaturnEpochRebuildRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.SaturnEpochRebuild);
            this.m_SaturnBatchCullingRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.SaturnBatchCulling);
            this.m_SaturnInstanceWriteRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.SaturnInstanceWrite);
            this.m_GalaxyDirectorRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.GalaxyDirector);
            this.m_GalaxyBodyRegistryRecorder=ProfilerRecorder.StartNew(
                OmniPerformanceMarkers.GalaxyBodyRegistry);
            this.m_GalaxyDirectorApplyCameraRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCamera);
            this.m_GalaxyDirectorApplyCameraResolveTargetRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCameraResolveTarget);
            this.m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCameraBuildLogicalPose);
            this.m_GalaxyDirectorApplyCameraSyncTransformRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCameraSyncTransform);
            this.m_GalaxyDirectorApplyCameraApplyKeyLightRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplyCameraApplyKeyLight);
            this.m_GalaxyDirectorApplySpinRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplySpin);
            this.m_GalaxyDirectorApplySpinResolveRotationRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplySpinResolveRotation);
            this.m_GalaxyDirectorApplySpinSyncTransformRecorder=ProfilerRecorder.StartNew(OmniPerformanceMarkers.GalaxyDirectorApplySpinSyncTransform);
            this.m_RecordersStarted=true;
        }

        private BenchmarkFrame CreateFrame(){
            OmniBenchmarkCounters counters=this.CaptureSceneCounters();
            BenchmarkFrame frame=new BenchmarkFrame{
                frameNumber=Time.frameCount,
                hasEffectiveSequenceTime=this.m_CurrentSampleFrameHasSequenceTime,
                effectiveSequenceTimeSeconds=this.m_CurrentSampleFrameSequenceTime,
                logicalTransformWorldNanoseconds=ReadRecorderValue(this.m_LogicalTransformWorldRecorder),
                logicalRenderPoseNanoseconds=ReadRecorderValue(this.m_LogicalRenderPoseRecorder),
                radialCameraPreparationNanoseconds=ReadRecorderValue(this.m_RadialCameraPreparationRecorder),
                radialCullingNanoseconds=ReadRecorderValue(this.m_RadialCullingRecorder),
                radialGlobalBindingsNanoseconds=ReadRecorderValue(this.m_RadialGlobalBindingsRecorder),
                gcAllocatedBytes=ReadRecorderValue(this.m_GcAllocatedInFrameRecorder),
                saturnSequenceEvaluationNanoseconds=ReadRecorderValue(this.m_SaturnSequenceEvaluationRecorder),
                saturnEpochRebuildNanoseconds=ReadRecorderValue(this.m_SaturnEpochRebuildRecorder),
                saturnBatchCullingNanoseconds=ReadRecorderValue(this.m_SaturnBatchCullingRecorder),
                saturnInstanceWriteNanoseconds=ReadRecorderValue(this.m_SaturnInstanceWriteRecorder),
                cullingCandidateCount=counters.CullingCandidateCount,
                frustumVisibleCount=counters.FrustumVisibleCount,
                visibleInstanceCount=counters.VisibleInstanceCount,
                omniRejectedCount=counters.OmniRejectedCount,
                instanceWriteCount=counters.InstanceWriteCount,
                drawCommandCount=counters.DrawCommandCount,
                epochRebuildCount=counters.EpochRebuildCount,
                failOpenCount=counters.FailOpenCount,
                staleViewContextCount=counters.StaleViewContextCount,
                indeterminateShellRelationCount=counters.IndeterminateShellRelationCount,
                galaxyDirectorNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorRecorder),
                galaxyBodyRegistryNanoseconds=ReadRecorderValue(this.m_GalaxyBodyRegistryRecorder),
                galaxyDirectorApplyCameraNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraRecorder),
                galaxyDirectorApplyCameraResolveTargetNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraResolveTargetRecorder),
                galaxyDirectorApplyCameraBuildLogicalPoseNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder),
                galaxyDirectorApplyCameraSyncTransformNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraSyncTransformRecorder),
                galaxyDirectorApplyCameraApplyKeyLightNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplyCameraApplyKeyLightRecorder),
                galaxyDirectorApplySpinNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplySpinRecorder),
                galaxyDirectorApplySpinResolveRotationNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplySpinResolveRotationRecorder),
                galaxyDirectorApplySpinSyncTransformNanoseconds=ReadRecorderValue(this.m_GalaxyDirectorApplySpinSyncTransformRecorder),            };
            if(!this.m_FrameTimingFeatureEnabled){
                return frame;
            }

            uint timingCount=FrameTimingManager.GetLatestTimings(1,this.m_LatestTimings);
            if(timingCount==0){
                return frame;
            }

            FrameTiming timing=this.m_LatestTimings[0];
            frame.hasFrameTiming=true;
            frame.cpuFrameTimeMs=(float)timing.cpuFrameTime;
            frame.cpuMainThreadFrameTimeMs=(float)timing.cpuMainThreadFrameTime;
            frame.cpuRenderThreadFrameTimeMs=(float)timing.cpuRenderThreadFrameTime;
            frame.cpuPresentWaitTimeMs=(float)timing.cpuMainThreadPresentWaitTime;
            frame.gpuFrameTimeMs=(float)timing.gpuFrameTime;
            frame.frameStartTimestamp=timing.frameStartTimestamp;
            return frame;
        }

        private void CompleteBenchmark(){
            if(!this.m_Initialized){
                return;
            }

            this.m_Initialized=false;
            try{
                string outputPath=this.WriteReport();
                Debug.Log($"[Omni] Performance benchmark written: {outputPath}");
            }catch(Exception exception){
                Debug.LogException(exception);
            }finally{
                this.NotifySceneBenchmarkEnded();
                this.DisposeRecorders();
                string screenshotPath=Path.Combine(
                    this.m_Options.OutputDirectory,
                    "omni-benchmark-last-frame.png");
                Directory.CreateDirectory(this.m_Options.OutputDirectory);
                ScreenCapture.CaptureScreenshot(screenshotPath);
                Debug.Log(
                    $"[Omni] Performance benchmark screenshot requested: {screenshotPath}");
                this.StartCoroutine(this.FinishAfterScreenshot(screenshotPath));
            }
        }

        private IEnumerator FinishAfterScreenshot(string screenshotPath){
            const int maximumWaitFrames=120;
            var waitForEndOfFrame=new WaitForEndOfFrame();
            for(int frame=0;frame<maximumWaitFrames&&!File.Exists(screenshotPath);frame++){
                yield return waitForEndOfFrame;
            }
            if(!File.Exists(screenshotPath)){
                Debug.LogError(
                    $"[Omni] Performance benchmark screenshot was not written: {screenshotPath}");
            }
            if(this.m_Options.QuitWhenComplete){
                Application.Quit();
            }else{
                Destroy(this.gameObject);
            }
        }

        private string WriteReport(){
            Directory.CreateDirectory(this.m_Options.OutputDirectory);
            string fileName="omni-benchmark-"+
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture)+
                "-"+Time.frameCount.ToString(CultureInfo.InvariantCulture)+".json";
            string outputPath=Path.Combine(this.m_Options.OutputDirectory,fileName);
            Scene activeScene=SceneManager.GetActiveScene();
            string qualityName=GetActiveQualityName();
            int frameTimingSampleCount=CountFrameTimingSamples(this.m_Frames);
            BenchmarkTimingStatistics cpuFrameTiming=BuildFrameTimingStatistics(
                this.m_Frames,true);
            BenchmarkTimingStatistics gpuFrameTiming=BuildFrameTimingStatistics(
                this.m_Frames,false);
            BenchmarkMarkerStatistics[] galaxyInternalMarkerStatistics=
                BuildGalaxyInternalMarkerStatistics(this.m_Frames);
            BenchmarkMarkerStatistics[] markerStatistics=BuildAllMarkerStatistics(this.m_Frames);
            BenchmarkCounterStatistics[] counterStatistics=BuildCounterStatistics(this.m_Frames);
            BenchmarkGcAllocationStatistics gcAllocationStatistics=
                BuildGcAllocationStatistics(this.m_Frames);
            this.TryRefreshSceneDescriptor(out OmniBenchmarkSceneDescriptor currentDescriptor);
            OmniBenchmarkSceneDescriptor reportDescriptor=this.BuildReportDescriptor(currentDescriptor);
            EffectiveSequenceSummary effectiveSequence=BuildEffectiveSequenceSummary(this.m_Options.Request,this.m_Frames);
            bool hasRequiredFrameTiming=this.m_FrameTimingFeatureEnabled&&
                frameTimingSampleCount==this.m_Frames.Count&&
                cpuFrameTiming.sampleCount==this.m_Frames.Count&&
                gpuFrameTiming.sampleCount==this.m_Frames.Count;
            RecorderStatus[] recorderStatuses=this.CreateRecorderStatuses();
            bool hasRequiredRecorders=HasRequiredRecorders(recorderStatuses);
            bool hasRequiredGcRecorder=HasRequiredGcRecorder(
                this.m_GcAllocatedInFrameRecorder);
            bool hasExpectedQuality=string.Equals(
                qualityName,ExpectedQualityName,StringComparison.Ordinal);
            bool hasExpectedScreenResolution=Screen.width==ExpectedScreenWidth&&
                Screen.height==ExpectedScreenHeight;
            bool hasExpectedVSync=QualitySettings.vSyncCount==ExpectedVSyncCount;
            bool hasExpectedRuntimeConfiguration=hasExpectedQuality&&
                hasExpectedScreenResolution&&
                hasExpectedVSync;
            bool hasBaseMeasurementContract=IsBenchmarkComplete(
                this.m_Options.SampleFrames,
                this.m_Frames.Count,
                hasRequiredFrameTiming,
                hasRequiredRecorders,
                hasExpectedRuntimeConfiguration);
            bool isBenchmarkComplete=hasBaseMeasurementContract&&
                hasRequiredGcRecorder&&
                gcAllocationStatistics.isSteadyStateZeroAllocation&&
                this.m_ScenePreparationSucceeded&&
                this.m_CounterCaptureSucceeded&&
                this.m_SampleFramePreparationSucceeded&&
                effectiveSequence.IsSatisfied;
            string benchmarkStatus;
            if(isBenchmarkComplete){
                benchmarkStatus="completed";
            }else{
                benchmarkStatus="incomplete";
            }

            bool gatePassed=IsTimingGatePassed(
                isBenchmarkComplete,cpuFrameTiming,gpuFrameTiming,
                gcAllocationStatistics.isSteadyStateZeroAllocation);
            bool validForComparison=IsValidForComparison(
                isBenchmarkComplete,this.m_Options.Request,reportDescriptor);
            string[] incompleteReasons=BuildIncompleteReasons(
                this.m_Options.SampleFrames,
                this.m_Frames.Count,
                hasRequiredFrameTiming,
                hasRequiredRecorders,
                hasExpectedQuality,
                hasExpectedScreenResolution,
                hasExpectedVSync,
                this.m_ScenePreparationSucceeded,
                this.m_CounterCaptureSucceeded,
                hasRequiredGcRecorder,
                gcAllocationStatistics.isSteadyStateZeroAllocation,
                this.m_SampleFramePreparationSucceeded,
                effectiveSequence.IsSatisfied,
                effectiveSequence.FailureReason);
            string comparisonInvalidReason=!validForComparison&&!effectiveSequence.IsSatisfied
                ? effectiveSequence.FailureReason
                : ResolveComparisonInvalidReason(
                    validForComparison,reportDescriptor,this.m_Options.Request);
            BenchmarkReport report=new BenchmarkReport{
                schemaVersion=4,
                generatedUtc=DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture),
                unityVersion=Application.unityVersion,
                productName=Application.productName,
                platform=Application.platform.ToString(),
                developmentBuild=Debug.isDebugBuild,
                backend=reportDescriptor.Backend,
                benchmarkKind=this.m_Options.Request.BenchmarkKind.ToString(),
                cullingMode=this.m_Options.Request.CullingMode.ToString(),
                residencyMode=this.m_Options.Request.ResidencyMode.ToString(),
                contentFingerprint=reportDescriptor.ContentFingerprint,
                validForComparison=validForComparison,
                comparisonInvalidReason=comparisonInvalidReason,
                hasSequenceTime=effectiveSequence.HasSequenceTime,
                sequenceTimeSeconds=effectiveSequence.SequenceTimeSeconds,
                hasStreamingRange=effectiveSequence.HasStreamingRange,
                streamingStartSequenceTimeSeconds=effectiveSequence.StreamingStartSequenceTimeSeconds,
                streamingEndSequenceTimeSeconds=effectiveSequence.StreamingEndSequenceTimeSeconds,
                environment=BuildEnvironment(),
                qualityName=qualityName,
                screenWidth=Screen.width,
                screenHeight=Screen.height,
                vSyncCount=QualitySettings.vSyncCount,
                expectedQualityName=ExpectedQualityName,
                expectedScreenWidth=ExpectedScreenWidth,
                expectedScreenHeight=ExpectedScreenHeight,
                expectedVSyncCount=ExpectedVSyncCount,
                hasExpectedQuality=hasExpectedQuality,
                hasExpectedScreenResolution=hasExpectedScreenResolution,
                hasExpectedVSync=hasExpectedVSync,
                hasExpectedRuntimeConfiguration=hasExpectedRuntimeConfiguration,
                requestedBenchmarkScene=this.m_Options.RequestedScene,
                activeSceneName=activeScene.name,
                activeScenePath=activeScene.path,
                warmupFrames=this.m_Options.WarmupFrames,
                requestedSampleFrames=this.m_Options.SampleFrames,
                collectedSampleFrames=this.m_Frames.Count,
                frameTimingFeatureEnabled=this.m_FrameTimingFeatureEnabled,
                frameTimingSampleCount=frameTimingSampleCount,
                hasRequiredFrameTiming=hasRequiredFrameTiming,
                hasRequiredRecorders=hasRequiredRecorders,
                hasRequiredGcRecorder=hasRequiredGcRecorder,
                hasSteadyStateZeroGcAllocation=
                    gcAllocationStatistics.isSteadyStateZeroAllocation,
                scenePreparationSucceeded=this.m_ScenePreparationSucceeded,
                scenePreparationFailure=this.m_ScenePreparationFailure,
                counterCaptureSucceeded=this.m_CounterCaptureSucceeded,
                sampleFramePreparationSucceeded=this.m_SampleFramePreparationSucceeded,
                sampleFramePreparationFailure=this.m_SampleFramePreparationFailure,
                effectiveSequenceTimeContractSucceeded=effectiveSequence.IsSatisfied,
                effectiveSequenceTimeContractFailure=effectiveSequence.FailureReason,
                hasInvalidCapturedSampleDescriptor=this.m_HasInvalidCapturedSampleDescriptor,
                invalidCapturedSampleDescriptorReason=this.m_InvalidCapturedSampleDescriptorReason,
                recorderStatuses=recorderStatuses,
                postWarmupCpuFrameTiming=cpuFrameTiming,
                postWarmupGpuFrameTiming=gpuFrameTiming,
                postWarmupGcAllocation=gcAllocationStatistics,
                galaxyInternalMarkerStatistics=galaxyInternalMarkerStatistics,
                timings=new BenchmarkTimingSummary{
                    cpuFrameTiming=cpuFrameTiming,
                    gpuFrameTiming=gpuFrameTiming,
                    markerStatistics=markerStatistics,
                },
                counters=counterStatistics,
                gateP95LimitMs=GateP95LimitMs,
                gateMaximumLimitMs=GateMaximumLimitMs,
                gatePassed=gatePassed,
                benchmarkStatus=benchmarkStatus,
                incompleteReasons=incompleteReasons,
                profilerRecorderTimeUnit="nanoseconds",
                frames=this.m_Frames.ToArray(),
            };
            File.WriteAllText(outputPath,JsonUtility.ToJson(report,true),new UTF8Encoding(false));
            return outputPath;
        }
        private static BenchmarkMarkerStatistics[] BuildGalaxyInternalMarkerStatistics(IReadOnlyList<BenchmarkFrame>frames){
            return new[]{
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera",frames,static frame=>frame.galaxyDirectorApplyCameraNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.ResolveTarget",frames,static frame=>frame.galaxyDirectorApplyCameraResolveTargetNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.BuildLogicalPose",frames,static frame=>frame.galaxyDirectorApplyCameraBuildLogicalPoseNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.SyncTransform",frames,static frame=>frame.galaxyDirectorApplyCameraSyncTransformNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.ApplyKeyLight",frames,static frame=>frame.galaxyDirectorApplyCameraApplyKeyLightNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplySpin",frames,static frame=>frame.galaxyDirectorApplySpinNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplySpin.ResolveRotation",frames,static frame=>frame.galaxyDirectorApplySpinResolveRotationNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplySpin.SyncTransform",frames,static frame=>frame.galaxyDirectorApplySpinSyncTransformNanoseconds),
            };
        }

        private static BenchmarkMarkerStatistics[] BuildAllMarkerStatistics(
            IReadOnlyList<BenchmarkFrame>frames){
            return new[]{
                BuildMarkerStatistics("Omni.Logical.Transform.World",frames,static frame=>frame.logicalTransformWorldNanoseconds),
                BuildMarkerStatistics("Omni.Logical.RenderPose",frames,static frame=>frame.logicalRenderPoseNanoseconds),
                BuildMarkerStatistics("Omni.Radial.Camera.Prepare",frames,static frame=>frame.radialCameraPreparationNanoseconds),
                BuildMarkerStatistics("Omni.Radial.Culling",frames,static frame=>frame.radialCullingNanoseconds),
                BuildMarkerStatistics("Omni.Radial.Render.Bindings",frames,static frame=>frame.radialGlobalBindingsNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director",frames,static frame=>frame.galaxyDirectorNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.BodyRegistry",frames,static frame=>frame.galaxyBodyRegistryNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera",frames,static frame=>frame.galaxyDirectorApplyCameraNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.ResolveTarget",frames,static frame=>frame.galaxyDirectorApplyCameraResolveTargetNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.BuildLogicalPose",frames,static frame=>frame.galaxyDirectorApplyCameraBuildLogicalPoseNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.SyncTransform",frames,static frame=>frame.galaxyDirectorApplyCameraSyncTransformNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplyCamera.ApplyKeyLight",frames,static frame=>frame.galaxyDirectorApplyCameraApplyKeyLightNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplySpin",frames,static frame=>frame.galaxyDirectorApplySpinNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplySpin.ResolveRotation",frames,static frame=>frame.galaxyDirectorApplySpinResolveRotationNanoseconds),
                BuildMarkerStatistics("Omni.Galaxy.Director.ApplySpin.SyncTransform",frames,static frame=>frame.galaxyDirectorApplySpinSyncTransformNanoseconds),
                BuildMarkerStatistics("Omni.Saturn.Sequence.Evaluate",frames,static frame=>frame.saturnSequenceEvaluationNanoseconds),
                BuildMarkerStatistics("Omni.Saturn.Epoch.Rebuild",frames,static frame=>frame.saturnEpochRebuildNanoseconds),
                BuildMarkerStatistics("Omni.Saturn.BRG.Culling",frames,static frame=>frame.saturnBatchCullingNanoseconds),
                BuildMarkerStatistics("Omni.Saturn.BRG.InstanceWrite",frames,static frame=>frame.saturnInstanceWriteNanoseconds),
            };
        }

        private static BenchmarkCounterStatistics[] BuildCounterStatistics(
            IReadOnlyList<BenchmarkFrame>frames){
            return new[]{
                BuildCounterStatistics("cullingCandidateCount",frames,static frame=>frame.cullingCandidateCount),
                BuildCounterStatistics("frustumVisibleCount",frames,static frame=>frame.frustumVisibleCount),
                BuildCounterStatistics("visibleInstanceCount",frames,static frame=>frame.visibleInstanceCount),
                BuildCounterStatistics("omniRejectedCount",frames,static frame=>frame.omniRejectedCount),
                BuildCounterStatistics("instanceWriteCount",frames,static frame=>frame.instanceWriteCount),
                BuildCounterStatistics("drawCommandCount",frames,static frame=>frame.drawCommandCount),
                BuildCounterStatistics("epochRebuildCount",frames,static frame=>frame.epochRebuildCount),
                BuildCounterStatistics("failOpenCount",frames,static frame=>frame.failOpenCount),
                BuildCounterStatistics("staleViewContextCount",frames,static frame=>frame.staleViewContextCount),
                BuildCounterStatistics("indeterminateShellRelationCount",frames,static frame=>frame.indeterminateShellRelationCount),
            };
        }

        private static BenchmarkCounterStatistics BuildCounterStatistics(
            string counterName,
            IReadOnlyList<BenchmarkFrame>frames,
            Func<BenchmarkFrame,long>selector){
            List<long> values=new List<long>(frames.Count);
            long total=0L;
            for(int index=0;index<frames.Count;index++){
                long value=selector(frames[index]);
                if(value<0L){
                    value=0L;
                }

                values.Add(value);
                total+=value;
            }

            values.Sort();
            if(values.Count==0){
                return new BenchmarkCounterStatistics{counterName=counterName};
            }

            int p95Index=Mathf.Clamp(
                Mathf.CeilToInt(values.Count*0.95f)-1,0,values.Count-1);
            return new BenchmarkCounterStatistics{
                counterName=counterName,
                sampleCount=values.Count,
                total=total,
                meanPerFrame=(double)total/values.Count,
                p95PerFrame=values[p95Index],
                maximumPerFrame=values[values.Count-1],
            };
        }

        private static BenchmarkGcAllocationStatistics BuildGcAllocationStatistics(
            IReadOnlyList<BenchmarkFrame>frames){
            List<long> values=new List<long>(frames.Count);
            long total=0L;
            bool isZero=true;
            for(int index=0;index<frames.Count;index++){
                long value=frames[index].gcAllocatedBytes;
                if(value<0L){
                    value=0L;
                }

                if(value!=0L){
                    isZero=false;
                }

                values.Add(value);
                total+=value;
            }

            values.Sort();
            if(values.Count==0){
                return new BenchmarkGcAllocationStatistics{
                    isSteadyStateZeroAllocation=false,
                };
            }

            int p95Index=Mathf.Clamp(
                Mathf.CeilToInt(values.Count*0.95f)-1,0,values.Count-1);
            return new BenchmarkGcAllocationStatistics{
                hasData=true,
                sampleCount=values.Count,
                totalBytes=total,
                meanBytesPerFrame=(double)total/values.Count,
                p95BytesPerFrame=values[p95Index],
                maximumBytesPerFrame=values[values.Count-1],
                isSteadyStateZeroAllocation=isZero,
            };
        }

        private static BenchmarkEnvironment BuildEnvironment(){
            return new BenchmarkEnvironment{
                operatingSystem=SystemInfo.operatingSystem,
                processorType=SystemInfo.processorType,
                processorCount=SystemInfo.processorCount,
                systemMemorySizeMb=SystemInfo.systemMemorySize,
                graphicsDeviceName=SystemInfo.graphicsDeviceName,
                graphicsDeviceVendor=SystemInfo.graphicsDeviceVendor,
                graphicsDeviceVersion=SystemInfo.graphicsDeviceVersion,
                graphicsDeviceType=SystemInfo.graphicsDeviceType.ToString(),
                graphicsMemorySizeMb=SystemInfo.graphicsMemorySize,
                graphicsMultiThreaded=SystemInfo.graphicsMultiThreaded,
                targetFrameRate=Application.targetFrameRate,
            };
        }

        private static string ResolveComparisonInvalidReason(
            bool validForComparison,
            OmniBenchmarkSceneDescriptor descriptor,
            OmniBenchmarkRequest request){
            if(validForComparison){
                return string.Empty;
            }

            if(!string.IsNullOrWhiteSpace(descriptor.ComparisonInvalidReason)){
                return descriptor.ComparisonInvalidReason;
            }

            if(request.IsDiagnosticOnly){
                return "diagnostic_culling_mode";
            }

            if(string.IsNullOrWhiteSpace(descriptor.ContentFingerprint)){
                return "content_fingerprint_missing";
            }

            if(IsNonComparisonBackend(descriptor.Backend)){
                return "non_comparison_backend";
            }

            return "measurement_contract_incomplete";
        }

        private static bool HasRequiredGcRecorder(ProfilerRecorder recorder){
            return recorder.Valid&&recorder.UnitType==ProfilerMarkerDataUnit.Bytes;
        }

        private static BenchmarkMarkerStatistics BuildMarkerStatistics(string markerName,IReadOnlyList<BenchmarkFrame>frames,Func<BenchmarkFrame,long>selector){
            List<float> values=new List<float>(frames.Count);
            for(int index=0;index<frames.Count;index++){
                long nanoseconds=selector(frames[index]);
                if(nanoseconds>0){ values.Add(nanoseconds/1000000.0f); }
            }
            values.Sort();
            if(values.Count==0){ return new BenchmarkMarkerStatistics{markerName=markerName}; }
            int p95Index=Mathf.Clamp(Mathf.CeilToInt(values.Count*0.95f)-1,0,values.Count-1);
            float total=0.0f;
            for(int index=0;index<values.Count;index++){ total+=values[index]; }
            return new BenchmarkMarkerStatistics{markerName=markerName,hasData=true,sampleCount=values.Count,meanMs=total/values.Count,p95Ms=values[p95Index],maximumMs=values[values.Count-1]};
        }
        private static int CountFrameTimingSamples(IReadOnlyList<BenchmarkFrame>frames){
            int count=0;
            for(int index=0;index<frames.Count;index++){
                if(frames[index].hasFrameTiming){
                    count++;
                }
            }

            return count;
        }

        private static BenchmarkTimingStatistics BuildFrameTimingStatistics(
            IReadOnlyList<BenchmarkFrame>frames,bool useCpuFrameTime){
            var values=new List<float>(frames.Count);
            for(int index=0;index<frames.Count;index++){
                BenchmarkFrame frame=frames[index];
                if(!frame.hasFrameTiming){
                    continue;
                }

                float value;
                if(useCpuFrameTime){
                    value=frame.cpuFrameTimeMs;
                }else{
                    value=frame.gpuFrameTimeMs;
                }

                if(IsValidFrameTimingValue(value)){
                    values.Add(value);
                }
            }

            if(values.Count==0){
                return new BenchmarkTimingStatistics{
                    hasData=false,
                    sampleCount=0,
                    p95Ms=0.0f,
                    maximumMs=0.0f,
                };
            }

            values.Sort();
            int p95Index=(int)Math.Ceiling(values.Count*0.95)-1;
            if(p95Index<0){
                p95Index=0;
            }else if(p95Index>=values.Count){
                p95Index=values.Count-1;
            }

            return new BenchmarkTimingStatistics{
                hasData=true,
                sampleCount=values.Count,
                p95Ms=values[p95Index],
                maximumMs=values[values.Count-1],
            };
        }

        /// <summary>
        /// PlayerのFrameTiming値が正の有限ミリ秒かを返します。GPUの0msは未対応値として除外します。
        /// </summary>
        internal static bool IsValidFrameTimingValue(float value){
            return value>0.0f&&!float.IsNaN(value)&&!float.IsInfinity(value);
        }

        private static bool IsTimingGatePassed(
            bool isBenchmarkComplete,
            BenchmarkTimingStatistics cpuFrameTiming,
            BenchmarkTimingStatistics gpuFrameTiming,
            bool hasSteadyStateZeroGcAllocation){
            if(!isBenchmarkComplete||!hasSteadyStateZeroGcAllocation){
                return false;
            }

            if(!cpuFrameTiming.hasData||!gpuFrameTiming.hasData){
                return false;
            }

            return cpuFrameTiming.p95Ms<=GateP95LimitMs&&
                cpuFrameTiming.maximumMs<=GateMaximumLimitMs&&
                gpuFrameTiming.p95Ms<=GateP95LimitMs&&
                gpuFrameTiming.maximumMs<=GateMaximumLimitMs;
        }

        private RecorderStatus[] CreateRecorderStatuses(){
            return new[]{
                CreateRecorderStatus(
                    "Omni.Logical.Transform.World",
                    this.m_LogicalTransformWorldRecorder),
                CreateRecorderStatus(
                    "Omni.Logical.RenderPose",
                    this.m_LogicalRenderPoseRecorder),
                CreateRecorderStatus(
                    "Omni.Radial.Camera.Prepare",
                    this.m_RadialCameraPreparationRecorder),
                CreateRecorderStatus(
                    "Omni.Radial.Culling",
                    this.m_RadialCullingRecorder),
                CreateRecorderStatus(
                    "Omni.Radial.Render.Bindings",
                    this.m_RadialGlobalBindingsRecorder),
                CreateRecorderStatus(
                    "Omni.Saturn.Sequence.Evaluate",
                    this.m_SaturnSequenceEvaluationRecorder),
                CreateRecorderStatus(
                    "Omni.Saturn.Epoch.Rebuild",
                    this.m_SaturnEpochRebuildRecorder),
                CreateRecorderStatus(
                    "Omni.Saturn.BRG.Culling",
                    this.m_SaturnBatchCullingRecorder),
                CreateRecorderStatus(
                    "Omni.Saturn.BRG.InstanceWrite",
                    this.m_SaturnInstanceWriteRecorder),
                CreateRecorderStatus(
                    "Omni.Galaxy.Director",
                    this.m_GalaxyDirectorRecorder),
                CreateRecorderStatus(
                    "Omni.Galaxy.BodyRegistry",
                    this.m_GalaxyBodyRegistryRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera",this.m_GalaxyDirectorApplyCameraRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera.ResolveTarget",this.m_GalaxyDirectorApplyCameraResolveTargetRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera.BuildLogicalPose",this.m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera.SyncTransform",this.m_GalaxyDirectorApplyCameraSyncTransformRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplyCamera.ApplyKeyLight",this.m_GalaxyDirectorApplyCameraApplyKeyLightRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplySpin",this.m_GalaxyDirectorApplySpinRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplySpin.ResolveRotation",this.m_GalaxyDirectorApplySpinResolveRotationRecorder),
                CreateRecorderStatus("Omni.Galaxy.Director.ApplySpin.SyncTransform",this.m_GalaxyDirectorApplySpinSyncTransformRecorder),            };
        }

        private static RecorderStatus CreateRecorderStatus(
            string markerName,ProfilerRecorder recorder){
            bool valid=recorder.Valid;
            string unitType=ProfilerMarkerDataUnit.Undefined.ToString();
            bool hasRequiredTimeUnit=false;
            if(valid){
                ProfilerMarkerDataUnit dataUnit=recorder.UnitType;
                unitType=dataUnit.ToString();
                if(dataUnit==ProfilerMarkerDataUnit.TimeNanoseconds){
                    hasRequiredTimeUnit=true;
                }
            }

            return new RecorderStatus{
                markerName=markerName,
                valid=valid,
                unitType=unitType,
                hasRequiredTimeUnit=hasRequiredTimeUnit,
            };
        }

        private static bool HasRequiredRecorders(IReadOnlyList<RecorderStatus>recorderStatuses){
            for(int index=0;index<recorderStatuses.Count;index++){
                if(!recorderStatuses[index].valid||
                    !recorderStatuses[index].hasRequiredTimeUnit){
                    return false;
                }
            }

            return recorderStatuses.Count>0;
        }

        private static EffectiveSequenceSummary BuildEffectiveSequenceSummary(
            OmniBenchmarkRequest request,IReadOnlyList<BenchmarkFrame> frames){
            bool requiresEffectiveTime=RequiresEffectiveSequenceDriver(request);
            bool isStreaming=request.BenchmarkKind==OmniBenchmarkKind.SaturnStreaming||request.HasStreamingRange;
            if(!requiresEffectiveTime){
                return new EffectiveSequenceSummary(
                    true,string.Empty,request.HasSequenceTime,request.SequenceTimeSeconds,
                    request.HasStreamingRange,request.StreamingStartSequenceTimeSeconds,
                    request.StreamingEndSequenceTimeSeconds);
            }

            if(frames==null||frames.Count==0){
                return EffectiveSequenceSummary.Failure("effective_sequence_time_missing");
            }

            double firstSequenceTime=0.0;
            double previousSequenceTime=0.0;
            int expectedSampleCount=request.SampleFrames>0?request.SampleFrames:frames.Count;
            for(int index=0;index<frames.Count;index++){
                BenchmarkFrame frame=frames[index];
                if(!frame.hasEffectiveSequenceTime||!IsFiniteSequenceTime(frame.effectiveSequenceTimeSeconds)){
                    return EffectiveSequenceSummary.Failure("effective_sequence_time_missing");
                }

                double actualSequenceTime=frame.effectiveSequenceTimeSeconds;
                if(index==0){
                    firstSequenceTime=actualSequenceTime;
                }else if(isStreaming){
                    if(actualSequenceTime<previousSequenceTime){
                        return EffectiveSequenceSummary.Failure("effective_streaming_sequence_nonmonotonic");
                    }
                }else if(!AreSequenceTimesEquivalent(actualSequenceTime,firstSequenceTime)){
                    return EffectiveSequenceSummary.Failure("effective_fixed_sequence_time_mismatch");
                }

                if(request.HasSequenceTime&&!isStreaming&&
                    !AreSequenceTimesEquivalent(actualSequenceTime,request.SequenceTimeSeconds)){
                    return EffectiveSequenceSummary.Failure("effective_sequence_time_mismatch");
                }

                if(request.HasStreamingRange){
                    double progress=expectedSampleCount<=1?0.0:(double)index/(expectedSampleCount-1);
                    double expectedSequenceTime=request.StreamingStartSequenceTimeSeconds+
                        ((request.StreamingEndSequenceTimeSeconds-request.StreamingStartSequenceTimeSeconds)*progress);
                    if(!AreSequenceTimesEquivalent(actualSequenceTime,expectedSequenceTime)){
                        return EffectiveSequenceSummary.Failure("effective_streaming_sequence_time_mismatch");
                    }
                }

                previousSequenceTime=actualSequenceTime;
            }

            return isStreaming
                ? new EffectiveSequenceSummary(true,string.Empty,false,0.0,true,firstSequenceTime,previousSequenceTime)
                : new EffectiveSequenceSummary(true,string.Empty,true,firstSequenceTime,false,0.0,0.0);
        }

        private static bool IsFiniteSequenceTime(double value){
            return !double.IsNaN(value)&&!double.IsInfinity(value);
        }

        private static bool AreSequenceTimesEquivalent(double left,double right){
            if(!IsFiniteSequenceTime(left)||!IsFiniteSequenceTime(right)){
                return false;
            }

            double scale=Math.Max(1.0,Math.Max(Math.Abs(left),Math.Abs(right)));
            return Math.Abs(left-right)<=scale*1.0e-12;
        }
        private static string[] BuildIncompleteReasons(
            int requestedSampleFrames,
            int collectedSampleFrames,
            bool hasRequiredFrameTiming,
            bool hasRequiredRecorders,
            bool hasExpectedQuality,
            bool hasExpectedScreenResolution,
            bool hasExpectedVSync,
            bool scenePreparationSucceeded,
            bool counterCaptureSucceeded,
            bool hasRequiredGcRecorder,
            bool hasSteadyStateZeroGcAllocation,
            bool sampleFramePreparationSucceeded,
            bool effectiveSequenceTimeContractSucceeded,
            string effectiveSequenceTimeContractFailure){
            var reasons=new List<string>();
            if(collectedSampleFrames!=requestedSampleFrames){
                reasons.Add("sample_count_mismatch");
            }

            if(!hasRequiredFrameTiming){
                reasons.Add("frame_timing_missing");
            }

            if(!hasRequiredRecorders){
                reasons.Add("recorder_missing_or_non_time_unit");
            }

            if(!hasRequiredGcRecorder){
                reasons.Add("gc_recorder_missing_or_non_byte_unit");
            }

            if(!hasSteadyStateZeroGcAllocation){
                reasons.Add("gc_allocation_nonzero");
            }

            if(!scenePreparationSucceeded){
                reasons.Add("scene_benchmark_preparation_failed");
            }

            if(!counterCaptureSucceeded){
                reasons.Add("scene_counter_capture_failed");
            }

            if(!sampleFramePreparationSucceeded){
                reasons.Add("scene_sample_frame_preparation_failed");
            }
            if(!effectiveSequenceTimeContractSucceeded){
                reasons.Add(string.IsNullOrWhiteSpace(effectiveSequenceTimeContractFailure)?
                    "effective_sequence_time_contract_failed":effectiveSequenceTimeContractFailure);
            }
            if(!hasExpectedQuality){
                reasons.Add("quality_mismatch");
            }

            if(!hasExpectedScreenResolution){
                reasons.Add("resolution_mismatch");
            }

            if(!hasExpectedVSync){
                reasons.Add("vsync_mismatch");
            }

            return reasons.ToArray();
        }
        private void DisposeRecorders(){
            if(!this.m_RecordersStarted){
                return;
            }

            this.m_LogicalTransformWorldRecorder.Dispose();
            this.m_LogicalRenderPoseRecorder.Dispose();
            this.m_RadialCameraPreparationRecorder.Dispose();
            this.m_RadialCullingRecorder.Dispose();
            this.m_RadialGlobalBindingsRecorder.Dispose();
            this.m_GcAllocatedInFrameRecorder.Dispose();
            this.m_SaturnSequenceEvaluationRecorder.Dispose();
            this.m_SaturnEpochRebuildRecorder.Dispose();
            this.m_SaturnBatchCullingRecorder.Dispose();
            this.m_SaturnInstanceWriteRecorder.Dispose();
            this.m_GalaxyDirectorRecorder.Dispose();
            this.m_GalaxyBodyRegistryRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraResolveTargetRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraBuildLogicalPoseRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraSyncTransformRecorder.Dispose();
            this.m_GalaxyDirectorApplyCameraApplyKeyLightRecorder.Dispose();
            this.m_GalaxyDirectorApplySpinRecorder.Dispose();
            this.m_GalaxyDirectorApplySpinResolveRotationRecorder.Dispose();
            this.m_GalaxyDirectorApplySpinSyncTransformRecorder.Dispose();
            this.m_RecordersStarted=false;
        }

        private static long ReadRecorderValue(ProfilerRecorder recorder){
            if(recorder.Valid){
                return recorder.LastValue;
            }

            return 0L;
        }

        private static BenchmarkOptions ParseOptions(IReadOnlyList<string> arguments){
            int warmupFrames=ReadPositiveIntArgument(
                arguments,WarmupArgument,DefaultWarmupFrames);
            int sampleFrames=ReadPositiveIntArgument(
                arguments,FrameCountArgument,DefaultSampleFrames);
            string outputDirectory=ReadStringArgument(arguments,OutputArgument);
            if(string.IsNullOrWhiteSpace(outputDirectory)){
                outputDirectory=Path.Combine(Application.persistentDataPath,"OmniPerformance");
            }

            string requestedScene=ReadStringArgument(arguments,BenchmarkSceneArgument);
            OmniBenchmarkKind benchmarkKind=ReadBenchmarkKind(
                arguments,ResolveDefaultBenchmarkKind(requestedScene));
            OmniBenchmarkCullingMode cullingMode=ReadEnumArgument(
                arguments,CullingModeArgument,OmniBenchmarkCullingMode.Unspecified);
            OmniBenchmarkResidencyMode residencyMode=ReadEnumArgument(
                arguments,ResidencyModeArgument,ResolveDefaultResidencyMode(benchmarkKind));
            bool hasSequenceTime=TryReadFiniteDoubleArgument(
                arguments,SequenceTimeArgument,out double sequenceTimeSeconds);
            bool hasStreamingStart=TryReadFiniteDoubleArgument(
                arguments,StreamingStartSequenceTimeArgument,
                out double streamingStartSequenceTimeSeconds);
            bool hasStreamingEnd=TryReadFiniteDoubleArgument(
                arguments,StreamingEndSequenceTimeArgument,
                out double streamingEndSequenceTimeSeconds);
            OmniBenchmarkRequest request=new OmniBenchmarkRequest(
                requestedScene,
                benchmarkKind,
                cullingMode,
                residencyMode,
                sequenceTimeSeconds,
                hasSequenceTime,
                streamingStartSequenceTimeSeconds,
                streamingEndSequenceTimeSeconds,
                hasStreamingStart&&hasStreamingEnd,
                warmupFrames,
                sampleFrames);
            bool quitWhenComplete=IsAutoQuitRequested(arguments);
            return new BenchmarkOptions(
                warmupFrames,sampleFrames,Path.GetFullPath(outputDirectory),request,quitWhenComplete);
        }

        private static OmniBenchmarkKind ResolveDefaultBenchmarkKind(string requestedScene){
            if(string.Equals(requestedScene,"Galaxy",StringComparison.OrdinalIgnoreCase)){
                return OmniBenchmarkKind.GalaxyRegression;
            }

            if(string.Equals(requestedScene,"Scale",StringComparison.OrdinalIgnoreCase)){
                return OmniBenchmarkKind.Scale;
            }

            if(string.Equals(requestedScene,"Saturn",StringComparison.OrdinalIgnoreCase)){
                return OmniBenchmarkKind.SaturnStandard;
            }

            return OmniBenchmarkKind.Unspecified;
        }

        private static OmniBenchmarkResidencyMode ResolveDefaultResidencyMode(
            OmniBenchmarkKind benchmarkKind){
            if(benchmarkKind==OmniBenchmarkKind.SaturnLargeResident){
                return OmniBenchmarkResidencyMode.Resident;
            }

            if(benchmarkKind==OmniBenchmarkKind.SaturnStreaming){
                return OmniBenchmarkResidencyMode.Streaming;
            }

            return OmniBenchmarkResidencyMode.Unspecified;
        }

        private static OmniBenchmarkKind ReadBenchmarkKind(
            IReadOnlyList<string> arguments,OmniBenchmarkKind fallback){
            return ReadEnumArgument(arguments,BenchmarkKindArgument,fallback);
        }

        private static TEnum ReadEnumArgument<TEnum>(
            IReadOnlyList<string> arguments,
            string argumentName,
            TEnum fallback)
            where TEnum:struct{
            string value=ReadStringArgument(arguments,argumentName);
            if(Enum.TryParse(value,true,out TEnum parsed)&&
                Enum.IsDefined(typeof(TEnum),parsed)){
                return parsed;
            }

            return fallback;
        }

        private static bool TryReadFiniteDoubleArgument(
            IReadOnlyList<string> arguments,
            string argumentName,
            out double result){
            string value=ReadStringArgument(arguments,argumentName);
            if(double.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out result)&&
                !double.IsNaN(result)&&
                !double.IsInfinity(result)){
                return true;
            }

            result=0.0;
            return false;
        }

        private static int ReadPositiveIntArgument(
            IReadOnlyList<string> arguments,string argumentName,int fallback){
            string value=ReadStringArgument(arguments,argumentName);
            int parsed;
            if(int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out parsed)&&parsed>0){
                return parsed;
            }

            return fallback;
        }

        private static string GetActiveQualityName(){
            int qualityIndex=QualitySettings.GetQualityLevel();
            string[] qualityNames=QualitySettings.names;
            if(qualityNames==null||qualityIndex<0||qualityIndex>=qualityNames.Length){
                return null;
            }

            return qualityNames[qualityIndex];
        }

        private static string ReadStringArgument(IReadOnlyList<string> arguments,string argumentName){
            if(arguments==null){
                return null;
            }

            for(int index=0;index+1<arguments.Count;index++){
                if(string.Equals(arguments[index],argumentName,StringComparison.Ordinal)){
                    return arguments[index+1];
                }
            }

            return null;
        }

        private readonly struct BenchmarkOptions{
            public int WarmupFrames{get;}
            public int SampleFrames{get;}
            public string OutputDirectory{get;}
            public OmniBenchmarkRequest Request{get;}
            public string RequestedScene{
                get{
                    return this.Request.RequestedScene;
                }
            }
            public bool QuitWhenComplete{get;}

            public BenchmarkOptions(
                int warmupFrames,
                int sampleFrames,
                string outputDirectory,
                OmniBenchmarkRequest request,
                bool quitWhenComplete){
                this.WarmupFrames=warmupFrames;
                this.SampleFrames=sampleFrames;
                this.OutputDirectory=outputDirectory;
                this.Request=request;
                this.QuitWhenComplete=quitWhenComplete;
            }
        }

        [Serializable]
        private struct RecorderStatus{
            public string markerName;
            public bool valid;
            public string unitType;
            public bool hasRequiredTimeUnit;
        }

        [Serializable]
        private struct BenchmarkMarkerStatistics{
            public string markerName;
            public bool hasData;
            public int sampleCount;
            public float meanMs;
            public float p95Ms;
            public float maximumMs;
        }
        [Serializable]
        private struct BenchmarkTimingStatistics{
            public bool hasData;
            public int sampleCount;
            public float p95Ms;
            public float maximumMs;
        }
        [Serializable]
        private struct BenchmarkTimingSummary{
            public BenchmarkTimingStatistics cpuFrameTiming;
            public BenchmarkTimingStatistics gpuFrameTiming;
            public BenchmarkMarkerStatistics[] markerStatistics;
        }

        [Serializable]
        private struct BenchmarkCounterStatistics{
            public string counterName;
            public int sampleCount;
            public long total;
            public double meanPerFrame;
            public long p95PerFrame;
            public long maximumPerFrame;
        }

        [Serializable]
        private struct BenchmarkGcAllocationStatistics{
            public bool hasData;
            public int sampleCount;
            public long totalBytes;
            public double meanBytesPerFrame;
            public long p95BytesPerFrame;
            public long maximumBytesPerFrame;
            public bool isSteadyStateZeroAllocation;
        }

        [Serializable]
        private struct BenchmarkEnvironment{
            public string operatingSystem;
            public string processorType;
            public int processorCount;
            public int systemMemorySizeMb;
            public string graphicsDeviceName;
            public string graphicsDeviceVendor;
            public string graphicsDeviceVersion;
            public string graphicsDeviceType;
            public int graphicsMemorySizeMb;
            public bool graphicsMultiThreaded;
            public int targetFrameRate;
        }

        private readonly struct EffectiveSequenceSummary{
            public bool IsSatisfied{get;}
            public string FailureReason{get;}
            public bool HasSequenceTime{get;}
            public double SequenceTimeSeconds{get;}
            public bool HasStreamingRange{get;}
            public double StreamingStartSequenceTimeSeconds{get;}
            public double StreamingEndSequenceTimeSeconds{get;}

            public EffectiveSequenceSummary(
                bool isSatisfied,
                string failureReason,
                bool hasSequenceTime,
                double sequenceTimeSeconds,
                bool hasStreamingRange,
                double streamingStartSequenceTimeSeconds,
                double streamingEndSequenceTimeSeconds){
                this.IsSatisfied=isSatisfied;
                this.FailureReason=failureReason??string.Empty;
                this.HasSequenceTime=hasSequenceTime;
                this.SequenceTimeSeconds=sequenceTimeSeconds;
                this.HasStreamingRange=hasStreamingRange;
                this.StreamingStartSequenceTimeSeconds=streamingStartSequenceTimeSeconds;
                this.StreamingEndSequenceTimeSeconds=streamingEndSequenceTimeSeconds;
            }

            public static EffectiveSequenceSummary Failure(string reason){
                return new EffectiveSequenceSummary(false,reason,false,0.0,false,0.0,0.0);
            }
        }
        [Serializable]
        private sealed class BenchmarkReport{
            public int schemaVersion;
            public string generatedUtc;
            public string unityVersion;
            public string productName;
            public string platform;
            public bool developmentBuild;
            public string backend;
            public string benchmarkKind;
            public string cullingMode;
            public string residencyMode;
            public string contentFingerprint;
            public bool validForComparison;
            public string comparisonInvalidReason;
            public bool hasSequenceTime;
            public double sequenceTimeSeconds;
            public bool hasStreamingRange;
            public double streamingStartSequenceTimeSeconds;
            public double streamingEndSequenceTimeSeconds;
            public BenchmarkEnvironment environment;
            public string qualityName;
            public int screenWidth;
            public int screenHeight;
            public int vSyncCount;
            public string expectedQualityName;
            public int expectedScreenWidth;
            public int expectedScreenHeight;
            public int expectedVSyncCount;
            public bool hasExpectedQuality;
            public bool hasExpectedScreenResolution;
            public bool hasExpectedVSync;
            public bool hasExpectedRuntimeConfiguration;
            public string requestedBenchmarkScene;
            public string activeSceneName;
            public string activeScenePath;
            public int warmupFrames;
            public int requestedSampleFrames;
            public int collectedSampleFrames;
            public bool frameTimingFeatureEnabled;
            public int frameTimingSampleCount;
            public bool hasRequiredFrameTiming;
            public bool hasRequiredRecorders;
            public bool hasRequiredGcRecorder;
            public bool hasSteadyStateZeroGcAllocation;
            public bool scenePreparationSucceeded;
            public string scenePreparationFailure;
            public bool counterCaptureSucceeded;
            public bool sampleFramePreparationSucceeded;
            public string sampleFramePreparationFailure;
            public bool effectiveSequenceTimeContractSucceeded;
            public string effectiveSequenceTimeContractFailure;
            public bool hasInvalidCapturedSampleDescriptor;
            public string invalidCapturedSampleDescriptorReason;
            public RecorderStatus[] recorderStatuses;
            public BenchmarkTimingStatistics postWarmupCpuFrameTiming;
            public BenchmarkTimingStatistics postWarmupGpuFrameTiming;
            public BenchmarkGcAllocationStatistics postWarmupGcAllocation;
            public BenchmarkTimingSummary timings;
            public BenchmarkCounterStatistics[] counters;
            public BenchmarkMarkerStatistics[] galaxyInternalMarkerStatistics;
            public float gateP95LimitMs;
            public float gateMaximumLimitMs;
            public bool gatePassed;
            public string benchmarkStatus;
            public string[] incompleteReasons;
            public string profilerRecorderTimeUnit;
            public BenchmarkFrame[] frames;
        }

        [Serializable]
        private struct BenchmarkFrame{
            public int frameNumber;
            public bool hasEffectiveSequenceTime;
            public double effectiveSequenceTimeSeconds;
            public bool hasFrameTiming;
            public float cpuFrameTimeMs;
            public float cpuMainThreadFrameTimeMs;
            public float cpuRenderThreadFrameTimeMs;
            public float cpuPresentWaitTimeMs;
            public float gpuFrameTimeMs;
            public ulong frameStartTimestamp;
            public long logicalTransformWorldNanoseconds;
            public long logicalRenderPoseNanoseconds;
            public long radialCameraPreparationNanoseconds;
            public long radialCullingNanoseconds;
            public long radialGlobalBindingsNanoseconds;
            public long gcAllocatedBytes;
            public long saturnSequenceEvaluationNanoseconds;
            public long saturnEpochRebuildNanoseconds;
            public long saturnBatchCullingNanoseconds;
            public long saturnInstanceWriteNanoseconds;
            public long cullingCandidateCount;
            public long frustumVisibleCount;
            public long visibleInstanceCount;
            public long omniRejectedCount;
            public long instanceWriteCount;
            public long drawCommandCount;
            public long epochRebuildCount;
            public long failOpenCount;
            public long staleViewContextCount;
            public long indeterminateShellRelationCount;
            public long galaxyDirectorNanoseconds;
            public long galaxyBodyRegistryNanoseconds;
            public long galaxyDirectorApplyCameraNanoseconds;
            public long galaxyDirectorApplyCameraResolveTargetNanoseconds;
            public long galaxyDirectorApplyCameraBuildLogicalPoseNanoseconds;
            public long galaxyDirectorApplyCameraSyncTransformNanoseconds;
            public long galaxyDirectorApplyCameraApplyKeyLightNanoseconds;
            public long galaxyDirectorApplySpinNanoseconds;
            public long galaxyDirectorApplySpinResolveRotationNanoseconds;
            public long galaxyDirectorApplySpinSyncTransformNanoseconds;
        }
    }
}
