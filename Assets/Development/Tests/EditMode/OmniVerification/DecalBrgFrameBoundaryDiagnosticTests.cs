using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Verification.Tests
{
    /// <summary>通常の受入とは分離した、BRG材質更新後の描画境界の因果診断です。</summary>
    public sealed class DecalBrgFrameBoundaryDiagnosticTests
    {
        [UnityTest] public IEnumerator NormalMaterial_Sync_ImmediateId() => Run(false, false, true);
        [UnityTest] public IEnumerator NormalMaterial_Sync_DeferredId() => Run(false, false, false);
        [UnityTest] public IEnumerator NormalMaterial_EditorUpdate_ImmediateId() => Run(false, true, true);
        [UnityTest] public IEnumerator NormalMaterial_EditorUpdate_DeferredId() => Run(false, true, false);
        [UnityTest] public IEnumerator Projector_Sync_ImmediateId() => Run(true, false, true);
        [UnityTest] public IEnumerator Projector_Sync_DeferredId() => Run(true, false, false);
        [UnityTest] public IEnumerator Projector_EditorUpdate_ImmediateId() => Run(true, true, true);
        [UnityTest] public IEnumerator Projector_EditorUpdate_DeferredId() => Run(true, true, false);

        private static IEnumerator Run(bool projector, bool editorUpdate, bool immediateId)
        {
            // NUnitはこの別fixtureから生成したhelperのSetUpを呼ばないため、明示的に対にします。
            var helper = new DecalVerificationSceneTests();
            helper.UseSynchronousShaderCompilationForMeasurements();
            try { yield return helper.RunFrameBoundaryDiagnostic(projector, editorUpdate, immediateId); }
            finally { helper.RestoreShaderCompilationState(); }
        }
    }

    public sealed partial class DecalVerificationSceneTests
    {
        internal IEnumerator RunFrameBoundaryDiagnostic(bool projectorInput, bool editorUpdate, bool immediateId)
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False, "Diagnostic must not discard an existing dirty scene.");
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            var previousBackend = RadialBatchRendererRegistry.Mode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            LightmapData[] previousLightmaps = LightmapSettings.lightmaps;
            LightmapsMode previousLightmapMode = LightmapSettings.lightmapsMode;
            string condition = (projectorInput ? "projector" : "normal") + "-" +
                (editorUpdate ? "editor-update" : "sync") + "-" + (immediateId ? "immediate-id" : "deferred-id");
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalBrgFrameBoundary",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + condition));
            Directory.CreateDirectory(directory);
            var report = new FrameBoundaryReport { condition = condition, editorUpdate = editorUpdate, immediateId = immediateId };
            var captures = new List<LightingVerificationCaptureService.Capture>();
            var materials = new List<Material>();
            Mesh ownedMesh = null;
            int editorUpdateCount = 0;
            double lastEditorUpdateTime = -1d;
            void CountEditorUpdate()
            {
                editorUpdateCount++;
                lastEditorUpdateTime = EditorApplication.timeSinceStartup;
            }
            EditorApplication.update += CountEditorUpdate;
            try
            {
                // 全条件同じcold準備順。初期準備の更新と、材質変更後の更新を別々に観測します。
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.ScenePath, OpenSceneMode.Single);
                // 保存済みSceneは元のMaterialです。Radial版の写しへ差し替えて測ります（Sceneは保存しません）。
                DecalVerificationSceneBuilder.UseRadialCopies(scene);
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                DecalProjector projector = Find<DecalProjector>(scene, DecalVerificationSceneBuilder.ProjectorName);
                projector.enabled = false;
                foreach (Renderer marker in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>(true)))
                    if (marker != receiver) marker.enabled = false;
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera,
                    RenderingRegressionRenderingMode.ForwardPlus, out string reason), Is.True, reason);
                report.technique = ObserveDecalTechnique(camera, RenderingRegressionRenderingMode.ForwardPlus,
                    out report.rendererDataPath, out report.techniqueValue);
                camera.enabled = true;
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                radial.mode = RadialMode.SmoothLinearLog;
                radial.autoRadialScale = false;
                radial.octaveStep = 1f;
                Material originalMaterial = receiver.sharedMaterial;
                MeshFilter filter = receiver.GetComponent<MeshFilter>();
                ownedMesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
                ownedMesh.name = "Frame boundary diagnostic owned mesh";
                ownedMesh.uv2 = ownedMesh.uv.Select(uv => new Vector2(1f - uv.y, uv.x)).ToArray();
                filter.sharedMesh = ownedMesh;
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                report.initialPreparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                    .PrepareLoadedSceneSidecarsForAutomation();
                report.setupUpdateBefore = editorUpdateCount;
                yield return WaitForObservedFrameBoundaryUpdate(() => editorUpdateCount, () => lastEditorUpdateTime,
                    report.setupUpdateBefore, "common-setup", report);
                report.setupUpdateAfter = editorUpdateCount;
                Guard(report.setupUpdateAfter > report.setupUpdateBefore, "Common initial Editor update was not observed.");

                void Guard(bool conditionPassed, string failure)
                {
                    if (!conditionPassed) report.failures.Add(failure);
                }

                void Take(string stem, int updateAtMutation, float expectedStep)
                {
                    var observation = new FrameBoundaryObservation
                    {
                        stem = stem, editorUpdateAtMutation = updateAtMutation,
                        editorUpdateBeforeCapture = editorUpdateCount,
                        backendGenerationBefore = RadialSceneBatchRendererService.BackendGeneration,
                        rebuildAttemptsBefore = RadialSceneBatchRendererService.RebuildAttemptCount,
                        receiverMaterialPath = AssetDatabase.GetAssetPath(receiver.sharedMaterial),
                        projectorEnabled = projector.enabled
                    };
                    Material drawMaterial = receiver.sharedMaterial;
                    // RebuildState(false)にもpacket bufferのGetDataがあるため、既存の数値診断だけを呼びます。
                    object[] cullingBefore = { RadialBatchViewKey.FromCamera(camera), 0, 0, 0 };
                    observation.hasCullingBefore = (bool)InvokeBrgDiagnostic("TryGetCameraCullingDiagnosticsForView", cullingBefore);
                    observation.cullingSequenceBefore = (int)cullingBefore[1];
                    observation.visibleBefore = (int)cullingBefore[2];
                    observation.commandsBefore = (int)cullingBefore[3];
                    var capture = CaptureWithShaderDiagnostics(camera, receiver, directory, stem, captureRendererMask: false);
                    captures.Add(capture);
                    materials.Add(drawMaterial);
                    observation.editorUpdateAfterCapture = editorUpdateCount;
                    observation.actual = ReadTerminalCheckerFrame(camera, receiver, capture, stem);
                    observation.hasCullingAfter = observation.actual.hasCulling;
                    observation.cullingSequenceAfter = observation.actual.cullingSequence;
                    observation.visibleAfter = observation.actual.visible;
                    observation.commandsAfter = observation.actual.commands;
                    observation.rebuildAttemptsAfter = RadialSceneBatchRendererService.RebuildAttemptCount;
                    observation.captureReturnedBeforeId = true;
                    report.frames.Add(observation);
                    Guard(capture.HasRadialSnapshot && capture.RadialActive, stem + ": missing active Radial snapshot.");
                    Guard(Mathf.Abs(capture.RadialGpuFrame.RadialScale - expectedStep) < 1e-6f, stem + ": unexpected OctaveStep.");
                    Guard(observation.actual.brgActive && observation.actual.receiverSuppressed, stem + ": BRG does not own the receiver.");
                    Guard(observation.editorUpdateBeforeCapture == observation.editorUpdateAfterCapture,
                        stem + ": Editor update happened inside a synchronous capture.");
                    Guard(observation.backendGenerationBefore == observation.actual.backendGeneration,
                        stem + ": backend generation changed inside capture.");
                    if (captures.Count > 1)
                    {
                        Guard(capture.ViewMatrix == captures[0].ViewMatrix && capture.CameraPosition == captures[0].CameraPosition,
                            stem + ": camera pose changed.");
                        Guard(capture.RadialGpuFrame.Log2ViewScale == captures[0].RadialGpuFrame.Log2ViewScale,
                            stem + ": derived M changed.");
                    }
                    if (immediateId) DrawId(captures.Count - 1);
                }

                void DrawId(int index)
                {
                    var observation = report.frames[index];
                    observation.editorUpdateBeforeId = editorUpdateCount;
                    observation.mainCaptureCountAtId = captures.Count;
                    observation.idGenerationBefore = RadialSceneBatchRendererService.BackendGeneration;
                    FillFrameBoundaryMask(camera, receiver, materials[index], captures[index], directory, observation.stem);
                    observation.editorUpdateAfterId = editorUpdateCount;
                    observation.idGenerationAfter = RadialSceneBatchRendererService.BackendGeneration;
                    Guard(observation.idGenerationBefore == observation.idGenerationAfter,
                        observation.stem + ": independent ID changed backend generation.");
                }

                Take("baseline-projector-off-original-material", editorUpdateCount, 1f);
                // 基準の色・depthが失われても後続撮影を中断しません。最後に診断不成立として必ず失敗させます。
                BrgImageSignal baseline = report.frames[0].actual.imageSignal;
                report.baselinePositive = baseline.red > 1024 && baseline.green > 1024 && baseline.checkerDepth > 4096;
                Guard(report.baselinePositive, "Initial real floor baseline missing; causal comparison is invalid.");
                if (projectorInput) projector.enabled = true;
                else
                {
                    string sourcePath = DecalVerificationSceneBuilder.NormalCheckerMaterialPath;
                    receiver.sharedMaterial = DecalVerificationSceneBuilder.RadialVersionOf(
                        AssetDatabase.LoadAssetAtPath<Material>(sourcePath));
                    Assert.That(receiver.sharedMaterial, Is.Not.Null, "Run build-decal-verification first.");
                    receiver.lightmapIndex = -1;
                    receiver.lightmapScaleOffset = new Vector4(.73f, .67f, .11f, .17f);
                    LightmapSettings.lightmapsMode = LightmapsMode.NonDirectional;
                    LightmapSettings.lightmaps = Array.Empty<LightmapData>();
                }
                report.mutationPreparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                    .PrepareLoadedSceneSidecarsForAutomation();
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                float[] steps = { 1f, .1f, .01f, 1f };
                for (int index = 0; index < steps.Length; index++)
                {
                    radial.octaveStep = steps[index];
                    int mutationUpdate = editorUpdateCount;
                    if (editorUpdate)
                    {
                        yield return WaitForObservedFrameBoundaryUpdate(() => editorUpdateCount, () => lastEditorUpdateTime,
                            mutationUpdate, "main-" + index, report);
                    }
                    Guard(editorUpdate ? editorUpdateCount > mutationUpdate : editorUpdateCount == mutationUpdate,
                        "main-" + index + ": requested Editor update boundary was not observed.");
                    Take("main-" + index, mutationUpdate, steps[index]);
                }
                // Projector OFF／通常床は負対照。背景一致ではなく床そのものの色とdepthを要求します。
                projector.enabled = false;
                receiver.sharedMaterial = originalMaterial;
                radial.octaveStep = 1f;
                Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                int restoreUpdate = editorUpdateCount;
                if (editorUpdate)
                {
                    yield return WaitForObservedFrameBoundaryUpdate(() => editorUpdateCount, () => lastEditorUpdateTime,
                        restoreUpdate, "original-material-return", report);
                }
                Take("restored-projector-off-original-material", restoreUpdate, 1f);
                if (!immediateId)
                    for (int index = 0; index < captures.Count; index++) DrawId(index);

                // 最初の実カメラdepthを固定域とし、失敗画像ごとに評価画素を減らしません。
                bool[] fixedFootprint = captures[0].DepthPixels.Select(pixel => HasFrameBoundaryDepth(pixel.g)).ToArray();
                int fixedInterior = 0;
                for (int y = 4; y < captures[0].Height - 4; y++)
                for (int x = 4; x < captures[0].Width - 4; x++)
                    if (Interior(fixedFootprint, captures[0].Width, x, y)) fixedInterior++;
                report.fixedBaselineDepthInterior = fixedInterior;
                Guard(fixedInterior > 4096, "Baseline actual depth interior is missing.");
                for (int index = 0; index < captures.Count; index++)
                {
                    var capture = captures[index];
                    var observation = report.frames[index];
                    for (int y = 4; y < capture.Height - 4; y++)
                    for (int x = 4; x < capture.Width - 4; x++)
                    {
                        if (!Interior(fixedFootprint, capture.Width, x, y)) continue;
                        int pixel = y * capture.Width + x;
                        if (HasFrameBoundaryDepth(capture.DepthPixels[pixel].g)) observation.fixedActualDepthPixels++;
                        if (capture.Mask[pixel]) observation.fixedIdPixels++;
                        if (InputLuminance(capture.Pixels[pixel]) > .05f) observation.fixedVisibleColorPixels++;
                    }
                    observation.fixedActualDepthFraction = (float)observation.fixedActualDepthPixels / Math.Max(1, fixedInterior);
                    observation.fixedIdFraction = (float)observation.fixedIdPixels / Math.Max(1, fixedInterior);
                    Guard(observation.fixedActualDepthFraction >= .99f, observation.stem + ": real camera depth lost.");
                    Guard(observation.fixedIdFraction >= .99f, observation.stem + ": independent receiver ID lost.");
                    Guard(observation.fixedVisibleColorPixels > 4096, observation.stem + ": Forward color missing despite mask/depth.");
                }
                BrgImageSignal restored = report.frames[5].actual.imageSignal;
                Guard(restored.red > 1024 && restored.green > 1024 && restored.checkerDepth > 4096,
                    "Restored original-material negative control has no real floor draw.");
                Guard(report.frames[1].actual.cameraEntityId == report.frames[4].actual.cameraEntityId,
                    "Measured camera component changed.");
                Guard(report.frames.Skip(1).Take(4).All(frame => frame.actual.backendGeneration == report.frames[1].actual.backendGeneration),
                    "Backend generation changed within measured Step sequence.");
                for (int index = 2; index <= 4; index++)
                {
                    if (projectorInput)
                    {
                        Comparison comparison = Compare(captures[1], captures[index], "main-0-to-" + (index - 1));
                        report.projectorComparisons.Add(comparison);
                        Guard(comparison.passed, comparison.name + ": existing projector acceptance comparison failed.");
                    }
                    else
                    {
                        try { report.normalComparisons.Add(CompareInputChecker(captures[1], captures[index], fixedFootprint, "normal")); }
                        catch (AssertionException exception) { report.failures.Add("main-0-to-" + (index - 1) + ": " + exception.Message); }
                    }
                }
                try { report.returnComparison = CompareSurface(captures[0], captures[5]); }
                catch (AssertionException exception) { report.failures.Add("Original material return: " + exception.Message); }
                report.allCapturesCompleted = true;
            }
            finally
            {
                EditorApplication.update -= CountEditorUpdate;
                try
                {
                    RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                    try
                    {
                        if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive)) EditorSceneManager.RestoreSceneManagerSetup(setup);
                        else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    }
                    finally
                    {
                        LightmapSettings.lightmapsMode = previousLightmapMode;
                        LightmapSettings.lightmaps = previousLightmaps;
                        if (ownedMesh != null) UnityEngine.Object.DestroyImmediate(ownedMesh);
                        RadialSceneBatchRendererService.SetMode(previousBackend);
                        RadialSceneBatchRendererService.RequestRebuild();
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                    }
                    report.restored = RadialBatchRendererRegistry.Mode == previousBackend &&
                        RadialGlobalRenderSystem.WarpEnabled == previousWarp && LightmapSettings.lightmapsMode == previousLightmapMode &&
                        LightmapSettings.lightmaps.Length == previousLightmaps.Length;
                    SceneSetup[] restoredSetup = EditorSceneManager.GetSceneManagerSetup();
                    report.restored &= setup.Length == restoredSetup.Length && setup.Zip(restoredSetup,
                        (a, b) => a.path == b.path && a.isLoaded == b.isLoaded && a.isActive == b.isActive).All(value => value);
                    for (int index = 0; index < SceneManager.sceneCount; index++) report.restored &= !SceneManager.GetSceneAt(index).isDirty;
                    for (int index = 0; index < previousLightmaps.Length; index++)
                    {
                        LightmapData restoredLightmap = LightmapSettings.lightmaps[index];
                        report.restored &= restoredLightmap.lightmapColor == previousLightmaps[index].lightmapColor &&
                            restoredLightmap.lightmapDir == previousLightmaps[index].lightmapDir &&
                            restoredLightmap.shadowMask == previousLightmaps[index].shadowMask;
                    }
                }
                finally
                {
                    foreach (var capture in captures) capture.Dispose();
                    File.WriteAllText(Path.Combine(directory, "result.json"), JsonUtility.ToJson(report, true));
                    TestContext.WriteLine(directory);
                }
            }
            Assert.That(report.restored, Is.True, "Original scene/global state restoration failed: " + directory);
            Assert.That(report.allCapturesCompleted, Is.True, directory);
            Assert.That(report.failures, Is.Empty, "Causal diagnostic failed; not product acceptance: " + directory);
        }

        private static IEnumerator WaitForObservedFrameBoundaryUpdate(Func<int> readCount, Func<double> readLastUpdateTime,
            int before, string stage, FrameBoundaryReport report)
        {
            var wait = new FrameBoundaryUpdateWait
            {
                stage = stage, requestedBeforeCount = before, startCount = readCount(),
                startTime = EditorApplication.timeSinceStartup, lastUpdateTimeBefore = readLastUpdateTime()
            };
            report.updateWaits.Add(wait);
            double deadline = wait.startTime + 5d;
            try
            {
                // nested UnityTestのyieldが同tickで復帰しても、実updateを観測するまで本描画へ進みません。
                // Queueは一度だけ。待機中にCapture/Rebuild/再Queueを行いません。
                EditorApplication.QueuePlayerLoopUpdate();
                wait.queueCount = 1;
                while (true)
                {
                    if (EditorApplication.timeSinceStartup >= deadline)
                    {
                        wait.timedOut = true;
                        throw new TimeoutException(stage + ": Editor update boundary wait exceeded its 5 second deadline.");
                    }
                    if (readCount() > before)
                    {
                        wait.observed = true;
                        break;
                    }
                    wait.yieldCount++;
                    yield return null;
                }
            }
            finally
            {
                wait.endCount = readCount();
                wait.endTime = EditorApplication.timeSinceStartup;
                wait.lastUpdateTimeAfter = readLastUpdateTime();
            }
        }

        private static bool HasFrameBoundaryDepth(float raw) => float.IsFinite(raw) &&
            (SystemInfo.usesReversedZBuffer ? raw > 1e-7f : raw < 1f - 1e-7f);

        private static void FillFrameBoundaryMask(Camera camera, Renderer receiver, Material material,
            LightingVerificationCaptureService.Capture capture, string directory, string stem)
        {
            // 両条件で同じID実装・同じ撮影時材質・packetを使用します。CaptureHdrのfinally後に限ります。
            int pass = material.FindPass("ScenePickingPass");
            Assert.That(pass, Is.GreaterThanOrEqualTo(0));
            var target = new RenderTexture(capture.Width, capture.Height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Linear) { name = "BRG frame boundary ID" };
            var texture = new Texture2D(capture.Width, capture.Height, TextureFormat.RGBA32, false, true);
            var command = new CommandBuffer { name = "BRG frame boundary ID" };
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                Assert.That(target.Create(), Is.True);
                command.SetRenderTarget(target);
                command.ClearRenderTarget(true, true, Color.clear);
                using (var scope = new LightingVerificationCaptureService.CapturedSurfaceDrawScope(command, camera, capture))
                    scope.Draw(receiver, material, 0, pass, Vector4.one);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0f, 0f, capture.Width, capture.Height), 0, 0, false);
                texture.Apply(false, false);
                Color32[] pixels = texture.GetPixels32();
                for (int index = 0; index < pixels.Length; index++)
                {
                    Color32 pixel = pixels[index];
                    capture.Mask[index] = pixel.r > 127 || pixel.g > 127 || pixel.b > 127 || pixel.a > 127;
                }
                File.WriteAllBytes(Path.Combine(directory, stem + "-id.png"), texture.EncodeToPNG());
            }
            finally
            {
                command.Release();
                RenderTexture.active = previousActive;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Serializable]
        private sealed class FrameBoundaryObservation
        {
            public string stem, receiverMaterialPath;
            public int editorUpdateAtMutation, editorUpdateBeforeCapture, editorUpdateAfterCapture;
            public int editorUpdateBeforeId, editorUpdateAfterId, mainCaptureCountAtId, idGenerationBefore, idGenerationAfter;
            public int backendGenerationBefore, rebuildAttemptsBefore, rebuildAttemptsAfter;
            public int cullingSequenceBefore, cullingSequenceAfter, visibleBefore, visibleAfter, commandsBefore, commandsAfter;
            public int fixedActualDepthPixels, fixedIdPixels, fixedVisibleColorPixels;
            public float fixedActualDepthFraction, fixedIdFraction;
            public bool projectorEnabled, captureReturnedBeforeId, hasCullingBefore, hasCullingAfter;
            public TerminalCheckerFrame actual;
        }

        [Serializable]
        private sealed class FrameBoundaryUpdateWait
        {
            public string stage;
            public int requestedBeforeCount, startCount, endCount, yieldCount, queueCount;
            public double startTime, endTime, lastUpdateTimeBefore, lastUpdateTimeAfter;
            public bool observed, timedOut;
        }

        [Serializable]
        private sealed class FrameBoundaryReport
        {
            public string status = "diagnostic-not-accepted";
            public string scope = "ForwardPlus/origin/BRG only; same capture helper, ID timing and Editor update boundary factors; not full acceptance.";
            public string protocol = "One common setup update; floor baseline; material/projector mutation + Prepare/Rebuild; 1/.1/.01/1; original floor control. Immediate ID runs after CaptureHdr finally, not its historical nested ID scope.";
            public string condition, initialPreparation, mutationPreparation, technique, rendererDataPath, returnComparison;
            public int techniqueValue, setupUpdateBefore, setupUpdateAfter, fixedBaselineDepthInterior;
            public bool editorUpdate, immediateId, baselinePositive, allCapturesCompleted, restored;
            public List<FrameBoundaryObservation> frames = new();
            public List<FrameBoundaryUpdateWait> updateWaits = new();
            public List<Comparison> projectorComparisons = new();
            public List<string> normalComparisons = new();
            public List<string> failures = new();
        }
    }
}
