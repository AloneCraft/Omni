using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 視点の近くの長い三角形を CPU で作り直す <see cref="OmniNearPatch"/> を、Scene View の選択(実入力)と WebGPU の Player で
    /// 確かめる Scene(D07)を作ります。D06 と違い、材質は変換済みの対数描画用のシェーダー(Omni/Radial/.../Lit)を直接使うので、
    /// Scene View の対数描画でも描かれます。
    /// 原点から 3.2×10⁸ m の枠に、30° 傾けた 10⁹ m の柱(OmniNearPatch 付き)を置き、Camera を柱の 4 m 手前に置きます。
    /// 設計: DevelopmentDocs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md
    /// </summary>
    public static class NearPatchSelectionSceneBuilder
    {
        public const string ScenePathRelative = DepthVerificationSceneBuilder.SceneFolderRelative + "/D07_NearPatchSelection.unity";
        public static readonly string ScenePath = OmniVerificationPaths.Combine(ScenePathRelative);
        public static readonly string GeneratedFolder = RenderingRegressionSceneBuilder.Generated + "/D07";
        public const string CameraName = "D07 Camera";
        public const string PillarName = "D07 Tilted Pillar 10^9";
        public const string RadialLitName = "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit";
        public const double PillarLength = 1.0e9;
        public const float PillarWidth = 0.8f;
        public const float TiltDegrees = 30f;
        public const float PillarDepth = 30f;
        public const float CameraDepth = 26f;

        [OmniVerificationSceneAction(ScenePathRelative, "Scene を作り直す", Order = 10,
            Tooltip = "Scene を生成器で作り直して保存します(未保存の変更がある Scene が開いていると止まります)。")]
        private static string RebuildAction() => Build();

        /// <summary>Scene を作り直して保存します。開いていた Scene の構成は元へ戻します。</summary>
        public static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Play Mode を終えてから作り直してください。");
            if (Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Any(s => s.IsValid() && s.isLoaded && s.isDirty))
                throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました。");
            Shader radial = Shader.Find(RadialLitName);
            if (radial == null) throw new InvalidOperationException("Shader が見つかりません: " + RadialLitName);

            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previous.Length > 0 && previous.All(setup => !string.IsNullOrEmpty(setup.path));
            try
            {
                D05.EnsureFolder(Path.GetDirectoryName(ScenePath)?.Replace('\\', '/'));
                D05.EnsureFolder(GeneratedFolder);
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Populate(radial);
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                    throw new IOException("Scene を保存できませんでした: " + ScenePath);
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return "Built near patch selection verification: " + ScenePath;
        }

        private static void Populate(Shader radial)
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.18f, 0.19f, 0.22f, 1f);
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            Material pillarMaterial = D05.SaveMaterial(GeneratedFolder, "D07_Pillar", radial, new Color(0.2f, 0.5f, 1f, 1f), null, Vector2.one);
            Material groundMaterial = D05.SaveMaterial(GeneratedFolder, "D07_Ground", radial, Color.white, D05.SaveChecker(), new Vector2(40f, 40f));

            var root = new GameObject("D07 Near Patch Selection");
            root.AddComponent<LogicalTransform>();
            var sun = new GameObject("Directional Light");
            sun.transform.SetParent(root.transform, false);
            sun.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            Light light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;

            LogicalTransform frame = D05.CreateLogical(root.transform, "Far Frame");
            L.Scalar.TryFromDouble(double.Parse(D05.FarFrameDistance, System.Globalization.CultureInfo.InvariantCulture), out L.Scalar far);
            frame.LocalPosition = new L.Vector3(far, L.Scalar.Zero, L.Scalar.Zero);
            frame.SyncUnityTransform();

            Camera camera = D05.CreateCamera(frame.transform, CameraName, new Rect(0f, 0f, 1f, 1f), true);
            var cameraLogical = camera.GetComponent<LogicalTransform>();
            cameraLogical.LocalPosition = D05.FromFloat3(new Vector3(0f, D05.EyeHeight, CameraDepth));
            cameraLogical.SyncUnityTransform();

            // 地面(40 m 四方)。
            LogicalTransform ground = D05.CreateLogical(frame.transform, "Ground");
            ground.LocalPosition = D05.FromFloat3(new Vector3(0f, 0f, PillarDepth));
            L.Quaternion.TryFromFloat4(Mathf.Sin(Mathf.PI / 4f), 0f, 0f, Mathf.Cos(Mathf.PI / 4f), out L.Quaternion flat);
            ground.LocalRotation = flat;
            ground.LocalScale = D05.FromFloat3(new Vector3(40f, 40f, 1f));
            ground.SyncUnityTransform();
            ground.gameObject.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            ground.gameObject.AddComponent<MeshRenderer>().sharedMaterial = groundMaterial;

            // 30° 傾けた 10⁹ m の柱。軸は (0, 目の高さ, PillarDepth) を通り、柱は長さの 4 分の 1 だけ下に置く(D06 の段 3 と同じ形)。
            LogicalTransform pivot = D05.CreateLogical(frame.transform, PillarName + " Pivot");
            pivot.LocalPosition = D05.FromFloat3(new Vector3(0f, D05.EyeHeight, PillarDepth));
            Quaternion rotation = Quaternion.Euler(TiltDegrees, 0f, 0f);
            L.Quaternion.TryFromFloat4(rotation.x, rotation.y, rotation.z, rotation.w, out L.Quaternion tilt);
            pivot.LocalRotation = tilt;
            pivot.SyncUnityTransform();
            LogicalTransform pillar = D05.CreateLogical(pivot.transform, PillarName);
            L.Scalar.TryFromDouble(-PillarLength * 0.25, out L.Scalar down);
            pillar.LocalPosition = new L.Vector3(L.Scalar.Zero, down, L.Scalar.Zero);
            L.Scalar.TryFromDouble(PillarWidth, out L.Scalar width);
            L.Scalar.TryFromDouble(PillarLength, out L.Scalar length);
            pillar.LocalScale = new L.Vector3(width, length, width);
            pillar.SyncUnityTransform();
            pillar.gameObject.AddComponent<MeshFilter>().sharedMesh = cube;
            MeshRenderer renderer = pillar.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = pillarMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            pillar.gameObject.AddComponent<OmniNearPatch>().Bake();
        }
    }
}
