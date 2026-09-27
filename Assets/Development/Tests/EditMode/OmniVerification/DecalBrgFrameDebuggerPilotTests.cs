using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Verification.Tests
{
    /// <summary>元SurfaceInputsの各同期requestでFrame Debuggerのevent名と画像を対応付けます。</summary>
    public sealed class DecalBrgFrameDebuggerPilotTests
    {
        [Test]
        public void EventLabels_OriginalSurfaceInputs()
        {
            var helper = new DecalVerificationSceneTests();
            helper.UseSynchronousShaderCompilationForMeasurements();
            try { helper.RunFrameDebuggerPilot(); }
            finally { helper.RestoreShaderCompilationState(); }
        }
    }

    public sealed partial class DecalVerificationSceneTests
    {
        private bool frameDebuggerPilotEnabled;
        private bool frameDebuggerPilotObserved;

        [Serializable]
        private sealed class FrameDebuggerPilotCaseReport
        {
            public string scope = "Original synchronous SurfaceInputs/ForwardPlus/origin/BRG. Frame Debugger surrounds each original CaptureHdr once until the first original assertion fails. Labels-only reports explicitly mark unavailable event details. Original assertions and order are unchanged. Frame Debugger disables RenderGraph memory aliasing; a successful image is not a product fix.";
            public bool observerInvoked, originalTestPassed;
            public string originalFailure;
        }

        internal void RunFrameDebuggerPilot()
        {
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalBrgFrameDebuggerPilot",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")));
            Directory.CreateDirectory(directory);
            var report = new FrameDebuggerPilotCaseReport();
            bool previousEnabled = frameDebuggerPilotEnabled;
            bool previousObserved = frameDebuggerPilotObserved;
            bool previousRequest = useStandardCameraRenderRequest;
            bool previousReadback = readResidentBeforeCapture;
            bool previousMask = drawIndependentFootprintMask;
            frameDebuggerPilotEnabled = true;
            frameDebuggerPilotObserved = false;
            useStandardCameraRenderRequest = false;
            readResidentBeforeCapture = false;
            drawIndependentFootprintMask = false;
            try
            {
                SurfaceInputs_RemainFixedAcrossOctaveSteps(RenderingRegressionRenderingMode.ForwardPlus, false, true);
                report.originalTestPassed = true;
            }
            catch (Exception error)
            {
                report.originalFailure = error.ToString();
                throw;
            }
            finally
            {
                report.observerInvoked = frameDebuggerPilotObserved;
                frameDebuggerPilotEnabled = previousEnabled;
                frameDebuggerPilotObserved = previousObserved;
                useStandardCameraRenderRequest = previousRequest;
                readResidentBeforeCapture = previousReadback;
                drawIndependentFootprintMask = previousMask;
                File.WriteAllText(Path.Combine(directory, "pilot-case.json"), JsonUtility.ToJson(report, true));
            }
            Assert.That(report.observerInvoked, Is.True, "Frame Debugger pilot did not reach the initial opaque request.");
        }
    }
}
