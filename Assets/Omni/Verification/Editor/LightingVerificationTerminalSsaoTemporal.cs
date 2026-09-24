using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    public static partial class LightingVerificationSceneBuilder
    {
        private const int TemporalWidth = 1440;
        private const int TemporalHeight = 520;
        private const int TemporalLastFrame = 16;
        private const string TemporalBatchFlag = "-omniTerminalSsaoTemporalIsolated";
        private const string TemporalCasePrefix = "-omniTerminalSsaoTemporalCase=";
        private const string TemporalLatestPath = "TestResults/TerminalSsao/latest-temporal.txt";
        private const string TemporalBatchStateKey = "Omni.TerminalSsaoTemporal.BatchState";
        private const string TemporalBatchCaseKey = "Omni.TerminalSsaoTemporal.BatchCase";
        private const string TemporalBatchStartedKey = "Omni.TerminalSsaoTemporal.BatchStartedUtcTicks";
        private const string TemporalBatchReloadsKey = "Omni.TerminalSsaoTemporal.StartupReloads";
        private const string TemporalBatchSceneAttemptsKey = "Omni.TerminalSsaoTemporal.SceneOpenAttempts";
        private const int TemporalMaxStartupReloads = 3;
        private const double TemporalBatchIdleSeconds = 5.0;
        private static readonly TimeSpan TemporalBatchStartupTimeout = TimeSpan.FromMinutes(20);

        private static readonly int[] TemporalSavedFrames = { 0, 1, 2, 4, 8, 16 };
        private static readonly (string Name, Rect Area)[] TemporalRois =
        {
            ("ball-surface-logo", new Rect(.400f, .500f, .060f, .177f)),
            ("ball-ground-shadow", new Rect(.395f, .658f, .095f, .098f)),
            ("back-wall-left", new Rect(.155f, .365f, .230f, .178f)),
            ("back-wall-right", new Rect(.675f, .275f, .215f, .248f)),
            ("unshadowed-floor", new Rect(.520f, .780f, .160f, .120f))
        };

        private static IEnumerator temporalRun;
        private static string temporalOutput;
        private static bool temporalBatch;
        private static double temporalBatchReadyAt;
        private static int temporalBatchExitCode;

        [InitializeOnLoadMethod]
        private static void ResumeTerminalSsaoTemporalBatch()
        {
            if (!Application.isBatchMode) return;
            string state = SessionState.GetString(TemporalBatchStateKey, string.Empty);
            if (state == "PENDING")
            {
                int reloads = SessionState.GetInt(TemporalBatchReloadsKey, 0) + 1;
                SessionState.SetInt(TemporalBatchReloadsKey, reloads);
                if (reloads > TemporalMaxStartupReloads)
                    FailTemporalBatchStartup("Startup recompiled more than three times before capture.");
                else
                    ScheduleTemporalBatchLaunch();
            }
            else if (state == "ABORTED")
                ScheduleTemporalBatchExit(1);
            else if (state == "COMPLETED")
                ScheduleTemporalBatchExit(0);
            else if (state == "RUNNING")
                AbortUnexpectedTemporalReload();
        }

        /// <summary>
        /// 開いているTerminalSceneを専用Cameraで連続撮影します。Main Scene View／Game Viewは操作しません。
        /// この予備診断はDomain Reloadそのものを実行せず、Reload後の本試験とは分けて記録します。
        /// </summary>
        public static string CaptureTerminalSsaoTemporal(string variant = "current")
        {
            return StartTerminalSsaoTemporal(variant, false);
        }

        /// <summary>
        /// GPUを持つ隔離Editorの -executeMethod 入口です。-quit は指定せず、このRunnerが終了します。
        /// </summary>
        public static void CaptureTerminalSsaoTemporalBatch()
        {
            try
            {
                string[] arguments = Environment.GetCommandLineArgs();
                if (!Application.isBatchMode || !arguments.Contains(TemporalBatchFlag))
                    throw new InvalidOperationException("Temporal batch capture requires an isolated batch Editor and the explicit isolation flag.");
                string priorState = SessionState.GetString(TemporalBatchStateKey, string.Empty);
                if (priorState == "PENDING")
                {
                    ScheduleTemporalBatchLaunch();
                    return;
                }
                if (priorState == "ABORTED" || priorState == "COMPLETED")
                {
                    ScheduleTemporalBatchExit(priorState == "COMPLETED" ? 0 : 1);
                    return;
                }
                if (priorState == "RUNNING")
                {
                    AbortUnexpectedTemporalReload();
                    return;
                }
                if (Enumerable.Range(0, SceneManager.sceneCount)
                    .Select(SceneManager.GetSceneAt).Any(scene => scene.isDirty))
                    throw new InvalidOperationException("Temporal batch capture refuses dirty loaded Scenes.");

                string variant = arguments.FirstOrDefault(argument =>
                    argument.StartsWith(TemporalCasePrefix, StringComparison.Ordinal))
                    ?.Substring(TemporalCasePrefix.Length) ?? "current";
                if (variant != "current" && variant != "standard" &&
                    variant != "radial-one" && variant != "current-no-taa")
                    throw new ArgumentOutOfRangeException(nameof(variant));
                SessionState.SetString(TemporalBatchCaseKey, variant);
                SessionState.SetString(TemporalBatchStartedKey,
                    DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                SessionState.SetInt(TemporalBatchReloadsKey, 0);
                SessionState.SetInt(TemporalBatchSceneAttemptsKey, 1);
                SessionState.SetString(TemporalBatchStateKey, "PENDING");
                EditorSceneManager.OpenScene(TerminalScenePath, OpenSceneMode.Single);
                ScheduleTemporalBatchLaunch();
            }
            catch (Exception exception)
            {
                FailTemporalBatchStartup("Could not prepare TerminalScene for temporal capture.", exception);
            }
        }

        private static void ScheduleTemporalBatchLaunch()
        {
            temporalBatchReadyAt = EditorApplication.timeSinceStartup + TemporalBatchIdleSeconds;
            EditorApplication.update -= TickTemporalBatchLaunch;
            EditorApplication.update += TickTemporalBatchLaunch;
        }

        private static void TickTemporalBatchLaunch()
        {
            if (SessionState.GetString(TemporalBatchStateKey, string.Empty) != "PENDING")
            {
                EditorApplication.update -= TickTemporalBatchLaunch;
                return;
            }
            try
            {
                if (!long.TryParse(SessionState.GetString(TemporalBatchStartedKey, string.Empty),
                        NumberStyles.None, CultureInfo.InvariantCulture, out long startedTicks) ||
                    DateTime.UtcNow - new DateTime(startedTicks, DateTimeKind.Utc) > TemporalBatchStartupTimeout)
                    throw new TimeoutException("Temporal batch startup did not settle within 20 minutes.");
                if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    temporalBatchReadyAt = EditorApplication.timeSinceStartup + TemporalBatchIdleSeconds;
                    return;
                }
                if (EditorApplication.timeSinceStartup < temporalBatchReadyAt) return;

                Scene scene = SceneManager.GetSceneByPath(TerminalScenePath);
                if (!scene.IsValid() || !scene.isLoaded || SceneManager.GetActiveScene().path != TerminalScenePath)
                {
                    int attempts = SessionState.GetInt(TemporalBatchSceneAttemptsKey, 1);
                    if (attempts >= TemporalMaxStartupReloads)
                        throw new InvalidOperationException("TerminalScene did not load after three bounded attempts.");
                    SessionState.SetInt(TemporalBatchSceneAttemptsKey, attempts + 1);
                    EditorSceneManager.OpenScene(TerminalScenePath, OpenSceneMode.Single);
                    ScheduleTemporalBatchLaunch();
                    return;
                }
                if (scene.isDirty)
                    throw new InvalidOperationException("TerminalScene became dirty before temporal capture started.");

                EditorApplication.update -= TickTemporalBatchLaunch;
                SessionState.SetString(TemporalBatchStateKey, "RUNNING");
                StartTerminalSsaoTemporal(SessionState.GetString(TemporalBatchCaseKey, string.Empty), true);
            }
            catch (Exception exception)
            {
                FailTemporalBatchStartup("Temporal batch could not reach a stable capture start.", exception);
            }
        }

        private static void FailTemporalBatchStartup(string reason, Exception exception = null)
        {
            EditorApplication.update -= TickTemporalBatchLaunch;
            SessionState.SetString(TemporalBatchStateKey, "ABORTED");
            Directory.CreateDirectory(Path.GetDirectoryName(TemporalLatestPath));
            File.WriteAllText(TemporalLatestPath, "FAILED: " + reason +
                (exception != null ? " " + exception : string.Empty), Encoding.UTF8);
            if (exception != null) Debug.LogException(exception);
            else Debug.LogError(reason);
            ScheduleTemporalBatchExit(1);
        }

        private static void AbortUnexpectedTemporalReload()
        {
            SessionState.SetString(TemporalBatchStateKey, "ABORTED");
            Directory.CreateDirectory(Path.GetDirectoryName(TemporalLatestPath));
            File.WriteAllText(TemporalLatestPath,
                "ABORTED: Domain Reload occurred during temporal capture; acceptance=UNVERIFIED",
                Encoding.UTF8);
            ScheduleTemporalBatchExit(1);
        }

        private static void ScheduleTemporalBatchExit(int code)
        {
            temporalBatchExitCode = code;
            EditorApplication.update -= ExitTerminalSsaoTemporalBatch;
            EditorApplication.update += ExitTerminalSsaoTemporalBatch;
        }

        private static void ExitTerminalSsaoTemporalBatch()
        {
            EditorApplication.update -= ExitTerminalSsaoTemporalBatch;
            EditorApplication.Exit(temporalBatchExitCode);
        }

        private static string StartTerminalSsaoTemporal(string variant, bool batch)
        {
            if (variant != "current" && variant != "standard" &&
                variant != "radial-one" && variant != "current-no-taa")
                throw new ArgumentOutOfRangeException(nameof(variant));
            if (temporalRun != null)
                throw new InvalidOperationException("Terminal SSAO temporal capture is already running.");
            if (isolationRun != null)
                throw new InvalidOperationException("Terminal SSAO isolation is already running.");

            string runId = "terminal-ssao-temporal-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            temporalOutput = Path.GetFullPath(Path.Combine("TestResults", "TerminalSsao", runId));
            Directory.CreateDirectory(temporalOutput);
            temporalBatch = batch;
            temporalRun = RunTerminalSsaoTemporal(variant, temporalOutput);
            File.WriteAllText(TemporalLatestPath, "RUNNING: " + temporalOutput, Encoding.UTF8);
            EditorApplication.update += TickTerminalSsaoTemporal;
            AssemblyReloadEvents.beforeAssemblyReload += AbortTerminalSsaoTemporal;
            return "Terminal SSAO temporal capture scheduled; output=" + temporalOutput + "; acceptance=UNVERIFIED";
        }

        private static void TickTerminalSsaoTemporal()
        {
            bool shouldExit = temporalBatch;
            try
            {
                if (temporalRun.MoveNext()) return;
                StopTerminalSsaoTemporal();
                if (shouldExit)
                {
                    SessionState.SetString(TemporalBatchStateKey, "COMPLETED");
                    ScheduleTemporalBatchExit(0);
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                File.WriteAllText(TemporalLatestPath, "FAILED: " + exception, Encoding.UTF8);
                if (shouldExit) SessionState.SetString(TemporalBatchStateKey, "ABORTED");
                try { StopTerminalSsaoTemporal(); }
                catch (Exception cleanupError) { Debug.LogException(cleanupError); }
                if (shouldExit) ScheduleTemporalBatchExit(1);
            }
        }

        private static void AbortTerminalSsaoTemporal()
        {
            if (temporalRun == null) return;
            bool shouldExit = temporalBatch;
            if (shouldExit) SessionState.SetString(TemporalBatchStateKey, "ABORTED");
            File.WriteAllText(TemporalLatestPath,
                "ABORTED: Domain Reload interrupted the pre-reload temporal sequence; output=" + temporalOutput,
                Encoding.UTF8);
            try { StopTerminalSsaoTemporal(); }
            catch (Exception cleanupError) { Debug.LogException(cleanupError); }
            if (shouldExit) ScheduleTemporalBatchExit(1);
        }

        private static void StopTerminalSsaoTemporal()
        {
            EditorApplication.update -= TickTerminalSsaoTemporal;
            AssemblyReloadEvents.beforeAssemblyReload -= AbortTerminalSsaoTemporal;
            try { (temporalRun as IDisposable)?.Dispose(); }
            finally
            {
                temporalRun = null;
                temporalOutput = null;
                temporalBatch = false;
            }
        }

        private static IEnumerator RunTerminalSsaoTemporal(string variant, string output)
        {
            Scene scene = SceneManager.GetSceneByPath(TerminalScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                throw new InvalidOperationException("TerminalScene must be loaded before temporal capture.");
            Camera source = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(camera => camera.name == "MainCamera" && camera.GetComponent<Omni.RadialCamera>() != null);
            Transform ballRoot = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(transform => transform.name == "UnityMaterialBall");
            Renderer sphere = ballRoot.Find("Ball/Ball_Part")?.GetComponent<Renderer>();
            if (sphere == null) throw new InvalidOperationException("Terminal sphere is missing.");

            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline == null) throw new InvalidOperationException("URP pipeline is not active.");
            RadialSceneBatchBackendMode backend = RadialBatchRendererRegistry.Mode;
            bool dirty = scene.isDirty;
            string sourceState = EditorJsonUtility.ToJson(source);
            string sourceRadialState = EditorJsonUtility.ToJson(source.GetComponent<Omni.RadialCamera>());
            string pipelineState = EditorJsonUtility.ToJson(pipeline);
            string reportPath = Path.Combine(output, "summary.txt");
            var report = new StringBuilder();
            report.AppendLine("runId=" + Path.GetFileName(output));
            report.AppendLine("case=" + variant);
            report.AppendLine("antialiasing=" +
                (variant == "current-no-taa" ? "None diagnostic control" : "Source Camera"));
            report.AppendLine("status=RUNNING; acceptance=UNVERIFIED");
            report.AppendLine("temporalPolicy=one resetHistory at frame 0, then 16 consecutive renders on the same Camera and RenderTexture; no reset before sampled frames");
            report.AppendLine("legacyComparisonPolicy=existing capture-terminal-ssao-comparison resets TAA history before every sample and creates a new RenderTexture per sample");
            report.AppendLine("reloadPolicy=pre-reload temporal baseline only; Domain Reload during this run aborts rather than being counted as a passing reload test");
            report.AppendLine("temporalInputBuffers=NOT_CAPTURED_SAME_RENDER; final physical depth evidence is outside the TAA sequence");
            if (temporalBatch)
                report.AppendLine("batchStartupReloads=" + SessionState.GetInt(TemporalBatchReloadsKey, 0) +
                    "; sceneOpenAttempts=" + SessionState.GetInt(TemporalBatchSceneAttemptsKey, 0));
            report.AppendLine("scene=" + scene.path + "; dirty=" + dirty + "; backend=" + backend);
            report.AppendLine("pipeline=" + AssetDatabase.GetAssetPath(pipeline));
            File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);

            GameObject ownerA = null;
            GameObject ownerB = null;
            TemporalCameraSession sessionA = null;
            TemporalCameraSession sessionB = null;
            IsolationFeatureSlot offSlot = null;
            string featureBefore = null;
            bool completed = false;
            try
            {
                Camera cameraA = CreateTerminalSsaoCamera(source, variant != "standard", out ownerA);
                ConfigureTemporalCamera(cameraA, variant);
                sessionA = new TemporalCameraSession(cameraA);
                featureBefore = DescribeTemporalFeature(cameraA);
                report.AppendLine("sourceFeatureBefore=" + featureBefore);
                var onFrames = new Dictionary<int, Color[]>();
                var offFrames = new Dictionary<int, Color[]>();

                yield return null;
                for (int frame = 0; frame <= TemporalLastFrame; frame++)
                {
                    AssertTemporalSourceState(scene, source, pipeline, backend, dirty, sourceState,
                        sourceRadialState, pipelineState);
                    bool save = TemporalSavedFrames.Contains(frame);
                    Color[] pixels = sessionA.Render(frame == 0, null,
                        save ? Path.Combine(output, $"on-{frame:D2}") : null);
                    if (save) onFrames.Add(frame, pixels);
                    report.AppendLine($"frame=on-{frame:D2}; resetHistory={frame == 0}; captured={save}");
                    File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                    yield return null;
                }

                Camera cameraB = CreateTerminalSsaoCamera(source, variant != "standard", out ownerB);
                ConfigureTemporalCamera(cameraB, variant);
                sessionB = new TemporalCameraSession(cameraB);
                offSlot = new IsolationFeatureSlot(cameraB.GetUniversalAdditionalCameraData().scriptableRenderer);
                offSlot.SsaoFeature.SetActive(false);
                report.AppendLine("sourceFeatureBeforeOff=" + DescribeTemporalFeature(cameraA));
                for (int frame = 0; frame <= TemporalLastFrame; frame++)
                {
                    AssertTemporalSourceState(scene, source, pipeline, backend, dirty, sourceState,
                        sourceRadialState, pipelineState);
                    bool save = TemporalSavedFrames.Contains(frame);
                    Color[] pixels = sessionB.Render(frame == 0, offSlot,
                        save ? Path.Combine(output, $"off-{frame:D2}") : null);
                    if (save) offFrames.Add(frame, pixels);
                    report.AppendLine($"frame=off-{frame:D2}; resetHistory={frame == 0}; captured={save}");
                    File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                    yield return null;
                }

                offSlot.Dispose();
                offSlot = null;
                Color[] onReturn = sessionA.Render(false, null, Path.Combine(output, "on-return"));
                report.AppendLine("frame=on-return; resetHistory=False; captured=True");
                string featureAfter = DescribeTemporalFeature(cameraA);
                report.AppendLine("sourceFeatureAfter=" + featureAfter);
                if (featureAfter != featureBefore)
                    throw new InvalidOperationException("Production SSAO Feature cache or active state changed during temporal capture.");

                foreach (int frame in TemporalSavedFrames)
                {
                    AppendTemporalRoiDifferences(report, $"on-{frame:D2}-vs-on-16", onFrames[frame], onFrames[16]);
                    AppendTemporalRoiDifferences(report, $"off-{frame:D2}-vs-off-16", offFrames[frame], offFrames[16]);
                }
                AppendTemporalRoiDifferences(report, "on-16-vs-on-return", onFrames[16], onReturn);
                foreach (int frame in new[] { 0, 1, 16 })
                {
                    AppendTemporalRoiDifferences(report, $"on-off-{frame:D2}", onFrames[frame], offFrames[frame]);
                    WriteTemporalAoDifference(output, frame, onFrames[frame], offFrames[frame], report);
                }
                WriteTemporalAoShapeChange(output, 0, onFrames, offFrames, report);
                WriteTemporalAoShapeChange(output, 1, onFrames, offFrames, report);

                // 時間系列の完了後に別RTで物理depthを確認する。この画像はTAA時間列へ含めない。
                using (LightingVerificationCaptureService.Capture evidence =
                    LightingVerificationCaptureService.CaptureHdr(cameraA, sphere, output,
                        "final-physical-evidence", TemporalWidth, TemporalHeight,
                        requireInputBuffers: true, captureRendererMask: false, previewDisplayColor: true))
                    RecordPhysicalPixelEvidence(report, cameraA, ballRoot, evidence,
                        output, "final-physical-evidence", backend);

                AssertTemporalSourceState(scene, source, pipeline, backend, dirty, sourceState,
                    sourceRadialState, pipelineState);
                completed = true;
            }
            finally
            {
                offSlot?.Dispose();
                sessionB?.Dispose();
                sessionA?.Dispose();
                if (ownerB != null) Object.DestroyImmediate(ownerB);
                if (ownerA != null) Object.DestroyImmediate(ownerA);
                AssertTemporalSourceState(scene, source, pipeline, backend, dirty, sourceState,
                    sourceRadialState, pipelineState);
                report.AppendLine("sourceStateRestored=True");
                if (completed)
                {
                    report.AppendLine("status=CAPTURED; temporalShapeAcceptance=UNVERIFIED; reloadAcceptance=NOT_RUN");
                    File.WriteAllText(TemporalLatestPath,
                        "CAPTURED; acceptance=UNVERIFIED; output=" + output, Encoding.UTF8);
                }
                else
                    report.AppendLine("status=INCOMPLETE; acceptance=UNVERIFIED");
                File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
            }
        }

        private static void ConfigureTemporalCamera(Camera camera, string variant)
        {
            camera.aspect = (float)TemporalWidth / TemporalHeight;
            UniversalAdditionalCameraData additional = camera.GetUniversalAdditionalCameraData();
            additional.SetRenderer(ResolveTerminalSsaoRendererIndex(camera,
                (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline));
            if (variant == "current-no-taa")
                additional.antialiasing = AntialiasingMode.None;
            if (variant == "standard") return;
            Omni.RadialCamera radial = camera.GetComponent<Omni.RadialCamera>();
            if (radial == null) throw new InvalidOperationException("Temporal Radial Camera is missing.");
            if (variant != "radial-one") return;
            radial.autoRadialScale = false;
            radial.octaveStep = 1f;
        }

        private static void AssertTemporalSourceState(Scene scene, Camera source,
            UniversalRenderPipelineAsset pipeline, RadialSceneBatchBackendMode backend,
            bool dirty, string cameraState, string radialState, string pipelineState)
        {
            if (RadialBatchRendererRegistry.Mode != backend || scene.isDirty != dirty ||
                !ReferenceEquals(GraphicsSettings.currentRenderPipeline, pipeline) ||
                EditorJsonUtility.ToJson(source) != cameraState ||
                EditorJsonUtility.ToJson(source.GetComponent<Omni.RadialCamera>()) != radialState ||
                EditorJsonUtility.ToJson(pipeline) != pipelineState)
                throw new InvalidOperationException("Temporal capture changed its source scene, backend, Camera or pipeline.");
        }

        private static string DescribeTemporalFeature(Camera camera)
        {
            ScriptableRenderer renderer = camera.GetUniversalAdditionalCameraData().scriptableRenderer;
            FieldInfo featuresField = typeof(ScriptableRenderer).GetField("m_RendererFeatures",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var features = featuresField?.GetValue(renderer) as List<ScriptableRendererFeature>;
            ScriptableRendererFeature feature = features?.Single(item =>
                item != null && item.GetType().Name == "ScreenSpaceAmbientOcclusion");
            if (feature == null) throw new InvalidOperationException("Runtime SSAO Feature is unavailable.");
            FieldInfo shaderField = feature.GetType().GetField("m_RasterizationShader",
                BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo passField = feature.GetType().GetField("m_AAOPass",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (shaderField == null || passField == null)
                throw new InvalidOperationException("URP SSAO cache/pass shape changed.");
            Shader shader = shaderField.GetValue(feature) as Shader;
            object pass = passField.GetValue(feature);
            FieldInfo materialField = pass?.GetType().GetField("m_Material",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Material material = materialField?.GetValue(pass) as Material;
            if (shader == null || material == null || material.shader != shader)
                throw new InvalidOperationException("Production SSAO shader cache and AAO Pass Material disagree.");
            return "active=" + feature.isActive + "; shader=" + AssetDatabase.GetAssetPath(shader) +
                "; passMaterialShader=" + AssetDatabase.GetAssetPath(material.shader) +
                "; featureId=" + RuntimeHelpers.GetHashCode(feature);
        }

        private static void AppendTemporalRoiDifferences(StringBuilder report, string label,
            Color[] a, Color[] b)
        {
            foreach ((string name, Rect area) in TemporalRois)
            {
                var errors = new List<float>();
                double mean = 0;
                for (int y = Mathf.FloorToInt(area.yMin * TemporalHeight);
                     y < Mathf.CeilToInt(area.yMax * TemporalHeight); y++)
                for (int x = Mathf.FloorToInt(area.xMin * TemporalWidth);
                     x < Mathf.CeilToInt(area.xMax * TemporalWidth); x++)
                {
                    int index = (TemporalHeight - 1 - y) * TemporalWidth + x;
                    float error = Mathf.Abs(TemporalLuminance(a[index]) - TemporalLuminance(b[index]));
                    if (!float.IsFinite(error)) throw new InvalidOperationException("Nonfinite temporal ROI difference.");
                    errors.Add(error);
                    mean += error;
                }
                errors.Sort();
                report.AppendLine($"{label}; roi={name}; pixels={errors.Count}; meanAbs={mean / errors.Count:R}; " +
                    $"p95={errors[(int)((errors.Count - 1) * .95f)]:R}; max={errors[errors.Count - 1]:R}");
            }
        }

        private static void WriteTemporalAoDifference(string output, int frame,
            Color[] on, Color[] off, StringBuilder report)
        {
            var texture = new Texture2D(TemporalWidth, TemporalHeight, TextureFormat.RGBA32, false, false);
            var pixels = new Color32[on.Length];
            try
            {
                for (int i = 0; i < pixels.Length; i++)
                {
                    float deficit = Mathf.Max(0f, TemporalLuminance(off[i]) - TemporalLuminance(on[i]));
                    byte gray = (byte)Mathf.RoundToInt(Mathf.Clamp01(deficit * 4f) * 255f);
                    pixels[i] = new Color32(gray, gray, gray, 255);
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                string path = Path.Combine(output, $"ao-difference-{frame:D2}.png");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                report.AppendLine($"aoDifferenceFrame={frame}; image={path}; interpretation=OnOffHDRColorDifferenceNotRawAO");
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        private static void WriteTemporalAoShapeChange(string output, int frame,
            IReadOnlyDictionary<int, Color[]> onFrames,
            IReadOnlyDictionary<int, Color[]> offFrames, StringBuilder report)
        {
            Color[] coldOn = onFrames[frame];
            Color[] coldOff = offFrames[frame];
            Color[] steadyOn = onFrames[TemporalLastFrame];
            Color[] steadyOff = offFrames[TemporalLastFrame];
            int length = TemporalWidth * TemporalHeight;
            if (coldOn.Length != length || coldOff.Length != length ||
                steadyOn.Length != length || steadyOff.Length != length)
                throw new InvalidOperationException("Temporal AO shape inputs have inconsistent dimensions.");

            var signed = new float[length];
            var pixels = new Color32[length];
            for (int i = 0; i < length; i++)
            {
                // AO texture itself is not sampled here: this is the signed change in
                // HDR color caused by toggling SSAO, with shared cold-start effects canceled.
                float coldEffect = TemporalLuminance(coldOff[i]) - TemporalLuminance(coldOn[i]);
                float steadyEffect = TemporalLuminance(steadyOff[i]) - TemporalLuminance(steadyOn[i]);
                float change = coldEffect - steadyEffect;
                if (!float.IsFinite(change))
                    throw new InvalidOperationException("Temporal AO shape difference contains nonfinite values.");
                signed[i] = change;
                byte magnitude = (byte)Mathf.RoundToInt(Mathf.Clamp01(Mathf.Abs(change) * 4f) * 255f);
                pixels[i] = change >= 0f
                    ? new Color32(magnitude, 0, 0, 255)
                    : new Color32(0, 0, magnitude, 255);
            }

            var texture = new Texture2D(TemporalWidth, TemporalHeight, TextureFormat.RGBA32, false, false);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                string path = Path.Combine(output, $"ao-shape-change-{frame:D2}-vs-16.png");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                report.AppendLine($"aoShapeChange={frame:D2}-vs-16; image={path}; " +
                    "red=coldSSAOExtraDarkening; blue=coldSSAODeficit; scale=4; " +
                    "interpretation=OnOffHDRColorDifferenceNotRawAO");
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            foreach ((string name, Rect area) in TemporalRois)
            {
                var errors = new List<float>();
                double meanSigned = 0;
                int positive = 0;
                int negative = 0;
                for (int y = Mathf.FloorToInt(area.yMin * TemporalHeight);
                     y < Mathf.CeilToInt(area.yMax * TemporalHeight); y++)
                for (int x = Mathf.FloorToInt(area.xMin * TemporalWidth);
                     x < Mathf.CeilToInt(area.xMax * TemporalWidth); x++)
                {
                    float value = signed[(TemporalHeight - 1 - y) * TemporalWidth + x];
                    meanSigned += value;
                    errors.Add(Mathf.Abs(value));
                    if (value > 0f) positive++;
                    else if (value < 0f) negative++;
                }
                errors.Sort();
                report.AppendLine($"aoShapeChange={frame:D2}-vs-16; roi={name}; pixels={errors.Count}; " +
                    $"meanSigned={meanSigned / errors.Count:R}; meanAbs={errors.Average(value => (double)value):R}; " +
                    $"p95Abs={errors[(int)((errors.Count - 1) * .95f)]:R}; " +
                    $"positivePixels={positive}; negativePixels={negative}");
            }
        }

        private static float TemporalLuminance(Color color) =>
            color.r * .2126f + color.g * .7152f + color.b * .0722f;

        private sealed class TemporalCameraSession : IDisposable
        {
            private readonly Camera camera;
            private readonly UniversalAdditionalCameraData additional;
            private readonly RenderTexture target;
            private readonly RenderTexture previousTarget;
            private readonly VolumeStack stack;
            private readonly VolumeStack previousCameraStack;
            private readonly Texture2D readback;
            private readonly Texture2D preview;

            public TemporalCameraSession(Camera value)
            {
                camera = value;
                additional = value.GetUniversalAdditionalCameraData();
                previousTarget = value.targetTexture;
                previousCameraStack = additional.volumeStack;
                target = new RenderTexture(TemporalWidth, TemporalHeight, 24,
                    RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                try
                {
                    if (!target.Create())
                        throw new InvalidOperationException("Temporal HDR RenderTexture creation failed.");
                    var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                    // URPのRenderRequest対応照会を先に行い、VolumeManagerを初期化する。
                    // 通常のCaptureHdrと同じ順序でなければbatch初回のCreateStackが失敗する。
                    if (!RenderPipeline.SupportsRenderRequest(camera, request))
                        throw new InvalidOperationException("Temporal Camera does not support URP SingleCameraRequest.");
                    stack = VolumeManager.instance.CreateStack();
                    readback = new Texture2D(TemporalWidth, TemporalHeight, TextureFormat.RGBAHalf, false, true);
                    preview = new Texture2D(TemporalWidth, TemporalHeight, TextureFormat.RGBA32, false, false);
                    camera.targetTexture = target;
                    additional.volumeStack = stack;
                }
                catch
                {
                    camera.targetTexture = previousTarget;
                    additional.volumeStack = previousCameraStack;
                    if (stack != null) VolumeManager.instance.DestroyStack(stack);
                    if (readback != null) Object.DestroyImmediate(readback);
                    if (preview != null) Object.DestroyImmediate(preview);
                    target.Release();
                    Object.DestroyImmediate(target);
                    throw;
                }
            }

            public Color[] Render(bool resetHistory, IsolationFeatureSlot slot, string stem)
            {
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(camera, request))
                    throw new InvalidOperationException("Temporal Camera does not support URP SingleCameraRequest.");
                VolumeManager manager = VolumeManager.instance;
                VolumeStack previousStack = manager.stack;
                RenderTexture previousActive = RenderTexture.active;
                IDisposable swap = null;
                try
                {
                    Transform trigger = additional.volumeTrigger != null ? additional.volumeTrigger : camera.transform;
                    manager.Update(stack, trigger, additional.volumeLayerMask);
                    manager.stack = stack;
                    additional.resetHistory = resetHistory;
                    swap = slot?.UseForCapture();
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    if (stem == null) return null;
                    RenderTexture.active = target;
                    readback.ReadPixels(new Rect(0, 0, TemporalWidth, TemporalHeight), 0, 0, false);
                    readback.Apply(false, false);
                    Color[] pixels = readback.GetPixels();
                    if (pixels.Any(color => !float.IsFinite(color.r) || !float.IsFinite(color.g) ||
                                            !float.IsFinite(color.b) || !float.IsFinite(color.a)))
                        throw new InvalidOperationException("Temporal HDR frame contains nonfinite pixels.");
                    File.WriteAllBytes(stem + ".exr", readback.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat));
                    var display = new Color32[pixels.Length];
                    for (int i = 0; i < display.Length; i++)
                    {
                        Color linear = pixels[i];
                        display[i] = new Color(
                            Mathf.LinearToGammaSpace(Mathf.Clamp01(linear.r / (1f + Mathf.Max(0f, linear.r)))),
                            Mathf.LinearToGammaSpace(Mathf.Clamp01(linear.g / (1f + Mathf.Max(0f, linear.g)))),
                            Mathf.LinearToGammaSpace(Mathf.Clamp01(linear.b / (1f + Mathf.Max(0f, linear.b)))),
                            1f);
                    }
                    preview.SetPixels32(display);
                    preview.Apply(false, false);
                    File.WriteAllBytes(stem + ".png", preview.EncodeToPNG());
                    return pixels;
                }
                finally
                {
                    swap?.Dispose();
                    RenderTexture.active = previousActive;
                    manager.stack = previousStack;
                }
            }

            public void Dispose()
            {
                camera.targetTexture = previousTarget;
                additional.volumeStack = previousCameraStack;
                VolumeManager.instance.DestroyStack(stack);
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(preview);
                target.Release();
                Object.DestroyImmediate(target);
            }
        }
    }
}
