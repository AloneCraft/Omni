using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Verification.Tests
{
    public sealed class RenderingRegressionResultsTests
    {
        [Test]
        public void ForegroundColorError_DoesNotDiluteMissingTargetAcrossBackground()
        {
            Color32[] first =
            {
                new(0, 0, 0, 255),
                new(255, 0, 0, 255),
            };
            Color32[] second =
            {
                new(0, 0, 0, 255),
                new(0, 255, 0, 255),
            };

            Assert.That(RenderingRegressionCaptureService
                    .MeanAbsoluteForegroundColorError(first, second),
                Is.EqualTo(2f / 3f).Within(1e-6f));
        }

        [Test]
        public void ForegroundComponentCentroid_SelectsComponentNearestExpectedWitness()
        {
            var pixels = new Color32[25];
            pixels[1 + 1 * 5] = new Color32(255, 255, 255, 255);
            pixels[2 + 1 * 5] = new Color32(255, 255, 255, 255);
            pixels[1 + 2 * 5] = new Color32(255, 255, 255, 255);
            pixels[2 + 2 * 5] = new Color32(255, 255, 255, 255);
            pixels[4 + 4 * 5] = new Color32(255, 0, 0, 255);

            bool found = RenderingRegressionCaptureService
                .TryFindForegroundComponentCentroid(
                    pixels, 5, 5, new Vector2(1.75f, 1.75f),
                    out Vector2 centroid, out int count);

            Assert.That(found, Is.True);
            Assert.That(count, Is.EqualTo(4));
            Assert.That(centroid.x, Is.EqualTo(2f).Within(1e-6f));
            Assert.That(centroid.y, Is.EqualTo(2f).Within(1e-6f));
        }

        [Test]
        public void TargetIdError_UsesRedBlueFixtureIdentityAtWitness()
        {
            var pixels = new Color32[25];
            for (int y = 1; y <= 3; y++)
            for (int x = 1; x <= 3; x++)
            {
                pixels[x + y * 5] = new Color32(200, 5, 10, 255);
            }

            Assert.That(RenderingRegressionCaptureService
                .TryMeasureRedBlueTargetIdError(
                    pixels, 5, 5, new Vector2(2.5f, 2.5f), true, out float error),
                Is.True);
            Assert.That(error, Is.Zero);
        }

        [Test]
        public void AuxiliaryCoverage_SeparatesInteriorMismatchFromOnePixelBoundaryBand()
        {
            const int size = 9;
            var color = new Color32[size * size];
            var normals = new Vector4[size * size];
            for (int y = 1; y <= 7; y++)
            for (int x = 1; x <= 7; x++)
            {
                int index = x + y * size;
                color[index] = new Color32(255, 255, 255, 255);
                // URP/WebGPUのcamera normalsは単位vectorとして読めない符号化値も返す。
                // clear値との差で領域を判定し、長さ0.5未満を背景扱いしない。
                normals[index] = new Vector4(0.1f, 0f, 0f, 0f);
            }
            normals[1 + 4 * size] = Vector4.zero;

            Assert.That(RenderingRegressionCaptureService.TryMeasureAuxiliaryCoverageError(
                color, normals, size, size,
                RenderingRegressionAuxiliaryBufferKind.Normals,
                out float interior, out float boundary), Is.True);
            Assert.That(interior, Is.Zero);
            Assert.That(boundary, Is.GreaterThan(0f));

            normals[4 + 4 * size] = Vector4.zero;
            Assert.That(RenderingRegressionCaptureService.TryMeasureAuxiliaryCoverageError(
                color, normals, size, size,
                RenderingRegressionAuxiliaryBufferKind.Normals,
                out interior, out boundary), Is.True);
            Assert.That(interior, Is.GreaterThan(0f));
        }

        [Test]
        public void Evaluator_FailsInteriorAuxiliaryCoverageMismatch()
        {
            RenderingRegressionEvaluationResult result =
                RenderingRegressionEvaluator.Evaluate(
                    new RenderingRegressionEvaluationInput
                    {
                        RenderedSampleCount = 10,
                        DepthCoverageInteriorError = 0.01f,
                        DepthCoverageTolerance = 0.001f,
                    });

            Assert.That(result.Status, Is.EqualTo(RenderingRegressionStatus.Failed));
            Assert.That(result.Reason, Does.Contain("depth coverage interior"));
        }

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
        public void Save_WritesJsonAndJUnitXmlWithHonestStatuses()
        {
            string runId = "xml-unit-" + Guid.NewGuid().ToString("N");
            string directory = RenderingRegressionResultRecorder.GetRunDirectory(runId);
            try
            {
                var run = new RenderingRegressionRun
                {
                    suiteName = "Smoke",
                    environment = RenderingRegressionEnvironment.Capture(runId),
                };
                run.results.Add(new RenderingRegressionResult
                {
                    caseId = "DEP-001",
                    presetId = "P-STD",
                    executionPathName = "GameObjectMonoBehaviour",
                    requestedRendererModeName = "Forward",
                    status = RenderingRegressionStatus.Passed,
                    reason = "within tolerance",
                });
                run.results.Add(new RenderingRegressionResult
                {
                    caseId = "VFX-005",
                    presetId = "P-STD",
                    executionPathName = "VfxMonoBehaviour",
                    requestedRendererModeName = "ForwardPlus",
                    status = RenderingRegressionStatus.Unsupported,
                    reason = "missing physical lighting packet",
                });

                string jsonPath = RenderingRegressionResultRecorder.Save(run);
                string xmlPath = Path.Combine(directory, "rendering-regression.xml");

                Assert.That(File.Exists(jsonPath), Is.True);
                Assert.That(File.Exists(xmlPath), Is.True);
                string xml = File.ReadAllText(xmlPath);
                Assert.That(xml, Does.Contain("tests=\"2\""));
                Assert.That(xml, Does.Contain("failures=\"0\""));
                Assert.That(xml, Does.Contain("skipped=\"1\""));
                Assert.That(xml, Does.Contain("Unsupported: missing physical lighting packet"));
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        [Test]
        public void Save_WritesStandardJsonNullForUnavailableMeasurements()
        {
            string runId = "json-unit-" + Guid.NewGuid().ToString("N");
            string directory = RenderingRegressionResultRecorder.GetRunDirectory(runId);
            try
            {
                var run = new RenderingRegressionRun
                {
                    suiteName = "Smoke",
                    environment = RenderingRegressionEnvironment.Capture(runId),
                };
                run.results.Add(new RenderingRegressionResult
                {
                    caseId = "DEP-001",
                    status = RenderingRegressionStatus.Passed,
                    screenErrorPixels = float.NaN,
                    motionErrorPixels = float.PositiveInfinity,
                    normalErrorDegrees = float.NegativeInfinity,
                    screenMeasurementAvailable = false,
                    motionMeasurementAvailable = false,
                    normalMeasurementAvailable = false,
                });

                string jsonPath = RenderingRegressionResultRecorder.Save(run);
                string json = File.ReadAllText(jsonPath);

                Assert.That(json, Does.Not.Contain("NaN"));
                Assert.That(json, Does.Not.Contain("Infinity"));
                Assert.That(json, Does.Contain("\"screenErrorPixels\": null"));
                Assert.That(json, Does.Contain("\"screenMeasurementAvailable\": false"));
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        [Test]
        public void DiagnosticMask_HlslUsesDynamicGlobalsWithoutKeywords()
        {
            string source = File.ReadAllText(
                Path.Combine(Application.dataPath,
                    "Omni/Core/Runtime/Sharders/RadialInject.hlsl"));
            Assert.That(source, Does.Contain("_OmniRadialDiagnosticEnabled"));
            Assert.That(source, Does.Contain("_OmniRadialDiagnosticMask"));
            Assert.That(source, Does.Not.Contain("#pragma shader_feature OMNI_RADIAL_DIAGNOSTIC"));
        }

        [Test]
        public void VfxMotionHistory_UsesPreviousVfxAndCameraState()
        {
            string source = File.ReadAllText(
                Path.Combine(Application.dataPath,
                    "Omni/Core/Runtime/Sharders/RadialVfxInject.hlsl"));
            Assert.That(source, Does.Contain("TransformPreviousVFXPositionToWorld(positionVFX)"));
            Assert.That(source, Does.Contain("OmniRadialCameraPreviousCurveValue()"));
            Assert.That(source, Does.Contain("OmniVfxPreviousPreciseToCameraRelative"));
            Assert.That(source, Does.Contain("_RadialGlobal_PreviousRadialTransformRelative"));
            Assert.That(source, Does.Contain("_PrevViewProjMatrix"));
        }

        [Test]
        public void RadialGlobalLit_ConnectsUrpMotionVectorsToRadialHistory()
        {
            // 本体のシェーダーは根（開発の Assets/Omni、配布の Packages/com.alonecraft.omni）に依存しないよう、
            // 同じフォルダーの HLSL を相対パスで include します。本文を BRG の sidecar へ写すときは、
            // OmniShaderIncludePaths が元の位置を基準に、そのときの本体の根の資産パスへ直します。
            const string shaderPath = "Runtime/Sharders/RadialGlobalLit.shader";
            const string motionVectorsPath = "Runtime/Sharders/RadialObjectMotionVectors.hlsl";
            string source = File.ReadAllText(OmniProductPaths.CombineAbsolute(shaderPath));

            Assert.That(source, Does.Contain("Name \"MotionVectors\""));
            Assert.That(source, Does.Contain("\"LightMode\" = \"MotionVectors\""));
            Assert.That(source, Does.Contain("#include_with_pragmas \"RadialObjectMotionVectors.hlsl\""),
                "The product shader must include its motion vector HLSL relative to itself, not under a fixed root.");
            Assert.That(File.Exists(OmniProductPaths.CombineAbsolute(motionVectorsPath)), Is.True);
            Assert.That(
                Omni.Converter.OmniShaderIncludePaths.AbsolutizeRelativeIncludes(
                    source, OmniProductPaths.Combine(shaderPath)),
                Does.Contain("#include_with_pragmas \"" + OmniProductPaths.Combine(motionVectorsPath) + "\""),
                "A copied shader body must include the motion vector HLSL under the current product root.");
            Assert.That(source, Does.Contain("_AddPrecomputedVelocity"));
        }

        [Test]
        public void RadialGlobalLit_ShadowFragmentKeepsWebGpuBrgBufferLayout()
        {
            string source = File.ReadAllText(
                Path.Combine(Application.dataPath,
                    "Omni/Core/Runtime/Sharders/RadialGlobalLit.shader"));

            Assert.That(source, Does.Contain(
                "clip(OmniRadialUseTransformValue() + 0.5f)"));
            Assert.That(source, Does.Contain("defined(OMNI_BRG_SIDECAR)"));
        }

        [TestCase("VFX_Quad.vfx")]
        [TestCase("VFX_Mesh.vfx")]
        [TestCase("VFX_Strip.vfx")]
        [TestCase("VFX_ShaderGraph.vfx")]
        [TestCase("VFX_LitDecal.vfx")]
        [TestCase("VFX_SoftParticle.vfx")]
        public void GeneratedVfxFixture_EnablesMotionVectorsOnEveryOutput(string fileName)
        {
            string source = File.ReadAllText(
                Path.Combine(Application.dataPath,
                    "Developer/Verification/Core/Generated/VFX", fileName));

            Assert.That(source, Does.Contain("generateMotionVector: 1"));
            Assert.That(source, Does.Not.Contain("generateMotionVector: 0"));
            if (string.Equals(fileName, "VFX_Quad.vfx", StringComparison.Ordinal) ||
                string.Equals(fileName, "VFX_Mesh.vfx", StringComparison.Ordinal))
            {
                Assert.That(source, Does.Contain("blendMode: 3"),
                    "URP 17.5 only generates VFX object motion for opaque outputs.");
            }
            if (string.Equals(fileName, "VFX_SoftParticle.vfx", StringComparison.Ordinal))
            {
                // 不透明な受け面（深度を書く）と、soft particleの半透明の粒子
                Assert.That(source, Does.Contain("blendMode: 3"));
                Assert.That(source, Does.Contain("useSoftParticle: 1"));
            }
            if (!string.Equals(fileName, "VFX_LitDecal.vfx", StringComparison.Ordinal))
            {
                // 取り込んだ VFX 資産の中の出力シェーダー（Player に入るもの）に、motion vector の Pass があること。
                Shader[] shaders = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(
                        "Assets/Developer/Verification/Core/Generated/VFX/" + fileName)
                    .OfType<Shader>().ToArray();
                Assert.That(shaders, Is.Not.Empty);
                Assert.That(shaders.Any(shader => Omni.Converter.OmniUrpSubshader.PassNames(shader)
                        .Contains("MotionVectors")),
                    Is.True,
                    "The imported output shader must contain a motion-vector pass.");
            }

            string profileName = Path.GetFileNameWithoutExtension(fileName);
            string profile = File.ReadAllText(
                Path.Combine(Application.dataPath,
                    "Developer/Verification/Core/Generated/Profiles", profileName + ".asset"));
            Assert.That(profile, Does.Match("sourceFingerprint: [0-9a-f]{32}"));
        }

        [Test]
        public void Evaluator_RequiresRenderedEvidenceAndFiniteMeasurements()
        {
            var missing = new RenderingRegressionEvaluationInput
            {
                RenderedSampleCount = 0,
                ScreenErrorPixels = 0f,
                ScreenTolerancePixels = 1f,
            };
            RenderingRegressionEvaluationResult missingResult =
                RenderingRegressionEvaluator.Evaluate(missing);
            Assert.That(missingResult.Status, Is.EqualTo(RenderingRegressionStatus.Failed));

            var valid = new RenderingRegressionEvaluationInput
            {
                RenderedSampleCount = 10,
                ScreenErrorPixels = 0.5f,
                ScreenTolerancePixels = 1f,
                ColorAbsoluteError = 0.005f,
                ColorTolerance = 0.01f,
            };
            RenderingRegressionEvaluationResult validResult =
                RenderingRegressionEvaluator.Evaluate(valid);
            Assert.That(validResult.Status, Is.EqualTo(RenderingRegressionStatus.Passed));
        }

        [Test]
        public void Evaluator_VfxPathRequiresAliveParticles()
        {
            {
                // VFX 経路で粒子が無いときは、受け側の床などの画素が一致しても合格にしない（VFX-012 の偽の合格）
                var input = new RenderingRegressionEvaluationInput
                {
                    RenderedSampleCount = 1678,
                    ColorAbsoluteError = 0f,
                    ColorTolerance = 0.01f,
                    RequiresVfxParticles = true,
                    AliveVfxParticleCount = 0,
                };
                RenderingRegressionEvaluationResult result = RenderingRegressionEvaluator.Evaluate(input);
                Assert.That(result.Status, Is.EqualTo(RenderingRegressionStatus.Failed));
                Assert.That(result.Reason, Does.Contain("alive particles"));
            }
            {
                // 粒子があれば従来どおり測定で判定する
                var input = new RenderingRegressionEvaluationInput
                {
                    RenderedSampleCount = 7,
                    ColorAbsoluteError = 0f,
                    ColorTolerance = 0.01f,
                    RequiresVfxParticles = true,
                    AliveVfxParticleCount = 16,
                };
                Assert.That(RenderingRegressionEvaluator.Evaluate(input).Status,
                    Is.EqualTo(RenderingRegressionStatus.Passed));
            }
            {
                // VFX 以外の経路は粒子数を見ない
                var input = new RenderingRegressionEvaluationInput
                {
                    RenderedSampleCount = 2010,
                    ColorAbsoluteError = 0f,
                    ColorTolerance = 0.01f,
                    RequiresVfxParticles = false,
                    AliveVfxParticleCount = 0,
                };
                Assert.That(RenderingRegressionEvaluator.Evaluate(input).Status,
                    Is.EqualTo(RenderingRegressionStatus.Passed));
            }
        }

        [Test]
        public void CaptureImplementation_UsesAsyncGpuReadbackInsteadOfSynchronousReadPixels()
        {
            string source = File.ReadAllText(Path.Combine(
                Application.dataPath,
                "Developer/Verification/Core/Runtime/RenderingRegressionCaptureService.cs"));

            Assert.That(source, Does.Contain("AsyncGPUReadback.Request"));
            Assert.That(source, Does.Not.Contain("ReadPixels("));
        }

        [Test]
        public void SuiteRunner_ReusesVfxRendererPairOnlyWhenNoFramesAreMeasuredBetweenCaptures()
        {
            var forward = new RenderingRegressionRunRequest
            {
                caseId = "VFX-011",
                presetId = "P-STD",
                rendererMode = RenderingRegressionRenderingMode.Forward,
                executionPath = RenderingRegressionExecutionPath.EcsVfxHybrid,
                instanceCount = 100,
            };
            var forwardPlus = new RenderingRegressionRunRequest
            {
                caseId = "VFX-011",
                presetId = "P-STD",
                rendererMode = RenderingRegressionRenderingMode.ForwardPlus,
                executionPath = RenderingRegressionExecutionPath.EcsVfxHybrid,
                instanceCount = 100,
            };
            {
                // 通常のスイートでは、Forward+はForwardの粒子状態を同じstepのまま使う
                Assert.That(RenderingRegressionSuiteRunner.IsReusableRendererPair(
                    forward, forwardPlus, RenderingRegressionSuite.Extended), Is.True);
            }
            {
                // Performanceは計測で時計を進めるため、両Rendererを同じstepまで再生し直す
                Assert.That(RenderingRegressionSuiteRunner.IsReusableRendererPair(
                    forward, forwardPlus, RenderingRegressionSuite.Performance), Is.False);
            }
        }

        [Test]
        public void PlayerArguments_SelectRegressionSuiteAndRequestedCases()
        {
            string[] arguments =
            {
                "OmniRenderingRegression.exe",
                RenderingRegressionSuiteRunner.SuiteCommandLineOption,
                "Regression",
                RenderingRegressionSuiteRunner.CasesCommandLineOption,
                "VFX-007,VFX-008",
            };

            RenderingRegressionSuite suite =
                RenderingRegressionSuiteRunner.ResolveSuiteOverride(
                    arguments, RenderingRegressionSuite.Smoke);
            var caseIds = RenderingRegressionSuiteRunner.ResolveCaseFilter(arguments);
            var requests = RenderingRegressionSuiteRunner.SelectRequests(
                RenderingRegressionRunMatrix.Create(suite), caseIds);

            Assert.That(suite, Is.EqualTo(RenderingRegressionSuite.Regression));
            Assert.That(requests.Count, Is.EqualTo(4));
            Assert.That(requests.Select(request => request.caseId).Distinct(),
                Is.EquivalentTo(new[] { "VFX-007", "VFX-008" }));
            Assert.That(requests.Select(request => request.rendererMode),
                Does.Contain(RenderingRegressionRenderingMode.Forward));
            Assert.That(requests.Select(request => request.rendererMode),
                Does.Contain(RenderingRegressionRenderingMode.ForwardPlus));
        }

        [Test]
        public void PlayerArguments_RejectCaseOutsideSelectedSuite()
        {
            var caseIds = new[] { "VFX-999" };

            Assert.That(() => RenderingRegressionSuiteRunner.SelectRequests(
                    RenderingRegressionRunMatrix.Create(RenderingRegressionSuite.Regression),
                    caseIds),
                Throws.ArgumentException.With.Message.Contains("VFX-999"));
        }

        [Test]
        public void WebGpuUrl_SelectsRegressionSuiteAndRequestedCases()
        {
            const string url =
                "http://127.0.0.1:12345/?suite=Regression&cases=VFX-007%2CVFX-008%2CVFX-010";

            RenderingRegressionSuite suite =
                RenderingRegressionSuiteRunner.ResolveSuiteUrlOverride(
                    url, RenderingRegressionSuite.Smoke);
            var caseIds = RenderingRegressionSuiteRunner.ResolveCaseUrlFilter(url);
            var requests = RenderingRegressionSuiteRunner.SelectRequests(
                RenderingRegressionRunMatrix.Create(suite), caseIds);

            Assert.That(suite, Is.EqualTo(RenderingRegressionSuite.Regression));
            Assert.That(requests.Count, Is.EqualTo(6));
            Assert.That(requests.Select(request => request.caseId).Distinct(),
                Is.EquivalentTo(new[] { "VFX-007", "VFX-008", "VFX-010" }));
        }
    }
}
