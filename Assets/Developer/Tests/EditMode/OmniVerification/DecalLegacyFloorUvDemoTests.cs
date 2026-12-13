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
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using static Omni.TestSupport.SceneViewTestSupport;

namespace Omni.Verification.Tests
{
    public sealed partial class DecalVerificationSceneTests
    {
        /// <summary>旧式負例が製品Shaderを上書きせず、既知のUV補正文だけを除いていることを確認します。</summary>
        [Test]
        public void LegacyFloorUvGeneratedShader_OnlyRevertsSurfaceInterpolation()
        {
            LegacyFloorUvDemoBuilder.EnsureSource();
            Assert.That(File.Exists(LegacyFloorUvDemoBuilder.ShaderPath), Is.True,
                "承認済みの Editor 生成で LegacyFloorUvDemoBuilder.Build() を先に実行してください。");
            string source = File.ReadAllText(LegacyFloorUvDemoBuilder.SourceShaderPath);
            Assert.That(LegacyFloorUvDemoBuilder.Normalize(File.ReadAllText(LegacyFloorUvDemoBuilder.ShaderPath)),
                Is.EqualTo(LegacyFloorUvDemoBuilder.BuildShaderText(source)));
            var provenance = JsonUtility.FromJson<LegacyFloorUvDemoBuilder.Provenance>(
                File.ReadAllText(LegacyFloorUvDemoBuilder.ProvenancePath));
            Assert.That(provenance.historicalCommit, Is.EqualTo(LegacyFloorUvDemoBuilder.HistoricalCommit));
            Assert.That(provenance.files.Length, Is.EqualTo(LegacyFloorUvDemoBuilder.PassFiles.Length + 1));
            foreach (var record in provenance.files)
            {
                // GUID は生成元 Radial 資産の環境ごとの割当てなので比較しません（内容は SHA256 で検査します）。
                Assert.That(LegacyFloorUvDemoBuilder.FileSha256(record.source), Is.EqualTo(record.sourceSha256));
                Assert.That(LegacyFloorUvDemoBuilder.FileSha256(record.output), Is.EqualTo(record.outputSha256));
            }
            foreach (string file in LegacyFloorUvDemoBuilder.PassFiles)
            {
                string current = File.ReadAllText(LegacyFloorUvDemoBuilder.SourcePassPath(file));
                string negative = LegacyFloorUvDemoBuilder.Normalize(
                    File.ReadAllText(LegacyFloorUvDemoBuilder.OutputRoot + "/" + file));
                Assert.That(negative, Is.EqualTo(LegacyFloorUvDemoBuilder.RevertSurfaceUv(current, file, out int removed)));
                int expected = Path.GetFileName(file) == "LitForwardPass.hlsl" ? 6 : 2;
                if (file.StartsWith(LegacyFloorUvDemoBuilder.FacePlaneFolder, StringComparison.Ordinal)) expected++;
                Assert.That(removed, Is.EqualTo(expected));
                StringAssert.Contains("output.uv *= output.omniDepthPositionOS.w;", current);
                StringAssert.Contains("input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);", current);
                StringAssert.DoesNotContain("output.uv *= output.omniDepthPositionOS.w;", negative);
                StringAssert.DoesNotContain("input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);", negative);
                Assert.Throws<InvalidOperationException>(() => LegacyFloorUvDemoBuilder.RevertSurfaceUv(negative, file, out _));
            }
            Shader positive = AssetDatabase.LoadAssetAtPath<Shader>(LegacyFloorUvDemoBuilder.SourceShaderPath);
            Shader legacy = AssetDatabase.LoadAssetAtPath<Shader>(LegacyFloorUvDemoBuilder.ShaderPath);
            Assert.That(legacy.name, Is.EqualTo(LegacyFloorUvDemoBuilder.ShaderName));
            Assert.That(legacy != positive, Is.True);
            Assert.That(AssetDatabase.AssetPathToGUID(LegacyFloorUvDemoBuilder.ShaderPath),
                Is.Not.EqualTo(AssetDatabase.AssetPathToGUID(LegacyFloorUvDemoBuilder.SourceShaderPath)));
            Assert.That(ShaderUtil.ShaderHasError(legacy), Is.False);
            Assert.That(legacy.GetPropertyCount(), Is.EqualTo(positive.GetPropertyCount()));
            for (int index = 0; index < positive.GetPropertyCount(); index++)
            {
                Assert.That(legacy.GetPropertyName(index), Is.EqualTo(positive.GetPropertyName(index)));
                Assert.That(legacy.GetPropertyType(index), Is.EqualTo(positive.GetPropertyType(index)));
                Assert.That(legacy.GetPropertyFlags(index), Is.EqualTo(positive.GetPropertyFlags(index)));
            }
            Material positiveMaterial = null, legacyMaterial = null;
            try
            {
                positiveMaterial = new Material(positive) { hideFlags = HideFlags.HideAndDontSave };
                legacyMaterial = new Material(legacy) { hideFlags = HideFlags.HideAndDontSave };
                Assert.That(legacyMaterial.passCount, Is.EqualTo(positiveMaterial.passCount));
                for (int pass = 0; pass < positiveMaterial.passCount; pass++)
                    Assert.That(legacyMaterial.GetPassName(pass), Is.EqualTo(positiveMaterial.GetPassName(pass)));
            }
            finally
            {
                if (positiveMaterial != null) Object.DestroyImmediate(positiveMaterial);
                if (legacyMaterial != null) Object.DestroyImmediate(legacyMaterial);
            }
        }

        [Serializable]
        private sealed class HistoricalUvFrame
        {
            public string name;
            public float octaveStep, log2ViewScale;
            public int orangePixels, bluePixels, actualDepthPixels, fixedFloorDepthMissing, invalidPixels;
        }

        [Serializable]
        private sealed class HistoricalUvReport
        {
            public string scope = "Legacy Forward only. Same two-triangle plane amplifies actual pre-fix UV interpolation error; not global radial OFF, old Projector reconstruction, or original Terminal mesh reproduction.";
            public string historicalCommit = LegacyFloorUvDemoBuilder.HistoricalCommit;
            public string currentShader = LegacyFloorUvDemoBuilder.SourceShaderPath;
            public string historicalShader = LegacyFloorUvDemoBuilder.ShaderPath;
            public string fixedMaskPolicy = "Initial real opaque floor depth plus orange/blue, eroded by 4 pixels once; never intersected with later frames. Missing depth in this fixed ROI must be zero.";
            public int fixedFloorPixels;
            public HistoricalUvFrame[] frames = new HistoricalUvFrame[6];
            public Comparison currentStep, currentReturn, historicalStep, historicalReturn;
            public float[] returnMaxColorError = new float[2], returnMaxRawDepthError = new float[2];
            public float[] sameStepCurrentHistoricalDepthError = new float[3];
            public bool sceneSetupRestored, originalReferencesRestored, productSourcesUnchanged, globalsUnchanged, backendRestored;
            public string status = "not-passed";
        }

        /// <summary>橙青の床と固定枠で、同じRadial形状のまま旧UVだけがS依存になることを観測します。</summary>
        [UnityTest]
        public IEnumerator LegacyFloorUvChecker_ReproducesOldSlidingWhileCurrentRemainsFixed() => CaptureHistoricalFloorUv(false);

        [UnityTest]
        public IEnumerator FloorUvDemo_PersistentSceneReproducesOldSlidingWithUnchangedBackend() => CaptureHistoricalFloorUv(true);

        private IEnumerator CaptureHistoricalFloorUv(bool persistentDemo)
        {
            LegacyFloorUvDemoBuilder.EnsureSource();
            LegacyFloorUvGeneratedShader_OnlyRevertsSurfaceInterpolation();
            for (int index = 0; index < SceneManager.sceneCount; index++)
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False, "未保存Sceneは閉じません。");
            SceneSetup[] originalSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restorable = originalSetup.Any(item => item.isLoaded && item.isActive && !string.IsNullOrEmpty(item.path));
            NewSceneSetup bootstrap = NewSceneSetup.EmptyScene;
            if (!restorable)
            {
                Assert.That(SceneManager.sceneCount, Is.EqualTo(1));
                Scene initial = SceneManager.GetSceneAt(0);
                Assert.That(initial.path, Is.Empty);
                GameObject[] roots = initial.GetRootGameObjects();
                bool defaults = roots.Length == 2 && roots.Count(item => item.name == "Main Camera" && item.GetComponent<Camera>() != null) == 1 &&
                    roots.Count(item => item.name == "Directional Light" && item.GetComponent<Light>() != null) == 1 &&
                    roots.All(item => item.transform.childCount == 0 && item.GetComponents<Component>().All(component =>
                        component is Transform || component is Camera || component is AudioListener || component is Light ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalCameraData" ||
                        component.GetType().FullName == "UnityEngine.Rendering.Universal.UniversalAdditionalLightData"));
                Assert.That(roots.Length == 0 || defaults, Is.True, "未知の未保存Sceneは破棄しません。");
                if (defaults) bootstrap = NewSceneSetup.DefaultGameObjects;
            }
            bool warp = RadialGlobalRenderSystem.WarpEnabled;
            int diagnostic = Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled");
            int diagnosticMask = Shader.GetGlobalInteger("_OmniRadialDiagnosticMask");
            Assert.That(warp && diagnostic == 0, Is.True, "対数描画ONのままUVの新旧だけを比較します。");
            RadialSceneBatchBackendMode originalBackend = RadialBatchRendererRegistry.Mode;
            string directory = Path.Combine("TestResults", "DecalLegacyFloorUv", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(directory);
            var report = new HistoricalUvReport();
            if (persistentDemo) report.scope = "Persistent FloorUvDemo assets and floor-only native exclusion; global backend unchanged. Not original Terminal mesh or old Projector reconstruction.";
            var captures = new LightingVerificationCaptureService.Capture[6];
            string[] sourcePaths = LegacyFloorUvDemoBuilder.PassFiles.Select(LegacyFloorUvDemoBuilder.SourcePassPath)
                .Concat(new[] { LegacyFloorUvDemoBuilder.SourceShaderPath, DecalVerificationSceneBuilder.DemoScenePath }).ToArray();
            if (persistentDemo) sourcePaths = sourcePaths.Concat(new[] { LegacyFloorUvDemoBuilder.ScenePath,
                LegacyFloorUvDemoBuilder.CurrentMaterialPath, LegacyFloorUvDemoBuilder.HistoricalMaterialPath,
                LegacyFloorUvDemoBuilder.MeshPath }).ToArray();
            var sourceHashes = sourcePaths.ToDictionary(path => path, LegacyFloorUvDemoBuilder.FileSha256);
            MeshRenderer floor = null;
            RadialSceneBatchRendererExclusion ownedExclusion = null;
            MeshFilter filter = null;
            Mesh originalMesh = null, quad = null;
            Material originalMaterial = null, currentMaterial = null, oldMaterial = null;
            DecalProjector projector = null;
            bool originalProjectorEnabled = false;
            RadialCamera radial = null;
            Omni.Logical.ScalarField originalStep = default;
            try
            {
                if (!persistentDemo) RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Scene scene = EditorSceneManager.OpenScene(persistentDemo ? LegacyFloorUvDemoBuilder.ScenePath :
                    DecalVerificationSceneBuilder.DemoScenePath, OpenSceneMode.Single);
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
                Assert.That(EditorApplication.isCompiling || EditorApplication.isUpdating, Is.False);
                Camera camera = Find<Camera>(scene, DecalVerificationSceneBuilder.CameraName);
                floor = Find<MeshRenderer>(scene, DecalVerificationSceneBuilder.ReceiverName);
                if (persistentDemo)
                    Assert.That(floor.GetComponent<RadialSceneBatchRendererExclusion>()?.enabled, Is.True);
                else
                {
                    Assert.That(floor.GetComponent<RadialSceneBatchRendererExclusion>(), Is.Null,
                        "検証床の既存除外設定を変更しません。");
                    // Editorのsidecar準備はLegacy設定でも走るため、非永続検証材質の床を明示的にNativeへ固定します。
                    ownedExclusion = floor.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
                    ownedExclusion.hideFlags = HideFlags.HideAndDontSave;
                }
                RadialSceneBatchRendererService.ProcessPendingChanges();
                filter = floor.GetComponent<MeshFilter>();
                originalMesh = filter.sharedMesh;
                originalMaterial = floor.sharedMaterial;
                projector = Find<DecalProjector>(scene, DecalVerificationSceneBuilder.ProjectorName);
                originalProjectorEnabled = projector.enabled;
                projector.enabled = false;
                radial = camera.GetComponent<RadialCamera>();
                originalStep = radial.nearClip;
                Assert.That(RenderingRegressionRendererModeSelector.TrySelect(camera, RenderingRegressionRenderingMode.Forward, out string reason), Is.True, reason);
                Assert.That(scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MeshRenderer>())
                    .Count(item => item.name.StartsWith("Decal Footprint ", StringComparison.Ordinal)), Is.EqualTo(4));
                Texture2D checker = AssetDatabase.LoadAssetAtPath<Texture2D>(DecalVerificationSceneBuilder.TerminalCheckerTexturePath);
                Assert.That(checker != null && checker.width == 16 && checker.height == 16 && checker.filterMode == FilterMode.Point, Is.True);
                Assert.That(checker.GetPixels32().All(color => color.a == 255), Is.True);
                if (persistentDemo)
                {
                    Assert.That(originalProjectorEnabled, Is.False);
                    Assert.That(AssetDatabase.GetAssetPath(originalMesh), Is.EqualTo(LegacyFloorUvDemoBuilder.MeshPath));
                    Assert.That(originalMesh.vertexCount, Is.EqualTo(4));
                    currentMaterial = AssetDatabase.LoadAssetAtPath<Material>(LegacyFloorUvDemoBuilder.CurrentMaterialPath);
                    oldMaterial = AssetDatabase.LoadAssetAtPath<Material>(LegacyFloorUvDemoBuilder.HistoricalMaterialPath);
                    Assert.That(currentMaterial != null && oldMaterial != null, Is.True);
                    // 保存済みの現行素材は標準Litのまま保存されている。製品の確保経路（Manager と同じ）でRadial契約へ変換して測る。
                    // 変換は保存素材をその場で書き換えるため、測定の後に標準へ戻す（下の後始末）。
                    bool ensured = Omni.Converter.RadialMaterialPreparationService.TryEnsure(
                        currentMaterial, false, out Material ensuredCurrent, out _, out string ensureReason);
                    Assert.That(ensured && ensuredCurrent != null, Is.True, "標準Litの現行材質をRadial契約へ確保できること: " + ensureReason);
                    currentMaterial = ensuredCurrent;
                    Assert.That(currentMaterial.GetTexture("_BaseMap"), Is.SameAs(checker));
                    Assert.That(oldMaterial.GetTexture("_BaseMap"), Is.SameAs(checker));
                }
                else
                {
                    currentMaterial = new Material(originalMaterial) { hideFlags = HideFlags.HideAndDontSave, name = "Current UV - Radial ON" };
                    currentMaterial.shader = AssetDatabase.LoadAssetAtPath<Shader>(LegacyFloorUvDemoBuilder.SourceShaderPath);
                    currentMaterial.SetTexture("_BaseMap", checker);
                    currentMaterial.SetTextureScale("_BaseMap", Vector2.one);
                    currentMaterial.SetTextureOffset("_BaseMap", Vector2.zero);
                    currentMaterial.SetColor("_BaseColor", Color.white);
                    oldMaterial = new Material(currentMaterial) { hideFlags = HideFlags.HideAndDontSave, name = "Historical UV only - Radial ON" };
                    oldMaterial.shader = AssetDatabase.LoadAssetAtPath<Shader>(LegacyFloorUvDemoBuilder.ShaderPath);
                    quad = CreateHistoricalUvQuad(originalMesh.bounds);
                    filter.sharedMesh = quad;
                }
                // S 相当の値。写像の S は 1 に固定なので、View Scale M = 1/値 として与えます。
                float[] steps = { .01f, 1f, .01f };
                for (int stage = 0; stage < 6; stage++)
                {
                    floor.sharedMaterial = stage < 3 ? currentMaterial : oldMaterial;
                    radial.SetViewScale(1f / (steps[stage % 3]));
                    RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(floor);
                    EditorApplication.QueuePlayerLoopUpdate();
                    SceneView.RepaintAll();
                    yield return null;
                    Assert.That(floor.forceRenderingOff, Is.False, "Legacy床が抑止されている場合は測定しません。");
                    if (persistentDemo) Assert.That(RadialBatchRendererRegistry.Mode, Is.EqualTo(originalBackend));
                    string stem = (stage < 3 ? "current-" : "historical-") + stage % 3 + "-S" + steps[stage % 3].ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                    // カメラ専用の Volume stack を作る前に、通常描画で URP を初期化します。
                    if (!UnityEngine.Rendering.VolumeManager.instance.isInitialized)
                    {
                        RenderTexture warmup = RenderTexture.GetTemporary(512, 512, 24);
                        try
                        {
                            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                                new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = warmup });
                            Assert.That(UnityEngine.Rendering.VolumeManager.instance.isInitialized, Is.True);
                            TestContext.WriteLine("URP initialized by a standard render request before the existing comparison.");
                        }
                        finally
                        {
                            RenderTexture.ReleaseTemporary(warmup);
                        }
                    }
                    captures[stage] = LightingVerificationCaptureService.CaptureHdr(camera, floor, directory, stem,
                        512, 512, requireInputBuffers: true, captureRendererMask: false);
                    var capture = captures[stage];
                    var frame = report.frames[stage] = new HistoricalUvFrame
                    {
                        name = stem, octaveStep = capture.RadialGpuFrame.RadialScale, log2ViewScale = capture.RadialGpuFrame.Log2ViewScale
                    };
                    for (int pixel = 0; pixel < capture.Pixels.Length; pixel++)
                    {
                        Color color = capture.Pixels[pixel];
                        float raw = capture.DepthPixels[pixel].g;
                        if (!float.IsFinite(raw) || !float.IsFinite(color.r) || !float.IsFinite(color.g) || !float.IsFinite(color.b)) frame.invalidPixels++;
                        if (HistoricalUvHasDepth(raw)) frame.actualDepthPixels++;
                        if (IsOrange(color)) frame.orangePixels++;
                        if (IsBlue(color)) frame.bluePixels++;
                    }
                    File.WriteAllText(Path.Combine(directory, "historical-uv.json"), JsonUtility.ToJson(report, true));
                }
                // 唯一のorange/blue表面はopaque床です。初回の実深度＋床色を固定し、後の欠落で評価領域を縮めません。
                bool[] rawFloor = captures[0].Pixels.Select((color, pixel) => (IsOrange(color) || IsBlue(color)) &&
                    HistoricalUvHasDepth(captures[0].DepthPixels[pixel].g)).ToArray();
                var fixedFloor = new bool[rawFloor.Length];
                for (int y = 4; y < captures[0].Height - 4; y++)
                for (int x = 4; x < captures[0].Width - 4; x++)
                    fixedFloor[y * captures[0].Width + x] = Interior(rawFloor, captures[0].Width, x, y);
                report.fixedFloorPixels = fixedFloor.Count(value => value);
                Assert.That(report.fixedFloorPixels, Is.GreaterThan(4096));
                for (int stage = 0; stage < captures.Length; stage++)
                {
                    var capture = captures[stage];
                    Array.Copy(fixedFloor, capture.Mask, fixedFloor.Length);
                    Assert.That(capture.HasRadialSnapshot && capture.RadialActive, Is.True);
                    AssertStepCurve(capture, steps[stage % 3]);
                    // 段は M を変えるので、M が一時的な投影から戻らないことは、同じ段の最初の撮影との一致で確かめます。
                    Assert.That(capture.RadialGpuFrame.Log2ViewScale,
                        Is.EqualTo(captures[Array.IndexOf(steps, steps[stage % 3])].RadialGpuFrame.Log2ViewScale));
                    Assert.That(capture.CameraPosition, Is.EqualTo(captures[0].CameraPosition));
                    Assert.That(capture.ViewMatrix, Is.EqualTo(captures[0].ViewMatrix));
                    Assert.That(report.frames[stage].invalidPixels, Is.Zero);
                    Assert.That(report.frames[stage].orangePixels, Is.GreaterThan(1024));
                    Assert.That(report.frames[stage].bluePixels, Is.GreaterThan(1024));
                    for (int pixel = 0; pixel < fixedFloor.Length; pixel++)
                        if (fixedFloor[pixel] && !HistoricalUvHasDepth(capture.DepthPixels[pixel].g)) report.frames[stage].fixedFloorDepthMissing++;
                    Assert.That(report.frames[stage].fixedFloorDepthMissing, Is.Zero,
                        "実床depthの欠落をUV移動と誤認しません。");
                }
                report.currentStep = Compare(captures[0], captures[1], "current-S0p01-to-1", true);
                report.currentReturn = Compare(captures[0], captures[2], "current-return", true);
                report.historicalStep = Compare(captures[3], captures[4], "historical-S0p01-to-1", true);
                report.historicalReturn = Compare(captures[3], captures[5], "historical-return", true);
                for (int stage = 0; stage < 3; stage++)
                for (int pixel = 0; pixel < fixedFloor.Length; pixel++)
                {
                    if (!fixedFloor[pixel]) continue;
                    report.sameStepCurrentHistoricalDepthError[stage] = Mathf.Max(report.sameStepCurrentHistoricalDepthError[stage],
                        Mathf.Abs(captures[stage].DepthPixels[pixel].g - captures[stage + 3].DepthPixels[pixel].g));
                    if (stage >= 2) continue;
                    int first = stage * 3;
                    Color a = captures[first].Pixels[pixel], b = captures[first + 2].Pixels[pixel];
                    report.returnMaxColorError[stage] = Mathf.Max(report.returnMaxColorError[stage], Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b));
                    report.returnMaxRawDepthError[stage] = Mathf.Max(report.returnMaxRawDepthError[stage],
                        Mathf.Abs(captures[first].DepthPixels[pixel].g - captures[first + 2].DepthPixels[pixel].g));
                }
                File.WriteAllText(Path.Combine(directory, "historical-uv.json"), JsonUtility.ToJson(report, true));
                Assert.That(report.currentStep.passed && report.currentReturn.passed && report.historicalReturn.passed, Is.True);
                Assert.That(report.historicalStep.measuredPixels, Is.GreaterThanOrEqualTo(4096));
                Assert.That(report.historicalStep.cyanReference >= .05f && report.historicalStep.cyanCandidate >= .05f &&
                    report.historicalStep.magentaReference >= .05f && report.historicalStep.magentaCandidate >= .05f, Is.True);
                Assert.That(report.historicalStep.changedColorFraction, Is.GreaterThan(.005f),
                    "旧式の滑りを検出できませんでした。人工offsetや判定緩和で再現済みにしません。");
                Assert.That(report.historicalStep.changedColorFraction, Is.GreaterThan(report.currentStep.changedColorFraction + .005f));
                Assert.That(report.sameStepCurrentHistoricalDepthError.All(value => value <= 1e-5f), Is.True,
                    "同じSで新旧の形状/depthが違う場合はUV単独比較ではありません。");
                Assert.That(report.returnMaxColorError.All(value => value <= .002f) && report.returnMaxRawDepthError.All(value => value <= 1e-5f), Is.True);
                report.status = "measurement-passed; restoration-pending";
            }
            finally
            {
                try
                {
                    if (persistentDemo)
                    {
                        // 持続Sceneの保存素材は標準Litのまま残す（測定で変換したRadial材質を、保存されていた標準へ戻す）。
                        Material saved = AssetDatabase.LoadAssetAtPath<Material>(LegacyFloorUvDemoBuilder.CurrentMaterialPath);
                        Shader standard = AssetDatabase.LoadAssetAtPath<Shader>(LegacyFloorUvDemoBuilder.StandardLitPath);
                        if (saved != null && standard != null && saved.shader != standard)
                        {
                            saved.shader = standard;
                            EditorUtility.SetDirty(saved);
                        }
                    }
                    if (floor != null) { floor.sharedMaterial = originalMaterial; RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(floor); }
                    if (filter != null) filter.sharedMesh = originalMesh;
                    if (ownedExclusion != null) Object.DestroyImmediate(ownedExclusion);
                    if (projector != null) projector.enabled = originalProjectorEnabled;
                    if (radial != null) radial.nearClip = originalStep;
                    report.originalReferencesRestored = floor != null && floor.sharedMaterial == originalMaterial && filter.sharedMesh == originalMesh &&
                        projector != null && projector.enabled == originalProjectorEnabled && radial != null && (Omni.Logical.Scalar)radial.nearClip == (Omni.Logical.Scalar)originalStep;
                    foreach (var capture in captures) capture?.Dispose();
                    if (!persistentDemo && currentMaterial != null) Object.DestroyImmediate(currentMaterial);
                    if (!persistentDemo && oldMaterial != null) Object.DestroyImmediate(oldMaterial);
                    if (quad != null) Object.DestroyImmediate(quad);
                    report.productSourcesUnchanged = sourceHashes.All(item => LegacyFloorUvDemoBuilder.FileSha256(item.Key) == item.Value);
                    report.globalsUnchanged = RadialGlobalRenderSystem.WarpEnabled == warp &&
                        Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled") == diagnostic &&
                        Shader.GetGlobalInteger("_OmniRadialDiagnosticMask") == diagnosticMask;
                }
                finally
                {
                    try
                    {
                        if (restorable) EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                        else EditorSceneManager.NewScene(bootstrap, NewSceneMode.Single);
                        SceneSetup[] restored = EditorSceneManager.GetSceneManagerSetup();
                        report.sceneSetupRestored = restorable
                            ? originalSetup.Length == restored.Length && originalSetup.Select((item, index) => item.path == restored[index].path &&
                                item.isActive == restored[index].isActive && item.isLoaded == restored[index].isLoaded).All(value => value)
                            : SceneManager.sceneCount == 1 && SceneManager.GetActiveScene().path.Length == 0 && !SceneManager.GetActiveScene().isDirty;
                    }
                    finally
                    {
                        RadialSceneBatchRendererService.SetMode(originalBackend);
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                        report.backendRestored = RadialBatchRendererRegistry.Mode == originalBackend;
                        File.WriteAllText(Path.Combine(directory, "historical-uv.json"), JsonUtility.ToJson(report, true));
                    }
                }
            }
            Assert.That(report.originalReferencesRestored && report.productSourcesUnchanged && report.globalsUnchanged &&
                report.sceneSetupRestored && report.backendRestored, Is.True);
            report.status = "passed: authentic historical UV slip on diagnostic quad; not Terminal original-mesh acceptance";
            File.WriteAllText(Path.Combine(directory, "historical-uv.json"), JsonUtility.ToJson(report, true));
        }

        private static bool HistoricalUvHasDepth(float raw) => float.IsFinite(raw) &&
            (SystemInfo.usesReversedZBuffer ? raw > 1e-7f : raw < 1f - 1e-7f);

        private static Mesh CreateHistoricalUvQuad(Bounds originalBounds)
        {
            Assert.That(originalBounds.size.y, Is.LessThan(1e-5f), "同一平面だけを粗分割します。");
            float x0 = originalBounds.min.x, x1 = originalBounds.max.x, z0 = originalBounds.min.z, z1 = originalBounds.max.z;
            float y = originalBounds.center.y;
            var mesh = new Mesh { name = "Historical UV diagnostic - same plane, two triangles", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = new[] { new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x0, y, z1), new Vector3(x1, y, z1) };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.normals = Enumerable.Repeat(Vector3.up, 4).ToArray();
            mesh.tangents = Enumerable.Repeat(new Vector4(1f, 0f, 0f, -1f), 4).ToArray();
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
