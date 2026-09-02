using System;
using System.Globalization;
using Omni.Core;
using Omni.Editor.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor
{
    /// <summary>
    /// Scene View操作契約を、単純な通常RendererからGalaxy代表構成まで一段ずつ検証する
    /// 恒久テストScene群を生成します。元Scene・元Material・Shaderは変更しません。
    /// </summary>
    public static class OmniInteractionTestSceneBuilder
    {
        public const string SceneDirectory =
            "Assets/_Project/Scenes/OmniInteractionStages";
        public const string MaterialDirectory =
            "Assets/_Project/Materials/OmniInteractionStages";

        public static readonly string[] ScenePaths =
        {
            SceneDirectory + "/S00_StandardPrimitive.unity",
            SceneDirectory + "/S01_LogicalNear.unity",
            SceneDirectory + "/S02_LogicalFarRadial.unity",
            SceneDirectory + "/S03_BoundaryComposition.unity",
            SceneDirectory + "/S04_CachedPopulation.unity",
            SceneDirectory + "/S05_GalaxyRepresentativeBrg.unity",
        };

        private static readonly Color[] Palette =
        {
            new(1.00f, 0.08f, 0.72f, 1.0f),
            new(0.25f, 0.55f, 1.00f, 1.0f),
            new(1.00f, 0.38f, 0.22f, 1.0f),
            new(0.25f, 0.90f, 0.45f, 1.0f),
            new(1.00f, 0.78f, 0.20f, 1.0f),
        };

        public static string BuildAll()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            string reopenPath = Array.IndexOf(ScenePaths, activeScene.path) >= 0
                ? activeScene.path
                : string.Empty;
            bool replaceLoadedStage = !string.IsNullOrEmpty(reopenPath);

            try
            {
            EnsureFolder(SceneDirectory);
            EnsureFolder(MaterialDirectory);
            Material[] materials = CreateMaterials();

            BuildScene(0, materials, BuildStandardPrimitive, replaceLoadedStage);
            BuildScene(1, materials, BuildLogicalNear, replaceLoadedStage);
            BuildScene(2, materials, BuildLogicalFarRadial, replaceLoadedStage);
            BuildScene(3, materials, BuildBoundaryComposition, replaceLoadedStage);
            BuildScene(4, materials, BuildCachedPopulation, replaceLoadedStage);
            BuildScene(5, materials, BuildGalaxyRepresentative, replaceLoadedStage);

            AssetDatabase.SaveAssets();
            return $"Built {ScenePaths.Length} staged interaction scenes under {SceneDirectory}.";
            }
            finally
            {
                if (!string.IsNullOrEmpty(reopenPath))
                {
                    EditorSceneManager.OpenScene(reopenPath, OpenSceneMode.Single);
                }
            }
        }

        [MenuItem("Omni/Tests/Build Interaction Stage Scenes")]
        private static void BuildAllFromMenu()
        {
            Debug.Log("[Omni] " + BuildAll());
        }

        private static void BuildScene(
            int index,
            Material[] materials,
            Action<Scene, Transform, Material[]> populate,
            bool replaceActive)
        {
            Scene previous = SceneManager.GetActiveScene();
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene,
                replaceActive ? NewSceneMode.Single : NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                var rig = new GameObject("OmniInteractionTestRig");
                rig.transform.SetParent(null);
                new GameObject($"Stage_{index:00}_Contract").transform.SetParent(
                    rig.transform, false);
                CreateDeterministicLight(rig.transform);
                populate(scene, rig.transform, materials);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene, ScenePaths[index]))
                {
                    throw new InvalidOperationException(
                        "Failed to save staged interaction scene: " + ScenePaths[index]);
                }
            }
            finally
            {
                if (!replaceActive && scene.IsValid() && scene.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }

                if (previous.IsValid() && previous.isLoaded)
                {
                    SceneManager.SetActiveScene(previous);
                }
            }
        }

        private static void BuildStandardPrimitive(
            Scene scene, Transform rig, Material[] materials)
        {
            new GameObject("Expected_Standard_NoCache").transform.SetParent(rig, false);
            CreateCamera("Main Camera", rig, new Vector3(0, 0, -10), Quaternion.identity, false);
            CreateStandardSphere("Moon", rig, new Vector3(0, 0, 10), 2.0f, materials[0]);
        }

        private static void BuildLogicalNear(
            Scene scene, Transform rig, Material[] materials)
        {
            new GameObject("Expected_Logical_NoCache").transform.SetParent(rig, false);
            CreateCamera("Main Camera", rig, new Vector3(0, 0, -10), Quaternion.identity, false);
            CreateLogicalSphere("Moon", rig, "0", "0", "10", "2", materials[0]);
        }

        private static void BuildLogicalFarRadial(
            Scene scene, Transform rig, Material[] materials)
        {
            new GameObject("Expected_RadialLegacy_NoCache").transform.SetParent(rig, false);
            CreateCamera("Main Camera", rig, Vector3.zero, Quaternion.identity, true);
            CreateLogicalSphere("Moon", rig, "0", "0", "1e12", "1e9", materials[0]);
        }

        private static void BuildBoundaryComposition(
            Scene scene, Transform rig, Material[] materials)
        {
            new GameObject("Expected_RadialBoundary_DepthBlend").transform.SetParent(rig, false);
            CreateCamera("Main Camera", rig, Vector3.zero, Quaternion.identity, true);
            CreateCamera(
                "Outside Camera", rig, new Vector3(0, 0, 30000),
                Quaternion.Euler(0, 180, 0), true);
            var unityReferences = new GameObject("UnityBoundaryReferences");
            GameObject unityForeground = CreateStandardSphere(
                "UnityForegroundProbe", unityReferences.transform,
                new Vector3(-2500, 0, 5000),
                1000.0f, materials[3]);
            unityForeground.layer = InteractionStageBoundaryLayers.UnityForeground;
            GameObject unityMoon = CreateStandardSphere(
                "UnityMoon", unityReferences.transform, new Vector3(0, 0, 20000),
                2000.0f, materials[0]);
            unityMoon.layer = InteractionStageBoundaryLayers.UnityMoon;
            GameObject foreground = CreateLogicalSphere(
                "ForegroundProbe", rig, "-2500", "0", "5000", "1000", materials[3]);
            foreground.layer = InteractionStageBoundaryLayers.RadialForeground;
            GameObject moon = CreateLogicalSphere(
                "Moon", rig, "0", "0", "20000", "2000", materials[0]);
            moon.layer = InteractionStageBoundaryLayers.RadialMoon;
            GameObject outside = CreateLogicalSphere(
                "OutsideProbe", rig, "2500", "0", "-20000", "2000", materials[2]);
            outside.layer = InteractionStageBoundaryLayers.RadialOutside;
        }

        private static void BuildCachedPopulation(
            Scene scene, Transform rig, Material[] materials)
        {
            new GameObject("Expected_RadialLegacy_CacheEnabled").transform.SetParent(rig, false);
            CreateCamera("Main Camera", rig, Vector3.zero, Quaternion.identity, true);
            CreateLogicalSphere("Moon", rig, "0", "0", "1e8", "1e6", materials[0]);

            var population = new GameObject("Population");
            population.transform.SetParent(rig, false);
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    int index = y * 8 + x;
                    string px = ((x - 3.5) * 2.5e5).ToString("R", CultureInfo.InvariantCulture);
                    string py = ((y - 3.5) * 2.5e5).ToString("R", CultureInfo.InvariantCulture);
                    string pz = (1.0e7 + index * 1.0e6).ToString("R", CultureInfo.InvariantCulture);
                    CreateLogicalSphere(
                        $"CachedBody_{index:00}", population.transform,
                        px, py, pz, "1e5", materials[index % materials.Length]);
                }
            }
        }

        private static void BuildGalaxyRepresentative(
            Scene scene, Transform rig, Material[] materials)
        {
            new GameObject("Expected_RadialBRG_CacheEnabled").transform.SetParent(rig, false);
            CreateCamera("Main Camera", rig, Vector3.zero, Quaternion.identity, true);

            var universe = new GameObject("Universe");
            universe.transform.SetParent(rig, false);
            var lineup = new GameObject("Lineup");
            lineup.transform.SetParent(universe.transform, false);

            string[] names =
            {
                "Moon", "Mercury", "Mars", "Venus", "Earth",
                "Neptune", "Uranus", "Saturn", "Jupiter", "Sun",
            };
            string[] distances =
            {
                "1e8", "2e9", "5e9", "1e10", "2e10",
                "5e10", "1e11", "2e11", "5e11", "1e12",
            };
            string[] radii =
            {
                "1.7e6", "2.4e6", "3.4e6", "6.0e6", "6.4e6",
                "2.5e7", "2.5e7", "5.8e7", "7.0e7", "7.0e8",
            };

            for (int i = 0; i < names.Length; i++)
            {
                CreateLogicalSphere(
                    names[i], lineup.transform, "0", "0", distances[i], radii[i],
                    materials[i % materials.Length]);
            }

            var stars = new GameObject("RepresentativeStars");
            stars.transform.SetParent(universe.transform, false);
            for (int i = 0; i < 24; i++)
            {
                double angle = i * Math.PI * 2.0 / 24.0;
                string px = (Math.Cos(angle) * 2.0e12).ToString("R", CultureInfo.InvariantCulture);
                string py = (Math.Sin(angle) * 2.0e12).ToString("R", CultureInfo.InvariantCulture);
                string pz = (2.5e12 + i * 1.0e10).ToString("R", CultureInfo.InvariantCulture);
                CreateLogicalSphere(
                    $"Star_{i:00}", stars.transform, px, py, pz, "2e9", materials[4]);
            }
        }

        private static Camera CreateCamera(
            string name, Transform parent, Vector3 position, Quaternion rotation, bool radial)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            owner.transform.SetPositionAndRotation(position, rotation);
            if (name == "Main Camera")
            {
                owner.tag = "MainCamera";
            }

            Camera camera = owner.AddComponent<Camera>();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 100000.0f;
            if (radial)
            {
                RadialCamera radialCamera = RadialCamera.GetOrAdd(camera);
                radialCamera.mode = RadialMode.ThresholdLinearLog;
                radialCamera.linearRadius = 100.0f;
                radialCamera.SetIdentityViewScale();
            }

            return camera;
        }

        private static void CreateDeterministicLight(Transform parent)
        {
            var owner = new GameObject("Stage Directional Light");
            owner.transform.SetParent(parent, false);
            owner.transform.rotation = Quaternion.identity;
            Light light = owner.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = 1.5f;
            light.shadows = LightShadows.None;
        }

        private static GameObject CreateStandardSphere(
            string name, Transform parent, Vector3 position, float diameter, Material material)
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = name;
            sphere.transform.SetParent(parent, false);
            sphere.transform.position = position;
            sphere.transform.localScale = Vector3.one * diameter;
            sphere.GetComponent<Renderer>().sharedMaterial = material;
            return sphere;
        }

        private static GameObject CreateLogicalSphere(
            string name,
            Transform parent,
            string x,
            string y,
            string z,
            string diameter,
            Material material)
        {
            EnsureLogicalAncestry(parent);
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = name;
            sphere.transform.SetParent(parent, false);
            sphere.GetComponent<Renderer>().sharedMaterial = material;
            LogicalTransform logical = sphere.AddComponent<LogicalTransform>();
            LogicalScalar scale = Parse(diameter);
            if (!logical.SetWorldLogical(
                    new LogicalPosition3(new LogicalVector3(Parse(x), Parse(y), Parse(z))),
                    LogicalQuaternion.Identity,
                    new LogicalVector3(scale, scale, scale)))
            {
                throw new InvalidOperationException("Failed to set logical pose for " + name);
            }

            return sphere;
        }

        /// <summary>
        /// LogicalTransformは祖先もLogicalであることを要求します。Editorの確認ダイアログへ
        /// 暗黙追加を委ねると自動生成が停止するため、ルートから親まで決定的に作成します。
        /// </summary>
        private static void EnsureLogicalAncestry(Transform owner)
        {
            if (owner == null)
            {
                return;
            }

            EnsureLogicalAncestry(owner.parent);
            if (!owner.TryGetComponent(out LogicalTransform _))
            {
                owner.gameObject.AddComponent<LogicalTransform>();
            }
        }

        private static Material[] CreateMaterials()
        {
            // S01-S04はLegacy Radial経路そのものを検証するfixtureです。
            // URP/LitのままではBRG sidecarだけが描画でき、Legacy段階が名前だけになるため、
            // 標準表示とRadial表示の両方を持つOmni shaderを正本にします。
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            if (shader == null)
            {
                throw new InvalidOperationException("Omni/RadialGlobalLit shader was not found.");
            }

            var materials = new Material[Palette.Length];
            for (int i = 0; i < Palette.Length; i++)
            {
                string path = $"{MaterialDirectory}/StageColor_{i:00}.mat";
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    material = new Material(shader) { name = $"StageColor_{i:00}" };
                    AssetDatabase.CreateAsset(material, path);
                }

                material.shader = shader;
                material.SetColor("_BaseColor", Palette[i]);
                // 実GPU画像の対象色をScene Viewの照明・Skybox状態から独立させます。
                // ID Pickerだけが通り本カラーが空だった回帰を、固有色画素で判別します。
                material.SetColor("_EmissionColor", Palette[i] * 0.65f);
                material.SetKeyword(new LocalKeyword(shader, "_EMISSION"), true);
                EditorUtility.SetDirty(material);
                materials[i] = material;
            }

            AssetDatabase.SaveAssets();
            return materials;
        }

        private static LogicalScalar Parse(string value)
        {
            if (!LogicalScalar.TryParse(value, out LogicalScalar result))
            {
                throw new FormatException("Invalid LogicalScalar: " + value);
            }

            return result;
        }

        private static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }
    }
}
