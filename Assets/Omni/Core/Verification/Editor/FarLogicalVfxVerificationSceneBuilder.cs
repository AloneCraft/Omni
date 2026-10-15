using System;
using System.IO;
using System.Linq;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 原点から遠い Logical 位置の VFX（<see cref="ScenePath"/>）を確かめる Scene を作ります。
    /// <para>
    /// 原点から <see cref="FarFrameDistance"/> m の Logical 位置にブラックホールを置き、子に影の黒い球と粒子の降着円盤
    /// （<see cref="AccretionDiskVfxPath"/>、<see cref="AccretionDiskParticles"/>）を置きます。ブラックホールの倍率が
    /// シュヴァルツシルト半径 <see cref="SchwarzschildRadius"/> m で、子の局所の 1 単位は Rs です。主 Camera も同じ遠い枠の中にあります。
    /// 粒子は製品のカメラごとの精密な位置の表で描かれ、影の後ろの粒子は深度で隠れ、円盤の裏の光は影の上下に回り込んで見えます。
    /// </para>
    /// <para>
    /// VFX は開発環境の生成器（<c>AccretionDiskVfxAuthoring</c>）が作ってコミットしたものを読むだけです。
    /// </para>
    /// </summary>
    public static class FarLogicalVfxVerificationSceneBuilder
    {
        public const string ScenePathRelative = RenderingRegressionSceneBuilder.ScenesRelative + "/Vfx/FarLogicalAccretionDisk.unity";
        public static readonly string ScenePath = OmniProductPaths.Combine(ScenePathRelative);
        public const string AccretionDiskVfxName = "VFX_AccretionDisk";
        public static readonly string AccretionDiskVfxPath = RenderingRegressionSceneBuilder.Generated + "/VFX/" + AccretionDiskVfxName + ".vfx";
        public static readonly string ShadowMaterialPath = RenderingRegressionSceneBuilder.Generated + "/Materials/FarLogicalAccretionDisk_Shadow.mat";
        public const string RootName = "Far Logical Accretion Disk";
        public const string FarFrameName = "Far Frame";
        public const string BlackHoleName = "Black Hole";
        public const string ShadowName = "Shadow";
        public const string DiskName = "Accretion Disk Particles";
        public const string CameraName = "Far Logical Camera";

        /// <summary>遠い枠の原点からの距離（m、+X 方向）。float では 1e20 m の位置の 1 m も表せません。</summary>
        public const string FarFrameDistance = "1e20";
        /// <summary>ブラックホールのシュヴァルツシルト半径（m）。</summary>
        public const string SchwarzschildRadius = "1e9";
        /// <summary>主 Camera の位置（遠い枠の中、Rs 単位）。円盤の面から約 10° 上から見ます。</summary>
        public static readonly Vector3 CameraOffsetRs = new Vector3(0f, 7f, -40f);
        /// <summary>影の球の直径（Rs）。遠くの観測者から見た影の半径は光子球の衝突パラメーター 3√3/2 Rs です。</summary>
        public const float ShadowDiameterRs = 5.196152f;

        private const string Description =
            "原点から 1e20 m の Logical 位置にあるブラックホール（黒い球 = 影）と、子の粒子の降着円盤（VFX Graph）。" +
            "粒子は製品の精密な位置の表で写像後の位置に描かれ、影の後ろの粒子は深度で隠れ、円盤の裏の光は影の上下に回り込みます。" +
            "Radial を切ると、安全域の外の VFX は描かれません（Fail Closed）。";

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する（配布のパッケージには出さない。Docs/Verification.md）。
#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Verification/Build Far Logical VFX Verification")]
        private static void BuildMenu() => Debug.Log(Build());
#endif

        [OmniVerificationSceneAction(ScenePathRelative, "Scene を作り直す", Order = 10,
            Tooltip = "Scene を生成器で作り直して保存します（未保存の変更がある Scene が開いていると止まります）。")]
        private static string RebuildAction() => Build();

        [OmniVerificationSceneAction(ScenePathRelative, "レンズ 切替", Order = 0,
            Tooltip = "粒子を光線の表で見かけの位置へ移すかを切り替えます（切ると粒子の実際の位置に描きます）。")]
        private static string ToggleLensAction()
        {
            AccretionDiskParticles[] disks = Object.FindObjectsByType<AccretionDiskParticles>(FindObjectsInactive.Exclude);
            if (disks.Length == 0) return "降着円盤の粒子が見つかりません。";
            bool lens = !disks[0].Lens;
            foreach (AccretionDiskParticles disk in disks) disk.Lens = lens;
            SceneView.RepaintAll();
            return "レンズ: " + (lens ? "ON" : "OFF");
        }

        /// <summary>Scene を作り直して保存します。開いていた Scene の構成は元へ戻します。</summary>
        public static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Play Mode を終えてから作り直してください。");
            }
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)
                .ToArray();
            if (dirty.Length > 0)
            {
                throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました: " + string.Join(", ", dirty));
            }
            var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(AccretionDiskVfxPath);
            if (asset == null)
            {
                throw new FileNotFoundException(
                    "降着円盤の VFX がありません。開発環境の AccretionDiskVfxAuthoring で作ってください。", AccretionDiskVfxPath);
            }

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previousSetup.Length > 0 && previousSetup.All(setup => !string.IsNullOrEmpty(setup.path));
            string previousGuid = AssetDatabase.AssetPathToGUID(ScenePath);
            try
            {
                EnsureFolder(Path.GetDirectoryName(ScenePath)?.Replace('\\', '/'));
                EnsureFolder(RenderingRegressionSceneBuilder.Generated + "/Materials");
                Material shadow = CreateShadowMaterial();
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Populate(asset, shadow);
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                {
                    throw new IOException("Scene を保存できませんでした: " + ScenePath);
                }
                if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(ScenePath) != previousGuid)
                {
                    throw new IOException("作り直しで Scene の GUID が変わりました: " + ScenePath);
                }
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
            return "Built far Logical VFX verification: " + ScenePath;
        }

        private static void Populate(VisualEffectAsset asset, Material shadowMaterial)
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.05f, 0.05f, 0.06f, 1f);
            RenderSettings.reflectionIntensity = 0f;

            var root = new GameObject(RootName);
            root.AddComponent<LogicalTransform>();

            LogicalTransform frame = CreateLogical(root.transform, FarFrameName);
            frame.LocalPosition = new L.Vector3(ParseScalar(FarFrameDistance), L.Scalar.Zero, L.Scalar.Zero);
            frame.SyncUnityTransform();

            LogicalTransform blackHole = CreateLogical(frame.transform, BlackHoleName);
            L.Scalar rs = ParseScalar(SchwarzschildRadius);
            blackHole.LocalScale = new L.Vector3(rs, rs, rs);
            blackHole.SyncUnityTransform();

            GameObject shadow = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            shadow.name = ShadowName;
            Object.DestroyImmediate(shadow.GetComponent<Collider>());
            shadow.transform.SetParent(blackHole.transform, false);
            LogicalTransform shadowLogical = shadow.AddComponent<LogicalTransform>();
            shadowLogical.LocalScale = FromFloat3(Vector3.one * ShadowDiameterRs);
            shadowLogical.SyncUnityTransform();
            var shadowRenderer = shadow.GetComponent<MeshRenderer>();
            shadowRenderer.sharedMaterial = shadowMaterial;
            shadowRenderer.shadowCastingMode = ShadowCastingMode.Off;
            shadowRenderer.receiveShadows = false;
            shadowRenderer.lightProbeUsage = LightProbeUsage.Off;
            shadowRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            Camera camera = CreateCamera(frame.transform);

            LogicalTransform disk = CreateLogical(blackHole.transform, DiskName);
            disk.SyncUnityTransform();
            var effect = disk.gameObject.AddComponent<VisualEffect>();
            effect.visualEffectAsset = asset;
            var particles = disk.gameObject.AddComponent<AccretionDiskParticles>();
            particles.Configure(camera, innerRadius: 3f, outerRadius: 8.5f, innerPeriod: 5f, temperature: 9000f, brightness: 1f);
        }

        private static Camera CreateCamera(Transform frame)
        {
            var owner = new GameObject(CameraName) { tag = "MainCamera" };
            owner.transform.SetParent(frame, false);
            LogicalTransform logical = owner.AddComponent<LogicalTransform>();
            double rs = double.Parse(SchwarzschildRadius, System.Globalization.CultureInfo.InvariantCulture);
            Vector3 offset = CameraOffsetRs * (float)rs;
            logical.LocalPosition = FromFloat3(offset);
            Quaternion look = Quaternion.LookRotation(-offset.normalized, Vector3.up);
            if (!L.Quaternion.TryFromFloat4(look.x, look.y, look.z, look.w, out L.Quaternion rotation))
            {
                throw new InvalidOperationException("Camera の向きを Logical へ変換できませんでした。");
            }
            logical.LocalRotation = rotation;
            logical.SyncUnityTransform();

            Camera camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            // 影（黒い球）の輪郭が見えるよう、背景は真っ黒にしません。
            camera.backgroundColor = new Color(0.035f, 0.045f, 0.075f, 1f);
            camera.fieldOfView = 40f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.antialiasing = AntialiasingMode.None;
            RadialCamera radial = owner.AddComponent<RadialCamera>();
            // 写像は Smooth Log（S = 1）だけです。far は上限。
            radial.nearClip = L.ScalarField.FromString("0.03");
            radial.farClip = L.Scalar.MaxValue;
            OmniVerificationSceneControls controls = OmniVerificationSceneControlsEditorUtility.Install(camera);
            controls.ConfigureLabels(Description, Array.Empty<OmniVerificationSceneControls.ColumnLabel>());
            // 回帰用 Forward Renderer は Play 中だけ検証用 URP 資産から選びます。
            RenderingRegressionSceneBuilder.InstallVerificationPipeline(camera);
            return camera;
        }

        private static LogicalTransform CreateLogical(Transform parent, string name)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            return owner.AddComponent<LogicalTransform>();
        }

        private static L.Scalar ParseScalar(string text)
        {
            if (!L.Scalar.TryParse(text, out L.Scalar value))
            {
                throw new InvalidOperationException("Logical の値にできません: " + text);
            }
            return value;
        }

        private static L.Vector3 FromFloat3(Vector3 value)
        {
            if (!L.Vector3.TryFromFloat3(value, out L.Vector3 result))
            {
                throw new InvalidOperationException("Logical の値にできません: " + value);
            }
            return result;
        }

        private static Material CreateShadowMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) throw new InvalidOperationException("URP Unlit が見つかりません。");
            var generated = new Material(shader) { name = Path.GetFileNameWithoutExtension(ShadowMaterialPath), enableInstancing = true };
            generated.SetColor("_BaseColor", Color.black);
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(ShadowMaterialPath);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, ShadowMaterialPath);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        private static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
