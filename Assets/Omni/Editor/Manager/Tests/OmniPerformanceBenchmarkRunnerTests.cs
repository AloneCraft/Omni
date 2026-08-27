using NUnit.Framework;
using Omni.Diagnostics;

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
