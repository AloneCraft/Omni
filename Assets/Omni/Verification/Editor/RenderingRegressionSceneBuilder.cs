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
using UnityEngine.UIElements;
using UnityEngine.VFX;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>共通 Fixture と3つの統合入口 Scene を決定的に生成します。</summary>
    public static partial class RenderingRegressionSceneBuilder
    {
        public const string Root = "Assets/Omni/Verification";
        public const string Scenes = Root + "/Functions";
        public const string Generated = Root + "/Generated";
        public const string RuntimeScene = Root + "/Hub.unity";
        public const string EditorScene = Scenes + "/Diagnostics/Omni_EditorSceneView.unity";
        public const string IsolationScenes = Scenes + "/Isolation";
        public const string VfxDecalIsolationScene =
            IsolationScenes + "/Omni_Test_VfxDecal.unity";
        public const string ScaleProjectionIsolationScene =
            IsolationScenes + "/Omni_Test_ScaleProjection.unity";
        public const string RenderBuffersIsolationScene =
            IsolationScenes + "/Omni_Test_RenderBuffers.unity";
        public const string EcsVfxHistoryIsolationScene =
            IsolationScenes + "/Omni_Test_EcsVfxHistory.unity";
        public const string FixturePrefab = Generated + "/Prefabs/RenderingRegressionFixture.prefab";
        public const string PanelSettingsPath = Generated + "/UI/RenderingRegressionPanelSettings.asset";
        public const string EcsMaterialPath = Generated + "/Materials/RenderingRegression_ECS_BRG.mat";
        public const string VfxDecalReceiverMaterialPath =
            Generated + "/Materials/RenderingRegression_VFX_DecalReceiver.mat";
        public const string AlphaClipMaterialPath = Generated + "/Materials/RenderingRegression_AlphaClip.mat";
        public const string TransparentRedMaterialPath = Generated + "/Materials/RenderingRegression_TransparentRed.mat";
        public const string TransparentBlueMaterialPath = Generated + "/Materials/RenderingRegression_TransparentBlue.mat";
        public const string DecalMaterialPath = Generated + "/Materials/RenderingRegression_Decal.mat";
        public const string AlphaTexturePath = Generated + "/Materials/RenderingRegression_AlphaMask.asset";
        public const string ForwardRendererPath = Generated + "/Rendering/RenderingRegression_ForwardRenderer.asset";
        public const string ForwardPlusRendererPath = Generated + "/Rendering/RenderingRegression_ForwardPlusRenderer.asset";
        public const string VerificationPipelinePath = Root + "/Settings/OmniVerification_URP.asset";
        public const string TerrainDataPath = Generated + "/Geometry/RenderingRegressionTerrain.asset";
        public const string SkinnedMeshPath = Generated + "/Geometry/RenderingRegressionSkinnedMesh.asset";
        public const string VfxDecalSkinnedMeshPath =
            Generated + "/Geometry/RenderingRegressionVfxDecalSkinnedMesh.asset";
        private const string LegacyD01 = Root + "/Scenes/D01_HugeTriangleAndCrossing.unity";

        private static readonly VfxTemplate[] VfxTemplates =
        {
            new("VFX_Quad", "Packages/com.unity.visualeffectgraph/Editor/Templates/Simple_Burst.vfx", "Quad", false),
            new("VFX_Mesh", "Packages/com.unity.visualeffectgraph/Editor/Templates/Simple_Burst.vfx", "Mesh", false),
            new("VFX_Strip", "Packages/com.unity.visualeffectgraph/Samples~/VFXLearningTemplates/VFX/StripProperties.vfx", "Strip", false),
            new("VFX_ShaderGraph", "Packages/com.unity.visualeffectgraph/Samples~/VFXLearningTemplates/VFX/MultiStripSingleBurst.vfx", "ShaderGraph", true),
            new("VFX_LitDecal", "Packages/com.unity.visualeffectgraph/Samples~/VFXLearningTemplates/VFX/DecalParticles.vfx", "URP Lit Decal", false),
        };

        [MenuItem("Window/Omni Development/Verification/Build Rendering Regression")]
        public static string BuildAll()
        {
            EnsureFolders();
            RenderingRegressionAssetOwnership.Register();
            string ownershipResult =
                RenderingRegressionAssetOwnership.CleanupProductManifestEntries();
            MigrateD01PreservingGuid();
            string legacyResult = DepthVerificationSceneBuilder.BuildAll();
            ValidateDepthMaterialKeywords("depth generation");
            PanelSettings panel = CreatePanelSettings();
            TerrainData terrainData = CreateTerrainData();
            Mesh skinnedMesh = CreateSkinnedMesh();
            CreateVfxDecalSkinnedMesh();
            ValidateDepthMaterialKeywords("geometry generation");
            GameObject fixture = CreateFixturePrefab(terrainData, skinnedMesh);
            ValidateDepthMaterialKeywords("fixture generation");
            Material ecsMaterial = CreateEcsMaterial();
            CreateVerificationRendering();
            VisualEffectAsset[] vfxAssets = CopyVfxFixtures();
            ValidateDepthMaterialKeywords("backend generation");

            AugmentRuntimeScene(panel, fixture, ecsMaterial, vfxAssets);
            // Hub は照明検証の読込口も持つ。作り直しで欠けないよう同じ生成で付け直す。
            LightingVerificationSceneBuilder.AugmentHub();
            ValidateDepthMaterialKeywords("runtime scene");
            BuildStandaloneScene(EditorScene, "Omni Editor Scene View", panel, fixture,
                includeEcs: false, ecsMaterial: null, includeVfx: true, vfxAssets: vfxAssets);
            BuildDevelopmentScenes(panel, fixture, ecsMaterial, vfxAssets);
            BuildIsolationScenes(panel, fixture, ecsMaterial, vfxAssets);
            DecalVerificationSceneBuilder.Build();
            ValidateDepthMaterialKeywords("scene generation");
            AssetDatabase.SaveAssets();
            ValidateDepthMaterialKeywords("asset save");
            AssetDatabase.Refresh();
            ValidateDepthMaterialKeywords("asset refresh");
            return legacyResult + "; built integrated Runtime/Editor/Performance scenes and " +
                "four isolation scenes; " + ownershipResult + "; D01 GUID preserved; " +
                "D02-D04 retained pending visual acceptance.";
        }

        // 開発環境だけの Scene（性能計測の Omni_Performance）は Assets/Development 側の partial が作る。
        // 配布パッケージでは実装が無く、呼び出しごと消える。
        static partial void BuildDevelopmentScenes(
            PanelSettings panel,
            GameObject fixture,
            Material ecsMaterial,
            VisualEffectAsset[] vfxAssets);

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
                Material red = AssetDatabase.LoadAssetAtPath<Material>(
                    Generated + "/Materials/Red_Current.mat");
                Material blue = AssetDatabase.LoadAssetAtPath<Material>(
                    Generated + "/Materials/Blue_Current.mat");
                Material alphaClip = CreateAlphaClipMaterial(material);
                ValidateDepthMaterialKeywords("alpha material");
                Material transparentRed = CreateTransparentMaterial(
                    TransparentRedMaterialPath, red);
                ValidateDepthMaterialKeywords("transparent red material");
                Material transparentBlue = CreateTransparentMaterial(
                    TransparentBlueMaterialPath, blue);
                ValidateDepthMaterialKeywords("transparent blue material");
                Material decalMaterial = CreateDecalMaterial();
                ValidateDepthMaterialKeywords("decal material");

                Transform reference = CreateFixtureGroup(root.transform, "ReferenceDiameter");
                CreatePrimitive(reference, PrimitiveType.Sphere, "Reference Sphere D", new Vector3(-1.5f, 0f, 0f), material);
                GameObject box = CreatePrimitive(reference, PrimitiveType.Cube, "Reference Box max edge D", new Vector3(1.5f, 0f, 0f), material);
                box.transform.localScale = new Vector3(1f, 0.5f, 0.75f);

                Transform crossing = CreateFixtureGroup(root.transform, "DepthCrossing");
                CreatePrimitive(crossing, PrimitiveType.Quad, "Depth Front", new Vector3(-0.2f, 0f, 0f), red)
                    .transform.localRotation = Quaternion.Euler(0f, 18f, 0f);
                CreatePrimitive(crossing, PrimitiveType.Quad, "Depth Back", new Vector3(0.2f, 0f, 0.1f), blue)
                    .transform.localRotation = Quaternion.Euler(0f, -18f, 0f);
                CreateDepthTargetIdLight(crossing);

                Transform hugeTriangle = CreateFixtureGroup(root.transform, "HugeTriangle");
                GameObject huge = CreatePrimitive(hugeTriangle, PrimitiveType.Quad, "Huge planar witness", Vector3.zero, material);
                huge.transform.localScale = new Vector3(8f, 8f, 1f);

                Transform subdivision = CreateFixtureGroup(root.transform, "SubdivisionGrid");
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    GameObject cell = CreatePrimitive(subdivision, PrimitiveType.Quad,
                        $"Grid {x} {y}", new Vector3(x * 0.67f, y * 0.67f, 0f), material);
                    cell.transform.localScale = Vector3.one * 0.64f;
                }

                Transform longPrimitive = CreateFixtureGroup(root.transform, "LongPrimitive");
                GameObject longBox = CreatePrimitive(longPrimitive, PrimitiveType.Cube,
                    "Long Box", Vector3.zero, material);
                longBox.transform.localScale = new Vector3(10f, 0.2f, 0.2f);

                Transform boundary = CreateFixtureGroup(root.transform, "BoundaryPlanes");
                CreatePrimitive(boundary, PrimitiveType.Quad, "Near Boundary", new Vector3(0f, 0f, -0.5f), red);
                CreatePrimitive(boundary, PrimitiveType.Quad, "Far Boundary", new Vector3(0f, 0f, 0.5f), blue);

                Transform ceiling = CreateFixtureGroup(root.transform, "CeilingBeam");
                CreatePrimitive(ceiling, PrimitiveType.Cube, "Patterned Floor", new Vector3(0f, -1f, 0f), material)
                    .transform.localScale = new Vector3(8f, 0.1f, 8f);
                CreatePrimitive(ceiling, PrimitiveType.Cube, "Ceiling", new Vector3(0f, 2f, 0f), material)
                    .transform.localScale = new Vector3(8f, 0.1f, 8f);
                CreatePrimitive(ceiling, PrimitiveType.Cube, "Beam", new Vector3(0f, 1f, 0f), red)
                    .transform.localScale = new Vector3(6f, 0.25f, 0.25f);

                Transform threeLights = CreateFixtureGroup(root.transform, "ThreeLights");
                CreatePrimitive(threeLights, PrimitiveType.Sphere, "Lighting witness", Vector3.zero, material);

                Transform cascade = CreateFixtureGroup(root.transform, "CascadeReceiver");
                CreatePrimitive(cascade, PrimitiveType.Plane, "Cascade receiver", Vector3.zero, material)
                    .transform.localScale = new Vector3(2f, 1f, 2f);

                Transform decal = CreateFixtureGroup(root.transform, "DecalProjector");
                CreatePrimitive(decal, PrimitiveType.Cube, "Decal receiver", Vector3.zero, material)
                    .transform.localScale = new Vector3(4f, 0.2f, 4f);
                var projectorOwner = new GameObject("Regression Decal Projector");
                projectorOwner.transform.SetParent(decal, false);
                projectorOwner.transform.localPosition = new Vector3(0f, 2f, 0f);
                projectorOwner.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                DecalProjector fixtureProjector = projectorOwner.AddComponent<DecalProjector>();
                fixtureProjector.material = decalMaterial;
                fixtureProjector.size = new Vector3(2.5f, 2.5f, 4f);

                Transform buffer = CreateFixtureGroup(root.transform, "BufferWitness");
                CreatePrimitive(buffer, PrimitiveType.Sphere, "Depth and normal witness", Vector3.zero, material);

                Transform alpha = CreateFixtureGroup(root.transform, "AlphaClipSurface");
                CreatePrimitive(alpha, PrimitiveType.Quad, "Alpha Clip Surface", Vector3.zero, alphaClip);

                Transform transparent = CreateFixtureGroup(root.transform, "TransparentLayers");
                CreatePrimitive(transparent, PrimitiveType.Quad, "Transparent Front", new Vector3(-0.25f, 0f, 0f), transparentRed);
                CreatePrimitive(transparent, PrimitiveType.Quad, "Transparent Back", new Vector3(0.25f, 0f, 0.2f), transparentBlue);

                Transform anisotropic = CreateFixtureGroup(root.transform, "AnisotropicSurface");
                GameObject anisotropicBox = CreatePrimitive(anisotropic, PrimitiveType.Cube,
                    "Non-uniform scale witness", Vector3.zero, material);
                anisotropicBox.transform.localScale = new Vector3(2f, 0.35f, 0.8f);
                anisotropicBox.transform.localRotation = Quaternion.Euler(20f, 35f, 15f);

                Transform nearBoundary = CreateFixtureGroup(root.transform, "NearBoundary");
                CreatePrimitive(nearBoundary, PrimitiveType.Quad, "Logical near witness", Vector3.zero, material);

                Transform hierarchy = CreateFixtureGroup(root.transform, "Hierarchy");
                var hierarchyParent = new GameObject("Non-uniform parent");
                hierarchyParent.transform.SetParent(hierarchy, false);
                hierarchyParent.transform.localScale = new Vector3(2f, 0.5f, 1.25f);
                hierarchyParent.transform.localRotation = Quaternion.Euler(10f, 25f, 5f);
                CreatePrimitive(hierarchyParent.transform, PrimitiveType.Cube,
                    "Hierarchy child", new Vector3(1f, 0f, 0f), material);

                Transform rigid = CreateFixtureGroup(root.transform, "RigidMotion");
                CreatePrimitive(rigid, PrimitiveType.Cube, "Rigid motion witness", Vector3.zero, material);

                var particleOwner = new GameObject("Particle System Fixture");
                particleOwner.transform.SetParent(rigid, false);
                ParticleSystem particle = particleOwner.AddComponent<ParticleSystem>();
                ParticleSystem.MainModule main = particle.main;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                particleOwner.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;

                var lineOwner = new GameObject("Line Renderer Fixture");
                lineOwner.transform.SetParent(rigid, false);
                LineRenderer line = lineOwner.AddComponent<LineRenderer>();
                line.sharedMaterial = material;
                line.useWorldSpace = false;
                line.positionCount = 4;
                line.widthMultiplier = 0.08f;
                line.SetPositions(new[]
                {
                    new Vector3(-1.5f, -1f, 0f), new Vector3(-0.5f, 1f, 0.2f),
                    new Vector3(0.5f, -0.5f, -0.2f), new Vector3(1.5f, 1f, 0f),
                });

                var trailOwner = new GameObject("Trail Renderer Fixture");
                trailOwner.transform.SetParent(rigid, false);
                trailOwner.transform.localPosition = new Vector3(0f, -1.5f, 0f);
                TrailRenderer trail = trailOwner.AddComponent<TrailRenderer>();
                trail.sharedMaterial = material;
                trail.time = 2f;
                trail.widthMultiplier = 0.12f;
                trail.minVertexDistance = 0.02f;
                trail.emitting = true;

                var skinnedOwner = new GameObject("Skinned Mesh Fixture");
                skinnedOwner.transform.SetParent(rigid, false);
                skinnedOwner.transform.localPosition = new Vector3(0f, 3f, 0f);
                var bone = new GameObject("Bone");
                bone.transform.SetParent(skinnedOwner.transform, false);
                SkinnedMeshRenderer skinned = skinnedOwner.AddComponent<SkinnedMeshRenderer>();
                skinned.sharedMesh = skinnedMesh;
                skinned.sharedMaterial = material;
                skinned.rootBone = bone.transform;
                skinned.bones = new[] { bone.transform };
                skinned.localBounds = skinnedMesh.bounds;

                Transform ssao = CreateFixtureGroup(root.transform, "SsaoWitness");
                GameObject ssaoFloor = CreatePrimitive(ssao, PrimitiveType.Cube,
                    "SSAO Floor", new Vector3(0f, -1.1f, 0f), material);
                ssaoFloor.transform.localScale = new Vector3(5f, 0.15f, 4f);
                GameObject ssaoWall = CreatePrimitive(ssao, PrimitiveType.Cube,
                    "SSAO Wall", new Vector3(0f, 0.9f, 1.5f), material);
                ssaoWall.transform.localScale = new Vector3(5f, 2f, 0.15f);
                CreatePrimitive(ssao, PrimitiveType.Sphere,
                    "SSAO Occluder", new Vector3(0f, 0f, 0f), material);
                GameObject terrainOwner = Terrain.CreateTerrainGameObject(terrainData);
                terrainOwner.name = "Terrain Fixture";
                terrainOwner.transform.SetParent(ssao, false);
                terrainOwner.transform.localPosition = new Vector3(-4f, -1.25f, -2f);
                Terrain terrain = terrainOwner.GetComponent<Terrain>();
                terrain.drawInstanced = true;
                terrain.allowAutoConnect = false;

                // 初期状態はControllerのCase適用前でも一つだけ見えるようにします。
                for (int index = 0; index < root.transform.childCount; index++)
                {
                    Transform child = root.transform.GetChild(index);
                    child.gameObject.SetActive(child == reference);
                }

                return PrefabUtility.SaveAsPrefabAsset(root, FixturePrefab);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void CreateDepthTargetIdLight(Transform parent)
        {
            var owner = new GameObject("Depth Target ID Light");
            owner.transform.SetParent(parent, false);
            owner.transform.localRotation = Quaternion.identity;
            Light light = owner.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 2f;
            light.shadows = LightShadows.None;
        }

        private static Transform CreateFixtureGroup(Transform parent, string fixtureId)
        {
            var owner = new GameObject("Fixture__" + fixtureId);
            owner.transform.SetParent(parent, false);
            return owner.transform;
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

        private static Mesh CreateVfxDecalSkinnedMesh()
        {
            Mesh source = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            if (source == null)
            {
                throw new InvalidOperationException("Unity built-in Sphere mesh was not found.");
            }

            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(VfxDecalSkinnedMeshPath);
            if (mesh == null)
            {
                mesh = new Mesh { name = "Rendering Regression VFX Decal Skinned Sphere" };
                AssetDatabase.CreateAsset(mesh, VfxDecalSkinnedMeshPath);
            }

            mesh.Clear();
            mesh.vertices = source.vertices;
            mesh.normals = source.normals;
            mesh.uv = source.uv;
            mesh.triangles = source.triangles;
            var weights = new BoneWeight[source.vertexCount];
            for (int index = 0; index < weights.Length; index++)
            {
                weights[index] = SingleBoneWeight();
            }
            mesh.boneWeights = weights;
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

        private static Material CreateAlphaClipMaterial(Material source)
        {
            if (source == null)
            {
                throw new InvalidOperationException("Alpha Clip source material is missing.");
            }
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(AlphaTexturePath);
            if (mask == null)
            {
                mask = new Texture2D(8, 8, TextureFormat.RGBA32, false, true)
                {
                    name = "Rendering Regression Alpha Mask",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Point,
                };
                AssetDatabase.CreateAsset(mask, AlphaTexturePath);
            }
            var pixels = new Color[64];
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                float alpha = (x + y) % 2 == 0 ? 1f : 0f;
                pixels[y * 8 + x] = new Color(1f, 1f, 1f, alpha);
            }
            mask.SetPixels(pixels);
            mask.Apply(false, false);
            EditorUtility.SetDirty(mask);

            Material result = CopyMaterial(AlphaClipMaterialPath, source);
            result.SetTexture("_BaseMap", mask);
            result.SetFloat("_AlphaClip", 1f);
            result.SetFloat("_Cutoff", 0.5f);
            if (result.HasProperty("_AlphaToMask"))
            {
                result.SetFloat("_AlphaToMask", 0f);
            }
            result.EnableKeyword("_ALPHATEST_ON");
            EditorUtility.SetDirty(result);
            return result;
        }

        private static Material CreateTransparentMaterial(string path, Material source)
        {
            if (source == null)
            {
                throw new InvalidOperationException("Transparent source material is missing.");
            }
            Material result = CopyMaterial(path, source);
            result.SetOverrideTag("RenderType", "Transparent");
            result.SetFloat("_Surface", 1f);
            result.SetFloat("_Blend", 0f);
            result.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            result.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            result.SetFloat("_ZWrite", 0f);
            result.renderQueue = (int)RenderQueue.Transparent;
            Color color = result.HasProperty("_BaseColor")
                ? result.GetColor("_BaseColor") : Color.white;
            color.a = 0.5f;
            result.SetColor("_BaseColor", color);
            result.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            EditorUtility.SetDirty(result);
            return result;
        }

        private static Material CreateDecalMaterial()
        {
            const string sourcePath =
                "Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/" +
                "Decals/PaintSplat/PaintSplat_Mat.mat";
            Material source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            if (source == null)
            {
                throw new FileNotFoundException("URP Decal source material is missing.", sourcePath);
            }

            // 保存するfixtureは元のMaterialだけを参照します（Radialの生成物は追跡しない）。
            // Radial版は、Radialへ切り替えるとき（統合切替、またはPlayer buildの準備）にその場で作られます。
            return CopyMaterial(DecalMaterialPath, source);
        }

        private static Material CopyMaterial(string path, Material source)
        {
            string materialName = Path.GetFileNameWithoutExtension(path);
            Material result = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (result == null)
            {
                result = new Material(source) { name = materialName };
                AssetDatabase.CreateAsset(result, path);
            }
            else
            {
                var generated = new Material(source) { name = materialName };
                EditorUtility.CopySerialized(generated, result);
                Object.DestroyImmediate(generated);
            }
            result.name = materialName;
            EditorUtility.SetDirty(result);
            return result;
        }

        /// <summary>
        /// D01-D04の正本Materialが後続のfixture生成によって書き換えられていないことを確認します。
        /// </summary>
        private static void ValidateDepthMaterialKeywords(string stage)
        {
            string[] names = { "Red", "Green", "Blue", "Cyan" };
            for (int index = 0; index < names.Length; index++)
            {
                string path = DepthVerificationSceneBuilder.GeneratedFolder +
                    "/Materials/" + names[index] + "_Current.mat";
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null || material.shader == null ||
                    material.shader.name != "Omni/RadialGlobalLit" ||
                    material.shaderKeywords.Length != 1 ||
                    material.shaderKeywords[0] != "_EMISSION")
                {
                    throw new InvalidOperationException(
                        "Depth verification Material changed during " + stage + ": " + path);
                }
            }
        }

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
            material.EnableKeyword("DOTS_INSTANCING_ON");
            material.SetColor("_BaseColor", new Color(0.2f, 0.75f, 1f, 1f));
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material CreateVfxDecalReceiverMaterial()
        {
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            if (shader == null)
            {
                throw new InvalidOperationException("Omni RadialGlobalLit shader is not imported.");
            }

            Material material =
                AssetDatabase.LoadAssetAtPath<Material>(VfxDecalReceiverMaterialPath);
            if (material == null)
            {
                material = new Material(shader)
                {
                    name = "RenderingRegression VFX Decal Receiver",
                };
                AssetDatabase.CreateAsset(material, VfxDecalReceiverMaterialPath);
            }
            material.shader = shader;
            // 受け面そのものの描画証拠と、VFX Decalによる色差を別々に観測できるよう
            // 黒背景と一致しない固定の低輝度色を使います。
            Color receiverColor = new(0.08f, 0.08f, 0.08f, 1f);
            material.SetColor("_BaseColor", receiverColor);
            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", receiverColor);
            }
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", 0f);
            material.SetFloat("_SpecularHighlights", 0f);
            material.renderQueue = (int)RenderQueue.Geometry;
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>
        /// 回帰用 Renderer 2本と、その2本だけを Renderer List に持つ検証用 URP 資産を作ります。
        /// 開発用ホストの資産（URP 3D Sample 由来）は複製も参照もせず、描画条件の値だけをコードで明示します。
        /// 値は開発用ホストの PC High（主 Renderer と URP 資産）と同じで、これまでの回帰結果と比べられます。
        /// </summary>
        private static UniversalRenderPipelineAsset CreateVerificationRendering()
        {
            EnsureFolder(Generated + "/Rendering");
            EnsureFolder(Root + "/Settings");
            UniversalRendererData forward =
                CreateRendererData(ForwardRendererPath, RenderingMode.Forward);
            UniversalRendererData forwardPlus =
                CreateRendererData(ForwardPlusRendererPath, RenderingMode.ForwardPlus);
            AssetDatabase.SaveAssets();
            return CreateVerificationPipeline(forward, forwardPlus);
        }

        /// <summary>検証用 URP 資産を読み込みます。無ければ生成手順を示して止めます。</summary>
        internal static UniversalRenderPipelineAsset LoadVerificationPipeline()
        {
            UniversalRenderPipelineAsset pipeline =
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(VerificationPipelinePath);
            if (pipeline == null)
            {
                throw new FileNotFoundException(
                    "The verification URP asset is missing. Run Build Rendering Regression first.",
                    VerificationPipelinePath);
            }
            return pipeline;
        }

        /// <summary>
        /// Camera に Play 中だけ検証用 URP 資産へ切り替える部品を付けます。保存する Renderer 番号は既定（-1）とし、
        /// Play 中は検証用資産の中から名前で選びます（<see cref="RenderingRegressionRendererModeSelector"/>）。
        /// </summary>
        internal static void InstallVerificationPipeline(Camera camera)
        {
            if (!camera.TryGetComponent(out OmniVerificationPipelineScope scope))
            {
                scope = camera.gameObject.AddComponent<OmniVerificationPipelineScope>();
            }
            scope.Configure(LoadVerificationPipeline());
            camera.GetUniversalAdditionalCameraData().SetRenderer(-1);
            EditorUtility.SetDirty(scope);
        }

        private static UniversalRendererData CreateRendererData(string path, RenderingMode mode)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            UniversalRendererData fresh = ScriptableObject.CreateInstance<UniversalRendererData>();
            fresh.name = name;
            UniversalRendererData target = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            if (target == null)
            {
                AssetDatabase.CreateAsset(fresh, path);
                target = fresh;
            }
            else
            {
                // GUID を保ったまま中身を作り直す（Scene と開発用ホストの参照を切らない）。
                EditorUtility.CopySerialized(fresh, target);
                Object.DestroyImmediate(fresh);
                target.name = name;
            }

            var serialized = new SerializedObject(target);
            SetSerialized(serialized, "m_RenderingMode", (int)mode);
            SetSerialized(serialized, "m_DepthPrimingMode", 2);
            SetSerialized(serialized, "m_CopyDepthMode", 0);
            SetSerialized(serialized, "m_DepthAttachmentFormat", 0);
            SetSerialized(serialized, "m_DepthTextureFormat", 0);
            SetSerialized(serialized, "m_AccurateGbufferNormals", 0);
            SetSerialized(serialized, "m_IntermediateTextureMode", 0);
            SetSerialized(serialized, "m_ShadowTransparentReceive", 1);
            SetSerialized(serialized, "m_PrepassLayerMask.m_Bits", uint.MaxValue);
            SetSerialized(serialized, "m_OpaqueLayerMask.m_Bits", uint.MaxValue);
            SetSerialized(serialized, "m_TransparentLayerMask.m_Bits", uint.MaxValue);
            serialized.ApplyModifiedPropertiesWithoutUndo();

            ScriptableRendererFeature ssao = EnsureFeature(
                target, path, typeof(ScreenSpaceAmbientOcclusion), "ScreenSpaceAmbientOcclusion");
            var ssaoSerialized = new SerializedObject(ssao);
            SetSerialized(ssaoSerialized, "m_Settings.AOMethod", 0);
            SetSerialized(ssaoSerialized, "m_Settings.Downsample", 0);
            SetSerialized(ssaoSerialized, "m_Settings.AfterOpaque", 0);
            SetSerialized(ssaoSerialized, "m_Settings.Source", 1);
            SetSerialized(ssaoSerialized, "m_Settings.NormalSamples", 1);
            SetSerialized(ssaoSerialized, "m_Settings.Intensity", 0.4f);
            SetSerialized(ssaoSerialized, "m_Settings.DirectLightingStrength", 0.25f);
            SetSerialized(ssaoSerialized, "m_Settings.Radius", 0.3f);
            SetSerialized(ssaoSerialized, "m_Settings.Samples", 1);
            SetSerialized(ssaoSerialized, "m_Settings.BlurQuality", 0);
            SetSerialized(ssaoSerialized, "m_Settings.Falloff", 100f);
            ssaoSerialized.ApplyModifiedPropertiesWithoutUndo();

            ScriptableRendererFeature decal = EnsureFeature(
                target, path, typeof(DecalRendererFeature), "DecalRendererFeature");
            var decalSerialized = new SerializedObject(decal);
            SetSerialized(decalSerialized, "m_Settings.technique", 1);
            SetSerialized(decalSerialized, "m_Settings.maxDrawDistance", 1000f);
            SetSerialized(decalSerialized, "m_Settings.decalLayers", 1);
            SetSerialized(decalSerialized, "m_Settings.dBufferSettings.surfaceData", 2);
            SetSerialized(decalSerialized, "m_Settings.screenSpaceSettings.normalBlend", 0);
            decalSerialized.ApplyModifiedPropertiesWithoutUndo();

            ScriptableRendererFeature auxiliary = EnsureFeature(
                target, path, typeof(RenderingRegressionAuxiliaryBufferFeature),
                "Rendering Regression Auxiliary Buffers");
            SetFeatures(target, path, ssao, decal, auxiliary);
            EditorUtility.SetDirty(target);
            return target;
        }

        private static ScriptableRendererFeature EnsureFeature(
            UniversalRendererData rendererData,
            string rendererAssetPath,
            Type featureType,
            string featureName)
        {
            var feature = (ScriptableRendererFeature)AssetDatabase.LoadAllAssetsAtPath(rendererAssetPath)
                .FirstOrDefault(item => item != null && item.GetType() == featureType);
            if (feature == null)
            {
                feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(featureType);
                AssetDatabase.AddObjectToAsset(feature, rendererData);
            }
            feature.name = featureName;
            feature.SetActive(true);
            EditorUtility.SetDirty(feature);
            return feature;
        }

        // Feature はすべてこの Renderer 資産の sub-asset にし、外部資産の Feature を参照しない。
        private static void SetFeatures(
            UniversalRendererData rendererData,
            string rendererAssetPath,
            params ScriptableRendererFeature[] features)
        {
            foreach (Object subAsset in AssetDatabase.LoadAllAssetsAtPath(rendererAssetPath))
            {
                if (subAsset is ScriptableRendererFeature stale && Array.IndexOf(features, stale) < 0)
                {
                    AssetDatabase.RemoveObjectFromAsset(stale);
                    Object.DestroyImmediate(stale, true);
                }
            }

            rendererData.rendererFeatures.Clear();
            rendererData.rendererFeatures.AddRange(features);
            var serialized = new SerializedObject(rendererData);
            SerializedProperty map = serialized.FindProperty("m_RendererFeatureMap");
            map.ClearArray();
            for (int index = 0; index < features.Length; index++)
            {
                if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                        features[index], out string _, out long localId))
                {
                    throw new InvalidOperationException(
                        "Renderer feature was not saved as a sub-asset: " + features[index].name);
                }
                map.InsertArrayElementAtIndex(index);
                map.GetArrayElementAtIndex(index).longValue = localId;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            rendererData.SetDirty();
        }

        private static UniversalRenderPipelineAsset CreateVerificationPipeline(
            UniversalRendererData forward,
            UniversalRendererData forwardPlus)
        {
            string name = Path.GetFileNameWithoutExtension(VerificationPipelinePath);
            UniversalRenderPipelineAsset fresh = UniversalRenderPipelineAsset.Create(forward);
            fresh.name = name;
            UniversalRenderPipelineAsset pipeline =
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(VerificationPipelinePath);
            if (pipeline == null)
            {
                AssetDatabase.CreateAsset(fresh, VerificationPipelinePath);
                pipeline = fresh;
            }
            else
            {
                EditorUtility.CopySerialized(fresh, pipeline);
                Object.DestroyImmediate(fresh);
                pipeline.name = name;
            }

            var serialized = new SerializedObject(pipeline);
            SerializedProperty list = serialized.FindProperty("m_RendererDataList");
            list.ClearArray();
            list.InsertArrayElementAtIndex(0);
            list.GetArrayElementAtIndex(0).objectReferenceValue = forward;
            list.InsertArrayElementAtIndex(1);
            list.GetArrayElementAtIndex(1).objectReferenceValue = forwardPlus;
            SetSerialized(serialized, "m_DefaultRendererIndex", 0);
            // Volume Profile は持たない（開発用ホストの Volume は URP 3D Sample 由来で配布しない）。
            SetSerialized(serialized, "m_VolumeProfile", null);
            foreach ((string path, object value) in VerificationPipelineSettings)
            {
                SetSerialized(serialized, path, value);
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(pipeline);
            AssetDatabase.SaveAssets();
            return pipeline;
        }

        // 回帰の描画条件。値は開発用ホストの PC High と同じ（影、HDR、追加ライト、反射 Probe など）。
        private static readonly (string Path, object Value)[] VerificationPipelineSettings =
        {
            ("m_RequireDepthTexture", 0),
            ("m_RequireOpaqueTexture", 1),
            ("m_OpaqueDownsampling", 1),
            ("m_SupportsTerrainHoles", 1),
            ("m_SupportsHDR", 1),
            ("m_HDRColorBufferPrecision", 0),
            ("m_MSAA", 1),
            ("m_RenderScale", 1f),
            ("m_UpscalingFilter", 0),
            ("m_EnableLODCrossFade", 1),
            ("m_LODCrossFadeDitheringType", 1),
            ("m_ShEvalMode", 0),
            ("m_LightProbeSystem", 0),
            ("m_MainLightRenderingMode", 1),
            ("m_MainLightShadowsSupported", 1),
            ("m_MainLightShadowmapResolution", 2048),
            ("m_AdditionalLightsRenderingMode", 1),
            ("m_AdditionalLightsPerObjectLimit", 4),
            ("m_AdditionalLightShadowsSupported", 1),
            ("m_AdditionalLightsShadowmapResolution", 2048),
            ("m_AdditionalLightsShadowResolutionTierLow", 256),
            ("m_AdditionalLightsShadowResolutionTierMedium", 512),
            ("m_AdditionalLightsShadowResolutionTierHigh", 1024),
            ("m_ReflectionProbeBlending", 1),
            ("m_ReflectionProbeBoxProjection", 1),
            ("m_ReflectionProbeAtlas", 1),
            ("m_ShadowDistance", 50f),
            ("m_ShadowCascadeCount", 4),
            ("m_Cascade2Split", 0.25f),
            ("m_Cascade3Split", new Vector2(0.1f, 0.3f)),
            ("m_Cascade4Split", new Vector3(0.12299999f, 0.2926f, 0.53599995f)),
            ("m_CascadeBorder", 0.107758604f),
            ("m_ShadowDepthBias", 0.1f),
            ("m_ShadowNormalBias", 0.5f),
            ("m_AnyShadowsSupported", 1),
            ("m_SoftShadowsSupported", 1),
            ("m_ConservativeEnclosingSphere", 1),
            ("m_NumIterationsEnclosingSphere", 64),
            ("m_SoftShadowQuality", 3),
            ("m_AdditionalLightsCookieResolution", 2048),
            ("m_AdditionalLightsCookieFormat", 3),
            ("m_UseSRPBatcher", 1),
            ("m_SupportsDynamicBatching", 0),
            ("m_MixedLightingSupported", 1),
            ("m_SupportsLightCookies", 1),
            ("m_SupportsLightLayers", 1),
            ("m_ColorGradingMode", 0),
            ("m_ColorGradingLutSize", 32),
            ("m_UseFastSRGBLinearConversion", 0),
            ("m_GPUResidentDrawerMode", 0),
        };

        private static void SetSerialized(SerializedObject serialized, string path, object value)
        {
            SerializedProperty property = serialized.FindProperty(path);
            if (property == null)
            {
                throw new InvalidOperationException(
                    "URP no longer exposes the serialized field " + path + " on " +
                    serialized.targetObject.GetType().Name + ".");
            }

            switch (property.propertyType)
            {
                case SerializedPropertyType.Boolean:
                    property.boolValue = Convert.ToInt32(value) != 0;
                    break;
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.Enum:
                case SerializedPropertyType.LayerMask:
                    if (value is uint unsignedValue)
                    {
                        property.uintValue = unsignedValue;
                    }
                    else
                    {
                        property.intValue = Convert.ToInt32(value);
                    }
                    break;
                case SerializedPropertyType.Float:
                    property.floatValue = Convert.ToSingle(value);
                    break;
                case SerializedPropertyType.Vector2:
                    property.vector2Value = (Vector2)value;
                    break;
                case SerializedPropertyType.Vector3:
                    property.vector3Value = (Vector3)value;
                    break;
                case SerializedPropertyType.ObjectReference:
                    property.objectReferenceValue = (Object)value;
                    break;
                default:
                    throw new InvalidOperationException(
                        "Unsupported serialized field type for " + path + ": " + property.propertyType);
            }
        }

        private static VisualEffectAsset[] CopyVfxFixtures()
        {
            CopyVfxShaderGraphDependency(
                "Packages/com.unity.visualeffectgraph/Samples~/VFXLearningTemplates/Shaders/SG_RobotPliers.shadergraph",
                Generated + "/VFX/ShaderGraphs/SG_RobotPliers.shadergraph");
            var assets = new VisualEffectAsset[VfxTemplates.Length];
            for (int index = 0; index < VfxTemplates.Length; index++)
            {
                VfxTemplate template = VfxTemplates[index];
                string destination = Generated + "/VFX/" + template.Name + ".vfx";
                string sourceText = File.ReadAllText(template.Source);
                // 検証用Graphは現在／前フレーム頂点を比較するMotionVectors Passを
                // 必ず生成する。package sampleの既定値(0)を継承するとRadial履歴helperを
                // 注入してもOutput Context自体がMotionVectors描画へ参加しない。
                sourceText = sourceText.Replace(
                    "generateMotionVector: 0",
                    "generateMotionVector: 1");
                if (template.Output is "Quad" or "Mesh")
                {
                    // URP 17.5はVFX object motionをOpaque Outputだけで生成する。
                    // Alphaのpackage sampleをそのまま使うと設定値がtrueでも
                    // VFX_FEATURE_MOTION_VECTORSが定義されずCamera motionへ縮退する。
                    sourceText = sourceText.Replace("blendMode: 1", "blendMode: 3");
                }
                if (template.Output == "Mesh")
                {
                    sourceText = sourceText
                        .Replace(
                            "a0b9e6b9139e58d4c957ec54595da7d3",
                            "7f7a196c2fc0e28498f906f9af84b44f")
                        .Replace("m_Label: Render Quad", "m_Label: Render Mesh");
                }
                string sourceFingerprint = Hash128.Compute(sourceText).ToString();
                string profilePath = Generated + "/Profiles/" + template.Name + ".asset";
                RenderingRegressionVfxProfile existingProfile =
                    AssetDatabase.LoadAssetAtPath<RenderingRegressionVfxProfile>(profilePath);
                string existingText = File.Exists(destination)
                    ? File.ReadAllText(destination)
                    : null;
                bool importedSourceIsCurrent = existingProfile != null &&
                    string.Equals(existingProfile.sourceFingerprint, sourceFingerprint,
                        StringComparison.Ordinal) &&
                    existingText != null;
                // VFX importerはMotionVectors用slotを.vfxへ追記する。そのimport結果を
                // package templateの生textと毎回比較すると、生成のたびにassetを削除して
                // local file IDを作り直す。入力fingerprintが同じ間はimport済みassetを保持する。
                if (!importedSourceIsCurrent &&
                    !string.Equals(existingText, sourceText, StringComparison.Ordinal))
                {
                    ReplaceTextAssetPreservingMeta(destination, sourceText);
                }
                assets[index] = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(destination);
                CreateVfxProfile(
                    template, destination, assets[index], sourceFingerprint);
            }
            return assets;
        }

        private static void ReplaceTextAssetPreservingMeta(string destination, string content)
        {
            string metaPath = destination + ".meta";
            string metaText = File.Exists(metaPath) ? File.ReadAllText(metaPath) : null;
            if (AssetDatabase.LoadMainAssetAtPath(destination) != null)
            {
                if (!AssetDatabase.DeleteAsset(destination))
                {
                    throw new IOException("Could not release generated asset: " + destination);
                }
            }
            File.WriteAllText(
                destination,
                content,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (!string.IsNullOrEmpty(metaText))
            {
                File.WriteAllText(
                    metaPath,
                    metaText,
                    new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
        }

        private static void CopyVfxShaderGraphDependency(string source, string destination)
        {
            EnsureFolder(Path.GetDirectoryName(destination)?.Replace('\\', '/'));
            string sourceText = File.ReadAllText(source);
            string destinationText = File.Exists(destination)
                ? File.ReadAllText(destination)
                : null;
            if (!string.Equals(sourceText, destinationText, StringComparison.Ordinal))
            {
                File.WriteAllText(
                    destination,
                    sourceText,
                    new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            string sourceMeta = source + ".meta";
            string destinationMeta = destination + ".meta";
            string sourceMetaText = File.ReadAllText(sourceMeta);
            string destinationMetaText = File.Exists(destinationMeta)
                ? File.ReadAllText(destinationMeta)
                : null;
            if (!string.Equals(sourceMetaText, destinationMetaText, StringComparison.Ordinal))
            {
                File.WriteAllText(
                    destinationMeta,
                    sourceMetaText,
                    new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
        }

        private static void CreateVfxProfile(
            VfxTemplate template,
            string assetPath,
            VisualEffectAsset asset,
            string sourceFingerprint)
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
            profile.sourceFingerprint = sourceFingerprint;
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
                // D01のScene asset/GUIDを統合入口として継承します。旧GPUテストは新評価器が
                // 同じ故障を検出するまで残すため、旧rootを非表示コンテナへ隔離します。
                GameObject[] legacyRoots = scene.GetRootGameObjects();
                var legacyContainer = new GameObject("Legacy D01 Verification (inactive)");
                // 旧 D01 は Editor 側の移行確認と既存 GPU Capture だけが参照します。
                // Player に Editor 専用コンポーネントを持ち込まないよう、標準の除外タグも付けます。
                legacyContainer.tag = "EditorOnly";
                SceneManager.MoveGameObjectToScene(legacyContainer, scene);
                foreach (GameObject existingRoot in legacyRoots)
                {
                    existingRoot.transform.SetParent(legacyContainer.transform, true);
                }
                legacyContainer.SetActive(false);
                GameObject root = new GameObject("Integrated Regression Harness");
                SceneManager.MoveGameObjectToScene(root, scene);
                root.AddComponent<Omni.Logical.Transform>();
                Camera camera = CreateCamera(root.transform);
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
            VisualEffectAsset[] vfxAssets,
            string defaultCaseId = "DEP-001",
            RenderingRegressionExecutionPath defaultExecutionPath =
                RenderingRegressionExecutionPath.GameObjectMonoBehaviour)
        {
            Scene original = SceneManager.GetActiveScene();
            bool replaceUntitledScene = string.IsNullOrEmpty(original.path);
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene,
                replaceUntitledScene ? NewSceneMode.Single : NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                GameObject root = new GameObject(rootName);
                root.AddComponent<Omni.Logical.Transform>();
                Camera camera = CreateCamera(root.transform);
                AddHarness(root.transform, camera, panel, fixture, includeEcs, ecsMaterial, includeVfx, vfxAssets);
                AddLightingFixtures(root.transform);
                RenderingRegressionRuntimeController controller =
                    root.GetComponentInChildren<RenderingRegressionRuntimeController>(true);
                if (controller == null || !controller.SelectCase(defaultCaseId))
                {
                    throw new InvalidOperationException(
                        $"Could not select default rendering regression case ''{defaultCaseId}''.");
                }
                controller.SelectExecutionPath(defaultExecutionPath);
                EditorUtility.SetDirty(controller);
                EditorSceneManager.SaveScene(scene, path);
            }
            finally
            {
                if (!replaceUntitledScene && original.IsValid() && original.isLoaded)
                {
                    EditorSceneManager.CloseScene(scene, true);
                    SceneManager.SetActiveScene(original);
                }
            }
        }

        private static void BuildIsolationScenes(
            PanelSettings panel,
            GameObject fixture,
            Material ecsMaterial,
            VisualEffectAsset[] vfxAssets)
        {
            BuildStandaloneScene(
                VfxDecalIsolationScene,
                "Omni VFX Decal Isolation",
                panel,
                fixture,
                includeEcs: false,
                ecsMaterial: null,
                includeVfx: true,
                vfxAssets: vfxAssets,
                defaultCaseId: "VFX-012",
                defaultExecutionPath: RenderingRegressionExecutionPath.VfxMonoBehaviour);
            BuildStandaloneScene(
                ScaleProjectionIsolationScene,
                "Omni Scale Projection Isolation",
                panel,
                fixture,
                includeEcs: false,
                ecsMaterial: null,
                includeVfx: false,
                vfxAssets: null,
                defaultCaseId: "SCL-001",
                defaultExecutionPath: RenderingRegressionExecutionPath.GameObjectMonoBehaviour);
            BuildStandaloneScene(
                RenderBuffersIsolationScene,
                "Omni Render Buffers Isolation",
                panel,
                fixture,
                includeEcs: false,
                ecsMaterial: null,
                includeVfx: false,
                vfxAssets: null,
                defaultCaseId: "BUF-001",
                defaultExecutionPath: RenderingRegressionExecutionPath.GameObjectMonoBehaviour);
            BuildStandaloneScene(
                EcsVfxHistoryIsolationScene,
                "Omni ECS VFX History Isolation",
                panel,
                fixture,
                includeEcs: true,
                ecsMaterial: ecsMaterial,
                includeVfx: true,
                vfxAssets: vfxAssets,
                defaultCaseId: "ECS-002",
                defaultExecutionPath: RenderingRegressionExecutionPath.EcsVfxHybrid);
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
            RenderingRegressionFixtureDriver fixtureDriver =
                controllerOwner.AddComponent<RenderingRegressionFixtureDriver>();
            RenderingRegressionSuiteRunner suiteRunner =
                controllerOwner.AddComponent<RenderingRegressionSuiteRunner>();

            if (includeEcs)
            {
                var ecsOwner = new GameObject("ECS System to Omni BRG (not Entities Graphics)");
                ecsOwner.transform.SetParent(parent, false);
                // Scene には Entities に依存しない slot だけを保存し、driver は
                // OmniVerification.Ecs（Entities がある環境だけ）が Play 開始時に追加します。
                RenderingRegressionEcsBrgSlot slot =
                    ecsOwner.AddComponent<RenderingRegressionEcsBrgSlot>();
                slot.Configure(controller, Resources.GetBuiltinResource<Mesh>("Cube.fbx"),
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
                vfxRoot.AddComponent<Omni.Logical.Transform>();
                vfxRootObject = vfxRoot;
                var effects = new VisualEffect[vfxAssets.Length];
                Transform litDecalOwner = null;
                for (int index = 0; index < vfxAssets.Length; index++)
                {
                    var owner = new GameObject(VfxTemplates[index].Name);
                    owner.transform.SetParent(vfxRoot.transform, false);
                    owner.transform.localPosition = new Vector3((index - 2) * 2f, 2f, 10f);
                    owner.AddComponent<Omni.Logical.Transform>();
                    VisualEffect effect = owner.AddComponent<VisualEffect>();
                    effect.visualEffectAsset = vfxAssets[index];
                    effect.pause = true;
                    effects[index] = effect;
                    if (string.Equals(VfxTemplates[index].Name, "VFX_LitDecal",
                            StringComparison.Ordinal))
                    {
                        litDecalOwner = owner.transform;
                    }
                }
                if (litDecalOwner == null)
                {
                    throw new InvalidOperationException("VFX_LitDecal fixture owner was not generated.");
                }
                Material decalReceiverMaterial = CreateVfxDecalReceiverMaterial();
                var decalReceiver = new GameObject("VFX Lit Decal Skinned Receiver");
                decalReceiver.transform.SetParent(litDecalOwner, false);
                decalReceiver.transform.localScale = Vector3.one;
                var decalBone = new GameObject("Bone");
                decalBone.transform.SetParent(decalReceiver.transform, false);
                SkinnedMeshRenderer decalSkinned =
                    decalReceiver.AddComponent<SkinnedMeshRenderer>();
                decalSkinned.sharedMesh =
                    AssetDatabase.LoadAssetAtPath<Mesh>(VfxDecalSkinnedMeshPath);
                decalSkinned.sharedMaterial = decalReceiverMaterial;
                decalSkinned.rootBone = decalBone.transform;
                decalSkinned.bones = new[] { decalBone.transform };
                decalSkinned.localBounds = decalSkinned.sharedMesh.bounds;
                decalSkinned.updateWhenOffscreen = true;
                VisualEffect litDecalEffect = litDecalOwner.GetComponent<VisualEffect>();
                litDecalEffect.SetSkinnedMeshRenderer(
                    "New SkinnedMeshRenderer", decalSkinned);
                RenderingRegressionEcsVfxBridge bridge =
                    vfxRoot.AddComponent<RenderingRegressionEcsVfxBridge>();
                bridge.Configure(controller, effects);
            }

            controller.ConfigureExecutionRoots(fixtureInstance, ecsRoot, vfxRootObject, fixtureDriver);
            controller.ConfigureCaptureCamera(camera);
            InstallVerificationPipeline(camera);
            fixtureDriver.Configure(controller, camera, fixtureInstance);
            suiteRunner.Configure(controller);
        }

        private static Camera CreateCamera(Transform parent)
        {
            var owner = new GameObject("Regression Camera");
            if (parent != null) owner.transform.SetParent(parent, false);
            owner.tag = "MainCamera";
            owner.transform.localPosition = new Vector3(0f, 1f, -8f);
            var camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100000f;
            camera.fieldOfView = 60f;
            owner.AddComponent<Omni.Logical.Transform>();
            RadialCamera radial = owner.AddComponent<RadialCamera>();
            radial.mode = RadialMode.ThresholdLinearLog;
            radial.linearRadius = 10f;
            radial.autoRadialScale = true;
            radial.SetIdentityViewScale();
            OmniVerificationSceneControlsEditorUtility.Install(camera);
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
            decal.material = AssetDatabase.LoadAssetAtPath<Material>(DecalMaterialPath);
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
            EnsureFolder(IsolationScenes);
            EnsureFolder(Generated);
            EnsureFolder(Generated + "/Prefabs");
            EnsureFolder(Generated + "/Materials");
            EnsureFolder(Generated + "/Geometry");
            EnsureFolder(Generated + "/Profiles");
            EnsureFolder(Generated + "/UI");
            EnsureFolder(Generated + "/VFX");
            EnsureFolder(Generated + "/Rendering");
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
