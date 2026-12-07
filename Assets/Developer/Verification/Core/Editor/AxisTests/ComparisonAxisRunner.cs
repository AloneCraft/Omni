using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Omni.BatchRendering;
using Omni.Editor.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>ケースの結果と再実行に必要な入力値。</summary>
    [Serializable]
    internal sealed class ComparisonAxisResult
    {
        [Serializable]
        internal struct MotionFrame
        {
            public double TimeSeconds;
            public double EditorTimeSeconds, ExpectedOffsetPixels, CpuOffsetPixels;
            public int EngineRenderedFrameCount;
            public ulong RadialViewRevision;
            public string Image;
            public ComparisonAxisEvaluation Shape;
            public int[] ChangedPixelsAtSamePosition;
            public int StandardVirtualStalePages, LogarithmicVirtualStalePages;
            public string StandardVirtualShadowState, LogarithmicVirtualShadowState;
        }

        public ComparisonAxisCase Case;
        public string Outcome, Directory, Detail, Exception;
        public ComparisonAxisEvaluation Measurement;
        public ComparisonAxisApvEvaluation ApvMeasurement;
        public ComparisonAxisApvEvaluation[] ApvMotionMeasurements;
        public ComparisonAxisDepth StandardDepth, LogarithmicDepth;
        public string DepthFormat, CpuNotes, MeasurementKind, ImageComparisonReport;
        public int StandardVirtualShadowPages, LogarithmicVirtualShadowPages;
        public double ElapsedMilliseconds, StandardRenderMilliseconds, LogarithmicRenderMilliseconds,
            ReferenceRenderMilliseconds, CpuTraceMilliseconds;
        public string[] Images;
        public string[] Messages;
        public MotionFrame[] MotionFrames;
        public double MotionTravelMeters, ExpectedMotionPixels, ObservedCpuMotionPixels;
        public double MaximumMotionErrorPixels;
    }

    /// <summary>同じ撮影経路でケースを順に実行し、ケースごとの証跡を保存します。</summary>
    internal static class ComparisonAxisRunner
    {
        [Serializable]
        private sealed class RunRecord
        {
            public int SchemaVersion = 1;
            public string Unity, Urp, Omni, Device, GraphicsApi, OperatingSystem, StartedUtc, Status;
            public string ReplayOf;
            public string[] RequiredTuples, CoveredTuples;
            public ComparisonAxisResult[] Results;
        }

        // 一時シーンへ切り替えると Unity がベイク済みシーンの配列を空にすることがある。
        private sealed class SceneState
        {
            internal readonly Scene Active = SceneManager.GetActiveScene();
            internal readonly LightmapsMode LightmapMode = LightmapSettings.lightmapsMode;
            internal readonly LightmapData[] Lightmaps =
                DecalVerificationSceneBuilder.CopyLightmaps(LightmapSettings.lightmaps);
        }

        private sealed class SceneViewPose
        {
            private readonly SceneView m_View;
            private readonly Vector3 m_Pivot;
            private readonly Quaternion m_Rotation;
            private readonly float m_Size;
            private readonly bool m_Orthographic;
            private readonly bool m_HasLogicalPivot;
            private readonly Omni.Logical.Position3 m_LogicalPivot;

            internal static SceneViewPose[] Capture() => SceneView.sceneViews.OfType<SceneView>()
                .Where(view => view != null).Select(view => new SceneViewPose(view)).ToArray();

            internal SceneViewPose(SceneView view)
            {
                m_View = view;
                m_Pivot = view.pivot;
                m_Rotation = view.rotation;
                m_Size = view.size;
                m_Orthographic = view.orthographic;
                m_HasLogicalPivot = OmniSceneViewVerification.TryGetAcceptancePivot(view, out m_LogicalPivot);
            }

            internal void Restore()
            {
                if (m_View == null) return;
                m_View.LookAt(m_Pivot, m_Rotation, m_Size, m_Orthographic, true);
                if (m_HasLogicalPivot &&
                    !OmniSceneViewVerification.TryRestoreAcceptancePivot(m_View, in m_LogicalPivot, m_Size))
                    throw new InvalidOperationException("Scene View の論理ピボットを復元できません。");
                m_View.Repaint();
            }
        }

        private static Scene s_Preview, s_RunScene;
        private static SceneState s_Previous, s_RunPrevious;
        private static Scene s_RunViewScene;
        private static SceneViewPose[] s_RunViews, s_PreviewViews;
        private static Action s_SaveInterrupted;
        private static bool s_Cancel;
        internal static bool IsRunning { get; private set; }

        static ComparisonAxisRunner()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Interrupt;
            EditorApplication.quitting += Interrupt;
            EditorApplication.playModeStateChanged += change =>
            {
                if (change != PlayModeStateChange.ExitingEditMode) return;
                Interrupt();
            };
        }

        internal static void Run(IReadOnlyList<ComparisonAxisCase> cases, Action<ComparisonAxisResult> onCase,
            Action<string> onCompleted, Action<Exception> onError, ComparisonAxisPlan plan = null) =>
            Run(cases, onCase, onCompleted, onError, plan?.RequiredTuples, plan?.CoveredTuples, null);

        internal static void RunRecorded(string path, bool failuresOnly, Action<ComparisonAxisResult> onCase,
            Action<string> onCompleted, Action<Exception> onError)
        {
            string sourcePath = Path.GetFullPath(path);
            RunRecord source = LoadRun(sourcePath);
            ComparisonAxisCase[] cases = source.Results
                .Where(result => !failuresOnly || result?.Outcome is "Failed" or "Error")
                .Select(result => result?.Case).ToArray();
            Run(cases, onCase, onCompleted, onError, failuresOnly ? null : source.RequiredTuples,
                failuresOnly ? null : source.CoveredTuples, sourcePath);
        }

        private static void Run(IReadOnlyList<ComparisonAxisCase> cases, Action<ComparisonAxisResult> onCase,
            Action<string> onCompleted, Action<Exception> onError, string[] requiredTuples, string[] coveredTuples, string replayOf)
        {
            RequireReady();
            if (cases == null || cases.Count == 0) throw new ArgumentException("実行する比較ケースを選んでください。");
            ComparisonAxisCase[] queue = cases.ToArray();
            foreach (ComparisonAxisCase testCase in queue) Validate(testCase);
            ClosePreview();
            string directory = Path.GetFullPath(Path.Combine("TestResults", "ComparisonAxes",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
            System.IO.Directory.CreateDirectory(directory);
            s_Cancel = false;
            IsRunning = true;
            OmniVerificationEditorRoutine.Start(Execute(queue, directory, requiredTuples, coveredTuples, replayOf, onCase, onCompleted),
                exception =>
                {
                    IsRunning = false;
                    if (onError == null) Debug.LogException(exception);
                    else onError(exception);
                });
        }

        internal static void Cancel() => s_Cancel = true;

        /// <summary>保存した入力値を使って一時シーンを開き、既存 Game View に接続します。</summary>
        internal static void Preview(ComparisonAxisCase testCase)
        {
            RequireReady();
            Validate(testCase);
            ClosePreview();
            s_Previous = new SceneState();
            s_PreviewViews = SceneViewPose.Capture();
            try
            {
                Open(testCase, "Omni 比較プレビュー", out s_Preview);
                EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            }
            catch
            {
                ClosePreview();
                throw;
            }
        }

        internal static void ClosePreview()
        {
            try { Close(s_Preview, s_Previous, s_PreviewViews); }
            finally
            {
                s_Preview = default;
                s_Previous = default;
                s_PreviewViews = null;
            }
        }

        internal static ComparisonAxisResult[] LoadResults(string runJsonPath) => LoadRun(runJsonPath).Results;

        internal static OmniObservationOutcome ReadOutcome(string runJsonPath)
        {
            RunRecord record = LoadRun(runJsonPath);
            if (record.Results.Any(result => result?.Outcome is "Failed" or "Error"))
                return OmniObservationOutcome.Failed;
            return record.Status == "Completed" && record.Results.Length != 0 &&
                record.Results.All(result => result?.Outcome == "Passed")
                ? OmniObservationOutcome.Passed : OmniObservationOutcome.Unavailable;
        }

        private static RunRecord LoadRun(string runJsonPath)
        {
            RunRecord record = JsonUtility.FromJson<RunRecord>(File.ReadAllText(runJsonPath));
            if (record == null || record.SchemaVersion != 1 || record.Results == null)
                throw new InvalidDataException("組み合わせ比較の結果 JSON を選んでください。");
            return record;
        }

        private static IEnumerator Execute(IReadOnlyList<ComparisonAxisCase> queue, string directory, string[] requiredTuples,
            string[] coveredTuples, string replayOf, Action<ComparisonAxisResult> onCase, Action<string> onCompleted)
        {
            var record = new RunRecord
            {
                Unity = Application.unityVersion,
                Urp = PackageInfo.FindForAssembly(typeof(UniversalRenderPipeline).Assembly)?.version,
                Omni = PackageInfo.FindForAssembly(typeof(RadialCamera).Assembly)?.version ??
                    typeof(RadialCamera).Assembly.GetName().Version?.ToString(),
                Device = SystemInfo.graphicsDeviceName,
                GraphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                OperatingSystem = SystemInfo.operatingSystem,
                StartedUtc = DateTime.UtcNow.ToString("O"),
                Status = "Running",
                RequiredTuples = requiredTuples,
                CoveredTuples = coveredTuples,
                ReplayOf = replayOf,
                Results = queue.Select(testCase => new ComparisonAxisResult { Case = testCase, Outcome = "NotRun" }).ToArray()
            };
            string jsonPath = Path.Combine(directory, "results.json");
            s_RunViewScene = SceneManager.GetActiveScene();
            s_RunViews = SceneViewPose.Capture();
            s_SaveInterrupted = () =>
            {
                record.Status = "Interrupted";
                Save(jsonPath, record);
            };
            try
            {
                Save(jsonPath, record);
                using (OmniVerificationEditorRoutine.SynchronousShaderCompilation())
                {
                    for (int index = 0; index < queue.Count && !s_Cancel; index++)
                    {
                        ComparisonAxisResult result = record.Results[index];
                        result.Directory = Path.Combine(directory, $"{index + 1:D4}-{result.Case.Id}");
                        System.IO.Directory.CreateDirectory(result.Directory);
                        yield return ExecuteCase(result);
                        Save(jsonPath, record);
                        onCase?.Invoke(result);
                        yield return null;
                    }
                }
                if (record.Status != "Interrupted") record.Status = s_Cancel ? "Cancelled" : "Completed";
                Save(jsonPath, record);
            }
            finally
            {
                IsRunning = false;
                s_SaveInterrupted = null;
                RestoreRunViews();
            }
            onCompleted?.Invoke(jsonPath);
        }

        private static IEnumerator ExecuteCase(ComparisonAxisResult result)
        {
            var watch = Stopwatch.StartNew();
            var messages = new List<string>();
            void OnLog(string message, string stack, LogType type)
            {
                if (type == LogType.Log) return;
                messages.Add(type + " " + message + (type == LogType.Warning ? "" : "\n" + stack));
            }
            var original = new SceneState();
            Scene scratch = default;
            s_RunPrevious = original;
            Application.logMessageReceived += OnLog;
            try
            {
                bool measureDepth = result.Case.Feature == "normal";
                try { Open(result.Case, "Omni 比較テスト " + result.Case.Id, out scratch, measureDepth); }
                catch (Exception error) { RecordError(result, error); }
                s_RunScene = scratch;
                if (result.Outcome == "Error") yield break;

                DistanceComparisonPresentation presentation = null;
                for (int frame = 0; frame < 16 && !s_Cancel; frame++)
                {
                    presentation = OmniComparisonSceneLoader.GetPresentation(scratch);
                    if (presentation != null) break;
                    yield return null;
                }
                // カメラ接続と撮影を別の更新に分け、通常の描画で Pipeline の切り替えを完了させます。
                if (presentation != null && !s_Cancel) yield return OmniVerificationEditorRoutine.Frames(1);
                if (presentation != null && presentation.Sample.VirtualShadows != null)
                {
                    for (int frame = 0; frame < DistanceComparisonPresentation.VirtualShadowSettleFrames && !s_Cancel; frame++)
                    {
                        if (presentation.TryGetReadyVirtualShadowPages(out _, out _)) break;
                        try
                        {
                            presentation.StandardCamera.Render();
                            presentation.LogarithmicCamera.Render();
                        }
                        catch (Exception error) { RecordError(result, error); }
                        if (result.Outcome == "Error") break;
                        yield return null;
                    }
                }
                if (result.Outcome == "Error") yield break;
                if (s_Cancel) yield break;
                ComparisonCapture capture = null;
                OmniComparisonMotion motion = null;
                try
                {
                    if (presentation == null || SceneManager.GetActiveScene() != scratch)
                        throw new InvalidOperationException("一時シーンに3Camerasが接続されませんでした。");
                    using var apvObservation = result.Case.Feature == "apv" ? ComparisonAxisApvFixture.Observe(presentation) : null;
                    capture = ComparisonCapture.Take(presentation, result.Directory, measureDepth);
                    result.DepthFormat = capture.DepthFormat.ToString();
                    result.StandardDepth = capture.StandardDepth;
                    result.LogarithmicDepth = capture.LogarithmicDepth;
                    result.CpuNotes = capture.CpuNotes;
                    result.StandardRenderMilliseconds = capture.StandardRenderMilliseconds;
                    result.LogarithmicRenderMilliseconds = capture.LogarithmicRenderMilliseconds;
                    result.ReferenceRenderMilliseconds = capture.ReferenceRenderMilliseconds;
                    result.CpuTraceMilliseconds = capture.CpuTraceMilliseconds;
                    result.Images = new[] { "comparison.png", "difference.png", "standard.png", "logarithmic.png", "cpu-reference.png" };
                    result.ImageComparisonReport = ComparisonImageMetrics.ReportFileName;
                    bool shadowPagesReady = presentation.TryGetReadyVirtualShadowPages(out result.StandardVirtualShadowPages,
                        out result.LogarithmicVirtualShadowPages);
                    if (presentation.Sample.VirtualShadows is { } shadows)
                    {
                        File.WriteAllLines(Path.Combine(result.Directory, "virtual-shadow-state.txt"), new[]
                        {
                            $"current-pipeline={GraphicsSettings.currentRenderPipeline?.name} expected-pipeline={presentation.Sample.RenderPipeline?.name}",
                            "standard " + shadows.DescribeComparisonCamera(presentation.StandardCamera),
                            "logarithmic " + shadows.DescribeComparisonCamera(presentation.LogarithmicCamera)
                        });
                    }
                    if (result.Case.Feature == "shadow")
                    {
                        var sample = presentation.Sample;
                        File.WriteAllLines(Path.Combine(result.Directory, "shadow-culling.txt"),
                            DescribeShadowInputs(presentation.StandardCamera, sample.StandardRoot)
                                .Concat(DescribeShadowInputs(presentation.LogarithmicCamera, sample.LogarithmicRoot)));
                        File.WriteAllLines(Path.Combine(result.Directory, "shadow-brg.txt"),
                            DescribeShadowBrg(presentation.StandardCamera, presentation.LogarithmicCamera));
                    }
                    if (result.Case.Feature == "shadow" &&
                        presentation.Sample.RenderPipeline is UniversalRenderPipelineAsset shadowPipeline &&
                        shadowPipeline.rendererDataList[0].rendererFeatures
                            .OfType<RenderingRegressionAuxiliaryBufferFeature>().Any(feature => feature.isActive) &&
                        (!shadowPagesReady ||
                            !capture.Standard.Any(pixel => ComparisonImageMetrics.IsForeground(pixel, capture.Background)) ||
                            !capture.Logarithmic.Any(pixel => ComparisonImageMetrics.IsForeground(pixel, capture.Background))))
                    {
                        var observation = ComparisonCapture.Take(presentation, Path.Combine(result.Directory, "shadow-depth"), true);
                        result.StandardDepth = observation.StandardDepth;
                        result.LogarithmicDepth = observation.LogarithmicDepth;
                        File.WriteAllLines(Path.Combine(result.Directory, "shadow-depth", "observation.txt"), new[]
                        {
                            $"standard-color-unchanged={capture.Standard.SequenceEqual(observation.Standard)}",
                            $"logarithmic-color-unchanged={capture.Logarithmic.SequenceEqual(observation.Logarithmic)}",
                            "standard-depth=" + result.StandardDepth.Detail,
                            "logarithmic-depth=" + result.LogarithmicDepth.Detail
                        });
                    }
                    if (!shadowPagesReady)
                        throw new InvalidOperationException("標準と対数の両列で VSM の影ページが揃いませんでした。");
                    if (apvObservation != null)
                    {
                        result.MeasurementKind = "apv";
                        result.ApvMeasurement = ComparisonAxisApvFixture.Evaluate(capture, apvObservation,
                            requireTwoWitnesses: !presentation.Sample.TryGetComponent<OmniComparisonMotion>(out _));
                        result.Outcome = result.ApvMeasurement.Passed ? "Passed" : "Failed";
                        result.Detail = result.ApvMeasurement.Detail;
                    }
                    else EvaluateShape(result, presentation, capture);
                    if (measureDepth)
                    {
                        result.Detail += "\n標準深度: " + result.StandardDepth.Detail + "\n対数深度: " + result.LogarithmicDepth.Detail;
                        if (result.StandardDepth.Outcome == "Failed" || result.LogarithmicDepth.Outcome == "Failed")
                            result.Outcome = "Failed";
                        else if (result.Outcome == "Passed" &&
                            (result.StandardDepth.Outcome != "Passed" || result.LogarithmicDepth.Outcome != "Passed"))
                            result.Outcome = "Unavailable";
                    }
                    presentation.Sample.TryGetComponent(out motion);
                    foreach (var (choice, applicator) in Applicators(result.Case))
                    {
                        string failure = applicator.FindFailure(choice.RawValue, capture.Standard, capture.Logarithmic,
                            capture.Reference, capture.Width, capture.Height);
                        if (string.IsNullOrEmpty(failure)) continue;
                        result.Outcome = "Failed";
                        result.Detail += "\n" + choice.AxisId + " " + failure;
                    }
                }
                catch (Exception error) { RecordError(result, error); }
                if (result.Outcome != "Error" && motion != null)
                {
                    if (result.Case.Feature == "apv")
                        yield return MeasureApvMotion(result, presentation, motion);
                    else
                        yield return MeasureMotion(result, presentation, capture, motion);
                }
            }
            finally
            {
                try { Close(scratch, original); }
                finally
                {
                    Application.logMessageReceived -= OnLog;
                    s_RunScene = default;
                    s_RunPrevious = default;
                    result.ElapsedMilliseconds = watch.Elapsed.TotalMilliseconds;
                    result.Messages = messages.ToArray();
                    if (result.Outcome != "Error" && messages.Any(message =>
                        message.StartsWith("Error ", StringComparison.Ordinal) || message.StartsWith("Exception ", StringComparison.Ordinal) ||
                        message.StartsWith("Assert ", StringComparison.Ordinal)))
                    {
                        result.Outcome = "Error";
                        result.Detail = "テスト中に Unity がエラーを記録しました。";
                    }
                }
            }
        }

        private static void EvaluateShape(ComparisonAxisResult result, DistanceComparisonPresentation presentation, ComparisonCapture capture)
        {
            result.MeasurementKind = "geometry";
            double distance = ComparisonAxisPlan.Parse(result.Case.Distance);
            double halfDepth = ComparisonAxisPlan.Parse(result.Case.Size) * 0.2;
            bool standardVisible = distance + halfDepth > ComparisonAxisPlan.StandardNear &&
                distance - halfDepth < ComparisonAxisPlan.StandardFar;
            result.Measurement = ComparisonAxisEvaluation.Evaluate(capture, standardVisible,
                requireGpuColorParity: standardVisible && result.Case.Feature == "normal");
            if (result.Case.Feature == "decal") result.Measurement.MeasureDecal(capture);
            if (result.Case.Feature == "shadow")
            {
                result.Measurement.MeasureShadows(capture, ComparisonCapture.TakeWithoutRealtimeShadows(
                    presentation, Path.Combine(result.Directory, "without-shadows")));
                result.Images = result.Images.Append("without-shadows/comparison.png").ToArray();
            }
            result.Outcome = result.Measurement.Passed ? "Passed" : "Failed";
            result.Detail = result.Measurement.Detail;
        }

        private static IEnumerator MeasureApvMotion(ComparisonAxisResult result,
            DistanceComparisonPresentation presentation, OmniComparisonMotion motion)
        {
            var measurements = new List<ComparisonAxisApvEvaluation> { result.ApvMeasurement };
            result.MotionTravelMeters = motion.Travel;
            result.ApvMotionMeasurements = measurements.ToArray();
            try
            {
                foreach (double time in new[] { 0.25, 0.5, 1.0 })
                {
                    if (s_Cancel || SceneManager.GetActiveScene() != motion.gameObject.scene)
                    {
                        MarkMotionIncomplete(result);
                        yield break;
                    }
                    try { motion.SetComparisonTime(time); }
                    catch (Exception error) { RecordError(result, error); }
                    if (result.Outcome == "Error") yield break;
                    yield return OmniVerificationEditorRoutine.Frames(1);
                    if (s_Cancel || motion == null || SceneManager.GetActiveScene() != motion.gameObject.scene)
                    {
                        MarkMotionIncomplete(result);
                        yield break;
                    }
                    string folder = FormattableString.Invariant($"motion-{time:0.00}");
                    try
                    {
                        using var observation = ComparisonAxisApvFixture.Observe(presentation);
                        var capture = ComparisonCapture.Take(presentation, Path.Combine(result.Directory, folder));
                        var measurement = ComparisonAxisApvFixture.Evaluate(capture, observation, requireTwoWitnesses: false);
                        measurement.TimeSeconds = time;
                        measurements.Add(measurement);
                        result.ApvMotionMeasurements = measurements.ToArray();
                        result.Images = result.Images.Append(folder + "/comparison.png").ToArray();
                    }
                    catch (Exception error) { RecordError(result, error); }
                    if (result.Outcome == "Error") yield break;
                }
            }
            finally { if (motion != null) motion.SetComparisonTime(0); }

            var first = measurements[0];
            var cool = measurements[2];
            var returned = measurements[3];
            bool MovesAndReturns(ComparisonAxisApvEvaluation.ChromaReading initial,
                ComparisonAxisApvEvaluation.ChromaReading destination, ComparisonAxisApvEvaluation.ChromaReading end) =>
                initial.Average - destination.Average > 0.01 &&
                Math.Abs(initial.Average - end.Average) <= 0.01;
            bool passed = measurements.All(item => item.Passed) &&
                MovesAndReturns(first.StandardChroma, cool.StandardChroma, returned.StandardChroma) &&
                MovesAndReturns(first.LogarithmicChroma, cool.LogarithmicChroma, returned.LogarithmicChroma) &&
                MovesAndReturns(first.CpuChroma, cool.CpuChroma, returned.CpuChroma);
            if (!passed) result.Outcome = "Failed";
            result.Detail += passed
                ? "\n0、0.25、0.5、1秒の色と輪郭、暖色から寒色への変化と復帰が一致しました。"
                : "\nAPV の移動時の色、輪郭、暖色への復帰のいずれかが許容差を超えました。";
        }

        private static IEnumerator MeasureMotion(ComparisonAxisResult result, DistanceComparisonPresentation presentation,
            ComparisonCapture initial, OmniComparisonMotion motion)
        {
            double[] times = { 0, 0.125, 0.25, 0.375, 0.5, 0.5, 0.5, 0.625, 0.75, 0.875, 1 };
            double distance = ComparisonAxisPlan.Parse(result.Case.Distance);
            double halfDepth = ComparisonAxisPlan.Parse(result.Case.Size) * 0.2;
            bool standardVisible = distance + halfDepth > ComparisonAxisPlan.StandardNear &&
                distance - halfDepth < ComparisonAxisPlan.StandardFar;
            bool decal = result.Case.Feature == "decal";
            bool shadow = result.Case.Feature == "shadow";
            var virtualShadows = presentation.Sample.VirtualShadows;
            double focalPixels = initial.Height / (2 * Math.Tan(presentation.StandardCamera.fieldOfView * Math.PI / 360));
            result.MotionTravelMeters = motion.Travel;
            result.ExpectedMotionPixels = focalPixels * motion.Travel / (distance - halfDepth);
            EntityId radialCameraId = presentation.LogarithmicCamera.GetEntityId();
            ulong ReadRadialRevision() => RadialViewRegistry.TryGetLatest(radialCameraId, out var view) ? view.FrameRevision : 0;
            var frames = new List<ComparisonAxisResult.MotionFrame>
            {
                new ComparisonAxisResult.MotionFrame
                {
                    TimeSeconds = 0, Image = "comparison.png", Shape = result.Measurement,
                    EditorTimeSeconds = EditorApplication.timeSinceStartup, EngineRenderedFrameCount = Time.renderedFrameCount,
                    RadialViewRevision = ReadRadialRevision()
                }
            };
            var initialFrame = frames[0];
            ReadShadowUpdates(ref initialFrame);
            frames[0] = initialFrame;
            result.MotionFrames = frames.ToArray();
            if (frames[0].RadialViewRevision == 0)
            {
                MarkMotionIncomplete(result, "対数カメラの初回描画を確認できませんでした。");
                yield break;
            }
            ComparisonCapture previous = initial;
            bool stable = true;
            try
            {
                for (int step = 1; step < times.Length; step++)
                {
                    double seconds = times[step];
                    if (s_Cancel || motion == null || SceneManager.GetActiveScene() != motion.gameObject.scene)
                    {
                        MarkMotionIncomplete(result);
                        yield break;
                    }
                    try { motion.SetComparisonTime(seconds); }
                    catch (Exception error) { RecordError(result, error); }
                    if (result.Outcome == "Error") yield break;
                    yield return OmniVerificationEditorRoutine.Frames(1);
                    if (s_Cancel || motion == null || SceneManager.GetActiveScene() != motion.gameObject.scene)
                    {
                        MarkMotionIncomplete(result);
                        yield break;
                    }
                    bool advanced = false;
                    try
                    {
                        string folder = $"motion-{step:D2}";
                        var current = ComparisonCapture.Take(presentation, Path.Combine(result.Directory, folder));
                        var shape = ComparisonAxisEvaluation.Evaluate(current, standardVisible,
                            requireGpuColorParity: standardVisible && !decal && !shadow);
                        if (decal) shape.MeasureDecal(current);
                        var frame = new ComparisonAxisResult.MotionFrame
                        {
                            TimeSeconds = seconds, Image = folder + "/comparison.png", Shape = shape,
                            EditorTimeSeconds = EditorApplication.timeSinceStartup, EngineRenderedFrameCount = Time.renderedFrameCount,
                            RadialViewRevision = ReadRadialRevision(),
                            ExpectedOffsetPixels = result.ExpectedMotionPixels * OmniComparisonMotion.ProgressAt(seconds),
                            CpuOffsetPixels = decal
                                ? shape.CpuDecalCenterX - frames[0].Shape.CpuDecalCenterX
                                : shape.CpuShape.CenterX - frames[0].Shape.CpuShape.CenterX
                        };
                        ReadShadowUpdates(ref frame);
                        if (shadow)
                        {
                            string control = Path.Combine(folder, "without-shadows");
                            shape.MeasureShadows(current, ComparisonCapture.TakeWithoutRealtimeShadows(
                                presentation, Path.Combine(result.Directory, control)));
                            result.Images = result.Images.Append(control + "/comparison.png").ToArray();
                        }
                        if (seconds == times[step - 1] || seconds == 1)
                        {
                            frame.ChangedPixelsAtSamePosition = CountChangedPixels(seconds == 1 ? initial : previous, current);
                            stable &= frame.ChangedPixelsAtSamePosition.All(count => count == 0);
                        }
                        double error = Math.Abs(frame.ExpectedOffsetPixels - frame.CpuOffsetPixels);
                        result.MaximumMotionErrorPixels = Math.Max(result.MaximumMotionErrorPixels, error);
                        if (seconds == 0.5) result.ObservedCpuMotionPixels = frame.CpuOffsetPixels;
                        frames.Add(frame);
                        result.Images = result.Images.Append(frame.Image).ToArray();
                        result.MotionFrames = frames.ToArray();
                        if (!shape.Passed || error > 1 || !stable) result.Outcome = "Failed";
                        advanced = frame.RadialViewRevision > frames[^2].RadialViewRevision;
                        previous = current;
                    }
                    catch (Exception error) { RecordError(result, error); }
                    if (result.Outcome == "Error") yield break;
                    if (!advanced)
                    {
                        MarkMotionIncomplete(result, "対数カメラの描画リビジョンが進みませんでした。");
                        yield break;
                    }
                }
            }
            finally { if (motion != null) motion.SetComparisonTime(0); }

            result.Detail += FormattableString.Invariant($"\n動き {frames.Count} フレーム: 最大移動誤差 {result.MaximumMotionErrorPixels:F2} px。同じ位置での画素一致: {stable}。");
            if (shadow)
            {
                var beginning = frames[0];
                var midpoint = frames.Last(frame => frame.TimeSeconds == 0.5);
                double standardShift = midpoint.Shape.StandardShadowCenterX - beginning.Shape.StandardShadowCenterX;
                double logarithmicShift = midpoint.Shape.LogarithmicShadowCenterX - beginning.Shape.LogarithmicShadowCenterX;
                bool updated = virtualShadows == null ||
                    (midpoint.StandardVirtualStalePages > beginning.StandardVirtualStalePages &&
                     midpoint.LogarithmicVirtualStalePages > beginning.LogarithmicVirtualStalePages);
                if (standardShift <= 2 || logarithmicShift <= 2 || Math.Abs(standardShift - logarithmicShift) > 1 || !updated)
                    result.Outcome = "Failed";
                result.Detail += FormattableString.Invariant(
                    $"\n影の中心移動 標準 {standardShift:F2} px、対数 {logarithmicShift:F2} px。VSM ページの更新確認: {updated}。");
            }

            void ReadShadowUpdates(ref ComparisonAxisResult.MotionFrame frame)
            {
                if (virtualShadows == null) return;
                frame.StandardVirtualShadowState = virtualShadows.DescribeComparisonCamera(presentation.StandardCamera);
                frame.LogarithmicVirtualShadowState = virtualShadows.DescribeComparisonCamera(presentation.LogarithmicCamera);
                if (virtualShadows.TryGetComparisonStatistics(presentation.StandardCamera, out var standard))
                    frame.StandardVirtualStalePages = standard.DynamicStalePages;
                if (virtualShadows.TryGetComparisonStatistics(presentation.LogarithmicCamera, out var logarithmic))
                    frame.LogarithmicVirtualStalePages = logarithmic.DynamicStalePages;
            }
        }

        private static void MarkMotionIncomplete(ComparisonAxisResult result,
            string reason = "同じシーンで動きの残りフレームを撮影できませんでした。")
        {
            if (result.Outcome == "Passed") result.Outcome = "Unavailable";
            result.Detail += "\n" + reason;
        }

        private static int[] CountChangedPixels(ComparisonCapture previous, ComparisonCapture current)
        {
            int Count(Color32[] first, Color32[] second)
            {
                int changed = 0;
                for (int index = 0; index < first.Length; index++)
                    if (!first[index].Equals(second[index])) changed++;
                return changed;
            }
            return new[] { Count(previous.Standard, current.Standard), Count(previous.Logarithmic, current.Logarithmic),
                Count(previous.Reference, current.Reference) };
        }

        private static void RecordError(ComparisonAxisResult result, Exception error)
        {
            result.Outcome = "Error";
            result.Detail = error.Message;
            result.Exception = error.ToString();
        }

        private static IEnumerable<string> DescribeShadowInputs(Camera camera, Transform root)
        {
            yield return $"{camera.name} layerMask=0x{camera.cullingMask:X8} sceneMask=0x{camera.overrideSceneCullingMask:X16} " +
                $"scene={camera.gameObject.scene.handle} target={camera.targetTexture?.name} " +
                $"activePipeline={GraphicsSettings.currentRenderPipeline?.name}";
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                GameObject owner = renderer.gameObject;
                yield return $"{owner.name} scene={owner.scene.handle} sceneMask=0x{owner.sceneCullingMask:X16} " +
                    $"layer={owner.layer} active={owner.activeInHierarchy} enabled={renderer.enabled} " +
                    $"forceRenderingOff={renderer.forceRenderingOff} shader={renderer.sharedMaterial?.shader?.name}";
            }
        }

        private static IEnumerable<string> DescribeShadowBrg(Camera standard, Camera logarithmic)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            Type service = typeof(RadialSceneBatchRendererService);
            yield return $"active={RadialSceneBatchRendererService.IsActive} " +
                $"generation={RadialSceneBatchRendererService.BackendGeneration} " +
                $"residents={RadialSceneBatchRendererService.ResidentInstanceCount}";
            yield return "registrations=" + service.GetProperty("BatchRegistrationDiagnosticsForBackend", flags)?.GetValue(null);
            MethodInfo commands = service.GetMethod("DrawCommandDiagnosticsForBackend", flags);
            foreach (Camera camera in new[] { standard, logarithmic })
            {
                var view = RadialBatchViewKey.FromCamera(camera);
                yield return $"{camera.name} entity={EntityId.ToULong(camera.GetEntityId())} commands=" +
                    commands?.Invoke(null, new object[] { view });
            }
        }

        private static void Open(ComparisonAxisCase testCase, string name, out Scene scene, bool measureDepth = false)
        {
            var depthPipeline = measureDepth ? ComparisonAxisFixture.EnsureDepthPipeline() : null;
            // Unity refuses NewScene(Additive) while any loaded scene is untitled.
            // Open the empty fixture additively so even untitled user edits can stay loaded.
            bool hasUntitled = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt).Any(loaded => loaded.isLoaded && string.IsNullOrEmpty(loaded.path));
            if (hasUntitled)
            {
                const string scratchPath = OmniComparisonSceneLoader.TransientSamplePath;
                if (SceneManager.GetSceneByPath(scratchPath).isLoaded)
                    throw new InvalidOperationException("比較用の空シーンが既に開かれています。 " + scratchPath);
                scene = EditorSceneManager.OpenScene(scratchPath, OpenSceneMode.Additive);
            }
            else
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                scene.name = name;
            }
            if (SceneManager.GetActiveScene() != scene && !SceneManager.SetActiveScene(scene))
                throw new InvalidOperationException("一時シーンを選択できません。");
            Populate(scene, testCase, depthPipeline);
            OmniComparisonSceneLoader.SetTransientSample(scene);
        }

        internal static OmniComparisonSample Populate(Scene scene, ComparisonAxisCase testCase,
            UniversalRenderPipelineAsset depthPipeline = null)
        {
            OmniComparisonSample sample = ComparisonAxisFixture.Populate(scene, testCase, depthPipeline);
            foreach (var (choice, applicator) in Applicators(testCase))
            {
                sample.ExtendSharedScenes(applicator.SharedScenes.Select(asset => new OmniComparisonSample.SharedScene(asset)).ToArray());
                applicator.Apply(sample, choice.RawValue);
            }
            return sample;
        }

        private static IEnumerable<(ComparisonAxisChoice Choice, ComparisonAxisApplicator Applicator)> Applicators(ComparisonAxisCase testCase) =>
            testCase.Choices.Where(choice => !string.IsNullOrEmpty(choice.ApplicatorGuid)).Select(choice =>
            {
                string path = AssetDatabase.GUIDToAssetPath(choice.ApplicatorGuid);
                var applicator = AssetDatabase.LoadAssetAtPath<ComparisonAxisApplicator>(path);
                if (applicator == null) throw new InvalidDataException("軸の適用処理が見つかりません。 " + choice.AxisId);
                return (choice, applicator);
            }).OrderBy(entry => entry.applicator.Order).ThenBy(entry => entry.choice.AxisId, StringComparer.Ordinal);

        private static void Close(Scene scratch, SceneState previous, SceneViewPose[] views = null)
        {
            if (!scratch.IsValid() || !scratch.isLoaded) return;
            Scene active = SceneManager.GetActiveScene();
            bool restore = previous != null && previous.Active.IsValid() && previous.Active.isLoaded &&
                (active == scratch || active == previous.Active);
            if (!restore)
            {
                EditorSceneManager.CloseScene(scratch, true);
                OmniComparisonSceneLoader.SetTransientSample(default);
                return;
            }

            if (views != null) OmniSceneViewVerification.BeginAcceptanceSceneStateRestore();
            try
            {
                if (active == scratch) SceneManager.SetActiveScene(previous.Active);
                EditorSceneManager.CloseScene(scratch, true);
                // 元の配列は、比較専用のベイクシーンを閉じた後に戻します。
                OmniComparisonSceneLoader.ReleaseTransientDependencies();
                if (SceneManager.GetActiveScene() != previous.Active) return;
                try { DecalVerificationSceneBuilder.RestoreLightmaps(previous.LightmapMode, previous.Lightmaps); }
                finally
                {
                    if (views != null)
                        foreach (SceneViewPose view in views) view.Restore();
                }
            }
            finally
            {
                if (views != null) OmniSceneViewVerification.CompleteAcceptanceSceneStateRestore();
            }
        }

        private static void RestoreRunViews()
        {
            SceneViewPose[] views = s_RunViews;
            s_RunViews = null;
            if (views == null || SceneManager.GetActiveScene() != s_RunViewScene) return;
            OmniSceneViewVerification.BeginAcceptanceSceneStateRestore();
            try
            {
                foreach (SceneViewPose view in views) view.Restore();
            }
            finally { OmniSceneViewVerification.CompleteAcceptanceSceneStateRestore(); }
        }

        private static void Interrupt()
        {
            Cancel();
            ClosePreview();
            try { Close(s_RunScene, s_RunPrevious); }
            finally
            {
                try { RestoreRunViews(); }
                finally { s_SaveInterrupted?.Invoke(); }
            }
        }

        private static void RequireReady()
        {
            if (IsRunning || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                EditorApplication.isUpdating || PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("比較テストはコンパイルと Play が停止した Edit Mode で実行してください。");
        }

        private static void Validate(ComparisonAxisCase testCase)
        {
            if (testCase == null || testCase.Choices == null || testCase.Id != ComparisonAxisPlan.ComputeId(testCase) ||
                !new[] { "normal", "shadow", "decal", "apv" }.Contains(testCase.Feature))
                throw new InvalidDataException("ケース ID、値または描画機能が無効です。");
            if (testCase.Feature == "apv" && !ComparisonAxisApvFixture.IsAvailable)
                throw new InvalidDataException("APV の焼成済み開発シーンが見つかりません。");
        }

        private static void Save(string path, RunRecord record)
        {
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(record, true));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
    }
}
