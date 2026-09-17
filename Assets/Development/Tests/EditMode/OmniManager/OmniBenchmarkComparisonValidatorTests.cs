using System;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using Omni.Diagnostics;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// Saturn Large ResidentのFrustumOnly/Omni比較JSONを、実測前提と削減条件の両方で
    /// 厳密に検証する純粋バリデータのEditModeテストです。
    /// </summary>
    public sealed class OmniBenchmarkComparisonValidatorTests{
        /// <summary>
        /// schema v6の同一環境・同一内容の比較で、候補数とcandidate working-set writeが
        /// 50%削減され、リングカリングP95が10%短縮されれば合格することを確認します。
        /// </summary>
        [Test]
        public void ValidateJson_ComparableReportsMeetingAllThresholds_Passes(){
            string frustum=CreateReport("FrustumOnly",600000000L,600000000L,
                120000000L,10.0f);
            string omni=CreateReport("Omni",300000000L,300000000L,
                120000000L,8.0f);

            OmniBenchmarkComparisonResult result=
                OmniBenchmarkComparisonValidator.ValidateJson(frustum,omni);

            Assert.That(result.Passed,Is.True,string.Join(",",result.FailureReasons));
            Assert.That(result.FailureReasons,Is.Empty);
            Assert.That(result.CandidateReductionRatio,Is.EqualTo(0.5).Within(1e-12));
            Assert.That(result.WorkingSetWriteReductionRatio,Is.EqualTo(0.5).Within(1e-12));
            Assert.That(result.RingCullingP95ImprovementRatio,Is.EqualTo(0.2).Within(1e-6));
            Assert.That(result.FrustumWorkingSetCounterName,Is.EqualTo("instanceWriteCount"));
            Assert.That(result.OmniWorkingSetCounterName,Is.EqualTo("instanceWriteCount"));
        }

        /// <summary>
        /// 50%削減または10%短縮に1でも届かない測定値を、丸めや閾値緩和なしで
        /// 不合格にすることを確認します。
        /// </summary>
        [Test]
        public void ValidateJson_ReductionsBelowRequiredThresholds_ReturnsReasons(){
            string frustum=CreateReport("FrustumOnly",600000000L,600000000L,
                120000000L,10.0f);
            string omni=CreateReport("Omni",300000001L,300000001L,
                120000000L,9.01f);

            OmniBenchmarkComparisonResult result=
                OmniBenchmarkComparisonValidator.ValidateJson(frustum,omni);

            Assert.That(result.Passed,Is.False);
            Assert.That(result.FailureReasons,Does.Contain(
                "candidate_reduction_below_50_percent"));
            Assert.That(result.FailureReasons,Does.Contain(
                "instance_write_reduction_below_50_percent"));
            Assert.That(result.FailureReasons,Does.Contain(
                "ring_culling_p95_improvement_below_10_percent"));
        }

        /// <summary>
        /// fail-open、stale view、indeterminate shell、内容fingerprint、環境のいずれかが
        /// 異なれば、性能値が良くても比較成果物として不合格になることを確認します。
        /// </summary>
        [Test]
        public void ValidateJson_DiagnosticsOrContentAndEnvironmentMismatch_FailsClosed(){
            string frustum=CreateReport("FrustumOnly",600000000L,600000000L,
                120000000L,10.0f);
            string omni=CreateReport("Omni",300000000L,300000000L,
                120000000L,8.0f,
                contentFingerprint:"different-content",
                graphicsDeviceName:"Different GPU",
                failOpenCount:1L,
                staleViewCount:1L,
                indeterminateCount:1L);

            OmniBenchmarkComparisonResult result=
                OmniBenchmarkComparisonValidator.ValidateJson(frustum,omni);

            Assert.That(result.Passed,Is.False);
            Assert.That(result.FailureReasons,Does.Contain("content_fingerprint_mismatch"));
            Assert.That(result.FailureReasons,Does.Contain("environment_mismatch"));
            Assert.That(result.FailureReasons,Does.Contain("omni_fail_open_count_nonzero"));
            Assert.That(result.FailureReasons,Does.Contain(
                "omni_stale_view_context_count_nonzero"));
            Assert.That(result.FailureReasons,Does.Contain(
                "omni_indeterminate_shell_relation_count_nonzero"));
        }

        /// <summary>
        /// 600件の有効FrameTiming、BRG、固定SequenceTime、Resident、PC Highが揃わない
        /// JSONは、比較率を計算できても不合格になることを確認します。
        /// </summary>
        [Test]
        public void ValidateJson_MissingMeasurementContract_FailsClosed(){
            string frustum=CreateReport("FrustumOnly",600000000L,600000000L,
                120000000L,10.0f);
            string omni=CreateReport("Omni",300000000L,300000000L,
                120000000L,8.0f,
                backend:"Fallback",
                validForComparison:false,
                sequenceTime:155.0,
                frameTimingSampleCount:599,
                hasRequiredFrameTiming:false);

            OmniBenchmarkComparisonResult result=
                OmniBenchmarkComparisonValidator.ValidateJson(frustum,omni);

            Assert.That(result.Passed,Is.False);
            Assert.That(result.FailureReasons,Does.Contain(
                "omni_frame_timing_sample_count_invalid"));
            Assert.That(result.FailureReasons,Does.Contain(
                "omni_required_frame_timing_missing"));
            Assert.That(result.FailureReasons,Does.Contain("omni_backend_not_brg"));
            Assert.That(result.FailureReasons,Does.Contain(
                "omni_valid_for_comparison_false"));
            Assert.That(result.FailureReasons,Does.Contain("omni_sequence_time_invalid"));
            Assert.That(result.FailureReasons,Does.Contain("sequence_time_mismatch"));
        }

        /// <summary>GC計測範囲がメインスレッドでない旧・曖昧な結果は比較しません。</summary>
        [Test]
        public void ValidateJson_NonMainThreadGcScope_FailsClosed(){
            string frustum=CreateReport("FrustumOnly",600000000L,600000000L,
                120000000L,10.0f,gcAllocationScope:"AllThreads");
            string omni=CreateReport("Omni",300000000L,300000000L,
                120000000L,8.0f);

            OmniBenchmarkComparisonResult result=
                OmniBenchmarkComparisonValidator.ValidateJson(frustum,omni);

            Assert.That(result.Passed,Is.False);
            Assert.That(result.FailureReasons,Does.Contain(
                "frustum_gc_allocation_scope_invalid"));
        }

        /// <summary>バイトcounterと誤認した旧GC.Alloc Valueを比較成果物として受け入れません。</summary>
        [Test]
        public void ValidateJson_NonAllocationCountGcMetric_FailsClosed(){
            string frustum=CreateReport("FrustumOnly",600000000L,600000000L,
                120000000L,10.0f,gcAllocationMetric:"GC.Alloc");
            string omni=CreateReport("Omni",300000000L,300000000L,
                120000000L,8.0f);

            OmniBenchmarkComparisonResult result=
                OmniBenchmarkComparisonValidator.ValidateJson(frustum,omni);

            Assert.That(result.Passed,Is.False);
            Assert.That(result.FailureReasons,Does.Contain(
                "frustum_gc_allocation_metric_invalid"));
        }

        private static string CreateReport(
            string cullingMode,long candidateCount,long instanceWriteCount,
            long visibleCount,float ringCullingP95,
            string contentFingerprint="saturn-content-fingerprint",
            string graphicsDeviceName="Test GPU",
            long failOpenCount=0L,
            long staleViewCount=0L,
            long indeterminateCount=0L,
            string backend="BRG",
            bool validForComparison=true,
            double sequenceTime=156.0,
            int frameTimingSampleCount=600,
            bool hasRequiredFrameTiming=true,
            string gcAllocationScope="MainThread",
            string gcAllocationMetric="GC.Alloc.Sample.Count"){
            var builder=new StringBuilder(4096);
            builder.Append('{');
            Append(builder,"schemaVersion","6",false);
            Append(builder,"unityVersion","6000.5.0f1",true);
            Append(builder,"platform","WindowsPlayer",true);
            Append(builder,"developmentBuild","true",false);
            Append(builder,"backend",backend,true);
            Append(builder,"benchmarkKind","SaturnLargeResident",true);
            Append(builder,"cullingMode",cullingMode,true);
            Append(builder,"residencyMode","Resident",true);
            Append(builder,"contentFingerprint",contentFingerprint,true);
            Append(builder,"validForComparison",validForComparison?"true":"false",false);
            Append(builder,"comparisonInvalidReason","",true);
            Append(builder,"hasSequenceTime","true",false);
            Append(builder,"sequenceTimeSeconds",
                sequenceTime.ToString("R",CultureInfo.InvariantCulture),false);
            Append(builder,"hasStreamingRange","false",false);
            builder.Append("\"environment\":{");
            Append(builder,"operatingSystem","Windows 11",true);
            Append(builder,"processorType","Test CPU",true);
            Append(builder,"processorCount","16",false);
            Append(builder,"systemMemorySizeMb","32768",false);
            Append(builder,"graphicsDeviceName",graphicsDeviceName,true);
            Append(builder,"graphicsDeviceVendor","Test Vendor",true);
            Append(builder,"graphicsDeviceVersion","1.0",true);
            Append(builder,"graphicsDeviceType","Direct3D12",true);
            Append(builder,"graphicsMemorySizeMb","8192",false);
            Append(builder,"graphicsMultiThreaded","true",false);
            Append(builder,"targetFrameRate","-1",false,false);
            builder.Append("},");
            Append(builder,"qualityName","PC High",true);
            Append(builder,"screenWidth","1920",false);
            Append(builder,"screenHeight","1080",false);
            Append(builder,"vSyncCount","0",false);
            Append(builder,"hasExpectedQuality","true",false);
            Append(builder,"hasExpectedScreenResolution","true",false);
            Append(builder,"hasExpectedVSync","true",false);
            Append(builder,"hasExpectedRuntimeConfiguration","true",false);
            Append(builder,"requestedBenchmarkScene","Saturn",true);
            Append(builder,"activeSceneName","Saturn",true);
            Append(builder,"activeScenePath","Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity",true);
            Append(builder,"warmupFrames","120",false);
            Append(builder,"requestedSampleFrames","600",false);
            Append(builder,"collectedSampleFrames","600",false);
            Append(builder,"frameTimingFeatureEnabled","true",false);
            Append(builder,"frameTimingSampleCount",
                frameTimingSampleCount.ToString(CultureInfo.InvariantCulture),false);
            Append(builder,"hasRequiredFrameTiming",
                hasRequiredFrameTiming?"true":"false",false);
            Append(builder,"hasRequiredRecorders","true",false);
            Append(builder,"hasRequiredGcRecorder","true",false);
            Append(builder,"gcAllocationScope",gcAllocationScope,true);
            Append(builder,"gcAllocationMetric",gcAllocationMetric,true);
            Append(builder,"hasSteadyStateZeroGcAllocation","true",false);
            Append(builder,"scenePreparationSucceeded","true",false);
            Append(builder,"counterCaptureSucceeded","true",false);
            builder.Append("\"postWarmupCpuFrameTiming\":");
            AppendTiming(builder,10.0f,20.0f);
            builder.Append(",\"postWarmupGpuFrameTiming\":");
            AppendTiming(builder,11.0f,21.0f);
            builder.Append(",\"timings\":{\"markerStatistics\":[{");
            Append(builder,"markerName",
                OmniBenchmarkComparisonValidator.RingCullingMarkerName,true);
            Append(builder,"hasData","true",false);
            Append(builder,"sampleCount","600",false);
            Append(builder,"p95Ms",
                ringCullingP95.ToString("R",CultureInfo.InvariantCulture),false);
            Append(builder,"maximumMs",
                (ringCullingP95+1.0f).ToString("R",CultureInfo.InvariantCulture),
                false,false);
            builder.Append("}]},");
            builder.Append("\"counters\":[");
            AppendCounter(builder,"cullingCandidateCount",candidateCount,true);
            AppendCounter(builder,"instanceWriteCount",instanceWriteCount,true);
            AppendCounter(builder,"visibleInstanceCount",visibleCount,true);
            AppendCounter(builder,"failOpenCount",failOpenCount,true);
            AppendCounter(builder,"staleViewContextCount",staleViewCount,true);
            AppendCounter(builder,"indeterminateShellRelationCount",indeterminateCount,false);
            builder.Append("],");
            Append(builder,"gatePassed","true",false);
            Append(builder,"benchmarkStatus","completed",true,false);
            builder.Append('}');
            return builder.ToString();
        }

        private static void AppendTiming(StringBuilder builder,float p95,float maximum){
            builder.Append('{');
            Append(builder,"hasData","true",false);
            Append(builder,"sampleCount","600",false);
            Append(builder,"p95Ms",p95.ToString("R",CultureInfo.InvariantCulture),false);
            Append(builder,"maximumMs",maximum.ToString("R",CultureInfo.InvariantCulture),
                false,false);
            builder.Append('}');
        }

        private static void AppendCounter(
            StringBuilder builder,string name,long total,bool hasNext){
            builder.Append('{');
            Append(builder,"counterName",name,true);
            Append(builder,"sampleCount","600",false);
            Append(builder,"total",total.ToString(CultureInfo.InvariantCulture),false);
            Append(builder,"p95PerFrame",
                (total/600L).ToString(CultureInfo.InvariantCulture),false);
            Append(builder,"maximumPerFrame",
                (total/600L).ToString(CultureInfo.InvariantCulture),false,false);
            builder.Append('}');
            if(hasNext){
                builder.Append(',');
            }
        }

        private static void Append(
            StringBuilder builder,string name,string value,bool isString,
            bool hasNext=true){
            builder.Append('"').Append(name).Append("\":");
            if(isString){
                builder.Append('"').Append(value).Append('"');
            }else{
                builder.Append(value);
            }

            if(hasNext){
                builder.Append(',');
            }
        }
    }
}
