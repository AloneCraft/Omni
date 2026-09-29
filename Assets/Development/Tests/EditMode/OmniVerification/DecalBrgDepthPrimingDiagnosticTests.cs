using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Verification.Tests
{
    /// <summary>Functions/Decalの初回BRG描画を、runtimeのDepth Primingだけで因子分離します。</summary>
    public sealed class DecalBrgDepthPrimingDiagnosticTests
    {
        [UnityTest]
        public IEnumerator ForcedDisabledRoundTripPreservesFirstColorDraw() =>
            new DecalBrgDepthPrimingDiagnostic().DiagnoseInitialBrgDepthPriming();
    }

    /// <summary>Depth Priming診断の本体です。撮影と比較の補助は、削除した比較UIの実描画テストから引き継いだものです。</summary>
    internal sealed class DecalBrgDepthPrimingDiagnostic
    {
        [Serializable]
        private sealed class Observation
        {
            public bool requestedWarp;
            public bool hasSnapshot;
            public bool radialActive;
            public float gpuMode;
            public float cameraNear;
            public float cameraFar;
            public int finiteDepthPixels;
            public int visibleDepthPixels;
            public int invalidDepthPixels;
            public string cameraName;
            public string cameraEntityId;
            public string backend;
            public int backendGeneration;
            public int residentInstances;
            public Vector3 cameraPosition;
            public Matrix4x4 viewMatrix;
            public Matrix4x4 projectionMatrix;
        }

        [Serializable]
        private sealed class PrimingFrame
        {
            public string mode;
            public Observation observation;
            public int floorColorAndDepthPixels, nonNeutralNormalPixels, invalidColorPixels;
            public int generationBefore, generationAfter, sequenceBefore, sequenceAfter, visible, commands;
            public bool hasCullingBefore, hasCullingAfter, suppressed, rendererModeRestored;
        }

        [Serializable]
        private sealed class PrimingReport
        {
            public string scope = "Diagnostic only: same initial ON scene/camera/material/backend, Forced/Disabled/Forced/Disabled; no warmup/rebuild/retry. Disabled changes prepass attachments as well as depth comparison; not a product fix or UI acceptance.";
            public string scene = DecalVerificationSceneBuilder.ScenePath;
            public string preparation, originalMode, classification = "not-captured";
            public string status = "diagnostic-not-passed";
            public PrimingFrame[] frames = new PrimingFrame[4];
            public bool globalsUnchanged, assetsUnchanged, backendRestored, sceneSetupRestored;
        }

        /// <summary>通常UI試験とは別の入口で、各同期requestの間だけ共有runtime設定を所有します。</summary>
        internal IEnumerator DiagnoseInitialBrgDepthPriming()
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False, "未保存Sceneを閉じません。");
            SceneSetup[] originalSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restorable = originalSetup.Any(item => item.isLoaded && item.isActive && !string.IsNullOrEmpty(item.path));
            NewSceneSetup bootstrap = NewSceneSetup.EmptyScene;
            if (!restorable)
            {
                Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
                Scene initial = SceneManager.GetSceneAt(0);
                Assert.That(initial.path, Is.Empty);
                Assert.That(initial.rootCount == 0 || IsDefaultTestBootstrap(initial), Is.True, DescribeRoots(initial));
                if (initial.rootCount != 0) bootstrap = NewSceneSetup.DefaultGameObjects;
            }
            bool warp = RadialGlobalRenderSystem.WarpEnabled;
            int enabled = Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled");
            int mask = Shader.GetGlobalInteger("_OmniRadialDiagnosticMask");
            Assert.That(warp && enabled == 0, Is.True, "既存の対数ON・診断無効状態を変更しません。");
            var backend = RadialBatchRendererRegistry.Mode;
            bool async = ShaderUtil.allowAsyncCompilation;
            var report = new PrimingReport();
            string directory = Path.Combine("TestResults", "DecalBrgDepthPriming", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(directory);
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            var materialStates = new Dictionary<Material, string>();
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                Scene opened = EditorSceneManager.OpenScene(report.scene, OpenSceneMode.Single);
                // 保存済みSceneは元のMaterialです。Radial版の写しへ差し替えて測ります（Sceneは保存しません）。
                DecalVerificationSceneBuilder.UseRadialCopies(opened);
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                double deadline = EditorApplication.timeSinceStartup + 10.0;
                while (EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(deadline));
                    yield return null;
                }
                Camera camera = ResolveCamera(opened);
                MeshRenderer floor = opened.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
                    .Single(item => item.name == DecalVerificationSceneBuilder.ReceiverName);
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                report.preparation = RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                RememberSingleShaderAsset(hashes, report.scene);
                foreach (string path in new[] {
                    "Assets/Omni/Verification/Generated/Rendering/RenderingRegression_ForwardRenderer.asset",
                    "Assets/Omni/Verification/Generated/Rendering/RenderingRegression_ForwardPlusRenderer.asset" })
                    RememberSingleShaderAsset(hashes, path);
                foreach (Material material in opened.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).SelectMany(item => item.sharedMaterials)
                    .Concat(opened.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true)).Select(item => item.material))
                    .Where(item => item != null).Distinct())
                {
                    materialStates.Add(material, EditorJsonUtility.ToJson(material));
                    RememberSingleShaderAsset(hashes, AssetDatabase.GetAssetPath(material));
                    RememberSingleShaderAsset(hashes, AssetDatabase.GetAssetPath(material.shader));
                }
                var renderer = camera.GetUniversalAdditionalCameraData().scriptableRenderer as UniversalRenderer;
                Assert.That(renderer, Is.Not.Null, "未知rendererでは比較しません。");
                DepthPrimingMode original = renderer.depthPrimingMode;
                report.originalMode = original.ToString();
                Assert.That(original, Is.EqualTo(DepthPrimingMode.Forced), "元の失敗fixtureと異なる設定です。");
                // 元UIテストの初回ONと同じ無変更更新境界。撮影間はyieldしません。
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
                yield return null;
                var modes = new[] { original, DepthPrimingMode.Disabled, original, DepthPrimingMode.Disabled };
                for (int index = 0; index < modes.Length; index++)
                {
                    Assert.That(camera.GetUniversalAdditionalCameraData().scriptableRenderer, Is.SameAs(renderer));
                    var frame = new PrimingFrame { mode = modes[index].ToString(), suppressed = floor.forceRenderingOff };
                    report.frames[index] = frame;
                    ReadPrimingCulling(camera, frame, before: true);
                    try
                    {
                        renderer.depthPrimingMode = modes[index];
                        using var capture = LightingVerificationCaptureService.CaptureHdr(camera, floor, directory,
                            index + "-" + modes[index], 256, 256, requireInputBuffers: true, captureRendererMask: false);
                        frame.observation = Observe(camera, true, capture);
                        for (int pixel = 0; pixel < capture.Pixels.Length; pixel++)
                        {
                            Color value = capture.Pixels[pixel];
                            if (!float.IsFinite(value.r) || !float.IsFinite(value.g) || !float.IsFinite(value.b) || !float.IsFinite(value.a))
                                frame.invalidColorPixels++;
                            bool depth = float.IsFinite(capture.DepthPixels[pixel].g) && IsVisibleDepth(capture.DepthPixels[pixel].g);
                            if (depth && IsSingleShaderFloor(value)) frame.floorColorAndDepthPixels++;
                            Color normal = capture.NormalPixels[pixel];
                            if (depth && float.IsFinite(normal.r) && float.IsFinite(normal.g) && float.IsFinite(normal.b) &&
                                Mathf.Abs(normal.r - 0.5f) + Mathf.Abs(normal.g - 0.5f) + Mathf.Abs(normal.b - 0.5f) > 0.1f)
                                frame.nonNeutralNormalPixels++;
                        }
                        ReadPrimingCulling(camera, frame, before: false);
                    }
                    finally
                    {
                        renderer.depthPrimingMode = original;
                        frame.rendererModeRestored = renderer.depthPrimingMode == original;
                        WritePrimingReport(directory, report);
                    }
                }
                bool[] visible = report.frames.Select(frame => frame.floorColorAndDepthPixels > 1024).ToArray();
                report.classification = visible.All(value => value) ? "not-reproduced-in-this-run" :
                    (!visible[0] && visible[1] && !visible[2] && visible[3]) ? "priming-path-dependent; exact-depth-vs-attachment-unresolved" :
                    !visible.Any(value => value) ? "not-recovered-by-disabling-priming" : "order-or-state-dependent; priming-alone-not-proven";
                foreach (PrimingFrame frame in report.frames)
                {
                    Assert.That(frame.generationBefore, Is.EqualTo(report.frames[0].generationBefore));
                    Assert.That(frame.generationAfter, Is.EqualTo(frame.generationBefore));
                    Assert.That(frame.suppressed && frame.rendererModeRestored, Is.True);
                    Assert.That(frame.observation.hasSnapshot && frame.observation.radialActive, Is.True);
                    Assert.That(frame.observation.finiteDepthPixels, Is.EqualTo(256 * 256));
                    Assert.That(frame.observation.viewMatrix, Is.EqualTo(report.frames[0].observation.viewMatrix));
                    Assert.That(frame.observation.projectionMatrix, Is.EqualTo(report.frames[0].observation.projectionMatrix));
                    Assert.That(frame.observation.invalidDepthPixels + frame.invalidColorPixels, Is.Zero);
                }
                Assert.That(visible.All(value => value), Is.True,
                    "最初の描画欠落を後の成功で置換しません: " + report.classification + " / " + directory);
                report.status = "all-four-draws-present; no-causal-fix-established";
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = async;
                try
                {
                    report.globalsUnchanged = RadialGlobalRenderSystem.WarpEnabled == warp &&
                        Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled") == enabled && Shader.GetGlobalInteger("_OmniRadialDiagnosticMask") == mask;
                    report.assetsUnchanged = hashes.All(item => File.Exists(item.Key) && SingleShaderFileHash(item.Key) == item.Value) &&
                        materialStates.All(item => item.Key != null && EditorJsonUtility.ToJson(item.Key) == item.Value);
                }
                finally
                {
                    try
                    {
                        RadialSceneBatchRendererService.SetMode(backend);
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                        report.backendRestored = RadialBatchRendererRegistry.Mode == backend;
                    }
                    finally
                    {
                        try
                        {
                            if (restorable)
                            {
                                EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                                report.sceneSetupRestored = SameSetup(originalSetup, EditorSceneManager.GetSceneManagerSetup());
                            }
                            else
                            {
                                Scene restored = EditorSceneManager.NewScene(bootstrap, NewSceneMode.Single);
                                report.sceneSetupRestored = SceneManager.sceneCount == 1 && !restored.isDirty &&
                                    (bootstrap == NewSceneSetup.EmptyScene ? restored.rootCount == 0 : IsDefaultTestBootstrap(restored));
                            }
                        }
                        finally { WritePrimingReport(directory, report); }
                    }
                }
            }
            Assert.That(report.globalsUnchanged && report.assetsUnchanged && report.backendRestored && report.sceneSetupRestored, Is.True);
        }

        private static void ReadPrimingCulling(Camera camera, PrimingFrame frame, bool before)
        {
            MethodInfo method = typeof(RadialSceneBatchRendererService).GetMethod("TryGetCameraCullingDiagnosticsForView", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            object[] args = { RadialBatchViewKey.FromCamera(camera), 0, 0, 0 };
            bool found = (bool)method.Invoke(null, args);
            if (before)
            {
                frame.generationBefore = RadialSceneBatchRendererService.BackendGeneration;
                frame.hasCullingBefore = found;
                frame.sequenceBefore = (int)args[1];
            }
            else
            {
                frame.generationAfter = RadialSceneBatchRendererService.BackendGeneration;
                frame.hasCullingAfter = found;
                frame.sequenceAfter = (int)args[1];
                frame.visible = (int)args[2];
                frame.commands = (int)args[3];
            }
        }

        private static void WritePrimingReport(string directory, PrimingReport report) =>
            File.WriteAllText(Path.Combine(directory, "depth-priming.json"), JsonUtility.ToJson(report, true));

        private static Camera ResolveCamera(Scene scene)
        {
            DepthVerificationController depth = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<DepthVerificationController>(true))
                .FirstOrDefault();
            if (depth != null) return depth.ReferenceCamera;
            LightingVerificationController lighting = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<LightingVerificationController>(true))
                .FirstOrDefault();
            if (lighting != null) return lighting.CaptureCamera;
            Camera[] cameras = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Where(camera => camera.enabled && camera.gameObject.activeInHierarchy &&
                    camera.GetComponent<RadialCamera>() != null && camera.GetComponent<RadialCamera>().enabled)
                .ToArray();
            Assert.That(cameras.Length, Is.EqualTo(1), "Isolation の対象 Radial Camera が一意ではありません。");
            return cameras[0];
        }

        private static Observation Observe(Camera camera, bool requested,
            LightingVerificationCaptureService.Capture capture)
        {
            var result = new Observation
            {
                requestedWarp = requested,
                hasSnapshot = capture.HasRadialSnapshot,
                radialActive = capture.RadialActive,
                gpuMode = capture.RadialGpuFrame.Mode,
                cameraNear = capture.CameraNearClipPlane,
                cameraFar = capture.CameraFarClipPlane,
                cameraName = camera.name,
                cameraEntityId = camera.GetEntityId().ToString(),
                backend = Omni.BatchRendering.RadialBatchRendererRegistry.Mode.ToString(),
                backendGeneration = RadialSceneBatchRendererService.BackendGeneration,
                residentInstances = RadialSceneBatchRendererService.ResidentInstanceCount,
                cameraPosition = capture.CameraPosition,
                viewMatrix = capture.ViewMatrix,
                projectionMatrix = capture.ProjectionMatrix,
            };
            foreach (Color value in capture.DepthPixels)
            {
                float raw = value.g;
                if (!float.IsFinite(raw)) { result.invalidDepthPixels++; continue; }
                result.finiteDepthPixels++;
                if (IsVisibleDepth(raw))
                    result.visibleDepthPixels++;
            }
            return result;
        }

        private static bool IsVisibleDepth(float raw) =>
            SystemInfo.usesReversedZBuffer ? raw > 1e-7f : raw < 1f - 1e-7f;

        private static bool IsDefaultTestBootstrap(Scene scene)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            if (roots.Length != 2 || scene.isDirty || scene.path.Length != 0) return false;
            GameObject camera = roots.SingleOrDefault(root => root.name == "Main Camera" && root.GetComponent<Camera>() != null);
            GameObject light = roots.SingleOrDefault(root => root.name == "Directional Light" && root.GetComponent<Light>() != null);
            if (camera == null || light == null || camera == light ||
                !camera.activeSelf || !light.activeSelf || camera.transform.childCount != 0 || light.transform.childCount != 0 ||
                light.GetComponent<Light>().type != LightType.Directional) return false;
            return camera.GetComponents<Component>().All(component => component != null &&
                       (component is Transform || component is Camera || component is AudioListener ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData")) &&
                   light.GetComponents<Component>().All(component => component != null &&
                       (component is Transform || component is Light ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalLightData"));
        }

        private static string DescribeRoots(Scene scene) => string.Join("; ", scene.GetRootGameObjects()
            .Select(root => root.name + " hideFlags=" + root.hideFlags + " components=[" +
                string.Join(",", root.GetComponents<Component>().Select(component => component == null ? "missing" : component.GetType().FullName)) + "]"));

        private static bool SameSetup(SceneSetup[] before, SceneSetup[] after)
        {
            if (before.Length != after.Length) return false;
            for (int index = 0; index < before.Length; index++)
                if (before[index].path != after[index].path || before[index].isActive != after[index].isActive ||
                    before[index].isLoaded != after[index].isLoaded) return false;
            return true;
        }

        private static bool IsSingleShaderFloor(Color color) =>
            (color.r > 0.03f && color.r > color.g * 2f && color.r > color.b * 2f) ||
            (color.g > 0.03f && color.g > color.r * 2f && color.g > color.b * 2f);

        private static void RememberSingleShaderAsset(Dictionary<string, string> hashes, string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            hashes[path] = SingleShaderFileHash(path);
            if (File.Exists(path + ".meta")) hashes[path + ".meta"] = SingleShaderFileHash(path + ".meta");
        }

        private static string SingleShaderFileHash(string path)
        {
            using SHA256 hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(path))).Replace("-", string.Empty);
        }
    }
}
