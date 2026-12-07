using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Lighting;
using Omni.Verification.Reference;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using L = Omni.Logical;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>元の焼成済みシーンを加算ロードして、同じ2点の APV サンプリングを3列で確認します。</summary>
    internal static class ComparisonAxisApvFixture
    {
        internal const string EnvironmentScenePath = "Assets/Developer/Verification/Integration/Fixtures/Lighting/AdaptiveProbeVolumes.unity";
        internal const string DemoScenePath = OmniComparisonSceneLoader.DevelopmentExamplesDirectory + "/Axes_AdaptiveProbeVolumes.unity";
        internal const string Distance = "13";
        internal const string Diameter = "2.05";
        private const string SourceFolder = "Assets/Developer/Verification/Integration/Generated/Lighting";
        private const string Generated = SourceFolder + "/AxisTests";
        private const string PipelineName = "ComparisonAPV";
        private const string BakePath = SourceFolder + "/AdaptiveProbeVolumes Baking Set";
        private const string CpuDetailEnglish =
            "All columns use the same APV bake. The CPU independently computes sphere shading from the L1 coefficients.";
        private const string CpuDetailJapanese =
            "3列とも同じ焼成済みの APV を使います。CPU は L1 係数から球の陰影を計算します。";

        private static readonly string s_PipelinePath =
            Generated + $"/{PipelineName}URP_{(DepthFormat)DistanceComparisonPresentation.DepthFormat}.asset";

        internal static bool IsAvailable => AssetDatabase.LoadAssetAtPath<SceneAsset>(EnvironmentScenePath) != null;

        /// <summary>既存のベイク資産を参照する、3列専用の D24S8 URP を作ります。</summary>
        internal static void EnsureAssets()
        {
            if (!IsAvailable)
                throw new FileNotFoundException("元の APV ベイク済みシーンが見つかりません。", EnvironmentScenePath);

            D05.EnsureFolder(Generated);
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(s_PipelinePath);
            if (pipeline == null)
            {
                var original = RequireAsset<UniversalRenderPipelineAsset>(SourceFolder + "/PC_High_APV.asset");
                pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(Generated, PipelineName, RenderingMode.Forward);
                using var source = new SerializedObject(original);
                using var target = new SerializedObject(pipeline);
                target.FindProperty("m_LightProbeSystem").intValue = (int)LightProbeSystem.ProbeVolumes;
                // L1/L2 の選択を、元の比較で使ったベイクの読み方に揃えます。
                target.FindProperty("m_ProbeVolumeSHBands").intValue = source.FindProperty("m_ProbeVolumeSHBands").intValue;
                target.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(pipeline);
            }
            if (pipeline.lightProbeSystem != LightProbeSystem.ProbeVolumes)
                throw new InvalidOperationException("比較用 URP のライトプローブ方式が APV ではありません。");

        }

        /// <summary>基準シーンの温色側と寒色側に、同じ寸法の動的な受け球を両 GPU 列で置きます。</summary>
        internal static OmniComparisonSample Populate(Scene scene, ComparisonAxisCase testCase)
        {
            if (!scene.IsValid() || scene != SceneManager.GetActiveScene())
                throw new ArgumentException("アクティブな APV 比較シーンが必要です。", nameof(scene));
            if (testCase == null) throw new ArgumentNullException(nameof(testCase));
            L.Scalar distance = D05.ParseScalar(testCase.Distance);
            L.Scalar diameter = D05.ParseScalar(testCase.Size);
            if (distance != D05.ParseScalar(Distance) || diameter != D05.ParseScalar(Diameter) ||
                D05.ParseScalar(testCase.Length) != diameter)
                throw new ArgumentException("APV は焼成済みの既知の位置と寸法で比較します。", nameof(testCase));

            var apvScene = RequireAsset<SceneAsset>(EnvironmentScenePath);
            var cameras = RequireAsset<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            var material = WitnessMaterial();
            var pipeline = RequireAsset<UniversalRenderPipelineAsset>(s_PipelinePath);
            Mesh sphere = Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx");
            if (sphere == null || !Mathf.Approximately(sphere.bounds.size.x, 1f))
                throw new InvalidOperationException("APV の比較に使う直径1の球メッシュが見つかりません。");

            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            Transform standard = CreateColumn("Standard Unity", BasicsComparisonSceneBuilder.StandardLayer, false);
            Transform logarithmic = CreateColumn("Omni logarithmic", BasicsComparisonSceneBuilder.OmniLayer, true);
            ConfigureCpuBake(logarithmic.gameObject);
            L.Vector3 positionWarm = new(D05.ParseScalar("-3"), D05.ParseScalar("1.1"), D05.ParseScalar("1.5"));
            L.Vector3 positionCool = new(D05.ParseScalar("3"), positionWarm.Y, positionWarm.Z);
            L.Vector3 scale = new(diameter, diameter, diameter);
            foreach (Transform column in new[] { standard, logarithmic })
            {
                AddWitness(column, "Warm APV witness", positionWarm, scale, sphere, material);
                AddWitness(column, "Cool APV witness", positionCool, scale, sphere, material);
            }

            var owner = D05.CreateLogical(null, "Comparison Sample");
            var viewpoint = D05.CreateLogical(owner.transform, "Initial Viewpoint");
            viewpoint.LocalPosition = new L.Vector3(L.Scalar.Zero, positionWarm.Y, D05.ParseScalar("-11.5"));
            viewpoint.SyncUnityTransform();
            var sample = owner.gameObject.AddComponent<OmniComparisonSample>();
            bool moving = testCase.Choices?.Any(choice => choice.Parameter == "motion" && choice.RawValue == "translate") == true;
            sample.Configure(standard, logarithmic, viewpoint,
                new[] { new OmniComparisonSample.SharedScene(cameras), new OmniComparisonSample.SharedScene(apvScene) },
                "Adaptive Probe Volumes", "APV の間接光",
                moving ? "Move the sphere between the baked warm and cool light." :
                    "Compare how the baked warm and cool light colors the two spheres.",
                moving ? "時刻を動かして、球が暖色から寒色に変わる様子を見比べます。" :
                    "焼成済みの暖色・寒色の間接光で、2つの球に色の違いが出るかを見比べます。",
                CpuDetailEnglish, CpuDetailJapanese);
            sample.ConfigureRendering(50f, D05.ParseScalar("0.03"), D05.ParseScalar("100"), pipeline);
            sample.ConfigureReferenceMaterial(material);
            return sample;
        }

        /// <summary>既存の APV デモに、生成済みの配置を保ったまま CPU の照明を追加します。</summary>
        internal static bool UpgradeSavedReference(OmniComparisonSample sample)
        {
            GameObject column = sample.LogarithmicRoot.gameObject;
            if (column.TryGetComponent<OmniReferenceApv>(out _)) return false;
            ConfigureCpuBake(column);
            sample.ConfigureReferenceMaterial(WitnessMaterial());
            sample.ConfigureDetail(CpuDetailEnglish, CpuDetailJapanese);
            return true;
        }

        internal static void ConfigureMotion(OmniComparisonSample sample)
        {
            Transform standard = sample.StandardRoot.Find("Warm APV witness");
            Transform logarithmic = sample.LogarithmicRoot.Find("Warm APV witness");
            Transform standardCool = sample.StandardRoot.Find("Cool APV witness");
            Transform logarithmicCool = sample.LogarithmicRoot.Find("Cool APV witness");
            if (standard == null || logarithmic == null || standardCool == null || logarithmicCool == null ||
                !logarithmic.TryGetComponent(out L.Transform logical) ||
                !logarithmicCool.TryGetComponent(out L.Transform logicalCool) ||
                !L.Scalar.TrySubtract(logicalCool.LocalPosition.X, logical.LocalPosition.X, out L.Scalar distance) ||
                !distance.TryToDouble(out double travel) || travel <= 0)
                throw new InvalidOperationException("APV の移動に使う暖色・寒色地点がありません。");
            standardCool.gameObject.SetActive(false);
            logarithmicCool.gameObject.SetActive(false);
            sample.gameObject.AddComponent<OmniComparisonMotion>().Configure(standard, logical, travel);
        }

        private static Material WitnessMaterial() =>
            RequireAsset<Material>(RenderingRegressionSceneBuilder.Generated + "/Lighting/Materials/StandardDiffuse.mat");

        private static void ConfigureCpuBake(GameObject column)
        {
            var bakingSet = RequireAsset<ProbeVolumeBakingSet>(BakePath + ".asset");
            using var bake = new SerializedObject(bakingSet);
            SerializedProperty cells = bake.FindProperty("cellDescs").FindPropertyRelative("m_Values");
            int probesPerChunk = bake.FindProperty("L0ChunkSize").intValue / 8;
            if (cells.arraySize == 0 || bake.FindProperty("bakedMaskCount").intValue != 1 ||
                bake.FindProperty("bakedSkyOcclusionValue").boolValue || bake.FindProperty("bakedProbeOcclusion").boolValue ||
                bake.FindProperty("sharedDataChunkSize").intValue != probesPerChunk)
                throw new InvalidOperationException("CPU 見本が対応する APV の L1 ベイク構成と一致しません。");

            var brickCounts = new int[cells.arraySize];
            for (int i = 0; i < cells.arraySize; i++)
            {
                SerializedProperty cell = cells.GetArrayElementAtIndex(i);
                if (cell.FindPropertyRelative("shChunkCount").intValue != 1)
                    throw new InvalidOperationException("CPU 見本には 1 セル 1 SH チャンクの APV ベイクが必要です。");
                brickCounts[i] = cell.FindPropertyRelative("bricksCount").intValue;
            }
            var reference = column.AddComponent<OmniReferenceApv>();
            reference.Configure(RequireAsset<TextAsset>(BakePath + ".CellBricksData.bytes"),
                RequireAsset<TextAsset>(BakePath + "-Default.CellData.bytes"),
                RequireAsset<TextAsset>(BakePath + ".CellSharedData.bytes"), brickCounts,
                probesPerChunk, bakingSet.minBrickSize, bake.FindProperty("bakedProbeOffset").vector3Value);
        }

        private static Transform CreateColumn(string name, int layer, bool radial)
        {
            var owner = new GameObject(name) { layer = layer };
            if (radial) owner.AddComponent<L.Transform>();
            owner.AddComponent<RadialComparisonColumn>().Configure(radial
                ? RadialComparisonColumn.ColumnKind.RadialLog : RadialComparisonColumn.ColumnKind.Urp);
            return owner.transform;
        }

        private static void AddWitness(Transform column, string name, L.Vector3 position, L.Vector3 scale,
            Mesh mesh, Material material)
        {
            var owner = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = column.gameObject.layer };
            owner.transform.SetParent(column, false);
            if (column.TryGetComponent<L.Transform>(out _))
            {
                var logical = owner.AddComponent<L.Transform>();
                logical.LocalPosition = position;
                logical.LocalScale = scale;
                logical.SyncUnityTransform();
            }
            else
            {
                if (!position.TryToFloat3(out var translation) || !scale.TryToFloat3(out var size))
                    throw new InvalidOperationException("APV の既定座標を Unity の Transform に設定できません。");
                owner.transform.localPosition = new Vector3(translation.x, translation.y, translation.z);
                owner.transform.localScale = new Vector3(size.x, size.y, size.z);
            }

            owner.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = owner.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        /// <summary>ベイクの GUID とセルを確認し、元の観察用カメラと自動移動を比較中だけ停止します。</summary>
        internal static IDisposable OpenEnvironment(IReadOnlyList<Scene> subjects)
        {
            Scene scene = subjects.SingleOrDefault(item => item.path == EnvironmentScenePath);
            if (!scene.IsValid()) return null;
            ProbeVolumeBakingSet bakingSet = RequireBakedSet(scene);
            var controller = Components<LightingVerificationController>(scene)
                .SingleOrDefault(item => item.Feature == LightingVerificationFeature.AdaptiveProbeVolumes);
            if (controller == null || controller.BakedDataAsset != bakingSet ||
                controller.CaptureCamera == null || controller.StandardCaptureCamera == null)
                throw new InvalidOperationException("APV 元シーンのベイクと観察用カメラの参照が一致しません。");
            var space = RequireProbeSpace(scene);
            if (!space.TryRefreshNow(out string reason))
                throw new InvalidOperationException("APV worldOffset を適用できません。 " + reason);

            var components = new List<Behaviour> { controller };
            components.AddRange(Components<MonoBehaviour>(scene).Where(item => item is ILightingVerificationMotion));
            components.AddRange(Components<Camera>(scene));
            components.AddRange(Components<RadialCamera>(scene));
            components.AddRange(Components<OmniVerificationFlyCamera>(scene));
            // 直接光の残留で暖色・寒色の対照が見えることを防ぎます。焼き込みデータは有効です。
            components.AddRange(Components<Light>(scene));
            // ベイク元はセルの登録にだけ使い、比較列には受け球だけを描きます。
            return new PauseScope(components, Components<Renderer>(scene));
        }

        private sealed class PauseScope : IDisposable
        {
            private readonly List<Behaviour> m_Enabled = new();
            private readonly List<Renderer> m_Visible = new();

            internal PauseScope(IEnumerable<Behaviour> components, IEnumerable<Renderer> renderers)
            {
                try
                {
                    foreach (Behaviour component in components)
                    {
                        if (!component.enabled) continue;
                        m_Enabled.Add(component);
                        component.enabled = false;
                    }
                    foreach (Renderer renderer in renderers)
                    {
                        if (!renderer.enabled) continue;
                        m_Visible.Add(renderer);
                        renderer.enabled = false;
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                for (int i = m_Visible.Count - 1; i >= 0; i--)
                {
                    if (m_Visible[i] != null) m_Visible[i].enabled = true;
                }
                m_Visible.Clear();
                for (int i = m_Enabled.Count - 1; i >= 0; i--)
                {
                    if (m_Enabled[i] != null) m_Enabled[i].enabled = true;
                }
                m_Enabled.Clear();
            }
        }

        private static ProbeVolumeBakingSet RequireBakedSet(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                throw new InvalidOperationException("元の APV ベイク済みシーンを開いてください。");
            string guid = AssetDatabase.AssetPathToGUID(scene.path);
            var data = Components<ProbeVolumePerSceneData>(scene).SingleOrDefault();
            var bakingSet = data != null ? data.bakingSet : null;
            if (string.IsNullOrEmpty(guid) || data == null || bakingSet == null || !bakingSet.HasBakedData() ||
                !bakingSet.sceneGUIDs.Contains(guid) || !Components<ProbeVolume>(scene).Any())
                throw new InvalidOperationException("APV Baking Set と元シーンの GUID が一致しません。 " + scene.path);
            using var sceneData = new SerializedObject(data);
            using var setData = new SerializedObject(bakingSet);
            SerializedProperty entries = setData.FindProperty("m_SerializedPerSceneCellList");
            if (sceneData.FindProperty("sceneGUID")?.stringValue == guid && entries != null)
            {
                for (int i = 0; i < entries.arraySize; i++)
                {
                    SerializedProperty entry = entries.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("sceneGUID")?.stringValue == guid &&
                        entry.FindPropertyRelative("cellList")?.arraySize > 0)
                        return bakingSet;
                }
            }
            throw new InvalidOperationException("元シーンに有効な APV セル記録がありません。 " + scene.path);
        }

        private static IEnumerable<T> Components<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true));

        private static OmniAdaptiveProbeVolumeSpace RequireProbeSpace(Scene scene) =>
            Components<OmniAdaptiveProbeVolumeSpace>(scene).SingleOrDefault() ??
            throw new InvalidOperationException("元シーンに APV worldOffset の対応付けがありません。");

        private static T RequireAsset<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new FileNotFoundException("比較用の資産が見つかりません。", path);

        /// <summary>GPU の各列が描画時に使用した Baking Set と Volume スタックを観測します。</summary>
        internal static CaptureObservation Observe(DistanceComparisonPresentation presentation) => new(presentation);

        internal sealed class CaptureObservation : IDisposable
        {
            private readonly Camera m_Standard;
            private readonly Camera m_Logarithmic;
            private readonly ProbeVolumeBakingSet m_ExpectedSet;
            private readonly Vector3 m_ExpectedOffset;
            internal readonly ComparisonAxisApvEvaluation.ProbeReading Standard = new();
            internal readonly ComparisonAxisApvEvaluation.ProbeReading Logarithmic = new();
            internal Vector3 ExpectedOffset => m_ExpectedOffset;
            internal string ExpectedBakingSetGuid => AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(m_ExpectedSet));

            internal CaptureObservation(DistanceComparisonPresentation presentation)
            {
                m_Standard = presentation.StandardCamera;
                m_Logarithmic = presentation.LogarithmicCamera;
                Scene source = SceneManager.GetSceneByPath(EnvironmentScenePath);
                m_ExpectedSet = RequireBakedSet(source);
                var space = RequireProbeSpace(source);
                if (!space.TryEvaluate(out m_ExpectedOffset, out string reason))
                    throw new InvalidOperationException("APV worldOffset を評価できません。 " + reason);
                RenderPipelineManager.endCameraRendering += OnEndCamera;
            }

            private void OnEndCamera(ScriptableRenderContext context, Camera camera)
            {
                if (camera != m_Standard && camera != m_Logarithmic) return;
                var observation = camera == m_Standard ? Standard : Logarithmic;
                var referenceVolume = ProbeReferenceVolume.instance;
                var options = VolumeManager.instance.stack?.GetComponent<ProbeVolumesOptions>();
                var actualSet = referenceVolume.currentBakingSet;
                observation.Rendered = true;
                observation.CellsLoaded = referenceVolume.DataHasBeenLoaded();
                observation.UsedExpectedSet = actualSet == m_ExpectedSet;
                observation.BakingSetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(actualSet));
                observation.HasVolumeOffset = options != null && options.worldOffset.overrideState;
                observation.Offset = options != null ? options.worldOffset.value : default;
                observation.OffsetMatches = observation.HasVolumeOffset &&
                    (observation.Offset - m_ExpectedOffset).sqrMagnitude <= 1e-6f;
                if (options != null)
                {
                    observation.NormalBias = options.normalBias.value;
                    observation.ViewBias = options.viewBias.value;
                    observation.SamplingNoise = options.samplingNoise.value;
                    observation.Intensity = options.intensityMultiplier.value;
                    observation.LeakReduction = options.leakReductionMode.value.ToString();
                }
            }

            public void Dispose() => RenderPipelineManager.endCameraRendering -= OnEndCamera;
        }

        /// <summary>球の輪郭と APV の色を3列で照合し、GPU の各列でベイクセルを確認します。</summary>
        internal static ComparisonAxisApvEvaluation Evaluate(ComparisonCapture capture, CaptureObservation observation,
            bool requireTwoWitnesses = true)
        {
            var result = new ComparisonAxisApvEvaluation
            {
                ExpectedBakingSetGuid = observation.ExpectedBakingSetGuid,
                ExpectedWorldOffset = observation.ExpectedOffset,
                StandardProbe = observation.Standard,
                LogarithmicProbe = observation.Logarithmic,
                StandardLogarithmicColor = capture.InteriorColors.StandardLogarithmic,
                StandardCpuColor = capture.InteriorColors.StandardCpu,
                LogarithmicCpuColor = capture.InteriorColors.LogarithmicCpu
            };
            bool[] cpu = Foreground(capture.Reference, capture.Background);
            bool[] standard = Foreground(capture.Standard, capture.Background);
            bool[] logarithmic = Foreground(capture.Logarithmic, capture.Background);
            result.CpuForeground = cpu.Count(pixel => pixel);
            result.StandardForeground = standard.Count(pixel => pixel);
            result.LogarithmicForeground = logarithmic.Count(pixel => pixel);
            result.StandardSilhouetteDifference = DifferenceBeyondPixel(standard, cpu, capture.Width, capture.Height);
            result.LogarithmicSilhouetteDifference = DifferenceBeyondPixel(logarithmic, cpu, capture.Width, capture.Height);
            result.StandardChroma = ChromaAtBothWitnesses(capture.Standard, cpu, capture.Width, capture.Height);
            result.LogarithmicChroma = ChromaAtBothWitnesses(capture.Logarithmic, cpu, capture.Width, capture.Height);
            result.CpuChroma = ChromaAtBothWitnesses(capture.Reference, cpu, capture.Width, capture.Height);

            var failures = new List<string>();
            if (capture.CpuHits == 0 || result.CpuForeground == 0 || result.StandardForeground == 0 || result.LogarithmicForeground == 0)
                failures.Add("3列の球が描画されていません");
            if (result.StandardSilhouetteDifference != 0 || result.LogarithmicSilhouetteDifference != 0)
                failures.Add("GPU の球の輪郭が CPU の許容差（1画素）を超えています");
            if (!result.StandardProbe.IsValid || !result.LogarithmicProbe.IsValid)
                failures.Add("期待する APV のベイクセルと worldOffset を両方のカメラで確認できません");
            // 既存の APV 移動検証と同じ方向・閾値で、線形色の R-B の変化を比較します。
            if (requireTwoWitnesses && (!(result.StandardChroma.WarmMinusCool > 0.01) ||
                !(result.LogarithmicChroma.WarmMinusCool > 0.01) || !(result.CpuChroma.WarmMinusCool > 0.01)))
                failures.Add("APV の暖色から寒色への間接光の変化を3列で確認できません");
            if (!ColorMatches(result.StandardLogarithmicColor))
                failures.Add("標準と対数の球内部の色差が許容値を超えています");
            if (!ColorMatches(result.StandardCpuColor) || !ColorMatches(result.LogarithmicCpuColor))
                failures.Add("CPU と GPU の球内部の色差が許容値を超えています");

            result.Passed = failures.Count == 0;
            result.Detail = result.Passed
                ? "3列の輪郭と APV の色差、両 GPU のベイクセルと worldOffset を確認しました"
                : string.Join("。", failures);
            return result;
        }

        // GPU のサンプリングノイズがあっても、照明の色や分布そのものが異なれば失敗させます。
        private static bool ColorMatches(ComparisonImageMetrics.InteriorColor color) =>
            color.Pixels > 0 && color.MeanDeltaE <= 2 && color.LargeDeltaEPercent <= 2;

        private static bool[] Foreground(Color32[] pixels, Color32 background)
        {
            var mask = new bool[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 color = pixels[i];
                mask[i] = Math.Abs(color.r - background.r) + Math.Abs(color.g - background.g) + Math.Abs(color.b - background.b) > 24;
            }
            return mask;
        }

        private static int DifferenceBeyondPixel(bool[] actual, bool[] expected, int width, int height)
        {
            int difference = 0;
            for (int index = 0; index < expected.Length; index++)
            {
                if (actual[index] == expected[index]) continue;
                int x = index % width;
                int y = index / width;
                bool[] other = expected[index] ? actual : expected;
                bool found = false;
                for (int ny = Math.Max(0, y - 1); ny <= Math.Min(height - 1, y + 1) && !found; ny++)
                {
                    for (int nx = Math.Max(0, x - 1); nx <= Math.Min(width - 1, x + 1); nx++)
                        if (other[ny * width + nx]) { found = true; break; }
                }
                if (!found) difference++;
            }
            return difference;
        }

        private static ComparisonAxisApvEvaluation.ChromaReading ChromaAtBothWitnesses(Color32[] image,
            bool[] cpu, int width, int height)
        {
            var reading = new ComparisonAxisApvEvaluation.ChromaReading();
            double warm = 0, cool = 0;
            for (int y = 1; y < height - 1; y++)
            for (int x = 1; x < width - 1; x++)
            {
                int index = y * width + x;
                if (!cpu[index] || !cpu[index - 1] || !cpu[index + 1] || !cpu[index - width] || !cpu[index + width])
                    continue;
                Color32 pixel = image[index];
                double chroma = Mathf.GammaToLinearSpace(pixel.r / 255f) - Mathf.GammaToLinearSpace(pixel.b / 255f);
                // カメラは X 原点から +Z を見るため、温色の球は左半分、寒色の球は右半分です。
                if (x < width / 2) { warm += chroma; reading.WarmPixels++; }
                else { cool += chroma; reading.CoolPixels++; }
            }
            if (reading.WarmPixels != 0) reading.Warm = warm / reading.WarmPixels;
            if (reading.CoolPixels != 0) reading.Cool = cool / reading.CoolPixels;
            if (reading.WarmPixels != 0 && reading.CoolPixels != 0)
                reading.WarmMinusCool = reading.Warm - reading.Cool;
            return reading;
        }
    }

    /// <summary>APV のベイクセル・輪郭・間接光の照合結果を保存します。</summary>
    [Serializable]
    internal sealed class ComparisonAxisApvEvaluation
    {
        public bool Passed;
        public double TimeSeconds;
        public string Detail, ExpectedBakingSetGuid;
        public Vector3 ExpectedWorldOffset;
        public int StandardForeground, LogarithmicForeground, CpuForeground;
        public int StandardSilhouetteDifference, LogarithmicSilhouetteDifference;
        public ProbeReading StandardProbe, LogarithmicProbe;
        public ChromaReading StandardChroma, LogarithmicChroma, CpuChroma;
        public ComparisonImageMetrics.InteriorColor StandardLogarithmicColor, StandardCpuColor, LogarithmicCpuColor;

        [Serializable]
        internal sealed class ProbeReading
        {
            public bool Rendered, CellsLoaded, UsedExpectedSet, HasVolumeOffset, OffsetMatches;
            public Vector3 Offset;
            public string BakingSetGuid;
            public float NormalBias, ViewBias, SamplingNoise, Intensity;
            public string LeakReduction;
            internal bool IsValid => Rendered && CellsLoaded && UsedExpectedSet && HasVolumeOffset && OffsetMatches;
        }

        [Serializable]
        internal sealed class ChromaReading
        {
            public int WarmPixels, CoolPixels;
            public double Warm, Cool, WarmMinusCool;
            internal double Average =>
                (Warm * WarmPixels + Cool * CoolPixels) / (WarmPixels + CoolPixels);
        }
    }
}
