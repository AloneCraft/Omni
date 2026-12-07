using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// D01～D04を決定的に再生成します。既存のLogDepthVerificationと製品アセットは変更しません。
    /// </summary>
    public static class DepthVerificationSceneBuilder
    {
        public static readonly string Root = OmniProductPaths.Combine("Verification");
        internal const string SceneFolderRelative = "Verification/Fixtures/Depth";
        public static readonly string ScenesFolder = OmniProductPaths.Combine(SceneFolderRelative);
        public static readonly string GeneratedFolder = Root + "/Generated";
        public static readonly string D01Path = Root + "/Hub.unity";
        public static readonly string D02Path = ScenesFolder + "/D02_EyePlaneStraddling.unity";
        public static readonly string D03Path = ScenesFolder + "/D03_DepthPrimingPasses.unity";
        public static readonly string D04Path = ScenesFolder + "/D04_HugeFloorLimit.unity";

        private const int DebugLayer = 2;
        private static readonly int[] SubdivisionValues = { 1, 8, 32, 128 };

        /// <summary>4つの検証Sceneと参照Material、Meshを再生成します。</summary>
        public static string BuildAll()
        {
            EnsureFolders();
            Shader historyShader = Shader.Find("Hidden/OmniVerification/DepthHistory");
            Shader currentShader = Shader.Find("Omni/RadialGlobalLit");
            Shader debugShader = Shader.Find("Hidden/OmniVerification/DebugLines");
            if (historyShader == null || currentShader == null || debugShader == null)
            {
                throw new InvalidOperationException(
                    "Verification shaders are not imported: history=" + (historyShader != null) +
                    ", current=" + (currentShader != null) + ", debug=" + (debugShader != null));
            }

            Material[] debugMaterials = CreateDebugMaterials(debugShader);
            MaterialLibrary materials = CreateTargetMaterials(historyShader, currentShader);
            BuildD01(materials, debugMaterials);
            BuildD02(materials, debugMaterials);
            BuildD03(materials, debugMaterials);
            BuildD04(materials, debugMaterials);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return "Built D01-D04 under " + ScenesFolder;
        }

        private static void BuildD01(MaterialLibrary materials, Material[] debugMaterials)
        {
            BuildScene(D01Path, "D01", new Vector3(0f, 0f, -60f), 150f,
                (fixtures, controller) =>
                {
                    CreateTarget(
                        fixtures,
                        "Huge single triangle",
                        CreateTriangleMesh(
                            "D01_HugeTriangle",
                            new Vector3(-42f, -24f, 45f),
                            new Vector3(-18f, 28f, 180f),
                            new Vector3(4f, -24f, 45f)),
                        Vector3.zero,
                        Quaternion.identity,
                        materials.Cyan,
                        0,
                        12);

                    CreateTarget(
                        fixtures,
                        "Crossing red +35",
                        CreateSubdividedQuadMesh("D01_CrossingRed", 1, 12f, 7f),
                        new Vector3(26f, 0f, 55f),
                        Quaternion.Euler(0f, 35f, 0f),
                        materials.Red,
                        10,
                        12);
                    CreateTarget(
                        fixtures,
                        "Crossing blue -35",
                        CreateSubdividedQuadMesh("D01_CrossingBlue", 1, 12f, 7f),
                        new Vector3(26f, 0f, 55f),
                        Quaternion.Euler(0f, -35f, 0f),
                        materials.Blue,
                        20,
                        12);

                    CreateTarget(fixtures, "Layer 1 red", CreateSubdividedQuadMesh(
                            "D01_Layer1", 1, 5f, 5f), new Vector3(0f, 0f, 20f),
                        Quaternion.identity, materials.Red, 30, 12);
                    CreateTarget(fixtures, "Layer 2 green", CreateSubdividedQuadMesh(
                            "D01_Layer2", 1, 7f, 7f), new Vector3(0f, 0f, 30f),
                        Quaternion.identity, materials.Green, 40, 12);
                    CreateTarget(fixtures, "Layer 3 blue", CreateSubdividedQuadMesh(
                            "D01_Layer3", 1, 9f, 9f), new Vector3(0f, 0f, 40f),
                        Quaternion.identity, materials.Blue, 50, 12);
                }, debugMaterials);
        }

        private static void BuildD02(MaterialLibrary materials, Material[] debugMaterials)
        {
            BuildScene(D02Path, "D02", Vector3.zero, 166f,
                (fixtures, controller) =>
                {
                    CreateTarget(
                        fixtures,
                        "Eye plane crossing +35",
                        CreateSubdividedQuadMesh("D02_EyePositive", 1, 10f, 7f),
                        new Vector3(-1.5f, 0f, 0.5f),
                        Quaternion.Euler(0f, 35f, 0f),
                        materials.Red,
                        10,
                        12);
                    CreateTarget(
                        fixtures,
                        "Eye plane crossing -35",
                        CreateSubdividedQuadMesh("D02_EyeNegative", 1, 10f, 7f),
                        new Vector3(1.5f, 0f, 0.5f),
                        Quaternion.Euler(0f, -35f, 0f),
                        materials.Blue,
                        20,
                        12);
                    CreateTarget(
                        fixtures,
                        "Front-only green camera witness",
                        CreateSubdividedQuadMesh("D02_FrontWitness", 1, 1.5f, 1f),
                        new Vector3(0f, -3f, 6f),
                        Quaternion.identity,
                        materials.Green,
                        30,
                        12);
                    controller.SetConfiguration(
                        DepthVerificationStage.PositiveRadialScaleCurrent,
                        DepthVerificationCurveCondition.RadialSmoothLog,
                        1,
                        false);
                }, debugMaterials);
        }

        private static void BuildD03(MaterialLibrary materials, Material[] debugMaterials)
        {
            BuildScene(D03Path, "D03", new Vector3(0f, 0f, -20f), 100f,
                (fixtures, controller) =>
                {
                    CreateTarget(
                        fixtures,
                        "Depth prepass front cyan",
                        CreateSubdividedQuadMesh("D03_Front", 1, 18f, 12f),
                        new Vector3(0f, 0f, 30f),
                        Quaternion.Euler(0f, 24f, 0f),
                        materials.Cyan,
                        10,
                        12);
                    CreateTarget(
                        fixtures,
                        "Depth prepass back red",
                        CreateSubdividedQuadMesh("D03_Back", 1, 18f, 12f),
                        new Vector3(0f, 0f, 30.01f),
                        Quaternion.Euler(0f, -24f, 0f),
                        materials.Red,
                        20,
                        12);
                }, debugMaterials);
        }

        private static void BuildD04(MaterialLibrary materials, Material[] debugMaterials)
        {
            BuildScene(D04Path, "D04", Vector3.zero, 1800f,
                (fixtures, controller) =>
                {
                    foreach (int subdivisions in SubdivisionValues)
                    {
                        var group = new GameObject("Grid " + subdivisions + "x" + subdivisions);
                        group.transform.SetParent(fixtures, false);
                        group.AddComponent<DepthVerificationSubdivisionGroup>()
                            .Configure(subdivisions);
                        Mesh mesh = CreateSubdividedQuadMesh(
                            "D04_Grid_" + subdivisions,
                            subdivisions,
                            1200f,
                            1200f);
                        CreateTarget(
                            group.transform,
                            "Front cyan separation 0.00m",
                            mesh,
                            new Vector3(0f, 0f, 20f),
                            Quaternion.identity,
                            materials.Cyan,
                            10,
                            subdivisions == 1 ? 12 : 96);
                        CreateTarget(
                            group.transform,
                            "Back red separation 0.01m",
                            mesh,
                            new Vector3(0f, 0f, 20.01f),
                            Quaternion.identity,
                            materials.Red,
                            20,
                            subdivisions == 1 ? 12 : 96);
                    }

                    // 既定は最も細かい分割。1×1の巨大な2三角形は、対数描画では頂点の写像で崩れて何も映らない（既知の制約）。
                    // 撮影は全ての分割値を順に調べるので、既定値は撮影に影響しない。
                    controller.SetConfiguration(
                        DepthVerificationStage.PositiveRadialScaleCurrent,
                        DepthVerificationCurveCondition.RadialSmoothLog,
                        SubdivisionValues[SubdivisionValues.Length - 1],
                        false);
                }, debugMaterials);
        }

        private static void BuildScene(
            string path,
            string id,
            Vector3 cameraPosition,
            float observationExtent,
            Action<Transform, DepthVerificationController> populate,
            Material[] debugMaterials)
        {
            Scene original = SceneManager.GetActiveScene();
            bool replaceUntitledTestScene = string.IsNullOrEmpty(original.path);
            bool replaceLoadedTarget = string.Equals(
                original.path,
                path,
                StringComparison.OrdinalIgnoreCase);
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene,
                replaceUntitledTestScene || replaceLoadedTarget
                    ? NewSceneMode.Single
                    : NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                var root = new GameObject(id + " Depth Verification");
                var controllerOwner = new GameObject("Verification Controller");
                controllerOwner.transform.SetParent(root.transform, false);
                var fixtures = new GameObject("Fixtures");
                fixtures.transform.SetParent(root.transform, false);
                var visualization = new GameObject("Scene View Visualization (layer 2)");
                visualization.layer = DebugLayer;
                visualization.transform.SetParent(root.transform, false);

                Camera camera = CreateReferenceCamera(root.transform, cameraPosition);
                RadialCamera radial = camera.gameObject.AddComponent<RadialCamera>();
                radial.SetIdentityViewScale();

                OmniVerificationSceneControlsEditorUtility.Install(camera);
                Transform[] presets = CreateViewPresets(
                    root.transform, camera, observationExtent);
                var controller = controllerOwner.AddComponent<DepthVerificationController>();
                controller.Configure(
                    id,
                    camera,
                    radial,
                    fixtures.transform,
                    visualization.transform,
                    presets,
                    debugMaterials);
                root.AddComponent<DepthVerificationPlayerCapture>().Configure(controller);

                CreateLight(root.transform);
                populate(fixtures.transform, controller);
                controller.ApplyConfiguration();
                if (!EditorSceneManager.SaveScene(scene, path))
                {
                    throw new IOException("Could not save verification scene: " + path);
                }
            }
            finally
            {
                if (!replaceUntitledTestScene &&
                    !replaceLoadedTarget &&
                    original.IsValid() &&
                    original.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                    SceneManager.SetActiveScene(original);
                }
                else
                {
                    Scene holdingScene = EditorSceneManager.NewScene(
                        NewSceneSetup.EmptyScene,
                        NewSceneMode.Additive);
                    SceneManager.SetActiveScene(holdingScene);
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        private static Camera CreateReferenceCamera(Transform parent, Vector3 position)
        {
            var owner = new GameObject("Reference Camera");
            owner.tag = "MainCamera";
            owner.transform.SetParent(parent, false);
            owner.transform.SetPositionAndRotation(position, Quaternion.identity);
            var camera = owner.AddComponent<Camera>();
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100000f;
            camera.fieldOfView = 60f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.025f, 0.035f, 0.06f, 1f);
            camera.cullingMask &= ~(1 << DebugLayer);
            return camera;
        }

        private static Transform[] CreateViewPresets(
            Transform parent,
            Camera reference,
            float extent)
        {
            var root = new GameObject("Observer Presets");
            root.transform.SetParent(parent, false);
            var result = new Transform[4];
            result[0] = CreatePreset(root.transform, "Reference", reference.transform.position,
                reference.transform.rotation);
            result[1] = CreateLookPreset(root.transform, "Front",
                reference.transform.position - Vector3.forward * Mathf.Max(8f, extent * 0.15f),
                Vector3.forward * Mathf.Max(1f, extent * 0.05f));
            result[2] = CreateLookPreset(root.transform, "Side",
                new Vector3(extent, extent * 0.35f, -extent * 0.45f),
                Vector3.forward * Mathf.Max(1f, extent * 0.05f));
            result[3] = CreateLookPreset(root.transform, "Oblique",
                new Vector3(-extent * 0.75f, extent * 0.55f, -extent * 0.55f),
                Vector3.forward * Mathf.Max(1f, extent * 0.05f));
            return result;
        }

        private static Transform CreatePreset(
            Transform parent,
            string name,
            Vector3 position,
            Quaternion rotation)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            owner.transform.SetPositionAndRotation(position, rotation);
            return owner.transform;
        }

        private static Transform CreateLookPreset(
            Transform parent,
            string name,
            Vector3 position,
            Vector3 target)
        {
            return CreatePreset(
                parent,
                name,
                position,
                Quaternion.LookRotation((target - position).normalized, Vector3.up));
        }

        private static void CreateLight(Transform parent)
        {
            var owner = new GameObject("Directional Light");
            owner.transform.SetParent(parent, false);
            owner.transform.rotation = Quaternion.Euler(35f, -25f, 0f);
            Light light = owner.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.6f;
        }

        private static GameObject CreateTarget(
            Transform parent,
            string name,
            Mesh mesh,
            Vector3 position,
            Quaternion rotation,
            Material[] materials,
            int orderBias,
            int maximumEdges)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            owner.transform.SetPositionAndRotation(position, rotation);
            MeshFilter filter = owner.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
            owner.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
            renderer.sharedMaterial = materials[(int)DepthVerificationStage.PositiveRadialScaleCurrent];
            owner.AddComponent<DepthVerificationTarget>().Configure(renderer, materials, orderBias);
            owner.AddComponent<DepthVerificationMeshMarker>().Configure(filter, maximumEdges);
            return owner;
        }

        private static Mesh CreateTriangleMesh(
            string name,
            Vector3 a,
            Vector3 b,
            Vector3 c)
        {
            return SaveMesh(name, new[] { a, b, c }, new[] { 0, 1, 2 });
        }

        private static Mesh CreateSubdividedQuadMesh(
            string name,
            int subdivisions,
            float extentX,
            float extentY)
        {
            int width = subdivisions + 1;
            var vertices = new Vector3[width * width];
            var triangles = new int[subdivisions * subdivisions * 6];
            for (int y = 0; y < width; y++)
            for (int x = 0; x < width; x++)
            {
                vertices[y * width + x] = new Vector3(
                    Mathf.Lerp(-extentX, extentX, x / (float)subdivisions),
                    Mathf.Lerp(-extentY, extentY, y / (float)subdivisions),
                    0f);
            }

            int triangle = 0;
            for (int y = 0; y < subdivisions; y++)
            for (int x = 0; x < subdivisions; x++)
            {
                int bottomLeft = y * width + x;
                int bottomRight = bottomLeft + 1;
                int topLeft = bottomLeft + width;
                int topRight = topLeft + 1;
                triangles[triangle++] = bottomLeft;
                triangles[triangle++] = topRight;
                triangles[triangle++] = bottomRight;
                triangles[triangle++] = bottomLeft;
                triangles[triangle++] = topLeft;
                triangles[triangle++] = topRight;
            }
            return SaveMesh(name, vertices, triangles);
        }

        private static Mesh SaveMesh(string name, Vector3[] vertices, int[] triangles)
        {
            string path = GeneratedFolder + "/Meshes/" + name + ".asset";
            var generated = new Mesh { name = name, vertices = vertices, triangles = triangles };
            var normals = new Vector3[vertices.Length];
            for (int index = 0; index < normals.Length; index++)
            {
                normals[index] = Vector3.back;
            }
            generated.normals = normals;
            generated.RecalculateBounds();
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }

            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static MaterialLibrary CreateTargetMaterials(
            Shader historyShader,
            Shader currentShader)
        {
            return new MaterialLibrary
            {
                Red = CreateStageMaterials("Red", new Color(0.95f, 0.08f, 0.04f, 1f), historyShader, currentShader),
                Green = CreateStageMaterials("Green", new Color(0.05f, 0.9f, 0.12f, 1f), historyShader, currentShader),
                Blue = CreateStageMaterials("Blue", new Color(0.05f, 0.18f, 1f, 1f), historyShader, currentShader),
                Cyan = CreateStageMaterials("Cyan", new Color(0.05f, 0.95f, 1f, 1f), historyShader, currentShader),
            };
        }

        private static Material[] CreateStageMaterials(
            string colorName,
            Color color,
            Shader historyShader,
            Shader currentShader)
        {
            var materials = new Material[4];
            for (int stage = 0; stage < 3; stage++)
            {
                materials[stage] = CreateMaterial(
                    colorName + "_History_" + stage,
                    historyShader,
                    color,
                    stage);
            }
            materials[3] = CreateMaterial(colorName + "_Current", currentShader, color, -1);
            return materials;
        }

        private static Material[] CreateDebugMaterials(Shader shader)
        {
            return new[]
            {
                CreateMaterial("Debug_Original_Cyan", shader, new Color(0f, 1f, 1f, 0.95f), -1),
                CreateMaterial("Debug_Warped_Orange", shader, new Color(1f, 0.4f, 0f, 0.95f), -1),
                CreateMaterial("Debug_Sampled_Magenta", shader, new Color(1f, 0f, 0.8f, 0.95f), -1),
                CreateMaterial("Debug_Connections_Gray", shader, new Color(0.65f, 0.65f, 0.65f, 0.6f), -1),
            };
        }

        private static Material CreateMaterial(
            string name,
            Shader shader,
            Color color,
            int historyMode)
        {
            string path = GeneratedFolder + "/Materials/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            else
            {
                material.shader = shader;
            }

            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", color);
            }
            if (material.HasProperty("_Cull"))
            {
                material.SetFloat("_Cull", 0f);
            }
            if (material.HasProperty("_EmissionColor"))
            {
                material.SetColor("_EmissionColor", color);
                material.EnableKeyword("_EMISSION");
            }
            if (historyMode >= 0 && material.HasProperty("_VerificationDepthMode"))
            {
                material.SetFloat("_VerificationDepthMode", historyMode);
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void EnsureFolders()
        {
            EnsureFolder(Root);
            EnsureFolder(ScenesFolder);
            EnsureFolder(GeneratedFolder);
            EnsureFolder(GeneratedFolder + "/Materials");
            EnsureFolder(GeneratedFolder + "/Meshes");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string name = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent))
            {
                EnsureFolder(parent);
                AssetDatabase.CreateFolder(parent, name);
            }
        }

        private sealed class MaterialLibrary
        {
            public Material[] Red;
            public Material[] Green;
            public Material[] Blue;
            public Material[] Cyan;
        }
    }
}
