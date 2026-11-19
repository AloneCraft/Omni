using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Editor.Diagnostics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>Play 中の通常の比較カメラ描画から、URP の signed UV モーションを読みます。</summary>
    public static class ComparisonMotionVectorCapture
    {
        private const RenderingRegressionAuxiliaryBufferKind Buffer = RenderingRegressionAuxiliaryBufferKind.MotionVectors;

        [Serializable]
        private sealed class Sample
        {
            public string Column, Phase;
            public int PreviousFrame, Frame;
            public double ExpectedX, ObservedX, ObservedY;
            public string ColorRgb;
            public bool TargetPresent;
        }

        [Serializable]
        private sealed class Report
        {
            public string Outcome, Detail, Pipeline, DepthFormat;
            public string StandardShader, LogarithmicShader;
            public Sample[] Samples;
        }

        private sealed class CameraProbe
        {
            internal Camera Camera;
            internal string Column;
            internal float PreviousX;
            internal float PreviousDeltaX;
            internal int PreviousFrame = -1;
            internal uint Generation;
            internal Sample Candidate;
            internal readonly HashSet<string> Observed = new();
        }

        public static IEnumerator Run(Action<string, OmniObservationOutcome> done)
        {
            var presentation = OmniComparisonSceneLoader.GetPresentation(SceneManager.GetActiveScene());
            if (!Application.isPlaying || presentation == null ||
                !presentation.Sample.TryGetComponent<OmniComparisonMotion>(out _))
                throw new InvalidOperationException("Axes_Motion を Play してから GPU モーションを測ってください。");
            var depthFormat = (DepthFormat)DistanceComparisonPresentation.DepthFormat;
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                $"{RenderingRegressionSceneBuilder.Generated}/AxisTests/AxisDepthURP_{depthFormat}.asset");
            if (pipeline == null || !SystemInfo.supportsAsyncGPUReadback)
                throw new InvalidOperationException("モーションの読み戻しに必要な比較 Renderer がありません。");
            var standard = presentation.StandardCamera;
            var logarithmic = presentation.LogarithmicCamera;
            var standardTarget = presentation.Sample.StandardRoot.Find("Comparison Target").GetComponent<Renderer>();
            var logarithmicTarget = presentation.Sample.LogarithmicRoot.Find("Comparison Target").GetComponent<Renderer>();
            CameraProbe[] probes =
            {
                new CameraProbe { Camera = standard, Column = "standard" },
                new CameraProbe { Camera = logarithmic, Column = "logarithmic" }
            };
            Renderer[] targets = { standardTarget, logarithmicTarget };
            Material[] originals = targets.Select(renderer => renderer.sharedMaterial).ToArray();
            if (originals.Any(material => material == null || material.FindPass("MotionVectors") < 0))
                throw new InvalidOperationException("比較に使うシェーダーに MotionVectors パスがありません。");
            var temporary = new Material[targets.Length];
            RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
            int previousAntialiasing = QualitySettings.antiAliasing;
            int width = standard.targetTexture.width, height = standard.targetTexture.height;
            string depth = standard.targetTexture.depthStencilFormat.ToString();
            double focal = height / (2 * Math.Tan(standard.fieldOfView * Math.PI / 360));
            var pending = new List<(Sample Sample, AsyncGPUReadbackRequest Motion, AsyncGPUReadbackRequest Color)>();
            int expectedSampleCount = probes.Length * 5;
            var samples = new List<Sample>(expectedSampleCount);
            string problem = null;

            CameraProbe Find(Camera camera) => camera == standard ? probes[0] : camera == logarithmic ? probes[1] : null;
            void Begin(ScriptableRenderContext _, Camera camera)
            {
                CameraProbe probe = Find(camera);
                if (probe == null || probe.Generation != 0) return;
                probe.Generation = RenderingRegressionAuxiliaryBufferFeature.RequestCapture(camera, width, height, Buffer);
                int frame = Time.frameCount;
                if (probe.PreviousFrame == frame) return;
                float x = standardTarget.transform.localPosition.x;
                if (probe.PreviousFrame >= 0 && frame == probe.PreviousFrame + 1)
                {
                    float delta = x - probe.PreviousX;
                    string phase = delta > 0 ? "outward" : delta < 0 ? "return" :
                        probe.PreviousDeltaX > 0 ? "stopped-after-outward" :
                        probe.PreviousDeltaX < 0 ? "stopped-after-return" : "still";
                    if (!probe.Observed.Contains(phase))
                    {
                        double front = standardTarget.bounds.min.z - standard.transform.position.z;
                        probe.Candidate = new Sample
                        {
                            Column = probe.Column, Phase = phase, PreviousFrame = probe.PreviousFrame, Frame = frame,
                            ExpectedX = delta * focal / front
                        };
                    }
                    probe.PreviousDeltaX = delta;
                }
                else probe.PreviousDeltaX = 0;
                probe.PreviousX = x;
                probe.PreviousFrame = frame;
            }

            void End(ScriptableRenderContext _, Camera camera)
            {
                CameraProbe probe = Find(camera);
                if (probe == null || probe.Generation == 0) return;
                if (probe.Candidate != null)
                {
                    if (RenderingRegressionAuxiliaryBufferFeature.TryGetCapturedTexture(probe.Generation, Buffer,
                        out var texture, out string reason))
                    {
                        probe.Observed.Add(probe.Candidate.Phase);
                        pending.Add((probe.Candidate, AsyncGPUReadback.Request(texture, 0),
                            AsyncGPUReadback.Request(camera.targetTexture, 0, TextureFormat.RGBA32)));
                    }
                    else problem = reason;
                    probe.Candidate = null;
                }
                RenderingRegressionAuxiliaryBufferFeature.CancelCapture(probe.Generation);
                probe.Generation = 0;
            }

            try
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    temporary[i] = new Material(originals[i]) { hideFlags = HideFlags.HideAndDontSave };
                    temporary[i].SetShaderPassEnabled("MotionVectors", true);
                    targets[i].sharedMaterial = temporary[i];
                }
                QualitySettings.renderPipeline = pipeline;
                yield return OmniVerificationEditorRoutine.Frames(3);
                RenderPipelineManager.beginCameraRendering += Begin;
                RenderPipelineManager.endCameraRendering += End;
                double deadline = EditorApplication.timeSinceStartup + 6;
                while (samples.Count < expectedSampleCount && problem == null && EditorApplication.timeSinceStartup < deadline &&
                    Application.isPlaying && standard != null && logarithmic != null)
                {
                    for (int i = pending.Count - 1; i >= 0; i--)
                    {
                        var (sample, request, color) = pending[i];
                        if (!request.done || !color.done) continue;
                        pending.RemoveAt(i);
                        if (request.hasError || color.hasError)
                        {
                            problem = "GPU モーションの読み戻しに失敗しました。";
                            break;
                        }
                        var pixels = request.GetData<Vector4>();
                        var colors = color.GetData<Color32>();
                        if (pixels.Length != width * height || colors.Length != pixels.Length)
                        {
                            problem = "モーションの読み戻し寸法が一致しません。";
                            break;
                        }
                        int center = height / 2 * width + width / 2;
                        Vector4 vector = pixels[center];
                        Color32 centerColor = colors[center];
                        sample.ColorRgb = $"{centerColor.r:X2}{centerColor.g:X2}{centerColor.b:X2}";
                        sample.TargetPresent = centerColor.b >= 48 && centerColor.b > centerColor.r + 20 && centerColor.b > centerColor.g + 20;
                        sample.ObservedX = vector.x * width;
                        sample.ObservedY = vector.y * height;
                        samples.Add(sample);
                    }
                    if (samples.Count < expectedSampleCount && problem == null) yield return OmniVerificationEditorRoutine.Frames(1);
                }
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Begin;
                RenderPipelineManager.endCameraRendering -= End;
                foreach (CameraProbe probe in probes)
                    if (probe.Generation != 0) RenderingRegressionAuxiliaryBufferFeature.CancelCapture(probe.Generation);
                QualitySettings.renderPipeline = previousPipeline;
                QualitySettings.antiAliasing = previousAntialiasing;
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i] != null && targets[i].sharedMaterial == temporary[i]) targets[i].sharedMaterial = originals[i];
                    if (temporary[i] != null) Object.Destroy(temporary[i]);
                }
            }

            bool complete = samples.Count == expectedSampleCount && problem == null && samples.All(sample => sample.TargetPresent);
            bool failed = samples.Any(sample =>
            {
                if (!sample.TargetPresent) return false;
                double tolerance = sample.ExpectedX == 0 ? 0.1 : 1;
                return !double.IsFinite(sample.ObservedX) || !double.IsFinite(sample.ObservedY) ||
                    Math.Abs(sample.ExpectedX - sample.ObservedX) >= tolerance || Math.Abs(sample.ObservedY) >= tolerance;
            });
            var outcome = failed ? OmniObservationOutcome.Failed :
                complete ? OmniObservationOutcome.Passed : OmniObservationOutcome.Unavailable;
            var report = new Report
            {
                Outcome = outcome.ToString(),
                Detail = problem ?? (complete ? "往路・復路・各停止直後・継続静止で中心画素の符号付き変位を比較しました。" :
                    "両カメラで必要な5位相の青い対象の中心を観測しきれませんでした。"),
                Pipeline = pipeline.name, DepthFormat = depth,
                StandardShader = originals[0].shader.name, LogarithmicShader = originals[1].shader.name,
                Samples = samples.OrderBy(sample => sample.Column).ThenBy(sample => sample.Frame).ToArray()
            };
            string directory = Path.GetFullPath(Path.Combine("TestResults", "ComparisonAxes",
                "GpuMotion-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "motion-vectors.json");
            File.WriteAllText(path, JsonUtility.ToJson(report, true));
            done(path, outcome);
        }
    }
}
