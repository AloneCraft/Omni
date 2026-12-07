using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Omni.Editor.Diagnostics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>同じ静止サンプルで、各比較カメラの明示描画を GPU タイムスタンプで測ります。</summary>
    public static class ComparisonGpuTiming
    {
        private const int RecorderDelay = 3;
        private const int WarmupFrames = 12;
        private const int MeasuredFrames = 48;

        [Serializable]
        private sealed class Frame
        {
            public int SubmittedFrame, ReadFrame;
            public string Column;
            public double CpuMilliseconds, GpuMilliseconds;
            public int StandardBlocks, LogarithmicBlocks;
            public bool Matched;
        }

        [Serializable]
        private sealed class Distribution
        {
            public int Count;
            public double MedianMilliseconds, P95Milliseconds;
        }

        [Serializable]
        private sealed class Report
        {
            public string Outcome, Detail, Scene, Unity, Device, GraphicsApi, DepthFormat, Pipeline;
            public bool SupportsGpuRecorder;
            public int Width, Height, StandardForeground, LogarithmicForeground, StandardChangedPixels, LogarithmicChangedPixels;
            public int DiscardedFrames;
            public int StandardLogarithmicDifferencePixels;
            public double CpuReferenceTraceMilliseconds;
            public Distribution StandardGpu, LogarithmicGpu, StandardCpu, LogarithmicCpu;
            public Frame[] Frames;
        }

        public static IEnumerator Run(Action<string, OmniObservationOutcome> done)
        {
            Scene scene = SceneManager.GetActiveScene();
            var presentation = OmniComparisonSceneLoader.GetPresentation(scene);
            if (!Application.isPlaying || presentation == null ||
                presentation.Sample.TryGetComponent<OmniComparisonMotion>(out _))
                throw new InvalidOperationException("GPU 計測には、静止した3カメ比較シーンの Play Mode が必要です。");

            string directory = Path.GetFullPath(Path.Combine("TestResults", "ComparisonAxes",
                "GpuTiming-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
            Directory.CreateDirectory(directory);
            var baseline = ComparisonCapture.Take(presentation, directory);
            Camera[] cameras = { presentation.StandardCamera, presentation.LogarithmicCamera };
            string[] columns = { "standard", "logarithmic" };
            var report = new Report
            {
                Outcome = "Unavailable", Scene = scene.path, Unity = Application.unityVersion,
                Device = SystemInfo.graphicsDeviceName, GraphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                DepthFormat = baseline.DepthFormat.ToString(), SupportsGpuRecorder = SystemInfo.supportsGpuRecorder,
                Pipeline = GraphicsSettings.currentRenderPipeline?.name,
                Width = baseline.Width, Height = baseline.Height,
                StandardLogarithmicDifferencePixels = Difference(baseline.Standard, baseline.Logarithmic),
                CpuReferenceTraceMilliseconds = baseline.CpuTraceMilliseconds,
                StandardForeground = CountForeground(baseline.Standard, baseline.Background),
                LogarithmicForeground = CountForeground(baseline.Logarithmic, baseline.Background)
            };
            if (!report.SupportsGpuRecorder)
            {
                report.Detail = "この GPU と API は Unity の GPU Recorder に対応していません。";
                Save(report, directory, done);
                yield break;
            }
            if (report.StandardForeground == 0 || report.LogarithmicForeground == 0)
            {
                report.Detail = "比較する両列の前景を確認できませんでした。";
                Save(report, directory, done);
                yield break;
            }

            var requests = cameras.Select(camera => new RenderPipeline.StandardRequest { destination = camera.targetTexture }).ToArray();
            for (int i = 0; i < cameras.Length; i++)
            {
                if (!RenderPipeline.SupportsRenderRequest(cameras[i], requests[i]))
                {
                    report.Detail = "比較カメラの明示描画を利用できません。";
                    Save(report, directory, done);
                    yield break;
                }
            }

            var samplers = columns.Select(column => CustomSampler.Create("Omni.Comparison.Gpu." + column, true)).ToArray();
            var recorders = samplers.Select(sampler => sampler.GetRecorder()).ToArray();
            bool[] previousEnabled = cameras.Select(camera => camera.enabled).ToArray();
            bool[] previousRecording = recorders.Select(recorder => recorder.enabled).ToArray();
            var submissions = new Dictionary<int, Frame>();
            var readFrames = new List<Frame>();
            bool verifiedDrawing = false;
            // 休止フレームと順序反転を入れ、遅延したサンプルが別の列に混ざった場合は除外する。
            int[] order = { 0, 1, -1, 1, 0, -1 };
            using var commands = new CommandBuffer { name = "Omni comparison GPU timing" };
            try
            {
                for (int i = 0; i < cameras.Length; i++)
                {
                    cameras[i].enabled = false;
                    recorders[i].enabled = true;
                }
                int lastFrame = -1;
                int steps = WarmupFrames + MeasuredFrames + RecorderDelay;
                double deadline = EditorApplication.timeSinceStartup + 12;
                for (int step = 0; step < steps && EditorApplication.timeSinceStartup < deadline; step++)
                {
                    if (!Application.isPlaying || SceneManager.GetActiveScene() != scene) break;
                    while (lastFrame == Time.frameCount && EditorApplication.timeSinceStartup < deadline && Application.isPlaying)
                        yield return OmniVerificationEditorRoutine.Frames(1);
                    if (!Application.isPlaying || EditorApplication.timeSinceStartup >= deadline ||
                        SceneManager.GetActiveScene() != scene) break;
                    lastFrame = Time.frameCount;

                    if (submissions.TryGetValue(lastFrame - RecorderDelay, out Frame previous))
                    {
                        previous.ReadFrame = lastFrame;
                        previous.StandardBlocks = recorders[0].gpuSampleBlockCount;
                        previous.LogarithmicBlocks = recorders[1].gpuSampleBlockCount;
                        previous.Matched = previous.StandardBlocks == (previous.Column == columns[0] ? 1 : 0) &&
                            previous.LogarithmicBlocks == (previous.Column == columns[1] ? 1 : 0);
                        int readIndex = Array.IndexOf(columns, previous.Column);
                        if (previous.Matched && readIndex >= 0)
                        {
                            previous.GpuMilliseconds = recorders[readIndex].gpuElapsedNanoseconds / 1e6;
                            previous.Matched = previous.GpuMilliseconds > 0;
                        }
                        readFrames.Add(previous);
                    }

                    if (step >= WarmupFrames + MeasuredFrames) continue;
                    int index = order[step % order.Length];
                    var frame = new Frame { SubmittedFrame = lastFrame, Column = index >= 0 ? columns[index] : "idle" };
                    if (index >= 0)
                    {
                        commands.Clear();
                        commands.BeginSample(samplers[index]);
                        Graphics.ExecuteCommandBuffer(commands);
                        var stopwatch = Stopwatch.StartNew();
                        try { RenderPipeline.SubmitRenderRequest(cameras[index], requests[index]); }
                        finally
                        {
                            frame.CpuMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
                            commands.Clear();
                            commands.EndSample(samplers[index]);
                            Graphics.ExecuteCommandBuffer(commands);
                        }
                        GL.Flush();
                    }
                    if (step >= WarmupFrames) submissions.Add(lastFrame, frame);
                }

                if (Application.isPlaying && SceneManager.GetActiveScene() == scene)
                {
                    report.StandardChangedPixels = Difference(baseline.Standard, ComparisonCapture.Read(cameras[0].targetTexture, out _));
                    report.LogarithmicChangedPixels = Difference(baseline.Logarithmic, ComparisonCapture.Read(cameras[1].targetTexture, out _));
                    verifiedDrawing = true;
                }
            }
            finally
            {
                for (int i = 0; i < cameras.Length; i++)
                {
                    recorders[i].enabled = previousRecording[i];
                    if (cameras[i] != null) cameras[i].enabled = previousEnabled[i];
                }
            }

            report.Frames = readFrames.ToArray();
            report.DiscardedFrames = MeasuredFrames - readFrames.Count(frame => frame.Matched);
            var accepted = readFrames.Where(frame => frame.Matched).ToArray();
            report.StandardGpu = Summarize(accepted.Where(frame => frame.Column == columns[0]), frame => frame.GpuMilliseconds);
            report.LogarithmicGpu = Summarize(accepted.Where(frame => frame.Column == columns[1]), frame => frame.GpuMilliseconds);
            report.StandardCpu = Summarize(submissions.Values.Where(frame => frame.Column == columns[0]), frame => frame.CpuMilliseconds);
            report.LogarithmicCpu = Summarize(submissions.Values.Where(frame => frame.Column == columns[1]), frame => frame.CpuMilliseconds);
            if (!verifiedDrawing || report.StandardChangedPixels != 0 || report.LogarithmicChangedPixels != 0)
            {
                report.Detail = "計測用の明示描画と比較列が同じ画像であることを確認できませんでした。";
            }
            else if (report.StandardGpu.Count < 8 || report.LogarithmicGpu.Count < 8 ||
                !accepted.Any(frame => frame.Column == "idle"))
            {
                report.Detail = "列ごとの GPU サンプルと休止フレームを照合できませんでした。";
            }
            else
            {
                report.Outcome = "Passed";
                report.Detail = "通常の比較列と同じ画像を確認し、各カメラの GPU 時間を計測しました。";
            }
            Save(report, directory, done);
        }

        private static Distribution Summarize(IEnumerable<Frame> frames, Func<Frame, double> duration)
        {
            double[] values = frames.Select(duration).OrderBy(value => value).ToArray();
            if (values.Length == 0) return new Distribution();
            return new Distribution
            {
                Count = values.Length,
                MedianMilliseconds = (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2,
                P95Milliseconds = values[(int)Math.Ceiling(values.Length * 0.95) - 1]
            };
        }

        private static int CountForeground(Color32[] pixels, Color32 background) => pixels.Count(color =>
            Math.Abs(color.r - background.r) + Math.Abs(color.g - background.g) + Math.Abs(color.b - background.b) > 30);

        private static int Difference(Color32[] first, Color32[] second) => first.Zip(second, (a, b) => !a.Equals(b)).Count(changed => changed);

        private static void Save(Report report, string directory, Action<string, OmniObservationOutcome> done)
        {
            string path = Path.Combine(directory, "gpu-timing.json");
            File.WriteAllText(path, JsonUtility.ToJson(report, true));
            done(path, report.Outcome == "Passed" ? OmniObservationOutcome.Passed : OmniObservationOutcome.Unavailable);
        }
    }
}
