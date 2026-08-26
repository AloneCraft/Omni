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
    }
}
