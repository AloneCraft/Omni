using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Diagnostics
{
    /// <summary>
    /// Galaxy Player の 300 warm-up + 1,000 sample を、同一環境の baseline と比較する
    /// 専用ゲートです。既存の Saturn 用 600 sample 比較器とは契約を分離します。
    /// </summary>
    public static class OmniGalaxyPerformanceComparison
    {
        public const int RequiredWarmupFrames = 300;
        public const int RequiredSampleFrames = 1000;
        public const float AbsoluteP95LimitMs = 16.67f;
        public const float AbsoluteMaximumLimitMs = 33.3f;
        public const float RelativeRegressionLimit = 1.05f;

        public static OmniGalaxyPerformanceComparisonResult ValidateJson(
            string baselineJson,
            string candidateJson)
        {
            var failures = new List<string>();
            OmniGalaxyPerformanceReport baseline = Deserialize(baselineJson, "baseline", failures);
            OmniGalaxyPerformanceReport candidate = Deserialize(candidateJson, "candidate", failures);
            if (baseline == null || candidate == null)
            {
                return new OmniGalaxyPerformanceComparisonResult(false, failures.ToArray(), 0, 0, 0, 0);
            }

            ValidateReport(baseline, "baseline", failures);
            ValidateReport(candidate, "candidate", failures);
            if (!EnvironmentEquals(baseline, candidate))
            {
                Add(failures, "environment_fingerprint_mismatch");
            }

            if (Finite(baseline.cpuP95Ms) && Finite(candidate.cpuP95Ms) &&
                candidate.cpuP95Ms > baseline.cpuP95Ms * RelativeRegressionLimit)
            {
                Add(failures, "candidate_cpu_p95_regressed_over_5_percent");
            }

            if (Finite(baseline.gpuP95Ms) && Finite(candidate.gpuP95Ms) &&
                candidate.gpuP95Ms > baseline.gpuP95Ms * RelativeRegressionLimit)
            {
                Add(failures, "candidate_gpu_p95_regressed_over_5_percent");
            }

            return new OmniGalaxyPerformanceComparisonResult(
                failures.Count == 0,
                failures.ToArray(),
                baseline.cpuP95Ms,
                candidate.cpuP95Ms,
                baseline.gpuP95Ms,
                candidate.gpuP95Ms);
        }

        private static OmniGalaxyPerformanceReport Deserialize(
            string json,
            string label,
            List<string> failures)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                Add(failures, label + "_json_missing");
                return null;
            }

            try
            {
                OmniGalaxyPerformanceReport report =
                    JsonUtility.FromJson<OmniGalaxyPerformanceReport>(json);
                if (report == null)
                {
                    Add(failures, label + "_json_invalid");
                }

                return report;
            }
            catch (Exception)
            {
                Add(failures, label + "_json_invalid");
                return null;
            }
        }

        private static void ValidateReport(
            OmniGalaxyPerformanceReport report,
            string label,
            List<string> failures)
        {
            if (report.warmupFrames != RequiredWarmupFrames)
            {
                Add(failures, label + "_warmup_frames_invalid");
            }

            if (report.requestedSampleFrames != RequiredSampleFrames ||
                report.collectedSampleFrames != RequiredSampleFrames ||
                report.frameTimingSampleCount != RequiredSampleFrames)
            {
                Add(failures, label + "_sample_frames_invalid");
            }

            if (!report.completed)
            {
                Add(failures, label + "_incomplete");
            }

            if (!report.developmentBuild)
            {
                Add(failures, label + "_development_build_required");
            }

            if (!string.Equals(report.platform, "WindowsPlayer", StringComparison.Ordinal))
            {
                Add(failures, label + "_platform_invalid");
            }

            if (!string.Equals(report.scriptingBackend, "IL2CPP", StringComparison.Ordinal))
            {
                Add(failures, label + "_scripting_backend_invalid");
            }

            if (!report.direct3D12)
            {
                Add(failures, label + "_runtime_device_is_not_direct3d12");
            }

            if (!string.Equals(report.quality, "PC High", StringComparison.Ordinal))
            {
                Add(failures, label + "_quality_invalid");
            }

            if (!string.Equals(report.backend, "BRG", StringComparison.Ordinal))
            {
                Add(failures, label + "_backend_invalid");
            }

            if (!string.Equals(report.culling, "Omni", StringComparison.Ordinal))
            {
                Add(failures, label + "_culling_invalid");
            }

            if (!string.Equals(report.residency, "Resident", StringComparison.Ordinal))
            {
                Add(failures, label + "_residency_invalid");
            }

            if (report.managedGcTotal != 0 || report.managedGcMaximumPerFrame != 0)
            {
                Add(failures, label + "_managed_gc_nonzero");
            }

            if (report.rendererTraversalPerFrame != 0 ||
                report.propertyBlockOperationsPerFrame != 0 ||
                report.boundsWritesPerFrame != 0)
            {
                Add(failures, label + "_brg_hot_path_work_nonzero");
            }

            ValidateTiming(report.cpuP95Ms, report.cpuMaximumMs, label + "_cpu", failures);
            ValidateTiming(report.gpuP95Ms, report.gpuMaximumMs, label + "_gpu", failures);
        }

        private static void ValidateTiming(
            float p95Ms,
            float maximumMs,
            string label,
            List<string> failures)
        {
            if (!Finite(p95Ms) || p95Ms > AbsoluteP95LimitMs)
            {
                Add(failures, label + "_p95_over_limit");
            }

            if (!Finite(maximumMs) || maximumMs > AbsoluteMaximumLimitMs)
            {
                Add(failures, label + "_maximum_over_limit");
            }
        }

        private static bool EnvironmentEquals(
            OmniGalaxyPerformanceReport left,
            OmniGalaxyPerformanceReport right)
        {
            return string.Equals(left.environmentFingerprint, right.environmentFingerprint, StringComparison.Ordinal) &&
                string.Equals(left.unityVersion, right.unityVersion, StringComparison.Ordinal) &&
                string.Equals(left.operatingSystem, right.operatingSystem, StringComparison.Ordinal) &&
                string.Equals(left.graphicsDeviceName, right.graphicsDeviceName, StringComparison.Ordinal) &&
                string.Equals(left.graphicsDeviceVersion, right.graphicsDeviceVersion, StringComparison.Ordinal) &&
                left.screenWidth == right.screenWidth &&
                left.screenHeight == right.screenHeight &&
                left.contentFingerprint == right.contentFingerprint;
        }

        private static void Add(List<string> failures, string reason)
        {
            if (!failures.Contains(reason))
            {
                failures.Add(reason);
            }
        }

        private static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    [Serializable]
    public sealed class OmniGalaxyPerformanceReport
    {
        public int warmupFrames;
        public int requestedSampleFrames;
        public int collectedSampleFrames;
        public int frameTimingSampleCount;
        public bool completed;
        public bool direct3D12;
        public string quality;
        public string platform;
        public bool developmentBuild;
        public string scriptingBackend;
        public string backend;
        public string culling;
        public string residency;
        public string environmentFingerprint;
        public string contentFingerprint;
        public string unityVersion;
        public string operatingSystem;
        public string graphicsDeviceName;
        public string graphicsDeviceVersion;
        public int screenWidth;
        public int screenHeight;
        public float cpuP95Ms;
        public float cpuMaximumMs;
        public float gpuP95Ms;
        public float gpuMaximumMs;
        public long managedGcTotal;
        public long managedGcMaximumPerFrame;
        public long rendererTraversalPerFrame;
        public long propertyBlockOperationsPerFrame;
        public long boundsWritesPerFrame;
    }

    public sealed class OmniGalaxyPerformanceComparisonResult
    {
        internal OmniGalaxyPerformanceComparisonResult(
            bool passed,
            string[] failureReasons,
            float baselineCpuP95Ms,
            float candidateCpuP95Ms,
            float baselineGpuP95Ms,
            float candidateGpuP95Ms)
        {
            Passed = passed;
            FailureReasons = failureReasons ?? Array.Empty<string>();
            BaselineCpuP95Ms = baselineCpuP95Ms;
            CandidateCpuP95Ms = candidateCpuP95Ms;
            BaselineGpuP95Ms = baselineGpuP95Ms;
            CandidateGpuP95Ms = candidateGpuP95Ms;
        }

        public bool Passed { get; }
        public string[] FailureReasons { get; }
        public float BaselineCpuP95Ms { get; }
        public float CandidateCpuP95Ms { get; }
        public float BaselineGpuP95Ms { get; }
        public float CandidateGpuP95Ms { get; }
    }
}
