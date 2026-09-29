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
    /// <summary>材質切り替え後の BRG 初回描画を、正式な Decal 受入とは分けて診断します。</summary>
    public sealed class DecalBrgMaterialSwitchRepeatDiagnosticTests
    {
        [UnityTest]
        public IEnumerator AlphaSwitch_FirstSecondAndObservedUpdate_ForwardOriginBrg() => Run("alpha");

        [UnityTest]
        public IEnumerator LightmapSwitch_FirstSecondAndObservedUpdate_ForwardOriginBrg() => Run("static-lightmap");

        private static IEnumerator Run(string input)
        {
            // 別 fixture から生成した helper には NUnit が SetUp/TearDown を実行しません。
            var helper = new DecalVerificationSceneTests();
            helper.UseSynchronousShaderCompilationForMeasurements();
            try { yield return helper.RunMaterialSwitchRepeatDiagnostic(input); }
            finally { helper.RestoreShaderCompilationState(); }
        }
    }

    public sealed partial class DecalVerificationSceneTests
    {
        [Serializable]
        private sealed class MaterialSwitchRepeatSample
        {
            public string stem, materialPath;
            public int editorUpdateBefore, editorUpdateAfter;
            public int frameBefore, frameAfter, renderedFrameBefore, renderedFrameAfter;
            public int generationBefore, generationAfter;
            public float octaveStep;
            public bool radialActive, receiverSuppressed;
            public TerminalCheckerFrame camera;
            public NativeRegistrationFrame native;
        }

        [Serializable]
        private sealed class MaterialSwitchRepeatReport
        {
            public string status = "diagnostic-incomplete";
            public string scope = "Functions/Decal isolated scene, Forward/origin/BRG only. A successful diagnostic is not product or Terminal acceptance.";
            public string protocol = "Official opaque and four-step material preludes; target material first and immediate second SingleCameraRequest without a mutation or Editor update; then one observed Editor update and a third request. No retry replaces first result.";
            public string input, scene, initialPreparation, targetPreparation, targetOutcome;
            public int updateBeforeWait, updateAfterWait, waitYieldCount;
            public int targetGenerationAfterSwitch, targetGenerationAfterUpdate;
            public bool baselinePositive, prerequisitesPositive, allSamplesCaptured, stateRestored;
            public List<MaterialSwitchRepeatSample> prelude = new();
            public List<MaterialSwitchRepeatSample> target = new();
        }

        /// <summary>公式入力テストと同じ材質変更順で、初回だけが欠落するかを記録します。</summary>
        internal IEnumerator RunMaterialSwitchRepeatDiagnostic(string input)
        {
            Assert.That(input == "alpha" || input == "static-lightmap", Is.True);
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False, "未保存 Scene を閉じません。");

            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            LightmapData[] previousLightmaps = LightmapSettings.lightmaps;
            LightmapsMode previousLightmapMode = LightmapSettings.lightmapsMode;
            string directory = Path.GetFullPath(Path.Combine("TestResults", "DecalBrgMaterialSwitchRepeat",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + input));
            Directory.CreateDirectory(directory);
            var report = new MaterialSwitchRepeatReport { input = input, scene = DecalVerificationSceneBuilder.ScenePath };
            Mesh ownedMesh = null;
            int editorUpdateCount = 0;
            void CountEditorUpdate() => editorUpdateCount++;
            EditorApplication.update += CountEditorUpdate;
            try
            {
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                RadialGlobalRenderSystem.WarpEnabled = true;
                Scene scene = EditorSceneManager.OpenScene(DecalVerificationSceneBuilder.ScenePath, OpenSceneMode.Single);
                // 保存済みSceneは元のMaterialです。Radial版の写しへ差し替えて測ります（Sceneは保存しません）。
                DecalVerificationSceneBuilder.UseRadialCopies(scene);
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                Renderer receiver = Find<Renderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                Find<DecalProjector>(scene, DecalVerificationSceneBuilder.ProjectorName).enabled = false;
                foreach (Renderer marker in scene.GetRootGameObjects()
                             .SelectMany(root => root.GetComponentsInChildren<Renderer>(true)))
                    if (marker != receiver) marker.enabled = false;
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera,
                    RenderingRegressionRenderingMode.Forward, out string reason), Is.True, reason);
                camera.enabled = true;
                RadialCamera radial = camera.GetComponent<RadialCamera>();
                radial.mode = RadialMode.SmoothLinearLog;
                radial.autoRadialScale = false;
                radial.octaveStep = 1f;
                MeshFilter filter = receiver.GetComponent<MeshFilter>();
                ownedMesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
                ownedMesh.name = "Decal switch repeat owned mesh";
                ownedMesh.uv2 = ownedMesh.uv.Select(uv => new Vector2(1f - uv.y, uv.x)).ToArray();
                filter.sharedMesh = ownedMesh;
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                report.initialPreparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                    .PrepareLoadedSceneSidecarsForAutomation();
                Assert.That(RadialSceneBatchRendererService.IsActive, Is.True, report.initialPreparation);

                MaterialSwitchRepeatSample Take(string stem)
                {
                    var sample = new MaterialSwitchRepeatSample
                    {
                        stem = stem,
                        materialPath = AssetDatabase.GetAssetPath(receiver.sharedMaterial),
                        editorUpdateBefore = editorUpdateCount,
                        frameBefore = Time.frameCount,
                        renderedFrameBefore = Time.renderedFrameCount,
                        generationBefore = RadialSceneBatchRendererService.BackendGeneration
                    };
                    NativeRegistrationFrame native = BeginRegistrationObservation(camera);
                    using var capture = CaptureWithShaderDiagnostics(camera, receiver, directory, stem,
                        captureRendererMask: false);
                    sample.editorUpdateAfter = editorUpdateCount;
                    sample.frameAfter = Time.frameCount;
                    sample.renderedFrameAfter = Time.renderedFrameCount;
                    sample.generationAfter = RadialSceneBatchRendererService.BackendGeneration;
                    sample.octaveStep = capture.RadialGpuFrame.RadialScale;
                    sample.radialActive = capture.HasRadialSnapshot && capture.RadialActive;
                    sample.receiverSuppressed = receiver.forceRenderingOff;
                    sample.camera = ReadTerminalCheckerFrame(camera, receiver, capture, stem);
                    CompleteRegistrationObservation(camera, receiver, directory, stem, native);
                    sample.native = native;
                    Assert.That(sample.radialActive && sample.receiverSuppressed, Is.True, stem);
                    Assert.That(sample.octaveStep, Is.EqualTo(radial.octaveStep).Within(1e-6f), stem);
                    return sample;
                }

                void SwitchInput(string selected)
                {
                    string sourcePath = selected == "normal" ? DecalVerificationSceneBuilder.NormalCheckerMaterialPath :
                        selected == "alpha" ? DecalVerificationSceneBuilder.AlphaCheckerMaterialPath :
                        DecalVerificationSceneBuilder.LightmapCheckerMaterialPath;
                    Material source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
                    Assert.That(source, Is.Not.Null, "Run build-decal-verification first: " + sourcePath);
                    Material material = DecalVerificationSceneBuilder.RadialVersionOf(source);
                    Assert.That(material, Is.Not.Null, sourcePath);
                    receiver.sharedMaterial = material;
                    bool lightmap = selected == "static-lightmap";
                    foreach (Light light in scene.GetRootGameObjects()
                                 .SelectMany(root => root.GetComponentsInChildren<Light>(true)))
                        light.enabled = !lightmap;
                    receiver.lightmapIndex = lightmap ? 0 : -1;
                    receiver.lightmapScaleOffset = new Vector4(.73f, .67f, .11f, .17f);
                    LightmapSettings.lightmapsMode = LightmapsMode.NonDirectional;
                    Texture2D lightmapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(
                        DecalVerificationSceneBuilder.LightmapCheckerTexturePath);
                    Assert.That(lightmapTexture, Is.Not.Null);
                    LightmapSettings.lightmaps = lightmap
                        ? new[] { new LightmapData { lightmapColor = lightmapTexture } }
                        : Array.Empty<LightmapData>();
                    string preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                        .PrepareLoadedSceneSidecarsForAutomation();
                    RadialSceneBatchRendererService.RequestRebuild();
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    Assert.That(RadialSceneBatchRendererService.IsActive && receiver.forceRenderingOff,
                        Is.True, selected + ": " + preparation);
                    if (selected == input) report.targetPreparation = preparation;
                }

                report.prelude.Add(Take("opaque-footprint"));
                BrgImageSignal baseline = report.prelude[0].camera.imageSignal;
                report.baselinePositive = baseline.visibleColor > 4096 && baseline.rawDepthPixels > 4096;
                Assert.That(report.baselinePositive, Is.True, "Initial real floor is missing: " + directory);

                SwitchInput("normal");
                float[] steps = { 1f, .1f, .01f, 1f };
                for (int stepIndex = 0; stepIndex < steps.Length; stepIndex++)
                {
                    radial.octaveStep = steps[stepIndex];
                    report.prelude.Add(Take("normal-" + stepIndex));
                }
                if (input == "static-lightmap")
                {
                    SwitchInput("alpha");
                    for (int stepIndex = 0; stepIndex < steps.Length; stepIndex++)
                    {
                        radial.octaveStep = steps[stepIndex];
                        string stem = "alpha-prelude-" + stepIndex;
                        // 公式経路にある明示 DepthOnly draw も、Lightmap 切り替え前だけ再現します。
                        var sample = new MaterialSwitchRepeatSample
                        {
                            stem = stem,
                            materialPath = AssetDatabase.GetAssetPath(receiver.sharedMaterial),
                            editorUpdateBefore = editorUpdateCount,
                            generationBefore = RadialSceneBatchRendererService.BackendGeneration
                        };
                        NativeRegistrationFrame native = BeginRegistrationObservation(camera);
                        using (var capture = CaptureWithShaderDiagnostics(camera, receiver, directory, stem,
                                   captureRendererMask: false))
                        {
                            sample.camera = ReadTerminalCheckerFrame(camera, receiver, capture, stem);
                            sample.octaveStep = capture.RadialGpuFrame.RadialScale;
                            sample.radialActive = capture.HasRadialSnapshot && capture.RadialActive;
                            sample.receiverSuppressed = receiver.forceRenderingOff;
                            CaptureDepthOnlyCoverage(camera, receiver, capture, directory, stem);
                        }
                        CompleteRegistrationObservation(camera, receiver, directory, stem, native);
                        sample.native = native;
                        sample.editorUpdateAfter = editorUpdateCount;
                        sample.generationAfter = RadialSceneBatchRendererService.BackendGeneration;
                        report.prelude.Add(sample);
                    }
                }
                report.prerequisitesPositive = report.prelude.All(sample =>
                    sample.camera != null && sample.camera.imageSignal != null &&
                    sample.camera.imageSignal.visibleColor > 4096 &&
                    sample.camera.imageSignal.rawDepthPixels > 4096);
                SwitchInput(input);
                radial.octaveStep = 1f;
                report.targetGenerationAfterSwitch = RadialSceneBatchRendererService.BackendGeneration;
                report.target.Add(Take(input + "-first"));
                report.target.Add(Take(input + "-immediate-second"));
                Assert.That(report.target[0].editorUpdateBefore, Is.EqualTo(report.target[1].editorUpdateAfter),
                    "The immediate pair crossed an Editor update boundary.");
                Assert.That(report.target[0].generationBefore, Is.EqualTo(report.target[1].generationAfter),
                    "The immediate pair crossed a BRG generation boundary.");
                Assert.That(report.target[0].materialPath, Is.EqualTo(report.target[1].materialPath),
                    "The immediate pair changed receiver material.");
                Assert.That(report.target[0].camera.cameraEntityId, Is.EqualTo(report.target[1].camera.cameraEntityId),
                    "The immediate pair changed Camera component.");

                report.updateBeforeWait = editorUpdateCount;
                EditorApplication.QueuePlayerLoopUpdate();
                double deadline = EditorApplication.timeSinceStartup + 5d;
                while (editorUpdateCount <= report.updateBeforeWait && EditorApplication.timeSinceStartup < deadline)
                {
                    report.waitYieldCount++;
                    yield return null;
                }
                report.updateAfterWait = editorUpdateCount;
                Assert.That(report.updateAfterWait, Is.GreaterThan(report.updateBeforeWait),
                    "Observed Editor update was not delivered within five seconds.");
                report.targetGenerationAfterUpdate = RadialSceneBatchRendererService.BackendGeneration;
                report.target.Add(Take(input + "-after-editor-update"));
                report.allSamplesCaptured = report.target.Count == 3;
                BrgImageSignal first = report.target[0].camera.imageSignal;
                BrgImageSignal second = report.target[1].camera.imageSignal;
                BrgImageSignal afterUpdate = report.target[2].camera.imageSignal;
                report.targetOutcome = first.visibleColor <= 1024 && second.visibleColor > 4096
                    ? "first-color-missing-second-present" :
                    first.visibleColor <= 1024 && second.visibleColor <= 1024 && afterUpdate.visibleColor > 4096
                        ? "color-recovers-after-editor-update" :
                    first.visibleColor <= 1024 && second.visibleColor <= 1024
                        ? "color-missing-through-all-immediate-requests" :
                    first.rawDepthPixels <= 1024 || second.rawDepthPixels <= 1024
                        ? "depth-missing-in-immediate-pair" : "first-and-second-color-present";
                report.status = report.prerequisitesPositive
                    ? "diagnostic-complete-cold-prelude-positive"
                    : "diagnostic-complete-prerequisite-draw-missing";
            }
            finally
            {
                EditorApplication.update -= CountEditorUpdate;
                try
                {
                    RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                    try
                    {
                        if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                            EditorSceneManager.RestoreSceneManagerSetup(setup);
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
                    SceneSetup[] restored = EditorSceneManager.GetSceneManagerSetup();
                    report.stateRestored = RadialBatchRendererRegistry.Mode == previousBackend &&
                        RadialGlobalRenderSystem.WarpEnabled == previousWarp &&
                        LightmapSettings.lightmapsMode == previousLightmapMode &&
                        LightmapSettings.lightmaps.Length == previousLightmaps.Length &&
                        setup.Length == restored.Length && setup.Zip(restored,
                            (before, after) => before.path == after.path && before.isLoaded == after.isLoaded &&
                                               before.isActive == after.isActive).All(equal => equal);
                    if (report.stateRestored)
                    {
                        for (int index = 0; index < previousLightmaps.Length; index++)
                        {
                            LightmapData before = previousLightmaps[index];
                            LightmapData after = LightmapSettings.lightmaps[index];
                            if (before == null || after == null)
                            {
                                report.stateRestored &= before == after;
                                continue;
                            }
                            report.stateRestored &= before.lightmapColor == after.lightmapColor &&
                                before.lightmapDir == after.lightmapDir && before.shadowMask == after.shadowMask;
                        }
                    }
                    for (int index = 0; index < SceneManager.sceneCount; index++)
                        report.stateRestored &= !SceneManager.GetSceneAt(index).isDirty;
                }
                finally
                {
                    File.WriteAllText(Path.Combine(directory, "result.json"), JsonUtility.ToJson(report, true));
                    TestContext.WriteLine(directory + "\n" + JsonUtility.ToJson(report, true));
                }
            }
            Assert.That(report.stateRestored && report.allSamplesCaptured && report.prerequisitesPositive,
                Is.True, "材質切り替え前の正常描画がない診断結果を採用しません: " + directory);
        }
    }
}
