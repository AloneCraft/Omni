using System;
using NUnit.Framework;
using Omni.Diagnostics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniGalaxyPerformanceComparisonTests
    {
        [Test]
        public void ValidateJson_ExactlyOneThousandSamplesAndMatchingEnvironment_Passes()
        {
            OmniGalaxyPerformanceComparisonResult result =
                OmniGalaxyPerformanceComparison.ValidateJson(
                    Json(CreateReport(8.0f, 8.5f)),
                    Json(CreateReport(8.2f, 8.7f)));

            Assert.That(result.Passed, Is.True, string.Join(",", result.FailureReasons));
        }

        [TestCase(999)]
        [TestCase(1001)]
        public void ValidateJson_SampleCountMustBeExactlyOneThousand(int count)
        {
            OmniGalaxyPerformanceReport report = CreateReport(8.0f, 8.5f);
            report.requestedSampleFrames = count;
            report.collectedSampleFrames = count;
            report.frameTimingSampleCount = count;

            OmniGalaxyPerformanceComparisonResult result =
                OmniGalaxyPerformanceComparison.ValidateJson(Json(report), Json(CreateReport(8.2f, 8.7f)));

            Assert.That(result.Passed, Is.False);
            Assert.That(result.FailureReasons, Does.Contain("baseline_sample_frames_invalid"));
        }

        [Test]
        public void ValidateJson_AbsoluteP95MaximumGcAndHotPathAreStrict()
        {
            OmniGalaxyPerformanceReport report = CreateReport(16.68f, 33.31f);
            report.cpuMaximumMs = 33.31f;
            report.gpuMaximumMs = 33.31f;
            report.managedGcTotal = 1;
            report.rendererTraversalPerFrame = 1;

            OmniGalaxyPerformanceComparisonResult result =
                OmniGalaxyPerformanceComparison.ValidateJson(Json(report), Json(CreateReport(8.0f, 8.5f)));

            Assert.That(result.Passed, Is.False);
            Assert.That(result.FailureReasons, Does.Contain("baseline_cpu_p95_over_limit"));
            Assert.That(result.FailureReasons, Does.Contain("baseline_cpu_maximum_over_limit"));
            Assert.That(result.FailureReasons, Does.Contain("baseline_managed_gc_nonzero"));
            Assert.That(result.FailureReasons, Does.Contain("baseline_brg_hot_path_work_nonzero"));
        }

        [Test]
        public void ValidateJson_CandidateRegressionOverFivePercentFails()
        {
            OmniGalaxyPerformanceComparisonResult result =
                OmniGalaxyPerformanceComparison.ValidateJson(
                    Json(CreateReport(10.0f, 12.0f)),
                    Json(CreateReport(10.501f, 12.601f)));

            Assert.That(result.Passed, Is.False);
            Assert.That(result.FailureReasons, Does.Contain("candidate_cpu_p95_regressed_over_5_percent"));
            Assert.That(result.FailureReasons, Does.Contain("candidate_gpu_p95_regressed_over_5_percent"));
        }

        [Test]
        public void ValidateJson_EnvironmentMismatchFailsEvenWhenTimingsAreGood()
        {
            OmniGalaxyPerformanceReport candidate = CreateReport(8.0f, 8.5f);
            candidate.environmentFingerprint = "different";
            candidate.graphicsDeviceName = "Other GPU";

            OmniGalaxyPerformanceComparisonResult result =
                OmniGalaxyPerformanceComparison.ValidateJson(
                    Json(CreateReport(8.0f, 8.5f)), Json(candidate));

            Assert.That(result.Passed, Is.False);
            Assert.That(result.FailureReasons, Does.Contain("environment_fingerprint_mismatch"));
        }

        [Test]
        public void ValidateJson_RequiresWindowsDevelopmentIl2CppPlayer()
        {
            OmniGalaxyPerformanceReport baseline = CreateReport(8.0f, 8.5f);
            baseline.platform = "LinuxPlayer";
            baseline.developmentBuild = false;
            baseline.scriptingBackend = "Mono";

            OmniGalaxyPerformanceComparisonResult result =
                OmniGalaxyPerformanceComparison.ValidateJson(
                    Json(baseline), Json(CreateReport(8.2f, 8.7f)));

            Assert.That(result.Passed, Is.False);
            Assert.That(result.FailureReasons, Does.Contain(
                "baseline_platform_invalid"));
            Assert.That(result.FailureReasons, Does.Contain(
                "baseline_development_build_required"));
            Assert.That(result.FailureReasons, Does.Contain(
                "baseline_scripting_backend_invalid"));
        }

        private static OmniGalaxyPerformanceReport CreateReport(float cpuP95Ms, float gpuP95Ms)
        {
            return new OmniGalaxyPerformanceReport
            {
                warmupFrames = 300,
                requestedSampleFrames = 1000,
                collectedSampleFrames = 1000,
                frameTimingSampleCount = 1000,
                completed = true,
                platform = "WindowsPlayer",
                developmentBuild = true,
                scriptingBackend = "IL2CPP",
                direct3D12 = true,
                quality = "PC High",
                backend = "BRG",
                culling = "Omni",
                residency = "Resident",
                environmentFingerprint = "same-environment",
                contentFingerprint = "galaxy-content",
                unityVersion = Application.unityVersion,
                operatingSystem = "Windows",
                graphicsDeviceName = "Test GPU",
                graphicsDeviceVersion = "DX12",
                screenWidth = 1920,
                screenHeight = 1080,
                cpuP95Ms = cpuP95Ms,
                cpuMaximumMs = Math.Min(33.0f, cpuP95Ms + 2.0f),
                gpuP95Ms = gpuP95Ms,
                gpuMaximumMs = Math.Min(33.0f, gpuP95Ms + 2.0f),
                managedGcTotal = 0,
                managedGcMaximumPerFrame = 0,
                rendererTraversalPerFrame = 0,
                propertyBlockOperationsPerFrame = 0,
                boundsWritesPerFrame = 0,
            };
        }

        private static string Json(OmniGalaxyPerformanceReport report)
        {
            return JsonUtility.ToJson(report);
        }
    }
}
