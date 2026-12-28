using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Shader Graph の一般の注入器で Radial 化する Graph を、1つずつ分離して確かめる Scene（<see cref="SceneFolder"/>）を作り、採点します。
    /// <para>
    /// 対象は URP に同梱され、Material に割り当てられる Shader Graph です（以前はカタログ専用の扱いで、Radial への切替が必ず失敗していた）。
    /// Scene は元の Material だけを保存します。Radial の撮影では、利用者の環境で生成した Radial 版（<c>Assets/Radial/User/...</c>）へ
    /// 一時的に差し替えます。
    /// </para>
    /// <para>
    /// 配置は VFX の Module（<see cref="VfxModuleVerificationSceneBuilder"/>）と同じです。原点からずらした Logical の枠の中に、
    /// 近い群（6 m 先）と遠い群（400 m 先、倍率 40）の球と板を置き、点光源と影を落とすディレクショナルで照らします。
    /// 採点: 近い群で、標準と Radial の画像が一致すること（写像は視線の向きを保つので、照明が物理位置で計算されていれば、違うのは深度だけ）。
    /// 遠い群は、Radial で描かれていることを確かめます。
    /// </para>
    /// </summary>
    public static class ShaderGraphModuleVerification
    {
        public const string SceneFolderRelative = "Fixtures/Shaders/Graphs";
        public static readonly string SceneFolder = OmniVerificationPaths.Combine(SceneFolderRelative);
        private static readonly string MaterialFolder = RenderingRegressionSceneBuilder.Generated + "/Materials";

        /// <summary>近い群の比較で、標準と Radial の撮影のそれぞれに要る前景の画素数です（背景だけの一致を合格にしない）。</summary>
        public const int NearMinimumForeground = 200;

        /// <summary>確かめる Shader Graph（URP 同梱で、Material に割り当てられるもの）。変換保証表の Graph の行と同じ一覧です。</summary>
        public static IReadOnlyList<string> Graphs => OmniStandardUrpSources.StandardGraphs;

        public static string ScenePath(string graphPath) => SceneFolder + "/" + Path.GetFileNameWithoutExtension(graphPath) + ".unity";

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する（配布のパッケージには出さない。DevelopmentDocs/Verification.md）。
#if OMNI_DEVELOPMENT
        private static void BuildMenu() => Debug.Log(Build());
#endif

        [OmniVerificationSceneAction(SceneFolderRelative + "/", "撮影して採点", Order = 0,
            Tooltip = "標準と Radial で撮影し、近い群が一致するかを採点します（結果は Logs/OmniShaderGraphModules）。")]
        private static string ScoreAction(string scenePath)
        {
            ShaderGraphModuleVerificationFixture fixture = FindFixture(SceneManager.GetSceneByPath(scenePath));
            if (fixture == null) return "この Scene に Shader Graph の Module の部品がありません。";
            OmniVerificationEditorRoutine.Start(ScoreRoutine(fixture, NewRunId(), result => Debug.Log(Summarize(result))));
            return "撮影と採点を始めました（結果は Console と Logs/OmniShaderGraphModules）。";
        }

        /// <summary>全ての Graph の Scene を作り直して保存します。開いていた Scene の構成は元へ戻します。</summary>
        public static string Build()
        {
            RequireCleanEditMode();
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previousSetup.Length > 0 && previousSetup.All(setup => !string.IsNullOrEmpty(setup.path));
            var built = new List<string>();
            try
            {
                EnsureFolder(SceneFolder);
                EnsureFolder(MaterialFolder);
                foreach (string graph in Graphs)
                {
                    Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(graph)
                        ?? throw new FileNotFoundException("Shader Graph が見つかりません。", graph);
                    BuildScene(graph, CreateSourceMaterial(graph, shader));
                    built.Add(Path.GetFileNameWithoutExtension(graph));
                }
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
            return "Built Shader Graph module verification: " + string.Join(", ", built);
        }

        /// <summary>全ての Graph の Scene を順に開いて採点し、終わったら一覧の要約を <paramref name="done"/> へ渡します。</summary>
        public static IEnumerator RunRoutine(Action<string> done) => RunRoutine(NewRunId(), null, done);

        /// <summary>
        /// <see cref="RunRoutine(Action{string})"/> と同じ採点を、呼び出し側の Run ID で行い、Module ごとの結果を
        /// <paramref name="results"/>（null なら捨てる）へ足します。Scene が無い Graph は結果に現れないので、
        /// 全ての Graph が揃ったかは呼び出し側が確かめます。
        /// </summary>
        public static IEnumerator RunRoutine(string runId, List<VfxModuleVerification.ModuleResult> results, Action<string> done)
        {
            if (string.IsNullOrEmpty(runId)) throw new ArgumentException("Run ID がありません。", nameof(runId));
            RequireCleanEditMode();
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previousSetup.Length > 0 && previousSetup.All(setup => !string.IsNullOrEmpty(setup.path));
            results ??= new List<VfxModuleVerification.ModuleResult>();
            try
            {
                foreach (string graph in Graphs)
                {
                    string path = ScenePath(graph);
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) continue;
                    ShaderGraphModuleVerificationFixture fixture = FindFixture(EditorSceneManager.OpenScene(path, OpenSceneMode.Single));
                    if (fixture != null) yield return ScoreRoutine(fixture, runId, results.Add);
                }
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
            var markdown = new StringBuilder("# Shader Graph module verification " + runId + "\n\n| Graph | 比較 | 前景 | 一致率 | 明るさの比 | 誤差 P95 | 結果 |\n|---|---|---|---|---|---|---|\n");
            foreach (VfxModuleVerification.ModuleResult result in results)
            foreach (VfxModuleVerification.Comparison comparison in result.comparisons)
            {
                markdown.Append($"| {result.module} | {comparison.name} | {comparison.referenceForeground}/{comparison.candidateForeground} | " +
                    $"{comparison.maskAgreement:0.000} | {comparison.meanLuminanceRatio:0.000} | {comparison.rgbErrorP95:0.000} | " +
                    (comparison.passed ? "合格" : "不合格: " + comparison.failureReason) + " |\n");
            }
            string directory = Path.Combine("Logs", "OmniShaderGraphModules", runId);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "summary.md"), markdown.ToString(), new UTF8Encoding(false));
            done?.Invoke($"Shader Graph module verification {runId}: passed={results.Count(result => result.passed)}/{results.Count} " +
                $"summary={Path.Combine(directory, "summary.md")}\n" + string.Join("\n", results.Select(Summarize)));
        }

        /// <summary>開いている Module を、標準と Radial で撮影して採点します。表示と材質は終わったら元へ戻します。</summary>
        public static IEnumerator ScoreRoutine(ShaderGraphModuleVerificationFixture fixture, string runId,
            Action<VfxModuleVerification.ModuleResult> done)
        {
            Camera camera = fixture.Camera ?? throw new InvalidOperationException("Module のカメラがありません。");
            RadialCamera radial = camera.GetComponent<RadialCamera>()
                ?? throw new InvalidOperationException("Module のカメラに RadialCamera がありません。");
            string name = Path.GetFileNameWithoutExtension(fixture.ShaderPath);
            string directory = Path.Combine("Logs", "OmniShaderGraphModules", runId, name);
            Directory.CreateDirectory(directory);
            var result = new VfxModuleVerification.ModuleResult { module = name, context = fixture.ShaderPath, kind = "ShaderGraph", runId = runId };
            Renderer[] all = fixture.Near.Concat(fixture.Far).Where(renderer => renderer != null).ToArray();
            Material[][] original = all.Select(renderer => renderer.sharedMaterials).ToArray();
            bool previousRadial = radial.enabled;
            Color[] standardNear = null, standardFar = null, radialNear = null, radialFar = null;
            string failure = null;
            try
            {
                radial.enabled = false;
                Notify(all);
                // 場面を開いて最初に描く1枚は、SRP Batcher が有効だと材質の見え方が壊れることがある（直後の撮り直しは正しい）。
                // 原因は直していないので、その1枚は撮って捨てる。撮影の画像は、調べられるように残す。
                yield return CaptureRoutine(fixture, camera, directory, "discarded-first", true, _ => { });
                yield return CaptureRoutine(fixture, camera, directory, "standard-near", true, pixels => standardNear = pixels);
                yield return CaptureRoutine(fixture, camera, directory, "standard-far", false, pixels => standardFar = pixels);
                radial.enabled = true;
                failure = TryUseRadialMaterials(all);
                Notify(all);
                if (failure == null)
                {
                    yield return CaptureRoutine(fixture, camera, directory, "radial-near", true, pixels => radialNear = pixels);
                    yield return CaptureRoutine(fixture, camera, directory, "radial-far", false, pixels => radialFar = pixels);
                }
            }
            finally
            {
                for (int i = 0; i < all.Length; i++) all[i].sharedMaterials = original[i];
                radial.enabled = previousRadial;
                Notify(all);
                fixture.Show(true, true);
            }
            if (failure != null)
            {
                result.comparisons.Add(new VfxModuleVerification.Comparison { name = "Radial 版の用意", failureReason = failure });
            }
            else
            {
                result.comparisons.Add(VfxModuleVerification.Compare("近い群: 標準 ↔ Radial", standardNear, radialNear,
                    minimumAgreement: 0.97f, maximumErrorP95: 0.05f, ratioTolerance: 0.05f, minimumForeground: NearMinimumForeground));
                // 遠い群（倍率 40・400 m 先）は、標準の描画が物理どおりの基準になる（写像は視線の向きを保つので、形と位置は同じ）。
                // 前景が少なすぎる撮影は、背景だけの一致を合格にしないため不合格になる。
                result.comparisons.Add(VfxModuleVerification.Compare("遠い群: 標準 ↔ Radial", standardFar, radialFar,
                    minimumAgreement: 0.9f, maximumErrorP95: 0.1f, ratioTolerance: 0.07f,
                    minimumForeground: VfxModuleVerification.MinimumForeground));
            }
            result.passed = result.comparisons.Count > 0 && result.comparisons.All(comparison => comparison.passed);
            File.WriteAllText(Path.Combine(directory, "result.json"), JsonUtility.ToJson(result, true), new UTF8Encoding(false));
            done?.Invoke(result);
        }

        private static IEnumerator CaptureRoutine(ShaderGraphModuleVerificationFixture fixture, Camera camera, string directory,
            string stem, bool near, Action<Color[]> done)
        {
            fixture.Show(near, !near);
            yield return OmniVerificationEditorRoutine.Frames(4);
            Renderer target = (near ? fixture.Near : fixture.Far).First(renderer => renderer != null);
            using LightingVerificationCaptureService.Capture capture = LightingVerificationCaptureService.CaptureHdr(
                camera, target, directory, stem, VfxModuleVerification.Width, VfxModuleVerification.Height,
                requireInputBuffers: false, captureRendererMask: false);
            done((Color[])capture.Pixels.Clone());
        }

        // 差し替えの後に、描画の対象の分類を次のカメラで作り直させます。
        private static void Notify(Renderer[] renderers)
        {
            foreach (Renderer renderer in renderers) RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(renderer);
            RadialGlobalRenderSystem.MarkDirty();
        }

        private static string TryUseRadialMaterials(Renderer[] renderers)
        {
            try
            {
                UseRadialMaterials(renderers);
                return null;
            }
            catch (Exception exception)
            {
                return exception.Message;
            }
        }

        // 一般の注入器で、利用者の環境に Radial 版を生成して差し替えます（生成物は追跡しない Assets/Radial/User の下）。
        private static void UseRadialMaterials(Renderer[] renderers)
        {
            var cache = new Dictionary<Material, Material>();
            foreach (Renderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material source = materials[i];
                    if (source == null) continue;
                    if (!cache.TryGetValue(source, out Material radial))
                    {
                        if (!RadialMaterialPreparationService.TryEnsure(source, false, out radial, out _, out string reason))
                            throw new InvalidOperationException("Radial 版を用意できません: " + source.name + ": " + reason);
                        cache[source] = radial;
                    }
                    materials[i] = radial;
                }
                renderer.sharedMaterials = materials;
            }
        }

        private static void BuildScene(string graph, Material material)
        {
            string path = ScenePath(graph);
            string previousGuid = AssetDatabase.AssetPathToGUID(path);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.12f, 0.12f, 0.14f, 1f);
            RenderSettings.reflectionIntensity = 0f;

            var root = new GameObject("Shader Graph Module " + Path.GetFileNameWithoutExtension(graph));
            root.AddComponent<LogicalTransform>();
            LogicalTransform frame = CreateLogical(root.transform, "Frame", VfxModuleVerificationSceneBuilder.FrameOffset, Quaternion.identity, Vector3.one);
            Camera camera = CreateCamera(frame.transform);

            var nearCenter = new Vector3(0f, VfxModuleVerificationSceneBuilder.NearHeight, VfxModuleVerificationSceneBuilder.NearDistance);
            var farCenter = new Vector3(0f, VfxModuleVerificationSceneBuilder.FarHeight, VfxModuleVerificationSceneBuilder.FarDistance);
            Renderer[] near = CreateGroup(frame.transform, "Near", material, nearCenter, 1f);
            Renderer[] far = CreateGroup(frame.transform, "Far", material, farCenter, VfxModuleVerificationSceneBuilder.FarScale);
            CreateLights(frame.transform, nearCenter, farCenter);

            var fixture = root.AddComponent<ShaderGraphModuleVerificationFixture>();
            fixture.Configure(graph, camera, near, far);
            OmniVerificationSceneControls controls = OmniVerificationSceneControlsEditorUtility.Install(camera);
            controls.ConfigureLabels(Path.GetFileName(graph) + ": URP 同梱の Shader Graph を一般の注入器で Radial 化したもの。" +
                "採点: 近い群で標準と Radial が一致すること（写像は視線の向きを保つので、照明が物理位置で計算されていれば画像は同じ）。遠い群は倍率 40 の 400 m 先。" +
                "Radial の Material は利用者の環境で生成されます（Scene は元の Material だけを保存）。",
                new[]
                {
                    new OmniVerificationSceneControls.ColumnLabel("近い群", "Near group", near[0].transform.parent,
                        "標準と Radial で同じ絵になるか", "Standard and Radial should look the same"),
                    new OmniVerificationSceneControls.ColumnLabel("遠い群", "Far group", far[0].transform.parent,
                        "倍率 40 の 400 m 先。形と照明が崩れないか", "400 m away at scale 40. Shape and lighting stay intact"),
                });
            if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException("Scene を保存できませんでした: " + path);
            if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(path) != previousGuid)
                throw new IOException("作り直しで Scene の GUID が変わりました: " + path);
        }

        private static Renderer[] CreateGroup(Transform frame, string name, Material material, Vector3 center, float scale)
        {
            LogicalTransform group = CreateLogical(frame, name, center, Quaternion.identity, Vector3.one * scale);
            return new[]
            {
                CreatePrimitive(group.transform, PrimitiveType.Sphere, "Sphere", material, new Vector3(-1.2f, 0f, 0f), Quaternion.identity, Vector3.one * 1.6f),
                CreatePrimitive(group.transform, PrimitiveType.Quad, "Quad", material, new Vector3(1.2f, 0f, 0f), Quaternion.identity, Vector3.one * 1.6f),
            };
        }

        private static Camera CreateCamera(Transform frame)
        {
            LogicalTransform logical = CreateLogical(frame, "Shader Graph Module Camera", VfxModuleVerificationSceneBuilder.CameraPosition, Quaternion.identity, Vector3.one);
            logical.gameObject.tag = "MainCamera";
            Camera camera = logical.gameObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = VfxModuleVerificationSceneBuilder.Background.gamma;
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 2000f;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = true;
            data.antialiasing = AntialiasingMode.None;
            RadialCamera radial = logical.gameObject.AddComponent<RadialCamera>();
            radial.SetIdentityViewScale();
            return camera;
        }

        private static void CreateLights(Transform frame, Vector3 nearCenter, Vector3 farCenter)
        {
            float scale = VfxModuleVerificationSceneBuilder.FarScale;
            Light near = CreateLight(frame, "Near Point Light", LightType.Point, nearCenter + new Vector3(0f, 1.8f, -1.6f), Quaternion.identity);
            near.range = 12f;
            near.intensity = 6f;
            Light far = CreateLight(frame, "Far Point Light", LightType.Point, farCenter + new Vector3(0f, 1.8f, -1.6f) * scale, Quaternion.identity);
            far.range = 12f * scale;
            far.intensity = 6f * scale * scale;
            Light sun = CreateLight(frame, "Directional Light", LightType.Directional, Vector3.zero, Quaternion.Euler(50f, -20f, 0f));
            sun.intensity = 0.6f;
            sun.shadows = LightShadows.Hard;
            RenderSettings.sun = sun;
        }

        private static Light CreateLight(Transform frame, string name, LightType type, Vector3 position, Quaternion rotation)
        {
            LogicalTransform logical = CreateLogical(frame, name, position, rotation, Vector3.one);
            Light light = logical.gameObject.AddComponent<Light>();
            light.type = type;
            light.color = new Color(1f, 0.9f, 0.8f);
            light.shadows = LightShadows.None;
            return light;
        }

        private static Renderer CreatePrimitive(Transform parent, PrimitiveType type, string name, Material material,
            Vector3 position, Quaternion rotation, Vector3 scale)
        {
            GameObject owner = GameObject.CreatePrimitive(type);
            owner.name = name;
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            owner.transform.SetParent(parent, false);
            LogicalTransform logical = owner.AddComponent<LogicalTransform>();
            logical.LocalPosition = FromFloat3(position);
            logical.LocalRotation = FromRotation(rotation);
            logical.LocalScale = FromFloat3(scale);
            logical.SyncUnityTransform();
            Renderer renderer = owner.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            // Scene BRG に引き継がせず、通常の Renderer のまま描きます（採点の撮影は Renderer を直接描く）。
            owner.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
            return renderer;
        }

        private static LogicalTransform CreateLogical(Transform parent, string name, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            LogicalTransform logical = owner.AddComponent<LogicalTransform>();
            logical.LocalPosition = FromFloat3(position);
            logical.LocalRotation = FromRotation(rotation);
            logical.LocalScale = FromFloat3(scale);
            logical.SyncUnityTransform();
            return logical;
        }

        private static L.Vector3 FromFloat3(Vector3 value)
        {
            if (!L.Vector3.TryFromFloat3(value, out L.Vector3 result)) throw new InvalidOperationException("Logical の値にできません: " + value);
            return result;
        }

        private static L.Quaternion FromRotation(Quaternion value)
        {
            if (!L.Quaternion.TryFromFloat4(value.x, value.y, value.z, value.w, out L.Quaternion result))
                throw new InvalidOperationException("Logical の回転にできません: " + value);
            return result;
        }

        // 元の Material（Scene はこれだけを保存します）。色の property があれば灰色にそろえます。
        private static Material CreateSourceMaterial(string graph, Shader shader)
        {
            string path = MaterialFolder + "/ShaderGraph_" + Path.GetFileNameWithoutExtension(graph) + ".mat";
            var generated = new Material(shader) { name = Path.GetFileNameWithoutExtension(path), enableInstancing = true };
            foreach (string property in new[] { "_BaseColor", "_Color", "_BASE_COLOR" })
            {
                if (generated.HasProperty(property)) generated.SetColor(property, new Color(0.8f, 0.8f, 0.8f, 1f));
            }
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        private static string Summarize(VfxModuleVerification.ModuleResult result) =>
            result.module + (result.passed ? ": 合格" : ": 不合格") + string.Concat(result.comparisons.Select(comparison =>
                " | " + comparison.name + (comparison.passed ? " 合格" : " 不合格（" + comparison.failureReason + "）")));

        private static ShaderGraphModuleVerificationFixture FindFixture(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            return scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ShaderGraphModuleVerificationFixture>(true)).FirstOrDefault();
        }

        private static void RequireCleanEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play Mode を終えてから実行してください。");
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path).ToArray();
            if (dirty.Length > 0) throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました: " + string.Join(", ", dirty));
        }

        private static string NewRunId() => DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);

        private static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
