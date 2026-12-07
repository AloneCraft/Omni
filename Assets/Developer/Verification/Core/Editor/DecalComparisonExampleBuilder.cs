using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Omni.Verification.Reference;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using Fixture = Omni.Verification.Editor.ShaderComparisonExampleBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>同じ床と投影を、標準と対数のカメラから比べます。</summary>
    public static class DecalComparisonExampleBuilder
    {
        private static readonly (string Source, string Output, string Title, string English, string Japanese)[] s_Scenes =
        {
            ("Fixtures/RenderingCoverage/Decal", "Decal_ProjectedChecker", "Decal projection", "Compare the projected checkerboard and its outer edge.", "投影された市松模様と、その端の位置を見比べてください。"),
            ($"{DecalVerificationSceneBuilder.FragmentCoverageFolder}/DecalAO", "Decal_AmbientOcclusion", "Decal ambient occlusion", "Compare the ambient occlusion inside the projected area.", "投影された範囲の暗くなる部分を見比べてください。"),
            ($"{DecalVerificationSceneBuilder.FragmentCoverageFolder}/DecalMAOS", "Decal_MetallicAndSmoothness", "Decal material properties", "Compare the highlights inside and outside the projected area.", "投影範囲の内側と外側で、ハイライトの見え方を比べてください。"),
            ($"{DecalVerificationSceneBuilder.FragmentCoverageFolder}/DecalNormalBlend", "Decal_NormalBlend", "Decal normal blend", "Compare the shading from the blended surface and decal normals.", "面の法線と Decal の法線が混ざる部分の陰影を見比べてください。"),
            ($"{DecalVerificationSceneBuilder.FragmentCoverageFolder}/DecalNormalReplace", "Decal_NormalReplace", "Decal normal replacement", "Compare the direction of shading where the decal replaces the surface normals.", "面の法線が Decal の法線に置き換わった部分の陰影を見比べてください。"),
        };

        public static string Build()
        {
            SceneSetup[] previous = DistanceComparisonSceneBuilder.RequireCleanEditMode();
            SceneAsset cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            if (cameras == null) throw new IOException("3Cameras.unity が見つかりません。");
            var paths = new List<string>();
            try
            {
                var pipeline = CreatePipeline();
                foreach (var (sourceName, output, title, english, japanese) in s_Scenes)
                {
                    string sourcePath = OmniProductPaths.Combine($"Verification/{sourceName}.unity");
                    Scene source = EditorSceneManager.OpenScene(sourcePath, OpenSceneMode.Single);
                    Camera camera = Fixture.Find<Camera>(source).Single();
                    var scene = new Fixture.ExampleScene(cameras, pipeline, camera.transform.position,
                        camera.transform.rotation, camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
                    foreach (MeshRenderer mesh in Fixture.Find<MeshRenderer>(source))
                        scene.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale);
                    foreach (Light light in Fixture.Find<Light>(source))
                        scene.AddLight(light, light.transform.position, light.transform.rotation);
                    bool projectChecker = output == "Decal_ProjectedChecker";
                    foreach (DecalProjector projector in Fixture.Find<DecalProjector>(source))
                        AddProjector(scene, projector, projector.material,
                            projectChecker ? null : ReadConstantChannels(projector.material));
                    paths.Add(scene.Save(output, title, english, japanese,
                        projectChecker ? "All three columns show the projected checkerboard."
                            : "The CPU applies the decal channels inside the projection volume.",
                        projectChecker ? "標準・対数・CPU で、市松模様の投影を比較します。"
                            : "CPU も投影範囲内に Decal の材質値を適用します。",
                        requireDepthTexture: true, referenceProjectDecalColor: true,
                        requireGpuImageParity: true, requireCpuImageParity: true));
                }
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return string.Join("\n", paths);
        }

        private static (Vector4 Normal, Vector4 Maos) ReadConstantChannels(Material material)
        {
            string path = AssetDatabase.GetAssetPath(material.shader);
            using var input = File.OpenText(path);
            using var reader = new JsonTextReader(input) { SupportMultipleContent = true };
            var objects = new List<JObject>();
            while (reader.Read()) objects.Add(JObject.Load(reader));
            var byId = objects.ToDictionary(obj => obj.Value<string>("m_ObjectId"));
            JObject graph = objects[0];
            JToken settings = objects.Single(obj => obj["m_DecalData"] != null)["m_DecalData"];
            if (settings.Value<bool>("affectsAlbedo") || settings.Value<bool>("affectsEmission"))
                throw new InvalidDataException("CPU の一定値の Decal に未対応の色または発光があります。 " + path);

            JToken ReadValue(string name)
            {
                JObject block = objects.Single(obj => obj.Value<string>("m_Name") == "SurfaceDescription." + name);
                string blockId = block.Value<string>("m_ObjectId");
                JToken edge = graph["m_Edges"].SingleOrDefault(item =>
                    (string)item["m_InputSlot"]["m_Node"]["m_Id"] == blockId);
                if (edge == null) return byId[(string)block["m_Slots"][0]["m_Id"]]["m_Value"];
                JObject source = byId[(string)edge["m_OutputSlot"]["m_Node"]["m_Id"]];
                if (source.Value<string>("m_Type") == "UnityEditor.ShaderGraph.Vector3Node" &&
                    graph["m_Edges"].All(item => (string)item["m_InputSlot"]["m_Node"]["m_Id"] != source.Value<string>("m_ObjectId")))
                    return source["m_Value"];
                throw new InvalidDataException($"一定値の {name} を読み出せません。{path}");
            }

            Vector4 normal = Vector4.zero, maos = Vector4.zero;
            if (settings.Value<bool>("affectsNormal"))
            {
                JToken value = ReadValue("NormalTS");
                normal = new Vector4(value.Value<float>("x"), value.Value<float>("y"), value.Value<float>("z"),
                    (float)ReadValue("NormalAlpha"));
            }
            if (settings.Value<bool>("affectsMAOS"))
                maos = new Vector4((float)ReadValue("Metallic"), (float)ReadValue("Occlusion"),
                    (float)ReadValue("Smoothness"), (float)ReadValue("MAOSAlpha"));
            return (normal, maos);
        }

        internal static void AddProjector(Fixture.ExampleScene scene, DecalProjector projector, Material material,
            (Vector4 Normal, Vector4 Maos)? reference = null)
        {
            Transform pose = projector.transform;
            foreach (bool logarithmic in new[] { false, true })
            {
                GameObject owner = scene.MakeObject(logarithmic, projector.name, pose.position, pose.rotation, pose.lossyScale);
                var clone = owner.AddComponent<DecalProjector>();
                EditorUtility.CopySerialized(projector, clone);
                clone.material = material;
                if (logarithmic && reference is { } channels)
                    owner.AddComponent<OmniReferenceDecalSurface>().Configure(channels.Normal, channels.Maos);
            }
        }

        internal static UniversalRenderPipelineAsset CreatePipeline()
        {
            string generated = RenderingRegressionSceneBuilder.Generated + "/DecalExamples";
            D05.EnsureFolder(generated);
            var pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(generated, "Decal",
                RenderingMode.Forward);
            var renderer = (UniversalRendererData)pipeline.rendererDataList[0];
            string path = AssetDatabase.GetAssetPath(renderer);
            ScriptableRendererFeature decal = RenderingRegressionSceneBuilder.EnsureFeature(renderer, path,
                typeof(DecalRendererFeature), "Decal Renderer Feature");
            using var feature = new SerializedObject(decal);
            feature.FindProperty("m_Settings.technique").intValue = 1; // DBuffer
            feature.FindProperty("m_Settings.maxDrawDistance").floatValue = 1000f;
            feature.FindProperty("m_Settings.decalLayers").boolValue = true;
            feature.FindProperty("m_Settings.dBufferSettings.surfaceData").intValue = 2; // Albedo, normal, MAOS
            feature.ApplyModifiedPropertiesWithoutUndo();
            RenderingRegressionSceneBuilder.SetFeatures(renderer, path, decal);
            AssetDatabase.SaveAssets();
            return pipeline;
        }
    }
}
