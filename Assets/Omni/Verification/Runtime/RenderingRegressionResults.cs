using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification
{
    /// <summary>Run 単位で保存する環境情報です。未確認値は空文字列のまま保持します。</summary>
    [Serializable]
    public sealed class RenderingRegressionEnvironment
    {
        public string runId;
        public string unityVersion;
        public string renderPipeline;
        public string renderPipelineAsset;
        public string graphicsApi;
        public string graphicsDeviceName;
        public string graphicsDeviceVendor;
        public string graphicsDeviceVersion;
        public int graphicsMemorySizeMb;
        public bool webGpuVerified;
        public string generationManifestHash;
        public bool generationManifestAvailable;
        public string operatingSystem;
        public string platform;
        public string packageVersions;
        public string gitRevision;
        public bool gitStateAvailable;
        public bool workingTreeDirty;

        public static RenderingRegressionEnvironment Capture(string runId)
        {
            var environment = new RenderingRegressionEnvironment
            {
                runId = runId,
                unityVersion = Application.unityVersion,
                renderPipeline = GraphicsSettings.currentRenderPipeline == null
                    ? "Built-in"
                    : GraphicsSettings.currentRenderPipeline.GetType().FullName,
                // 検証 Scene は Play 中だけ検証用 URP 資産へ切り替えるため、実際に使った資産を残す。
                renderPipelineAsset = GraphicsSettings.currentRenderPipeline == null
                    ? string.Empty
                    : GraphicsSettings.currentRenderPipeline.name,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                graphicsDeviceName = SystemInfo.graphicsDeviceName,
                graphicsDeviceVendor = SystemInfo.graphicsDeviceVendor,
                graphicsDeviceVersion = SystemInfo.graphicsDeviceVersion,
                graphicsMemorySizeMb = SystemInfo.graphicsMemorySize,
                webGpuVerified = SystemInfo.graphicsDeviceType == GraphicsDeviceType.WebGPU,
                operatingSystem = SystemInfo.operatingSystem,
                platform = Application.platform.ToString(),
                packageVersions = ResolvePackageVersions(),
                gitRevision = string.Empty,
                gitStateAvailable = false,
                workingTreeDirty = false,
            };
            string manifestPath = Path.Combine(
                Application.dataPath,
                "Omni/Verification/Generated/VFX/RadialVfxManifest.json");
            if (File.Exists(manifestPath))
            {
                environment.generationManifestHash =
                    Hash128.Compute(File.ReadAllText(manifestPath)).ToString();
                environment.generationManifestAvailable = true;
            }
#if UNITY_EDITOR
            if (TryRunGit("rev-parse HEAD", out string revision) &&
                TryRunGit("status --porcelain --untracked-files=normal", out string status))
            {
                environment.gitRevision = revision.Trim();
                environment.gitStateAvailable = !string.IsNullOrEmpty(environment.gitRevision);
                environment.workingTreeDirty = !string.IsNullOrWhiteSpace(status);
            }
#endif
            return environment;
        }

        // packageVersions は証跡として結果 JSON に残るため、ハードコードせずパッケージ解決結果から動的に組み立てます。
        // Editor 外（Player）では PackageManager.PackageInfo が使えないため、Application.unityVersion のみを使う既定文字列へ落とします。
        private static string ResolvePackageVersions()
        {
#if UNITY_EDITOR
            string urp = ResolvePackageVersion("com.unity.render-pipelines.universal");
            string vfx = ResolvePackageVersion("com.unity.visualeffectgraph");
            string entities = ResolvePackageVersion("com.unity.entities");
            return $"URP {urp}; VFX Graph {vfx}; Entities {entities} (Unity {Application.unityVersion} built-in resolution)";
#else
            return $"Unity {Application.unityVersion} (package versions unavailable outside Editor)";
#endif
        }

#if UNITY_EDITOR
        private static string ResolvePackageVersion(string packageName)
        {
            UnityEditor.PackageManager.PackageInfo package =
                UnityEditor.PackageManager.PackageInfo.FindForAssetPath($"Packages/{packageName}");
            return package != null ? package.version : "unknown";
        }
#endif

#if UNITY_EDITOR
        private static bool TryRunGit(string arguments, out string output)
        {
            output = string.Empty;
            try
            {
                var startInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = arguments,
                    WorkingDirectory =
                        Path.GetDirectoryName(Application.dataPath) ?? Directory.GetCurrentDirectory(),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                using System.Diagnostics.Process process =
                    System.Diagnostics.Process.Start(startInfo);
                if (process == null)
                {
                    return false;
                }
                // status 出力が pipe buffer を超えても WaitForExit と相互待ちしないよう先に drain します。
                output = process.StandardOutput.ReadToEnd();
                _ = process.StandardError.ReadToEnd();
                if (!process.WaitForExit(3000) || process.ExitCode != 0)
                {
                    output = string.Empty;
                    return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
#endif
    }

    /// <summary>一つの Case/Preset/Execution Path の測定結果です。</summary>
    [Serializable]
    public sealed class RenderingRegressionResult
    {
        public string caseId;
        public string presetId;
        public string fixtureId;
        public string trajectoryId;
        public RenderingRegressionComparison comparison;
        public string comparisonName;
        public string[] applicablePasses;
        public string[] applicableOutputs;
        public RenderingRegressionExecutionPath executionPath;
        public string executionPathName;
        public RenderingRegressionRenderingPath renderingPath;
        public string renderingPathName;
        public string requestedRendererModeName;
        public string configuredRendererModeName;
        public string actualRendererModeName;
        public string rendererDataName;
        public bool rendererModeVerified;
        public string rendererModeReason;
        public RenderingRegressionStatus status = RenderingRegressionStatus.NotRun;
        public string reason;
        public string shaderName;
        public string passName;
        public string outputName;
        public string requestedMask;
        public string effectiveMask;
        public double timeSeconds;
        public uint stepIndex;
        public int seed;
        public float screenErrorPixels;
        public float motionErrorPixels;
        public float normalErrorDegrees;
        public float relativePositionError;
        public float colorAbsoluteError;
        public bool screenMeasurementAvailable;
        public bool motionMeasurementAvailable;
        public bool normalMeasurementAvailable;
        public bool relativePositionMeasurementAvailable;
        public bool colorMeasurementAvailable;
        public float depthCoverageInteriorError;
        public float depthCoverageBoundaryError;
        public float normalCoverageInteriorError;
        public float normalCoverageBoundaryError;
        public bool depthCoverageMeasurementAvailable;
        public bool normalCoverageMeasurementAvailable;
        public float bufferCoverageTolerance;
        public float screenTolerancePixels;
        public float motionTolerancePixels;
        public float normalToleranceDegrees;
        public float relativePositionTolerance;
        public float colorAbsoluteTolerance;
        public string comparisonSource;
        public int configuredInstanceCount;
        public bool instanceConfigurationSucceeded;
        public string instanceConfigurationReason;
        public int renderedSampleCount;
        public int activeVfxEffectCount;
        public int aliveVfxParticleCount;
        public uint vfxSimulationGeneration;
        public uint vfxLastSimulatedStep;
        public string imagePath;
        public string differenceImagePath;
        public string depthBufferImagePath;
        public string normalBufferImagePath;
        public string motionVectorBufferImagePath;
        public bool depthBufferRequested;
        public bool normalBufferRequested;
        public bool motionVectorBufferRequested;
        public bool depthBufferAvailable;
        public bool normalBufferAvailable;
        public bool motionVectorBufferAvailable;
        public int depthBufferSampleCount;
        public int normalBufferSampleCount;
        public int motionVectorBufferSampleCount;
        public string auxiliaryBufferReason;
        public int performanceWarmupFrames;
        public int performanceSampleFrames;
        public float cpuMainThreadMedianMs;
        public float cpuMainThreadP95Ms;
        public bool cpuMainThreadMeasurementAvailable;
        public float gpuMedianMs;
        public float gpuP95Ms;
        public bool gpuMeasurementAvailable;
        public float allocatedMemoryMedianMb;
        public float allocatedMemoryP95Mb;
        public bool allocatedMemoryMeasurementAvailable;

        /// <summary>Passed だけを成功として数え、未実行・非対応を合格へ集約しません。</summary>
        public bool IsPass => status == RenderingRegressionStatus.Passed;
    }

    /// <summary>JSON 正本として保存する一回の統合回帰 Run です。</summary>
    [Serializable]
    public sealed class RenderingRegressionRun
    {
        public const int CurrentSchemaVersion = 6;

        public int schemaVersion = CurrentSchemaVersion;
        public string suiteName;
        public RenderingRegressionEnvironment environment;
        public List<RenderingRegressionResult> results = new();

        public int PassedCount => Count(RenderingRegressionStatus.Passed);
        public int FailedCount => Count(RenderingRegressionStatus.Failed);
        public bool HasIncompleteResults => results.Exists(result =>
            result.status == RenderingRegressionStatus.NotRun ||
            result.status == RenderingRegressionStatus.Unsupported);

        public int Count(RenderingRegressionStatus status) =>
            results.FindAll(result => result.status == status).Count;
    }

    /// <summary>Run ID、JSON、JUnit互換XML、画像を同じディレクトリへ束ねる recorder です。</summary>
    public static class RenderingRegressionResultRecorder
    {
        private static readonly Regex s_NonFiniteJsonNumber = new(
            @"(?<=[:\[,])(?<spacing>\s*)(?:NaN|-?Infinity)(?=\s*[,}\]])",
            RegexOptions.CultureInvariant);

        public static string CreateRunId(DateTime utcNow) =>
            utcNow.ToUniversalTime().ToString("yyyyMMdd-HHmmss-fff") + "Z";

        public static string GetRunDirectory(string runId)
        {
            string root = Application.isEditor
                ? Path.Combine(GetProjectRoot(), "Logs", "OmniRenderingRegression")
                : Path.Combine(Application.persistentDataPath, "OmniRenderingRegression");
            return Path.Combine(root, SanitizeSegment(runId));
        }

        private static string GetProjectRoot()
        {
            string root = Path.GetDirectoryName(Application.dataPath);
            return string.IsNullOrEmpty(root) ? Directory.GetCurrentDirectory() : root;
        }

        public static string Save(RenderingRegressionRun run)
        {
            if (run == null || run.environment == null ||
                string.IsNullOrWhiteSpace(run.environment.runId))
            {
                throw new ArgumentException("Run and non-empty Run ID are required.", nameof(run));
            }

            string directory = GetRunDirectory(run.environment.runId);
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "rendering-regression.json");
            byte[] json = Encoding.UTF8.GetBytes(ToStandardJson(run, true));
            File.WriteAllBytes(path, json);
            RenderingRegressionBrowserEvidence.Publish(Path.GetFileName(path), json);

            string xmlPath = Path.Combine(directory, "rendering-regression.xml");
            byte[] xml = BuildJUnitXml(run);
            File.WriteAllBytes(xmlPath, xml);
            RenderingRegressionBrowserEvidence.Publish(Path.GetFileName(xmlPath), xml);
            return path;
        }

        private static byte[] BuildJUnitXml(RenderingRegressionRun run)
        {
            using var stream = new MemoryStream();
            var settings = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false),
                Indent = true,
                NewLineHandling = NewLineHandling.Entitize,
            };
            using (XmlWriter writer = XmlWriter.Create(stream, settings))
            {
                int skipped = run.Count(RenderingRegressionStatus.Unsupported) +
                              run.Count(RenderingRegressionStatus.NotApplicable) +
                              run.Count(RenderingRegressionStatus.NotRun) +
                              run.Count(RenderingRegressionStatus.ExpectedDiagnosticMismatch);
                writer.WriteStartDocument();
                writer.WriteStartElement("testsuite");
                writer.WriteAttributeString("name", "Omni.RenderingRegression." + run.suiteName);
                writer.WriteAttributeString("tests", run.results.Count.ToString());
                writer.WriteAttributeString("failures", run.FailedCount.ToString());
                writer.WriteAttributeString("skipped", skipped.ToString());
                writer.WriteAttributeString("run-id", run.environment.runId);
                writer.WriteAttributeString("schema-version", run.schemaVersion.ToString());
                foreach (RenderingRegressionResult result in run.results)
                {
                    writer.WriteStartElement("testcase");
                    writer.WriteAttributeString("classname", "Omni.RenderingRegression." +
                        result.executionPathName + "." + result.requestedRendererModeName);
                    writer.WriteAttributeString("name", result.caseId + "/" + result.presetId);
                    writer.WriteAttributeString("time", "0");
                    if (result.status == RenderingRegressionStatus.Failed)
                    {
                        writer.WriteStartElement("failure");
                        writer.WriteAttributeString("message", result.reason ?? string.Empty);
                        writer.WriteString(result.reason ?? string.Empty);
                        writer.WriteEndElement();
                    }
                    else if (result.status != RenderingRegressionStatus.Passed)
                    {
                        writer.WriteStartElement("skipped");
                        writer.WriteAttributeString("message", result.status + ": " +
                            (result.reason ?? string.Empty));
                        writer.WriteEndElement();
                    }
                    writer.WriteStartElement("system-out");
                    writer.WriteString(ToStandardJson(result, false));
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
            return stream.ToArray();
        }

        // JsonUtility writes IEEE NaN/Infinity tokens, which are not valid JSON and
        // make browser evidence impossible to parse. A null value, together with the
        // corresponding *MeasurementAvailable flag, preserves "Unavailable" without
        // presenting an unmeasured value as a zero error.
        private static string ToStandardJson(object value, bool prettyPrint)
        {
            string json = JsonUtility.ToJson(value, prettyPrint);
            return s_NonFiniteJsonNumber.Replace(
                json, match => match.Groups["spacing"].Value + "null");
        }

        private static string SanitizeSegment(string value)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                value = value.Replace(invalid, '_');
            }

            return string.IsNullOrWhiteSpace(value) ? "invalid-run" : value;
        }
    }
}
