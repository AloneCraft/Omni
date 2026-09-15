using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Verification.Tests
{
    public sealed class RenderingRegressionResultsTests
    {
        [Test]
        public void EnvironmentCapture_RecordsGitAvailabilityAndDirtyStateHonestly()
        {
            RenderingRegressionEnvironment environment =
                RenderingRegressionEnvironment.Capture("git-test");

            Assert.That(environment.gitStateAvailable, Is.True);
            Assert.That(environment.gitRevision, Is.Not.Empty);
            Assert.That(environment.workingTreeDirty, Is.True);
        }
        [Test]
        public void Run_DoesNotTreatUnsupportedOrNotRunAsPass()
        {
            var run = new RenderingRegressionRun
            {
                environment = RenderingRegressionEnvironment.Capture("unit-test"),
            };
            run.results.Add(new RenderingRegressionResult
            {
                caseId = "DEP-001",
                status = RenderingRegressionStatus.Passed,
            });
            run.results.Add(new RenderingRegressionResult
            {
                caseId = "VFX-012",
                status = RenderingRegressionStatus.Unsupported,
            });
            run.results.Add(new RenderingRegressionResult
            {
                caseId = "ED-004",
                status = RenderingRegressionStatus.NotRun,
            });

            Assert.That(run.PassedCount, Is.EqualTo(1));
            Assert.That(run.HasIncompleteResults, Is.True);
            Assert.That(run.results[1].IsPass, Is.False);
            Assert.That(run.results[2].IsPass, Is.False);
        }

        [Test]
        public void RunId_IsUtcAndFilesystemSafe()
        {
            string id = RenderingRegressionResultRecorder.CreateRunId(
                new DateTime(2026, 9, 15, 1, 2, 3, 456, DateTimeKind.Utc));
            Assert.That(id, Is.EqualTo("20260915-010203-456Z"));
            Assert.That(id.IndexOfAny(Path.GetInvalidFileNameChars()), Is.EqualTo(-1));
        }

        [Test]
        public void DiagnosticMask_HlslUsesDynamicGlobalsWithoutKeywords()
        {
            string source = File.ReadAllText(
                Path.Combine(Application.dataPath,
                    "Omni/Runtime/Sharders/RadialInject.hlsl"));
            Assert.That(source, Does.Contain("_OmniRadialDiagnosticEnabled"));
            Assert.That(source, Does.Contain("_OmniRadialDiagnosticMask"));
            Assert.That(source, Does.Not.Contain("#pragma shader_feature OMNI_RADIAL_DIAGNOSTIC"));
        }

        [Test]
        public void VfxMotionHistory_UsesPreviousVfxAndCameraState()
        {
            string source = File.ReadAllText(
                Path.Combine(Application.dataPath,
                    "Omni/Runtime/Sharders/RadialVfxInject.hlsl"));
            Assert.That(source, Does.Contain("TransformPreviousVFXPositionToWorld(positionVFX)"));
            Assert.That(source, Does.Contain("OmniRadialCameraPreviousCurveValue()"));
            Assert.That(source, Does.Contain("_PrevViewProjMatrix"));
        }
    }
}
