using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using Fixture = Omni.Verification.Editor.ShaderComparisonExampleBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>元の照明シーンの受け面、遮蔽物と照明条件から、表示用の比較を作ります。</summary>
    public static class LightingComparisonExampleBuilder
    {
        internal const string LightmapExampleName = "Lighting_LightmapAndProbes";

        public static string Build(bool lightmapOnly = false, bool reflectionOnly = false) =>
            Build(lightmapOnly, reflectionOnly, realtimeOnly: false);

        /// <summary>焼成済みのライトマップと反射プローブを維持し、リアルタイム照明の比較だけを生成します。</summary>
        public static string BuildRealtime() => Build(lightmapOnly: false, reflectionOnly: false, realtimeOnly: true);

        private static string Build(bool lightmapOnly, bool reflectionOnly, bool realtimeOnly)
        {
            SceneSetup[] previous = DistanceComparisonSceneBuilder.RequireCleanEditMode();
            SceneAsset cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            if (cameras == null) throw new IOException("3Cameras.unity が見つかりません。");
            string generated = RenderingRegressionSceneBuilder.Generated + "/LightingExamples";
            D05.EnsureFolder(generated);
            var forward = DistanceComparisonSceneBuilder.CreateComparisonPipeline(generated, "LightingForward",
                RenderingMode.Forward);
            var forwardPlus = DistanceComparisonSceneBuilder.CreateComparisonPipeline(generated, "LightingForwardPlus",
                RenderingMode.ForwardPlus);
            string lighting = LightingVerificationPaths.Root;
            var results = new List<string>();
            try
            {
                if (lightmapOnly) return BuildLightmap(cameras, forwardPlus, lighting, generated);
                if (reflectionOnly) return BuildReflection(cameras, lighting, generated);
                Scene shadows = EditorSceneManager.OpenScene($"{lighting}/RealtimeShadows.unity", OpenSceneMode.Single);
                Transform lane = Fixture.Find<Transform>(shadows).Single(item => item.name == "Standard Native");
                Vector3 eye = new Vector3(0, 3.6f, -7.7f);
                var shadowExample = new Fixture.ExampleScene(cameras, forwardPlus, eye,
                    Quaternion.LookRotation(new Vector3(0, 1.3f, 1.75f) - eye), 48, 0.1f, 100);
                foreach (MeshRenderer mesh in lane.GetComponentsInChildren<MeshRenderer>())
                    shadowExample.AddMesh(mesh, mesh.transform.localPosition, mesh.transform.localRotation, mesh.transform.localScale);
                foreach (Light light in Fixture.Find<Light>(shadows))
                    shadowExample.AddLight(light, Vector3.zero, light.transform.rotation);
                results.Add(shadowExample.Save("Lighting_RealTimeShadow", "Real-time shadows",
                    "Compare the shadow on the floor and wall behind the pillar.",
                    "柱の奥の床と壁に落ちる影の範囲を見比べてください。",
                    "Both GPU columns use native MeshRenderer and shadow maps.", "標準と対数は MeshRenderer とシャドウマップを使用。"));

                AddForward(forward, "Lighting_Forward", "Forward");
                AddForward(forwardPlus, "Lighting_ForwardPlus", "Forward+");
                AddCascadeShadows();

                if (!realtimeOnly)
                {
                    results.Add(BuildReflection(cameras, lighting, generated));
                    results.Add(BuildLightmap(cameras, forwardPlus, lighting, generated));
                }
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return string.Join("\n", results);

            void AddForward(RenderPipelineAsset pipeline, string name, string pathLabel)
            {
                Scene source = EditorSceneManager.OpenScene($"{lighting}/ForwardLightingPaths.unity", OpenSceneMode.Single);
                var laneItems = Fixture.Find<MeshRenderer>(source).ToArray();
                Transform lane = laneItems[0].transform.parent;
                var position = new Vector3(0, 3.4f, -9f);
                var scene = new Fixture.ExampleScene(cameras, pipeline, position,
                    Quaternion.LookRotation(new Vector3(0, 0.8f, 0) - position), 45, 0.1f, 100);
                foreach (MeshRenderer mesh in laneItems)
                    scene.AddMesh(mesh, mesh.transform.position - lane.position, mesh.transform.rotation, mesh.transform.lossyScale);
                foreach (Light light in Fixture.Find<Light>(source).Where(light => light.name != "Spot Light B"))
                    scene.AddLight(light, light.transform.position - lane.position, light.transform.rotation);
                results.Add(scene.Save(name, pathLabel,
                    "Compare the highlights and shadows from the main and additional lights.",
                    "主光源と追加ライトが作る陰影を見比べてください。",
                    "Both GPU columns use this renderer path.", "標準と対数は同じ Renderer 経路を使用。"));
            }

            void AddCascadeShadows()
            {
                Scene source = EditorSceneManager.OpenScene($"{lighting}/VirtualShadows.unity", OpenSceneMode.Single);
                Camera camera = Fixture.Find<Camera>(source).Single(candidate => candidate.name == "Lighting Verification Camera");
                var scene = new Fixture.ExampleScene(cameras, forwardPlus, camera.transform.position,
                    camera.transform.rotation, camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
                foreach (MeshRenderer mesh in Fixture.Find<MeshRenderer>(source))
                    scene.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale);
                foreach (Light light in Fixture.Find<Light>(source))
                    scene.AddLight(light, light.transform.position, light.transform.rotation);
                results.Add(scene.Save("Lighting_VirtualShadowDistance", "Cascade shadow limits",
                    "Compare the shadow's edge and its gap at the base of the wall.",
                    "影の輪郭と、壁の根元にできる隙間を見比べてください。",
                    "Both GPU columns use URP cascade shadows. The CPU traces geometric occlusion.",
                    "両 GPU 列は URP のカスケード影を使用。CPU は光線で遮蔽を判定します。",
                    requireDepthTexture: true, titleJapanese: "カスケード影の限界"));
            }
        }

        private static string BuildReflection(SceneAsset cameras, string lighting, string generated)
        {
            var pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(generated, "LightingReflection",
                RenderingMode.ForwardPlus);
            EnableReflectionProbeOptions(pipeline);
            Scene reflection = EditorSceneManager.OpenScene($"{lighting}/ReflectionProbes.unity", OpenSceneMode.Single);
            var controller = Fixture.Find<LightingVerificationController>(reflection).Single();
            Camera camera = controller.CaptureCamera;
            var example = new Fixture.ExampleScene(cameras, pipeline, camera.transform.position,
                camera.transform.rotation, camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
            foreach (MeshRenderer mesh in Fixture.Find<MeshRenderer>(reflection))
                example.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale,
                    preserveProbeUsage: true);
            foreach (Light light in Fixture.Find<Light>(reflection))
                example.AddLight(light, light.transform.position, light.transform.rotation);
            foreach (ReflectionProbe source in new[] { controller.BakedProbe, controller.OverlapProbe })
            {
                if (source == null) throw new IOException("反射プローブの設定が見つかりません。");
                example.AddReferenceProbe(BakeSharedReflection(source, pipeline, $"{generated}/{source.name}.exr"));
            }
            RenderSettings.reflectionIntensity = 1;
            return example.Save("Lighting_OverlappingReflectionProbes", "Overlapping reflection probes",
                "Compare the reflections on the spheres with different roughness.",
                "粗さの違う球に、周囲の色がどのように映るか見比べてください。",
                "All three columns sample the same baked reflection cubemaps.",
                "3列とも同じベイク済みキューブマップから反射色を計算します。",
                requireGpuImageParity: true);
        }

        internal static void EnableReflectionProbeOptions(UniversalRenderPipelineAsset pipeline)
        {
            using var pipelineSettings = new SerializedObject(pipeline);
            pipelineSettings.FindProperty("m_ReflectionProbeBlending").boolValue = true;
            pipelineSettings.FindProperty("m_ReflectionProbeBoxProjection").boolValue = true;
            if (pipelineSettings.ApplyModifiedPropertiesWithoutUndo())
                AssetDatabase.SaveAssetIfDirty(pipeline);
        }

        internal static ReflectionProbe BakeSharedReflection(ReflectionProbe source, RenderPipelineAsset pipeline, string path)
        {
            var owner = new GameObject(source.name);
            owner.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            var probe = owner.AddComponent<ReflectionProbe>();
            EditorUtility.CopySerialized(source, probe);
            // renderDynamicObjects が有効になる Custom で、標準列の非 Static メッシュを焼き込みます。
            probe.mode = ReflectionProbeMode.Custom;
            probe.renderDynamicObjects = true;
            probe.cullingMask = 1 << BasicsComparisonSceneBuilder.StandardLayer;

            OmniVerificationPipelineScope.Enter(pipeline);
            try
            {
                using var compilation = OmniVerificationEditorRoutine.SynchronousShaderCompilation();
                if (!Lightmapping.BakeReflectionProbe(probe, path))
                    throw new IOException("反射プローブをベイクできません。 " + path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }
            finally
            {
                OmniVerificationPipelineScope.Exit();
            }
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (!importer.isReadable || importer.sRGBTexture || importer.textureCompression != TextureImporterCompression.Uncompressed)
            {
                importer.isReadable = true;
                importer.sRGBTexture = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            var cubemap = AssetDatabase.LoadAssetAtPath<Cubemap>(path);
            if (cubemap == null) throw new IOException("キューブマップが見つかりません。 " + path);
            probe.customBakedTexture = cubemap;
            return probe;
        }

        private static string BuildLightmap(SceneAsset cameras, RenderPipelineAsset pipeline, string lighting, string generated)
        {
            Scene source = EditorSceneManager.OpenScene($"{lighting}/Lightmaps.unity", OpenSceneMode.Single);
            LightingSettings settings = Lightmapping.lightingSettings;
            var sky = RenderSettings.ambientSkyColor;
            var equator = RenderSettings.ambientEquatorColor;
            var ground = RenderSettings.ambientGroundColor;
            float intensity = RenderSettings.ambientIntensity;
            var camera = Fixture.Find<Camera>(source).Single(item => item.name == "Standard Lighting Verification Camera");
            // 標準の部屋で一度焼き、対数の部屋は同じライトマップとプローブを参照します。
            var scene = new Fixture.ExampleScene(cameras, pipeline, camera.transform.position, camera.transform.rotation,
                camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane,
                logarithmicOffset: new Vector3(80f, 0, 0));
            Lightmapping.lightingSettings = settings;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = sky;
            RenderSettings.ambientEquatorColor = equator;
            RenderSettings.ambientGroundColor = ground;
            RenderSettings.ambientIntensity = intensity;
            var controller = Fixture.Find<LightingVerificationController>(source).Single();
            foreach (MeshRenderer mesh in Fixture.Find<MeshRenderer>(source))
                scene.AddBakedMesh(mesh, bakeIntoLightmap: mesh != controller.StandardWitness);
            Light originalLight = Fixture.Find<Light>(source).Single();
            var bakeLight = new GameObject(originalLight.name).AddComponent<Light>();
            bakeLight.transform.SetPositionAndRotation(originalLight.transform.position, originalLight.transform.rotation);
            EditorUtility.CopySerialized(originalLight, bakeLight);
            bakeLight.cullingMask = (1 << BasicsComparisonSceneBuilder.StandardLayer) | (1 << BasicsComparisonSceneBuilder.OmniLayer);
            bakeLight.lightmapBakeType = LightmapBakeType.Baked;
            LightProbeGroup original = Fixture.Find<LightProbeGroup>(source).Single();
            Transform pose = original.transform;
            GameObject owner = scene.MakeObject(false, original.name, pose.position, pose.rotation, pose.lossyScale);
            owner.AddComponent<LightProbeGroup>().probePositions = original.probePositions;
            string path = scene.Save(LightmapExampleName, "Lightmaps and light probes",
                "Compare the bounced colour on the floor and the lighting of the movable sphere.",
                "床に回り込む色と、ライトプローブで照らす球の陰影を見比べてください。",
                "Both GPU columns read the same bake. CPU shows room geometry.",
                "標準と対数は同じベイクを使用。CPU の見本は部屋の形。");
            EditorSceneManager.CloseScene(source, true);
            Scene output = SceneManager.GetSceneByPath(path);
            RenderPipelineAsset previous = QualitySettings.renderPipeline;
            try
            {
                QualitySettings.renderPipeline = pipeline;
                BasicsComparisonSceneBuilder.BakeComparisonLighting(output, path, generated);
            }
            finally
            {
                QualitySettings.renderPipeline = previous;
            }
            return path;
        }
    }
}
