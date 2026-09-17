using System;
using NUnit.Framework;
using Omni.Diagnostics;
using Unity.Profiling;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// コマンドライン性能ベンチランナーの通常Player無動作条件を検証します。
    /// </summary>
    [TestFixture]
    public sealed class OmniPerformanceBenchmarkRunnerTests{
        /// <summary>
        /// 自動終了は明示スイッチが完全一致するときだけ有効になります。
        /// </summary>
        [Test]
        public void IsAutoQuitRequested_RequiresDedicatedSwitch(){
            Assert.That(OmniPerformanceBenchmarkRunner.IsAutoQuitRequested(
                new[]{"Omni.exe"}),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsAutoQuitRequested(
                new[]{"Omni.exe","-omni-benchmark-quit-after-write"}),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsAutoQuitRequested(
                new[]{"Omni.exe","-omni-benchmark-quit"}),Is.True);
        }

        /// <summary>
        /// 明示スイッチだけがRunnerの有効条件になります。
        /// </summary>
        [Test]
        public void IsBenchmarkRequested_RequiresDedicatedSwitch(){
            Assert.That(OmniPerformanceBenchmarkRunner.IsBenchmarkRequested(
                new[]{"Omni.exe"}),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsBenchmarkRequested(
                new[]{"Omni.exe","-omni-benchmark-frames","300"}),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsBenchmarkRequested(
                new[]{"Omni.exe","-omni-benchmark"}),Is.True);
        }

        /// <summary>Recorder二分診断も専用スイッチの完全一致だけで有効になります。</summary>
        [Test]
        public void IsMinimalRecorderDiagnosticsRequested_RequiresDedicatedSwitch(){
            Assert.That(OmniPerformanceBenchmarkRunner.IsMinimalRecorderDiagnosticsRequested(
                new[]{"Omni.exe"}),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsMinimalRecorderDiagnosticsRequested(
                new[]{"Omni.exe","-omni-benchmark-minimal-recorders-extra"}),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsMinimalRecorderDiagnosticsRequested(
                new[]{"Omni.exe","-omni-benchmark-minimal-recorders"}),Is.True);
        }

        /// <summary>最小構成はGC observer自身を分離するため、FrameTiming recorderも起動しません。</summary>
        [Test]
        public void ShouldStartFrameTimingRecorders_DisablesThemForMinimalDiagnostics(){
            Assert.That(
                OmniPerformanceBenchmarkRunner.ShouldStartFrameTimingRecorders(false),
                Is.True);
            Assert.That(
                OmniPerformanceBenchmarkRunner.ShouldStartFrameTimingRecorders(true),
                Is.False);
        }

        /// <summary>GC計測窓は準備済みかつ未採取の標本に一度だけ開きます。</summary>
        [Test]
        public void ShouldOpenGcMeasurementWindow_RequiresPreparedRemainingSample(){
            Assert.That(
                OmniPerformanceBenchmarkRunner.ShouldOpenGcMeasurementWindow(
                    false,false,0,20),
                Is.False);
            Assert.That(
                OmniPerformanceBenchmarkRunner.ShouldOpenGcMeasurementWindow(
                    true,true,0,20),
                Is.False);
            Assert.That(
                OmniPerformanceBenchmarkRunner.ShouldOpenGcMeasurementWindow(
                    false,true,20,20),
                Is.False);
            Assert.That(
                OmniPerformanceBenchmarkRunner.ShouldOpenGcMeasurementWindow(
                    false,true,19,20),
                Is.True);
        }

        /// <summary>GCゲートは計測用workerを含めず、Runner生成threadだけを採取します。</summary>
        [Test]
        public void GetMainThreadGcRecorderOptions_CollectsOnlyCurrentThread(){
            ProfilerRecorderOptions options=
                OmniPerformanceBenchmarkRunner.GetMainThreadGcRecorderOptions();

            Assert.That(
                (options&ProfilerRecorderOptions.CollectOnlyOnCurrentThread)!=0,
                Is.True);
            Assert.That(
                (options&ProfilerRecorderOptions.SumAllSamplesInFrame)!=0,
                Is.True);
            Assert.That(
                (options&ProfilerRecorderOptions.WrapAroundWhenCapacityReached)!=0,
                Is.True);
        }

        /// <summary>全thread集計済みcounterではなく、thread filter可能なmarkerを使います。</summary>
        [Test]
        public void MainThreadGcAllocationMarkerName_UsesGcAllocMarker(){
            Assert.That(
                OmniPerformanceBenchmarkRunner.MainThreadGcAllocationMarkerName,
                Is.EqualTo("GC.Alloc"));
            Assert.That(
                OmniPerformanceBenchmarkRunner.MainThreadGcAllocationMetricName,
                Is.EqualTo("GC.Alloc.Sample.Count"));
        }

        /// <summary>
        /// 直接バイトcounterのsupport probeが、未対応時は0、対応時は既知payload以上を返すことを
        /// 検証します。Unity 6.5のEditor／Windows IL2CPPでは0を返す環境があります。
        /// </summary>
        [Test]
        public void ProbeMainThreadAllocatedBytesCounter_ReportsSupportedOrUnsupported(){
            long allocated=
                OmniPerformanceBenchmarkRunner.ProbeMainThreadAllocatedBytesCounter(4096);

            Assert.That(allocated==0L||allocated>=4096L,Is.True,
                "support probeは未対応の0、または既知payload以上の観測値だけを返します。");
        }

        /// <summary>
        /// 描画後採取は初期化済みかつウォームアップ完了後かつRecorder開始後にだけ許可されます。
        /// </summary>
        [Test]
        public void ShouldCaptureAtEndOfFrame_RequiresCompletedWarmupAndRecorders(){
            Assert.That(OmniPerformanceBenchmarkRunner.ShouldCaptureAtEndOfFrame(
                false,0,true),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.ShouldCaptureAtEndOfFrame(
                true,1,true),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.ShouldCaptureAtEndOfFrame(
                true,0,false),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.ShouldCaptureAtEndOfFrame(
                true,0,true),Is.True);
        }

        /// <summary>
        /// 初回のFrameTiming要求は採取に使わず、ウォームアップ中から計測をプライミングします。
        /// </summary>
        [Test]
        public void RequiresFrameTimingPrime_SkipsOnlyFirstFrameTimingRequest(){
            Assert.That(OmniPerformanceBenchmarkRunner.RequiresFrameTimingPrime(
                false,false),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.RequiresFrameTimingPrime(
                true,false),Is.True);
            Assert.That(OmniPerformanceBenchmarkRunner.RequiresFrameTimingPrime(
                true,true),Is.False);
        }

        /// <summary>
        /// 完走は要求件数、FrameTiming、Recorder、実行品質の全条件が揃う場合だけ成立します。
        /// </summary>
        [Test]
        public void IsBenchmarkComplete_RequiresAllMeasurementContracts(){
            Assert.That(OmniPerformanceBenchmarkRunner.IsBenchmarkComplete(
                600,600,true,true,true),Is.True);
            Assert.That(OmniPerformanceBenchmarkRunner.IsBenchmarkComplete(
                600,599,true,true,true),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsBenchmarkComplete(
                600,600,false,true,true),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsBenchmarkComplete(
                600,600,true,false,true),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsBenchmarkComplete(
                600,600,true,true,false),Is.False);
        }

        /// <summary>
        /// CPU/GPUの0ms、負値、非有限値は有効なPlayer FrameTimingとして扱いません。
        /// </summary>
        [Test]
        public void IsValidFrameTimingValue_RequiresPositiveFiniteMilliseconds(){
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidFrameTimingValue(-1.0f),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidFrameTimingValue(0.0f),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidFrameTimingValue(float.NaN),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidFrameTimingValue(float.PositiveInfinity),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidFrameTimingValue(0.001f),Is.True);
        }

        /// <summary>
        /// 要求したCPU/GPU timingが同じフレームで揃った場合だけ、計測標本へ採用します。
        /// </summary>
        [Test]
        public void HasCompleteFrameTiming_RequiresCpuAndGpuFromSameFrame(){
            Assert.That(OmniPerformanceBenchmarkRunner.HasCompleteFrameTiming(
                false,1.0f,1.0f),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.HasCompleteFrameTiming(
                true,0.0f,1.0f),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.HasCompleteFrameTiming(
                true,1.0f,0.0f),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.HasCompleteFrameTiming(
                true,float.NaN,1.0f),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.HasCompleteFrameTiming(
                true,1.0f,float.PositiveInfinity),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.HasCompleteFrameTiming(
                true,1.0f,1.0f),Is.True);
        }

        /// <summary>
        /// GPU timing欠測は有限回だけ再試行し、境界到達時に診断付きで停止します。
        /// </summary>
        [Test]
        public void HasExceededFrameTimingRetryLimit_StopsAtExactBoundary(){
            Assert.That(OmniPerformanceBenchmarkRunner.HasExceededFrameTimingRetryLimit(
                299,300),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.HasExceededFrameTimingRetryLimit(
                300,300),Is.True);
            Assert.That(OmniPerformanceBenchmarkRunner.HasExceededFrameTimingRetryLimit(
                301,300),Is.True);
            Assert.That(OmniPerformanceBenchmarkRunner.HasExceededFrameTimingRetryLimit(
                1,0),Is.False);
        }

        /// <summary>
        /// 常駐Profiler counterのnanosecondsをFrameTiming互換millisecondsへ無割当で変換します。
        /// </summary>
        [Test]
        public void TryConvertFrameTimingCounters_RequiresCpuAndGpuAndConvertsUnits(){
            Assert.That(OmniPerformanceBenchmarkRunner.TryConvertFrameTimingCounters(
                1_000_000L,750_000L,500_000L,2_000_000L,
                out float cpuTotalMs,
                out float cpuMainMs,
                out float cpuRenderMs,
                out float gpuMs),Is.True);
            Assert.That(cpuTotalMs,Is.EqualTo(1.0f));
            Assert.That(cpuMainMs,Is.EqualTo(0.75f));
            Assert.That(cpuRenderMs,Is.EqualTo(0.5f));
            Assert.That(gpuMs,Is.EqualTo(2.0f));

            Assert.That(OmniPerformanceBenchmarkRunner.TryConvertFrameTimingCounters(
                0L,750_000L,500_000L,2_000_000L,
                out _,out _,out _,out _),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.TryConvertFrameTimingCounters(
                1_000_000L,750_000L,500_000L,0L,
                out _,out _,out _,out _),Is.False);
        }

        /// <summary>
        /// 同じScene/Resident状態のBRG descriptor再照会は文字列を再生成しません。
        /// </summary>
        [Test]
        public void SceneBrgDescriptorCache_UnchangedStateDoesNotAllocate(){
            var cache=new OmniBenchmarkSceneBrgDescriptorCache();
            OmniBenchmarkSceneDescriptor descriptor=cache.Resolve(
                true,42,string.Empty,17,"Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity","build-guid");
            for(int index=0;index<8;index++){
                descriptor=cache.Resolve(
                    true,42,string.Empty,17,"Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity","build-guid");
            }

            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int index=0;index<1_000;index++){
                descriptor=cache.Resolve(
                    true,42,string.Empty,17,"Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity","build-guid");
            }
            long allocated=GC.GetAllocatedBytesForCurrentThread()-before;

            Assert.That(allocated,Is.Zero);
            Assert.That(descriptor.Backend,Is.EqualTo("BatchRendererGroup"));
            Assert.That(
                descriptor.ContentFingerprint,
                Is.EqualTo("build-guid:Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity:42"));
        }

        /// <summary>
        /// SceneまたはResident世代が変わったときだけfingerprintを更新します。
        /// </summary>
        [Test]
        public void SceneBrgDescriptorCache_RefreshesChangedSceneOrResidentCount(){
            var cache=new OmniBenchmarkSceneBrgDescriptorCache();
            OmniBenchmarkSceneDescriptor first=cache.Resolve(
                true,42,string.Empty,17,"Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity","build-guid");
            OmniBenchmarkSceneDescriptor residentChanged=cache.Resolve(
                true,43,string.Empty,17,"Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity","build-guid");
            OmniBenchmarkSceneDescriptor sceneChanged=cache.Resolve(
                true,43,string.Empty,18,"Assets/Scenes/Garden/GardenScene.unity","build-guid");

            Assert.That(residentChanged.ContentFingerprint,Is.Not.EqualTo(first.ContentFingerprint));
            Assert.That(
                sceneChanged.ContentFingerprint,
                Is.EqualTo("build-guid:Assets/Scenes/Garden/GardenScene.unity:43"));
        }

        /// <summary>
        /// Saturn計測の開始前に渡す要求値が、生成後に書き換わらないことを検証します。
        /// </summary>
        [Test]
        public void BenchmarkRequest_ExposesImmutableSaturnConfiguration(){
            OmniBenchmarkRequest request=new OmniBenchmarkRequest(
                "Saturn",
                OmniBenchmarkKind.SaturnLargeResident,
                OmniBenchmarkCullingMode.Omni,
                OmniBenchmarkResidencyMode.Resident,
                156.0,
                true,
                0.0,
                0.0,
                false,
                120,
                600);

            Assert.That(request.RequestedScene,Is.EqualTo("Saturn"));
            Assert.That(request.BenchmarkKind,Is.EqualTo(OmniBenchmarkKind.SaturnLargeResident));
            Assert.That(request.CullingMode,Is.EqualTo(OmniBenchmarkCullingMode.Omni));
            Assert.That(request.ResidencyMode,Is.EqualTo(OmniBenchmarkResidencyMode.Resident));
            Assert.That(request.HasSequenceTime,Is.True);
            Assert.That(request.SequenceTimeSeconds,Is.EqualTo(156.0));
            Assert.That(request.WarmupFrames,Is.EqualTo(120));
            Assert.That(request.SampleFrames,Is.EqualTo(600));
        }

        /// <summary>
        /// 比較結果は完走、固定内容、比較可能backend、診断専用でないカリングをすべて満たす場合だけ有効です。
        /// </summary>
        [Test]
        public void IsValidForComparison_RejectsDiagnosticAndFallbackResults(){
            OmniBenchmarkRequest comparisonRequest=new OmniBenchmarkRequest(
                "Saturn",
                OmniBenchmarkKind.SaturnLargeResident,
                OmniBenchmarkCullingMode.Omni,
                OmniBenchmarkResidencyMode.Resident,
                156.0,
                true,
                0.0,
                0.0,
                false,
                120,
                600);
            OmniBenchmarkSceneDescriptor brgDescriptor=new OmniBenchmarkSceneDescriptor(
                "BRG","fingerprint",true,null);
            OmniBenchmarkSceneDescriptor fallbackDescriptor=new OmniBenchmarkSceneDescriptor(
                "Fallback","fingerprint",true,null);
            OmniBenchmarkSceneDescriptor macroOnlyDescriptor=new OmniBenchmarkSceneDescriptor(
                "MacroOnly","fingerprint",true,null);
            OmniBenchmarkSceneDescriptor mismatchedFingerprintDescriptor=new OmniBenchmarkSceneDescriptor(
                "BRG","different-fingerprint",false,"content_fingerprint_mismatch");
            OmniBenchmarkSceneDescriptor missingFingerprintDescriptor=new OmniBenchmarkSceneDescriptor(
                "BRG",string.Empty,true,null);
            OmniBenchmarkRequest diagnosticRequest=new OmniBenchmarkRequest(
                "Saturn",
                OmniBenchmarkKind.SaturnLargeResident,
                OmniBenchmarkCullingMode.AllResidentVisible,
                OmniBenchmarkResidencyMode.Resident,
                156.0,
                true,
                0.0,
                0.0,
                false,
                120,
                600);

            Assert.That(OmniPerformanceBenchmarkRunner.IsValidForComparison(
                true,comparisonRequest,brgDescriptor),Is.True);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidForComparison(
                true,diagnosticRequest,brgDescriptor),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidForComparison(
                true,comparisonRequest,fallbackDescriptor),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidForComparison(
                true,comparisonRequest,macroOnlyDescriptor),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidForComparison(
                true,comparisonRequest,mismatchedFingerprintDescriptor),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidForComparison(
                true,comparisonRequest,missingFingerprintDescriptor),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.IsValidForComparison(
                false,comparisonRequest,brgDescriptor),Is.False);
        }

        /// <summary>
        /// 固定時刻は全標本へ同じ値を渡し、Streaming範囲は先頭・中間・末尾を包含する時刻列へ補間します。
        /// </summary>
        [Test]
        public void TryResolveRequestedSampleSequenceTime_UsesFixedAndInclusiveStreamingRange(){
            OmniBenchmarkRequest fixedRequest=new OmniBenchmarkRequest(
                "Saturn",
                OmniBenchmarkKind.SaturnLargeResident,
                OmniBenchmarkCullingMode.Omni,
                OmniBenchmarkResidencyMode.Resident,
                156.0,
                true,
                0.0,
                0.0,
                false,
                120,
                600);
            OmniBenchmarkRequest streamingRequest=new OmniBenchmarkRequest(
                "Saturn",
                OmniBenchmarkKind.SaturnStreaming,
                OmniBenchmarkCullingMode.Omni,
                OmniBenchmarkResidencyMode.Streaming,
                0.0,
                false,
                116.0,
                146.0,
                true,
                120,
                600);

            Assert.That(OmniPerformanceBenchmarkRunner.TryResolveRequestedSampleSequenceTime(
                fixedRequest,0,600,out double fixedTime),Is.True);
            Assert.That(fixedTime,Is.EqualTo(156.0).Within(1.0e-12));
            Assert.That(OmniPerformanceBenchmarkRunner.TryResolveRequestedSampleSequenceTime(
                fixedRequest,599,600,out fixedTime),Is.True);
            Assert.That(fixedTime,Is.EqualTo(156.0).Within(1.0e-12));

            Assert.That(OmniPerformanceBenchmarkRunner.TryResolveRequestedSampleSequenceTime(
                streamingRequest,0,600,out double firstTime),Is.True);
            Assert.That(OmniPerformanceBenchmarkRunner.TryResolveRequestedSampleSequenceTime(
                streamingRequest,300,600,out double middleTime),Is.True);
            Assert.That(OmniPerformanceBenchmarkRunner.TryResolveRequestedSampleSequenceTime(
                streamingRequest,599,600,out double lastTime),Is.True);
            Assert.That(firstTime,Is.EqualTo(116.0).Within(1.0e-12));
            Assert.That(middleTime,Is.EqualTo(116.0+30.0*300.0/599.0).Within(1.0e-12));
            Assert.That(lastTime,Is.EqualTo(146.0).Within(1.0e-12));
        }

        /// <summary>
        /// 標本番号が範囲外なら、driverが不正な時刻を適用する前に安全に拒否します。
        /// </summary>
        [Test]
        public void TryResolveRequestedSampleSequenceTime_RejectsOutOfRangeSampleIndex(){
            OmniBenchmarkRequest request=new OmniBenchmarkRequest(
                "Saturn",
                OmniBenchmarkKind.SaturnStreaming,
                OmniBenchmarkCullingMode.Omni,
                OmniBenchmarkResidencyMode.Streaming,
                0.0,
                false,
                116.0,
                146.0,
                true,
                120,
                600);

            Assert.That(OmniPerformanceBenchmarkRunner.TryResolveRequestedSampleSequenceTime(
                request,-1,600,out _),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.TryResolveRequestedSampleSequenceTime(
                request,600,600,out _),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.TryResolveRequestedSampleSequenceTime(
                request,0,0,out _),Is.False);
        }

        /// <summary>
        /// 時刻を必要とするSaturn比較は、Scene側Driverがない場合にfail-closedとなることを確認します。
        /// </summary>
        [Test]
        public void RequiresEffectiveSequenceDriver_FailClosesTimedSaturnRequests(){
            OmniBenchmarkRequest untimedGalaxy=new OmniBenchmarkRequest(
                "Galaxy",OmniBenchmarkKind.GalaxyRegression,OmniBenchmarkCullingMode.Unspecified,
                OmniBenchmarkResidencyMode.Unspecified,0.0,false,0.0,0.0,false,120,600);
            OmniBenchmarkRequest largeDefaultTime=new OmniBenchmarkRequest(
                "Saturn",OmniBenchmarkKind.SaturnLargeResident,OmniBenchmarkCullingMode.Omni,
                OmniBenchmarkResidencyMode.Resident,0.0,false,0.0,0.0,false,120,600);
            OmniBenchmarkRequest streamingDefaultRange=new OmniBenchmarkRequest(
                "Saturn",OmniBenchmarkKind.SaturnStreaming,OmniBenchmarkCullingMode.Omni,
                OmniBenchmarkResidencyMode.Streaming,0.0,false,0.0,0.0,false,120,600);
            OmniBenchmarkRequest explicitFixedTime=new OmniBenchmarkRequest(
                "Saturn",OmniBenchmarkKind.SaturnStandard,OmniBenchmarkCullingMode.Omni,
                OmniBenchmarkResidencyMode.Resident,156.0,true,0.0,0.0,false,120,600);

            Assert.That(OmniPerformanceBenchmarkRunner.RequiresEffectiveSequenceDriver(untimedGalaxy),Is.False);
            Assert.That(OmniPerformanceBenchmarkRunner.RequiresEffectiveSequenceDriver(largeDefaultTime),Is.True);
            Assert.That(OmniPerformanceBenchmarkRunner.RequiresEffectiveSequenceDriver(streamingDefaultRange),Is.True);
            Assert.That(OmniPerformanceBenchmarkRunner.RequiresEffectiveSequenceDriver(explicitFixedTime),Is.True);
        }
}
}
