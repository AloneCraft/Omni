using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using L = Omni.Logical;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>軸の単体シーンと一時比較シーンに、同じ Prefab を2列分配置します。</summary>
    internal static class ComparisonAxisFixture
    {
        private static readonly string s_Folder = RenderingRegressionSceneBuilder.Generated + "/AxisTests";
        private static readonly string s_TargetPath = s_Folder + "/ComparisonTarget.prefab";
        private static readonly string s_DecalFolder = RenderingRegressionSceneBuilder.Generated + "/DecalExamples";
        private static readonly string s_DecalMaterialPath = s_DecalFolder + "/DecalFootprintChecker.mat";
        private static readonly string s_DecalPipelinePath =
            s_DecalFolder + $"/DecalURP_{(DepthFormat)DistanceComparisonPresentation.DepthFormat}.asset";
        private static readonly L.Scalar s_StandardNear = D05.ParseScalar("0.03");
        private static readonly L.Scalar s_StandardFar = D05.ParseScalar("100");
        private static readonly L.Scalar s_DepthRatio = D05.ParseScalar("0.4");

        private const string LitTarget = "AxisTargetLit";
        private const string LitReceiver = "AxisShadowReceiver";
        private const float FieldOfView = 50f;

        internal static UniversalRenderPipelineAsset EnsureDepthPipeline()
        {
            D05.EnsureFolder(s_Folder);
            var pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(s_Folder, "AxisDepth",
                RenderingMode.Forward, CopyDepthMode.AfterTransparents);
            EnsureDepthObservation(pipeline);
            return pipeline;
        }

        internal static void EnsureDepthObservation(UniversalRenderPipelineAsset pipeline)
        {
            var renderer = (UniversalRendererData)pipeline.rendererDataList[0];
            if (!renderer.rendererFeatures.OfType<RenderingRegressionAuxiliaryBufferFeature>().Any(feature => feature.isActive))
            {
                string path = AssetDatabase.GetAssetPath(renderer);
                var auxiliary = RenderingRegressionSceneBuilder.EnsureFeature(renderer, path,
                    typeof(RenderingRegressionAuxiliaryBufferFeature), "Rendering Regression Auxiliary Buffers");
                var features = renderer.rendererFeatures.Where(feature => feature != auxiliary).Append(auxiliary).ToArray();
                RenderingRegressionSceneBuilder.SetFeatures(renderer, path, features);
                AssetDatabase.SaveAssetIfDirty(renderer);
            }
        }

        /// <summary>初回のみ対象 Prefab と描画用の資産を作ります。選択中の作業シーンは変更しません。</summary>
        internal static void EnsureAssets()
        {
            D05.EnsureFolder(s_Folder);
            if (AssetDatabase.LoadAssetAtPath<GameObject>(s_TargetPath) == null)
                BuildPrefab();
            if (AssetDatabase.LoadAssetAtPath<Material>(s_Folder + "/" + LitTarget + ".mat") == null)
                CreateLitMaterial(LitTarget, new Color(0.04f, 0.25f, 0.88f));
            if (AssetDatabase.LoadAssetAtPath<Material>(s_Folder + "/" + LitReceiver + ".mat") == null)
                CreateLitMaterial(LitReceiver, new Color(0.76f, 0.76f, 0.76f));
            if (AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(s_DecalPipelinePath) == null)
                DecalComparisonExampleBuilder.CreatePipeline();
        }

        /// <summary>指定ケースの距離・幅・高さを、作成済みのアクティブな比較用シーンに適用します。</summary>
        internal static OmniComparisonSample Populate(Scene scene, ComparisonAxisCase testCase,
            UniversalRenderPipelineAsset depthPipeline = null)
        {
            if (SceneManager.GetActiveScene() != scene || !scene.IsValid() || !scene.isLoaded)
                throw new ArgumentException("アクティブな比較用シーンが必要です。", nameof(scene));
            if (testCase == null)
                throw new ArgumentNullException(nameof(testCase));
            if (testCase.Feature == "apv")
                return ComparisonAxisApvFixture.Populate(scene, testCase);

            L.Scalar distance = PositiveScalar(testCase.Distance, "距離");
            L.Scalar width = PositiveScalar(testCase.Size, "サイズ");
            L.Scalar height = PositiveScalar(testCase.Length, "長さ");
            L.Scalar depth = Multiply(width, s_DepthRatio);
            L.Scalar front = Add(distance, Multiply(depth, D05.ParseScalar("-0.5")));
            if (front <= L.Scalar.Zero)
                throw new ArgumentException("比較対象の手前面はカメラの前に置いてください。", nameof(testCase));

            string feature = testCase.Feature;
            bool shadow = feature == "shadow";
            bool decal = feature == "decal";
            if (!shadow && !decal && feature != "normal")
                throw new ArgumentException("この構成で使えない描画機能です。 " + feature, nameof(testCase));
            L.Scalar back = Add(distance, Scale(depth, "0.5"));
            if (shadow) back = Add(back, width);
            bool stdClipped = front >= s_StandardFar || back <= s_StandardNear;

            GameObject prefab = RequireAsset<GameObject>(s_TargetPath);
            SceneAsset cameras = RequireAsset<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            Material targetMaterial = shadow || decal ? RequireMaterial(LitTarget) : null;
            Material receiverMaterial = shadow ? RequireMaterial(LitReceiver) : null;
            Material decalMaterial = decal ? RequireAsset<Material>(s_DecalMaterialPath) : null;
            var pipeline = decal ? RequireAsset<UniversalRenderPipelineAsset>(s_DecalPipelinePath) : depthPipeline;

            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.28f, 0.28f, 0.28f);

            Transform standard = CreateColumn("Standard Unity", BasicsComparisonSceneBuilder.StandardLayer,
                RadialComparisonColumn.ColumnKind.Urp);
            Transform logarithmic = CreateColumn("Omni logarithmic", BasicsComparisonSceneBuilder.OmniLayer,
                RadialComparisonColumn.ColumnKind.RadialLog);
            var targetScale = new L.Vector3(width, height, depth);
            var targetPosition = new L.Vector3(L.Scalar.Zero, L.Scalar.Zero, distance);
            foreach (Transform column in new[] { standard, logarithmic })
            {
                Spawn(prefab, column, "Comparison Target", targetPosition, targetScale, targetMaterial, shadow);
                if (shadow)
                {
                    var receiverPosition = new L.Vector3(L.Scalar.Zero, L.Scalar.Zero, Add(distance, width));
                    var receiverScale = new L.Vector3(Scale(width, "3"), Scale(height, "2.5"), depth);
                    Spawn(prefab, column, "Shadow Receiver", receiverPosition, receiverScale, receiverMaterial, false);
                }
                if (decal)
                    AddProjector(column, front, width, height, depth, decalMaterial);
            }

            if (shadow || decal)
                AddLight(shadow);
            var comparison = D05.CreateLogical(null, "Comparison Sample").gameObject.AddComponent<OmniComparisonSample>();
            L.Transform viewpoint = D05.CreateLogical(comparison.transform, "Initial Viewpoint");
            string featureName = shadow ? "影" : decal ? "デカール" : "通常";
            string detail = $"距離 {testCase.Distance} m　幅 {testCase.Size} m　長さ {testCase.Length} m　{featureName}";
            string englishDetail = $"Distance {testCase.Distance} m · Width {testCase.Size} m · Length {testCase.Length} m · {feature}";
            (string english, string japanese) guide = feature switch
            {
                "shadow" => ("Compare the blue target and its shadow on the surface behind it.", "青い対象と、背後の受け面に落ちる影を見比べます。"),
                "decal" => ("Compare the checkerboard projected onto the blue target.", "青い対象の正面に投影される市松模様を見比べます。"),
                _ => ("Compare the position and outline of the blue target.", "青い対象の位置と輪郭を見比べます。")
            };
            if (stdClipped)
                guide = ("The target is outside the standard clip range. Compare the Omni and CPU views.",
                    "標準カメラでは描画範囲外です。対数と CPU で対象の輪郭を見比べます。");
            comparison.Configure(standard, logarithmic, viewpoint, new[] { new OmniComparisonSample.SharedScene(cameras) },
                "Three-camera comparison test",
                string.IsNullOrEmpty(testCase.Description) ? "3カメ比較テスト" : testCase.Description,
                guide.english, guide.japanese, englishDetail, detail);
            comparison.ConfigureRendering(FieldOfView, s_StandardNear, s_StandardFar, pipeline, renderShadows: shadow);
            comparison.ConfigureStandardClipExpectation(stdClipped);

            L.Scalar near = Scale(front, "0.01");
            if (near.IsZero)
                throw new ArgumentException("対象の手前に論理 Near を設定できません。", nameof(testCase));
            comparison.ConfigureRadialRange(near < s_StandardNear ? near : s_StandardNear, RadialCamera.DefaultFarClip);
            if (decal)
            {
                comparison.ConfigureCameraEffects(usePostProcessing: false, requireDepthTexture: true);
                comparison.ConfigureReferenceDecalColor();
            }
            return comparison;
        }

        private static void BuildPrefab()
        {
            // 作成中の対象はプレビューシーンに隔離します。
            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                var template = new GameObject("Comparison Target", typeof(MeshFilter), typeof(MeshRenderer));
                SceneManager.MoveGameObjectToScene(template, preview);
                template.GetComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                template.GetComponent<MeshRenderer>().sharedMaterial =
                    RequireAsset<Material>(DistanceComparisonSceneBuilder.Materials + "/BlueSurface.mat");
                if (template.GetComponent<MeshFilter>().sharedMesh == null)
                    throw new InvalidOperationException("Unity の組み込み Cube メッシュが見つかりません。");
                if (PrefabUtility.SaveAsPrefabAsset(template, s_TargetPath) == null)
                    throw new InvalidOperationException("軸比較の Prefab を保存できません。 " + s_TargetPath);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        private static void CreateLitMaterial(string name, Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                throw new InvalidOperationException("Universal Render Pipeline/Lit が見つかりません。");
            var material = new Material(shader) { name = name };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0);
            material.SetFloat("_Metallic", 0);
            AssetDatabase.CreateAsset(material, $"{s_Folder}/{name}.mat");
        }

        private static Transform CreateColumn(string name, int layer, RadialComparisonColumn.ColumnKind kind)
        {
            var owner = new GameObject(name) { layer = layer };
            if (kind == RadialComparisonColumn.ColumnKind.RadialLog)
                owner.AddComponent<L.Transform>();
            owner.AddComponent<RadialComparisonColumn>().Configure(kind);
            return owner.transform;
        }

        private static void Spawn(GameObject prefab, Transform column, string name,
            L.Vector3 position, L.Vector3 scale, Material material, bool castsShadow)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, column.gameObject.scene);
            instance.name = name;
            instance.layer = column.gameObject.layer;
            instance.transform.SetParent(column, false);
            SetPose(instance, column, position, scale);
            var renderer = instance.GetComponent<MeshRenderer>();
            if (material != null)
                renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castsShadow ? ShadowCastingMode.On : ShadowCastingMode.Off;

            PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
        }

        private static void AddProjector(Transform column, L.Scalar front, L.Scalar width, L.Scalar height,
            L.Scalar depth, Material material)
        {
            var owner = new GameObject("Projector") { layer = column.gameObject.layer };
            owner.transform.SetParent(column, false);
            SetPose(owner, column, new L.Vector3(L.Scalar.Zero, L.Scalar.Zero, front), L.Vector3.One);

            var projector = owner.AddComponent<DecalProjector>();
            projector.material = material;
            projector.scaleMode = DecalScaleMode.ScaleInvariant;
            projector.pivot = Vector3.zero;
            projector.startAngleFade = 180f;
            projector.endAngleFade = 180f;
            projector.size = ToFloat(new L.Vector3(Scale(width, "0.6"), Scale(height, "0.6"), Scale(depth, "0.5")));
        }

        private static void AddLight(bool shadows)
        {
            var light = new GameObject("Comparison Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.localRotation = Quaternion.Euler(18, -29, 0);
            light.intensity = 1.4f;
            light.shadows = shadows ? LightShadows.Hard : LightShadows.None;
            light.cullingMask = (1 << BasicsComparisonSceneBuilder.StandardLayer) | (1 << BasicsComparisonSceneBuilder.OmniLayer);
            RenderSettings.sun = light;
        }

        private static void SetPose(GameObject target, Transform column, L.Vector3 position, L.Vector3 scale)
        {
            if (column.TryGetComponent<L.Transform>(out _))
            {
                var logical = target.AddComponent<L.Transform>();
                logical.LocalPosition = position;
                logical.LocalScale = scale;
                logical.SyncUnityTransform();
                return;
            }

            target.transform.localPosition = ToFloat(position);
            target.transform.localScale = ToFloat(scale);
        }

        private static Material RequireMaterial(string name) => RequireAsset<Material>($"{s_Folder}/{name}.mat");

        private static T RequireAsset<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("比較用の資産が見つかりません。 " + path);

        private static L.Scalar PositiveScalar(string text, string label)
        {
            if (!L.Scalar.TryParse(text, out L.Scalar scalar) || scalar <= L.Scalar.Zero)
                throw new ArgumentException($"{label}に、Logical で表現できる正のメートル値が必要です。 {text}");
            return scalar;
        }

        private static L.Scalar Scale(L.Scalar value, string factor) => Multiply(value, D05.ParseScalar(factor));

        private static L.Scalar Multiply(L.Scalar first, L.Scalar second) =>
            L.Scalar.TryMultiply(first, second, out L.Scalar result)
                ? result : throw new ArgumentOutOfRangeException(nameof(first), "比較対象の寸法が Logical の範囲を超えています。");

        private static L.Scalar Add(L.Scalar first, L.Scalar second) =>
            L.Scalar.TryAdd(first, second, out L.Scalar result)
                ? result : throw new ArgumentOutOfRangeException(nameof(first), "比較対象の位置が Logical の範囲を超えています。");

        private static Vector3 ToFloat(L.Vector3 value)
        {
            if (!value.X.TryToFloat(out float x) || !value.Y.TryToFloat(out float y) || !value.Z.TryToFloat(out float z))
                throw new ArgumentOutOfRangeException(nameof(value), "標準 Unity の Transform で表現できない値です。");
            return new Vector3(x, y, z);
        }
    }
}
