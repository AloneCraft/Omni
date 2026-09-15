using System;
using System.IO;
using Omni.Verification.Ecs;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.VFX;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>共通 Fixture と3つの統合入口 Scene を決定的に生成します。</summary>
    public static class RenderingRegressionSceneBuilder
    {
        public const string Root = "Assets/OmniVerification";
        public const string Scenes = Root + "/Scenes";
        public const string Generated = Root + "/Generated";
        public const string RuntimeScene = Scenes + "/Omni_RenderingRegression.unity";
        public const string EditorScene = Scenes + "/Omni_EditorSceneView.unity";
        public const string PerformanceScene = Scenes + "/Omni_Performance.unity";
        public const string FixturePrefab = Generated + "/Prefabs/RenderingRegressionFixture.prefab";
        public const string PanelSettingsPath = Generated + "/UI/RenderingRegressionPanelSettings.asset";
        public const string EcsMaterialPath = Generated + "/Materials/RenderingRegression_ECS_BRG.mat";
        public const string TerrainDataPath = Generated + "/Geometry/RenderingRegressionTerrain.asset";
        public const string SkinnedMeshPath = Generated + "/Geometry/RenderingRegressionSkinnedMesh.asset";
        private const string LegacyD01 = Scenes + "/D01_HugeTriangleAndCrossing.unity";

        private static readonly VfxTemplate[] VfxTemplates =
        {
            new("VFX_Quad", "Packages/com.unity.visualeffectgraph/Editor/Templates/Simple_Burst.vfx", "Quad", false),
            new("VFX_Mesh", "Packages/com.unity.visualeffectgraph/Samples~/VFXLearningTemplates/VFX/MultipleOutputs.vfx", "Mesh", false),
            new("VFX_Strip", "Packages/com.unity.visualeffectgraph/Samples~/VFXLearningTemplates/VFX/StripProperties.vfx", "Strip", false),
            new("VFX_ShaderGraph", "Packages/com.unity.visualeffectgraph/Samples~/VFXLearningTemplates/VFX/TriggerEventCollide.vfx", "ShaderGraph", true),
            new("VFX_LitDecal", "Packages/com.unity.visualeffectgraph/Samples~/VFXLearningTemplates/VFX/DecalParticles.vfx", "URP Lit Decal", false),
        };

        [MenuItem("Tools/Omni/Verification/Build Rendering Regression")]
        public static string BuildAll()
        {
            EnsureFolders();
            MigrateD01PreservingGuid();
            string legacyResult = DepthVerificationSceneBuilder.BuildAll();
            PanelSettings panel = CreatePanelSettings();
            TerrainData terrainData = CreateTerrainData();
            Mesh skinnedMesh = CreateSkinnedMesh();
            GameObject fixture = CreateFixturePrefab(terrainData, skinnedMesh);
            Material ecsMaterial = CreateEcsMaterial();
            VisualEffectAsset[] vfxAssets = CopyVfxFixtures();

            AugmentRuntimeScene(panel, fixture, ecsMaterial, vfxAssets);
            BuildStandaloneScene(EditorScene, "Omni Editor Scene View", panel, fixture,
                includeEcs: false, ecsMaterial: null, includeVfx: false, vfxAssets: null);
            BuildStandaloneScene(PerformanceScene, "Omni Performance", panel, fixture,
                includeEcs: true, ecsMaterial: ecsMaterial, includeVfx: true, vfxAssets: vfxAssets);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return legacyResult + "; built integrated Runtime/Editor/Performance scenes; " +
                "D01 GUID preserved; D02-D04 retained pending visual acceptance.";
        }

        private static void MigrateD01PreservingGuid()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(RuntimeScene) != null)
            {
                return;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(LegacyD01) == null)
            {
                throw new FileNotFoundException("D01 source scene was not found.", LegacyD01);
            }

            string error = AssetDatabase.MoveAsset(LegacyD01, RuntimeScene);
            if (!string.IsNullOrEmpty(error))
            {
                throw new IOException("Could not migrate D01 while preserving GUID: " + error);
            }
        }

        private static GameObject CreateFixturePrefab(TerrainData terrainData, Mesh skinnedMesh)
        {
            var root = new GameObject("RenderingRegressionFixture");
            try
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(
                    Generated + "/Materials/Cyan_Current.mat");
                CreatePrimitive(root.transform, PrimitiveType.Sphere, "Reference Sphere D", new Vector3(-1.5f, 0f, 0f), material);
                GameObject box = CreatePrimitive(root.transform, PrimitiveType.Cube, "Reference Box max edge D", new Vector3(1.5f, 0f, 0f), material);
                box.transform.localScale = new Vector3(1f, 0.5f, 0.75f);
                CreatePrimitive(root.transform, PrimitiveType.Quad, "Alpha Clip Surface", new Vector3(0f, 1.8f, 1f), material);

                var particleOwner = new GameObject("Particle System Fixture");
                particleOwner.transform.SetParent(root.transform, false);
                ParticleSystem particle = particleOwner.AddComponent<ParticleSystem>();
                ParticleSystem.MainModule main = particle.main;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                particleOwner.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;

                var skinnedOwner = new GameObject("Skinned Mesh Fixture");
                skinnedOwner.transform.SetParent(root.transform, false);
                skinnedOwner.transform.localPosition = new Vector3(0f, 3f, 0f);
                var bone = new GameObject("Bone");
                bone.transform.SetParent(skinnedOwner.transform, false);
                SkinnedMeshRenderer skinned = skinnedOwner.AddComponent<SkinnedMeshRenderer>();
                skinned.sharedMesh = skinnedMesh;
                skinned.sharedMaterial = material;
                skinned.rootBone = bone.transform;
                skinned.bones = new[] { bone.transform };
                skinned.localBounds = skinnedMesh.bounds;

                GameObject terrainOwner = Terrain.CreateTerrainGameObject(terrainData);
                terrainOwner.name = "Terrain Fixture";
                terrainOwner.transform.SetParent(root.transform, false);
                terrainOwner.transform.localPosition = new Vector3(-4f, -1.25f, -2f);
                Terrain terrain = terrainOwner.GetComponent<Terrain>();
                terrain.drawInstanced = true;
                terrain.allowAutoConnect = false;

                return PrefabUtility.SaveAsPrefabAsset(root, FixturePrefab);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static TerrainData CreateTerrainData()
        {
            TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            if (data == null)
            {
                data = new TerrainData { name = "Rendering Regression Terrain" };
                data.heightmapResolution = 33;
                AssetDatabase.CreateAsset(data, TerrainDataPath);
            }

            data.size = new Vector3(8f, 2f, 8f);
            data.SetHeights(0, 0, new float[33, 33]);
            EditorUtility.SetDirty(data);
            return data;
        }

        private static Mesh CreateSkinnedMesh()
        {
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(SkinnedMeshPath);
            if (mesh == null)
            {
                mesh = new Mesh { name = "Rendering Regression Skinned Quad" };
                AssetDatabase.CreateAsset(mesh, SkinnedMeshPath);
            }

            mesh.Clear();
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
            };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.boneWeights = new[]
            {
                SingleBoneWeight(), SingleBoneWeight(), SingleBoneWeight(), SingleBoneWeight(),
            };
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private static BoneWeight SingleBoneWeight() => new()
        {
            boneIndex0 = 0,
            weight0 = 1f,
        };

        private static GameObject CreatePrimitive(
            Transform parent, PrimitiveType type, string name, Vector3 position, Material material)
        {
            GameObject owner = GameObject.CreatePrimitive(type);
            owner.name = name;
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = position;
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            owner.GetComponent<Renderer>().sharedMaterial = material;
            return owner;
        }

        private static PanelSettings CreatePanelSettings()
        {
            PanelSettings settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<PanelSettings>();
                settings.name = "Rendering Regression Panel Settings";
                AssetDatabase.CreateAsset(settings, PanelSettingsPath);
            }
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(settings);
            return settings;
        }

        private static Material CreateEcsMaterial()
        {
            Shader shader = Shader.Find("Omni/Verification/ECS BRG");
            if (shader == null)
            {
                throw new InvalidOperationException("ECS BRG verification shader is not imported.");
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(EcsMaterialPath);
            if (material == null)
            {
                material = new Material(shader) { name = "RenderingRegression ECS BRG" };
                AssetDatabase.CreateAsset(material, EcsMaterialPath);
            }
            material.shader = shader;
            material.enableInstancing = true;
            material.SetColor("_BaseColor", new Color(0.2f, 0.75f, 1f, 1f));
            EditorUtility.SetDirty(material);
            return material;
        }

        private static VisualEffectAsset[] CopyVfxFixtures()
        {
            var assets = new VisualEffectAsset[VfxTemplates.Length];
            for (int index = 0; index < VfxTemplates.Length; index++)
            {
                VfxTemplate template = VfxTemplates[index];
                string destination = Generated + "/VFX/" + template.Name + ".vfx";
                if (AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(destination) == null)
                {
                    FileUtil.CopyFileOrDirectory(template.Source, destination);
                    AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
                }
                assets[index] = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(destination);
                CreateVfxProfile(template, destination, assets[index]);
            }
            return assets;
        }

        private static void CreateVfxProfile(
            VfxTemplate template, string assetPath, VisualEffectAsset asset)
        {
            string path = Generated + "/Profiles/" + template.Name + ".asset";
            RenderingRegressionVfxProfile profile =
                AssetDatabase.LoadAssetAtPath<RenderingRegressionVfxProfile>(path);
            if (profile == null)
            {
                // 旧版は複数の ScriptableObject を一つの .cs に宣言していたため、
                // m_Script が解決できない生成 asset になっていました。生成物だけを置換します。
                if (AssetDatabase.LoadMainAssetAtPath(path) != null)
                {
                    AssetDatabase.DeleteAsset(path);
                }
                profile = ScriptableObject.CreateInstance<RenderingRegressionVfxProfile>();
                AssetDatabase.CreateAsset(profile, path);
            }
            profile.profileId = template.Name;
            profile.description = "Actual .vfx fixture copied from installed VFX Graph 17.5 package: " + assetPath;
            profile.visualEffectAsset = asset;
            profile.outputKind = template.Output;
            profile.shaderGraphOutput = template.ShaderGraph;
            profile.requiresPreviousHistory = true;
            profile.features = FeatureForOutput(template.Output);
            EditorUtility.SetDirty(profile);
        }

        private static RenderingRegressionFeature FeatureForOutput(string output) => output switch
        {
            "Quad" => RenderingRegressionFeature.VfxQuad,
            "Mesh" => RenderingRegressionFeature.VfxMesh,
            "Strip" => RenderingRegressionFeature.VfxStrip,
            "URP Lit Decal" => RenderingRegressionFeature.VfxDecal,
            _ => RenderingRegressionFeature.Geometry,
        };

        private static void AugmentRuntimeScene(
            PanelSettings panel, GameObject fixture, Material ecsMaterial, VisualEffectAsset[] vfxAssets)
        {
            Scene scene = EditorSceneManager.OpenScene(RuntimeScene, OpenSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                Camera camera = FindMainCamera(scene) ?? CreateCamera(null);
                GameObject root = new GameObject("Integrated Regression Harness");
                SceneManager.MoveGameObjectToScene(root, scene);
                AddHarness(root.transform, camera, panel, fixture, true, ecsMaterial, true, vfxAssets);
                AddLightingFixtures(root.transform);
                EditorSceneManager.SaveScene(scene, RuntimeScene);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void BuildStandaloneScene(
            string path,
            string rootName,
            PanelSettings panel,
            GameObject fixture,
            bool includeEcs,
            Material ecsMaterial,
            bool includeVfx,
            VisualEffectAsset[] vfxAssets)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                GameObject root = new GameObject(rootName);
                Camera camera = CreateCamera(root.transform);
                AddHarness(root.transform, camera, panel, fixture, includeEcs, ecsMaterial, includeVfx, vfxAssets);
                AddLightingFixtures(root.transform);
                EditorSceneManager.SaveScene(scene, path);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void AddHarness(
            Transform parent,
            Camera camera,
            PanelSettings panel,
            GameObject fixture,
            bool includeEcs,
            Material ecsMaterial,
            bool includeVfx,
            VisualEffectAsset[] vfxAssets)
        {
            GameObject fixtureInstance = (GameObject)PrefabUtility.InstantiatePrefab(fixture);
            fixtureInstance.transform.SetParent(parent, false);
            fixtureInstance.transform.localPosition = new Vector3(0f, 0f, 8f);

            var controllerOwner = new GameObject("Rendering Regression Controller");
            controllerOwner.transform.SetParent(parent, false);
            UIDocument document = controllerOwner.AddComponent<UIDocument>();
            document.panelSettings = panel;
            RenderingRegressionRuntimeController controller =
                controllerOwner.AddComponent<RenderingRegressionRuntimeController>();

            if (includeEcs)
            {
                var ecsOwner = new GameObject("ECS System to Omni BRG (not Entities Graphics)");
                ecsOwner.transform.SetParent(parent, false);
                RenderingRegressionEcsBrgDriver driver =
                    ecsOwner.AddComponent<RenderingRegressionEcsBrgDriver>();
                driver.Configure(controller, Resources.GetBuiltinResource<Mesh>("Cube.fbx"),
                    ecsMaterial, new[] { camera });
            }

            GameObject ecsRoot = includeEcs
                ? parent.Find("ECS System to Omni BRG (not Entities Graphics)")?.gameObject
                : null;

            GameObject vfxRootObject = null;
            if (includeVfx && vfxAssets != null)
            {
                var vfxRoot = new GameObject("Actual VFX Graph Fixtures");
                vfxRoot.transform.SetParent(parent, false);
                vfxRootObject = vfxRoot;
                var effects = new VisualEffect[vfxAssets.Length];
                for (int index = 0; index < vfxAssets.Length; index++)
                {
                    var owner = new GameObject(VfxTemplates[index].Name);
                    owner.transform.SetParent(vfxRoot.transform, false);
                    owner.transform.localPosition = new Vector3((index - 2) * 2f, 2f, 10f);
                    VisualEffect effect = owner.AddComponent<VisualEffect>();
                    effect.visualEffectAsset = vfxAssets[index];
                    effect.pause = true;
                    effects[index] = effect;
                }
                RenderingRegressionEcsVfxBridge bridge =
                    vfxRoot.AddComponent<RenderingRegressionEcsVfxBridge>();
                bridge.Configure(controller, effects);
            }

            controller.ConfigureExecutionRoots(fixtureInstance, ecsRoot, vfxRootObject);
        }

        private static Camera CreateCamera(Transform parent)
        {
            var owner = new GameObject("Regression Camera");
            if (parent != null) owner.transform.SetParent(parent, false);
            owner.tag = "MainCamera";
            owner.transform.localPosition = new Vector3(0f, 1f, -8f);
            var camera = owner.AddComponent<Camera>();
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100000f;
            camera.fieldOfView = 60f;
            RadialCamera radial = owner.AddComponent<RadialCamera>();
            radial.mode = RadialMode.ThresholdLinearLog;
            radial.linearRadius = 10f;
            radial.autoRadialScale = true;
            radial.SetIdentityViewScale();
            return camera;
        }

        private static Camera FindMainCamera(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Camera camera in root.GetComponentsInChildren<Camera>(true))
                if (camera.CompareTag("MainCamera")) return camera;
            return null;
        }

        private static void AddLightingFixtures(Transform parent)
        {
            CreateLight(parent, "Directional", LightType.Directional, new Vector3(0f, 3f, 0f), 100f);
            CreateLight(parent, "Point range boundary", LightType.Point, new Vector3(-3f, 1f, 8f), 6f);
            CreateLight(parent, "Spot range boundary", LightType.Spot, new Vector3(3f, 2f, 5f), 12f);

            var decalOwner = new GameObject("URP Decal Projector Fixture");
            decalOwner.transform.SetParent(parent, false);
            decalOwner.transform.localPosition = new Vector3(0f, 2f, 8f);
            DecalProjector decal = decalOwner.AddComponent<DecalProjector>();
            decal.size = new Vector3(4f, 4f, 6f);
        }

        private static void CreateLight(
            Transform parent, string name, LightType type, Vector3 position, float range)
        {
            var owner = new GameObject(name + " Light");
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = position;
            owner.transform.localRotation = Quaternion.Euler(40f, -25f, 0f);
            Light light = owner.AddComponent<Light>();
            light.type = type;
            light.range = range;
            light.intensity = type == LightType.Directional ? 1.2f : 1200f;
            light.shadows = LightShadows.Soft;
        }

        private static void EnsureFolders()
        {
            EnsureFolder(Root);
            EnsureFolder(Scenes);
            EnsureFolder(Generated);
            EnsureFolder(Generated + "/Prefabs");
            EnsureFolder(Generated + "/Materials");
            EnsureFolder(Generated + "/Geometry");
            EnsureFolder(Generated + "/Profiles");
            EnsureFolder(Generated + "/UI");
            EnsureFolder(Generated + "/VFX");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        private readonly struct VfxTemplate
        {
            public VfxTemplate(string name, string source, string output, bool shaderGraph)
            {
                Name = name;
                Source = source;
                Output = output;
                ShaderGraph = shaderGraph;
            }
            public string Name { get; }
            public string Source { get; }
            public string Output { get; }
            public bool ShaderGraph { get; }
        }
    }
}
