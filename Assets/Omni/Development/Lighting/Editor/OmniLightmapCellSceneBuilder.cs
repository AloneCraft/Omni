using System;
using System.Collections.Generic;
using System.IO;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Development.Lighting.Editor
{
    /// <summary>
    /// Lightmap Cell Adapter の検証Sceneを生成・ベイクします（開発段階。Coreは変更しません）。
    /// 各Cellは有限座標に離して置いて一括ベイクし、Logical原点だけを巨大座標へ割り当てます。
    /// </summary>
    public static class OmniLightmapCellSceneBuilder
    {
        public const string Folder = "Assets/Omni/Development/Lighting/Verification";
        public const string ParityScene = Folder + "/LM_Parity.unity";
        public const string HugeScene = Folder + "/LM_HugeBake.unity";
        public const float CellSpacing = 2000f;

        public static readonly string[] ParityOrigins = { "0", "500" };
        public static readonly string[] HugeOrigins =
        {
            "1e9", "1e12", "1000000000000", "1000000004000"
        };

        [MenuItem("Window/Omni Development/Lighting/Build Lightmap Cell Parity Scene")]
        public static void BuildParity() => Build(ParityScene, ParityOrigins, true);

        [MenuItem("Window/Omni Development/Lighting/Build Lightmap Cell Huge Bake Scene")]
        public static void BuildHuge() => Build(HugeScene, HugeOrigins, true);

        public static void Build(string scenePath, string[] logicalXOrigins, bool bake)
        {
            EnsureFolder(Folder);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Lightmapping.lightingSettings = CreateSettings(Folder + "/LM_Settings.lightingsettings");
            Material material = CreateMaterial(Folder + "/LM_Lit.mat");

            var light = new GameObject("Directional Light");
            light.transform.rotation = Quaternion.Euler(42f, -28f, 0f);
            Light l = light.AddComponent<Light>();
            l.type = LightType.Directional;
            l.lightmapBakeType = LightmapBakeType.Baked;
            l.intensity = 1f;
            l.shadows = LightShadows.Soft;

            var adapterOwner = new GameObject("Lightmap Cell Adapter");
            OmniLightmapCellAdapter adapter = adapterOwner.AddComponent<OmniLightmapCellAdapter>();
            var cells = new List<OmniLightmapCellAdapter.Cell>();
            for (int i = 0; i < logicalXOrigins.Length; i++)
                cells.Add(CreateCell(i, logicalXOrigins[i], material));
            adapter.Configure(cells, 5000f, 50f);

            EditorSceneManager.SaveScene(scene, scenePath);
            if (bake)
                Bake(scenePath);
        }

        public static void Bake(string scenePath)
        {
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Lightmapping.lightingSettings = AssetDatabase.LoadAssetAtPath<LightingSettings>(
                Folder + "/LM_Settings.lightingsettings");
            if (!Lightmapping.Bake() || Lightmapping.isRunning)
                throw new InvalidOperationException("Lightmap Cell bake failed: " + scenePath);
            EditorSceneManager.SaveScene(scene);
        }

        private static OmniLightmapCellAdapter.Cell CreateCell(int index, string logicalX, Material material)
        {
            var origin = new GameObject($"Cell {index} Logical Origin");
            Omni.Logical.Transform logical = origin.AddComponent<Omni.Logical.Transform>();
            if (!Omni.Logical.Scalar.TryParse(logicalX, out Omni.Logical.Scalar x) ||
                !logical.SetWorld(
                    new Omni.Logical.Position3(new Omni.Logical.Vector3(
                        x, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero)),
                    Omni.Logical.Quaternion.Identity,
                    Omni.Logical.Vector3.One))
            {
                throw new InvalidOperationException("Could not place cell logical origin: " + logicalX);
            }

            var root = new GameObject($"Cell {index} Finite Bake Space");
            root.transform.position = new Vector3(index * CellSpacing, 0f, 0f);
            var space = origin.AddComponent<OmniLightingSpace>();
            space.Configure(logical, root.transform);

            var renderers = new List<Renderer>
            {
                Create(root.transform, PrimitiveType.Cube, "Floor", new Vector3(0f, -0.1f, 1.4f), new Vector3(8f, 0.2f, 12f), material),
                Create(root.transform, PrimitiveType.Cube, "Wall", new Vector3(0f, 2.2f, 7.5f), new Vector3(8f, 4.6f, 0.2f), material),
                Create(root.transform, PrimitiveType.Cube, "Occluder", new Vector3(0.6f, 1.5f, 2.5f), new Vector3(1.5f, 3f, 1.5f), material)
            };
            return new OmniLightmapCellAdapter.Cell
            {
                name = $"Cell {index}",
                space = space,
                renderers = renderers.ToArray()
            };
        }

        private static Renderer Create(
            Transform parent, PrimitiveType type, string name,
            Vector3 position, Vector3 scale, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = scale;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI);
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.receiveGI = ReceiveGI.Lightmaps;
            return renderer;
        }

        private static Material CreateMaterial(string path)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null)
                return material;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
            material.SetColor("_BaseColor", new Color(0.8f, 0.78f, 0.7f));
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static LightingSettings CreateSettings(string path)
        {
            LightingSettings settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(path);
            if (settings == null)
            {
                settings = new LightingSettings { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(settings, path);
            }

            settings.bakedGI = true;
            settings.realtimeGI = false;
            settings.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU;
            settings.lightmapResolution = 20f;
            settings.lightmapPadding = 4;
            settings.directSampleCount = 32;
            settings.indirectSampleCount = 64;
            settings.environmentSampleCount = 64;
            settings.ao = false;
            EditorUtility.SetDirty(settings);
            return settings;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
