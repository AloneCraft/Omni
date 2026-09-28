using System;
using System.Collections;
using System.IO;
using System.Reflection;
using Omni.Verification;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>Play Modeの通常Camera submissionからDOTS Radial実画像を取得します。</summary>
    public static class DotsRadialSampleGpuCapture
    {
        private static CaptureSession active;

        public static void Begin(bool expectTwoDimensional, Action<bool, string> completed)
        {
            if (completed == null)
            {
                throw new ArgumentNullException(nameof(completed));
            }
            if (active != null)
            {
                throw new InvalidOperationException("A DOTS Radial GPU capture is already running.");
            }

            active = new CaptureSession(expectTwoDimensional, completed);
            try
            {
                active.Start();
            }
            catch (Exception exception)
            {
                active.Finish(false, exception.ToString());
            }
        }

        private sealed class CaptureSession
        {
            private const int Width = 960;
            private const int Height = 540;
            private const int SettleFrames = 20;
            private const double TimeoutSeconds = 45d;

            private readonly bool expectTwoDimensional;
            private readonly Action<bool, string> completed;
            private IEnumerator captureRoutine;
            private RenderingRegressionCaptureService.Capture capture;
            private bool hasCapture;
            private bool finished;
            private int startFrame;
            private double deadline;
            private string outputDirectory;
            private string imagePath;
            private string gameViewImagePath;
            private Camera camera;
            private DotsRadialBootstrap threeDimensional;
            private DotsRadial2DBootstrap twoDimensional;

            internal CaptureSession(
                bool expectTwoDimensional,
                Action<bool, string> completed)
            {
                this.expectTwoDimensional = expectTwoDimensional;
                this.completed = completed;
            }

            internal void Start()
            {
                if (!EditorApplication.isPlaying || EditorApplication.isPaused ||
                    EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    throw new InvalidOperationException(
                        "DOTS Radial GPU capture requires stable, unpaused Play Mode.");
                }

                Scene scene = SceneManager.GetActiveScene();
                string expectedPath = expectTwoDimensional
                    ? DotsRadialSampleBuilder.TwoDimensionalScenePath
                    : DotsRadialSampleBuilder.ThreeDimensionalScenePath;
                if (!scene.IsValid() || !scene.isLoaded ||
                    !string.Equals(scene.path, expectedPath, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "The active Play Mode scene is not the requested DOTS Radial sample.");
                }

                camera = Camera.main;
                if (camera == null || !camera.isActiveAndEnabled || camera.targetTexture != null)
                {
                    throw new InvalidOperationException(
                        "The enabled sample MainCamera without an explicit targetTexture is required.");
                }

                threeDimensional = UnityEngine.Object.FindAnyObjectByType<DotsRadialBootstrap>();
                twoDimensional = UnityEngine.Object.FindAnyObjectByType<DotsRadial2DBootstrap>();
                ValidateRuntimeState();

                string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
                outputDirectory = Path.GetFullPath(Path.Combine(
                    "TestResults", "DotsRadial", stamp +
                    (expectTwoDimensional ? "-2d" : "-3d")));
                Directory.CreateDirectory(outputDirectory);
                imagePath = Path.Combine(outputDirectory, "color.png");
                startFrame = Time.frameCount;
                deadline = EditorApplication.timeSinceStartup + TimeoutSeconds;
                EditorApplication.update += Update;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                AssemblyReloadEvents.beforeAssemblyReload += BeforeAssemblyReload;
                EditorApplication.quitting += BeforeQuit;
                EditorApplication.QueuePlayerLoopUpdate();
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
                        Finish(false, "DOTS Radial GPU capture timed out.");
                        return;
                    }

                    if (captureRoutine == null)
                    {
                        if (Time.frameCount < startFrame + SettleFrames)
                        {
                            EditorApplication.QueuePlayerLoopUpdate();
                            return;
                        }

                        ValidateRuntimeState();
                        // Capture the composited Game View before the camera target is
                        // temporarily redirected. Reading it immediately after restore
                        // can observe a partial UI Toolkit repaint.
                        gameViewImagePath = CaptureGameView(outputDirectory);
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
                    if (!hasCapture)
                    {
                        Finish(false, "GPU capture routine completed without a result.");
                        return;
                    }
                    if (!capture.Succeeded || capture.RenderedSampleCount <= 0 ||
                        !File.Exists(capture.ImagePath))
                    {
                        Finish(false,
                            "GPU image did not prove sample geometry: " + capture.Reason +
                            ", renderedSamples=" + capture.RenderedSampleCount + ".");
                        return;
                    }

                    ValidateRuntimeState();
                    Finish(true,
                        "DOTS Radial GPU capture passed: image=" + capture.ImagePath +
                        ", gameView=" + gameViewImagePath +
                        ", renderedSamples=" + capture.RenderedSampleCount +
                        ", entities=" + EntityCount +
                        ", shaderEntities=" + ShaderEntityCount + ".");
                }
                catch (Exception exception)
                {
                    Finish(false, exception.ToString());
                }
            }

            private int EntityCount => expectTwoDimensional
                ? twoDimensional != null ? twoDimensional.EntityCount : 0
                : threeDimensional != null ? threeDimensional.EntityCount : 0;

            private int ShaderEntityCount => expectTwoDimensional
                ? twoDimensional != null ? twoDimensional.EntityCount : 0
                : threeDimensional != null ? threeDimensional.ShaderEntityCount : 0;

            private string LastError => expectTwoDimensional
                ? twoDimensional != null ? twoDimensional.LastError : "2D bootstrap is missing."
                : threeDimensional != null ? threeDimensional.LastError : "3D bootstrap is missing.";

            private void ValidateRuntimeState()
            {
                if (expectTwoDimensional)
                {
                    if (twoDimensional == null || threeDimensional != null ||
                        twoDimensional.EntityCount != 5 ||
                        !string.IsNullOrEmpty(twoDimensional.LastError))
                    {
                        throw new InvalidOperationException(
                            "Renderer2D sample is not ready: entities=" + EntityCount +
                            ", reason=" + LastError);
                    }
                    return;
                }

                if (threeDimensional == null || twoDimensional != null ||
                    threeDimensional.EntityCount < 21 ||
                    threeDimensional.ShaderEntityCount != 17 ||
                    threeDimensional.EntitiesGraphicsShaderEntityCount != 6 ||
                    threeDimensional.ExplicitShaderEntityCount != 11 ||
                    threeDimensional.LoadEntityCount != 0 ||
                    !string.IsNullOrEmpty(threeDimensional.LastError))
                {
                    throw new InvalidOperationException(
                        "Entities Graphics sample is not ready: entities=" + EntityCount +
                        ", shaders=" + ShaderEntityCount +
                        ", reason=" + LastError);
                }
            }

            private void BeforeAssemblyReload()
            {
                Finish(false, "Assembly reload interrupted DOTS Radial GPU capture.");
            }

            private void BeforeQuit()
            {
                Finish(false, "Editor quit interrupted DOTS Radial GPU capture.");
            }

            private void OnPlayModeChanged(PlayModeStateChange state)
            {
                if (state != PlayModeStateChange.EnteredPlayMode)
                {
                    Finish(false, "Play Mode transition interrupted DOTS Radial GPU capture: " + state);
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
                EditorApplication.quitting -= BeforeQuit;
                if (captureRoutine is IDisposable disposable)
                {
                    disposable.Dispose();
                }
                captureRoutine = null;

                var report = new CaptureReport
                {
                    scene = SceneManager.GetActiveScene().path,
                    imagePath = capture.ImagePath ?? imagePath ?? string.Empty,
                    gameViewImagePath = gameViewImagePath ?? string.Empty,
                    captureSucceeded = capture.Succeeded,
                    renderedSampleCount = capture.RenderedSampleCount,
                    entityCount = EntityCount,
                    shaderEntityCount = ShaderEntityCount,
                    entitiesGraphicsShaderCount = threeDimensional != null
                        ? threeDimensional.EntitiesGraphicsShaderEntityCount
                        : 0,
                    explicitShaderCount = threeDimensional != null
                        ? threeDimensional.ExplicitShaderEntityCount
                        : 0,
                    lastError = LastError ?? string.Empty,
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

            private static string CaptureGameView(string directory)
            {
                Type gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
                if (gameViewType == null)
                {
                    return string.Empty;
                }

                RenderTexture source = null;
                foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
                {
                    if (window == null || window.GetType() != gameViewType)
                    {
                        continue;
                    }

                    source = FindLargestRenderTexture(window);
                    if (source != null)
                    {
                        break;
                    }
                }

                if (source == null)
                {
                    return string.Empty;
                }

                string path = Path.Combine(directory, "game-view.png");
                RenderTexture previous = RenderTexture.active;
                var image = new Texture2D(
                    source.width, source.height, TextureFormat.RGBA32, false);
                try
                {
                    RenderTexture.active = source;
                    image.ReadPixels(new Rect(0f, 0f, source.width, source.height), 0, 0);
                    if (SystemInfo.graphicsUVStartsAtTop)
                    {
                        Color32[] pixels = image.GetPixels32();
                        int width = source.width;
                        for (int y = 0; y < source.height / 2; y++)
                        {
                            for (int x = 0; x < width; x++)
                            {
                                int top = y * width + x;
                                int bottom = (source.height - 1 - y) * width + x;
                                (pixels[top], pixels[bottom]) =
                                    (pixels[bottom], pixels[top]);
                            }
                        }

                        image.SetPixels32(pixels);
                    }

                    image.Apply(false, false);
                    File.WriteAllBytes(path, image.EncodeToPNG());
                    return path;
                }
                finally
                {
                    RenderTexture.active = previous;
                    UnityEngine.Object.DestroyImmediate(image);
                }
            }

            private static RenderTexture FindLargestRenderTexture(EditorWindow window)
            {
                RenderTexture result = null;
                long largestArea = 0;
                for (Type type = window.GetType(); type != null; type = type.BaseType)
                {
                    foreach (FieldInfo field in type.GetFields(
                                 BindingFlags.Instance |
                                 BindingFlags.NonPublic |
                                 BindingFlags.Public |
                                 BindingFlags.DeclaredOnly))
                    {
                        if (field.GetValue(window) is not RenderTexture texture ||
                            !texture.IsCreated())
                        {
                            continue;
                        }

                        long area = (long)texture.width * texture.height;
                        if (area > largestArea)
                        {
                            largestArea = area;
                            result = texture;
                        }
                    }
                }

                return result;
            }
        }

        [Serializable]
        private sealed class CaptureReport
        {
            public string scene;
            public string imagePath;
            public string gameViewImagePath;
            public bool captureSucceeded;
            public int renderedSampleCount;
            public int entityCount;
            public int shaderEntityCount;
            public int entitiesGraphicsShaderCount;
            public int explicitShaderCount;
            public string lastError;
            public bool succeeded;
            public string reason;
        }
    }
}
