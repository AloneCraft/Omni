using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    public sealed partial class FunctionsShaderComparisonGpuTests
    {
        [Serializable]
        private sealed class SingleShaderReport
        {
            public string scene = DecalVerificationSceneBuilder.ScenePath;
            public string scope = "One generated Lit shader ON/OFF/ON. OFF uses original-shader temporary materials and Legacy renderers; not old UV-slip reproduction or BRG-equivalent rendering.";
            public string selectedShader;
            public string originalShader;
            public string sceneBrgPreparation;
            public Observation[] stages = new Observation[3];
            public int[] floorColorAndDepthPixels = new int[3];
            public int[] invalidColorPixels = new int[3];
            public bool[] targetSuppressedByBrg = new bool[3];
            public bool[] referencesAndAssetsPreserved = new bool[3];
            public bool[] globalsUnchanged = new bool[3];
            public int baselineFloorPixels;
            public int offChangedFloorPixels;
            public string offClassification = "not-captured";
            public int returnDepthMaskDisagreement;
            public float returnMaximumRawDepthDifference;
            public float returnMaximumColorDifference;
            public bool referencesRestored;
            public bool assetBytesUnchanged;
            public bool globalsRestored;
            public bool backendRestored;
            public bool sceneSetupRestored;
            public string status = "not-passed";
        }

        [UnityTest]
        public IEnumerator Decal_SingleLitRoundTripPreservesOtherShadersAndRestoresRealDraw()
        {
            Assert.That(FunctionsSingleShaderComparisonSession.HasActiveSession, Is.False);
            Assert.That(FunctionsShaderComparisonSession.HasActiveSession, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False,
                    "未保存 Scene を閉じません: " + SceneManager.GetSceneAt(index).path);
            SceneSetup[] originalSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restorable = originalSetup.Any(item => item.isLoaded && item.isActive && !string.IsNullOrEmpty(item.path));
            NewSceneSetup bootstrap = NewSceneSetup.EmptyScene;
            if (!restorable)
            {
                Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
                Scene initial = SceneManager.GetSceneAt(0);
                Assert.That(initial.path, Is.Empty);
                Assert.That(initial.rootCount == 0 || IsDefaultTestBootstrap(initial), Is.True,
                    "未知の未保存 Scene は破棄しません: " + DescribeRoots(initial));
                if (initial.rootCount != 0) bootstrap = NewSceneSetup.DefaultGameObjects;
            }
            bool originalWarp = RadialGlobalRenderSystem.WarpEnabled;
            int originalEnabled = Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled");
            int originalMask = Shader.GetGlobalInteger("_OmniRadialDiagnosticMask");
            Assert.That(originalWarp, Is.True, "単独 Shader の比較は全体 ON が前提です。検証側で global を変更しません。");
            Assert.That(originalEnabled, Is.Zero, "別の global 診断を解除して比較を偽装しません。");
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            bool originalAsync = ShaderUtil.allowAsyncCompilation;
            string directory = Path.Combine("TestResults", "FunctionsShaderComparison",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-Single-Lit");
            Directory.CreateDirectory(directory);
            var report = new SingleShaderReport();
            var slots = new Dictionary<Renderer, Material[]>();
            var projectors = new Dictionary<DecalProjector, Material>();
            var materialJson = new Dictionary<Material, string>();
            var originalShaders = new Dictionary<Material, Shader>();
            var assetHashes = new Dictionary<string, string>(StringComparer.Ordinal);
            var markers = new Dictionary<Renderer, RadialSceneBatchRendererExclusion>();
            FunctionsSingleShaderComparisonSession session = null;
            Shader selected = null;
            Shader source = null;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                Scene opened = EditorSceneManager.OpenScene(report.scene, OpenSceneMode.Single);
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                double deadline = EditorApplication.timeSinceStartup + 10.0;
                while (EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(deadline));
                    yield return null;
                }
                Camera camera = ResolveCamera(opened);
                MeshRenderer floor = opened.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
                    .Single(item => item.name == DecalVerificationSceneBuilder.ReceiverName);
                Assert.That(floor.enabled && floor.gameObject.activeInHierarchy, Is.True);
                selected = floor.sharedMaterial.shader;
                Assert.That(FunctionsSingleShaderComparisonSession.TryResolveSourceShader(floor.sharedMaterial,
                    out source, out string reason), Is.True, reason);
                Assert.That(source.name, Is.EqualTo("Universal Render Pipeline/Lit"),
                    "専用の未登録 Shader ではなく、実 URP Lit 生成物を対象にします。");
                report.selectedShader = AssetDatabase.GetAssetPath(selected);
                report.originalShader = AssetDatabase.GetAssetPath(source);

                // 本描画失敗後の warmup / retry はしません。準備は開始前の 1 回だけです。
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                report.sceneBrgPreparation = RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;

                foreach (GameObject root in opened.GetRootGameObjects())
                {
                    foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                    {
                        slots.Add(renderer, renderer.sharedMaterials);
                        markers.Add(renderer, renderer.GetComponent<RadialSceneBatchRendererExclusion>());
                    }
                    foreach (DecalProjector projector in root.GetComponentsInChildren<DecalProjector>(true))
                        projectors.Add(projector, projector.material);
                }
                Assert.That(slots.Values.SelectMany(item => item).Any(item => item != null && item.shader != selected),
                    Is.True, "対象外 Shader の slot が存在しない fixture は使いません。");
                foreach (Material material in slots.Values.SelectMany(item => item).Concat(projectors.Values)
                    .Where(item => item != null).Distinct())
                {
                    materialJson.Add(material, EditorJsonUtility.ToJson(material));
                    originalShaders.Add(material, material.shader);
                    RememberSingleShaderAsset(assetHashes, AssetDatabase.GetAssetPath(material));
                    RememberSingleShaderAsset(assetHashes, AssetDatabase.GetAssetPath(material.shader));
                }
                RememberSingleShaderAsset(assetHashes, report.originalShader);
                RememberSingleShaderAsset(assetHashes, report.scene);
                session = new FunctionsSingleShaderComparisonSession(selected);
                bool[] states = { true, false, true };
                Color[] initialColor = null;
                float[] initialDepth = null;
                bool[] fixedFloor = null;
                for (int stage = 0; stage < states.Length; stage++)
                {
                    session.SetLogarithmic(states[stage]);
                    EditorApplication.QueuePlayerLoopUpdate();
                    SceneView.RepaintAll();
                    yield return null;
                    session.ValidateCurrentState();
                    AssertSingleShaderReferences(slots, projectors, markers, materialJson, originalShaders,
                        selected, source, states[stage]);
                    report.referencesAndAssetsPreserved[stage] = true;
                    report.globalsUnchanged[stage] = RadialGlobalRenderSystem.WarpEnabled == originalWarp &&
                        Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled") == originalEnabled &&
                        Shader.GetGlobalInteger("_OmniRadialDiagnosticMask") == originalMask;
                    report.targetSuppressedByBrg[stage] = floor.forceRenderingOff;
                    using var capture = LightingVerificationCaptureService.CaptureHdr(camera, floor, directory,
                        stage + (states[stage] ? "-on" : "-off"), 256, 256,
                        requireInputBuffers: true, captureRendererMask: false);
                    report.stages[stage] = Observe(camera, true, capture);
                    for (int pixel = 0; pixel < capture.Pixels.Length; pixel++)
                    {
                        Color value = capture.Pixels[pixel];
                        if (!float.IsFinite(value.r) || !float.IsFinite(value.g) || !float.IsFinite(value.b) || !float.IsFinite(value.a))
                            report.invalidColorPixels[stage]++;
                        if (IsSingleShaderFloor(value) && float.IsFinite(capture.DepthPixels[pixel].g) &&
                            IsVisibleDepth(capture.DepthPixels[pixel].g)) report.floorColorAndDepthPixels[stage]++;
                    }
                    if (stage == 0)
                    {
                        initialColor = capture.Pixels.ToArray();
                        initialDepth = capture.DepthPixels.Select(item => item.g).ToArray();
                        fixedFloor = initialColor.Select((color, pixel) => IsSingleShaderFloor(color) &&
                            float.IsFinite(initialDepth[pixel]) && IsVisibleDepth(initialDepth[pixel])).ToArray();
                        report.baselineFloorPixels = fixedFloor.Count(item => item);
                    }
                    else
                    {
                        for (int pixel = 0; pixel < initialDepth.Length; pixel++)
                        {
                            float raw = capture.DepthPixels[pixel].g;
                            float depthDifference = Mathf.Abs(initialDepth[pixel] - raw);
                            float colorDifference = SingleShaderColorDifference(initialColor[pixel], capture.Pixels[pixel]);
                            if (stage == 1 && fixedFloor[pixel] && (depthDifference > 1e-5f || colorDifference > 0.002f))
                                report.offChangedFloorPixels++;
                            if (stage == 2)
                            {
                                if (IsVisibleDepth(initialDepth[pixel]) != IsVisibleDepth(raw)) report.returnDepthMaskDisagreement++;
                                report.returnMaximumRawDepthDifference = Mathf.Max(report.returnMaximumRawDepthDifference, depthDifference);
                                report.returnMaximumColorDifference = Mathf.Max(report.returnMaximumColorDifference, colorDifference);
                            }
                        }
                        if (stage == 1) report.offClassification = report.floorColorAndDepthPixels[stage] > 32
                            ? "original-shader floor visible; different mixed projection is permitted"
                            : "original-shader floor absent or insufficiently visible; not old UV-slip reproduction";
                    }
                    WriteSingleShaderReport(directory, report);
                }
                for (int stage = 0; stage < 3; stage++)
                {
                    Observation observation = report.stages[stage];
                    Assert.That(report.globalsUnchanged[stage], Is.True);
                    Assert.That(observation.hasSnapshot && observation.radialActive && observation.gpuMode >= 0f, Is.True,
                        "単独 OFF が全体 Camera packet を identity に変えてはいけません。");
                    Assert.That(observation.invalidDepthPixels, Is.Zero);
                    Assert.That(observation.finiteDepthPixels, Is.EqualTo(256 * 256));
                    Assert.That(report.invalidColorPixels[stage], Is.Zero);
                    Assert.That(report.targetSuppressedByBrg[stage], Is.EqualTo(stage != 1));
                    Assert.That(observation.cameraPosition, Is.EqualTo(report.stages[0].cameraPosition));
                    Assert.That(observation.viewMatrix, Is.EqualTo(report.stages[0].viewMatrix));
                    Assert.That(observation.projectionMatrix, Is.EqualTo(report.stages[0].projectionMatrix));
                    if (stage != 1) Assert.That(report.floorColorAndDepthPixels[stage], Is.GreaterThan(1024),
                        "ON の実床色＋深度が不足しています。背景一致では合格にしません。");
                }
                Assert.That(report.offChangedFloorPixels, Is.GreaterThan(32),
                    "OFF が選択 Shader の実描画に作用した証拠がありません。");
                Assert.That(report.returnDepthMaskDisagreement, Is.Zero);
                Assert.That(report.returnMaximumRawDepthDifference, Is.LessThanOrEqualTo(1e-5f));
                Assert.That(report.returnMaximumColorDifference, Is.LessThanOrEqualTo(0.002f));
                report.status = "gpu-roundtrip-passed; restoration-pending";
            }
            finally
            {
                try
                {
                    session?.Dispose();
                    if (selected != null && slots.Count != 0)
                    {
                        AssertSingleShaderReferences(slots, projectors, markers, materialJson, originalShaders,
                            selected, source, logarithmic: true);
                        report.referencesRestored = true;
                    }
                    report.assetBytesUnchanged = assetHashes.All(item => File.Exists(item.Key) && SingleShaderFileHash(item.Key) == item.Value);
                    report.globalsRestored = RadialGlobalRenderSystem.WarpEnabled == originalWarp &&
                        Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled") == originalEnabled &&
                        Shader.GetGlobalInteger("_OmniRadialDiagnosticMask") == originalMask;
                }
                finally
                {
                    ShaderUtil.allowAsyncCompilation = originalAsync;
                    try
                    {
                        RadialSceneBatchRendererService.SetMode(previousBackend);
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                        report.backendRestored = RadialBatchRendererRegistry.Mode == previousBackend;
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
                        finally { WriteSingleShaderReport(directory, report); }
                    }
                }
            }
            Assert.That(report.referencesRestored && report.assetBytesUnchanged && report.globalsRestored &&
                report.backendRestored && report.sceneSetupRestored, Is.True, "開始時の参照・資産・共有設定・Scene を復元できていません。");
            report.status = "passed";
            WriteSingleShaderReport(directory, report);
        }

        private static void AssertSingleShaderReferences(Dictionary<Renderer, Material[]> slots,
            Dictionary<DecalProjector, Material> projectors,
            Dictionary<Renderer, RadialSceneBatchRendererExclusion> markers,
            Dictionary<Material, string> materialJson, Dictionary<Material, Shader> originalShaders,
            Shader selected, Shader source, bool logarithmic)
        {
            foreach (var pair in slots)
            {
                Material[] actual = pair.Key.sharedMaterials;
                Assert.That(actual.Length, Is.EqualTo(pair.Value.Length));
                for (int index = 0; index < actual.Length; index++)
                {
                    Material original = pair.Value[index];
                    if (original == null || originalShaders[original] != selected || logarithmic)
                        Assert.That(actual[index] == original, Is.True, "対象外または復帰 ON の slot 参照が変化: " + pair.Key.name);
                    else
                    {
                        Assert.That(actual[index] != null && actual[index] != original, Is.True);
                        Assert.That(EditorUtility.IsPersistent(actual[index]), Is.False);
                        Assert.That(actual[index].shader, Is.EqualTo(source));
                        Assert.That(actual[index].hideFlags, Is.EqualTo(HideFlags.HideAndDontSave));
                    }
                }
                if (logarithmic || !pair.Value.Any(item => item != null && originalShaders[item] == selected))
                    Assert.That(pair.Key.GetComponent<RadialSceneBatchRendererExclusion>() == markers[pair.Key], Is.True);
            }
            foreach (var pair in projectors)
                Assert.That(pair.Key.material == pair.Value, Is.True, "床 Lit の選択で Projector 参照を変更してはいけません。");
            foreach (var pair in materialJson)
            {
                Assert.That(pair.Key.shader, Is.EqualTo(originalShaders[pair.Key]), "既存 Material.shader を書き換えてはいけません。");
                Assert.That(EditorJsonUtility.ToJson(pair.Key), Is.EqualTo(pair.Value));
            }
        }

        private static bool IsSingleShaderFloor(Color color) =>
            (color.r > 0.03f && color.r > color.g * 2f && color.r > color.b * 2f) ||
            (color.g > 0.03f && color.g > color.r * 2f && color.g > color.b * 2f);

        private static float SingleShaderColorDifference(Color before, Color after) =>
            Mathf.Max(Mathf.Abs(before.r - after.r), Mathf.Abs(before.g - after.g), Mathf.Abs(before.b - after.b));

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

        private static void WriteSingleShaderReport(string directory, SingleShaderReport report) =>
            File.WriteAllText(Path.Combine(directory, "single-shader-comparison.json"), JsonUtility.ToJson(report, true));
    }
}
