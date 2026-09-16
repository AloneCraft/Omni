using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>D01～D04の基準カメラ・側面観察画像と数値レポートを同じRun IDへ保存します。</summary>
    public static class DepthVerificationCapture
    {
        private const int Width = 640;
        private const int Height = 360;
        private const int DebugLayer = 2;

        /// <summary>Inspectorからの単発撮影用ディレクトリを生成します。</summary>
        public static string CreateManualRunDirectory()
        {
            string root = GetResultsRoot();
            string directory = Path.Combine(
                root,
                "manual-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        /// <summary>現在の基準カメラ画像を保存し、背景以外の画素数を返します。</summary>
        public static string CaptureReference(
            DepthVerificationController controller,
            string directory,
            out int targetPixels)
        {
            return CaptureReference(
                controller,
                directory,
                out targetPixels,
                out _);
        }

        private static string CaptureReference(
            DepthVerificationController controller,
            string directory,
            out int targetPixels,
            out ColorCoverage coverage)
        {
            if (controller == null || controller.ReferenceCamera == null)
            {
                throw new InvalidOperationException("Reference camera is not configured.");
            }

            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, controller.SceneId + "-reference.png");
            Color32[] pixels;
            using (new ControllerCaptureVisibilityScope(controller))
            {
                pixels = CaptureCamera(controller.ReferenceCamera, path);
            }
            targetPixels = CountNonBackgroundPixels(
                pixels,
                (Color32)controller.ReferenceCamera.backgroundColor);
            coverage = CountColorCoverage(pixels);
            return path;
        }

        /// <summary>Debug layerだけを側面プリセットから撮影し、形状比較画像を保存します。</summary>
        public static string CaptureObserver(
            DepthVerificationController controller,
            string directory)
        {
            if (controller == null || controller.ReferenceCamera == null)
            {
                throw new InvalidOperationException("Reference camera is not configured.");
            }

            Directory.CreateDirectory(directory);
            var owner = new GameObject("OmniVerification Observer Capture");
            try
            {
                using var visibility = new ControllerCaptureVisibilityScope(controller);
                Camera camera = owner.AddComponent<Camera>();
                camera.CopyFrom(controller.ReferenceCamera);
                camera.cullingMask = 1 << DebugLayer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.015f, 0.02f, 0.035f, 1f);
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 1.0e7f;
                Transform preset = controller.GetViewPreset(DepthVerificationViewPreset.Side);
                if (preset != null)
                {
                    owner.transform.SetPositionAndRotation(preset.position, preset.rotation);
                }
                string path = Path.Combine(directory, controller.SceneId + "-observer.png");
                CaptureCamera(camera, path);
                return path;
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// D01～D03の4段階と、D04の現行方式R/S×分割数行列を撮影します。
        /// </summary>
        public static string CaptureAll()
        {
            // 開いている未保存Sceneは閉じず、下で一時的に描画対象から外します。
            DepthVerificationSceneBuilder.BuildAll();
            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            string runDirectory = Path.Combine(GetResultsRoot(), runId);
            Directory.CreateDirectory(runDirectory);
            var results = new List<DepthVerificationSceneResult>();
            Scene originalScene = SceneManager.GetActiveScene();
            List<LoadedSceneState> loadedSceneStates = SuspendLoadedScenes();
            Scene openedVerificationScene = default;
            try
            {
                string[] ordinaryScenes =
                {
                    DepthVerificationSceneBuilder.D01Path,
                    DepthVerificationSceneBuilder.D02Path,
                    DepthVerificationSceneBuilder.D03Path,
                };
                foreach (string scenePath in ordinaryScenes)
                {
                    CloseVerificationScene(ref openedVerificationScene);
                    DepthVerificationController controller =
                        OpenController(scenePath, out openedVerificationScene);
                    foreach (DepthVerificationStage stage in
                             Enum.GetValues(typeof(DepthVerificationStage)))
                    {
                        controller.SetConfiguration(
                            stage,
                            DepthVerificationCurveCondition.RadialR047AutoScale,
                            1,
                            false);
                        CaptureCase(controller, scenePath, runDirectory, results, string.Empty);
                    }
                }

                CloseVerificationScene(ref openedVerificationScene);
                DepthVerificationController d04 = OpenController(
                    DepthVerificationSceneBuilder.D04Path,
                    out openedVerificationScene);
                foreach (DepthVerificationCurveCondition condition in
                         Enum.GetValues(typeof(DepthVerificationCurveCondition)))
                foreach (int subdivisions in new[] { 1, 8, 32, 128 })
                {
                    d04.SetConfiguration(
                        DepthVerificationStage.PositiveRadialScaleCurrent,
                        condition,
                        subdivisions,
                        false);
                    CaptureCase(
                        d04,
                        DepthVerificationSceneBuilder.D04Path,
                        runDirectory,
                        results,
                        "D04 is evidence-only; each subdivision result records current product behavior.");
                }
            }
            finally
            {
                CloseVerificationScene(ref openedVerificationScene);
                RestoreLoadedScenes(loadedSceneStates);
                if (originalScene.IsValid() && originalScene.isLoaded)
                {
                    SceneManager.SetActiveScene(originalScene);
                }
            }

            var report = new DepthVerificationReport
            {
                runId = runId,
                generatedUtc = DateTime.UtcNow.ToString("O"),
                unityVersion = Application.unityVersion,
                graphicsDevice = SystemInfo.graphicsDeviceType.ToString(),
                gitRevision = TryGetGitRevision(),
                scenes = results.ToArray(),
            };
            string reportPath = Path.Combine(runDirectory, "report.json");
            File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
            File.WriteAllText(
                Path.Combine(runDirectory, "summary.log"),
                BuildSummary(report));
            string latestTestXml = Path.Combine(GetResultsRoot(), "TestResults.xml");
            if (File.Exists(latestTestXml))
            {
                File.Copy(
                    latestTestXml,
                    Path.Combine(runDirectory, "TestResults.xml"),
                    true);
            }
            File.WriteAllText(
                Path.Combine(runDirectory, "execution.txt"),
                BuildExecutionInfo(report, File.Exists(latestTestXml)));
            return reportPath;
        }

        private static void CaptureCase(
            DepthVerificationController controller,
            string scenePath,
            string runDirectory,
            ICollection<DepthVerificationSceneResult> results,
            string note)
        {
            string caseName = controller.SceneId + "-" + controller.Stage + "-" +
                              controller.CurveCondition + "-grid" + controller.Subdivisions;
            string caseDirectory = Path.Combine(runDirectory, caseName);
            Directory.CreateDirectory(caseDirectory);
            string reference = CaptureReference(
                controller,
                caseDirectory,
                out int targetPixels,
                out ColorCoverage coverage);
            string observer = CaptureObserver(controller, caseDirectory);
            string resultNote = note;
            if (targetPixels == 0)
            {
                resultNote += " Target coverage is zero; this case is not a passing image comparison.";
            }
            if (controller.SceneId == "D02" && coverage.Red + coverage.Blue == 0)
            {
                resultNote +=
                    " Eye-plane crossing red/blue coverage is zero; the green camera witness is excluded.";
            }
            results.Add(new DepthVerificationSceneResult
            {
                sceneId = controller.SceneId,
                scenePath = scenePath,
                stage = controller.Stage.ToString(),
                curveCondition = controller.CurveCondition.ToString(),
                subdivisions = controller.Subdivisions,
                triangleCount = controller.CountVisibleTriangles(),
                targetPixels = targetPixels,
                redPixels = coverage.Red,
                greenPixels = coverage.Green,
                bluePixels = coverage.Blue,
                cyanPixels = coverage.Cyan,
                referenceImage = reference,
                observerImage = observer,
                note = resultNote,
            });
        }

        private static DepthVerificationController OpenController(
            string path,
            out Scene openedScene)
        {
            openedScene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(openedScene);
            foreach (GameObject root in openedScene.GetRootGameObjects())
            {
                DepthVerificationController controller =
                    root.GetComponentInChildren<DepthVerificationController>(true);
                if (controller != null)
                {
                    controller.ApplyConfiguration();
                    return controller;
                }
            }
            throw new InvalidOperationException("Verification Controller not found: " + path);
        }

        private static void CloseVerificationScene(ref Scene scene)
        {
            if (scene.IsValid() && scene.isLoaded)
            {
                EditorSceneManager.CloseScene(scene, true);
            }
            scene = default;
        }

        private static Color32[] CaptureCamera(Camera camera, string path)
        {
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture target = RenderTexture.GetTemporary(
                Width,
                Height,
                24,
                RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            var readback = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
                readback.Apply(false, false);
                File.WriteAllBytes(path, readback.EncodeToPNG());
                return readback.GetPixels32();
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(readback);
            }
        }

        private static ColorCoverage CountColorCoverage(Color32[] pixels)
        {
            var coverage = new ColorCoverage();
            foreach (Color32 pixel in pixels)
            {
                if (pixel.r > 80 && pixel.r > pixel.g + 30 && pixel.r > pixel.b + 30)
                {
                    coverage.Red++;
                }
                else if (pixel.g > 80 && pixel.g > pixel.r + 30 && pixel.g > pixel.b + 20)
                {
                    coverage.Green++;
                }
                else if (pixel.b > 80 && pixel.b > pixel.r + 30 && pixel.b > pixel.g + 20)
                {
                    coverage.Blue++;
                }
                else if (pixel.g > 80 && pixel.b > 80 &&
                         pixel.r + 30 < Mathf.Min(pixel.g, pixel.b))
                {
                    coverage.Cyan++;
                }
            }
            return coverage;
        }

        private static int CountNonBackgroundPixels(Color32[] pixels, Color32 background)
        {
            int count = 0;
            foreach (Color32 pixel in pixels)
            {
                int difference = Mathf.Abs(pixel.r - background.r) +
                                 Mathf.Abs(pixel.g - background.g) +
                                 Mathf.Abs(pixel.b - background.b);
                if (difference > 24)
                {
                    count++;
                }
            }
            return count;
        }

        private static string BuildExecutionInfo(
            DepthVerificationReport report,
            bool testXmlIncluded)
        {
            var writer = new System.Text.StringBuilder();
            writer.AppendLine("runId=" + report.runId);
            writer.AppendLine("generatedUtc=" + report.generatedUtc);
            writer.AppendLine("unityVersion=" + report.unityVersion);
            writer.AppendLine("graphicsDevice=" + report.graphicsDevice);
            writer.AppendLine("graphicsApi=" + SystemInfo.graphicsDeviceType);
            writer.AppendLine("platform=" + Application.platform);
            writer.AppendLine("buildTarget=" + EditorUserBuildSettings.activeBuildTarget);
            writer.AppendLine("colorSpace=" + QualitySettings.activeColorSpace);
            writer.AppendLine(
                "renderPipeline=" +
                (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null
                    ? UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.GetType().FullName
                    : "BuiltIn"));
            writer.AppendLine("gitRevision=" + report.gitRevision);
            writer.AppendLine("testXmlIncluded=" + testXmlIncluded);
            writer.AppendLine("captureResolution=" + Width + "x" + Height);
            writer.AppendLine("command=capture-all");
            return writer.ToString();
        }
        private static string BuildSummary(DepthVerificationReport report)
        {
            var writer = new System.Text.StringBuilder();
            writer.AppendLine("runId=" + report.runId);
            writer.AppendLine("unity=" + report.unityVersion);
            writer.AppendLine("graphicsDevice=" + report.graphicsDevice);
            writer.AppendLine("gitRevision=" + report.gitRevision);
            foreach (DepthVerificationSceneResult result in report.scenes)
            {
                writer.AppendLine(
                    result.sceneId + "; stage=" + result.stage + "; curve=" +
                    result.curveCondition + "; grid=" + result.subdivisions +
                    "; triangles=" + result.triangleCount + "; targetPixels=" +
                    result.targetPixels + "; red=" + result.redPixels +
                    "; green=" + result.greenPixels + "; blue=" + result.bluePixels +
                    "; cyan=" + result.cyanPixels + "; note=" + result.note);
            }
            return writer.ToString();
        }

        private static string TryGetGitRevision()
        {
            try
            {
                var start = new ProcessStartInfo("git", "rev-parse HEAD")
                {
                    WorkingDirectory = Directory.GetParent(Application.dataPath)?.FullName,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                };
                using Process process = Process.Start(start);
                string revision = process?.StandardOutput.ReadToEnd().Trim();
                process?.WaitForExit(2000);
                return string.IsNullOrEmpty(revision) ? "unavailable" : revision;
            }
            catch
            {
                return "unavailable";
            }
        }

        private static string GetResultsRoot()
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            return Path.Combine(projectRoot, "TestResults", "OmniVerification");
        }

        private static List<LoadedSceneState> SuspendLoadedScenes()
        {
            var states = new List<LoadedSceneState>();
            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    continue;
                }

                var state = new LoadedSceneState
                {
                    Scene = scene,
                    WasDirty = scene.isDirty,
                    Roots = scene.GetRootGameObjects(),
                };
                state.ActiveStates = new bool[state.Roots.Length];
                for (int rootIndex = 0; rootIndex < state.Roots.Length; rootIndex++)
                {
                    GameObject root = state.Roots[rootIndex];
                    state.ActiveStates[rootIndex] = root != null && root.activeSelf;
                    if (root != null && root.activeSelf)
                    {
                        root.SetActive(false);
                    }
                }
                states.Add(state);
            }
            return states;
        }

        private static void RestoreLoadedScenes(IReadOnlyList<LoadedSceneState> states)
        {
            foreach (LoadedSceneState state in states)
            {
                if (!state.Scene.IsValid() || !state.Scene.isLoaded)
                {
                    continue;
                }

                for (int rootIndex = 0; rootIndex < state.Roots.Length; rootIndex++)
                {
                    GameObject root = state.Roots[rootIndex];
                    if (root != null && root.activeSelf != state.ActiveStates[rootIndex])
                    {
                        root.SetActive(state.ActiveStates[rootIndex]);
                    }
                }

                if (!state.WasDirty)
                {
                    ClearSceneDirtinessForVerification(state.Scene);
                }
            }
        }

        private static void ClearSceneDirtinessForVerification(Scene scene)
        {
            System.Reflection.MethodInfo method = typeof(EditorSceneManager).GetMethod(
                "ClearSceneDirtiness",
                System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic);
            if (method == null)
            {
                throw new MissingMethodException(
                    typeof(EditorSceneManager).FullName,
                    "ClearSceneDirtiness");
            }
            method.Invoke(null, new object[] { scene });
        }

        private struct ColorCoverage
        {
            public int Red;
            public int Green;
            public int Blue;
            public int Cyan;
        }

        private sealed class LoadedSceneState
        {
            public Scene Scene;
            public bool WasDirty;
            public GameObject[] Roots;
            public bool[] ActiveStates;
        }

        /// <summary>
        /// 統合Scene内で非表示保持する旧D01だけをCapture中に有効化し、同SceneのHarnessを退避します。
        /// </summary>
        private sealed class ControllerCaptureVisibilityScope : IDisposable
        {
            private readonly GameObject[] _roots;
            private readonly bool[] _activeStates;

            public ControllerCaptureVisibilityScope(DepthVerificationController controller)
            {
                Transform root = controller.transform;
                while (root.parent != null)
                {
                    root = root.parent;
                }
                GameObject controllerRoot = root.gameObject;
                _roots = controller.gameObject.scene.GetRootGameObjects();
                _activeStates = new bool[_roots.Length];
                for (int index = 0; index < _roots.Length; index++)
                {
                    GameObject candidate = _roots[index];
                    _activeStates[index] = candidate.activeSelf;
                    candidate.SetActive(candidate == controllerRoot);
                }
                controller.ApplyConfiguration();
            }

            public void Dispose()
            {
                for (int index = 0; index < _roots.Length; index++)
                {
                    if (_roots[index] != null)
                    {
                        _roots[index].SetActive(_activeStates[index]);
                    }
                }
            }
        }
    }
}
