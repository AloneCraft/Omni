using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// Depth / Isolation / Lighting の実 Camera で、全体 ON/OFF/ON が packet と可視 depth に届くことを検証します。
    /// 設定が届くことの受入であり、任意 Shader OFF や ON/OFF 間の画像不変を要求するテストではありません。
    /// </summary>
    public sealed partial class FunctionsShaderComparisonGpuTests
    {
        [UnityTest]
        public IEnumerator Depth_GlobalWarpRoundTripReachesRealDraw() => Compare(
            "Assets/Omni/Verification/Functions/Depth/D03_DepthPrimingPasses.unity", "Depth");

        [UnityTest]
        public IEnumerator Isolation_GlobalWarpRoundTripReachesRealDraw() => Compare(
            "Assets/Omni/Verification/Functions/Isolation/Omni_Test_RenderBuffers.unity", "Isolation-Standard");

        [UnityTest]
        public IEnumerator IsolationNano_OffMayClipButRoundTripRestoresRealDraw() => Compare(
            "Assets/Omni/Verification/Functions/Isolation/Omni_Test_ScaleProjection.unity", "Isolation-Nano",
            allowClearWhenOff: true);

        [UnityTest]
        public IEnumerator Lighting_GlobalWarpRoundTripReachesRealDraw() => Compare(
            "Assets/Omni/Verification/Functions/Lighting/RealtimeShadows.unity", "Lighting");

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
        private sealed class Report
        {
            public string scene;
            public string scope = "Global warp ON/OFF/ON packet and non-clear depth; not image invariance or per-shader acceptance.";
            public Observation[] stages = new Observation[3];
            public bool globalsRestored;
            public bool sceneSetupRestored;
            public bool restoredEmptyTestScene;
            public string originalUnsavedTestSceneSetup;
            public bool offMayBeClear;
            public string sceneBrgPreparation;
            public int returnDepthMaskDisagreement;
            public float returnMaximumRawDepthDifference;
        }

        private static IEnumerator Compare(string scenePath, string label, bool allowClearWhenOff = false)
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                Assert.That(scene.isDirty, Is.False,
                    "未保存 Scene を閉じません。先に保存または中止してください: " + scene.path);
            }
            SceneSetup[] originalSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restorableSetup = originalSetup.Length > 0 &&
                originalSetup.Any(item => item.isLoaded && item.isActive && !string.IsNullOrEmpty(item.path));
            NewSceneSetup unsavedSetup = NewSceneSetup.EmptyScene;
            if (!restorableSetup)
            {
                Assert.That(SceneManager.sceneCount, Is.LessThanOrEqualTo(1),
                    "復元不能な複数の未保存Sceneは閉じません。");
                if (SceneManager.sceneCount == 1)
                {
                    Scene initial = SceneManager.GetSceneAt(0);
                    Assert.That(initial.path, Is.Empty, "復元不能な既存Sceneは閉じません。");
                    if (initial.rootCount != 0)
                    {
                        // UTF TaskList/CreateBootstrapSceneTaskはEditMode実行前にDefaultGameObjectsを作ります。
                        // 任意の未保存Sceneは許可せず、実行中fixtureと既知のCamera/Light構成だけを許可します。
                        Assert.That(TestContext.CurrentContext.Test.ClassName,
                            Is.EqualTo(typeof(FunctionsShaderComparisonGpuTests).FullName));
                        Assert.That(IsDefaultTestBootstrap(initial), Is.True,
                            "未知の未保存Sceneのオブジェクトは破棄しません: " + DescribeRoots(initial));
                        unsavedSetup = NewSceneSetup.DefaultGameObjects;
                    }
                }
            }
            bool originalWarp = RadialGlobalRenderSystem.WarpEnabled;
            int enabledId = Shader.PropertyToID("_OmniRadialDiagnosticEnabled");
            int maskId = Shader.PropertyToID("_OmniRadialDiagnosticMask");
            int originalEnabled = Shader.GetGlobalInteger(enabledId);
            int originalMask = Shader.GetGlobalInteger(maskId);
            bool originalAsync = ShaderUtil.allowAsyncCompilation;
            string directory = Path.Combine("TestResults", "FunctionsShaderComparison",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + label);
            Directory.CreateDirectory(directory);
            var report = new Report
            {
                scene = scenePath, offMayBeClear = allowClearWhenOff,
                originalUnsavedTestSceneSetup = restorableSetup ? "not-applicable" : unsavedSetup.ToString()
            };
            FunctionsShaderComparisonSession session = null;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                Scene opened = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                double deadline = EditorApplication.timeSinceStartup + 10.0;
                while (EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(deadline),
                        "Scene を開いた後、有限時間内に Editor が安定しませんでした。");
                    yield return null;
                }

                Camera camera = ResolveCamera(opened);
                Assert.That(camera, Is.Not.Null, scenePath + " に実描画対象 Camera がありません。");
                Assert.That(camera.GetComponent<RadialCamera>(), Is.Not.Null);
                Assert.That(camera.GetComponent<RadialCamera>().enabled, Is.True);
                Renderer target = opened.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .FirstOrDefault(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy);
                Assert.That(target, Is.Not.Null,
                    "背景だけを検証しないため、Scene 内の実 Renderer を要求します。");

                // Scene openで予約されたsidecar/manifestを初回画像より前の明示的な準備境界で確定します。
                // 画像失敗後の再試行や、各ON/OFFでの再構築は行いません。
                report.sceneBrgPreparation = RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;

                session = new FunctionsShaderComparisonSession();
                bool[] states = { true, false, true };
                float[] initialRawDepth = null;
                for (int index = 0; index < states.Length; index++)
                {
                    session.SetLogarithmic(states[index]);
                    EditorApplication.QueuePlayerLoopUpdate();
                    SceneView.RepaintAll();
                    yield return null;
                    // 現 CaptureHdr は null target を拒否する。mask=false のため target を使う独立 ID draw は行わない。
                    using var capture = LightingVerificationCaptureService.CaptureHdr(
                        camera, target, directory, index + (states[index] ? "-on" : "-off"),
                        256, 256, requireInputBuffers: true, captureRendererMask: false);
                    Observation observation = Observe(camera, states[index], capture);
                    report.stages[index] = observation;
                    if (index == 0)
                        initialRawDepth = capture.DepthPixels.Select(pixel => pixel.g).ToArray();
                    else if (index == 2)
                    {
                        for (int pixel = 0; pixel < initialRawDepth.Length; pixel++)
                        {
                            float current = capture.DepthPixels[pixel].g;
                            if (IsVisibleDepth(initialRawDepth[pixel]) != IsVisibleDepth(current))
                                report.returnDepthMaskDisagreement++;
                            report.returnMaximumRawDepthDifference = Mathf.Max(report.returnMaximumRawDepthDifference,
                                Mathf.Abs(initialRawDepth[pixel] - current));
                        }
                    }
                    WriteReport(directory, report);
                    Assert.That(observation.hasSnapshot, Is.True, "対象 Camera の packet がありません。");
                    Assert.That(observation.radialActive, Is.EqualTo(states[index]),
                        "session 設定が本描画の Camera snapshot へ届いていません。");
                    Assert.That(observation.gpuMode < 0f, Is.EqualTo(!states[index]),
                        "全体 OFF は identity GPU frame、ON は元の対数 mode が必要です。");
                    Assert.That(observation.invalidDepthPixels, Is.Zero);
                    Assert.That(observation.finiteDepthPixels, Is.EqualTo(256 * 256));
                    // nano fixture は約1e-7mなので、標準投影ではnearより手前に全体が入ることがあります。
                    // OFFの全有限depthとidentity packetは必須。復帰ONを含む実描画は省略しません。
                    if (states[index] || !allowClearWhenOff)
                        Assert.That(observation.visibleDepthPixels, Is.GreaterThan(32),
                            "実 depth が背景だけです。packet 設定だけを描画成功の証拠にしません。");
                    if (index == 2)
                    {
                        Assert.That(report.returnDepthMaskDisagreement, Is.Zero,
                            "ONへ戻した後の可視形状が開始時と異なります。初期化・復元・描画を分離して調査してください。");
                        Assert.That(report.returnMaximumRawDepthDifference, Is.LessThanOrEqualTo(1e-5f),
                            "同じON状態へ戻した後のraw depthが復帰していません。");
                    }
                }
            }
            finally
            {
                try
                {
                    session?.Dispose();
                    report.globalsRestored = RadialGlobalRenderSystem.WarpEnabled == originalWarp &&
                        Shader.GetGlobalInteger(enabledId) == originalEnabled &&
                        Shader.GetGlobalInteger(maskId) == originalMask;
                }
                finally
                {
                    ShaderUtil.allowAsyncCompilation = originalAsync;
                    try
                    {
                        if (restorableSetup)
                        {
                            EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                            report.sceneSetupRestored = SameSetup(originalSetup, EditorSceneManager.GetSceneManagerSetup());
                        }
                        else
                        {
                            // Unity Test Runnerの空の開始SceneはRestoreSceneManagerSetupが受理しません。
                            Scene restored = EditorSceneManager.NewScene(unsavedSetup, NewSceneMode.Single);
                            report.sceneSetupRestored = SceneManager.sceneCount == 1 && restored.IsValid() &&
                                restored.isLoaded && restored.path.Length == 0 && !restored.isDirty &&
                                (unsavedSetup == NewSceneSetup.EmptyScene ? restored.rootCount == 0 : IsDefaultTestBootstrap(restored));
                            report.restoredEmptyTestScene = report.sceneSetupRestored && unsavedSetup == NewSceneSetup.EmptyScene;
                        }
                    }
                    finally { WriteReport(directory, report); }
                }
            }
            Assert.That(report.globalsRestored, Is.True, "開始前の global 設定を完全復元できていません。");
            Assert.That(report.sceneSetupRestored, Is.True, "開始前の Scene setup を復元できていません。");
        }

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

        private static void WriteReport(string directory, Report report) =>
            File.WriteAllText(Path.Combine(directory, "comparison.json"), JsonUtility.ToJson(report, true));
    }
}
