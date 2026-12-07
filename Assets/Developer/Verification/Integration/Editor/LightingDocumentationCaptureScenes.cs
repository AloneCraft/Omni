using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.BatchRendering;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.Media;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 公開文書の「はじめに」と照明の使い方に載せる、追加の絵と動画を撮ります。
    /// どれも Scene と資産を保存しません。撮影の後は Scene の構成、描く道筋、品質設定の Pipeline を元に戻します。
    /// </summary>
    public static partial class LightingVerificationSceneBuilder
    {
        private const string FiniteBakeSpaceName = "Finite Bake Space";
        private const string LightmapScenePath =
            "Assets/Developer/Verification/Core/Fixtures/Lighting/Lightmaps.unity";

        /// <summary>地球の半径ほど離れた場所。float の目盛りはここで約 0.5 m になる。</summary>
        private static readonly Vector3 FarWorldOffset = new Vector3(4_500_000f, 0f, 4_500_000f);

        /// <summary>
        /// バッチ実行の入口です。追加の 3 つを順に撮ります。出力先は <c>-docOut &lt;絶対パス&gt;</c>。
        /// </summary>
        public static void CaptureDocumentationScenesBatch()
        {
            int exitCode = 1;
            var summary = new StringBuilder();
            string output = null;
            string previousPipelinePath = AssetDatabase.GetAssetPath(QualitySettings.renderPipeline);
            RadialSceneBatchBackendMode previousBackend = RadialBatchRendererRegistry.Mode;
            try
            {
                output = ReadDocOutArgument();
                Directory.CreateDirectory(output);
                RequireQuietEditorForDocCapture();
                // -docSteps float,apv,lightmap で撮るものを選べる（既定は全部）。
                string[] arguments = Environment.GetCommandLineArgs();
                int stepsIndex = Array.IndexOf(arguments, "-docSteps");
                string steps = stepsIndex >= 0 && stepsIndex + 1 < arguments.Length ? arguments[stepsIndex + 1] : "float,apv,lightmap";
                if (steps.Contains("float"))
                    RunDocStep(summary, "float", () => CaptureFloatPrecision(Path.Combine(output, "float"), summary));
                if (steps.Contains("apv"))
                    RunDocStep(summary, "apv-outside", () => CaptureApvOutside(Path.Combine(output, "apv"), summary));
                if (steps.Contains("lightmap"))
                    RunDocStep(summary, "lightmap", () => CaptureLightmapMovedRoot(Path.Combine(output, "lightmap"), summary));
                exitCode = summary.ToString().Contains(".result=failed") ? 1 : 0;
            }
            catch (Exception exception)
            {
                summary.AppendLine("failure=" + exception);
                Debug.LogError("[Omni][DocCapture] Scene capture failed: " + exception);
            }
            finally
            {
                RadialSceneBatchRendererService.SetMode(previousBackend);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                QualitySettings.renderPipeline = string.IsNullOrEmpty(previousPipelinePath)
                    ? null
                    : AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(previousPipelinePath);
                if (output != null)
                    File.WriteAllText(Path.Combine(output, "scenes-summary.txt"), summary.ToString(), Encoding.UTF8);
                Debug.Log("[Omni][DocCapture] Scene capture finished with " + exitCode);
                if (Application.isBatchMode)
                    EditorApplication.Exit(exitCode);
            }
        }

        private static void RunDocStep(StringBuilder summary, string name, Action action)
        {
            try
            {
                action();
                summary.AppendLine($"{name}.result=passed");
            }
            catch (Exception exception)
            {
                summary.AppendLine($"{name}.result=failed");
                summary.AppendLine($"{name}.failure={exception}");
                Debug.LogError($"[Omni][DocCapture] {name} failed: {exception}");
            }
            finally
            {
                Scene active = SceneManager.GetActiveScene();
                if (active.IsValid() && active.isDirty && !string.IsNullOrEmpty(active.path))
                    ClearSharedProbeSceneDirtiness(active);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        // ---- 1. Unity 標準で、遠くに置いた物が崩れる・震える ----

        private static void CaptureFloatPrecision(string output, StringBuilder summary)
        {
            Directory.CreateDirectory(output);
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            PrepareProbePipeline(ProductPipelinePath);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null)
                throw new InvalidOperationException("URP Lit shader was not found.");
            Material Make(Color color)
            {
                var material = new Material(lit);
                material.SetColor("_BaseColor", color);
                material.SetFloat("_Smoothness", 0.2f);
                return material;
            }

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.6f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(45f, -35f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.5f, 0.6f);

            var world = new GameObject("World").transform;
            void Add(PrimitiveType type, Vector3 position, Vector3 scale, Color color, Vector3 euler = default)
            {
                GameObject item = GameObject.CreatePrimitive(type);
                UnityEngine.Object.DestroyImmediate(item.GetComponent<Collider>());
                item.transform.SetParent(world, false);
                item.transform.localPosition = position;
                item.transform.localRotation = Quaternion.Euler(euler);
                item.transform.localScale = scale;
                item.GetComponent<MeshRenderer>().sharedMaterial = Make(color);
            }

            Add(PrimitiveType.Plane, Vector3.zero, new Vector3(6f, 1f, 6f), new Color(0.35f, 0.55f, 0.3f));
            Add(PrimitiveType.Capsule, new Vector3(0f, 0.85f, 3f), new Vector3(0.5f, 0.85f, 0.5f), new Color(0.9f, 0.6f, 0.3f));
            Add(PrimitiveType.Sphere, new Vector3(-1.2f, 0.35f, 2.2f), Vector3.one * 0.7f, new Color(0.85f, 0.2f, 0.2f));
            for (int i = 0; i < 6; i++)
            {
                Add(PrimitiveType.Cube, new Vector3(1.2f + i * 0.45f, 0.15f + i * 0.05f, 2f + i * 0.6f),
                    Vector3.one * (0.3f + i * 0.05f), new Color(0.3f, 0.45f, 0.9f), new Vector3(0f, i * 17f, 0f));
            }
            for (int i = 0; i < 9; i++)
            {
                Add(PrimitiveType.Cylinder, new Vector3(-3f + i * 0.75f, 0.6f, 6f), new Vector3(0.08f, 0.6f, 0.08f),
                    new Color(0.9f, 0.9f, 0.85f));
            }

            var cameraObject = new GameObject("Doc Camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 2000f;
            camera.fieldOfView = 55f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.55f, 0.7f, 0.9f);

            foreach (bool far in new[] { false, true })
            {
                Vector3 offset = far ? FarWorldOffset : Vector3.zero;
                world.position = offset;
                string stem = Path.Combine(output, far ? "far" : "origin");
                var luminance = new List<float>();
                EncodeDocClip(stem, camera, 90, index =>
                {
                    // 目の高さ 1.7 m で、3 秒かけて 1.5 m だけ前へ歩く。
                    float walk = 1.5f * index / 89f;
                    camera.transform.position = offset + new Vector3(0f, 1.7f, -2.5f + walk);
                    camera.transform.rotation = Quaternion.LookRotation(
                        new Vector3(0f, 0.9f, 3f) - new Vector3(0f, 1.7f, -2.5f + walk));
                }, luminance);
                summary.AppendLine($"float.{(far ? "far" : "origin")}.offset={offset.ToString("R")}");
                summary.AppendLine($"float.{(far ? "far" : "origin")}.cameraPositionFirst={(offset + new Vector3(0f, 1.7f, -2.5f)).ToString("R")}");
                summary.AppendLine($"float.{(far ? "far" : "origin")}.centerLuminanceMin={luminance.Min():R};max={luminance.Max():R}");
            }
        }

        // ---- 2. APV の部屋を外から見る（動かない背景の前を部屋が動く） ----

        private static void CaptureApvOutside(string output, StringBuilder summary)
        {
            Directory.CreateDirectory(output);
            RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
            RadialSceneBatchRendererService.ProcessPendingChanges();
            PrepareProbePipeline(ApvPipelinePath);
            Scene scene = EditorSceneManager.OpenScene(
                LightingVerificationPaths.AdaptiveProbeVolumeScene, OpenSceneMode.Single);
            LightingVerificationController controller = FindDocApvController(scene);
            Renderer witness = controller.StandardWitness;
            if (controller.BakedDataAsset is not ProbeVolumeBakingSet bakingSet || !bakingSet.HasBakedData())
                throw new InvalidOperationException("Saved APV cells are required.");
            OmniAdaptiveProbeVolumeSpace space = witness.GetComponentInParent<OmniAdaptiveProbeVolumeSpace>();
            Transform root = space.transform;
            Vector3 original = root.localPosition;
            RefreshAndValidateApvSpace(space);
            WarmUpProbeCamera(controller, witness, output, "warmup", true, bakingSet);

            Bounds room = RoomBounds(root);
            Vector3 forward = controller.StandardCaptureCamera.transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            float size = Mathf.Max(room.size.x, room.size.z);
            Vector3 shift = right * size * 1.2f;

            Camera outside = BuildStaticBackdrop(room, forward, right, size);
            summary.AppendLine("apv.room=" + room);
            summary.AppendLine("apv.shift=" + shift.ToString("R"));
            try
            {
                foreach (bool useSpace in new[] { true, false })
                {
                    root.localPosition = original;
                    space.enabled = true;
                    RefreshAndValidateApvSpace(space);
                    space.enabled = useSpace;
                    string stem = Path.Combine(output, useSpace ? "apv-outside-with-space" : "apv-outside-without-space");
                    var luminance = new List<float>();
                    EncodeDocClip(stem, outside, 150, index =>
                    {
                        float t = Mathf.Clamp01((index - 30) / 90f);
                        root.localPosition = original + shift * (t * t * (3f - 2f * t));
                        if (useSpace)
                            RefreshAndValidateApvSpace(space);
                        ProbeReferenceVolume.instance.PerformPendingOperations();
                    }, luminance, witness);
                    summary.AppendLine($"apv.{(useSpace ? "with" : "without")}.witnessLuminanceFirst={luminance[0]:R};last={luminance[^1]:R}");
                }
            }
            finally
            {
                root.localPosition = original;
                space.enabled = true;
                space.TryRefreshNow(out _);
            }
        }

        private static Bounds RoomBounds(Transform root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            if (renderers.Length == 0)
                throw new InvalidOperationException("The display root has no renderers.");
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer renderer in renderers)
                bounds.Encapsulate(renderer.bounds);
            return bounds;
        }

        /// <summary>
        /// 表示の Root の外に、動かない格子の地面と柱と、外から部屋を見るカメラを置きます。
        /// 照明に頼らない Unlit で描くので、部屋の明るさの比べ方に影響しません。
        /// </summary>
        private static Camera BuildStaticBackdrop(Bounds room, Vector3 forward, Vector3 right, float size)
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit == null)
                throw new InvalidOperationException("URP Unlit shader was not found.");
            var checker = new Texture2D(64, 64, TextureFormat.RGBA32, true) { filterMode = FilterMode.Bilinear };
            for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                bool dark = ((x / 32) + (y / 32)) % 2 == 0;
                bool line = x % 32 == 0 || y % 32 == 0;
                checker.SetPixel(x, y, line ? new Color(0.1f, 0.1f, 0.12f) : dark ? new Color(0.42f, 0.44f, 0.48f) : new Color(0.62f, 0.64f, 0.68f));
            }
            checker.Apply(true);
            var ground = new Material(unlit);
            ground.SetTexture("_BaseMap", checker);
            ground.SetTextureScale("_BaseMap", new Vector2(60f, 60f));
            var pillarMaterial = new Material(unlit);
            pillarMaterial.SetColor("_BaseColor", new Color(0.95f, 0.75f, 0.2f));

            var backdrop = new GameObject("Doc Static Backdrop").transform;
            GameObject plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            plane.transform.SetParent(backdrop, false);
            plane.transform.position = new Vector3(room.center.x, room.min.y - 0.02f, room.center.z);
            plane.transform.localScale = new Vector3(size * 2.4f, 1f, size * 2.4f);
            plane.GetComponent<MeshRenderer>().sharedMaterial = ground;
            for (int i = -6; i <= 6; i++)
            {
                GameObject pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pillar.transform.SetParent(backdrop, false);
                pillar.transform.position = room.center + right * (i * size * 0.5f) + forward * (size * 1.2f) +
                    Vector3.up * (room.min.y - room.center.y + size * 0.4f);
                pillar.transform.localScale = new Vector3(size * 0.06f, size * 0.4f, size * 0.06f);
                pillar.GetComponent<MeshRenderer>().sharedMaterial = pillarMaterial;
            }

            var cameraObject = new GameObject("Doc Outside Camera");
            cameraObject.transform.SetParent(backdrop, false);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 55f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = size * 40f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.16f, 0.2f, 0.28f);
            Vector3 eye = room.center + right * (size * 0.6f) - forward * (size * 1.7f) + Vector3.up * (size * 0.35f);
            camera.transform.position = eye;
            camera.transform.rotation = Quaternion.LookRotation(room.center + right * (size * 0.6f) - eye);
            return camera;
        }

        // ---- 3. Lightmap の部屋を動かす前と後 ----

        private const string RadialLightingCameraName = "Lighting Verification Camera";
        private const string StandardLightingCameraName = "Standard Lighting Verification Camera";

        /// <summary>
        /// Lightmap の部屋の表示の Root を、動かす前・平行移動・回転で撮り比べます。
        /// Legacy は標準の Camera、Scene BRG は Radial に切り替えた Scene と RadialCamera で撮ります。
        /// BRG は、BRG が動いていること（IsActive）と、BRG が受け持った Renderer の数を記録します。
        /// </summary>
        private static void CaptureLightmapMovedRoot(string output, StringBuilder summary)
        {
            Directory.CreateDirectory(output);
            PrepareProbePipeline(ProductPipelinePath);
            foreach (RadialSceneBatchBackendMode mode in new[] { RadialSceneBatchBackendMode.Legacy, RadialSceneBatchBackendMode.BatchRendererGroup })
            {
                bool brg = mode == RadialSceneBatchBackendMode.BatchRendererGroup;
                RadialSceneBatchRendererService.SetMode(mode);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                Scene scene = EditorSceneManager.OpenScene(LightmapScenePath, OpenSceneMode.Single);
                bool switchedToRadial = false;
                RadialComparisonScope comparisonScope = null;
                Transform root = null;
                Vector3 position = default;
                Quaternion rotation = Quaternion.identity;
                try
                {
                    root = scene.GetRootGameObjects()
                        .SelectMany(item => item.GetComponentsInChildren<Transform>(true))
                        .FirstOrDefault(item => item.name == FiniteBakeSpaceName);
                    if (root == null)
                        throw new InvalidOperationException("The Lightmap Scene has no " + FiniteBakeSpaceName + ".");
                    position = root.position;
                    rotation = root.rotation;
                    MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
                    int lightmapped = renderers.Count(item => item.lightmapIndex >= 0);
                    summary.AppendLine($"lightmap.{mode}.lightmaps={LightmapSettings.lightmaps.Length}; " +
                        $"lightmappedRenderers={lightmapped}; mode={LightmapSettings.lightmapsMode}");
                    if (LightmapSettings.lightmaps.Length == 0 || lightmapped == 0)
                        throw new InvalidOperationException("The Lightmap Scene has no loaded lightmaps.");

                    Camera camera = root.GetComponentsInChildren<Camera>(true)
                        .FirstOrDefault(item => item.name == (brg ? RadialLightingCameraName : StandardLightingCameraName));
                    if (camera == null)
                        throw new InvalidOperationException("The Lightmap Scene camera was not found.");
                    if (brg)
                    {
                        // 比較 Scene の Radial の列は、比較スコープの間だけ Radial 版の Material に差し替える
                        // （元の .mat は書き換えず、Scene も保存しない）。
                        comparisonScope = RadialComparisonScope.Apply(scene);
                        switchedToRadial = true;
                        summary.AppendLine($"lightmap.brg.radialColumnRenderers={comparisonScope.ReplacedRendererCount}");
                        string preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                            .PrepareLoadedSceneSidecarsForAutomation();
                        camera.enabled = true;
                        RadialSceneBatchRendererService.RequestRebuild();
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                        if (!RadialSceneBatchRendererService.IsActive)
                            throw new InvalidOperationException("Scene BRG is not active: " + preparation + "; " +
                                RadialSceneBatchRendererService.LastFailureReason);
                    }

                    void Pose(Vector3 p, Quaternion r)
                    {
                        root.SetPositionAndRotation(p, r);
                        if (brg)
                            RadialSceneBatchRendererService.RequestRebuild();
                        RadialSceneBatchRendererService.ProcessPendingChanges();
                    }

                    string name = brg ? "brg" : "legacy";
                    Pose(position, rotation);
                    int owned = renderers.Count(item => item.forceRenderingOff);
                    summary.AppendLine($"lightmap.{name}.camera={camera.name}; active={RadialSceneBatchRendererService.IsActive}; " +
                        $"renderersOwnedByBrg={owned}/{renderers.Length}");
                    if (brg && owned == 0)
                        throw new InvalidOperationException("Scene BRG did not take over any renderer.");
                    Texture2D before = RenderDocStill(camera, Path.Combine(output, name + "-origin.png"));
                    Pose(position + new Vector3(74f, 364f, -2419f), rotation);
                    Texture2D moved = RenderDocStill(camera, Path.Combine(output, name + "-moved.png"));
                    Pose(position, rotation * Quaternion.Euler(0f, 90f, 0f));
                    Texture2D rotated = RenderDocStill(camera, Path.Combine(output, name + "-rotated.png"));
                    summary.AppendLine($"lightmap.{name}.moved={DescribeDifference(before, moved)}");
                    summary.AppendLine($"lightmap.{name}.rotated={DescribeDifference(before, rotated)}");
                    UnityEngine.Object.DestroyImmediate(before);
                    UnityEngine.Object.DestroyImmediate(moved);
                    UnityEngine.Object.DestroyImmediate(rotated);
                }
                finally
                {
                    if (root != null)
                        root.SetPositionAndRotation(position, rotation);
                    if (switchedToRadial)
                        comparisonScope?.Dispose();
                }
            }
        }

        // ---- 共通 ----

        private static Texture2D RenderDocStill(Camera camera, string path)
        {
            var target = RenderTexture.GetTemporary(DocVideoWidth, DocVideoHeight, 24,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var frame = new Texture2D(DocVideoWidth, DocVideoHeight, TextureFormat.RGBA32, false);
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                camera.Render();
                RenderTexture.active = target;
                frame.ReadPixels(new Rect(0, 0, DocVideoWidth, DocVideoHeight), 0, 0);
                frame.Apply(false);
                File.WriteAllBytes(path, frame.EncodeToPNG());
                return frame;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        /// <summary>2 枚の画像の差。平均と最大（0〜255）と、差が 8 を超える画素の割合。</summary>
        private static string DescribeDifference(Texture2D a, Texture2D b)
        {
            Color32[] pa = a.GetPixels32();
            Color32[] pb = b.GetPixels32();
            double sum = 0.0;
            int max = 0;
            int changed = 0;
            for (int i = 0; i < pa.Length; i++)
            {
                int d = Math.Max(Math.Abs(pa[i].r - pb[i].r), Math.Max(Math.Abs(pa[i].g - pb[i].g), Math.Abs(pa[i].b - pb[i].b)));
                sum += d;
                max = Math.Max(max, d);
                if (d > 8)
                    changed++;
            }
            return $"mean={sum / pa.Length:F3}; max={max}; changedOver8={(double)changed / pa.Length:P2}";
        }

        /// <summary>
        /// フレームごとに <paramref name="setFrame"/> で状態を変えてカメラを描き、mp4 と最初・最後のコマを書きます。
        /// <paramref name="probe"/> があれば、その物が写る画素の明るさ、なければ画面中央の明るさを記録します。
        /// </summary>
        private static void EncodeDocClip(string stem, Camera camera, int frames, Action<int> setFrame,
            List<float> luminance, Renderer probe = null)
        {
            var attributes = new VideoTrackAttributes
            {
                frameRate = new MediaRational(DocVideoFrameRate),
                width = DocVideoWidth,
                height = DocVideoHeight,
                includeAlpha = false,
                bitRateMode = VideoBitrateMode.Medium
            };
            var target = RenderTexture.GetTemporary(DocVideoWidth, DocVideoHeight, 24,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var frame = new Texture2D(DocVideoWidth, DocVideoHeight, TextureFormat.RGBA32, false);
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                using var encoder = new MediaEncoder(stem + ".mp4", attributes);
                for (int index = 0; index < frames; index++)
                {
                    setFrame(index);
                    camera.Render();
                    RenderTexture.active = target;
                    frame.ReadPixels(new Rect(0, 0, DocVideoWidth, DocVideoHeight), 0, 0);
                    frame.Apply(false);
                    encoder.AddFrame(frame);
                    luminance.Add(probe != null ? MeasureRendererLuminance(frame, camera, probe) : MeasureCenterLuminance(frame));
                    if (index == 0)
                        File.WriteAllBytes(stem + "-first.png", frame.EncodeToPNG());
                    if (index == frames - 1)
                        File.WriteAllBytes(stem + "-last.png", frame.EncodeToPNG());
                }
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(frame);
            }
        }

        /// <summary>物の中心が写る位置のまわり 9×9 画素の明るさの平均です。</summary>
        private static float MeasureRendererLuminance(Texture2D frame, Camera camera, Renderer probe)
        {
            Vector3 viewport = camera.WorldToViewportPoint(probe.bounds.center);
            int cx = Mathf.Clamp(Mathf.RoundToInt(viewport.x * frame.width), 4, frame.width - 5);
            int cy = Mathf.Clamp(Mathf.RoundToInt(viewport.y * frame.height), 4, frame.height - 5);
            double sum = 0.0;
            for (int y = cy - 4; y <= cy + 4; y++)
            for (int x = cx - 4; x <= cx + 4; x++)
            {
                Color c = frame.GetPixel(x, y);
                sum += 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
            }
            return (float)(sum / 81.0);
        }
    }
}
