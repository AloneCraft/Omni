using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// Graph再importの有無と描画入口・backendごとに、最初のCamera描画を独立して観測します。
    /// この診断だけでimportが色欠落の原因とは断定しません。
    /// テスト成功は色の受入合格を意味せず、report.jsonに描画結果と復元状態を残します。
    /// </summary>
    public sealed class DecalBrgFirstDrawAfterImportDiagnosticTests
    {
        [Test] public void TmpImport_BrgSingle() => Run("tmp", "brg-single");
        [Test] public void TmpImport_BrgStandard() => Run("tmp", "brg-standard");
        [Test] public void TmpImport_LegacySingle() => Run("tmp", "legacy-single");
        [Test] public void CheckerImport_BrgSingle() => Run("checker", "brg-single");
        [Test] public void CheckerImport_BrgStandard() => Run("checker", "brg-standard");
        [Test] public void CheckerImport_LegacySingle() => Run("checker", "legacy-single");
        [Test] public void NoImport_BrgSingle() => Run("none", "brg-single");
        [Test] public void NoImport_BrgStandard() => Run("none", "brg-standard");
        [Test] public void NoImport_LegacySingle() => Run("none", "legacy-single");
        [Test] public void NoImport_ProjectorOff_BrgSingle() => Run("none", "brg-single", false);
        [Test] public void NoImport_ProjectorOffNoRebuild_BrgSingle() =>
            Run("none", "brg-single", projectorEnabled: false, explicitRebuild: false);

        private static void Run(string trigger, string route, bool projectorEnabled = true,
            bool explicitRebuild = true)
        {
            var helper = new DecalVerificationSceneTests();
            helper.UseSynchronousShaderCompilationForMeasurements();
            try { helper.RunFirstDrawAfterImportDiagnostic(trigger, route,
                projectorEnabled, explicitRebuild); }
            finally { helper.RestoreShaderCompilationState(); }
        }
    }

    public sealed partial class DecalVerificationSceneTests
    {
        [Serializable]
        private sealed class FirstDrawAfterImportReport
        {
            public string trigger, route, captureRequest, result, error, scenePath;
            public string cameraEntityId, receiverMaterialPath, receiverShaderPath, projectorMaterialPath;
            public string[] importedGraphPaths, graphGuidsBefore, graphGuidsAfter;
            public bool captured, assetsUnchanged, sceneRestored, backendRestored, warpRestored;
            public bool importPerformed;
            public bool firstRequestedDraw;
            public bool brgActiveBefore, receiverSuppressedBefore, receiverSuppressedAfter;
            public bool cameraEnabled, projectorEnabled, shaderSupported, shaderHasError;
            public bool postCaptureResidentReadback;
            public bool explicitRebuildAfterCameraEnabled;
            public int backendGenerationBeforeImport, backendGenerationAfterImport, backendGenerationAfterCapture;
            public int editorUpdatesDuringImportAndCapture, cameraBeginsBeforeCapture, cameraEndsBeforeCapture;
            public int cameraBeginsDuringCapture, cameraEndsDuringCapture, otherCameraBegins;
            public int idPixels, redPixels, greenPixels, cyanPixels, magentaPixels;
            public BrgImageSignal image;
            public BrgRebuildState brgBefore;
            public BrgRebuildState brgAfter;
        }

        internal void RunFirstDrawAfterImportDiagnostic(string trigger, string route,
            bool projectorEnabled = true, bool explicitRebuild = true)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False,
                    "未保存Sceneを閉じて診断しません。");

            SceneSetup[] originalSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restorable = originalSetup.Any(item => item.isLoaded && item.isActive &&
                !string.IsNullOrEmpty(item.path));
            NewSceneSetup bootstrap = NewSceneSetup.EmptyScene;
            if (!restorable)
            {
                Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
                Scene initial = SceneManager.GetSceneAt(0);
                Assert.That(initial.path, Is.Empty);
                GameObject[] roots = initial.GetRootGameObjects();
                bool defaults = roots.Length == 2 &&
                    roots.Count(item => item.name == "Main Camera" && item.GetComponent<Camera>() != null) == 1 &&
                    roots.Count(item => item.name == "Directional Light" && item.GetComponent<Light>() != null) == 1 &&
                    roots.All(item => item.transform.childCount == 0 &&
                        item.GetComponents<Component>().All(component => component is Transform ||
                            component is Camera || component is AudioListener || component is Light ||
                            component.GetType().FullName ==
                                "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData" ||
                            component.GetType().FullName ==
                                "UnityEngine.Rendering.Universal.UniversalAdditionalLightData"));
                Assert.That(roots.Length == 0 || defaults, Is.True,
                    "未知の未保存Sceneを破棄しません。");
                if (defaults) bootstrap = NewSceneSetup.DefaultGameObjects;
            }

            RadialSceneBatchBackendMode originalBackend = RadialBatchRendererRegistry.Mode;
            bool originalWarp = RadialGlobalRenderSystem.WarpEnabled;
            bool previousStandardRequest = useStandardCameraRenderRequest;
            bool previousPngOnly = surfaceInputsPngOnly;
            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + trigger + "-" + route +
                (projectorEnabled ? "" : "-projector-off") +
                (explicitRebuild ? "" : "-no-rebuild");
            string directory = Path.GetFullPath(Path.Combine(
                "TestResults", "DecalBrgFirstDrawAfterImport", runId));
            Directory.CreateDirectory(directory);
            var report = new FirstDrawAfterImportReport
            {
                trigger = trigger,
                route = route,
                captureRequest = route == "brg-standard" ? "StandardRequest" : "SingleCameraRequest",
                explicitRebuildAfterCameraEnabled = explicitRebuild,
                result = "capture-pending"
            };
            // 生成したGraphは追跡しない生成物なので、取り込む前に用意する。
            if (trigger == "checker")
                DecalVerificationSceneBuilder.RadialVersionOf(AssetDatabase.LoadAssetAtPath<Material>(
                    DecalVerificationSceneBuilder.CheckerMaterialPath));
            string[] graphPaths = trigger switch
            {
                "tmp" => new[]
                {
                    "Assets/Radial/User/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph",
                    "Assets/Radial/User/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph"
                },
                "checker" => new[] { RadialMaterialConverter.GetOmniOutputPath(
                    AssetDatabase.GetAssetPath(AssetDatabase.LoadAssetAtPath<Material>(
                        DecalVerificationSceneBuilder.CheckerMaterialPath).shader)) },
                "none" => Array.Empty<string>(),
                _ => throw new ArgumentOutOfRangeException(nameof(trigger), trigger, null)
            };
            report.importedGraphPaths = graphPaths;
            report.importPerformed = graphPaths.Length != 0;
            var graphBytes = new List<byte[]>();
            var metaBytes = new List<byte[]>();
            report.graphGuidsBefore = new string[graphPaths.Length];
            for (int index = 0; index < graphPaths.Length; index++)
            {
                Assert.That(File.Exists(graphPaths[index]), Is.True, graphPaths[index]);
                Assert.That(File.Exists(graphPaths[index] + ".meta"), Is.True, graphPaths[index] + ".meta");
                graphBytes.Add(File.ReadAllBytes(graphPaths[index]));
                metaBytes.Add(File.ReadAllBytes(graphPaths[index] + ".meta"));
                report.graphGuidsBefore[index] = AssetDatabase.AssetPathToGUID(graphPaths[index]);
            }

            Camera camera = null;
            Renderer receiver = null;
            int editorUpdates = 0;
            int cameraBegins = 0;
            int cameraEnds = 0;
            int otherCameraBegins = 0;
            bool observing = false;
            void OnUpdate() { if (observing) editorUpdates++; }
            void OnBeginCamera(ScriptableRenderContext _, Camera rendered)
            {
                if (!observing) return;
                if (rendered == camera) cameraBegins++;
                else otherCameraBegins++;
            }
            void OnEndCamera(ScriptableRenderContext _, Camera rendered)
            {
                if (observing && rendered == camera) cameraEnds++;
            }

            EditorApplication.update += OnUpdate;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
            try
            {
                bool brg = route != "legacy-single";
                Assert.That(trigger == "tmp" || trigger == "checker" || trigger == "none", Is.True);
                Assert.That(route == "brg-single" || route == "brg-standard" ||
                    route == "legacy-single", Is.True);
                if (!explicitRebuild)
                    Assert.That(trigger == "none" && route == "brg-single" && !projectorEnabled,
                        Is.True, "No-rebuild control must differ from the projector-off arm only by rebuild.");
                // 公式Checkerと同じ準備順: backend選択→Scene open→sidecar準備→
                // renderer選択→Camera有効化→RequestRebuild。各armでimportだけ直前に追加する。
                RadialSceneBatchRendererService.SetMode(brg
                    ? RadialSceneBatchBackendMode.BatchRendererGroup
                    : RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(
                    DecalVerificationSceneBuilder.ScenePath, OpenSceneMode.Single);
                // 保存済みSceneは元のMaterialです。Radial版の写しへ差し替えて測ります（Sceneは保存しません）。
                DecalVerificationSceneBuilder.UseRadialCopies(scene);
                report.scenePath = scene.path;
                string preparation = null;
                if (brg)
                {
                    preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                        .PrepareLoadedSceneSidecarsForAutomation();
                    Assert.That(RadialSceneBatchRendererService.IsActive, Is.True, preparation);
                }
                camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                DecalProjector projector = Find<DecalProjector>(scene,
                    DecalVerificationSceneBuilder.ProjectorName);
                Assert.That(projector.material, Is.Not.Null);
                Assert.That(projector.enabled, Is.True);
                projector.enabled = projectorEnabled;
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera,
                    RenderingRegressionRenderingMode.Forward, out string reason), Is.True, reason);
                camera.enabled = brg;
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                Assert.That(radial, Is.Not.Null);
                radial.mode = RadialMode.SmoothLinearLog;
                radial.autoRadialScale = false;
                radial.octaveStep = 1f;
                report.cameraEntityId = EntityId.ToULong(camera.GetEntityId()).ToString();
                report.cameraEnabled = camera.enabled;
                report.projectorEnabled = projector.enabled;
                report.receiverMaterialPath = AssetDatabase.GetAssetPath(receiver.sharedMaterial);
                report.receiverShaderPath = AssetDatabase.GetAssetPath(receiver.sharedMaterial.shader);
                report.projectorMaterialPath = AssetDatabase.GetAssetPath(projector.material);
                if (brg)
                {
                    if (explicitRebuild)
                    {
                        RadialSceneBatchRendererService.RequestRebuild();
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                    }
                    Assert.That(RadialSceneBatchRendererService.IsActive, Is.True, preparation);
                    Assert.That(receiver.forceRenderingOff, Is.True);
                    report.brgBefore = ReadBrgRebuildState(camera, receiver,
                        "before-import", readResidentGpu: false);
                }
                else
                {
                    Assert.That(receiver.forceRenderingOff, Is.False);
                }

                report.brgActiveBefore = RadialSceneBatchRendererService.IsActive;
                report.receiverSuppressedBefore = receiver.forceRenderingOff;
                report.backendGenerationBeforeImport = RadialSceneBatchRendererService.BackendGeneration;
                useStandardCameraRenderRequest = route == "brg-standard";
                // 大きなEXRだけ省く。HDR/Depth/NormalsのGPU readbackとPNG/IDは同じ。
                surfaceInputsPngOnly = true;
                // 各armが同じ条件を独立して作る。import有無の直後に
                // warmup、yield、再構築を挟まず最初のCamera描画を採る。
                observing = true;
                foreach (string path in graphPaths)
                    AssetDatabase.ImportAsset(path,
                        ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                report.backendGenerationAfterImport = RadialSceneBatchRendererService.BackendGeneration;
                report.cameraBeginsBeforeCapture = cameraBegins;
                report.cameraEndsBeforeCapture = cameraEnds;
                report.firstRequestedDraw = cameraBegins == 0;
                using (var capture = CaptureWithShaderDiagnostics(camera, receiver,
                    directory, "first", captureRendererMask: true))
                {
                    report.captured = true;
                    report.image = MeasureBrgImageSignal(capture);
                    report.idPixels = capture.Mask.Count(value => value);
                    report.redPixels = capture.Pixels.Count(IsRed);
                    report.greenPixels = capture.Pixels.Count(IsGreen);
                    report.cyanPixels = capture.Pixels.Count(IsCyan);
                    report.magentaPixels = capture.Pixels.Count(IsMagenta);
                    report.result = !report.firstRequestedDraw ? "predraw-during-import" :
                        report.image.visibleColor == 0 ? "color-missing" : "color-visible";
                }
                report.backendGenerationAfterCapture = RadialSceneBatchRendererService.BackendGeneration;
                report.receiverSuppressedAfter = receiver.forceRenderingOff;
                if (brg)
                {
                    // 主色/Depth/Normalsと独立IDの画像保存後にだけGPUを同期する。
                    // readback自体で初回描画の欠落を隠さない。
                    report.postCaptureResidentReadback = true;
                    report.brgAfter = ReadBrgRebuildState(camera, receiver,
                        "after-first-main-and-id", readResidentGpu: true);
                }
                report.shaderSupported = receiver.sharedMaterial.shader.isSupported;
                report.shaderHasError = ShaderUtil.ShaderHasError(receiver.sharedMaterial.shader);
            }
            catch (Exception exception)
            {
                report.error = exception.ToString();
                throw;
            }
            finally
            {
                observing = false;
                report.editorUpdatesDuringImportAndCapture = editorUpdates;
                report.cameraBeginsDuringCapture = cameraBegins - report.cameraBeginsBeforeCapture;
                report.cameraEndsDuringCapture = cameraEnds - report.cameraEndsBeforeCapture;
                report.otherCameraBegins = otherCameraBegins;
                EditorApplication.update -= OnUpdate;
                RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
                RenderPipelineManager.endCameraRendering -= OnEndCamera;
                useStandardCameraRenderRequest = previousStandardRequest;
                surfaceInputsPngOnly = previousPngOnly;
                RadialGlobalRenderSystem.WarpEnabled = originalWarp;
                try
                {
                    if (restorable) EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                    else EditorSceneManager.NewScene(bootstrap, NewSceneMode.Single);
                }
                finally
                {
                    RadialSceneBatchRendererService.SetMode(originalBackend);
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    SceneSetup[] restored = EditorSceneManager.GetSceneManagerSetup();
                    report.sceneRestored = restorable
                        ? originalSetup.Length == restored.Length &&
                          originalSetup.Select((item, index) => item.path == restored[index].path &&
                              item.isActive == restored[index].isActive &&
                              item.isLoaded == restored[index].isLoaded).All(value => value)
                        : SceneManager.sceneCount == 1 && SceneManager.GetActiveScene().path.Length == 0 &&
                          !SceneManager.GetActiveScene().isDirty;
                    report.backendRestored = RadialBatchRendererRegistry.Mode == originalBackend;
                    report.warpRestored = RadialGlobalRenderSystem.WarpEnabled == originalWarp;
                    report.graphGuidsAfter = graphPaths.Select(AssetDatabase.AssetPathToGUID).ToArray();
                    report.assetsUnchanged = graphPaths.Select((path, index) =>
                        graphBytes[index].SequenceEqual(File.ReadAllBytes(path)) &&
                        metaBytes[index].SequenceEqual(File.ReadAllBytes(path + ".meta")) &&
                        report.graphGuidsBefore[index] == report.graphGuidsAfter[index]).All(value => value);
                    File.WriteAllText(Path.Combine(directory, "report.json"),
                        JsonUtility.ToJson(report, true));
                    TestContext.WriteLine(directory + "\n" + report.result +
                        "; captured=" + report.captured + "; id=" + report.idPixels +
                        "; color=" + (report.image != null ? report.image.visibleColor : 0) +
                        "; depth=" + (report.image != null ? report.image.rawDepthPixels : 0));
                }
            }
            Assert.That(report.sceneRestored && report.backendRestored && report.warpRestored &&
                report.assetsUnchanged && report.captured && report.firstRequestedDraw, Is.True,
                "診断の撮影または元状態の復元に失敗しました: " + directory);
        }
    }
}
