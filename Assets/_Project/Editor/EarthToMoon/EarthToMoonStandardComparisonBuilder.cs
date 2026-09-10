using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.EarthToMoon.Editor
{
    /// <summary>
    /// BRG・Radial・Logical座標を外した通常Unityレンダラーの70秒帯比較Sceneを生成します。
    /// 元EarthToMoonの近景プリミティブ、視野角、67〜75秒shotを原点近傍に再現します。
    /// </summary>
    internal static class EarthToMoonStandardComparisonBuilder
    {
        internal const string ScenePath =
            "Assets/Scenes/Demo/Earth to Moon/EarthToMoonStandardComparison.unity";
        private const string AssetFolder =
            "Assets/Scenes/Demo/Earth to Moon/StandardComparison";

        [MenuItem("Tools/Omni/Earth to Moon/Build Standard Renderer Comparison")]
        internal static void Build()
        {
            Directory.CreateDirectory(AssetFolder + "/Materials");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("EarthToMoon Standard Renderer Comparison");

            Material ground = CreateMaterial("StandardGround", new Color(0.34f, 0.33f, 0.30f));
            Material rock = CreateMaterial("StandardRock", new Color(0.23f, 0.23f, 0.22f));
            Material white = CreateMaterial("StandardWhite", new Color(0.82f, 0.82f, 0.78f));
            Material dark = CreateMaterial("StandardDark", new Color(0.055f, 0.075f, 0.09f));
            Material amber = CreateMaterial("StandardAmber", new Color(1.0f, 0.38f, 0.04f));
            Material blue = CreateMaterial("StandardBlue", new Color(0.03f, 0.18f, 0.30f));

            EarthToMoonGeometry.Part(
                root.transform,
                "StandardGround",
                PrimitiveType.Cube,
                new Vector3(0f, -0.15f, 0f),
                new Vector3(120f, 0.3f, 120f),
                ground);

            GameObject moon = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            moon.name = "StandardMoon";
            moon.transform.SetParent(root.transform, false);
            moon.transform.localPosition = new Vector3(0f, -1737400f, 0f);
            moon.transform.localScale = Vector3.one * 3474800f;
            Object.DestroyImmediate(moon.GetComponent<Collider>());
            MeshRenderer moonRenderer = moon.GetComponent<MeshRenderer>();
            moonRenderer.sharedMaterial = ground;
            moonRenderer.shadowCastingMode = ShadowCastingMode.Off;
            moonRenderer.receiveShadows = false;

            GameObject facility = EarthToMoonGeometry.Facility(white, dark, amber, blue);
            facility.name = "StandardMoonStation";
            facility.transform.SetParent(root.transform, false);

            var rocks = new GameObject("StandardRockReferences");
            rocks.transform.SetParent(root.transform, false);
            EarthToMoonGeometry.Part(
                rocks.transform,
                "Boulder_2m",
                PrimitiveType.Sphere,
                new Vector3(-5f, 0.45f, -17f),
                new Vector3(2f, 1.1f, 1.6f),
                rock);
            EarthToMoonGeometry.Part(
                rocks.transform,
                "Rock_20cm",
                PrimitiveType.Sphere,
                new Vector3(-3.8f, 0.13f, -17f),
                new Vector3(0.2f, 0.15f, 0.25f),
                white);
            EarthToMoonGeometry.Part(
                rocks.transform,
                "Pebble_2cm",
                PrimitiveType.Sphere,
                new Vector3(-3.4f, 0.06f, -17f),
                new Vector3(0.02f, 0.02f, 0.02f),
                white);
            EarthToMoonGeometry.Part(
                rocks.transform,
                "ScaleBar_1m",
                PrimitiveType.Cube,
                new Vector3(-4.1f, 0.08f, -17.4f),
                new Vector3(1f, 0.025f, 0.06f),
                amber);

            var lightObject = new GameObject("Sunlight");
            lightObject.transform.SetParent(root.transform, false);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.6f;
            light.color = new Color(1f, 0.94f, 0.84f);
            light.shadows = LightShadows.None;
            light.transform.rotation = Quaternion.Euler(28f, -40f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.055f, 0.065f, 0.08f);
            RenderSettings.fog = false;
            Material starfield = AssetDatabase.LoadAssetAtPath<Material>(
                EarthToMoonBuilder.Folder + "/Materials/Starfield.mat");
            if (starfield == null)
            {
                throw new System.InvalidOperationException(
                    "EarthToMoonのProcedural Starfieldが見つかりません。先にLunar Gateを生成してください。");
            }
            RenderSettings.skybox = starfield;

            var cameraObject = new GameObject("Standard Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(root.transform, false);
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.backgroundColor = new Color(0.34f, 0.33f, 0.30f);
            camera.fieldOfView = 48f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 8000000f;
            var additional = cameraObject.AddComponent<UniversalAdditionalCameraData>();
            additional.SetRenderer(0);
            additional.renderPostProcessing = false;
            additional.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cameraObject.AddComponent<AudioListener>();
            var path = cameraObject.AddComponent<EarthToMoonStandardComparisonPath>();
            path.Configure(camera);
            cameraObject.AddComponent<EarthToMoonStandardComparisonCapture>();

            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        private static Material CreateMaterial(string name, Color color)
        {
            string path = AssetFolder + "/Materials/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null)
                {
                    throw new System.InvalidOperationException(
                        "Universal Render Pipeline/Lit shader could not be found.");
                }

                material = new Material(shader)
                {
                    name = name,
                };
                AssetDatabase.CreateAsset(material, path);
            }

            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.18f);
            material.SetFloat("_Metallic", 0f);
            material.DisableKeyword("_NORMALMAP");
            material.DisableKeyword("_EMISSION");
            EditorUtility.SetDirty(material);
            return material;
        }
    }
}
