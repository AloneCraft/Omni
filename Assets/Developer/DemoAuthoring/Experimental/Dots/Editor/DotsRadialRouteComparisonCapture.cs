using System;
using System.Collections;
using System.IO;
using Omni.Verification;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>
    /// 経路比較Sceneで、指定した経路（GameObject／DOTS）とRadialの有無に切り替え、
    /// 比較CameraのGPU画像をPlay Modeの通常Camera submissionから取得します。
    /// </summary>
    public static class DotsRadialRouteComparisonCapture
    {
        private const int Width = 960;
        private const int Height = 540;
        private const int SettleFrames = 30;
        private const double TimeoutSeconds = 45d;

        private static Session active;

        /// <summary>
        /// <paramref name="arguments"/>は「gameobject|dots:radial|standard」です。
        /// </summary>
        public static void Begin(string arguments, Action<bool, string> completed)
        {
            if (completed == null)
            {
                throw new ArgumentNullException(nameof(completed));
            }
            if (active != null)
            {
                throw new InvalidOperationException(
                    "A DOTS Radial route comparison capture is already running.");
            }

            active = new Session(completed);
            try
            {
                active.Start(arguments);
            }
            catch (Exception exception)
            {
                active.Finish(false, exception.ToString());
            }
        }

        private static void Parse(
            string arguments,
            out DotsRadialComparisonRoute route,
            out bool radialEnabled)
        {
            string[] parts = (arguments ?? string.Empty).Split(':');
            if (parts.Length != 2)
            {
                throw new ArgumentException(
                    "Route comparison capture requires gameobject|dots:radial|standard.");
            }

            route = parts[0] switch
            {
                "gameobject" => DotsRadialComparisonRoute.GameObject,
                "dots" => DotsRadialComparisonRoute.Dots,
                _ => throw new ArgumentException("Unknown comparison route: " + parts[0]),
            };
            radialEnabled = parts[1] switch
            {
                "radial" => true,
                "standard" => false,
                _ => throw new ArgumentException("Unknown comparison mode: " + parts[1]),
            };
        }

        private sealed class Session
        {
            private readonly Action<bool, string> completed;
            private IEnumerator captureRoutine;
            private RenderingRegressionCaptureService.Capture capture;
            private bool hasCapture;
            private bool finished;
            private int startFrame;
            private double deadline;
            private string outputDirectory = string.Empty;
            private string imagePath = string.Empty;
            private DotsRadialRouteComparison comparison;
            private DotsRadialComparisonRoute route;
            private bool radialEnabled;
            private Camera camera;

            internal Session(Action<bool, string> completed)
            {
                this.completed = completed;
            }

            internal void Start(string arguments)
            {
                Parse(arguments, out route, out radialEnabled);
                // 対数の列はRadial版のMaterialで撮ります。標準で保存したサンプルは先に変換します。
                if (radialEnabled &&
                    DotsRadialSampleState.GetState() != DotsRadialSampleShaderState.Radial)
                {
                    throw new InvalidOperationException(
                        "Convert the DOTS Radial sample to Radial before the radial capture " +
                        "(Omni Manager: logarithmic rendering). State: " + DotsRadialSampleState.GetState());
                }

                if (!EditorApplication.isPlaying || EditorApplication.isPaused ||
                    EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    throw new InvalidOperationException(
                        "Route comparison capture requires stable, unpaused Play Mode.");
                }

                Scene scene = SceneManager.GetActiveScene();
                if (!scene.IsValid() || !scene.isLoaded ||
                    !string.Equals(
                        scene.path,
                        DotsRadialSampleBuilder.ComparisonScenePath,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "The active Play Mode scene is not the DOTS Radial route comparison scene.");
                }

                comparison = UnityEngine.Object.FindAnyObjectByType<DotsRadialRouteComparison>();
                camera = comparison != null ? comparison.ComparisonCamera : null;
                if (camera == null || !camera.isActiveAndEnabled || camera.targetTexture != null)
                {
                    throw new InvalidOperationException(
                        "The enabled comparison Camera without an explicit targetTexture is required.");
                }

                comparison.Apply(route, radialEnabled);
                string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
                outputDirectory = Path.GetFullPath(Path.Combine(
                    "TestResults", "DotsRadial",
                    stamp + "-cmp-" + (route == DotsRadialComparisonRoute.Dots
                        ? "dots"
                        : "gameobject") + "-" + (radialEnabled ? "radial" : "standard")));
                Directory.CreateDirectory(outputDirectory);
                imagePath = Path.Combine(outputDirectory, "color.png");
                startFrame = Time.frameCount;
                deadline = EditorApplication.timeSinceStartup + TimeoutSeconds;
                EditorApplication.update += Update;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                AssemblyReloadEvents.beforeAssemblyReload += BeforeAssemblyReload;
                EditorApplication.QueuePlayerLoopUpdate();
            }

            private int EnabledRendererCount
            {
                get
                {
                    if (comparison == null || comparison.GameObjectRoute == null)
                    {
                        return 0;
                    }

                    int count = 0;
                    foreach (MeshRenderer renderer in comparison.GameObjectRoute
                                 .GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                        {
                            count++;
                        }
                    }

                    return count;
                }
            }

            private int EntityCount => comparison != null && comparison.DotsRoute != null &&
                                       comparison.DotsRoute.isActiveAndEnabled
                ? comparison.DotsRoute.EntityCount
                : 0;

            private void ValidateRouteState()
            {
                int expected = DotsRadialSampleBuilder.ComparisonCatalogIndices.Length;
                bool dots = route == DotsRadialComparisonRoute.Dots;
                if (dots && (EntityCount != expected || EnabledRendererCount != 0 ||
                             !string.IsNullOrEmpty(comparison.DotsRoute.LastError)))
                {
                    throw new InvalidOperationException(
                        "DOTS comparison route is not ready: entities=" + EntityCount +
                        ", enabledRenderers=" + EnabledRendererCount +
                        ", reason=" + comparison.DotsRoute.LastError);
                }

                if (!dots && (EnabledRendererCount != expected || EntityCount != 0))
                {
                    throw new InvalidOperationException(
                        "GameObject comparison route is not ready: enabledRenderers=" +
                        EnabledRendererCount + ", entities=" + EntityCount + ".");
                }
            }

            private void Update()
            {
                if (finished)
                {
                    return;
                }

                try
                {
                    if (EditorApplication.timeSinceStartup > deadline)
                    {
                        Finish(false, "DOTS Radial route comparison capture timed out.");
                        return;
                    }

                    if (captureRoutine == null)
                    {
                        if (Time.frameCount < startFrame + SettleFrames)
                        {
                            EditorApplication.QueuePlayerLoopUpdate();
                            return;
                        }

                        ValidateRouteState();
                        captureRoutine = RenderingRegressionCaptureService.CaptureLinearFrame(
                            camera,
                            Width,
                            Height,
                            imagePath,
                            RenderingRegressionAuxiliaryBufferKind.None,
                            result =>
                            {
                                capture = result;
                                hasCapture = true;
                            });
                    }

                    bool hasNext = captureRoutine.MoveNext();
                    EditorApplication.QueuePlayerLoopUpdate();
                    if (hasNext)
                    {
                        return;
                    }

                    captureRoutine = null;
                    if (!hasCapture || !capture.Succeeded || capture.RenderedSampleCount <= 0 ||
                        !File.Exists(capture.ImagePath))
                    {
                        Finish(false,
                            "Route comparison GPU image did not prove geometry: " +
                            capture.Reason + ", renderedSamples=" +
                            capture.RenderedSampleCount + ".");
                        return;
                    }

                    ValidateRouteState();
                    Finish(true,
                        "DOTS Radial route comparison captured: route=" + route +
                        ", radial=" + radialEnabled + ", image=" + capture.ImagePath +
                        ", renderedSamples=" + capture.RenderedSampleCount +
                        ", entities=" + EntityCount +
                        ", enabledRenderers=" + EnabledRendererCount + ".");
                }
                catch (Exception exception)
                {
                    Finish(false, exception.ToString());
                }
            }

            private void BeforeAssemblyReload()
            {
                Finish(false, "Assembly reload interrupted the route comparison capture.");
            }

            private void OnPlayModeChanged(PlayModeStateChange state)
            {
                if (state != PlayModeStateChange.EnteredPlayMode)
                {
                    Finish(false, "Play Mode transition interrupted the route comparison capture: " + state);
                }
            }

            internal void Finish(bool success, string reason)
            {
                if (finished)
                {
                    return;
                }

                finished = true;
                EditorApplication.update -= Update;
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                AssemblyReloadEvents.beforeAssemblyReload -= BeforeAssemblyReload;
                if (captureRoutine is IDisposable disposable)
                {
                    disposable.Dispose();
                }
                captureRoutine = null;

                var report = new CaptureReport
                {
                    scene = SceneManager.GetActiveScene().path,
                    route = route.ToString(),
                    radialEnabled = radialEnabled,
                    imagePath = capture.ImagePath ?? imagePath,
                    renderedSampleCount = capture.RenderedSampleCount,
                    entityCount = EntityCount,
                    enabledRendererCount = EnabledRendererCount,
                    succeeded = success,
                    reason = reason ?? string.Empty,
                };
                string reportPath = string.Empty;
                try
                {
                    if (!string.IsNullOrEmpty(outputDirectory))
                    {
                        reportPath = Path.Combine(outputDirectory, "capture-report.json");
                        File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
                    }
                }
                catch (Exception exception)
                {
                    success = false;
                    reason += " Report write failed: " + exception.Message;
                }

                active = null;
                completed(success,
                    (reason ?? string.Empty) +
                    (string.IsNullOrEmpty(reportPath) ? string.Empty : " report=" + reportPath));
            }
        }

        [Serializable]
        private sealed class CaptureReport
        {
            public string scene;
            public string route;
            public bool radialEnabled;
            public string imagePath;
            public int renderedSampleCount;
            public int entityCount;
            public int enabledRendererCount;
            public bool succeeded;
            public string reason;
        }
    }
}
