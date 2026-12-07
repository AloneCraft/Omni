using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 「URP の Forward では BatchRendererGroup（DOTS instancing）の物体に追加ライトが当たらない」という制限が、
    /// Omni に固有ではなく標準の URP でも同じかを、実画像で確かめる検証 Scene の生成と撮影・採点です。
    /// Scene には左右2本の同じ模型（床・球・影を落とす箱）を置きます。
    /// A は通常の MeshRenderer、B は Omni を通さない素の BatchRendererGroup（<see cref="PlainBrgLightingFixture"/>）で描きます。
    /// 同じ光源の下で、Forward と Forward+ の2台のCameraから撮り、光源ごとの寄与と影の有無を A と B で比べます。
    /// </summary>
    public static class ForwardLightingPathsVerification
    {
        public const string SceneRelativePath = LightingVerificationPaths.RootRelative + "/ForwardLightingPaths.unity";
        public const string ForwardCameraName = "Forward Camera";
        public const string ForwardPlusCameraName = "Forward+ Camera";
        public const string LaneAName = "Lane A - Standard Renderers";
        public const string LaneBName = "Lane B - Plain BRG";
        public const string LightsRootName = "Lights";
        public const int CaptureWidth = 960;
        public const int CaptureHeight = 540;

        private const float LaneOffset = 3.2f;
        // 判定の目安。基準（A）の寄与がこれより小さければ判定できない。
        private const float MinimumReferenceContribution = 0.002f;
        private const float BackgroundMargin = 0.004f;

        public static string ScenePath => OmniProductPaths.Combine(SceneRelativePath);

        private static string MaterialRoot => OmniProductPaths.Combine("Verification/Generated/Lighting/Materials");

        // ── 結果 ────────────────────────────────────────────────────────

        [Serializable]
        public sealed class Sample
        {
            public string mode;
            public string lights;
            public bool shadowCasters;
            public float laneAMeanLuminance;
            public float laneBMeanLuminance;
            public float laneACoverage;
            public float laneBCoverage;
            /// <summary>影を落とす物体を消したときより暗くなっている画素の割合（影の有無）。shadowCasters が false の撮影だけが持つ。</summary>
            public float laneAShadowedFraction;
            public float laneBShadowedFraction;
            /// <summary>この撮影の間に素の BRG が Camera の視点で呼ばれた回数（0なら描かれていない）。</summary>
            public int brgCameraCulls;
            /// <summary>この撮影の間に素の BRG が影（Light の視点）で呼ばれた回数。</summary>
            public int brgLightCulls;
        }

        [Serializable]
        public sealed class Judgement
        {
            public string mode;
            public string light;
            /// <summary>"contribution"（光源の寄与）か "shadow"（影の暗さ）。</summary>
            public string kind;
            public float laneA;
            public float laneB;
            public float ratio;
            public string verdict;
        }

        [Serializable]
        public sealed class Result
        {
            public string runId;
            public bool valid;
            public string[] summary;
            public Sample[] samples;
            public Judgement[] judgements;
        }

        private enum LightSet
        {
            None,
            Main,
            Point,
            Spot,
            All
        }

        // ── Scene の生成 ────────────────────────────────────────────────

        /// <summary>検証 Scene を決定的に作り直します（GUID は保ちます）。</summary>
        public static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Exit Play Mode before building ForwardLightingPaths.");
            }

            Scene active = SceneManager.GetActiveScene();
            if (active.IsValid() && active.isDirty)
            {
                throw new InvalidOperationException("Refusing to replace a dirty active Scene: " + active.path);
            }

            EnsureFolder(Path.GetDirectoryName(ScenePath)?.Replace('\\', '/'));
            EnsureFolder(MaterialRoot);
            Material surface = CreateMaterial(MaterialRoot + "/ForwardPathsSurface.mat", new Color(0.72f, 0.72f, 0.72f));

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                // 環境光と反射を弱めて、追加ライトとメインライトの寄与がはっきり見えるようにする。
                RenderSettings.skybox = null;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.02f, 0.02f, 0.025f);
                RenderSettings.reflectionIntensity = 0f;

                Transform laneA = CreateLaneA(surface);
                Transform laneB = CreateLaneB(surface);
                CreateLights();
                CreateCameras(laneA, laneB);
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                {
                    throw new IOException("Could not save the Forward lighting paths scene: " + ScenePath);
                }

                AssetDatabase.SaveAssetIfDirty(surface);
                AssetDatabase.Refresh();
            }
            finally
            {
                if (previousSetup.Length > 0)
                {
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                }
            }

            return "Built " + ScenePath;
        }

        private struct Shape
        {
            public PrimitiveType Type;
            public string Name;
            public Vector3 Position;
            public Vector3 Scale;
            public bool CastShadows;
        }

        private static readonly Shape[] Shapes =
        {
            new Shape { Type = PrimitiveType.Cube, Name = "Floor", Position = new Vector3(0f, -0.1f, 0f), Scale = new Vector3(5f, 0.2f, 6f), CastShadows = false },
            new Shape { Type = PrimitiveType.Sphere, Name = "Sphere", Position = new Vector3(-1.1f, 0.8f, 0f), Scale = Vector3.one * 1.6f, CastShadows = true },
            new Shape { Type = PrimitiveType.Cube, Name = "Caster", Position = new Vector3(1.0f, 1.0f, 0.6f), Scale = new Vector3(1f, 2f, 1f), CastShadows = true },
        };

        private static Transform CreateLaneA(Material surface)
        {
            var lane = new GameObject(LaneAName);
            lane.transform.position = new Vector3(-LaneOffset, 0f, 0f);
            foreach (Shape shape in Shapes)
            {
                GameObject go = GameObject.CreatePrimitive(shape.Type);
                go.name = shape.Name;
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.transform.SetParent(lane.transform, false);
                go.transform.localPosition = shape.Position;
                go.transform.localScale = shape.Scale;
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = surface;
                renderer.shadowCastingMode = shape.CastShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                renderer.receiveShadows = true;
            }

            return lane.transform;
        }

        private static Transform CreateLaneB(Material surface)
        {
            var lane = new GameObject(LaneBName);
            lane.transform.position = new Vector3(LaneOffset, 0f, 0f);
            var items = new PlainBrgLightingFixture.Item[Shapes.Length];
            for (int i = 0; i < Shapes.Length; i++)
            {
                Shape shape = Shapes[i];
                // Renderer を持たない空の Object。位置・大きさだけを BRG へ渡す。
                var anchor = new GameObject(shape.Name + " (BRG anchor)");
                anchor.transform.SetParent(lane.transform, false);
                anchor.transform.localPosition = shape.Position;
                anchor.transform.localScale = shape.Scale;
                items[i] = new PlainBrgLightingFixture.Item
                {
                    mesh = BuiltinPrimitiveMesh(shape.Type),
                    material = surface,
                    anchor = anchor.transform,
                    castShadows = shape.CastShadows,
                    receiveShadows = true
                };
            }

            lane.AddComponent<PlainBrgLightingFixture>().SetItems(items);
            return lane.transform;
        }

        // GameObject.CreatePrimitive が使う Mesh と同じもの（Resources.GetBuiltinResource の "Sphere.fbx" は大きさが違う）。
        private static Mesh BuiltinPrimitiveMesh(PrimitiveType type)
        {
            GameObject temporary = GameObject.CreatePrimitive(type);
            Mesh mesh = temporary.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(temporary);
            return mesh;
        }

        private static void CreateLights()
        {
            var root = new GameObject(LightsRootName);

            Light main = CreateLight(root.transform, "Main Light", LightType.Directional, 0.7f);
            main.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
            main.color = Color.white;

            Light point = CreateLight(root.transform, "Point Light", LightType.Point, 14f);
            point.transform.position = new Vector3(0f, 3.4f, -2.2f);
            point.range = 14f;

            foreach (int side in new[] { -1, 1 })
            {
                Light spot = CreateLight(root.transform, side < 0 ? "Spot Light A" : "Spot Light B", LightType.Spot, 30f);
                spot.transform.position = new Vector3(side * LaneOffset, 4.5f, -2.5f);
                spot.transform.LookAt(new Vector3(side * LaneOffset, 0f, 0.3f));
                spot.range = 14f;
                spot.spotAngle = 55f;
                spot.innerSpotAngle = 30f;
            }
        }

        private static Light CreateLight(Transform parent, string name, LightType type, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Light light = go.AddComponent<Light>();
            light.type = type;
            light.intensity = intensity;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 1f;
            light.lightmapBakeType = LightmapBakeType.Realtime;
            return light;
        }

        private static void CreateCameras(Transform laneA, Transform laneB)
        {
            var root = new GameObject("Cameras");
            // 上段が Forward、下段が Forward+（Game View で見比べる。撮影では全面で撮る）。
            Camera forward = CreateCamera(root.transform, ForwardCameraName, new Rect(0f, 0.5f, 1f, 0.5f), false);
            Camera forwardPlus = CreateCamera(root.transform, ForwardPlusCameraName, new Rect(0f, 0f, 1f, 0.5f), true);

            var controllerObject = new GameObject("Forward Lighting Paths Controller");
            controllerObject.AddComponent<ForwardLightingPathsController>().Configure(forward, forwardPlus);

            RenderingRegressionSceneBuilder.InstallVerificationPipeline(forwardPlus);
            OmniVerificationSceneControls controls = OmniVerificationSceneControlsEditorUtility.Install(forwardPlus);
            controls.ConfigureLabels(
                "Forward（上）と Forward+（下）で、同じ光源の下の A（通常の Renderer）と B（素の BatchRendererGroup）を比べます。" +
                "B は Omni を通さない標準の URP/Lit です。Forward では B に追加ライトが当たらないのが、標準の URP でも同じかを確かめます。" +
                "「撮影して採点」の結果は Logs/OmniForwardLightingPaths に保存されます。",
                new[]
                {
                    new OmniVerificationSceneControls.ColumnLabel("A: 通常の Renderer", "A: Regular Renderer", laneA,
                        "Forward・Forward+ とも追加ライトが当たる", "Additional lights reach it in both Forward and Forward+"),
                    new OmniVerificationSceneControls.ColumnLabel("B: 素の BRG", "B: Plain BRG", laneB,
                        "Forward では追加ライトが当たらないか(標準の URP と同じか)", "Whether additional lights are missing in Forward (same as standard URP)"),
                });
        }

        private static Camera CreateCamera(Transform parent, string name, Rect rect, bool operatorCamera)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(0f, 5.2f, -12.5f);
            go.transform.LookAt(new Vector3(0f, 0.7f, 0f));
            if (operatorCamera)
            {
                go.tag = "MainCamera";
            }

            Camera camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.02f, 0.02f, 0.03f);
            camera.fieldOfView = 38f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            camera.allowHDR = true;
            camera.rect = rect;
            camera.depth = operatorCamera ? 1f : 0f;
            UniversalAdditionalCameraData data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = false;
            return camera;
        }

        private static Material CreateMaterial(string path, Color baseColor)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                throw new InvalidOperationException("URP Lit shader is missing.");
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = shader;
            material.SetColor("_BaseColor", baseColor);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", 0.25f);
            material.SetFloat("_EnvironmentReflections", 0f);
            material.DisableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.black);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // ── 撮影と採点 ──────────────────────────────────────────────────

        [OmniVerificationSceneAction(SceneRelativePath, "撮影して採点", Order = 0,
            Tooltip = "Forward と Forward+ で、光源ごとの寄与と影の有無を A（通常）と B（素の BRG）で比べます（Logs/OmniForwardLightingPaths）。")]
        private static string CaptureAction(string scenePath)
        {
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return "Scene が開かれていません。";
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return "Play Mode を終えてから実行してください。";
            }

            OmniVerificationEditorRoutine.Start(
                CaptureRoutine(scene, NewRunId(), result => Debug.Log(
                    "[ForwardLightingPaths] " + result.runId + (result.valid ? "" : "（無効）") + "\n" +
                    string.Join("\n", result.summary))));
            return "撮影を始めました（結果は Console と Logs/OmniForwardLightingPaths）。Unity を前面にしたままお待ちください。";
        }

        /// <summary>Scene を撮影して採点します。完了時に <paramref name="done"/> へ結果を渡します。</summary>
        public static IEnumerator CaptureRoutine(Scene scene, string runId, Action<Result> done)
        {
            ForwardLightingPathsController controller = FindOne<ForwardLightingPathsController>(scene);
            PlainBrgLightingFixture fixture = FindOne<PlainBrgLightingFixture>(scene);
            if (controller == null || fixture == null)
            {
                throw new InvalidOperationException("ForwardLightingPaths の部品（Controller／BRG Fixture）が Scene にありません。");
            }

            Camera forwardCamera = controller.ForwardCamera;
            Camera forwardPlusCamera = controller.ForwardPlusCamera;
            Light[] allLights = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Light>(true)).ToArray();
            Renderer[] laneARenderers = scene.GetRootGameObjects()
                .Where(root => root.name == LaneAName)
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
            ShadowCastingMode[] originalCasting = laneARenderers.Select(r => r.shadowCastingMode).ToArray();
            bool[] originalLightEnabled = allLights.Select(l => l.enabled).ToArray();
            int forwardRenderer = ReadRendererIndex(forwardCamera);
            int forwardPlusRenderer = ReadRendererIndex(forwardPlusCamera);

            UniversalRenderPipelineAsset pipeline = RenderingRegressionSceneBuilder.LoadVerificationPipeline();
            if (pipeline == null)
            {
                throw new InvalidOperationException("検証用の URP 資産がありません。");
            }

            string directory = Path.Combine("Logs", "OmniForwardLightingPaths", runId);
            Directory.CreateDirectory(directory);
            var samples = new List<Sample>();
            var casterPixels = new Dictionary<string, Color[]>();
            var rt = new RenderTexture(CaptureWidth, CaptureHeight, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGBAHalf, false, true);
            bool pipelineEntered = false;
            try
            {
                using (OmniVerificationEditorRoutine.SynchronousShaderCompilation())
                {
                    OmniVerificationPipelineScope.Enter(pipeline);
                    pipelineEntered = true;
                    yield return OmniVerificationEditorRoutine.Frames(6);

                    var cameras = new[]
                    {
                        (camera: forwardCamera, mode: RenderingRegressionRenderingMode.Forward, label: "Forward"),
                        (camera: forwardPlusCamera, mode: RenderingRegressionRenderingMode.ForwardPlus, label: "ForwardPlus"),
                    };
                    foreach (bool casters in new[] { true, false })
                    {
                        SetShadowCasters(casters, laneARenderers, originalCasting, fixture);
                        yield return OmniVerificationEditorRoutine.Frames(3);
                        foreach (var entry in cameras)
                        {
                            if (!RenderingRegressionRendererModeSelector.TrySelect(entry.camera, entry.mode, out string reason))
                            {
                                throw new InvalidOperationException(entry.label + " の Renderer を割り当てられません: " + reason);
                            }

                            yield return OmniVerificationEditorRoutine.Frames(2);
                            LightSet[] sets = casters
                                ? new[] { LightSet.None, LightSet.Main, LightSet.Point, LightSet.Spot, LightSet.All }
                                : new[] { LightSet.Main, LightSet.Point, LightSet.Spot };
                            foreach (LightSet set in sets)
                            {
                                ApplyLightSet(allLights, set);
                                yield return OmniVerificationEditorRoutine.Frames(2);
                                // 光源や Renderer を切り替えた直後の1枚は、前の状態の光源のまま描かれることがある
                                // （Forward の最初の2枚が暗かった）。捨て撮りを1回挟んでから測る。
                                RenderCamera(entry.camera, rt, readback);
                                RenderCamera(entry.camera, rt, readback);
                                fixture.ResetCounters();
                                Color[] pixels = RenderCamera(entry.camera, rt, readback);
                                Sample sample = Measure(pixels, entry.camera.backgroundColor.linear);
                                sample.mode = entry.label;
                                sample.lights = set.ToString();
                                sample.shadowCasters = casters;
                                sample.brgCameraCulls = fixture.CameraCullCount;
                                sample.brgLightCulls = fixture.LightCullCount;
                                if (casters)
                                {
                                    casterPixels[entry.label + "|" + set] = pixels;
                                }
                                else if (casterPixels.TryGetValue(entry.label + "|" + set, out Color[] withCasters))
                                {
                                    // 影を落とす物体を消した画像（pixels）に対して、物体があるときの画像のほうが暗い画素＝影。
                                    sample.laneAShadowedFraction = ShadowedFraction(
                                        withCasters, pixels, 8, CaptureWidth / 2 - 8);
                                    sample.laneBShadowedFraction = ShadowedFraction(
                                        withCasters, pixels, CaptureWidth / 2 + 8, CaptureWidth - 8);
                                }

                                samples.Add(sample);
                                File.WriteAllBytes(
                                    Path.Combine(directory, entry.label + "_" + (casters ? "casters" : "nocasters") + "_" + set + ".png"),
                                    EncodePng(pixels, CaptureWidth, CaptureHeight));
                            }
                        }
                    }
                }
            }
            finally
            {
                SetShadowCasters(true, laneARenderers, originalCasting, fixture);
                for (int i = 0; i < allLights.Length; i++)
                {
                    if (allLights[i] != null)
                    {
                        allLights[i].enabled = originalLightEnabled[i];
                    }
                }

                RestoreRenderer(forwardCamera, forwardRenderer);
                RestoreRenderer(forwardPlusCamera, forwardPlusRenderer);
                if (pipelineEntered)
                {
                    OmniVerificationPipelineScope.Exit();
                }

                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(readback);
            }

            Result result = Judge(runId, samples);
            File.WriteAllText(Path.Combine(directory, "result.json"), JsonUtility.ToJson(result, true));
            done?.Invoke(result);
        }

        private static void SetShadowCasters(
            bool enabled, Renderer[] laneA, ShadowCastingMode[] original, PlainBrgLightingFixture fixture)
        {
            for (int i = 0; i < laneA.Length; i++)
            {
                if (laneA[i] != null)
                {
                    laneA[i].shadowCastingMode = enabled ? original[i] : ShadowCastingMode.Off;
                }
            }

            fixture.ShadowCastersEnabled = enabled;
        }

        private static void ApplyLightSet(Light[] lights, LightSet set)
        {
            foreach (Light light in lights)
            {
                bool on = set switch
                {
                    LightSet.None => false,
                    LightSet.All => true,
                    LightSet.Main => light.type == LightType.Directional,
                    LightSet.Point => light.type == LightType.Point,
                    LightSet.Spot => light.type == LightType.Spot,
                    _ => false
                };
                light.enabled = on;
            }
        }

        private static int ReadRendererIndex(Camera camera)
        {
            // SetRenderer(-1) が「資産の既定」を表す。保存された値を読む API は無いので、撮影後は既定へ戻す。
            return -1;
        }

        private static void RestoreRenderer(Camera camera, int index)
        {
            if (camera != null)
            {
                camera.GetUniversalAdditionalCameraData().SetRenderer(index);
            }
        }

        private static Color[] RenderCamera(Camera camera, RenderTexture target, Texture2D readback)
        {
            Rect rect = camera.rect;
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                camera.rect = new Rect(0f, 0f, 1f, 1f);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0f, 0f, target.width, target.height), 0, 0);
                readback.Apply(false, false);
                return readback.GetPixels();
            }
            finally
            {
                camera.targetTexture = previousTarget;
                camera.rect = rect;
                RenderTexture.active = previousActive;
            }
        }

        private static Sample Measure(Color[] pixels, Color linearBackground)
        {
            const int margin = 8;
            float background = Luminance(linearBackground);
            var sample = new Sample();
            MeasureColumns(pixels, margin, CaptureWidth / 2 - margin, background, out sample.laneAMeanLuminance, out sample.laneACoverage);
            MeasureColumns(pixels, CaptureWidth / 2 + margin, CaptureWidth - margin, background, out sample.laneBMeanLuminance, out sample.laneBCoverage);
            return sample;
        }

        private static void MeasureColumns(
            Color[] pixels, int from, int to, float background, out float mean, out float coverage)
        {
            double sum = 0;
            long lit = 0;
            long count = 0;
            for (int y = 0; y < CaptureHeight; y++)
            {
                int row = y * CaptureWidth;
                for (int x = from; x < to; x++)
                {
                    float l = Luminance(pixels[row + x]);
                    sum += l;
                    if (l > background + BackgroundMargin)
                    {
                        lit++;
                    }

                    count++;
                }
            }

            mean = count == 0 ? 0f : (float)(sum / count);
            coverage = count == 0 ? 0f : (float)lit / count;
        }

        /// <summary>影を落とす物体が無いときの画像で明るく、あるときの画像で明確に暗い画素の割合。</summary>
        private static float ShadowedFraction(Color[] withCasters, Color[] withoutCasters, int from, int to)
        {
            long shadowed = 0;
            long count = 0;
            for (int y = 0; y < CaptureHeight; y++)
            {
                int row = y * CaptureWidth;
                for (int x = from; x < to; x++)
                {
                    float without = Luminance(withoutCasters[row + x]);
                    float with = Luminance(withCasters[row + x]);
                    if (without > 0.02f && with < without * 0.8f)
                    {
                        shadowed++;
                    }

                    count++;
                }
            }

            return count == 0 ? 0f : (float)shadowed / count;
        }

        private static float Luminance(Color linear)
        {
            return 0.2126f * linear.r + 0.7152f * linear.g + 0.0722f * linear.b;
        }

        private static byte[] EncodePng(Color[] pixels, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                var colors = new Color32[pixels.Length];
                for (int i = 0; i < pixels.Length; i++)
                {
                    colors[i] = new Color32(To8(pixels[i].r), To8(pixels[i].g), To8(pixels[i].b), 255);
                }

                texture.SetPixels32(colors);
                texture.Apply(false, false);
                return texture.EncodeToPNG();
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        private static byte To8(float linear)
        {
            return (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(linear)) * 255f), 0, 255);
        }

        // ── 判定 ────────────────────────────────────────────────────────

        private static Sample Find(List<Sample> samples, string mode, LightSet set, bool casters)
        {
            return samples.FirstOrDefault(s =>
                s.mode == mode && s.lights == set.ToString() && s.shadowCasters == casters);
        }

        public static Result Judge(string runId, List<Sample> samples)
        {
            var judgements = new List<Judgement>();
            var summary = new List<string>();
            bool valid = true;
            foreach (string mode in new[] { "Forward", "ForwardPlus" })
            {
                Sample none = Find(samples, mode, LightSet.None, true);
                Sample all = Find(samples, mode, LightSet.All, true);
                if (none == null || all == null)
                {
                    valid = false;
                    continue;
                }

                // B が本当に描かれたことの確認（背景だけの画像を合格の証拠にしない）。
                bool bDrawn = all.brgCameraCulls > 0 && all.laneBCoverage > 0.005f;
                bool aDrawn = all.laneACoverage > 0.005f;
                summary.Add($"[{mode}] A の描画画素 {all.laneACoverage:P1}、B の描画画素 {all.laneBCoverage:P1}、" +
                    $"B の BRG 呼び出し（Camera {all.brgCameraCulls}回／影 {all.brgLightCulls}回）。");
                if (!bDrawn || !aDrawn)
                {
                    valid = false;
                    summary.Add($"[{mode}] A または B が描かれていないため、この結果は無効です。");
                    continue;
                }

                foreach (LightSet set in new[] { LightSet.Main, LightSet.Point, LightSet.Spot })
                {
                    Sample on = Find(samples, mode, set, true);
                    Sample off = Find(samples, mode, set, false);
                    if (on == null)
                    {
                        valid = false;
                        continue;
                    }

                    Judgement contribution = MakeJudgement(
                        mode, set.ToString(), "contribution",
                        on.laneAMeanLuminance - none.laneAMeanLuminance,
                        on.laneBMeanLuminance - none.laneBMeanLuminance);
                    judgements.Add(contribution);
                    summary.Add($"[{mode}] {set} の寄与: A={contribution.laneA:F4}、B={contribution.laneB:F4}、B/A={contribution.ratio:F2} → B に{contribution.verdict}");
                    if (off != null)
                    {
                        Judgement shadow = MakeJudgement(
                            mode, set.ToString(), "shadow",
                            off.laneAShadowedFraction,
                            off.laneBShadowedFraction,
                            0.002f);
                        judgements.Add(shadow);
                        string reasonNote = contribution.ratio <= 0.1f && contribution.laneA >= MinimumReferenceContribution
                            ? "（光が当たらないので影も出ない）"
                            : string.Empty;
                        summary.Add($"[{mode}] {set} の影の画素: A={shadow.laneA:P2}、B={shadow.laneB:P2}、B/A={shadow.ratio:F2} → B の影は{shadow.verdict}{reasonNote}");
                    }
                }
            }

            return new Result
            {
                runId = runId,
                valid = valid,
                summary = summary.ToArray(),
                samples = samples.ToArray(),
                judgements = judgements.ToArray()
            };
        }

        private static Judgement MakeJudgement(
            string mode, string light, string kind, float a, float b, float minimumReference = MinimumReferenceContribution)
        {
            var judgement = new Judgement { mode = mode, light = light, kind = kind, laneA = a, laneB = b };
            if (a < minimumReference)
            {
                judgement.ratio = 0f;
                judgement.verdict = "判定できません（基準 A の変化が小さい）";
                return judgement;
            }

            judgement.ratio = b / a;
            if (kind == "contribution")
            {
                judgement.verdict = judgement.ratio <= 0.1f ? "当たりません"
                    : judgement.ratio >= 0.8f ? "当たります"
                    : "一部だけ当たります";
            }
            else
            {
                judgement.verdict = judgement.ratio <= 0.1f ? "出ません"
                    : judgement.ratio >= 0.8f ? "出ます"
                    : "一部だけ出ます";
            }

            return judgement;
        }

        private static T FindOne<T>(Scene scene) where T : Component
        {
            return scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<T>(true))
                .FirstOrDefault();
        }

        private static string NewRunId()
        {
            return DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
