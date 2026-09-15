using System;
using System.Collections.Generic;
using System.IO;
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
        public string graphicsApi;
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
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                operatingSystem = SystemInfo.operatingSystem,
                platform = Application.platform.ToString(),
                packageVersions = "URP 17.5.0; VFX Graph 17.5.0; Entities 6.5.0 (Unity 6000.5 built-in resolution)",
                gitRevision = string.Empty,
                gitStateAvailable = false,
                workingTreeDirty = false,
            };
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
        public int renderedSampleCount;
        public string imagePath;
        public string differenceImagePath;

        /// <summary>Passed だけを成功として数え、未実行・非対応を合格へ集約しません。</summary>
        public bool IsPass => status == RenderingRegressionStatus.Passed;
    }

    /// <summary>JSON 正本として保存する一回の統合回帰 Run です。</summary>
    [Serializable]
    public sealed class RenderingRegressionRun
    {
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

    /// <summary>Run ID、JSON、画像を同じディレクトリへ束ねる recorder です。</summary>
    public static class RenderingRegressionResultRecorder
    {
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
            File.WriteAllText(path, JsonUtility.ToJson(run, true));
            return path;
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
