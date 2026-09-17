using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Diagnostics{
    /// <summary>
    /// Saturn Large ResidentのFrustumOnly/Omni計測JSONを、同一コンテンツ・同一環境の
    /// 比較として成立させられるか判定します。
    /// </summary>
    /// <remarks>
    /// この型は<c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c>の性能測定成果物だけを読む純粋な
    /// バリデータです。Scene、GPU、Player設定、入力JSONを変更せず、計測値の補完や
    /// 閾値緩和も行いません。
    /// </remarks>
    public static class OmniBenchmarkComparisonValidator{
        /// <summary>比較対象に必要なベンチマークJSON schemaです。</summary>
        public const int RequiredSchemaVersion=6;
        /// <summary>比較対象に必要なwarmupフレーム数です。</summary>
        public const int RequiredWarmupFrames=120;
        /// <summary>比較対象に必要な有効FrameTiming標本数です。</summary>
        public const int RequiredSampleFrames=600;
        /// <summary>比較対象に必要な固定SequenceTime（秒）です。</summary>
        public const double RequiredSequenceTimeSeconds=156.0;
        /// <summary>比較対象に必要な画面幅です。</summary>
        public const int RequiredScreenWidth=1920;
        /// <summary>比較対象に必要な画面高です。</summary>
        public const int RequiredScreenHeight=1080;
        /// <summary>比較対象に必要なvSync設定値です。</summary>
        public const int RequiredVSyncCount=0;
        /// <summary>CPU/GPU P95の絶対性能ゲート（ms）です。</summary>
        public const float RequiredP95LimitMs=16.67f;
        /// <summary>CPU/GPU最大値の絶対性能ゲート（ms）です。</summary>
        public const float RequiredMaximumLimitMs=33.3f;
        /// <summary>リングのカリング処理を示すProfiler marker名です。</summary>
        public const string RingCullingMarkerName="Omni.Saturn.BRG.Culling";

        private const string ExpectedKind="SaturnLargeResident";
        private const string ExpectedResidency="Resident";
        private const string ExpectedSceneName="Saturn";
        private const string ExpectedScenePath="Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity";
        private const string ExpectedBackend="BRG";
        private const string ExpectedQuality="PC High";
        private const string CandidateCounter="cullingCandidateCount";
        private const string InstanceWriteCounter="instanceWriteCount";
        private const string WorkingSetWriteCounter="workingSetWriteCount";
        private const string VisibleCounter="visibleInstanceCount";
        private const string FinalVisibleIdWriteCounter="finalVisibleIdWriteCount";
        private const string FailOpenCounter="failOpenCount";
        private const string StaleViewCounter="staleViewContextCount";
        private const string IndeterminateCounter="indeterminateShellRelationCount";

        /// <summary>
        /// FrustumOnlyとOmniのschema v4 JSONを比較し、性能比較として有効かを判定します。
        /// </summary>
        /// <param name="frustumOnlyJson">
        /// <c>FrustumOnly</c>で取得したJSON本文です。null、空、schema不一致は不合格です。
        /// </param>
        /// <param name="omniJson">
        /// <c>Omni</c>で取得したJSON本文です。null、空、schema不一致は不合格です。
        /// </param>
        /// <returns>判定と機械可読な不合格理由です。入力内容や外部状態を変更しません。</returns>
        public static OmniBenchmarkComparisonResult ValidateJson(
            string frustumOnlyJson,string omniJson){
            var failures=new List<string>();
            Report frustum=Deserialize(frustumOnlyJson,"frustum",failures);
            Report omni=Deserialize(omniJson,"omni",failures);
            if(frustum==null||omni==null){
                return Result(failures,null,null,null,null,null,null);
            }

            ValidateReport(frustum,"frustum","FrustumOnly",failures);
            ValidateReport(omni,"omni","Omni",failures);
            ValidatePair(frustum,omni,failures);

            CounterStats frustumCandidates=RequireCounter(
                frustum,CandidateCounter,"frustum",failures);
            CounterStats omniCandidates=RequireCounter(
                omni,CandidateCounter,"omni",failures);
            CounterStats frustumWrites=RequireWorkingSetWrites(
                frustum,"frustum",failures);
            CounterStats omniWrites=RequireWorkingSetWrites(
                omni,"omni",failures);
            CounterStats frustumVisible=RequireCounter(
                frustum,VisibleCounter,"frustum",failures);
            CounterStats omniVisible=RequireCounter(
                omni,VisibleCounter,"omni",failures);

            ValidateCounter(frustumCandidates,"frustum",CandidateCounter,failures);
            ValidateCounter(omniCandidates,"omni",CandidateCounter,failures);
            ValidateCounter(frustumWrites,"frustum",CounterName(frustumWrites),failures);
            ValidateCounter(omniWrites,"omni",CounterName(omniWrites),failures);
            ValidateCounter(frustumVisible,"frustum",VisibleCounter,failures);
            ValidateCounter(omniVisible,"omni",VisibleCounter,failures);

            double candidateReduction=ValidateReduction(
                frustumCandidates,omniCandidates,
                "candidate_reduction_below_50_percent",failures);
            double instanceWriteReduction=ValidateReduction(
                frustumWrites,omniWrites,
                "instance_write_reduction_below_50_percent",failures);
            ValidateVisibleCounts(frustumVisible,omniVisible,failures);
            ValidateOptionalFinalVisibleIdWrites(frustum,omni,failures);

            MarkerStats frustumMarker=RequireMarker(
                frustum,RingCullingMarkerName,"frustum",failures);
            MarkerStats omniMarker=RequireMarker(
                omni,RingCullingMarkerName,"omni",failures);
            double markerImprovement=ValidateMarkerImprovement(
                frustumMarker,omniMarker,failures);

            return Result(
                failures,frustumCandidates,omniCandidates,frustumWrites,omniWrites,
                frustumMarker,omniMarker,candidateReduction,instanceWriteReduction,
                markerImprovement);
        }

        private static OmniBenchmarkComparisonResult Result(
            List<string> failures,CounterStats frustumCandidates,
            CounterStats omniCandidates,CounterStats frustumWrites,
            CounterStats omniWrites,MarkerStats frustumMarker,MarkerStats omniMarker,
            double candidateReduction=double.NaN,
            double instanceWriteReduction=double.NaN,
            double markerImprovement=double.NaN){
            return new OmniBenchmarkComparisonResult(
                failures.Count==0,failures.ToArray(),
                frustumCandidates==null?0L:frustumCandidates.total,
                omniCandidates==null?0L:omniCandidates.total,
                frustumWrites==null?0L:frustumWrites.total,
                omniWrites==null?0L:omniWrites.total,
                frustumMarker==null?double.NaN:frustumMarker.p95Ms,
                omniMarker==null?double.NaN:omniMarker.p95Ms,
                candidateReduction,instanceWriteReduction,markerImprovement,
                CounterName(frustumWrites),CounterName(omniWrites));
        }

        private static Report Deserialize(
            string json,string label,List<string> failures){
            if(string.IsNullOrWhiteSpace(json)){
                Add(failures,label+"_json_missing");
                return null;
            }

            try{
                Report result=JsonUtility.FromJson<Report>(json);
                if(result==null){
                    Add(failures,label+"_json_invalid");
                }

                return result;
            }catch(Exception){
                Add(failures,label+"_json_invalid");
                return null;
            }
        }

        private static void ValidateReport(
            Report report,string label,string cullingMode,List<string> failures){
            Exact(report.schemaVersion,RequiredSchemaVersion,
                label+"_schema_version_invalid",failures);
            Exact(report.backend,ExpectedBackend,label+"_backend_not_brg",failures);
            Exact(report.benchmarkKind,ExpectedKind,
                label+"_benchmark_kind_invalid",failures);
            Exact(report.cullingMode,cullingMode,
                label+"_culling_mode_invalid",failures);
            Exact(report.residencyMode,ExpectedResidency,
                label+"_residency_mode_invalid",failures);
            Exact(report.requestedBenchmarkScene,ExpectedSceneName,
                label+"_requested_scene_invalid",failures);
            Exact(report.activeSceneName,ExpectedSceneName,
                label+"_active_scene_invalid",failures);
            Exact(report.activeScenePath,ExpectedScenePath,
                label+"_active_scene_path_invalid",failures);
            Exact(report.benchmarkStatus,"completed",
                label+"_benchmark_incomplete",failures);
            if(!report.validForComparison){
                Add(failures,label+"_valid_for_comparison_false");
            }

            if(!string.IsNullOrEmpty(report.comparisonInvalidReason)){
                Add(failures,label+"_comparison_invalid_reason_present");
            }

            Exact(report.warmupFrames,RequiredWarmupFrames,
                label+"_warmup_count_invalid",failures);
            Exact(report.requestedSampleFrames,RequiredSampleFrames,
                label+"_requested_sample_count_invalid",failures);
            Exact(report.collectedSampleFrames,RequiredSampleFrames,
                label+"_collected_sample_count_invalid",failures);
            Exact(report.frameTimingSampleCount,RequiredSampleFrames,
                label+"_frame_timing_sample_count_invalid",failures);
            if(!report.frameTimingFeatureEnabled){
                Add(failures,label+"_frame_timing_feature_disabled");
            }

            if(!report.hasRequiredFrameTiming){
                Add(failures,label+"_required_frame_timing_missing");
            }

            if(!report.hasRequiredRecorders){
                Add(failures,label+"_required_recorders_missing");
            }

            if(!report.hasRequiredGcRecorder){
                Add(failures,label+"_required_gc_recorder_missing");
            }

            Exact(report.gcAllocationScope,"MainThread",
                label+"_gc_allocation_scope_invalid",failures);
            Exact(report.gcAllocationMetric,"GC.Alloc.Sample.Count",
                label+"_gc_allocation_metric_invalid",failures);

            if(!report.hasSteadyStateZeroGcAllocation){
                Add(failures,label+"_steady_state_gc_nonzero");
            }

            if(!report.scenePreparationSucceeded){
                Add(failures,label+"_scene_preparation_failed");
            }

            if(!report.counterCaptureSucceeded){
                Add(failures,label+"_counter_capture_failed");
            }

            if(!report.hasSequenceTime||
                !Nearly(report.sequenceTimeSeconds,RequiredSequenceTimeSeconds)){
                Add(failures,label+"_sequence_time_invalid");
            }

            if(report.hasStreamingRange){
                Add(failures,label+"_streaming_range_present");
            }

            Exact(report.qualityName,ExpectedQuality,
                label+"_quality_invalid",failures);
            Exact(report.screenWidth,RequiredScreenWidth,
                label+"_screen_width_invalid",failures);
            Exact(report.screenHeight,RequiredScreenHeight,
                label+"_screen_height_invalid",failures);
            Exact(report.vSyncCount,RequiredVSyncCount,
                label+"_vsync_invalid",failures);
            if(!report.hasExpectedQuality||!report.hasExpectedScreenResolution||
                !report.hasExpectedVSync||!report.hasExpectedRuntimeConfiguration){
                Add(failures,label+"_runtime_configuration_invalid");
            }

            if(!report.gatePassed){
                Add(failures,label+"_absolute_performance_gate_failed");
            }

            ValidateTiming(report.postWarmupCpuFrameTiming,
                label+"_cpu_frame_timing",failures);
            ValidateTiming(report.postWarmupGpuFrameTiming,
                label+"_gpu_frame_timing",failures);
            ValidateEnvironment(report.environment,label,failures);
            ValidateZeroCounter(report,FailOpenCounter,label,failures);
            ValidateZeroCounter(report,StaleViewCounter,label,failures);
            ValidateZeroCounter(report,IndeterminateCounter,label,failures);
        }

        private static void ValidatePair(
            Report frustum,Report omni,List<string> failures){
            SameNonEmpty(frustum.contentFingerprint,omni.contentFingerprint,
                "content_fingerprint_mismatch",failures);
            SameNonEmpty(frustum.benchmarkKind,omni.benchmarkKind,
                "benchmark_kind_mismatch",failures);
            SameNonEmpty(frustum.residencyMode,omni.residencyMode,
                "residency_mode_mismatch",failures);
            SameNonEmpty(frustum.requestedBenchmarkScene,omni.requestedBenchmarkScene,
                "requested_scene_mismatch",failures);
            SameNonEmpty(frustum.activeSceneName,omni.activeSceneName,
                "active_scene_mismatch",failures);
            SameNonEmpty(frustum.activeScenePath,omni.activeScenePath,
                "active_scene_path_mismatch",failures);
            if(!frustum.hasSequenceTime||!omni.hasSequenceTime||
                !Nearly(frustum.sequenceTimeSeconds,omni.sequenceTimeSeconds)){
                Add(failures,"sequence_time_mismatch");
            }

            if(!EnvironmentEquals(frustum.environment,omni.environment)){
                Add(failures,"environment_mismatch");
            }

            SameNonEmpty(frustum.unityVersion,omni.unityVersion,
                "unity_version_mismatch",failures);
            SameNonEmpty(frustum.platform,omni.platform,
                "platform_mismatch",failures);
            if(frustum.developmentBuild!=omni.developmentBuild){
                Add(failures,"development_build_mismatch");
            }
        }

        private static void ValidateTiming(
            TimingStats statistics,string prefix,List<string> failures){
            if(statistics==null||!statistics.hasData||
                statistics.sampleCount!=RequiredSampleFrames||
                !PositiveFinite(statistics.p95Ms)||
                !PositiveFinite(statistics.maximumMs)){
                Add(failures,prefix+"_invalid");
                return;
            }

            if(statistics.p95Ms>RequiredP95LimitMs||
                statistics.maximumMs>RequiredMaximumLimitMs){
                Add(failures,prefix+"_gate_failed");
            }
        }

        private static void ValidateEnvironment(
            EnvironmentData environment,string label,List<string> failures){
            if(environment==null||
                string.IsNullOrWhiteSpace(environment.operatingSystem)||
                string.IsNullOrWhiteSpace(environment.processorType)||
                environment.processorCount<=0||environment.systemMemorySizeMb<=0||
                string.IsNullOrWhiteSpace(environment.graphicsDeviceName)||
                string.IsNullOrWhiteSpace(environment.graphicsDeviceVendor)||
                string.IsNullOrWhiteSpace(environment.graphicsDeviceVersion)||
                string.IsNullOrWhiteSpace(environment.graphicsDeviceType)||
                environment.graphicsMemorySizeMb<0){
                Add(failures,label+"_environment_invalid");
            }
        }

        private static void ValidateZeroCounter(
            Report report,string name,string label,List<string> failures){
            CounterStats counter=RequireCounter(report,name,label,failures);
            if(counter==null){
                return;
            }

            ValidateCounter(counter,label,name,failures);
            if(counter.total!=0L||counter.p95PerFrame!=0L||
                counter.maximumPerFrame!=0L){
                Add(failures,label+"_"+Segment(name)+"_nonzero");
            }
        }

        private static CounterStats RequireWorkingSetWrites(
            Report report,string label,List<string> failures){
            CounterStats counter=FindCounter(report,InstanceWriteCounter);
            if(counter==null){
                counter=FindCounter(report,WorkingSetWriteCounter);
            }

            if(counter==null){
                Add(failures,label+"_instance_write_count_missing");
            }

            return counter;
        }

        private static void ValidateVisibleCounts(
            CounterStats frustum,CounterStats omni,List<string> failures){
            if(frustum==null||omni==null){
                return;
            }

            if(frustum.total!=omni.total||
                frustum.p95PerFrame!=omni.p95PerFrame||
                frustum.maximumPerFrame!=omni.maximumPerFrame){
                Add(failures,"visible_instance_count_mismatch");
            }
        }

        private static void ValidateOptionalFinalVisibleIdWrites(
            Report frustum,Report omni,List<string> failures){
            CounterStats frustumCounter=FindCounter(frustum,FinalVisibleIdWriteCounter);
            CounterStats omniCounter=FindCounter(omni,FinalVisibleIdWriteCounter);
            if(frustumCounter==null&&omniCounter==null){
                return;
            }

            if(frustumCounter==null||omniCounter==null){
                Add(failures,"final_visible_id_write_counter_presence_mismatch");
                return;
            }

            ValidateCounter(frustumCounter,"frustum",FinalVisibleIdWriteCounter,failures);
            ValidateCounter(omniCounter,"omni",FinalVisibleIdWriteCounter,failures);
            if(frustumCounter.total!=omniCounter.total||
                frustumCounter.p95PerFrame!=omniCounter.p95PerFrame||
                frustumCounter.maximumPerFrame!=omniCounter.maximumPerFrame){
                Add(failures,"final_visible_id_write_count_mismatch");
            }
        }

        private static double ValidateReduction(
            CounterStats frustum,CounterStats omni,string reason,
            List<string> failures){
            if(frustum==null||omni==null){
                return double.NaN;
            }

            if(frustum.total<=0L){
                Add(failures,reason+"_baseline_non_positive");
                return double.NaN;
            }

            double reduction=1.0-((double)omni.total/frustum.total);
            if(!Finite(reduction)||reduction<0.5){
                Add(failures,reason);
            }

            return reduction;
        }

        private static double ValidateMarkerImprovement(
            MarkerStats frustum,MarkerStats omni,List<string> failures){
            ValidateMarker(frustum,"frustum",failures);
            ValidateMarker(omni,"omni",failures);
            if(frustum==null||omni==null||
                !PositiveFinite(frustum.p95Ms)||!PositiveFinite(omni.p95Ms)){
                return double.NaN;
            }

            double improvement=1.0-(omni.p95Ms/frustum.p95Ms);
            if(!Finite(improvement)||improvement<0.1){
                Add(failures,"ring_culling_p95_improvement_below_10_percent");
            }

            return improvement;
        }

        private static void ValidateMarker(
            MarkerStats marker,string label,List<string> failures){
            if(marker==null||!marker.hasData||
                marker.sampleCount!=RequiredSampleFrames||
                !PositiveFinite(marker.p95Ms)||!PositiveFinite(marker.maximumMs)){
                Add(failures,label+"_ring_culling_marker_invalid");
            }
        }

        private static CounterStats RequireCounter(
            Report report,string name,string label,List<string> failures){
            CounterStats counter=FindCounter(report,name);
            if(counter==null){
                Add(failures,label+"_"+Segment(name)+"_missing");
            }

            return counter;
        }

        private static MarkerStats RequireMarker(
            Report report,string name,string label,List<string> failures){
            MarkerStats marker=FindMarker(report,name);
            if(marker==null){
                Add(failures,label+"_ring_culling_marker_missing");
            }

            return marker;
        }

        private static void ValidateCounter(
            CounterStats counter,string label,string name,List<string> failures){
            if(counter==null){
                return;
            }

            if(counter.sampleCount!=RequiredSampleFrames||counter.total<0L||
                counter.p95PerFrame<0L||counter.maximumPerFrame<0L){
                Add(failures,label+"_"+Segment(name)+"_statistics_invalid");
            }
        }

        private static CounterStats FindCounter(Report report,string name){
            if(report==null||report.counters==null){
                return null;
            }

            CounterStats result=null;
            for(int index=0;index<report.counters.Length;index++){
                CounterStats candidate=report.counters[index];
                if(candidate==null||!string.Equals(
                    candidate.counterName,name,StringComparison.Ordinal)){
                    continue;
                }

                if(result!=null){
                    return null;
                }

                result=candidate;
            }

            return result;
        }

        private static MarkerStats FindMarker(Report report,string name){
            if(report==null||report.timings==null||
                report.timings.markerStatistics==null){
                return null;
            }

            MarkerStats result=null;
            for(int index=0;index<report.timings.markerStatistics.Length;index++){
                MarkerStats candidate=report.timings.markerStatistics[index];
                if(candidate==null||!string.Equals(
                    candidate.markerName,name,StringComparison.Ordinal)){
                    continue;
                }

                if(result!=null){
                    return null;
                }

                result=candidate;
            }

            return result;
        }

        private static bool EnvironmentEquals(
            EnvironmentData left,EnvironmentData right){
            if(left==null||right==null){
                return false;
            }

            return string.Equals(left.operatingSystem,right.operatingSystem,
                StringComparison.Ordinal)&&
                string.Equals(left.processorType,right.processorType,
                    StringComparison.Ordinal)&&
                left.processorCount==right.processorCount&&
                left.systemMemorySizeMb==right.systemMemorySizeMb&&
                string.Equals(left.graphicsDeviceName,right.graphicsDeviceName,
                    StringComparison.Ordinal)&&
                string.Equals(left.graphicsDeviceVendor,right.graphicsDeviceVendor,
                    StringComparison.Ordinal)&&
                string.Equals(left.graphicsDeviceVersion,right.graphicsDeviceVersion,
                    StringComparison.Ordinal)&&
                string.Equals(left.graphicsDeviceType,right.graphicsDeviceType,
                    StringComparison.Ordinal)&&
                left.graphicsMemorySizeMb==right.graphicsMemorySizeMb&&
                left.graphicsMultiThreaded==right.graphicsMultiThreaded&&
                left.targetFrameRate==right.targetFrameRate;
        }

        private static string CounterName(CounterStats counter){
            return counter==null?string.Empty:counter.counterName??string.Empty;
        }

        private static void Exact(
            string value,string expected,string reason,List<string> failures){
            if(!string.Equals(value,expected,StringComparison.Ordinal)){
                Add(failures,reason);
            }
        }

        private static void Exact(
            int value,int expected,string reason,List<string> failures){
            if(value!=expected){
                Add(failures,reason);
            }
        }

        private static void SameNonEmpty(
            string left,string right,string reason,List<string> failures){
            if(string.IsNullOrWhiteSpace(left)||string.IsNullOrWhiteSpace(right)||
                !string.Equals(left,right,StringComparison.Ordinal)){
                Add(failures,reason);
            }
        }

        private static void Add(List<string> failures,string reason){
            if(!failures.Contains(reason)){
                failures.Add(reason);
            }
        }

        private static bool Nearly(double left,double right){
            if(!Finite(left)||!Finite(right)){
                return false;
            }

            double scale=Math.Max(1.0,Math.Max(Math.Abs(left),Math.Abs(right)));
            return Math.Abs(left-right)<=scale*1e-12;
        }

        private static bool PositiveFinite(float value){
            return value>0.0f&&!float.IsNaN(value)&&!float.IsInfinity(value);
        }

        private static bool Finite(double value){
            return !double.IsNaN(value)&&!double.IsInfinity(value);
        }

        private static string Segment(string value){
            if(string.IsNullOrEmpty(value)){
                return "unknown";
            }

            var result=new List<char>(value.Length+8);
            for(int index=0;index<value.Length;index++){
                char character=value[index];
                if(char.IsUpper(character)&&index>0){
                    result.Add('_');
                }

                result.Add(char.ToLowerInvariant(character));
            }

            return new string(result.ToArray());
        }

        [Serializable]
        private sealed class Report{
            public int schemaVersion;
            public string unityVersion;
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
            public EnvironmentData environment;
            public string qualityName;
            public int screenWidth;
            public int screenHeight;
            public int vSyncCount;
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
            public string gcAllocationScope;
            public string gcAllocationMetric;
            public bool hasSteadyStateZeroGcAllocation;
            public bool scenePreparationSucceeded;
            public bool counterCaptureSucceeded;
            public TimingStats postWarmupCpuFrameTiming;
            public TimingStats postWarmupGpuFrameTiming;
            public TimingSummary timings;
            public CounterStats[] counters;
            public bool gatePassed;
            public string benchmarkStatus;
        }

        [Serializable]
        private sealed class EnvironmentData{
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

        [Serializable]
        private sealed class TimingStats{
            public bool hasData;
            public int sampleCount;
            public float p95Ms;
            public float maximumMs;
        }

        [Serializable]
        private sealed class TimingSummary{
            public MarkerStats[] markerStatistics;
        }

        [Serializable]
        private sealed class MarkerStats{
            public string markerName;
            public bool hasData;
            public int sampleCount;
            public float p95Ms;
            public float maximumMs;
        }

        [Serializable]
        private sealed class CounterStats{
            public string counterName;
            public int sampleCount;
            public long total;
            public long p95PerFrame;
            public long maximumPerFrame;
        }
    }

    /// <summary>
    /// <see cref="OmniBenchmarkComparisonValidator"/>が返す、比較可能性と実測比率の
    /// 不変スナップショットです。
    /// </summary>
    public sealed class OmniBenchmarkComparisonResult{
        /// <summary>すべての計測前提と削減条件を満たす場合にtrueです。</summary>
        public bool Passed{get;}
        /// <summary>不合格理由です。合格時は空配列です。</summary>
        public string[] FailureReasons{get;}
        /// <summary>FrustumOnlyの候補判定総数です。</summary>
        public long FrustumCandidateCount{get;}
        /// <summary>Omniの候補判定総数です。</summary>
        public long OmniCandidateCount{get;}
        /// <summary>FrustumOnlyのcandidate working-set write総数です。</summary>
        public long FrustumWorkingSetWriteCount{get;}
        /// <summary>Omniのcandidate working-set write総数です。</summary>
        public long OmniWorkingSetWriteCount{get;}
        /// <summary>FrustumOnlyのリングカリングP95（ms）です。</summary>
        public double FrustumRingCullingP95Ms{get;}
        /// <summary>OmniのリングカリングP95（ms）です。</summary>
        public double OmniRingCullingP95Ms{get;}
        /// <summary>候補判定数の削減率です。比較不能ならNaNです。</summary>
        public double CandidateReductionRatio{get;}
        /// <summary>candidate working-set writeの削減率です。比較不能ならNaNです。</summary>
        public double WorkingSetWriteReductionRatio{get;}
        /// <summary>リングカリングP95の短縮率です。比較不能ならNaNです。</summary>
        public double RingCullingP95ImprovementRatio{get;}
        /// <summary>FrustumOnly側で使用したworking-set write counter名です。</summary>
        public string FrustumWorkingSetCounterName{get;}
        /// <summary>Omni側で使用したworking-set write counter名です。</summary>
        public string OmniWorkingSetCounterName{get;}

        internal OmniBenchmarkComparisonResult(
            bool passed,string[] failureReasons,
            long frustumCandidateCount,long omniCandidateCount,
            long frustumWorkingSetWriteCount,long omniWorkingSetWriteCount,
            double frustumRingCullingP95Ms,double omniRingCullingP95Ms,
            double candidateReductionRatio,double workingSetWriteReductionRatio,
            double ringCullingP95ImprovementRatio,
            string frustumWorkingSetCounterName,
            string omniWorkingSetCounterName){
            this.Passed=passed;
            this.FailureReasons=failureReasons??new string[0];
            this.FrustumCandidateCount=frustumCandidateCount;
            this.OmniCandidateCount=omniCandidateCount;
            this.FrustumWorkingSetWriteCount=frustumWorkingSetWriteCount;
            this.OmniWorkingSetWriteCount=omniWorkingSetWriteCount;
            this.FrustumRingCullingP95Ms=frustumRingCullingP95Ms;
            this.OmniRingCullingP95Ms=omniRingCullingP95Ms;
            this.CandidateReductionRatio=candidateReductionRatio;
            this.WorkingSetWriteReductionRatio=workingSetWriteReductionRatio;
            this.RingCullingP95ImprovementRatio=ringCullingP95ImprovementRatio;
            this.FrustumWorkingSetCounterName=frustumWorkingSetCounterName??string.Empty;
            this.OmniWorkingSetCounterName=omniWorkingSetCounterName??string.Empty;
        }
    }
}
