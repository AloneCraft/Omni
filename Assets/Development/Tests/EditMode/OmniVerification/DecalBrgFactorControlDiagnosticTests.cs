using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Editor.BatchRendering;
using Omni.Editor.Overlay;
using Omni.Logical;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Tests
{
    /// <summary>Functions/Decal の BRG 初回色欠落を、失敗時と同じ解像度で一因子ずつ調べます。</summary>
    public sealed class DecalBrgFactorControlDiagnosticTests
    {
        [Test]
        public void Culling_OverlayOnOffOn() =>
            new DecalVerificationSceneTests().DiagnoseBrgFactorControl(culling: true);

        [Test]
        public void DepthPriming_ForcedDisabledForced() =>
            new DecalVerificationSceneTests().DiagnoseBrgFactorControl(culling: false);
    }

    public sealed partial class DecalVerificationSceneTests
    {
        [Serializable]
        private sealed class FactorControlFrame
        {
            public string label;
            public bool cullingEnabled;
            public string depthPriming;
            public BrgRebuildState before, after;
            public BrgImageSignal mainImage;
        }

        [Serializable]
        private sealed class FactorControlReport
        {
            public string scope = "Diagnostic only: the same Forward/origin/BRG/Projector-OFF/Step-1 fixture and 960x540 SingleCameraRequest as BrgRebuild. Independent GPU ID draw occurs only after all three main images. A test pass is not a product acceptance.";
            public string factor, scene = DecalVerificationSceneBuilder.ScenePath;
            public string preparation, classification = "not-captured", status = "diagnostic-not-passed";
            public string sceneAssetHashBefore, sceneAssetHashAfter;
            public string rendererAssetHashBefore, rendererAssetHashAfter;
            public FactorControlFrame[] frames = new FactorControlFrame[3];
            public int finalIndependentIdPixels;
            public bool firstDrawDisappearanceReproduced, sceneSetupRestored, backendRestored;
            public bool warpRestored, cullingRestored, sessionRestored, primingRestored;
            public bool asyncCompilationRestored, sourceAssetsUnchanged;
        }

        /// <summary>同じ失敗fixtureで Overlay カリングまたは Depth Priming だけを往復させます。</summary>
        internal void DiagnoseBrgFactorControl(bool culling)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False, "未保存 Scene は閉じません。");
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            bool savedSetup = setup.Any(item => item.isLoaded && item.isActive && !string.IsNullOrEmpty(item.path));
            NewSceneSetup bootstrapSetup = NewSceneSetup.EmptyScene;
            if (!savedSetup)
            {
                Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
                Scene bootstrap = SceneManager.GetSceneAt(0);
                Assert.That(bootstrap.path, Is.Empty);
                Assert.That(bootstrap.rootCount == 0 || IsFactorTestBootstrap(bootstrap), Is.True,
                    "未知の未保存 Scene は閉じません。");
                if (bootstrap.rootCount != 0) bootstrapSetup = NewSceneSetup.DefaultGameObjects;
            }

            RadialSceneBatchBackendMode originalBackend = RadialBatchRendererRegistry.Mode;
            bool originalWarp = RadialGlobalRenderSystem.WarpEnabled;
            bool originalCulling = OmniCullingDebug.UseCulling;
            bool originalSessionCulling = SessionState.GetBool("Omni.Debug.UseCulling", true);
            bool originalAsyncCompilation = ShaderUtil.allowAsyncCompilation;
            Assert.That(originalCulling && originalSessionCulling, Is.True,
                "Overlay のカリング ON を初回対照とします。現在の OFF 状態は上書きしません。");

            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalBrgFactorControl",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + (culling ? "-culling" : "-priming")));
            Directory.CreateDirectory(directory);
            var report = new FactorControlReport { factor = culling ? "Overlay UseCulling" : "DepthPrimingMode" };
            const string rendererAsset = "Assets/Omni/Verification/Generated/Rendering/RenderingRegression_ForwardRenderer.asset";
            report.sceneAssetHashBefore = FileHash(report.scene);
            report.rendererAssetHashBefore = FileHash(rendererAsset);
            UniversalRenderer runtimeRenderer = null;
            DepthPrimingMode originalPriming = DepthPrimingMode.Forced;
            bool primingCaptured = false;
            try
            {
                // BrgRebuild の初回条件を維持し、ID/DepthOnly の独立描画を先行させません。
                ShaderUtil.allowAsyncCompilation = false;
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(report.scene, OpenSceneMode.Single);
                // 保存済みSceneは元のMaterialです。Radial版の写しへ差し替えて測ります（Sceneは保存しません）。
                DecalVerificationSceneBuilder.UseRadialCopies(scene);
                report.preparation = RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                Find<DecalProjector>(scene, DecalVerificationSceneBuilder.ProjectorName).enabled = false;
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera,
                    RenderingRegressionRenderingMode.Forward, out string reason), Is.True, reason);
                camera.enabled = true;
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                radial.mode = RadialMode.SmoothLinearLog;
                radial.autoRadialScale = false;
                radial.octaveStep = 1f;

                for (int index = 0; index < report.frames.Length; index++)
                {
                    bool useCulling = !culling || index != 1;
                    if (culling && index != 0) ApplyOverlayCulling(useCulling);
                    if (!culling && index == 1)
                    {
                        // 元の失敗テストは初回前に runtime renderer を取得しない。
                        // getter 自体の初期化効果を初回画像へ持ち込まない。
                        runtimeRenderer = camera.GetUniversalAdditionalCameraData().scriptableRenderer as UniversalRenderer;
                        Assert.That(runtimeRenderer, Is.Not.Null);
                        originalPriming = runtimeRenderer.depthPrimingMode;
                        primingCaptured = true;
                        Assert.That(originalPriming, Is.EqualTo(DepthPrimingMode.Forced));
                        runtimeRenderer.depthPrimingMode = DepthPrimingMode.Disabled;
                    }
                    else if (!culling && index == 2)
                        runtimeRenderer.depthPrimingMode = originalPriming;
                    var frame = new FactorControlFrame
                    {
                        label = index == 0 ? "initial-on" : index == 1 ? "factor-off" : "return-on",
                        cullingEnabled = OmniCullingDebug.UseCulling,
                        depthPriming = runtimeRenderer != null
                            ? runtimeRenderer.depthPrimingMode.ToString() : "not-read-before-initial-render",
                        before = ReadBrgRebuildState(camera, receiver, $"before-{index}", false)
                    };
                    report.frames[index] = frame;
                    using var capture = CaptureWithShaderDiagnostics(camera, receiver, directory,
                        frame.label, captureRendererMask: false);
                    frame.mainImage = MeasureBrgImageSignal(capture);
                    frame.after = ReadBrgRebuildState(camera, receiver, $"after-{index}", false);
                    Assert.That(capture.Width, Is.EqualTo(960));
                    Assert.That(capture.Height, Is.EqualTo(540));
                    Assert.That(frame.after.active && frame.after.receiverSuppressed, Is.True,
                        "実床は BRG 所有でなければなりません。");
                }

                // この独立描画を途中へ挟むと、次の主画像への観測干渉を切り分けられません。
                bool[] idMask = LightingVerificationCaptureService.CaptureRendererGpuMask(
                    camera, new[] { receiver }, directory, "after-three-main-images", 960, 540);
                report.finalIndependentIdPixels = idMask.Count(value => value);
                BrgImageSignal initial = report.frames[0].mainImage;
                BrgImageSignal disabled = report.frames[1].mainImage;
                BrgImageSignal returned = report.frames[2].mainImage;
                report.firstDrawDisappearanceReproduced = initial.red == 0 && initial.green == 0;
                bool middleVisible = disabled.red > 1024 && disabled.green > 1024;
                bool returnMissing = returned.red == 0 && returned.green == 0;
                report.classification = !report.firstDrawDisappearanceReproduced
                    ? "baseline-not-reproduced; factor-causality-undetermined"
                    : middleVisible && returnMissing
                        ? "factor-toggle-correlated; renderer-path-mechanism-unresolved"
                        : middleVisible
                            ? "factor-off-recovered-but-return-also-visible; order-effect-not-excluded"
                            : "factor-off-did-not-recover-main-color";
                report.status = "three-main-images-and-late-id-captured; see-classification";
                Assert.That(report.finalIndependentIdPixels, Is.GreaterThan(4096));
            }
            finally
            {
                try
                {
                    if (primingCaptured && runtimeRenderer != null)
                    {
                        runtimeRenderer.depthPrimingMode = originalPriming;
                        report.primingRestored = runtimeRenderer.depthPrimingMode == originalPriming;
                    }
                    else report.primingRestored = !primingCaptured;
                    if (culling && OmniCullingDebug.UseCulling != originalCulling)
                        ApplyOverlayCulling(originalCulling);
                    report.cullingRestored = OmniCullingDebug.UseCulling == originalCulling;
                    report.sessionRestored = SessionState.GetBool("Omni.Debug.UseCulling", true) == originalSessionCulling;
                    ShaderUtil.allowAsyncCompilation = originalAsyncCompilation;
                    report.asyncCompilationRestored = ShaderUtil.allowAsyncCompilation == originalAsyncCompilation;
                    RadialGlobalRenderSystem.WarpEnabled = originalWarp;
                    report.warpRestored = RadialGlobalRenderSystem.WarpEnabled == originalWarp;
                    if (savedSetup) EditorSceneManager.RestoreSceneManagerSetup(setup);
                    else EditorSceneManager.NewScene(bootstrapSetup, NewSceneMode.Single);
                    SceneSetup[] restoredSetup = EditorSceneManager.GetSceneManagerSetup();
                    report.sceneSetupRestored = savedSetup
                        ? SameSceneSetup(setup, restoredSetup)
                        : SceneManager.sceneCount == 1 && !SceneManager.GetSceneAt(0).isDirty &&
                          (bootstrapSetup == NewSceneSetup.EmptyScene
                              ? SceneManager.GetSceneAt(0).rootCount == 0
                              : IsFactorTestBootstrap(SceneManager.GetSceneAt(0)));
                }
                finally
                {
                    RadialSceneBatchRendererService.SetMode(originalBackend);
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    report.backendRestored = RadialBatchRendererRegistry.Mode == originalBackend;
                    report.sceneAssetHashAfter = FileHash(report.scene);
                    report.rendererAssetHashAfter = FileHash(rendererAsset);
                    report.sourceAssetsUnchanged = report.sceneAssetHashBefore == report.sceneAssetHashAfter &&
                        report.rendererAssetHashBefore == report.rendererAssetHashAfter;
                    File.WriteAllText(Path.Combine(directory, "factor-control.json"), JsonUtility.ToJson(report, true));
                    TestContext.WriteLine(directory + " / " + report.classification);
                }
            }
            Assert.That(report.sceneSetupRestored && report.backendRestored && report.warpRestored &&
                report.cullingRestored && report.sessionRestored && report.primingRestored &&
                report.asyncCompilationRestored && report.sourceAssetsUnchanged, Is.True,
                "診断は元の Editor・asset 状態を完全復元する必要があります。");
        }

        private static void ApplyOverlayCulling(bool enabled)
        {
            MethodInfo method = typeof(OmniDebugOverlay).GetMethod("ApplyUseCulling",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "Overlay の実際の切替経路が必要です。");
            method.Invoke(null, new object[] { enabled });
            Assert.That(OmniCullingDebug.UseCulling, Is.EqualTo(enabled));
            Assert.That(SessionState.GetBool("Omni.Debug.UseCulling", !enabled), Is.EqualTo(enabled));
        }

        private static bool SameSceneSetup(SceneSetup[] before, SceneSetup[] after) =>
            before.Length == after.Length && !before.Where((item, index) =>
                item.path != after[index].path || item.isLoaded != after[index].isLoaded ||
                item.isActive != after[index].isActive).Any();

        private static bool IsFactorTestBootstrap(Scene scene)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            if (roots.Length != 2 || scene.isDirty || !string.IsNullOrEmpty(scene.path)) return false;
            GameObject camera = roots.SingleOrDefault(root =>
                root.name == "Main Camera" && root.GetComponent<Camera>() != null);
            GameObject light = roots.SingleOrDefault(root =>
                root.name == "Directional Light" && root.GetComponent<Light>() != null);
            if (camera == null || light == null || !camera.activeSelf || !light.activeSelf ||
                camera.transform.childCount != 0 || light.transform.childCount != 0 ||
                light.GetComponent<Light>().type != LightType.Directional) return false;
            return camera.GetComponents<Component>().All(component => component != null &&
                       (component is UnityEngine.Transform || component is Camera || component is AudioListener ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData")) &&
                   light.GetComponents<Component>().All(component => component != null &&
                       (component is UnityEngine.Transform || component is Light ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalLightData"));
        }

        private static string FileHash(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
        }
    }
}
