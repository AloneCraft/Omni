using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        [UnityTest]
        public IEnumerator Depth_IndividualLitShaderRoundTripReachesRealDraw() => CompareIndividualShader(
            "Assets/Omni/Verification/Functions/Depth/D03_DepthPrimingPasses.unity",
            "Depth prepass front cyan", "Depth-Single-Lit");

        [UnityTest]
        public IEnumerator Isolation_IndividualLitShaderRoundTripReachesRealDraw() => CompareIndividualShader(
            "Assets/Omni/Verification/Functions/Isolation/Omni_Test_RenderBuffers.unity",
            "Depth and normal witness", "Isolation-Single-Lit", isolateMeshShader: true);

        [UnityTest]
        public IEnumerator Lighting_IndividualLitShaderRoundTripReachesRealDraw() => CompareIndividualShader(
            "Assets/Omni/Verification/Functions/Lighting/RealtimeShadows.unity",
            "Omni Scene BRG Receiver Floor", "Lighting-Single-Lit");

        private static IEnumerator CompareIndividualShader(string scenePath, string targetName, string label,
            bool isolateMeshShader = false)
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
            int originalDiagnostic = Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled");
            int originalMask = Shader.GetGlobalInteger("_OmniRadialDiagnosticMask");
            Assert.That(originalWarp, Is.True);
            Assert.That(originalDiagnostic, Is.Zero);
            RadialSceneBatchBackendMode originalBackend = RadialBatchRendererRegistry.Mode;
            bool originalAsync = ShaderUtil.allowAsyncCompilation;
            string directory = Path.Combine("TestResults", "FunctionsShaderComparison",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + label);
            Directory.CreateDirectory(directory);
            var slots = new Dictionary<Renderer, Material[]>();
            var projectors = new Dictionary<DecalProjector, Material>();
            var materials = new Dictionary<Material, string>();
            var shaders = new Dictionary<Material, Shader>();
            var markers = new Dictionary<Renderer, RadialSceneBatchRendererExclusion>();
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            var fixtureRendererMaterials = new Dictionary<Renderer, Material[]>();
            var fixtureProjectorMaterials = new Dictionary<DecalProjector, Material>();
            var fixtureTerrainMaterials = new Dictionary<Terrain, Material>();
            FunctionsSingleShaderComparisonSession session = null;
            Shader selected = null;
            Shader source = null;
            bool[] baselineMask = null;
            Color[] baselineColor = null;
            float[] baselineDepth = null;
            bool baselineSuppressed = false;
            int changedPixels = 0;
            int returnDepthDisagreement = 0;
            float returnMaximumDepthDifference = 0f;
            float returnMaximumColorDifference = 0f;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                Scene opened = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                double deadline = EditorApplication.timeSinceStartup + 10.0;
                while (EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(deadline));
                    yield return null;
                }
                Camera camera = ResolveCamera(opened);
                MeshRenderer target = opened.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>(true))
                    .Single(item => item.name == targetName);
                Assert.That(target.enabled && target.gameObject.activeInHierarchy, Is.True);
                if (label == "Depth-Single-Lit")
                {
                    Material alphaClip = AssetDatabase.LoadAssetAtPath<Material>(
                        "Assets/Omni/Verification/Generated/Materials/RenderingRegression_AlphaClip.mat");
                    Assert.That(alphaClip, Is.Not.Null);
                    Assert.That(FunctionsSingleShaderComparisonSession.TryResolveSourceShader(alphaClip,
                        out _, out string unsupportedReason), Is.False);
                    Assert.That(unsupportedReason, Does.Contain("opaque Lit"),
                        "既知 Shader でも alpha-clip 材質を無条件に Lit fallback してはいけません。");
                }
                if (isolateMeshShader)
                {
                    // 元 fixture の RadialGlobalLit には非対応のalpha clipと
                    // Line/Skinned/TrailRendererが混在する。現実Scene全体のShaderを
                    // 対応済みと偽らず、検証中だけ対象以外の同Shader参照を一時隔離する。
                    var actualChoice = FunctionsSingleShaderComparisonSession.GetAvailableShaders()
                        .Single(item => item.Shader == target.sharedMaterial.shader);
                    Assert.That(actualChoice.Supported, Is.False,
                        "非 MeshRenderer と共有する現実 Shader を対応済みと表示してはいけません。");
                    Assert.That(actualChoice.Reason, Is.Not.Empty);
                    Shader targetShader = target.sharedMaterial.shader;
                    Material replacement = AssetDatabase.LoadAssetAtPath<Material>(
                        "Assets/Omni/Verification/Generated/Lighting/Materials/OmniDiffuse.mat");
                    Assert.That(replacement, Is.Not.Null);
                    Assert.That(replacement.shader, Is.Not.EqualTo(targetShader));
                    foreach (GameObject root in opened.GetRootGameObjects())
                    {
                        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                        {
                            if (renderer == target) continue;
                            Material[] original = renderer.sharedMaterials;
                            if (!original.Any(item => item != null && item.shader == targetShader)) continue;
                            fixtureRendererMaterials.Add(renderer, original);
                            renderer.sharedMaterials = original.Select(item => item != null && item.shader == targetShader
                                ? replacement : item).ToArray();
                            RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(renderer);
                        }
                        foreach (DecalProjector projector in root.GetComponentsInChildren<DecalProjector>(true))
                        {
                            if (projector.material == null || projector.material.shader != targetShader) continue;
                            fixtureProjectorMaterials.Add(projector, projector.material);
                            projector.material = replacement;
                        }
                        foreach (Terrain terrain in root.GetComponentsInChildren<Terrain>(true))
                        {
                            if (terrain.materialTemplate == null || terrain.materialTemplate.shader != targetShader) continue;
                            fixtureTerrainMaterials.Add(terrain, terrain.materialTemplate);
                            terrain.materialTemplate = replacement;
                        }
                    }
                }
                selected = target.sharedMaterial.shader;
                Assert.That(FunctionsSingleShaderComparisonSession.TryResolveSourceShader(target.sharedMaterial,
                    out source, out string reason), Is.True, reason);
                Assert.That(source.name, Is.EqualTo("Universal Render Pipeline/Lit"));
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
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
                foreach (Material material in slots.Values.SelectMany(item => item).Concat(projectors.Values)
                    .Where(item => item != null).Distinct())
                {
                    materials.Add(material, EditorJsonUtility.ToJson(material));
                    shaders.Add(material, material.shader);
                    RememberSingleShaderAsset(hashes, AssetDatabase.GetAssetPath(material));
                    RememberSingleShaderAsset(hashes, AssetDatabase.GetAssetPath(material.shader));
                }
                RememberSingleShaderAsset(hashes, AssetDatabase.GetAssetPath(source));
                RememberSingleShaderAsset(hashes, scenePath);
                Material idMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                    "Assets/Omni/Verification/Generated/Lighting/Materials/OmniDiffuse.mat");
                Assert.That(idMaterial, Is.Not.Null);
                Assert.That(idMaterial.FindPass("ScenePickingPass"), Is.GreaterThanOrEqualTo(0));
                session = new FunctionsSingleShaderComparisonSession(selected);
                for (int stage = 0; stage < 3; stage++)
                {
                    bool on = stage != 1;
                    session.SetLogarithmic(on);
                    EditorApplication.QueuePlayerLoopUpdate();
                    SceneView.RepaintAll();
                    yield return null;
                    session.ValidateCurrentState();
                    AssertSingleShaderReferences(slots, projectors, markers, materials, shaders,
                        selected, source, on);
                    Assert.That(RadialGlobalRenderSystem.WarpEnabled, Is.EqualTo(originalWarp));
                    Assert.That(Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled"), Is.EqualTo(originalDiagnostic));
                    Assert.That(Shader.GetGlobalInteger("_OmniRadialDiagnosticMask"), Is.EqualTo(originalMask));
                    if (stage == 0) baselineSuppressed = target.forceRenderingOff;
                    else Assert.That(target.forceRenderingOff, Is.EqualTo(on && baselineSuppressed),
                        "選択 Renderer の BRG 抑止/Legacy 復帰が不正です。");
                    using var capture = LightingVerificationCaptureService.CaptureHdr(camera, target, directory,
                        stage + (on ? "-on" : "-off"), 256, 256,
                        requireInputBuffers: true, captureRendererMask: false);
                    // 実ShaderにPicking passが無いfixtureでも、同じRadial契約の生成Litを
                    // ID描画だけに用い、実Cameraの色・深度と交差する画素を確認する。
                    bool[] idMask = on
                        ? LightingVerificationCaptureService.CaptureRendererGpuMaskWithMaterialForTests(
                            camera, target, idMaterial, capture, directory, stage + "-on")
                        : null;
                    Observation observation = Observe(camera, true, capture);
                    Assert.That(observation.hasSnapshot && observation.radialActive && observation.gpuMode >= 0f, Is.True);
                    Assert.That(observation.invalidDepthPixels, Is.Zero);
                    Assert.That(observation.finiteDepthPixels, Is.EqualTo(256 * 256));
                    if (stage == 0)
                    {
                        baselineMask = idMask.Select((value, pixel) => value &&
                            IsVisibleDepth(capture.DepthPixels[pixel].g) &&
                            capture.Pixels[pixel].maxColorComponent > 0.02f).ToArray();
                        Assert.That(baselineMask.Count(value => value), Is.GreaterThan(32),
                            "対象 Renderer の ID、可視 depth、実色の共通領域がありません。背景だけの比較は拒否します。");
                        baselineColor = capture.Pixels.ToArray();
                        baselineDepth = capture.DepthPixels.Select(value => value.g).ToArray();
                    }
                    else
                    {
                        for (int pixel = 0; pixel < baselineMask.Length; pixel++)
                        {
                            if (!baselineMask[pixel]) continue;
                            float depth = capture.DepthPixels[pixel].g;
                            float difference = SingleShaderColorDifference(baselineColor[pixel], capture.Pixels[pixel]);
                            if (stage == 1 && (difference > 0.002f || Mathf.Abs(depth - baselineDepth[pixel]) > 1e-5f))
                                changedPixels++;
                            if (stage == 2)
                            {
                                if (!idMask[pixel] || !IsVisibleDepth(depth)) returnDepthDisagreement++;
                                returnMaximumDepthDifference = Mathf.Max(returnMaximumDepthDifference,
                                    Mathf.Abs(depth - baselineDepth[pixel]));
                                returnMaximumColorDifference = Mathf.Max(returnMaximumColorDifference, difference);
                            }
                        }
                    }
                }
                Assert.That(changedPixels, Is.GreaterThan(32), "OFF が選択 Shader の実描画に作用していません。");
                Assert.That(returnDepthDisagreement, Is.Zero, "ON 復帰後に対象描画が戻っていません。");
                Assert.That(returnMaximumDepthDifference, Is.LessThanOrEqualTo(1e-5f));
                Assert.That(returnMaximumColorDifference, Is.LessThanOrEqualTo(0.002f));
            }
            finally
            {
                try
                {
                    session?.Dispose();
                    if (selected != null && slots.Count != 0)
                        AssertSingleShaderReferences(slots, projectors, markers, materials, shaders,
                            selected, source, logarithmic: true);
                    foreach (var pair in fixtureRendererMaterials)
                    {
                        pair.Key.sharedMaterials = pair.Value;
                        RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(pair.Key);
                        Assert.That(pair.Key.sharedMaterials, Is.EqualTo(pair.Value),
                            "Isolation の一時Renderer材質を復元できません: " + pair.Key.name);
                    }
                    foreach (var pair in fixtureProjectorMaterials) pair.Key.material = pair.Value;
                    foreach (var pair in fixtureTerrainMaterials) pair.Key.materialTemplate = pair.Value;
                    Assert.That(hashes.All(item => File.Exists(item.Key) && SingleShaderFileHash(item.Key) == item.Value),
                        Is.True, "Scene/Material/Shader 資産が変更されました。");
                }
                finally
                {
                    ShaderUtil.allowAsyncCompilation = originalAsync;
                    try
                    {
                        RadialSceneBatchRendererService.SetMode(originalBackend);
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                    }
                    finally
                    {
                        if (restorable) EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                        else EditorSceneManager.NewScene(bootstrap, NewSceneMode.Single);
                    }
                }
            }
            Assert.That(RadialBatchRendererRegistry.Mode, Is.EqualTo(originalBackend));
            Assert.That(RadialGlobalRenderSystem.WarpEnabled, Is.EqualTo(originalWarp));
            Assert.That(Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled"), Is.EqualTo(originalDiagnostic));
            Assert.That(Shader.GetGlobalInteger("_OmniRadialDiagnosticMask"), Is.EqualTo(originalMask));
            Assert.That(restorable ? SameSetup(originalSetup, EditorSceneManager.GetSceneManagerSetup()) :
                SceneManager.sceneCount == 1 && !SceneManager.GetSceneAt(0).isDirty, Is.True);
        }
    }
}
