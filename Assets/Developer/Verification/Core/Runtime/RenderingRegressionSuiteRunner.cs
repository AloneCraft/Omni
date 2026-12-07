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
        public const string SuiteCommandLineOption = "-omniRenderingRegressionSuite";
        public const string CasesCommandLineOption = "-omniRenderingRegressionCases";
        public const string SuiteUrlOption = "suite";
        public const string CasesUrlOption = "cases";
        private const int PerformanceWarmupFrames = 120;
        private const int PerformanceSampleFrames = 1000;

        [SerializeField] private RenderingRegressionRuntimeController controller;
        [SerializeField] private RenderingRegressionSuite suite = RenderingRegressionSuite.Smoke;
        [SerializeField] private bool runOnStart;
        [SerializeField] private bool quitPlayerOnCompletion;

        private IReadOnlyCollection<string> commandLineCaseIds;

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
                try
                {
                    string[] arguments = Environment.GetCommandLineArgs();
                    suite = ResolveSuiteOverride(arguments, suite);
                    commandLineCaseIds = ResolveCaseFilter(arguments);
                    if (Application.platform == RuntimePlatform.WebGLPlayer)
                    {
                        suite = ResolveSuiteUrlOverride(Application.absoluteURL, suite);
                        IReadOnlyCollection<string> urlCaseIds =
                            ResolveCaseUrlFilter(Application.absoluteURL);
                        if (urlCaseIds != null)
                        {
                            commandLineCaseIds = urlCaseIds;
                        }
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogError("Invalid rendering regression command line: " +
                                   exception.Message);
                    if (!Application.isEditor)
                    {
                        Application.Quit(2);
                    }
                    return;
                }
                RunConfiguredSuite();
            }
        }

        public static RenderingRegressionSuite ResolveSuiteOverride(
            IReadOnlyList<string> arguments,
            RenderingRegressionSuite configuredSuite)
        {
            string value = FindOptionValue(arguments, SuiteCommandLineOption);
            if (string.IsNullOrWhiteSpace(value))
            {
                return configuredSuite;
            }
            if (!Enum.TryParse(value, true, out RenderingRegressionSuite selected) ||
                selected is not (RenderingRegressionSuite.Smoke or
                    RenderingRegressionSuite.Regression or
                    RenderingRegressionSuite.Extended or
                    RenderingRegressionSuite.Performance))
            {
                throw new ArgumentException(
                    $"{SuiteCommandLineOption} must be Smoke, Regression, Extended, or Performance.");
            }
            return selected;
        }

        public static IReadOnlyCollection<string> ResolveCaseFilter(
            IReadOnlyList<string> arguments)
        {
            string value = FindOptionValue(arguments, CasesCommandLineOption);
            return ParseCaseFilter(value, CasesCommandLineOption);
        }

        public static RenderingRegressionSuite ResolveSuiteUrlOverride(
            string absoluteUrl,
            RenderingRegressionSuite configuredSuite)
        {
            string value = FindUrlQueryValue(absoluteUrl, SuiteUrlOption);
            if (string.IsNullOrWhiteSpace(value))
            {
                return configuredSuite;
            }
            return ResolveSuiteOverride(
                new[] { SuiteCommandLineOption, value }, configuredSuite);
        }

        public static IReadOnlyCollection<string> ResolveCaseUrlFilter(string absoluteUrl)
        {
            string value = FindUrlQueryValue(absoluteUrl, CasesUrlOption);
            return ParseCaseFilter(value, CasesUrlOption);
        }

        private static IReadOnlyCollection<string> ParseCaseFilter(
            string value,
            string option)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            string[] values = value.Split(new[] { ',', ';' },
                StringSplitOptions.RemoveEmptyEntries);
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (string item in values)
            {
                string caseId = item.Trim();
                if (!string.IsNullOrEmpty(caseId))
                {
                    result.Add(caseId);
                }
            }
            if (result.Count == 0)
            {
                throw new ArgumentException(
                    $"{option} requires at least one Case ID.");
            }
            return result;
        }

        private static string FindUrlQueryValue(string absoluteUrl, string option)
        {
            if (string.IsNullOrWhiteSpace(absoluteUrl) ||
                !Uri.TryCreate(absoluteUrl, UriKind.Absolute, out Uri uri))
            {
                return null;
            }

            string query = uri.Query.TrimStart('?');
            foreach (string item in query.Split('&'))
            {
                if (string.IsNullOrEmpty(item))
                {
                    continue;
                }
                int separator = item.IndexOf('=');
                string encodedKey = separator >= 0 ? item.Substring(0, separator) : item;
                string key = Uri.UnescapeDataString(encodedKey.Replace('+', ' '));
                if (!string.Equals(key, option, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string encodedValue = separator >= 0 ? item.Substring(separator + 1) : string.Empty;
                return Uri.UnescapeDataString(encodedValue.Replace('+', ' '));
            }
            return null;
        }

        public static IReadOnlyList<RenderingRegressionRunRequest> SelectRequests(
            IReadOnlyList<RenderingRegressionRunRequest> requests,
            IReadOnlyCollection<string> caseIds)
        {
            if (caseIds == null || caseIds.Count == 0)
            {
                return requests;
            }

            RenderingRegressionRunRequest[] selected = requests
                .Where(request => caseIds.Contains(request.caseId))
                .ToArray();
            string[] missing = caseIds
                .Where(caseId => selected.All(request =>
                    !string.Equals(request.caseId, caseId, StringComparison.Ordinal)))
                .OrderBy(caseId => caseId, StringComparer.Ordinal)
                .ToArray();
            if (missing.Length > 0)
            {
                throw new ArgumentException(
                    "Requested Case ID is not part of the selected suite: " +
                    string.Join(", ", missing));
            }
            return selected;
        }

        private static string FindOptionValue(
            IReadOnlyList<string> arguments,
            string option)
        {
            if (arguments == null)
            {
                return null;
            }
            for (int index = 0; index < arguments.Count; index++)
            {
                if (!string.Equals(arguments[index], option,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (index + 1 >= arguments.Count)
                {
                    throw new ArgumentException(option + " requires a value.");
                }
                return arguments[index + 1];
            }
            return null;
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
            // 目視検証の配置を回帰の結果として撮らない。
            HubScaleDistanceInspectionController.ReleaseAll();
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
                IReadOnlyList<RenderingRegressionRunRequest> requests = SelectRequests(
                    RenderingRegressionRunMatrix.Create(selectedSuite),
                    commandLineCaseIds);
                foreach (RenderingRegressionRunRequest request in requests)
                {
                    controller.PauseTimeline();
                    bool reusePreparedState = IsReusableRendererPair(
                        previousRequest, request, selectedSuite);
                    if (reusePreparedState)
                    {
                        // Motionを要求しないVFX A/Bは同じGPU particle slotsを共有する。
                        // VFX Reinitは固定seedでも一部Outputの色を完全には再現しない。
                        controller.SelectRenderingMode(request.rendererMode);
                        yield return null;
                    }
                    else
                    {
                        // Motion Caseは両Rendererを同じseedから固定stepまで再生する。
                        // current/previous bufferはcamera submissionごとに消費されるため、
                        // 粒子状態だけを使い回すと2つ目のMotionVectorsがゼロになる。
                        controller.SelectCase(request.caseId);
                        controller.SelectPreset(request.presetId);
                        controller.SelectExecutionPath(request.executionPath);
                        controller.ConfigureInstanceCount(request.instanceCount, out _);
                        controller.SelectRenderingMode(request.rendererMode);
                        controller.ResetTimeline();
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
                            if (controller.Clock.StepIndex < context.CaptureStep)
                            {
                                yield return null;
                            }
                        }
                    }

                    // Motion以外のVFX OutputはSimulate後のregular frameでdraw bufferを
                    // 確定してから色を採る。Motion Caseではこの静止frameがpreviousを
                    // currentへ追いつかせるため、直後のcamera submissionをCaptureする。
                    if (!RequiresMotionEvidence(request.caseId))
                    {
                        yield return null;
                    }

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

        /// <summary>
        /// Forward+の撮影で、直前のForwardの粒子状態をそのまま使えるならtrueです。Performanceは
        /// 計測のために時計を進めるので使い回さず、両Rendererを同じseedから同じstepまで再生します
        /// （使い回すと2つ目が別のstepで撮られ、同じ固定stepでの比較にならない）。
        /// </summary>
        internal static bool IsReusableRendererPair(
            RenderingRegressionRunRequest previous,
            RenderingRegressionRunRequest current,
            RenderingRegressionSuite suite)
        {
            if (suite == RenderingRegressionSuite.Performance ||
                previous == null || current == null ||
                current.executionPath is not (RenderingRegressionExecutionPath.VfxMonoBehaviour or
                    RenderingRegressionExecutionPath.EcsVfxHybrid) ||
                previous.rendererMode != RenderingRegressionRenderingMode.Forward ||
                current.rendererMode != RenderingRegressionRenderingMode.ForwardPlus ||
                !string.Equals(previous.caseId, current.caseId, StringComparison.Ordinal) ||
                !string.Equals(previous.presetId, current.presetId, StringComparison.Ordinal) ||
                previous.executionPath != current.executionPath ||
                previous.instanceCount != current.instanceCount)
            {
                return false;
            }

            return !RequiresMotionEvidence(current.caseId);
        }

        private static bool RequiresMotionEvidence(string caseId)
        {
            RenderingRegressionCase regressionCase =
                RenderingRegressionDefaults.CreateCases().FirstOrDefault(item =>
                    string.Equals(item.id, caseId, StringComparison.Ordinal));
            RenderingRegressionFeature motion = RenderingRegressionFeature.MotionVectors |
                                                RenderingRegressionFeature.VfxMotionVectors;
            return regressionCase != null &&
                   (regressionCase.requiredFeatures & motion) != 0;
        }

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
                    RequiresVfxParticles =
                        RenderingRegressionExecutionBackends.RequiresVfxGraph(result.executionPath),
                    AliveVfxParticleCount = result.aliveVfxParticleCount,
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
