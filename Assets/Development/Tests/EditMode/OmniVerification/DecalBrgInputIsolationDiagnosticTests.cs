using NUnit.Framework;

namespace Omni.Verification.Tests
{
    /// <summary>描画要求の切り分けは本体の入力受入スイートとは別に実行します。</summary>
    public sealed class DecalBrgInputIsolationDiagnosticTests
    {
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void SurfaceInputs_BrgCaptureIsolationDiagnostic(int sequence)
        {
            var helper = new DecalVerificationSceneTests();
            helper.UseSynchronousShaderCompilationForMeasurements();
            try { helper.RunBrgCaptureIsolationDiagnostic(sequence); }
            finally { helper.RestoreShaderCompilationState(); }
        }
    }
}
