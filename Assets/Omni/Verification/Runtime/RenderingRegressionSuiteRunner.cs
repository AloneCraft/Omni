using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace Omni.Verification
{
    /// <summary>
    /// Editor／Player共通の順次Runnerです。各要求を準備し、固定Step後に非同期Captureして
    /// 同じRun IDのJSONへ逐次保存します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RenderingRegressionSuiteRunner : MonoBehaviour
    {
        private const int PerformanceWarmupFrames = 120;
        private const int PerformanceSampleFrames = 1000;

        [SerializeField] private RenderingRegressionRuntimeController controller;
        [SerializeField] private RenderingRegressionSuite suite = RenderingRegressionSuite.Smoke;
        [SerializeField] private bool runOnStart;
        [SerializeField] private bool quitPlayerOnCompletion;

        public bool IsRunning { get; private set; }
        public string LastRunPath { get; private set; } = string.Empty;
        public RenderingRegressionSuite Suite => suite;

        public void Configure(
            RenderingRegressionRuntimeController runtimeController,
            RenderingRegressionSuite selectedSuite = RenderingRegressionSuite.Smoke,
            bool autoRun = false,
            bool quitWhenComplete = false)
        {
            controller = runtimeController;
            suite = selectedSuite;
            runOnStart = autoRun;
            quitPlayerOnCompletion = quitWhenComplete;
        }

        private void Start()
        {
            if (runOnStart)
            {
                RunConfiguredSuite();
            }
        }

        public bool RunConfiguredSuite()
        {
            return RunSuite(suite);
        }

        public bool RunSuite(RenderingRegressionSuite selectedSuite)
        {
            if (IsRunning || controller == null)
            {
                return false;
            }
            StartCoroutine(Run(selectedSuite));
            return true;
        }

        public IEnumerator Run(RenderingRegressionSuite selectedSuite)
        {
            if (IsRunning || controller == null)
            {
                yield break;
            }

            IsRunning = true;
            string runId = RenderingRegressionResultRecorder.CreateRunId(DateTime.UtcNow);
            var run = new RenderingRegressionRun
            {
                schemaVersion = RenderingRegressionRun.CurrentSchemaVersion,
                suiteName = selectedSuite.ToString(),
                environment = RenderingRegressionEnvironment.Capture(runId),
            };
            var equivalenceBaselines = new Dictionary<string, EquivalenceBaseline>();
            RenderingRegressionRunRequest previousRequest = null;
            try
            {
                IReadOnlyList<RenderingRegressionRunRequest> requests =
                    RenderingRegressionRunMatrix.Create(selectedSuite);
                foreach (RenderingRegressionRunRequest request in requests)
                {
                    controller.PauseTimeline();
                    bool reusePreparedState = IsRendererPair(previousRequest, request);
                    if (!reusePreparedState)
                    {
                        controller.SelectCase(request.caseId);
                        controller.SelectPreset(request.presetId);
                        controller.SelectExecutionPath(request.executionPath);
                        controller.ConfigureInstanceCount(request.instanceCount, out _);
                        controller.SelectRenderingMode(request.rendererMode);
                        controller.ResetTimeline();
                        yield return null;
                    }
                    else
                    {
                        // A/Bは同じ固定Step・VFX generation・particle slotを保ち、
                        // 実Rendererだけを切り替えて順次描画します。
                        controller.SelectRenderingMode(request.rendererMode);
                        yield return null;
                    }

                    PerformanceSample performance = default;
                    if (selectedSuite == RenderingRegressionSuite.Performance)
                    {
                        yield return MeasurePerformance(value => performance = value);
                    }
                    else if (controller.TryGetExecutionContext(
                            out RenderingRegressionExecutionContext context))
                    {
                        while (controller.Clock.StepIndex < context.CaptureStep)
                        {
                            controller.StepTimeline();
                            yield return null;
                        }
                    }

                    // VisualEffect.Simulate advances the fixed clock state, while its draw
                    // buffers become visible on the following regular frame. Give both sides
                    // of the Forward/Forward+ pair the same presentation frame. Effects stay
                    // paused, so this does not advance simulation time, generation, or slots.
                    yield return null;

                    RenderingRegressionResult result = null;
                    yield return controller.CaptureResultAsync(
                        runId, value => result = value);
                    if (result != null)
                    {
                        ApplyRendererEquivalence(
                            request,
                            result,
                            controller.LastCapturePixels,
                            runId,
                            equivalenceBaselines);
                        if (selectedSuite == RenderingRegressionSuite.Performance)
                        {
                            ApplyPerformance(result, in performance);
                        }
                        run.results.Add(result);
                    }
                    LastRunPath = RenderingRegressionResultRecorder.Save(run);
                    previousRequest = request;
                    yield return null;
                }
            }
            finally
            {
                LastRunPath = RenderingRegressionResultRecorder.Save(run);
                RenderingRegressionBrowserEvidence.PublishCompletion(
                    run.environment.runId, run.results.Count);
                IsRunning = false;
                if (quitPlayerOnCompletion && !Application.isEditor)
                {
                    Application.Quit(run.HasIncompleteResults || run.FailedCount > 0 ? 1 : 0);
                }
            }
        }

        private static bool IsRendererPair(
            RenderingRegressionRunRequest previous,
            RenderingRegressionRunRequest current) =>
            previous != null && current != null &&
            // Deterministic GameObject fixtures can be rewound and replayed. Doing so gives
            // both renderer modes the same previous/current frame pair for motion scoring.
            // VFX paths preserve the already-simulated particle slots and generation instead.
            (current.executionPath is RenderingRegressionExecutionPath.VfxMonoBehaviour or
                RenderingRegressionExecutionPath.EcsVfxHybrid) &&
            previous.rendererMode == RenderingRegressionRenderingMode.Forward &&
            current.rendererMode == RenderingRegressionRenderingMode.ForwardPlus &&
            string.Equals(previous.caseId, current.caseId, StringComparison.Ordinal) &&
            string.Equals(previous.presetId, current.presetId, StringComparison.Ordinal) &&
            previous.executionPath == current.executionPath &&
            previous.instanceCount == current.instanceCount;

        private IEnumerator MeasurePerformance(Action<PerformanceSample> callback)
        {
            for (int index = 0; index < PerformanceWarmupFrames; index++)
            {
                controller.StepTimeline();
                yield return null;
            }

            var cpu = new List<float>(PerformanceSampleFrames);
            var gpu = new List<float>(PerformanceSampleFrames);
            var memory = new List<float>(PerformanceSampleFrames);
            using ProfilerRecorder cpuRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Internal, "CPU Main Thread Frame Time");
            using ProfilerRecorder gpuRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Internal, "GPU Frame Time");
            bool cpuUsable = IsTimeRecorderUsable(cpuRecorder);
            bool gpuUsable = IsTimeRecorderUsable(gpuRecorder);
            for (int index = 0; index < PerformanceSampleFrames; index++)
            {
                controller.StepTimeline();
                yield return null;
                if (cpuUsable && cpuRecorder.LastValue > 0L)
                {
                    cpu.Add(cpuRecorder.LastValue / 1_000_000f);
                }
                if (gpuUsable && gpuRecorder.LastValue > 0L)
                {
                    gpu.Add(gpuRecorder.LastValue / 1_000_000f);
                }
                long allocated = Profiler.GetTotalAllocatedMemoryLong();
                if (allocated >= 0L)
                {
                    memory.Add(allocated / (1024f * 1024f));
                }
            }

            callback?.Invoke(new PerformanceSample(
                cpu.ToArray(), gpu.ToArray(), memory.ToArray()));
        }

        private static bool IsTimeRecorderUsable(ProfilerRecorder recorder) =>
            recorder.Valid && recorder.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds;

        private static void ApplyPerformance(
            RenderingRegressionResult result,
            in PerformanceSample performance)
        {
            result.performanceWarmupFrames = PerformanceWarmupFrames;
            result.performanceSampleFrames = PerformanceSampleFrames;
            ApplyStatistics(performance.CpuMainThreadMs,
                out result.cpuMainThreadMedianMs,
                out result.cpuMainThreadP95Ms,
                out result.cpuMainThreadMeasurementAvailable);
            ApplyStatistics(performance.GpuMs,
                out result.gpuMedianMs,
                out result.gpuP95Ms,
                out result.gpuMeasurementAvailable);
            ApplyStatistics(performance.AllocatedMemoryMb,
                out result.allocatedMemoryMedianMb,
                out result.allocatedMemoryP95Mb,
                out result.allocatedMemoryMeasurementAvailable);
        }

        private static void ApplyStatistics(
            float[] samples,
            out float median,
            out float p95,
            out bool available)
        {
            float[] ordered = samples == null
                ? Array.Empty<float>()
                : samples.Where(float.IsFinite).OrderBy(value => value).ToArray();
            available = ordered.Length > 0;
            median = available ? Percentile(ordered, 0.5f) : 0f;
            p95 = available ? Percentile(ordered, 0.95f) : 0f;
        }

        private static float Percentile(float[] ordered, float percentile)
        {
            if (ordered.Length == 1)
            {
                return ordered[0];
            }
            float position = Mathf.Clamp01(percentile) * (ordered.Length - 1);
            int lower = Mathf.FloorToInt(position);
            int upper = Mathf.CeilToInt(position);
            return Mathf.Lerp(ordered[lower], ordered[upper], position - lower);
        }

        private static void ApplyRendererEquivalence(
            RenderingRegressionRunRequest request,
            RenderingRegressionResult result,
            Color32[] pixels,
            string runId,
            Dictionary<string, EquivalenceBaseline> baselines)
        {
            if (result.comparison != RenderingRegressionComparison.Equivalence ||
                pixels == null || pixels.Length == 0)
            {
                return;
            }

            string key = string.Join("|", request.caseId, request.presetId,
                request.executionPath, request.instanceCount);
            if (request.rendererMode == RenderingRegressionRenderingMode.Forward)
            {
                baselines[key] = new EquivalenceBaseline(result, pixels);
                return;
            }
            if (!baselines.TryGetValue(key, out EquivalenceBaseline baseline))
            {
                return;
            }

            float error = RenderingRegressionCaptureService
                .MeanAbsoluteForegroundColorError(baseline.Pixels, pixels);
            string directory = RenderingRegressionResultRecorder.GetRunDirectory(runId);
            string differencePath = RenderingRegressionCaptureService.SaveAbsoluteDifference(
                baseline.Pixels,
                pixels,
                1280,
                720,
                Path.Combine(directory,
                    request.caseId + "-" + request.presetId + "-" +
                    request.executionPath + "-Forward-vs-ForwardPlus-diff.png"));
            ApplyColorMeasurement(baseline.Result, error, differencePath);
            ApplyColorMeasurement(result, error, differencePath);
        }

        private static void ApplyColorMeasurement(
            RenderingRegressionResult result,
            float error,
            string differencePath)
        {
            result.colorAbsoluteError = error;
            result.colorMeasurementAvailable = float.IsFinite(error);
            result.comparisonSource =
                "Forward versus Forward+ target-region equivalence at the same fixed step";
            result.differenceImagePath = differencePath ?? string.Empty;
            RenderingRegressionEvaluationResult evaluation =
                RenderingRegressionEvaluator.Evaluate(new RenderingRegressionEvaluationInput
                {
                    RenderedSampleCount = result.renderedSampleCount,
                    ColorAbsoluteError = error,
                    ColorTolerance = result.colorAbsoluteTolerance,
                });
            result.status = evaluation.Status;
            result.reason = evaluation.Reason;
        }

        private readonly struct EquivalenceBaseline
        {
            public EquivalenceBaseline(
                RenderingRegressionResult result,
                Color32[] pixels)
            {
                Result = result;
                Pixels = pixels;
            }

            public RenderingRegressionResult Result { get; }
            public Color32[] Pixels { get; }
        }

        private readonly struct PerformanceSample
        {
            public PerformanceSample(
                float[] cpuMainThreadMs,
                float[] gpuMs,
                float[] allocatedMemoryMb)
            {
                CpuMainThreadMs = cpuMainThreadMs;
                GpuMs = gpuMs;
                AllocatedMemoryMb = allocatedMemoryMb;
            }

            public float[] CpuMainThreadMs { get; }
            public float[] GpuMs { get; }
            public float[] AllocatedMemoryMb { get; }
        }
    }
}
