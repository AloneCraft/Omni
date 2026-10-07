using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace Omni.Verification.Editor
{
    /// <summary>通常のBuild Settingsを変更せず、検証SceneだけのPlayerを生成します。</summary>
    public static class DepthVerificationPlayerBuilder
    {
        public static string BuildPlayer()
        {
            DepthVerificationSceneBuilder.BuildAll();
            string projectRoot =
                Directory.GetParent(UnityEngine.Application.dataPath)?.FullName ?? string.Empty;
            string runId = "player-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            string runDirectory = Path.Combine(
                projectRoot,
                "TestResults",
                "OmniVerification",
                runId);
            string playerDirectory = Path.Combine(runDirectory, "Player");
            Directory.CreateDirectory(playerDirectory);
            string executable = Path.Combine(playerDirectory, "OmniDepthVerification.exe");
            string[] scenes =
            {
                DepthVerificationSceneBuilder.D01Path,
                DepthVerificationSceneBuilder.D02Path,
                DepthVerificationSceneBuilder.D03Path,
                DepthVerificationSceneBuilder.D04Path,
            };

            Omni.Editor.Build.OmniRadialBuildPreparation.Prepare(scenes);
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = executable,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development,
            });
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "Verification Player build failed: " + report.summary.result +
                    ", errors=" + report.summary.totalErrors);
            }

            File.WriteAllText(
                Path.Combine(runDirectory, "player-build.txt"),
                "result=" + report.summary.result + Environment.NewLine +
                "output=" + executable + Environment.NewLine +
                "sizeBytes=" + report.summary.totalSize + Environment.NewLine +
                "duration=" + report.summary.totalTime + Environment.NewLine +
                "unityVersion=" + UnityEngine.Application.unityVersion + Environment.NewLine +
                "scenes=" + string.Join(";", scenes) + Environment.NewLine);
            return executable;
        }
    }
}