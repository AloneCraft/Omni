#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Omni.Editor.Performance;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// GardenSceneのEditor CPU計測がGPU Profilerを強制せず開始できる契約を検証します。
    /// </summary>
    public sealed class OmniProfilerCaptureSessionTests
    {
        private bool m_OriginalWarpEnabled;
        private bool m_OriginalProfileEditor;
        private bool m_OriginalProfileGpu;
        private bool m_OriginalProfilerEnabled;
        private string m_StatusDirectory;
        private string m_StatusPath;
        private FieldInfo m_ActiveField;
        private FieldInfo m_CompletionField;
        private FieldInfo m_FramePumpField;
        private FieldInfo m_WarmupFrameCountField;
        private FieldInfo m_TargetFrameCountField;
        private FieldInfo m_OutputPathField;
        private FieldInfo m_StartTimeField;
        private FieldInfo m_DeadlineField;
        private FieldInfo m_SaveAttemptedField;
        private FieldInfo m_FinishStartedField;
        private FieldInfo m_PreviousProfileEditorField;
        private FieldInfo m_PreviousProfileGpuField;
        private FieldInfo m_PreviousEnabledField;
        private FieldInfo m_TemporaryWarpOverrideField;
        private MethodInfo m_FinishMethod;
        private MethodInfo m_TickMethod;
        private MethodInfo m_AbortForAssemblyReloadMethod;
        private MethodInfo m_AbortForEditorQuitMethod;

        [SetUp]
        public void SetUp()
        {
            m_OriginalWarpEnabled = RadialGlobalRenderSystem.WarpEnabled;
            m_OriginalProfileEditor = ProfilerDriver.profileEditor;
            m_OriginalProfileGpu = ProfilerDriver.profileGPU;
            m_OriginalProfilerEnabled = ProfilerDriver.enabled;
            m_StatusDirectory = Path.Combine(
                Path.GetTempPath(),
                "OmniProfilerCaptureSessionTests",
                Guid.NewGuid().ToString("N"));
            m_StatusPath = Path.Combine(m_StatusDirectory, "capture-status.json");
            OmniProfilerCaptureSession.StatusPathOverrideForTests = m_StatusPath;
            OmniProfilerCaptureSession.RepaintRequestOverrideForTests = null;

            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            Type sessionType = typeof(OmniProfilerCaptureSession);
            m_ActiveField = sessionType.GetField("s_Active", flags);
            m_CompletionField = sessionType.GetField("s_Completion", flags);
            m_FramePumpField = sessionType.GetField("s_FramePump", flags);
            m_WarmupFrameCountField = sessionType.GetField("s_WarmupFrameCount", flags);
            m_TargetFrameCountField = sessionType.GetField("s_TargetFrameCount", flags);
            m_OutputPathField = sessionType.GetField("s_OutputPath", flags);
            m_StartTimeField = sessionType.GetField("s_StartTime", flags);
            m_DeadlineField = sessionType.GetField("s_Deadline", flags);
            m_SaveAttemptedField = sessionType.GetField("s_SaveAttempted", flags);
            m_FinishStartedField = sessionType.GetField("s_FinishStarted", flags);
            m_PreviousProfileEditorField = sessionType.GetField(
                "s_PreviousProfileEditor", flags);
            m_PreviousProfileGpuField = sessionType.GetField(
                "s_PreviousProfileGpu", flags);
            m_PreviousEnabledField = sessionType.GetField("s_PreviousEnabled", flags);
            m_TemporaryWarpOverrideField = sessionType.GetField(
                "s_TemporaryWarpOverride", flags);
            m_FinishMethod = sessionType.GetMethod("Finish", flags);
            m_TickMethod = sessionType.GetMethod("Tick", flags);
            m_AbortForAssemblyReloadMethod = sessionType.GetMethod(
                "AbortForAssemblyReload", flags);
            m_AbortForEditorQuitMethod = sessionType.GetMethod(
                "AbortForEditorQuit", flags);

            Assert.That(m_ActiveField, Is.Not.Null);
            Assert.That((bool)m_ActiveField.GetValue(null), Is.False,
                "Profiler capture実行中には復元経路の単体テストを開始できません。");
            Assert.That(m_CompletionField, Is.Not.Null);
            Assert.That(m_FramePumpField, Is.Not.Null);
            Assert.That(m_WarmupFrameCountField, Is.Not.Null);
            Assert.That(m_TargetFrameCountField, Is.Not.Null);
            Assert.That(m_OutputPathField, Is.Not.Null);
            Assert.That(m_StartTimeField, Is.Not.Null);
            Assert.That(m_DeadlineField, Is.Not.Null);
            Assert.That(m_SaveAttemptedField, Is.Not.Null);
            Assert.That(m_FinishStartedField, Is.Not.Null);
            Assert.That(m_PreviousProfileEditorField, Is.Not.Null);
            Assert.That(m_PreviousProfileGpuField, Is.Not.Null);
            Assert.That(m_PreviousEnabledField, Is.Not.Null);
            Assert.That(m_TemporaryWarpOverrideField, Is.Not.Null);
            Assert.That(m_FinishMethod, Is.Not.Null);
            Assert.That(m_TickMethod, Is.Not.Null);
            Assert.That(m_AbortForAssemblyReloadMethod, Is.Not.Null);
            Assert.That(m_AbortForEditorQuitMethod, Is.Not.Null);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_ActiveField != null && (bool)m_ActiveField.GetValue(null))
            {
                m_AbortForAssemblyReloadMethod?.Invoke(null, null);
            }

            if (m_TemporaryWarpOverrideField?.GetValue(null) is IDisposable warpOverride)
            {
                warpOverride.Dispose();
                m_TemporaryWarpOverrideField.SetValue(null, null);
            }

            RadialGlobalRenderSystem.WarpEnabled = m_OriginalWarpEnabled;
            ProfilerDriver.profileEditor = m_OriginalProfileEditor;
            ProfilerDriver.profileGPU = m_OriginalProfileGpu;
            ProfilerDriver.enabled = m_OriginalProfilerEnabled;
            OmniProfilerCaptureSession.RepaintRequestOverrideForTests = null;
            OmniProfilerCaptureSession.StatusPathOverrideForTests = null;

            if (!string.IsNullOrWhiteSpace(m_StatusDirectory) &&
                Directory.Exists(m_StatusDirectory))
            {
                Directory.Delete(m_StatusDirectory, recursive: true);
            }
        }

        [Test]
        public void FramePump_ReportsFullHistoryOnlyWhenTargetIsUnreachable()
        {
            var pump=new ProfilerCaptureFramePump(10,4096,index=>index+1,0);
            pump.Observe(0,4,1); Assert.That(pump.IsHistoryFull,Is.False);
            pump.Observe(0,5,2); Assert.That(pump.IsHistoryFull,Is.False);
            pump.Observe(1,6,3); Assert.That(pump.IsHistoryFull,Is.True);
            Assert.That(pump.CapturedFrameCount,Is.EqualTo(6));

            var enough=new ProfilerCaptureFramePump(5,4096,index=>index+1,0);
            enough.Observe(0,5,1); enough.Observe(1,6,2);
            Assert.That(enough.IsComplete,Is.True); Assert.That(enough.IsHistoryFull,Is.False);
        }

        /// <summary>
        /// D3D12 GPU計測とは独立したCPU-only入口が公開されていることを確認します。
        /// </summary>
        [Test]
        public void CpuOnlyEntryPoint_IsAvailable()
        {
            MethodInfo method = typeof(OmniProfilerCaptureSession).GetMethod(
                "BeginDefaultCpuOnly",
                BindingFlags.Public | BindingFlags.Static);

            Assert.That(method, Is.Not.Null,
                "Gardenの長時間Editor計測はD3D12 GPU Profilerを有効化せず実行できる必要があります。");
        }

        /// <summary>
        /// Garden比較用入口が、Radialワープ指定を明示的に受け取ることを固定します。
        /// </summary>
        [Test]
        public void CpuOnlyRadialEntryPoint_IsAvailable()
        {
            MethodInfo method = typeof(OmniProfilerCaptureSession).GetMethod(
                "BeginDefaultCpuOnlyWithWarpEnabled",
                BindingFlags.Public | BindingFlags.Static);

            Assert.That(method, Is.Not.Null);
            ParameterInfo[] parameters = method.GetParameters();
            Assert.That(parameters.Length, Is.EqualTo(3));
            Assert.That(parameters[1].ParameterType, Is.EqualTo(typeof(bool)));
        }

        /// <summary>
        /// Profiler indexが前進しない間はoutstanding repaintを1件より増やしません。
        /// </summary>
        [Test]
        public void FramePump_IndexDoesNotAdvance_KeepsOneOutstandingRepaint()
        {
            ProfilerCaptureFramePump pump = new ProfilerCaptureFramePump(
                targetFrameCount: 720,
                maximumHistoryFrameCount: 4096,
                getNextFrameIndex: index => index + 1,
                startTime: 0.0);
            int repaintRequestCount = 0;

            Assert.That(
                pump.TryRequestRepaint(false, () => repaintRequestCount++),
                Is.True);
            for (int index = 0; index < 8; index++)
            {
                Assert.That(pump.Observe(-1, -1, index + 1.0), Is.False);
                Assert.That(
                    pump.TryRequestRepaint(false, () => repaintRequestCount++),
                    Is.False);
            }

            Assert.That(repaintRequestCount, Is.EqualTo(1));
            Assert.That(pump.RepaintInFlight, Is.True);
        }

        /// <summary>
        /// 末尾indexが1回前進した後だけ、次のrepaintを正確に1回要求できます。
        /// </summary>
        [Test]
        public void FramePump_OneIndexAdvance_AllowsExactlyOneNextRepaint()
        {
            ProfilerCaptureFramePump pump = new ProfilerCaptureFramePump(
                targetFrameCount: 720,
                maximumHistoryFrameCount: 4096,
                getNextFrameIndex: index => index + 1,
                startTime: 0.0);
            int repaintRequestCount = 0;

            pump.TryRequestRepaint(false, () => repaintRequestCount++);
            Assert.That(pump.Observe(100, 100, 1.0), Is.True);
            Assert.That(pump.RepaintInFlight, Is.False);
            Assert.That(
                pump.TryRequestRepaint(false, () => repaintRequestCount++),
                Is.True);
            Assert.That(
                pump.TryRequestRepaint(false, () => repaintRequestCount++),
                Is.False);

            Assert.That(repaintRequestCount, Is.EqualTo(2));
            Assert.That(pump.RepaintInFlight, Is.True);
        }

        /// <summary>
        /// 履歴走査の再試行だけでは、末尾index未前進のoutstandingを解放しません。
        /// </summary>
        [Test]
        public void FramePump_HistoryRebuildRetry_DoesNotMimicIndexAdvance()
        {
            bool failFirstTraversal = true;
            int repaintRequestCount = 0;
            ProfilerCaptureFramePump pump = new ProfilerCaptureFramePump(
                targetFrameCount: 720,
                maximumHistoryFrameCount: 4096,
                getNextFrameIndex: index =>
                {
                    if (failFirstTraversal)
                    {
                        failFirstTraversal = false;
                        return -1;
                    }

                    return index + 1;
                },
                startTime: 0.0);

            pump.TryRequestRepaint(false, () => repaintRequestCount++);
            Assert.That(pump.Observe(0, 2, 1.0), Is.True);
            pump.TryRequestRepaint(false, () => repaintRequestCount++);
            Assert.That(pump.Observe(0, 2, 2.0), Is.False);
            Assert.That(
                pump.TryRequestRepaint(false, () => repaintRequestCount++),
                Is.False);

            Assert.That(repaintRequestCount, Is.EqualTo(2));
            Assert.That(pump.RepaintInFlight, Is.True);
            Assert.That(pump.CapturedFrameCount, Is.EqualTo(3));
        }

        /// <summary>
        /// 通常進行時はcached末尾からの増分だけを走査し、同一履歴を再走査しません。
        /// </summary>
        [Test]
        public void FramePump_StableFirstIndex_CountsOnlyNewFrames()
        {
            int getNextCallCount = 0;
            ProfilerCaptureFramePump pump = new ProfilerCaptureFramePump(
                targetFrameCount: 720,
                maximumHistoryFrameCount: 4096,
                getNextFrameIndex: index =>
                {
                    getNextCallCount++;
                    return index + 1;
                },
                startTime: 0.0);

            pump.Observe(10, 10, 1.0);
            Assert.That(pump.CapturedFrameCount, Is.EqualTo(1));
            Assert.That(getNextCallCount, Is.EqualTo(0));

            pump.Observe(10, 15, 2.0);
            Assert.That(pump.CapturedFrameCount, Is.EqualTo(6));
            Assert.That(getNextCallCount, Is.EqualTo(5));

            pump.Observe(10, 15, 3.0);
            Assert.That(pump.CapturedFrameCount, Is.EqualTo(6));
            Assert.That(getNextCallCount, Is.EqualTo(5));
        }

        /// <summary>
        /// 120 warmup＋600 sample到達後のsaveとcallbackは再入しても各1回です。
        /// </summary>
        [Test]
        public void Completed720Frames_SaveAndCompletionRunOnce()
        {
            const int targetFrameCount = 720;
            int saveCount = 0;
            int completionCount = 0;
            ProfilerCaptureFramePump pump = new ProfilerCaptureFramePump(
                targetFrameCount,
                maximumHistoryFrameCount: 4096,
                getNextFrameIndex: index => index + 1,
                startTime: 10.0);
            pump.Observe(0, targetFrameCount - 1, 11.0);
            PrepareTemporaryWarpOverride(
                !m_OriginalWarpEnabled,
                (_, _) => completionCount++);
            m_FramePumpField.SetValue(null, pump);
            m_WarmupFrameCountField.SetValue(null, 120);
            m_TargetFrameCountField.SetValue(null, targetFrameCount);
            m_OutputPathField.SetValue(
                null,
                Path.Combine(m_StatusDirectory, "capture.data"));
            m_StartTimeField.SetValue(null, 10.0);
            m_DeadlineField.SetValue(null, 910.0);
            m_SaveAttemptedField.SetValue(null, false);
            m_FinishStartedField.SetValue(null, false);

            OmniProfilerCaptureSession.TrySaveCompletedCapture(
                _ =>
                {
                    saveCount++;
                    return true;
                });
            OmniProfilerCaptureSession.TrySaveCompletedCapture(
                _ =>
                {
                    saveCount++;
                    return true;
                });

            Assert.That(saveCount, Is.EqualTo(1));
            Assert.That(completionCount, Is.EqualTo(1));
            Assert.That((bool)m_ActiveField.GetValue(null), Is.False);
            ProfilerCaptureStatusSnapshot status = ReadStatus();
            Assert.That(status.phase, Is.EqualTo("Completed"));
            Assert.That(status.count, Is.EqualTo(targetFrameCount));
            Assert.That(status.target, Is.EqualTo(targetFrameCount));
            Assert.That(status.repaintInFlight, Is.False);
        }

        /// <summary>
        /// capture外のEditor updateはScene View再描画を一切要求しません。
        /// </summary>
        [Test]
        public void InactiveTick_DoesNotRequestSceneViewRepaint()
        {
            int repaintRequestCount = 0;
            OmniProfilerCaptureSession.RepaintRequestOverrideForTests =
                _ => repaintRequestCount++;

            m_TickMethod.Invoke(null, null);
            m_TickMethod.Invoke(null, null);

            Assert.That(repaintRequestCount, Is.EqualTo(0));
        }

        /// <summary>
        /// 明示中断は保存経路へ入らず、Profiler/Warp復元後にcallbackを一度だけ呼び、
        /// terminal statusをAbortedとして残します。
        /// </summary>
        [Test]
        public void AbortActiveCapture_RestoresWithoutSavingAndCompletesOnce()
        {
            int callbackCount = 0;
            bool callbackSucceeded = true;
            bool callbackObservedRestoredWarp = false;
            string callbackMessage = null;
            string outputPath = Path.Combine(m_StatusDirectory, "aborted-capture.data");
            PrepareTemporaryWarpOverride(
                !m_OriginalWarpEnabled,
                (succeeded, message) =>
                {
                    callbackCount++;
                    callbackSucceeded = succeeded;
                    callbackMessage = message;
                    callbackObservedRestoredWarp =
                        RadialGlobalRenderSystem.WarpEnabled == m_OriginalWarpEnabled;
                });
            m_OutputPathField.SetValue(null, outputPath);
            PerturbProfilerSettings();

            bool aborted = OmniProfilerCaptureSession.AbortActiveCapture(
                out string abortMessage);
            bool repeatedAbort = OmniProfilerCaptureSession.AbortActiveCapture(
                out string repeatedMessage);

            Assert.That(aborted, Is.True);
            Assert.That(repeatedAbort, Is.False);
            Assert.That(abortMessage, Does.Contain("without saving"));
            Assert.That(repeatedMessage, Does.Contain("no-op"));
            Assert.That(callbackCount, Is.EqualTo(1));
            Assert.That(callbackSucceeded, Is.False);
            Assert.That(callbackMessage, Is.EqualTo(abortMessage));
            Assert.That(callbackObservedRestoredWarp, Is.True);
            Assert.That((bool)m_ActiveField.GetValue(null), Is.False);
            Assert.That(File.Exists(outputPath), Is.False);
            AssertProfilerSettingsRestored();
            Assert.That(ReadStatus().phase, Is.EqualTo("Aborted"));
        }

        /// <summary>
        /// capture外の中断はstatus、output、callbackを作らない安全なno-opです。
        /// </summary>
        [Test]
        public void AbortActiveCapture_WhenInactive_IsNoOp()
        {
            bool aborted = OmniProfilerCaptureSession.AbortActiveCapture(
                out string message);

            Assert.That(aborted, Is.False);
            Assert.That(message, Does.Contain("no-op"));
            Assert.That(File.Exists(m_StatusPath), Is.False);
            AssertProfilerSettingsRestored();
        }

        [Test]
        public void DiagnosticCapture_UsesFixed35FramesAndCpuOnly()
        {
            string outputPath = Path.Combine(
                m_StatusDirectory,
                "diagnostic.data");

            OmniProfilerCaptureSession.BeginDiagnosticCpuOnlyWithWarpEnabled(
                outputPath,
                warpEnabled: false,
                completion: null);

            Assert.That(
                (int)m_WarmupFrameCountField.GetValue(null),
                Is.EqualTo(5));
            Assert.That(
                (int)m_TargetFrameCountField.GetValue(null),
                Is.EqualTo(35));
            Assert.That(ProfilerDriver.profileGPU, Is.False);

            Assert.That(
                OmniProfilerCaptureSession.AbortActiveCapture(out _),
                Is.True);
        }

        /// <summary>
        /// Gardenの操作時負荷を固定カメラ計測と混同しないよう、Scene Viewの論理カメラを
        /// 毎フレーム往復させる専用診断入口を公開契約として固定します。
        /// </summary>
        [Test]
        public void CameraMotionDiagnosticEntryPoint_IsAvailable()
        {
            MethodInfo method = typeof(OmniProfilerCaptureSession).GetMethod(
                "BeginDiagnosticCpuOnlyWithCameraMotionAndWarpEnabled",
                BindingFlags.Public | BindingFlags.Static);

            Assert.That(method, Is.Not.Null);
            ParameterInfo[] parameters = method.GetParameters();
            Assert.That(parameters.Length, Is.EqualTo(3));
            Assert.That(parameters[0].ParameterType, Is.EqualTo(typeof(string)));
            Assert.That(parameters[1].ParameterType, Is.EqualTo(typeof(bool)));
            Assert.That(parameters[2].ParameterType, Is.EqualTo(typeof(Action<bool, string>)));
        }

        /// <summary>
        /// 奇数回で中断しても、診断移動の未相殺差分を破棄時にbit一致で開始位置へ戻します。
        /// </summary>
        [Test]
        public void CameraMotionDriver_OddStepThenDispose_RestoresPivotExactly()
        {
            SceneView sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        sceneView, out var before),
                    Is.True);

                var driver = new ProfilerSceneViewMotionDriver(sceneView);
                driver.ApplyNextStep();
                driver.Dispose();

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                        sceneView, out var after),
                    Is.True);
                Assert.That(after.Pivot, Is.EqualTo(before.Pivot));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sceneView);
            }
        }

        /// <summary>
        /// status公開は置換後の完全なJSONだけを残し、一時ファイルを残しません。
        /// </summary>
        [Test]
        public void StatusFile_AtomicReplace_LeavesCompleteLatestSnapshot()
        {
            ProfilerCaptureStatusFile.WriteAtomic(
                m_StatusPath,
                new ProfilerCaptureStatusSnapshot
                {
                    phase = "Warmup",
                    count = 1,
                    target = 720
                });
            ProfilerCaptureStatusFile.WriteAtomic(
                m_StatusPath,
                new ProfilerCaptureStatusSnapshot
                {
                    phase = "Stalled",
                    count = 100,
                    target = 720,
                    repaintInFlight = true
                });

            ProfilerCaptureStatusSnapshot status = ReadStatus();
            Assert.That(status.phase, Is.EqualTo("Stalled"));
            Assert.That(status.count, Is.EqualTo(100));
            Assert.That(status.target, Is.EqualTo(720));
            Assert.That(status.repaintInFlight, Is.True);
            Assert.That(File.Exists(m_StatusPath + ".tmp"), Is.False);
        }

        /// <summary>
        /// 通常の600 sample中はstatus serialize/File I/Oを止め、GC.Allocへ混入させません。
        /// 停滞・完了診断とwarmup外の更新は抑止しません。
        /// </summary>
        [TestCase("Sampling", 119, 120, 720, false)]
        [TestCase("Sampling", 120, 120, 720, true)]
        [TestCase("Sampling", 719, 120, 720, true)]
        [TestCase("Sampling", 720, 120, 720, false)]
        [TestCase("Warmup", 10, 120, 720, false)]
        [TestCase("Stalled", 500, 120, 720, false)]
        [TestCase("Completed", 720, 120, 720, false)]
        public void StatusWriteGate_SuppressesOnlyActiveSampling(
            string phase,
            int capturedFrameCount,
            int warmupFrameCount,
            int targetFrameCount,
            bool expected)
        {
            Assert.That(
                OmniProfilerCaptureSession.ShouldSuppressStatusWriteDuringMeasurement(
                    phase,
                    capturedFrameCount,
                    warmupFrameCount,
                    targetFrameCount),
                Is.EqualTo(expected));
        }

        /// <summary>
        /// 成功・失敗のどちらの完了通知でも、callbackより先に開始前のワープ状態へ戻します。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Finish_AnyResult_RestoresWarpBeforeCompletion(bool succeeded)
        {
            bool callbackObservedOriginal = false;
            PrepareTemporaryWarpOverride(
                !m_OriginalWarpEnabled,
                (_, _) => callbackObservedOriginal =
                    RadialGlobalRenderSystem.WarpEnabled == m_OriginalWarpEnabled);
            PerturbProfilerSettings();

            m_FinishMethod.Invoke(null, new object[] { succeeded, "test" });

            Assert.That(callbackObservedOriginal, Is.True);
            Assert.That(RadialGlobalRenderSystem.WarpEnabled,
                Is.EqualTo(m_OriginalWarpEnabled));
            AssertProfilerSettingsRestored();
            Assert.That(
                ReadStatus().phase,
                Is.EqualTo(succeeded ? "Completed" : "Failed"));
        }

        /// <summary>
        /// IPC callback自身が例外を投げても、その前にワープ状態とセッション状態を復元します。
        /// </summary>
        [Test]
        public void Finish_CompletionThrows_RestoresWarpAndClearsSession()
        {
            PrepareTemporaryWarpOverride(
                !m_OriginalWarpEnabled,
                (_, _) => throw new InvalidOperationException("completion failure"));
            PerturbProfilerSettings();

            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(
                () => m_FinishMethod.Invoke(null, new object[] { true, "test" }));

            Assert.That(exception.InnerException, Is.TypeOf<InvalidOperationException>());
            Assert.That(RadialGlobalRenderSystem.WarpEnabled,
                Is.EqualTo(m_OriginalWarpEnabled));
            Assert.That((bool)m_ActiveField.GetValue(null), Is.False);
            AssertProfilerSettingsRestored();
            Assert.That(ReadStatus().phase, Is.EqualTo("Completed"));
        }

        /// <summary>
        /// Assembly Reloadで非同期callbackを失う場合も、reload前イベントでワープを復元します。
        /// Editor終了時もcallbackを再入させず、全設定復元後にterminal statusを残します。
        /// </summary>
        [TestCase(false, "AbortedReload", TestName = "AbortForAssemblyReload_RestoresWarpAndClearsSession")]
        [TestCase(true, "AbortedQuit", TestName = "AbortForEditorQuit_RestoresSettingsAndWritesTerminalStatus")]
        public void Abort_RestoresSettingsAndWritesTerminalStatus(bool editorQuit, string expectedPhase)
        {
            int callbackCount = 0;
            PrepareTemporaryWarpOverride(
                !m_OriginalWarpEnabled,
                (_, _) => callbackCount++);
            PerturbProfilerSettings();

            (editorQuit ? m_AbortForEditorQuitMethod : m_AbortForAssemblyReloadMethod).Invoke(null, null);

            Assert.That(RadialGlobalRenderSystem.WarpEnabled,
                Is.EqualTo(m_OriginalWarpEnabled));
            Assert.That((bool)m_ActiveField.GetValue(null), Is.False);
            Assert.That(callbackCount, Is.EqualTo(0));
            AssertProfilerSettingsRestored();
            Assert.That(ReadStatus().phase, Is.EqualTo(expectedPhase));
        }

        private void PrepareTemporaryWarpOverride(
            bool requestedWarpEnabled,
            Action<bool, string> completion)
        {
            m_PreviousProfileEditorField.SetValue(null, ProfilerDriver.profileEditor);
            m_PreviousProfileGpuField.SetValue(null, ProfilerDriver.profileGPU);
            m_PreviousEnabledField.SetValue(null, ProfilerDriver.enabled);
            m_CompletionField.SetValue(null, completion);
            m_SaveAttemptedField.SetValue(null, false);
            m_FinishStartedField.SetValue(null, false);
            m_StartTimeField.SetValue(null, 0.0);
            m_DeadlineField.SetValue(null, 900.0);
            m_TemporaryWarpOverrideField.SetValue(
                null,
                new RadialWarpEnabledCaptureOverride(requestedWarpEnabled));
            m_ActiveField.SetValue(null, true);

            Assert.That(RadialGlobalRenderSystem.WarpEnabled,
                Is.EqualTo(requestedWarpEnabled));
        }

        private void PerturbProfilerSettings()
        {
            // D3D12環境でGPU Profilerをテスト目的に有効化しません。開始前値の
            // 復元検証は安全な全無効側へ一時移動して行います。
            ProfilerDriver.profileEditor = false;
            ProfilerDriver.profileGPU = false;
            ProfilerDriver.enabled = false;
        }

        private void AssertProfilerSettingsRestored()
        {
            Assert.That(ProfilerDriver.profileEditor, Is.EqualTo(m_OriginalProfileEditor));
            Assert.That(ProfilerDriver.profileGPU, Is.EqualTo(m_OriginalProfileGpu));
            Assert.That(ProfilerDriver.enabled, Is.EqualTo(m_OriginalProfilerEnabled));
        }

        private ProfilerCaptureStatusSnapshot ReadStatus()
        {
            Assert.That(File.Exists(m_StatusPath), Is.True);
            ProfilerCaptureStatusSnapshot status =
                JsonUtility.FromJson<ProfilerCaptureStatusSnapshot>(
                    File.ReadAllText(m_StatusPath));
            Assert.That(status, Is.Not.Null);
            return status;
        }
    }
}
#endif
