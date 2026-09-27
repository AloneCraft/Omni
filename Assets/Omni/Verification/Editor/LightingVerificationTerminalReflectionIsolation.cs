using System;
using System.Collections;
using System.IO;
using System.Linq;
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
        private static IEnumerator reflectionIsolationRun;
        private const string ReflectionIsolationLatestPath =
            "TestResults/TerminalSsao/latest-reflection-isolation.txt";

        /// <summary>
        /// 製品BRGとMainCameraの投影を維持し、SSAO OffでReflection Probeだけを切り分ける。
        /// 元Sceneは保存せず、Probeの状態を必ず復元する。
        /// </summary>
        public static string CaptureTerminalReflectionProbeIsolation()
        {
            if (reflectionIsolationRun != null || isolationRun != null)
                throw new InvalidOperationException("Terminal isolation is already running.");
            reflectionIsolationRun = RunTerminalReflectionProbeIsolation();
            EditorApplication.update += TickTerminalReflectionProbeIsolation;
            AssemblyReloadEvents.beforeAssemblyReload += StopTerminalReflectionProbeIsolation;
            return "Product BRG reflection isolation scheduled; result=" +
                ReflectionIsolationLatestPath + "; acceptance=UNVERIFIED";
        }

        private static void TickTerminalReflectionProbeIsolation()
        {
            try
            {
                if (!reflectionIsolationRun.MoveNext()) StopTerminalReflectionProbeIsolation();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                File.WriteAllText(ReflectionIsolationLatestPath,
                    "FAILED: " + exception, Encoding.UTF8);
                StopTerminalReflectionProbeIsolation();
            }
        }

        private static void StopTerminalReflectionProbeIsolation()
        {
            EditorApplication.update -= TickTerminalReflectionProbeIsolation;
            AssemblyReloadEvents.beforeAssemblyReload -= StopTerminalReflectionProbeIsolation;
            (reflectionIsolationRun as IDisposable)?.Dispose();
            reflectionIsolationRun = null;
        }

        private static IEnumerator RunTerminalReflectionProbeIsolation()
        {
            Scene scene = SceneManager.GetSceneByPath(TerminalScenePath);
            if (!scene.IsValid() || !scene.isLoaded || scene.isDirty)
                throw new InvalidOperationException("A clean, loaded TerminalScene is required; no Scene switch is performed.");
            if (RadialBatchRendererRegistry.Mode != RadialSceneBatchBackendMode.BatchRendererGroup)
                throw new InvalidOperationException("Product reflection isolation requires the BRG backend.");

            Camera source = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == "MainCamera" && item.GetComponent<Omni.RadialCamera>() != null);
            Transform ball = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(item => item.name == "UnityMaterialBall");
            Renderer sphere = ball.Find("Ball/Ball_Part")?.GetComponent<Renderer>();
            if (sphere == null) throw new InvalidOperationException("Terminal sphere is missing.");
            ReflectionProbe[] probes = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ReflectionProbe>(true))
                .OrderBy(probe => HierarchyPath(probe.transform)).ToArray();
            if (probes.Length == 0 || probes.All(probe => !probe.enabled))
                throw new InvalidOperationException("No enabled source Reflection Probe was found.");
            ReflectionProbe main = probes.Single(probe => probe.name == "Reflection Probe Main");
            ReflectionProbe back = probes.Single(probe => probe.name == "Reflection Probe Back");
            bool[] enabledBefore = probes.Select(probe => probe.enabled).ToArray();
            string[] probeState = probes.Select(probe => EditorJsonUtility.ToJson(probe)).ToArray();
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline == null) throw new InvalidOperationException("Current pipeline is not URP.");
            string pipelineState = EditorJsonUtility.ToJson(pipeline);
            string sourceState = EditorJsonUtility.ToJson(source);
            string radialState = EditorJsonUtility.ToJson(source.GetComponent<Omni.RadialCamera>());
            string runId = "terminal-reflection-brg-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            string output = Path.GetFullPath(Path.Combine("TestResults", "TerminalSsao", runId));
            Directory.CreateDirectory(output);
            string reportPath = Path.Combine(output, "summary.txt");
            var report = new StringBuilder();
            report.AppendLine("runId=" + runId);
            report.AppendLine("scene=" + scene.path + "; backend=" + RadialBatchRendererRegistry.Mode);
            report.AppendLine("acceptance=UNVERIFIED; SSAO Off; fixed Camera/renderer/BRG; only source Reflection Probe enabled states vary");
            report.AppendLine("renderResolution=1440x520; resetHistory=True for each sample");
            for (int i = 0; i < probes.Length; i++)
                report.AppendLine("probe=" + HierarchyPath(probes[i].transform) +
                    "; enabled=" + enabledBefore[i] + "; texture=" + probes[i].bakedTexture);
            File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
            File.WriteAllText(ReflectionIsolationLatestPath, "RUNNING: " + output, Encoding.UTF8);

            GameObject owner = null;
            IsolationFeatureSlot slot = null;
            bool completed = false;
            try
            {
                Camera camera = CreateTerminalSsaoCamera(source, true, out owner);
                camera.aspect = 1440f / 520f;
                camera.GetUniversalAdditionalCameraData().SetRenderer(
                    ResolveTerminalSsaoRendererIndex(source, pipeline));
                yield return null;
                // Camera render前にruntime rendererを確定させる。
                LightingVerificationCaptureService.CaptureHdr(camera, sphere, output,
                    "00-warmup", 1440, 520, requireInputBuffers: true,
                    captureRendererMask: false, previewDisplayColor: true);
                slot = new IsolationFeatureSlot(camera.GetUniversalAdditionalCameraData().scriptableRenderer);
                slot.SsaoFeature.SetActive(false);
                report.AppendLine("ssaoFeature=" + EditorJsonUtility.ToJson(slot.SsaoFeature));
                report.AppendLine("ssaoShader=" + slot.ClonedShader);

                var a0 = Take("01-a0-all-probes-on");
                RecordPhysicalPixelEvidence(report, camera, ball, a0, output,
                    "01-a0-all-probes-on", RadialSceneBatchBackendMode.BatchRendererGroup);

                SetEnabled(probe => false);
                yield return null;
                var allOff = Take("02-b-all-probes-off");
                CompareIsolationFrames(report, "all-probes-on-vs-off", a0, allOff);

                RestoreEnabled();
                yield return null;
                var a1 = Take("03-a1-all-probes-restored");
                CompareIsolationFrames(report, "a0-vs-a1", a0, a1);

                SetEnabled(probe => probe != main);
                yield return null;
                var mainOff = Take("04-main-off");
                CompareIsolationFrames(report, "all-on-vs-main-off", a0, mainOff);

                SetEnabled(probe => probe != back);
                yield return null;
                var backOff = Take("05-back-off");
                CompareIsolationFrames(report, "all-on-vs-back-off", a0, backOff);

                SetEnabled(probe => probe == main || probe == back);
                yield return null;
                var otherOff = Take("06-other-probes-off");
                CompareIsolationFrames(report, "all-on-vs-other-off", a0, otherOff);

                RestoreEnabled();
                yield return null;
                var a2 = Take("07-a2-all-probes-restored");
                CompareIsolationFrames(report, "a0-vs-a2", a0, a2);
                report.AppendLine("sourceStateRestored=True");
                completed = true;

                LightingVerificationCaptureService.Capture Take(string stem)
                {
                    camera.GetUniversalAdditionalCameraData().resetHistory = true;
                    using (slot.UseForCapture())
                    {
                        var capture = LightingVerificationCaptureService.CaptureHdr(
                            camera, sphere, output, stem, 1440, 520,
                            requireInputBuffers: true, captureRendererMask: false,
                            previewDisplayColor: true);
                        report.AppendLine("frame=" + stem + "; radialActive=" +
                            capture.RadialActive + "; backend=" + RadialBatchRendererRegistry.Mode);
                        File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                        return capture;
                    }
                }

                void SetEnabled(Func<ReflectionProbe, bool> enabled)
                {
                    for (int i = 0; i < probes.Length; i++)
                        probes[i].enabled = enabledBefore[i] && enabled(probes[i]);
                }

                void RestoreEnabled()
                {
                    for (int i = 0; i < probes.Length; i++) probes[i].enabled = enabledBefore[i];
                }
            }
            finally
            {
                for (int i = 0; i < probes.Length; i++)
                    if (probes[i] != null) probes[i].enabled = enabledBefore[i];
                slot?.Dispose();
                if (owner != null) Object.DestroyImmediate(owner);
                // 元がcleanで、直列化されたProbeとCameraが全て同じ場合に限って
                // 一時的なenabled切替で付いたdirtyだけを解除する。Sceneは保存しない。
                bool stateRestored = probes.Select(probe => EditorJsonUtility.ToJson(probe)).SequenceEqual(probeState) &&
                    EditorJsonUtility.ToJson(source) == sourceState &&
                    EditorJsonUtility.ToJson(source.GetComponent<Omni.RadialCamera>()) == radialState &&
                    EditorJsonUtility.ToJson(pipeline) == pipelineState &&
                    RadialBatchRendererRegistry.Mode == RadialSceneBatchBackendMode.BatchRendererGroup;
                if (stateRestored && scene.isDirty)
                    ClearSharedProbeSceneDirtiness(scene);
                report.AppendLine("serializedSourceRestored=" + stateRestored + "; sceneDirty=" + scene.isDirty);
                report.AppendLine(completed && stateRestored && !scene.isDirty
                    ? "status=CAPTURED; acceptance=UNVERIFIED"
                    : "status=INCOMPLETE; acceptance=UNVERIFIED");
                File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                File.WriteAllText(ReflectionIsolationLatestPath,
                    (completed && stateRestored && !scene.isDirty ? "CAPTURED" : "FAILED") +
                    "; acceptance=UNVERIFIED; output=" + output, Encoding.UTF8);
                if (!stateRestored || scene.isDirty)
                    throw new InvalidOperationException("Reflection isolation did not restore source Scene state.");
            }
        }
    }
}
