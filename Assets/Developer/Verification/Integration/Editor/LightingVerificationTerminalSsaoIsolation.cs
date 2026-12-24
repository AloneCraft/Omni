using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Omni.BatchRendering;
using UnityEditor;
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
        /// 開いているTerminalSceneの描画backendを維持し、専用CameraでSSAOだけを比較する。
        /// 全初回画像を残す。影の正常復帰の判断は画像を確認して行い、取得成功で代替しない。
        /// </summary>
        public static string CaptureTerminalSsaoComparison(string variant = "current")
        {
            if (variant != "current" && variant != "standard" && variant != "radial-one" && variant != "legacy" && variant != "ball-reduction")
                throw new ArgumentOutOfRangeException(nameof(variant));
            if (isolationRun != null) throw new InvalidOperationException("SSAO isolation is already running.");
            isolationRun = variant == "ball-reduction" ? RunTerminalBallReduction() : RunTerminalSsaoIsolation(variant);
            EditorApplication.update += TickIsolation;
            AssemblyReloadEvents.beforeAssemblyReload += StopIsolation;
            return "SSAO isolation scheduled; result=TestResults/TerminalSsao/latest-isolation.txt; acceptance=UNVERIFIED";
        }

        private static IEnumerator isolationRun;

        private static void TickIsolation()
        {
            try
            {
                if (!isolationRun.MoveNext()) StopIsolation();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                File.WriteAllText("TestResults/TerminalSsao/latest-isolation.txt", "FAILED: " + exception);
                StopIsolation();
            }
        }

        private static void StopIsolation()
        {
            EditorApplication.update -= TickIsolation;
            AssemblyReloadEvents.beforeAssemblyReload -= StopIsolation;
            (isolationRun as IDisposable)?.Dispose();
            isolationRun = null;
        }

        private static IEnumerator RunTerminalSsaoIsolation(string caseName)
        {
            Scene scene = SceneManager.GetSceneByPath(TerminalScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                throw new InvalidOperationException("TerminalScene must already be loaded; no scene switch is performed.");
            Camera source = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == "MainCamera" && item.GetComponent<Omni.RadialCamera>() != null);
            Transform ballRoot = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(item => item.name == "UnityMaterialBall");
            Renderer sphere = ballRoot.Find("Ball/Ball_Part").GetComponent<Renderer>();
            if (sphere == null) throw new InvalidOperationException("Ball/Ball_Part is missing.");
            var sourcePipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (sourcePipeline == null) throw new InvalidOperationException("Current pipeline is not URP.");
            int rendererIndex = ResolveTerminalSsaoRendererIndex(source, sourcePipeline);
            RenderPipelineAsset originalQuality = QualitySettings.renderPipeline;
            RadialSceneBatchBackendMode originalBackend = RadialBatchRendererRegistry.Mode;
            RadialSceneBatchBackendMode captureBackend = caseName == "legacy" ? RadialSceneBatchBackendMode.Legacy : originalBackend;
            string sourceState = EditorJsonUtility.ToJson(sourcePipeline);
            string cameraState = EditorJsonUtility.ToJson(source);
            bool originalDirty = scene.isDirty;
            string runId = "terminal-ssao-isolation-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            string output = Path.GetFullPath(Path.Combine("TestResults", "TerminalSsao", runId));
            Directory.CreateDirectory(output);
            var report = new StringBuilder();
            report.AppendLine("runId=" + runId);
            report.AppendLine("case=" + caseName);
            report.AppendLine("acceptance=UNVERIFIED; captures are diagnostic evidence, not visual acceptance");
            report.AppendLine("scene=" + scene.path + "; dirty=" + scene.isDirty);
            report.AppendLine("backend=" + originalBackend);
            report.AppendLine("pipeline=" + AssetDatabase.GetAssetPath(sourcePipeline) + "; rendererIndex=" + rendererIndex);
            report.AppendLine("sourceCamera=" + EditorJsonUtility.ToJson(source));
            report.AppendLine("sourceRadial=" + EditorJsonUtility.ToJson(source.GetComponent<Omni.RadialCamera>()));
            report.AppendLine("sourceAdditional=" + EditorJsonUtility.ToJson(source.GetUniversalAdditionalCameraData()));
            report.AppendLine("temporalPolicy=resetHistory before each comparison sample; fixes TAA jitter phase and avoids mixing previous SSAO state into color");
            report.AppendLine("renderSettings=" + JsonUtility.ToJson(new IsolationLightingState()));
            Renderer front = ballRoot.Find("Ball/Front_Part").GetComponent<Renderer>();
            report.AppendLine($"logoLighting=lightProbeUsage:{front.lightProbeUsage}; lightmapIndex:{front.lightmapIndex}; probeAnchor:{front.probeAnchor}; world:{front.bounds.center:R}; root:{ballRoot.root.position:R}");
            Vector3[] probePositions = LightmapSettings.lightProbes != null ? LightmapSettings.lightProbes.positions : Array.Empty<Vector3>();
            if (probePositions.Length > 0)
            {
                Bounds probeBounds = new Bounds(probePositions[0], Vector3.zero);
                foreach (Vector3 probePoint in probePositions) probeBounds.Encapsulate(probePoint);
                report.AppendLine($"bakedProbeCount={probePositions.Length}; bounds={probeBounds}; rootRelativeLogo={ballRoot.root.InverseTransformPoint(front.bounds.center):R}");
            }
            Vector3[] probeDirections = { Vector3.up, (source.transform.position - front.bounds.center).normalized };
            var probeColors = new Color[2];
            foreach (Vector3 probePoint in new[] { front.bounds.center, ballRoot.root.InverseTransformPoint(front.bounds.center) })
            {
                LightProbes.GetInterpolatedProbe(probePoint, null, out SphericalHarmonicsL2 probeSh);
                probeSh.Evaluate(probeDirections, probeColors);
                report.AppendLine($"logoProbeSample={probePoint:R}; up={probeColors[0]:R}; towardsCamera={probeColors[1]:R}");
            }
            foreach (Renderer target in ballRoot.GetComponentsInChildren<Renderer>(true))
                report.AppendLine("target=" + HierarchyPath(target.transform) + "; bounds=" + target.bounds +
                    "; enabled=" + target.enabled + "; forceOff=" + target.forceRenderingOff +
                    "; materials=" + string.Join(",", target.sharedMaterials.Select(AssetDatabase.GetAssetPath)));
            foreach (ReflectionProbe probe in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ReflectionProbe>(true)))
                report.AppendLine("probe=" + HierarchyPath(probe.transform) + "; settings=" + EditorJsonUtility.ToJson(probe));
            foreach (Light light in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Light>(true)))
                report.AppendLine("light=" + HierarchyPath(light.transform) + "; settings=" + EditorJsonUtility.ToJson(light));
            GameObject owner = null;
            GameObject otherOwner = null;
            IsolationFeatureSlot variant = null;
            Camera camera = null;
            Dictionary<Renderer, Material[]> nativeMaterials = null;
            var nativeCopies = new List<Material>();
            string reportPath = Path.Combine(output, "summary.txt");
            try
            {
                if (captureBackend != originalBackend) SetTerminalLightingBackend(captureBackend);
                report.AppendLine("captureBackend=" + captureBackend);
                camera = CreateTerminalSsaoCamera(source, caseName != "standard", out owner);
                if (caseName == "radial-one")
                {
                    var radial = camera.GetComponent<Omni.RadialCamera>();
                    radial.SetViewScale(1f);
                }
                // 全段階で同じ投影を維持する。RT解除後のGame View aspectを計測に使わない。
                const int width = 1440;
                // 見本と同じ横長の比較用出力。全段階で固定し、現在のUIレイアウトに依存させない。
                const int height = 520;
                camera.aspect = (float)width / height;
                // Depth差の所有者候補を物理Cameraのrayで列挙する。Bounds候補は描画IDの証拠ではない。
                foreach (Vector2 point in new[] { new Vector2(.59f, .86f), new Vector2(.44f, .71f) })
                {
                    // sourceのUI由来aspectを使わず、比較Cameraの投影と物理姿勢でrayを作る。
                    Ray ray = camera.ViewportPointToRay(new Vector3(point.x, 1f - point.y, 0f));
                    MethodInfo intersect = typeof(HandleUtility).GetMethod("IntersectRayMesh", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                        null, new[] { typeof(Ray), typeof(Mesh), typeof(Matrix4x4), typeof(RaycastHit).MakeByRefType() }, null);
                    if (intersect == null) throw new InvalidOperationException("Physical mesh ray diagnostic is unavailable.");
                    foreach (Renderer target in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>(true)))
                    {
                        if (!target.bounds.IntersectRay(ray, out float distance)) continue;
                        Mesh mesh = target.GetComponent<MeshFilter>()?.sharedMesh;
                        if (mesh == null) continue;
                        object[] args = { ray, mesh, target.localToWorldMatrix, default(RaycastHit) };
                        if (!(bool)intersect.Invoke(null, args)) continue;
                        var hit = (RaycastHit)args[3];
                        var block = new MaterialPropertyBlock();
                        target.GetPropertyBlock(block);
                        report.AppendLine($"physicalMeshHit={point}; point={hit.point:R}; distance={hit.distance:R}; triangle={hit.triangleIndex}; enabled={target.enabled}; forceOff={target.forceRenderingOff}; rigid={block.GetFloat("_RadialGlobal_UseRigidAnchor")}; useLogical={block.GetFloat("_RadialGlobal_UseRadialTransform")}");
                        report.AppendLine($"rayCandidate={point}; distance={distance:R}; path={HierarchyPath(target.transform)}; bounds={target.bounds}; materials=" +
                            string.Join(",", target.sharedMaterials.Select(material => material == null ? "null" : AssetDatabase.GetAssetPath(material) + "|" + AssetDatabase.GetAssetPath(material.shader))));
                    }
                }
                report.AppendLine($"resolution={width}x{height}; sourceAspect={source.aspect:R}");
                File.WriteAllText("TestResults/TerminalSsao/latest-isolation.txt", "RUNNING: " + output);
                yield return null;
                var original0 = Take("00-original-first");
                yield return null;
                var original1 = Take("01-original-repeat");
                CompareIsolationFrames(report, "original-repeat", original0, original1);

                variant = new IsolationFeatureSlot(camera.GetUniversalAdditionalCameraData().scriptableRenderer);
                report.AppendLine("ssao=" + EditorJsonUtility.ToJson(variant.SsaoFeature));
                report.AppendLine("originalSsaoShader=" + variant.OriginalShader + "; clonedSsaoShader=" + variant.ClonedShader);
                yield return null;
                var onFirst = Take("02-clone-on-first");
                yield return null;
                var on = Take("03-clone-on-repeat");
                CompareIsolationFrames(report, "clone-control", original1, on);
                CompareIsolationFrames(report, "on-first-repeat", onFirst, on);

                variant.SsaoFeature.SetActive(false);
                yield return null;
                var offFirst = Take("04-clone-off-first");
                yield return null;
                var off = Take("05-clone-off-repeat");
                CompareIsolationFrames(report, "off-first-repeat", offFirst, off);
                CompareIsolationFrames(report, "on-off", on, off);

                variant.SsaoFeature.SetActive(true);
                yield return null;
                var returnFirst = Take("06-clone-on-return-first");
                yield return null;
                var returned = Take("07-clone-on-return-repeat");
                CompareIsolationFrames(report, "on-return", on, returned);
                CompareIsolationFrames(report, "return-first-repeat", returnFirst, returned);

                // 別CameraのpacketがAへ漏れないことを確認する。Bは異なる写像尺度を持つ。
                Camera cameraA = camera;
                camera = CreateTerminalSsaoCamera(source, true, out otherOwner);
                camera.aspect = (float)width / height;
                var otherRadial = camera.GetComponent<Omni.RadialCamera>();
                otherRadial.SetViewScale(caseName == "radial-one" ? 100f : 1f);
                report.AppendLine($"cameraSequence=A:{cameraA.GetEntityId()} -> B:{camera.GetEntityId()} -> A; B.log2ViewScale={otherRadial.EffectiveLog2ViewScale:R}");
                yield return null;
                Take("07b-other-camera-on");
                camera = cameraA;
                yield return null;
                var afterOther = Take("07c-camera-a-return");
                CompareIsolationFrames(report, "camera-a-b-a", returned, afterOther);
                Object.DestroyImmediate(otherOwner);
                otherOwner = null;

                // 修正前の旧cacheを複製内だけで再現し、同じ投影・TAA位相で因果を再確認する。
                variant.SetShader("Packages/com.unity.render-pipelines.universal/Shaders/Utils/ScreenSpaceAmbientOcclusion.shader");
                yield return null;
                var oldOn = Take("08-old-urp-on");
                CompareIsolationFrames(report, "product-on-vs-old-urp-on", on, oldOn);
                variant.SsaoFeature.SetActive(false);
                yield return null;
                var oldOff = Take("09-old-urp-off");
                CompareIsolationFrames(report, "old-urp-on-off", oldOn, oldOff);
                CompareIsolationFrames(report, "off-control", off, oldOff);

                variant.Dispose();
                variant = null;
                yield return null;
                var restored = Take("10-original-restored");
                CompareIsolationFrames(report, "original-restored", original1, restored);
                if (caseName == "legacy")
                {
                    // 投影Standardだけでなく、球の元URPマテリアルも対照にする。
                    // Renderer参照の交換は専用Cameraの同期Render内に限定し、asset自体は変更しない。
                    camera = CreateTerminalSsaoCamera(source, false, out otherOwner);
                    camera.aspect = (float)width / height;
                    variant = new IsolationFeatureSlot(camera.GetUniversalAdditionalCameraData().scriptableRenderer);
                    yield return null;
                    var convertedOn = Take("11-standard-converted-on");
                    variant.SsaoFeature.SetActive(false);
                    yield return null;
                    var convertedOff = Take("12-standard-converted-off");
                    CompareIsolationFrames(report, "standard-converted-on-off", convertedOn, convertedOff);
                    report.AppendLine("nativeMaterialScope=Brass, PlasticWhiteRough, PlasticBlackSmooth; embedded back/bottom Mat2 remains unchanged");
                    // 統合切替は元のMaterialのShaderをその場で差し替えるため、Radial状態には「元のMaterial」という
                    // 別の資産がありません。同梱のRadial Shaderを元のShaderへ戻した一時コピーを対照にします
                    // （資産は変更しません）。切替前のSceneなら、元のMaterialがそのまま対照になります。
                    nativeMaterials = ballRoot.GetComponentsInChildren<Renderer>(true)
                        .Where(target => target.sharedMaterials.All(material => AssetDatabase.GetAssetPath(material)
                            .StartsWith("Assets/Scenes/Terminal/Art/Props/Materials/", StringComparison.Ordinal)))
                        .ToDictionary(target => target,
                        target => target.sharedMaterials.Select(material =>
                        {
                            string path = AssetDatabase.GetAssetPath(material);
                            Material nativeMaterial = material;
                            if (Omni.Converter.OmniShaderCatalogResolver.TryResolveSource(
                                    material.shader, out Shader sourceShader, out _))
                            {
                                nativeMaterial = new Material(material)
                                {
                                    shader = sourceShader,
                                    hideFlags = HideFlags.HideAndDontSave
                                };
                                nativeCopies.Add(nativeMaterial);
                            }
                            report.AppendLine("nativeMaterial=" + path + "; shader=" + AssetDatabase.GetAssetPath(nativeMaterial.shader));
                            return nativeMaterial;
                        }).ToArray());
                    yield return null;
                    var nativeOff = Take("13-standard-native-off");
                    report.AppendLine("converted-vs-native-off; color=" + IsolationDifference(convertedOff.Pixels, nativeOff.Pixels));
                    variant.SsaoFeature.SetActive(true);
                    yield return null;
                    var nativeOn = Take("14-standard-native-on");
                    CompareIsolationFrames(report, "standard-native-on-off", nativeOn, nativeOff);
                    nativeMaterials = null;
                    foreach (Material nativeCopy in nativeCopies) Object.DestroyImmediate(nativeCopy);
                    nativeCopies.Clear();
                    variant.Dispose();
                    variant = null;
                    Object.DestroyImmediate(otherOwner);
                    otherOwner = null;
                }
                if (RadialBatchRendererRegistry.Mode != captureBackend ||
                    EditorJsonUtility.ToJson(sourcePipeline) != sourceState ||
                    EditorJsonUtility.ToJson(source) != cameraState || scene.isDirty != originalDirty)
                    throw new InvalidOperationException("Isolation changed source state; inspect summary before using results.");
                report.AppendLine("sourceStateRestored=True");
                File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                File.WriteAllText("TestResults/TerminalSsao/latest-isolation.txt", "CAPTURED; acceptance=UNVERIFIED; output=" + output);
                yield break;

                LightingVerificationCaptureService.Capture Take(string stem)
                {
                    if (RadialBatchRendererRegistry.Mode != captureBackend)
                        throw new InvalidOperationException("Backend changed during SSAO isolation.");
                    LightingVerificationCaptureService.Capture capture;
                    // URPの公開APIで履歴とjitter位相を揃える。共有Camera設定は変更しない。
                    camera.GetUniversalAdditionalCameraData().resetHistory = true;
                    // 実行中のRendererのSSAO枠だけを専用Cameraの同期Render中に差し替える。
                    // 元Feature/Renderer asset/パイプライン/backendは変更しない。
                    var savedMaterials = nativeMaterials?.Keys.ToDictionary(target => target, target => target.sharedMaterials);
                    try
                    {
                        if (nativeMaterials != null)
                            foreach (var entry in nativeMaterials) entry.Key.sharedMaterials = entry.Value;
                        using (variant?.UseForCapture())
                            capture = LightingVerificationCaptureService.CaptureHdr(camera, sphere, output, stem,
                                width, height, requireInputBuffers: true, captureRendererMask: false, previewDisplayColor: true);
                    }
                    finally
                    {
                        if (savedMaterials != null)
                            foreach (var entry in savedMaterials) entry.Key.sharedMaterials = entry.Value;
                    }
                    report.AppendLine(stem + "; radialActive=" + capture.RadialActive +
                        "; projection=" + capture.ProjectionMatrix.ToString("R") +
                        "; view=" + capture.ViewMatrix.ToString("R") +
                        "; ssaoKeywordAfterRender=" + Shader.IsKeywordEnabled("_SCREEN_SPACE_OCCLUSION"));
                    if (stem == "03-clone-on-repeat")
                        RecordPhysicalPixelEvidence(
                            report, camera, ballRoot, capture, output, stem,
                            captureBackend);
                    File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
                    return capture;
                }
            }
            finally
            {
                if (otherOwner != null) Object.DestroyImmediate(otherOwner);
                if (owner != null) Object.DestroyImmediate(owner);
                variant?.Dispose();
                if (RadialBatchRendererRegistry.Mode != originalBackend) SetTerminalLightingBackend(originalBackend);
                Omni.RadialGlobalRenderSystem.MarkDirty();
                File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8);
            }
        }

        /// <summary>球・台座・接地床のGPU IDと本描画depthを同じ物理点で照合する。</summary>
        private static void RecordPhysicalPixelEvidence(
            StringBuilder report,
            Camera camera,
            Transform ballRoot,
            LightingVerificationCaptureService.Capture capture,
            string outputDirectory,
            string stem,
            RadialSceneBatchBackendMode backend)
        {
            var intersection = typeof(HandleUtility).GetMethod("IntersectRayMesh", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(Ray), typeof(Mesh), typeof(Matrix4x4), typeof(RaycastHit).MakeByRefType() }, null);
            if (intersection == null) throw new InvalidOperationException("Mesh ray evidence is unavailable.");
            Renderer floor = camera.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .Single(item => HierarchyPath(item.transform) == "Root/MainRoom/Terminal_MainRoom/Floor Center Ring");
            Renderer[] sphereRenderers = ActiveGroup("Ball");
            Renderer[] standRenderers = ActiveGroup("Stand");
            if (!floor.enabled || !floor.gameObject.activeInHierarchy)
                throw new InvalidOperationException("Terminal contact floor Renderer is disabled.");
            var groups = new[]
            {
                (Id: "sphere", Renderers: sphereRenderers),
                (Id: "stand", Renderers: standRenderers),
                (Id: "floor", Renderers: new[] { floor })
            };
            var groupRenderers = groups.ToDictionary(group => group.Id, group => group.Renderers);
            var masks = new Dictionary<string, bool[]>();
            foreach (var group in groups)
            {
                // 本描画と同じcapture（Camera行列とRadial packet）でIDを描く。単独APIは直前のpacketを引き直す。
                bool[] mask = LightingVerificationCaptureService.CaptureRendererGpuMask(
                    camera, group.Renderers, outputDirectory, stem + "-" + group.Id,
                    capture.Width, capture.Height, capture);
                masks.Add(group.Id, mask);
                report.AppendLine($"gpuId={group.Id}; backend={backend}; radialActive={capture.RadialActive}; " +
                    $"pixels={mask.Count(drawn => drawn)}; renderers=" +
                    string.Join(",", group.Renderers.Select(renderer => HierarchyPath(renderer.transform))));
            }
            Renderer[] targets = sphereRenderers.Concat(standRenderers)
                .Concat(new[] { floor }).ToArray();
            if (capture.DepthPixels.Length != capture.Width * capture.Height)
                throw new InvalidOperationException("Main Camera depth buffer is missing.");
            if (capture.RadialActive &&
                (!capture.HasRadialSnapshot || !capture.RadialEyeAtWarpCenter))
                throw new InvalidOperationException(
                    "Physical pixel evidence requires a self-centered radial camera.");

            foreach (var sample in new[]
            {
                (Id: "sphere", Point: new Vector2(.415f, .59f),
                    Roi: new Rect(.400f, .500f, .060f, .177f), RoiName: "ball-surface-logo"),
                (Id: "stand", Point: new Vector2(.43f, .712f),
                    Roi: new Rect(.395f, .658f, .095f, .098f), RoiName: "ball-ground-shadow")
            })
            {
                if (!sample.Roi.Contains(sample.Point))
                    throw new InvalidOperationException("Physical sample left its ROI: " + sample.Id);
                int x = Mathf.FloorToInt(sample.Point.x * capture.Width);
                int y = capture.Height - 1 - Mathf.FloorToInt(sample.Point.y * capture.Height);
                if (!TryMatchMainDepth(sample.Id, x, y, out string evidence))
                    throw new InvalidOperationException(
                        "GPU ID and main depth missed " + sample.Id + ": " + evidence);
                report.AppendLine($"physicalPixel={sample.Id}; roi={sample.RoiName}; " + evidence);
            }

            // 大きな床の固定画素はmesh補間差が出るため、ROI内で本描画Depthと
            // 一致する画素を選ぶ。接地影ROIでは台座の背後のIDを排除する。
            RequireFloorEvidence(
                new Rect(.520f, .780f, .160f, .120f),
                "floor", "unshadowed-floor");
            RequireFloorEvidence(
                new Rect(.395f, .658f, .095f, .098f),
                "floor-contact", "ball-ground-shadow");

            void RequireFloorEvidence(Rect roi, string id, string roiName)
            {
                int maskCandidates = 0;
                string lastMismatch = "no floor ID pixels in ROI";
                // まず格子で探し、見つからない場合は全画素を検査する。
                // 許容差は固定のまま、捕捉する物理点だけを選び直す。
                foreach (int stride in new[] { 3, 1 })
                {
                    for (int topY = Mathf.CeilToInt(roi.yMin * capture.Height);
                         topY < roi.yMax * capture.Height; topY += stride)
                    for (int x = Mathf.CeilToInt(roi.xMin * capture.Width);
                         x < roi.xMax * capture.Width; x += stride)
                    {
                        int y = capture.Height - 1 - topY;
                        if (!masks["floor"][y * capture.Width + x]) continue;
                        maskCandidates++;
                        if (!TryMatchMainDepth("floor", x, y, out string evidence))
                        {
                            lastMismatch = evidence;
                            continue;
                        }
                        report.AppendLine($"physicalPixel={id}; roi={roiName}; " +
                            evidence + $"; maskCandidates={maskCandidates}; stride={stride}");
                        return;
                    }
                }
                throw new InvalidOperationException(
                    $"{roiName} has no floor GPU ID pixel matching main depth; " +
                    $"maskCandidates={maskCandidates}; lastMismatch={lastMismatch}");
            }

            Renderer[] ActiveGroup(string name)
            {
                Transform group = ballRoot.Find(name);
                if (group == null)
                    throw new InvalidOperationException("Terminal ball group is missing: " + name);
                Renderer[] renderers = group.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer.enabled &&
                        renderer.gameObject.activeInHierarchy).ToArray();
                if (renderers.Length == 0)
                    throw new InvalidOperationException(
                        "Terminal ball group has no active Renderer: " + name);
                return renderers;
            }

            bool TryMatchMainDepth(
                string id, int x, int y, out string evidence)
            {
                evidence = $"pixel={x},{y}; mask=False";
                int index = y * capture.Width + x;
                if (!masks[id][index]) return false;
                Ray ray = camera.ViewportPointToRay(new Vector3((x + .5f) / capture.Width, (y + .5f) / capture.Height, 0));
                Renderer nearest = null;
                RaycastHit hit = default;
                foreach (Renderer target in targets)
                {
                    Mesh mesh = target.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh == null || !target.enabled || !target.gameObject.activeInHierarchy) continue;
                    object[] arguments = { ray, mesh, target.localToWorldMatrix, default(RaycastHit) };
                    if (!(bool)intersection.Invoke(null, arguments)) continue;
                    var candidate = (RaycastHit)arguments[3];
                    if (nearest == null || candidate.distance < hit.distance) { nearest = target; hit = candidate; }
                }
                if (nearest == null || !groupRenderers[id].Contains(nearest))
                {
                    evidence = $"pixel={x},{y}; mask=True; physicalNearest=" +
                        (nearest == null ? "none" : HierarchyPath(nearest.transform));
                    return false;
                }
                Vector3 view;
                if (capture.RadialActive)
                {
                    Vector3 relative = hit.point - capture.CameraPosition;
                    if (!Omni.Logical.Vector3.TryFromFloat3(new Unity.Mathematics.float3(relative.x, relative.y, relative.z), out var logical) ||
                        !capture.RadialSettings.TryMap(logical, out var mapped))
                    {
                        evidence = $"pixel={x},{y}; mask=True; physical mapping failed";
                        return false;
                    }
                    Vector3 mappedWorld = new Vector3(mapped.x, mapped.y, mapped.z);
                    view = new Vector3(Vector3.Dot(capture.RadialGpuFrame.ViewRow0, mappedWorld),
                        Vector3.Dot(capture.RadialGpuFrame.ViewRow1, mappedWorld), Vector3.Dot(capture.RadialGpuFrame.ViewRow2, mappedWorld));
                }
                else view = capture.ViewMatrix.MultiplyPoint3x4(hit.point);
                Vector4 clip = GL.GetGPUProjectionMatrix(capture.ProjectionMatrix, true) * new Vector4(view.x, view.y, view.z, 1);
                if (!float.IsFinite(clip.w) || Mathf.Abs(clip.w) < 1.0e-8f)
                {
                    evidence = $"pixel={x},{y}; mask=True; invalid clip W";
                    return false;
                }
                float expected = clip.z / clip.w;
                float actual = capture.DepthPixels[y * capture.Width + x].g;
                float error = Mathf.Abs(expected - actual);
                evidence = $"pixel={x},{y}; mask=True; renderer={HierarchyPath(nearest.transform)}; " +
                    $"world={hit.point:R}; expectedRaw={expected:R}; actualRaw={actual:R}; error={error:R}";
                return LightingVerificationCaptureService.MatchesRendererGpuMaskAndDepth(
                    masks[id], capture.DepthPixels, capture.Width, capture.Height,
                    x, y, expected);
            }
        }

        /// <summary>URP 17.6の実行時Feature枠を、Render呼出しの間だけ複製へ交換する。</summary>
        private sealed class IsolationFeatureSlot : IDisposable
        {
            private readonly List<ScriptableRendererFeature> features;
            private readonly int index;
            private readonly ScriptableRendererFeature original;
            public ScriptableRendererFeature SsaoFeature { get; }
            public string OriginalShader { get; }
            public string ClonedShader { get; }

            public IsolationFeatureSlot(ScriptableRenderer renderer)
            {
                if (UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ScriptableRenderer).Assembly)?.version != "17.6.0")
                    throw new InvalidOperationException("SSAO isolation requires the inspected URP 17.6.0 contract.");
                FieldInfo field = typeof(ScriptableRenderer).GetField("m_RendererFeatures", BindingFlags.Instance | BindingFlags.NonPublic);
                features = field?.GetValue(renderer) as List<ScriptableRendererFeature>;
                if (features == null) throw new InvalidOperationException("URP runtime feature list changed.");
                original = features.Single(item => item != null && item.GetType().Name == "ScreenSpaceAmbientOcclusion");
                index = features.IndexOf(original);
                FieldInfo shaderField = original.GetType().GetField("m_RasterizationShader", BindingFlags.Instance | BindingFlags.NonPublic);
                if (shaderField == null) throw new InvalidOperationException("URP SSAO shader field changed.");
                // 製品は、Feature が持つ Shader ではなく、描画に使う Material の Shader を替える。
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                object pass = original.GetType().GetField("m_AAOPass", flags)?.GetValue(original);
                Shader bound = (pass?.GetType().GetField("m_Material", flags)?.GetValue(pass) as Material)?.shader;
                if (bound == null) throw new InvalidOperationException("URP SSAO pass material changed.");
                OriginalShader = AssetDatabase.GetAssetPath(bound);
                SsaoFeature = Object.Instantiate(original);
                SsaoFeature.hideFlags = HideFlags.HideAndDontSave;
                // 初期化時に最新の共有resourceを拾うと、SSAO On/Off以外も変わってしまう。
                SsaoFeature.Dispose();
                shaderField.SetValue(SsaoFeature, bound);
                SsaoFeature.Create();
                SsaoFeature.SetActive(true);
                ClonedShader = AssetDatabase.GetAssetPath(shaderField.GetValue(SsaoFeature) as Shader);
            }

            public IDisposable UseForCapture()
            {
                if (features[index] != original) throw new InvalidOperationException("Runtime SSAO slot ownership changed.");
                features[index] = SsaoFeature;
                return new SlotRestore(this);
            }

            internal void SetShader(string path)
            {
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader == null) throw new InvalidOperationException("Diagnostic SSAO shader is missing: " + path);
                var field = typeof(ScreenSpaceAmbientOcclusion).GetField("m_RasterizationShader", BindingFlags.Instance | BindingFlags.NonPublic);
                SsaoFeature.Dispose();
                field.SetValue(SsaoFeature, shader);
                SsaoFeature.Create();
            }

            private sealed class SlotRestore : IDisposable
            {
                private readonly IsolationFeatureSlot owner;
                internal SlotRestore(IsolationFeatureSlot value) { owner = value; }
                public void Dispose() { owner.features[owner.index] = owner.original; }
            }

            public void Dispose()
            {
                if (features[index] == SsaoFeature) features[index] = original;
                SsaoFeature.Dispose();
                Object.DestroyImmediate(SsaoFeature);
            }
        }

        [Serializable]
        private sealed class IsolationLightingState
        {
            public float ambientIntensity = RenderSettings.ambientIntensity;
            public float reflectionIntensity = RenderSettings.reflectionIntensity;
            public string skybox = AssetDatabase.GetAssetPath(RenderSettings.skybox);
        }

        private static void CompareIsolationFrames(StringBuilder report, string label,
            LightingVerificationCaptureService.Capture a, LightingVerificationCaptureService.Capture b)
        {
            if (a.Width != b.Width || a.Height != b.Height ||
                a.ProjectionMatrix != b.ProjectionMatrix || a.ViewMatrix != b.ViewMatrix)
                throw new InvalidOperationException(label + ": capture projection changed.");
            report.AppendLine(label + "; color=" + IsolationDifference(a.Pixels, b.Pixels) +
                "; depth=" + IsolationDifference(a.DepthPixels, b.DepthPixels) +
                "; normal=" + IsolationDifference(a.NormalPixels, b.NormalPixels));
            // 見本と同じMainCamera画角の固定ROI。対象IDマスクとは呼ばず、画像で対象を確認する。
            foreach (var roi in new[]
            {
                ("ball-surface-logo", new Rect(.400f, .500f, .060f, .177f)),
                ("ball-ground-shadow", new Rect(.395f, .658f, .095f, .098f)),
                ("back-wall-left", new Rect(.155f, .365f, .230f, .178f)),
                ("back-wall-right", new Rect(.675f, .275f, .215f, .248f)),
                ("unshadowed-floor", new Rect(.520f, .780f, .160f, .120f))
            })
            {
                double luminanceA = 0, luminanceB = 0;
                int count = 0;
                float maxDifference = 0;
                for (int topY = Mathf.CeilToInt(roi.Item2.yMin * a.Height); topY < roi.Item2.yMax * a.Height; topY++)
                for (int x = Mathf.CeilToInt(roi.Item2.xMin * a.Width); x < roi.Item2.xMax * a.Width; x++)
                {
                    int index = (a.Height - 1 - topY) * a.Width + x;
                    float la = Luminance(a.Pixels[index]);
                    float lb = Luminance(b.Pixels[index]);
                    luminanceA += la;
                    luminanceB += lb;
                    maxDifference = Mathf.Max(maxDifference, Mathf.Abs(la - lb));
                    count++;
                }
                report.AppendLine($"{label}; roi={roi.Item1}; topLeftNormalized={roi.Item2}; pixels={count}; " +
                    $"meanA={luminanceA / count:R}; meanB={luminanceB / count:R}; maxLuminanceDifference={maxDifference:R}");
            }
            if (!a.DepthPixels.SequenceEqual(b.DepthPixels) || !a.NormalPixels.SequenceEqual(b.NormalPixels))
                throw new InvalidOperationException(label + ": depth/normal changed; this is not an SSAO-only comparison.");
        }

        private static string IsolationDifference(Color[] a, Color[] b)
        {
            if (a.Length == 0 || a.Length != b.Length)
                throw new InvalidOperationException("Missing or mismatched isolation buffers.");
            var errors = new float[a.Length];
            double mean = 0;
            int changed = 0;
            for (int i = 0; i < a.Length; i++)
            {
                float error = Mathf.Max(Mathf.Abs(a[i].r - b[i].r), Mathf.Abs(a[i].g - b[i].g), Mathf.Abs(a[i].b - b[i].b));
                if (!float.IsFinite(error)) throw new InvalidOperationException("Nonfinite isolation pixel.");
                errors[i] = error;
                mean += error;
                if (error > 0) changed++;
            }
            Array.Sort(errors);
            return $"mean:{mean / a.Length:R},p95:{errors[(int)((errors.Length - 1) * .95)]:R},max:{errors[errors.Length - 1]:R},changed:{changed}/{a.Length}";
        }
    }
}
