using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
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
        /// <summary>
        /// Terminalの元meshを原点の所有Additive Sceneへ配置し、白い背面・ロゴ・球の順に追加する。
        /// Lightmapを使わず一定SHと単一ライトで比較し、反射軸では元Sceneの焼成cubemapを参照する。
        /// </summary>
        private static IEnumerator RunTerminalBallReduction()
        {
            Scene terminal = SceneManager.GetSceneByPath(TerminalScenePath);
            if (!terminal.IsValid() || !terminal.isLoaded) throw new InvalidOperationException("TerminalScene must be loaded.");
            Transform ball = terminal.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(item => item.name == "UnityMaterialBall");
            Camera sourceCamera = terminal.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == "MainCamera");
            Transform sourceBallPart = ball.Find("Ball/Ball_Part");
            Mesh sourceBallMesh = sourceBallPart.GetComponent<MeshFilter>().sharedMesh;
            if (sourceBallMesh == null ||
                !Omni.Logical.RenderPose.TryResolve(sourceBallPart, out Omni.Logical.RenderPose sourceBallPose) ||
                !sourceBallPose.TryGetWorldAabb(sourceBallMesh.bounds, out Omni.Logical.Aabb physicalBallBounds))
                throw new InvalidOperationException("Cannot resolve physical ball bounds from RenderPose and Mesh.bounds.");
            Omni.Logical.Position3 physicalCenter = physicalBallBounds.Center;
            string runId = "terminal-ball-reduction-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            string output = Path.GetFullPath(Path.Combine("TestResults", "TerminalSsao", runId));
            Directory.CreateDirectory(output);
            var report = new StringBuilder("runId=" + runId + "\nacceptance=UNVERIFIED\n");
            report.AppendLine("fixture=owned unsaved additive scene at origin; unused-layer Camera.scene=default culling; no main SceneView/GameView operation");
            report.AppendLine($"sourceBallDisplayBounds={sourceBallPart.GetComponent<Renderer>().bounds}; sourceBallMeshBounds={sourceBallMesh.bounds}; physicalBoundsPrecisionGuaranteed={sourceBallPose.PrecisionGuaranteed}");
            report.AppendLine("lighting=constant custom SH ambient 0.2; one directional light; no baked lightmaps; reflection baseline disabled, source-probes case references source baked cubemaps");
            report.AppendLine("reflectionProbeGuarantee=source baked cubemaps are referenced by temporary Custom probes at physical relative positions; selected probes must belong to fixture; source BRG reflection mapping is not certified");
            report.AppendLine("backend=Legacy MeshRenderer fixture; this does not certify BRG");
            string reportPath = Path.Combine(output, "summary.txt");
            Scene previousActive = SceneManager.GetActiveScene();
            int previousSceneCount = SceneManager.sceneCount;
            Scene fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            if (!SceneManager.SetActiveScene(previousActive))
            {
                EditorSceneManager.CloseScene(fixture, true);
                throw new InvalidOperationException("Ball fixture could not restore the active source scene.");
            }
            bool terminalDirty = terminal.isDirty;
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            var materials = new List<Material>();
            IsolationFeatureSlot slot = null;
            bool completed = false;
            bool sourceProbeReproductionIsolated = true;
            try
            {
                SetTerminalLightingBackend(RadialSceneBatchBackendMode.Legacy);
                var renderers = new List<MeshRenderer>();
                var originals = new List<Material>();
                var converted = new List<Material>();
                var sourceMaterials = new List<Material>();
                var sourceReflectionProbeUsages = new List<ReflectionProbeUsage>();
                var fixtureReflectionProbes = new List<ReflectionProbe>();
                var probeAnchors = new List<Transform>();
                var logoMasks = new Dictionary<string, bool[]>();
                string[] names = { "Front_Part", "Front_Part_Logo", "Ball_Part" };
                // Camera.sceneをdefaultに戻しても元SceneのRendererを描かない専用layerを選ぶ。
                int controlLayer = -1;
                for (int candidate = 31; candidate >= 28; candidate--)
                {
                    if (!string.IsNullOrEmpty(LayerMask.LayerToName(candidate))) continue;
                    bool occupied = false;
                    for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount && !occupied; sceneIndex++)
                    {
                        Scene loaded = SceneManager.GetSceneAt(sceneIndex);
                        if (!loaded.isLoaded || loaded == fixture) continue;
                        occupied = loaded.GetRootGameObjects()
                            .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                            .Any(renderer => renderer.gameObject.layer == candidate);
                    }
                    if (occupied) continue;
                    controlLayer = candidate;
                    break;
                }
                if (controlLayer < 0)
                    throw new InvalidOperationException("No unused layer is available for the ball reduction fixture.");
                report.AppendLine($"fixtureLayer={controlLayer}; named={LayerMask.LayerToName(controlLayer)}");
                Shader productShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Radial/Universal Render Pipeline/Shaders/Lit.shader");
                if (productShader == null || ShaderUtil.ShaderHasError(productShader)) throw new InvalidOperationException("Product Lit shader unavailable.");
                for (int i = 0; i < names.Length; i++)
                {
                    Transform source = ball.Find("Ball/" + names[i]);
                    Mesh mesh = source.GetComponent<MeshFilter>().sharedMesh;
                    if (mesh == null ||
                        !Omni.Logical.RenderPose.TryResolve(source, out Omni.Logical.RenderPose physicalPose) ||
                        !physicalPose.TryGetRelative(physicalCenter, out Omni.Logical.Vector3 physicalRelative) ||
                        !physicalRelative.TryToFloat3(out Unity.Mathematics.float3 physicalPosition))
                        throw new InvalidOperationException("Cannot resolve physical ball part position: " + names[i]);
                    var owner = new GameObject(names[i]);
                    SceneManager.MoveGameObjectToScene(owner, fixture);
                    owner.layer = controlLayer;
                    owner.transform.SetPositionAndRotation(
                        new Vector3(physicalPosition.x, physicalPosition.y, physicalPosition.z), source.rotation);
                    owner.transform.localScale = source.lossyScale;
                    owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                    MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
                    var anchorOwner = new GameObject(names[i] + " Physical Probe Anchor");
                    SceneManager.MoveGameObjectToScene(anchorOwner, fixture);
                    anchorOwner.transform.position = owner.transform.TransformPoint(mesh.bounds.center);
                    probeAnchors.Add(anchorOwner.transform);
                    renderer.lightProbeUsage = LightProbeUsage.CustomProvided;
                    renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    renderer.shadowCastingMode = ShadowCastingMode.On;
                    renderer.receiveShadows = true;
                    string sourceMaterialPath = AssetDatabase.GetAssetPath(source.GetComponent<Renderer>().sharedMaterial)
                        .Replace("Assets/Radial/Project/", "Assets/");
                    Material sourceMaterial = AssetDatabase.LoadAssetAtPath<Material>(sourceMaterialPath);
                    if (sourceMaterial == null) throw new InvalidOperationException("Missing source material: " + sourceMaterialPath);
                    sourceMaterials.Add(sourceMaterial);
                    sourceReflectionProbeUsages.Add(source.GetComponent<Renderer>().reflectionProbeUsage);
                    Material native = new Material(sourceMaterial) { hideFlags = HideFlags.HideAndDontSave };
                    Material omni = new Material(sourceMaterial) { shader = productShader, hideFlags = HideFlags.HideAndDontSave };
                    ConfigureBallReductionMaterial(native);
                    ConfigureBallReductionMaterial(omni);
                    materials.Add(native); materials.Add(omni);
                    originals.Add(native); converted.Add(omni); renderers.Add(renderer);
                    renderer.sharedMaterial = native;
                    report.AppendLine($"part={names[i]}; mesh={AssetDatabase.GetAssetPath(mesh)}; meshBounds={mesh.bounds}; material={sourceMaterialPath}; physicalPosition={owner.transform.position}; physicalProbeAnchor={anchorOwner.transform.position}; precisionGuaranteed={physicalPose.PrecisionGuaranteed}; sourceReflectionProbeUsage={sourceReflectionProbeUsages[i]}; sourceEnvironmentReflections={sourceMaterial.GetFloat("_EnvironmentReflections"):R}; pose={owner.transform.localToWorldMatrix}");
                }
                ApplyBallReductionAmbient(renderers, .2f);
                var lightOwner = new GameObject("Controlled Directional Light");
                SceneManager.MoveGameObjectToScene(lightOwner, fixture);
                Light sun = lightOwner.AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.color = Color.white;
                sun.intensity = 1f;
                sun.shadows = LightShadows.Soft;
                lightOwner.transform.rotation = RenderSettings.sun != null ? RenderSettings.sun.transform.rotation : Quaternion.Euler(50f, -30f, 0f);
                var cameraOwner = new GameObject("Ball Reduction Camera");
                SceneManager.MoveGameObjectToScene(cameraOwner, fixture);
                Camera camera = cameraOwner.AddComponent<Camera>();
                camera.scene = default(Scene);
                camera.cullingMask = 1 << controlLayer;
                camera.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.04f, .04f, .04f, 0f);
                camera.allowHDR = true;
                camera.allowMSAA = false;
                camera.fieldOfView = 40f;
                camera.nearClipPlane = .03f;
                camera.farClipPlane = 30f;
                camera.aspect = 1f;
                if (!Omni.Logical.RenderPose.TryResolve(sourceCamera.transform, out Omni.Logical.RenderPose physicalCameraPose) ||
                    !physicalCameraPose.TryGetRelative(physicalCenter, out Omni.Logical.Vector3 cameraRelative) ||
                    !cameraRelative.TryToFloat3(out Unity.Mathematics.float3 physicalCameraPosition))
                    throw new InvalidOperationException("Cannot resolve physical source camera position.");
                Vector3 cameraDirection = new Vector3(
                    physicalCameraPosition.x, physicalCameraPosition.y, physicalCameraPosition.z);
                if (!float.IsFinite(cameraDirection.sqrMagnitude) || cameraDirection.sqrMagnitude < .01f)
                    throw new InvalidOperationException("Physical source camera overlaps the ball.");
                cameraOwner.transform.position = cameraDirection.normalized * 2.2f;
                cameraOwner.transform.rotation = Quaternion.LookRotation(-cameraOwner.transform.position, Vector3.up);
                report.AppendLine($"physicalSourceCameraRelative={cameraDirection}; fixtureCameraPosition={cameraOwner.transform.position}; cameraPrecisionGuaranteed={physicalCameraPose.PrecisionGuaranteed}");
                var additional = cameraOwner.AddComponent<UniversalAdditionalCameraData>();
                additional.SetRenderer(ResolveTerminalSsaoRendererIndex(sourceCamera, (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline));
                additional.renderPostProcessing = false;
                additional.antialiasing = AntialiasingMode.None;
                ScriptableRenderer beforeWarmup = additional.scriptableRenderer;
                report.AppendLine("rendererBeforeWarmup=" + DescribeBallReductionRenderer(beforeWarmup));
                string rendererAtBeginCameraRendering = "not-called";
                void RecordWarmupRenderer(ScriptableRenderContext context, Camera renderingCamera)
                {
                    if (renderingCamera == camera)
                        rendererAtBeginCameraRendering = DescribeBallReductionRenderer(additional.scriptableRenderer);
                }
                RenderPipelineManager.beginCameraRendering += RecordWarmupRenderer;
                try
                {
                    // Terminal本体の非ゼロRunと同じく、Feature枠の複製前にCameraを一度描画する。
                    LightingVerificationCaptureService.CaptureHdr(camera, renderers[0], output,
                        "renderer-warmup", 512, 512, requireInputBuffers: true,
                        captureRendererMask: false, previewDisplayColor: true);
                }
                finally
                {
                    RenderPipelineManager.beginCameraRendering -= RecordWarmupRenderer;
                }
                ScriptableRenderer afterWarmup = additional.scriptableRenderer;
                report.AppendLine("rendererAtBeginCameraRendering=" + rendererAtBeginCameraRendering);
                report.AppendLine("rendererAfterWarmup=" + DescribeBallReductionRenderer(afterWarmup));
                report.AppendLine("rendererStableAcrossWarmup=" + ReferenceEquals(beforeWarmup, afterWarmup));
                slot = new IsolationFeatureSlot(afterWarmup);
                report.AppendLine("ssao=" + EditorJsonUtility.ToJson(slot.SsaoFeature));
                report.AppendLine("clonedSsaoShader=" + slot.ClonedShader);
                report.AppendLine("rendererWithClonedSlot=" + DescribeBallReductionRenderer(additional.scriptableRenderer));
                File.WriteAllText("TestResults/TerminalSsao/latest-isolation.txt", "RUNNING: " + output);
                foreach (string mode in new[] { "native", "omni-standard", "radial-1", "radial-001" })
                {
                    var previousRadial = cameraOwner.GetComponent<Omni.RadialCamera>();
                    if (previousRadial != null) Object.DestroyImmediate(previousRadial);
                    camera.nearClipPlane = .03f;
                    camera.farClipPlane = 30f;
                    if (mode.StartsWith("radial", StringComparison.Ordinal))
                    {
                        var radial = cameraOwner.AddComponent<Omni.RadialCamera>();
                        radial.mode = Omni.RadialMode.SmoothLinearLog;
                        radial.autoRadialScale = false;
                        radial.octaveStep = mode == "radial-1" ? 1f : .01f;
                        radial.SetIdentityViewScale();
                    }
                    LightingVerificationCaptureService.Capture stageZeroOff = null;
                    LightingVerificationCaptureService.Capture previousStageOff = null;
                    for (int i = 0; i < renderers.Count; i++)
                    {
                        Material material = mode == "native" ? originals[i] : converted[i];
                        ConfigureBallReductionMaterial(material);
                        renderers[i].sharedMaterial = material;
                        report.AppendLine(
                            $"materialState={mode}-{names[i]}; shader={material.shader.name}; " +
                            $"environmentReflections={material.GetFloat("_EnvironmentReflections"):R}; " +
                            $"environmentKeyword={material.IsKeywordEnabled("_ENVIRONMENTREFLECTIONS_OFF")}; " +
                            $"reflectionProbeUsage={renderers[i].reflectionProbeUsage}; lightProbeUsage={renderers[i].lightProbeUsage}");
                    }
                    for (int stage = 0; stage < names.Length; stage++)
                    {
                        for (int i = 0; i < renderers.Count; i++) renderers[i].enabled = i <= stage;
                        slot.SsaoFeature.SetActive(false);
                        yield return null;
                        var off = Take(mode + "-" + stage + "-off");
                        if (stage == 0) stageZeroOff = off;
                        int partDepthPixels = 0;
                        for (int pixel = 0; pixel < off.DepthPixels.Length; pixel++)
                        {
                            float depth = off.DepthPixels[pixel].r;
                            if (depth <= 0f || depth >= camera.farClipPlane) continue;
                            if (stage == 0 ||
                                Mathf.Abs(depth - previousStageOff.DepthPixels[pixel].r) > 1e-5f)
                                partDepthPixels++;
                        }
                        report.AppendLine($"partDepthMask={mode}-{names[stage]}; pixels={partDepthPixels}");
                        if (partDepthPixels < 100)
                            throw new InvalidOperationException("Ball part did not contribute depth: " + mode + "-" + names[stage]);
                        previousStageOff = off;
                        slot.SsaoFeature.SetActive(true);
                        yield return null;
                        var on = Take(mode + "-" + stage + "-on");
                        CompareIsolationFrames(report, mode + "-" + stage + "-on-off", on, off);
                        if (stage == 1)
                            logoMasks[mode] = RecordBallReductionLogoEvidence(
                                report, mode, stageZeroOff, on, off, camera.farClipPlane);
                        int alphaCovered = on.Pixels.Count(pixel => pixel.a > .5f);
                        int depthCovered = on.DepthPixels.Count(pixel => pixel.r > 0f && pixel.r < camera.farClipPlane);
                        if (depthCovered < 100) throw new InvalidOperationException("Ball fixture did not draw: " + mode + "-" + stage);
                        report.AppendLine(
                            $"coverage={mode}-{stage}; alphaCovered={alphaCovered}; depthCovered={depthCovered}; radial={on.RadialActive}");
                    }
                }
                foreach (string mode in new[] { "native", "radial-001" })
                {
                    var previousRadial = cameraOwner.GetComponent<Omni.RadialCamera>();
                    if (previousRadial != null) Object.DestroyImmediate(previousRadial);
                    if (mode == "radial-001")
                    {
                        var radial = cameraOwner.AddComponent<Omni.RadialCamera>();
                        radial.mode = Omni.RadialMode.SmoothLinearLog;
                        radial.autoRadialScale = false;
                        radial.octaveStep = .01f;
                        radial.SetIdentityViewScale();
                    }
                    Material[] selected = mode == "native" ? originals.ToArray() : converted.ToArray();
                    for (int i = 0; i < renderers.Count; i++)
                    {
                        renderers[i].sharedMaterial = selected[i];
                        renderers[i].enabled = i <= 1;
                    }
                    foreach (var lightingCase in new[]
                    {
                        (Name: "ambient-0", Ambient: 0f),
                        (Name: "ambient-02", Ambient: .2f),
                        (Name: "ambient-08", Ambient: .8f),
                        (Name: "ambient-15", Ambient: 1.5f)
                    })
                    {
                        ApplyBallReductionAmbient(renderers, lightingCase.Ambient);
                        for (int i = 0; i < renderers.Count; i++)
                        {
                            ConfigureBallReductionMaterial(selected[i]);
                            renderers[i].reflectionProbeUsage = ReflectionProbeUsage.Off;
                        }
                        report.AppendLine(
                            $"lightingCase={mode}-{lightingCase.Name}; ambient={lightingCase.Ambient:R}; " +
                            $"reflection=False; logoMaskPixels={logoMasks[mode].Count(value => value)}");
                        slot.SsaoFeature.SetActive(false);
                        yield return null;
                        var off = Take(mode + "-logo-" + lightingCase.Name + "-off");
                        slot.SsaoFeature.SetActive(true);
                        yield return null;
                        var on = Take(mode + "-logo-" + lightingCase.Name + "-on");
                        CompareIsolationFrames(report, mode + "-logo-" + lightingCase.Name + "-on-off", on, off);
                        RecordBallReductionMaskedEvidence(
                            report, mode + "-logo-" + lightingCase.Name, on, off, logoMasks[mode]);
                    }
                }
                // 材質設定、反射Probe、SSAOの寄与をそれぞれ一軸ずつ比較する。
                // 焼成cubemapは参照のみで、元SceneのProbeとLighting Dataは変更しない。
                ApplyBallReductionAmbient(renderers, .2f);
                LightingVerificationCaptureService.Capture radialDefaultProbeOff = null;
                var reflectionFrames = new Dictionary<string, LightingVerificationCaptureService.Capture>();
                foreach (string mode in new[] { "native", "omni-standard", "radial-001" })
                {
                    var previousRadial = cameraOwner.GetComponent<Omni.RadialCamera>();
                    if (previousRadial != null) Object.DestroyImmediate(previousRadial);
                    if (mode == "radial-001")
                    {
                        var radial = cameraOwner.AddComponent<Omni.RadialCamera>();
                        radial.mode = Omni.RadialMode.SmoothLinearLog;
                        radial.autoRadialScale = false;
                        radial.octaveStep = .01f;
                        radial.SetIdentityViewScale();
                    }
                    for (int i = 0; i < renderers.Count; i++)
                    {
                        renderers[i].sharedMaterial = mode == "native" ? originals[i] : converted[i];
                        renderers[i].enabled = i <= 1;
                    }
                    foreach (string reflectionCase in new[] { "off", "material-only", "source-probes", "source-probes-anchored" })
                    {
                        bool reflectionEnabled = reflectionCase != "off";
                        bool probeCase = reflectionCase.StartsWith("source-probes", StringComparison.Ordinal);
                        bool anchored = reflectionCase == "source-probes-anchored";
                        for (int i = 0; i < renderers.Count; i++)
                        {
                            renderers[i].reflectionProbeUsage = probeCase
                                ? sourceReflectionProbeUsages[i]
                                : ReflectionProbeUsage.Off;
                            renderers[i].probeAnchor = anchored ? probeAnchors[i] : null;
                        }
                        if (probeCase && fixtureReflectionProbes.Count == 0)
                            CloneSourceReflectionProbes();
                        foreach (ReflectionProbe probe in fixtureReflectionProbes)
                            probe.enabled = probeCase;
                        for (int i = 0; i < renderers.Count; i++)
                        {
                            Material material = renderers[i].sharedMaterial;
                            if (reflectionEnabled)
                            {
                                Material sourceMaterial = sourceMaterials[i];
                                material.SetFloat("_EnvironmentReflections", sourceMaterial.GetFloat("_EnvironmentReflections"));
                                if (material.HasProperty("_GlossyReflections") && sourceMaterial.HasProperty("_GlossyReflections"))
                                    material.SetFloat("_GlossyReflections", sourceMaterial.GetFloat("_GlossyReflections"));
                                if (sourceMaterial.IsKeywordEnabled("_ENVIRONMENTREFLECTIONS_OFF"))
                                    material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                                else
                                    material.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                            }
                            else
                            {
                                ConfigureBallReductionMaterial(material);
                            }
                        }
                        string label = mode + "-logo-reflection-" + reflectionCase;
                        slot.SsaoFeature.SetActive(false);
                        yield return null;
                        var off = Take(label + "-ssao-off");
                        if (probeCase) reflectionFrames[label + "-ssao-off"] = off;
                        if (mode == "radial-001" && reflectionCase == "source-probes")
                            radialDefaultProbeOff = off;
                        string selectedProbes = DescribeSelectedReflectionProbes(renderers[1]);
                        report.AppendLine($"reflectionCase={label}; rendererTransform={renderers[1].transform.position}; " +
                            $"rendererBounds={renderers[1].bounds}; physicalBallBounds={physicalBallBounds}; " +
                            $"selectedProbes={selectedProbes}; " +
                            $"blackMaterialEnvironmentReflections={renderers[1].sharedMaterial.GetFloat("_EnvironmentReflections"):R}; " +
                            $"blackMaterialKeywordOff={renderers[1].sharedMaterial.IsKeywordEnabled("_ENVIRONMENTREFLECTIONS_OFF")}; " +
                            $"blackRendererProbeUsage={renderers[1].reflectionProbeUsage}");
                        slot.SsaoFeature.SetActive(true);
                        yield return null;
                        var on = Take(label + "-ssao-on");
                        if (probeCase) reflectionFrames[label + "-ssao-on"] = on;
                        report.AppendLine($"reflectionSelectionAfterOn={label}; rendererBounds={renderers[1].bounds}; " +
                            $"selectedProbes={DescribeSelectedReflectionProbes(renderers[1])}");
                        RecordBallReductionMaskedEvidence(report, label, on, off, logoMasks[mode]);
                        if (probeCase)
                        {
                            yield return null;
                            var steady = Take(label + "-ssao-on-steady");
                            CompareIsolationFrames(report, label + "-ssao-steady", steady, on);
                            string stableSelection = DescribeSelectedReflectionProbes(renderers[1]);
                            report.AppendLine($"reflectionSelectionSteady={label}; rendererBounds={renderers[1].bounds}; " +
                                $"selectedProbes={stableSelection}");
                            report.AppendLine($"reflectionProbeOwnership={label}; fixtureOnly={SelectedProbesBelongToFixture(renderers[1])}; " +
                                $"anchor={renderers[1].probeAnchor?.name ?? "none"}; " +
                                $"anchorPosition={renderers[1].probeAnchor?.position.ToString() ?? "none"}");
                            if (anchored && !SelectedProbesBelongToFixture(renderers[1]))
                                sourceProbeReproductionIsolated = false;
                        }
                    }
                }
                foreach (string reflectionCase in new[] { "source-probes", "source-probes-anchored" })
                {
                    foreach (string ao in new[] { "off", "on" })
                    {
                        string native = "native-logo-reflection-" + reflectionCase + "-ssao-" + ao;
                        string standard = "omni-standard-logo-reflection-" + reflectionCase + "-ssao-" + ao;
                        string radial = "radial-001-logo-reflection-" + reflectionCase + "-ssao-" + ao;
                        RecordBallReductionMaskedColorDifference(report, native + "-vs-" + standard,
                            reflectionFrames[native], reflectionFrames[standard],
                            logoMasks["native"], logoMasks["omni-standard"]);
                        RecordBallReductionMaskedColorDifference(report, standard + "-vs-" + radial,
                            reflectionFrames[standard], reflectionFrames[radial],
                            logoMasks["omni-standard"], logoMasks["radial-001"]);
                    }
                }
                if (radialDefaultProbeOff == null)
                    throw new InvalidOperationException("Radial default-scene Reflection Probe baseline was not captured.");
                foreach (MeshRenderer renderer in renderers) renderer.probeAnchor = null;
                // Camera.scene=fixtureはReflection ProbeのScene隔離診断に限る。
                // このscopeではRadial SSAO陽性対照が成立しないため、SSAO Onの合格証拠に使わない。
                camera.scene = fixture;
                slot.SsaoFeature.SetActive(false);
                yield return null;
                var fixtureSceneProbeOff = Take("radial-001-logo-reflection-source-probes-fixture-scene-ssao-off");
                report.AppendLine($"sceneScopeProbeSelection=radial-001-fixture-scene-ssao-off; " +
                    $"fixtureOnly={SelectedProbesBelongToFixture(renderers[1])}; " +
                    $"selectedProbes={DescribeSelectedReflectionProbes(renderers[1])}; " +
                    $"depthPixels={fixtureSceneProbeOff.DepthPixels.Count(pixel => pixel.r > 0f && pixel.r < camera.farClipPlane)}");
                CompareIsolationFrames(report, "radial-001-fixture-vs-default-scene-ssao-off",
                    fixtureSceneProbeOff, radialDefaultProbeOff);
                camera.scene = default(Scene);
                foreach (ReflectionProbe probe in fixtureReflectionProbes) probe.enabled = false;
                // 球meshの自己遮蔽が弱い場合でも、接地面ならこの設定でSSAOが働くことを確認する。
                // 陽性対照が0差分のRunからロゴのSSAO寄与を推定してはならない。
                foreach (MeshRenderer renderer in renderers) renderer.enabled = false;
                Material controlMaterial = new Material(originals[0].shader)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (controlMaterial.HasProperty("_BaseColor"))
                    controlMaterial.SetColor("_BaseColor", Color.white);
                if (controlMaterial.HasProperty("_BaseMap"))
                    controlMaterial.SetTexture("_BaseMap", Texture2D.whiteTexture);
                if (controlMaterial.HasProperty("_Metallic"))
                    controlMaterial.SetFloat("_Metallic", 0f);
                if (controlMaterial.HasProperty("_Smoothness"))
                    controlMaterial.SetFloat("_Smoothness", 0f);
                ConfigureBallReductionMaterial(controlMaterial);
                materials.Add(controlMaterial);
                Material radialControlMaterial = new Material(controlMaterial)
                {
                    shader = converted[0].shader,
                    hideFlags = HideFlags.HideAndDontSave
                };
                ConfigureBallReductionMaterial(radialControlMaterial);
                materials.Add(radialControlMaterial);
                MeshRenderer floor = CreateBallReductionControlCube("AO Control Floor",
                    new Vector3(0f, -0.025f, 0f), new Vector3(2f, 0.05f, 2f));
                MeshRenderer occluder = CreateBallReductionControlCube("AO Control Occluder",
                    new Vector3(0f, 0.35f, 0f), new Vector3(0.45f, 0.7f, 0.45f));
                floor.gameObject.layer = controlLayer;
                occluder.gameObject.layer = controlLayer;
                report.AppendLine($"positiveControlLayer={controlLayer}; named={LayerMask.LayerToName(controlLayer)}");
                cameraOwner.transform.position = new Vector3(1.25f, 1.35f, -2.2f);
                cameraOwner.transform.rotation = Quaternion.LookRotation(
                    new Vector3(0f, 0.15f, 0f) - cameraOwner.transform.position, Vector3.up);
                bool fixtureScenePositive = true;
                bool defaultScenePositive = true;
                foreach (string mode in new[] { "native", "radial-001" })
                {
                    Material selectedControlMaterial = mode == "native" ? controlMaterial : radialControlMaterial;
                    floor.sharedMaterial = selectedControlMaterial;
                    occluder.sharedMaterial = selectedControlMaterial;
                    report.AppendLine($"positiveControlShader={mode}; shader={selectedControlMaterial.shader.name}; " +
                        $"material={AssetDatabase.GetAssetPath(selectedControlMaterial.shader)}");
                    var previousRadial = cameraOwner.GetComponent<Omni.RadialCamera>();
                    if (previousRadial != null) Object.DestroyImmediate(previousRadial);
                    if (mode == "radial-001")
                    {
                        var radial = cameraOwner.AddComponent<Omni.RadialCamera>();
                        radial.mode = Omni.RadialMode.SmoothLinearLog;
                        radial.autoRadialScale = false;
                        radial.octaveStep = .01f;
                        radial.SetIdentityViewScale();
                    }
                    foreach (string sceneScope in new[] { "fixture", "default" })
                    {
                        camera.scene = sceneScope == "fixture" ? fixture : default(Scene);
                        slot.SsaoFeature.SetActive(false);
                        yield return null;
                        var off = Take(mode + "-positive-control-" + sceneScope + "-off", floor);
                        slot.SsaoFeature.SetActive(true);
                        yield return null;
                        var on = Take(mode + "-positive-control-" + sceneScope + "-on", floor);
                        CompareIsolationFrames(report, mode + "-positive-control-" + sceneScope + "-on-off", on, off);
                        int visible = 0;
                        int darkened = 0;
                        double darkening = 0d;
                        for (int i = 0; i < on.Pixels.Length; i++)
                        {
                            if (on.DepthPixels[i].r <= 0f || on.DepthPixels[i].r >= camera.farClipPlane)
                                continue;
                            visible++;
                            float delta = Luminance(off.Pixels[i]) - Luminance(on.Pixels[i]);
                            if (delta <= 0.002f) continue;
                            darkened++;
                            darkening += delta;
                        }
                        report.AppendLine($"positiveControl={mode}-{sceneScope}; cameraSceneValid={camera.scene.IsValid()}; " +
                            $"layer={controlLayer}; floor={floor.name}; occluder={occluder.name}; " +
                            $"visiblePixels={visible}; darkenedPixels={darkened}; meanDarkening={(darkened > 0 ? darkening / darkened : 0d):R}");
                        File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                        bool positive = visible >= 1000 && darkened >= 64;
                        if (sceneScope == "fixture") fixtureScenePositive &= positive;
                        else defaultScenePositive &= positive;
                    }
                }
                camera.scene = default(Scene);
                report.AppendLine($"positiveControlVerdict=fixtureDiagnosticOnly:{fixtureScenePositive}; productionCameraSceneDefault:{defaultScenePositive}");
                report.AppendLine("reflectionProbeVerdict=" +
                    (sourceProbeReproductionIsolated ? "ISOLATED" : "FAIL_CLOSED_SOURCE_SCENE_PROBE_MIXTURE"));
                File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                if (!defaultScenePositive)
                    throw new InvalidOperationException(
                        "SSAO positive control did not darken in the default Camera.scene scope used by the ball fixture.");
                if (terminal.isDirty != terminalDirty || SceneManager.GetActiveScene() != previousActive)
                    throw new InvalidOperationException("Fixture changed source scene state.");
                completed = true;

                MeshRenderer CreateBallReductionControlCube(string name, Vector3 position, Vector3 scale)
                {
                    // Primitive生成先を所有Sceneへ限定し、source Sceneのdirtyを発生させない。
                    if (!SceneManager.SetActiveScene(fixture))
                        throw new InvalidOperationException("Ball fixture scene is not active for control geometry creation.");
                    GameObject owner;
                    try
                    {
                        owner = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    }
                    finally
                    {
                        if (!SceneManager.SetActiveScene(previousActive))
                            throw new InvalidOperationException("Ball fixture could not restore source scene after control geometry creation.");
                    }
                    owner.name = name;
                    owner.transform.position = position;
                    owner.transform.localScale = scale;
                    MeshRenderer renderer = owner.GetComponent<MeshRenderer>();
                    renderer.sharedMaterial = controlMaterial;
                    renderer.lightProbeUsage = LightProbeUsage.Off;
                    renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    return renderer;
                }

                void CloneSourceReflectionProbes()
                {
                    ReflectionProbe[] sources = terminal.GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<ReflectionProbe>(true))
                        .Where(probe => probe.isActiveAndEnabled)
                        .ToArray();
                    if (sources.Length == 0)
                        throw new InvalidOperationException("TerminalScene has no active Reflection Probes.");
                    foreach (ReflectionProbe source in sources)
                    {
                        Texture baked = source.bakedTexture;
                        report.AppendLine($"sourceReflectionProbe={source.name}; mode={source.mode}; " +
                            $"position={source.transform.position}; bounds={source.bounds}; " +
                            $"bakedTexture={AssetDatabase.GetAssetPath(baked)}; textureDimension={baked?.dimension}");
                        if (source.mode != ReflectionProbeMode.Baked || baked == null ||
                            baked.dimension != TextureDimension.Cube)
                            throw new InvalidOperationException("Source Reflection Probe lacks a baked cubemap: " + source.name);
                        if (!Omni.Logical.RenderPose.TryResolve(source.transform, out Omni.Logical.RenderPose pose) ||
                            !pose.TryGetRelative(physicalCenter, out Omni.Logical.Vector3 relative) ||
                            !relative.TryToFloat3(out Unity.Mathematics.float3 position))
                            throw new InvalidOperationException("Source Reflection Probe physical position cannot be resolved: " + source.name);
                        var owner = new GameObject("Fixture " + source.name);
                        SceneManager.MoveGameObjectToScene(owner, fixture);
                        owner.transform.SetPositionAndRotation(new Vector3(position.x, position.y, position.z), source.transform.rotation);
                        owner.transform.localScale = source.transform.lossyScale;
                        ReflectionProbe clone = owner.AddComponent<ReflectionProbe>();
                        clone.enabled = false;
                        clone.mode = ReflectionProbeMode.Custom;
                        clone.customBakedTexture = baked;
                        clone.size = source.size;
                        clone.center = source.center;
                        clone.blendDistance = source.blendDistance;
                        clone.boxProjection = source.boxProjection;
                        clone.importance = source.importance;
                        clone.intensity = source.intensity;
                        fixtureReflectionProbes.Add(clone);
                        report.AppendLine($"fixtureReflectionProbe={clone.name}; position={owner.transform.position}; " +
                            $"bounds={clone.bounds}; " +
                            $"size={clone.size}; center={clone.center}; blendDistance={clone.blendDistance:R}; " +
                            $"boxProjection={clone.boxProjection}; importance={clone.importance}; " +
                            $"intensity={clone.intensity:R}; texture={AssetDatabase.GetAssetPath(clone.customBakedTexture)}; " +
                            $"precisionGuaranteed={pose.PrecisionGuaranteed}");
                    }
                }

                string DescribeSelectedReflectionProbes(Renderer renderer)
                {
                    var blends = new List<ReflectionProbeBlendInfo>();
                    renderer.GetClosestReflectionProbes(blends);
                    return blends.Count == 0
                        ? "none"
                        : string.Join(",", blends.Select(item =>
                            item.probe.name + ":" + item.weight.ToString("R") +
                            "@position=" + item.probe.transform.position +
                            ";bounds=" + item.probe.bounds +
                            ";scene=" + item.probe.gameObject.scene.path));
                }

                bool SelectedProbesBelongToFixture(Renderer renderer)
                {
                    var blends = new List<ReflectionProbeBlendInfo>();
                    renderer.GetClosestReflectionProbes(blends);
                    return blends.Count > 0 && blends.All(item =>
                        item.probe != null && fixtureReflectionProbes.Contains(item.probe) &&
                        item.weight > 0f);
                }

                LightingVerificationCaptureService.Capture Take(string stem, MeshRenderer target = null)
                {
                    LightingVerificationCaptureService.Capture frame;
                    using (slot.UseForCapture())
                        frame = LightingVerificationCaptureService.CaptureHdr(camera, target != null ? target : renderers[0], output, stem, 512, 512,
                            requireInputBuffers: true, captureRendererMask: false, previewDisplayColor: true);
                    report.AppendLine($"frame={stem}; radial={frame.RadialActive}; shader={(target != null ? target : renderers[0]).sharedMaterial.shader.name}");
                    File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                    return frame;
                }
            }
            finally
            {
                slot?.Dispose();
                if (fixture.IsValid() && fixture.isLoaded)
                    EditorSceneManager.CloseScene(fixture, true);
                if (previousActive.IsValid() && previousActive.isLoaded &&
                    SceneManager.GetActiveScene() != previousActive)
                    SceneManager.SetActiveScene(previousActive);
                foreach (Material material in materials) Object.DestroyImmediate(material);
                if (RadialBatchRendererRegistry.Mode != previousBackend) SetTerminalLightingBackend(previousBackend);
                bool restored = SceneManager.sceneCount == previousSceneCount &&
                    terminal.isDirty == terminalDirty && SceneManager.GetActiveScene() == previousActive &&
                    RadialBatchRendererRegistry.Mode == previousBackend;
                report.AppendLine("sourceSceneStateRestored=" + restored);
                File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                if (!restored)
                    throw new InvalidOperationException("Ball fixture did not restore the source scene/backend state.");
                if (completed)
                    File.WriteAllText("TestResults/TerminalSsao/latest-isolation.txt",
                        "CAPTURED; acceptance=UNVERIFIED; reflectionProbeVerdict=" +
                        (sourceProbeReproductionIsolated ? "ISOLATED" : "FAIL_CLOSED_SOURCE_SCENE_PROBE_MIXTURE") +
                        "; output=" + output);
            }
        }

        /// <summary>URPのRendererはUnity Objectではないため参照identityをhashで記録する。</summary>
        private static string DescribeBallReductionRenderer(ScriptableRenderer renderer)
        {
            if (renderer == null) return "null";
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo featuresField = typeof(ScriptableRenderer).GetField("m_RendererFeatures", flags);
            var features = featuresField?.GetValue(renderer) as List<ScriptableRendererFeature>;
            if (features == null) return "rendererRef=" + RuntimeHelpers.GetHashCode(renderer) + "; features=unavailable";
            ScriptableRendererFeature ssao = features.SingleOrDefault(
                item => item != null && item.GetType().Name == "ScreenSpaceAmbientOcclusion");
            if (ssao == null)
                return $"rendererRef={RuntimeHelpers.GetHashCode(renderer)}; " +
                    $"featureListRef={RuntimeHelpers.GetHashCode(features)}; ssao=missing";
            FieldInfo shaderField = ssao.GetType().GetField("m_RasterizationShader", flags);
            Shader shader = shaderField?.GetValue(ssao) as Shader;
            FieldInfo passField = ssao.GetType().GetField("m_AAOPass", flags);
            object pass = passField?.GetValue(ssao);
            Material passMaterial = pass?.GetType().GetField("m_Material", flags)?.GetValue(pass) as Material;
            return $"rendererRef={RuntimeHelpers.GetHashCode(renderer)}; " +
                $"featureListRef={RuntimeHelpers.GetHashCode(features)}; " +
                $"ssaoEntityId={ssao.GetEntityId()}; active={ssao.isActive}; " +
                $"shader={AssetDatabase.GetAssetPath(shader)}; " +
                $"passMaterialEntityId={(passMaterial != null ? passMaterial.GetEntityId().ToString() : "none")}; " +
                $"passShader={AssetDatabase.GetAssetPath(passMaterial != null ? passMaterial.shader : null)}";
        }

        /// <summary>
        /// 未変換URP LitとOmni Litを、環境反射を含まない同一の比較条件へ固定する。
        /// shader差替え後に再適用し、ローカルキーワードが元shaderから持ち越されるという仮定を置かない。
        /// </summary>
        private static void ConfigureBallReductionMaterial(Material material)
        {
            if (material == null || !material.HasProperty("_EnvironmentReflections"))
                throw new InvalidOperationException("Ball reduction material does not expose _EnvironmentReflections.");

            material.SetFloat("_EnvironmentReflections", 0f);
            material.SetFloat("_GlossyReflections", 0f);
            material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            if (material.GetFloat("_EnvironmentReflections") != 0f ||
                !material.IsKeywordEnabled("_ENVIRONMENTREFLECTIONS_OFF"))
                throw new InvalidOperationException("Ball reduction material did not retain the controlled reflection state.");
        }

        /// <summary>所有Additive SceneのRendererへ一定のCustom SHを設定し、ベイク済みProbe依存を排除する。</summary>
        private static void ApplyBallReductionAmbient(
            IReadOnlyList<MeshRenderer> renderers,
            float ambient)
        {
            var sh = new SphericalHarmonicsL2();
            sh.AddAmbientLight(new Color(ambient, ambient, ambient));
            foreach (MeshRenderer renderer in renderers)
            {
                var block = new MaterialPropertyBlock();
                block.CopySHCoefficientArraysFrom(new[] { sh });
                block.SetFloat("_RadialGlobal_UseRadialTransform", -1f);
                renderer.SetPropertyBlock(block);
                renderer.SetPropertyBlock(block, 0);
            }
        }

        /// <summary>部品追加による深度差からロゴ実描画画素を抽出し、SSAO暗化率を記録する。</summary>
        private static bool[] RecordBallReductionLogoEvidence(
            StringBuilder report,
            string mode,
            LightingVerificationCaptureService.Capture backing,
            LightingVerificationCaptureService.Capture on,
            LightingVerificationCaptureService.Capture off,
            float farClip)
        {
            if (backing == null || backing.DepthPixels.Length != off.DepthPixels.Length)
                throw new InvalidOperationException("Ball reduction logo mask inputs are inconsistent.");
            var mask = new bool[off.DepthPixels.Length];
            for (int i = 0; i < mask.Length; i++)
                mask[i] = off.DepthPixels[i].r > 0f && off.DepthPixels[i].r < farClip &&
                    Mathf.Abs(off.DepthPixels[i].r - backing.DepthPixels[i].r) > 1e-5f;
            RecordBallReductionMaskedEvidence(report, mode + "-logo-baseline", on, off, mask);
            if (mask.Count(value => value) < 100)
                throw new InvalidOperationException("Ball reduction logo mask did not capture the logo geometry.");
            return mask;
        }

        /// <summary>指定された実描画マスク内だけのOn/Off輝度と比率を記録する。</summary>
        private static void RecordBallReductionMaskedEvidence(
            StringBuilder report,
            string label,
            LightingVerificationCaptureService.Capture on,
            LightingVerificationCaptureService.Capture off,
            IReadOnlyList<bool> mask)
        {
            double onSum = 0d;
            double offSum = 0d;
            int count = 0;
            for (int i = 0; i < mask.Count; i++)
            {
                if (!mask[i]) continue;
                onSum += Luminance(on.Pixels[i]);
                offSum += Luminance(off.Pixels[i]);
                count++;
            }
            if (count == 0 || offSum <= 0d)
                throw new InvalidOperationException("Ball reduction masked evidence is empty.");
            report.AppendLine(
                $"maskedEvidence={label}; pixels={count}; offMean={offSum / count:R}; " +
                $"onMean={onSum / count:R}; onOffRatio={onSum / offSum:R}");
        }

        /// <summary>両条件でロゴmeshが描かれた同一画素だけのHDR RGB差を記録する。</summary>
        private static void RecordBallReductionMaskedColorDifference(
            StringBuilder report,
            string label,
            LightingVerificationCaptureService.Capture first,
            LightingVerificationCaptureService.Capture second,
            IReadOnlyList<bool> firstMask,
            IReadOnlyList<bool> secondMask)
        {
            if (first.Pixels.Length != second.Pixels.Length ||
                first.Pixels.Length != firstMask.Count || first.Pixels.Length != secondMask.Count)
                throw new InvalidOperationException("Ball reduction logo comparison inputs are inconsistent.");
            var errors = new List<float>();
            double errorSum = 0d;
            for (int i = 0; i < first.Pixels.Length; i++)
            {
                if (!firstMask[i] || !secondMask[i]) continue;
                Color a = first.Pixels[i];
                Color b = second.Pixels[i];
                float error = (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b)) / 3f;
                if (!float.IsFinite(error))
                    throw new InvalidOperationException("Ball reduction logo comparison contains non-finite HDR color.");
                errors.Add(error);
                errorSum += error;
            }
            if (errors.Count < 100)
                throw new InvalidOperationException("Ball reduction logo comparison has insufficient shared pixels.");
            errors.Sort();
            int p95Index = Math.Min(errors.Count - 1, (int)Math.Ceiling(errors.Count * .95d) - 1);
            report.AppendLine($"maskedColorDifference={label}; pixels={errors.Count}; " +
                $"maeRgb={errorSum / errors.Count:R}; p95Rgb={errors[p95Index]:R}; " +
                $"maxRgb={errors[errors.Count - 1]:R}");
        }
    }
}
