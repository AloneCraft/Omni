using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using Fixture = Omni.Verification.Editor.ShaderComparisonExampleBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>Terminal の開発用検証から、形、直接光、影を見比べる代表ケースを3列で表示します。</summary>
    public static class TerminalComparisonExampleBuilder
    {
        private const string Generated = "Assets/Developer/Verification/Integration/Generated/TerminalComparisonExamples";
        private const string Room = "Lighting_TerminalRoom";
        private const string Shadow = "Lighting_TerminalShadow";
        private static readonly (string Name, string Material)[] s_RoomRenderers =
        {
            ("Terminal Lighting Floor", "StandardDiffuse"),
            ("Terminal Lighting Wall", "StandardDiffuse"),
            ("Terminal Lighting Reflection Marker Red", "Red"),
            ("Terminal Lighting Reflection Marker Blue", "Blue"),
            ("Terminal Lighting Metal Witness", "StandardMetal"),
            ("Terminal Lighting Shadow Caster", "StandardDiffuse"),
        };

        /// <summary>元検証を保存し直さず、比較用パイプライン、固定反射画像と2本の例を作ります。</summary>
        public static string Build()
        {
            SceneSetup[] previous = DistanceComparisonSceneBuilder.RequireCleanEditMode();
            var cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            if (cameras == null) throw new FileNotFoundException("3Cameras.unity が見つかりません。");

            string examplesDirectory = OmniComparisonSceneLoader.DevelopmentExamplesDirectory;
            D05.EnsureFolder(examplesDirectory);
            D05.EnsureFolder(Generated);
            UniversalRenderPipelineAsset pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(
                Generated, "TerminalComparison", RenderingMode.ForwardPlus);
            LightingComparisonExampleBuilder.EnableReflectionProbeOptions(pipeline);
            try
            {
                string room = BuildRoom(cameras, pipeline, examplesDirectory);
                string shadow = BuildShadow(cameras, pipeline, examplesDirectory);
                return room + "\n" + shadow;
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
        }

        private static string BuildRoom(SceneAsset cameras, UniversalRenderPipelineAsset pipeline, string destination)
        {
            Scene source = EditorSceneManager.OpenScene(LightingVerificationPaths.TerminalLightingScene, OpenSceneMode.Single);
            var controller = Fixture.Find<LightingVerificationController>(source)
                .Single(item => item.Feature == LightingVerificationFeature.TerminalLighting);
            Camera camera = controller.StandardCaptureCamera;
            if (camera == null) throw new InvalidOperationException("Terminal 照明の標準カメラが見つかりません。");

            float reflectionIntensity = RenderSettings.reflectionIntensity;
            var example = new Fixture.ExampleScene(cameras, pipeline, camera.transform.position, camera.transform.rotation,
                camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
            MeshRenderer[] renderers = Fixture.Find<MeshRenderer>(source).ToArray();
            foreach ((string name, string materialName) in s_RoomRenderers)
            {
                MeshRenderer renderer = renderers.Single(item => item.name == name);
                Transform pose = renderer.transform;
                Material material = LoadLightingMaterial(materialName);
                example.AddMesh(renderer, pose.position, pose.rotation, pose.lossyScale, new[] { material },
                    preserveProbeUsage: true);
            }

            var light = Fixture.Find<Light>(source).Single(item => item.name == "Terminal Lighting Directional Light");
            example.AddLight(light, light.transform.position, light.transform.rotation);

            ReflectionProbe originalProbe = controller.RealtimeProbe;
            if (originalProbe == null) throw new InvalidOperationException("Terminal 照明の反射プローブが見つかりません。");
            RenderSettings.reflectionIntensity = reflectionIntensity;
            example.AddReferenceProbe(LightingComparisonExampleBuilder.BakeSharedReflection(originalProbe, pipeline,
                Generated + "/TerminalRoomReflection.exr"));
            return example.Save(Room, "Terminal の部屋の照明",
                "Compare the shadow on the wall and the reflected red and blue walls on the metal sphere.",
                "床・壁の影と、金属球に映る赤・青の壁を見比べます。",
                "All three columns sample the same fixed reflection cubemap.",
                "3列とも同じ固定キューブマップから反射色を計算します。",
                destinationFolder: destination, requireGpuImageParity: true);
        }

        private static string BuildShadow(SceneAsset cameras, UniversalRenderPipelineAsset pipeline, string destination)
        {
            Scene source = EditorSceneManager.OpenScene(LightingVerificationPaths.TerminalShadowIsolationScene, OpenSceneMode.Single);
            var route = Fixture.Find<TerminalShadowIsolationRoute>(source).Single(item =>
                item.Subject == "Diffuse" && item.Column == TerminalShadowIsolationColumn.UrpNative);
            // 元の計測は標準カメラを保存時に無効にし、撮影時にだけ有効にします。
            Camera camera = source.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == "Standard Lighting Verification Camera");

            Vector3 offset = ShadowCaptureOffset(camera, route.transform);
            var example = new Fixture.ExampleScene(cameras, pipeline, camera.transform.position, camera.transform.rotation,
                camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
            foreach (MeshRenderer mesh in route.GetComponentsInChildren<MeshRenderer>())
            {
                Transform pose = mesh.transform;
                example.AddMesh(mesh, pose.position + offset, pose.rotation, pose.lossyScale);
            }

            Light light = Fixture.Find<Light>(source).Single(item => item.name == "Terminal Isolation Directional Light");
            example.AddLight(light, light.transform.position, light.transform.rotation);
            return example.Save(Shadow, "Terminal の球が落とす影",
                "Compare where the sphere casts a shadow on the floor and wall.",
                "球が床と壁に落とす影の位置を見比べます。",
                "Both GPU columns use native MeshRenderer. CPU traces direct occlusion.",
                "標準・対数は MeshRenderer。CPU は光が球で遮られる範囲を計算します。",
                destinationFolder: destination, requireGpuImageParity: true);
        }

        private static Vector3 ShadowCaptureOffset(Camera camera, Transform route)
        {
            // 保存時は経路が横一列に並び、専用ゲートでは注視点に移します。
            // カメラの視線と経路の基準高さから、同じ注視点を得ます。
            Vector3 eye = camera.transform.position;
            Vector3 forward = camera.transform.forward;
            if (Mathf.Abs(forward.y) < 1e-4f)
                throw new InvalidOperationException("Terminal の影を測る注視点を復元できません。");
            float t = (route.position.y - eye.y) / forward.y;
            if (!float.IsFinite(t) || t <= 0)
                throw new InvalidOperationException("Terminal の影を測る注視点がカメラの前にありません。");
            return eye + forward * t - route.position;
        }

        private static Material LoadLightingMaterial(string name)
        {
            string path = RenderingRegressionSceneBuilder.Generated + "/Lighting/Materials/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) throw new FileNotFoundException("Terminal 照明の材質が見つかりません。", path);
            return material;
        }
    }
}
