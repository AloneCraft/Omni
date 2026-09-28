using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>DOTS Radial研究展示の資産と2つのSceneを決定的に生成します。</summary>
    public static class DotsRadialSampleBuilder
    {
        public const string Root = "Assets/Development/Samples/DotsRadial";
        public const string GeneratedRoot = Root + "/Generated";
        public const string CatalogPath = GeneratedRoot + "/DotsRadialCatalog.asset";
        public const string ThreeDimensionalScenePath = Root + "/Scenes/DotsRadialResearchBase.unity";
        public const string TwoDimensionalScenePath = Root + "/Scenes/DotsRadial2DLab.unity";
        public const string ComparisonScenePath = Root + "/Scenes/DotsRadialRouteComparison.unity";

        /// <summary>
        /// 経路比較Sceneの展示です（02 ComplexLit〜10 SimpleLit、13〜15 Terrain）。
        /// 暗く見える展示と、色が安定している対照（02 ComplexLit、05 SpeedTree7Billboard）を含みます。
        /// </summary>
        internal static readonly int[] ComparisonCatalogIndices =
        {
            1, 2, 3, 4, 5, 6, 7, 8, 9, 12, 13, 14,
        };
        public const string ForwardPlusRendererPath = GeneratedRoot + "/Rendering/DotsRadialForwardPlusRenderer.asset";
        public const string Renderer2DPath = GeneratedRoot + "/Rendering/DotsRadialRenderer2D.asset";
        public const string PanelSettingsPath = GeneratedRoot + "/UI/DotsRadialPanelSettings.asset";
        public const string UxmlPath = Root + "/UI/DotsRadialHud.uxml";
        public const string UssPath = Root + "/UI/DotsRadialHud.uss";

        private const string MaterialRoot = GeneratedRoot + "/Materials";
        private const string MeshRoot = GeneratedRoot + "/Meshes";

        [MenuItem("Window/Omni Development/DOTS Radial/Build Sample")]
        public static void BuildMenu()
        {
            Debug.Log(Build());
        }

        [MenuItem("Window/Omni Development/DOTS Radial/Open 3D Research Base")]
        public static void OpenThreeDimensionalMenu()
        {
            OpenThreeDimensional();
        }

        [MenuItem("Window/Omni Development/DOTS Radial/Open 2D Lab")]
        public static void OpenTwoDimensionalMenu()
        {
            OpenTwoDimensional();
        }

        /// <summary>生成資産とSceneを再構築します。</summary>
        public static string Build()
        {
            RefuseDirtyScenes();
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                EnsureFolders();
                MeshSet meshes = CreateMeshes();
                DotsRadialCatalogAsset catalog = CreateCatalog(in meshes);
                UniversalRenderPipelineAsset pipeline = ResolvePipeline();
                int forwardPlusIndex = EnsureForwardPlusRenderer(pipeline);
                int renderer2DIndex = EnsureRenderer2D(pipeline);
                PanelSettings panel = CreatePanelSettings();
                VisualTreeAsset visualTree =
                    AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
                StyleSheet styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
                if (visualTree == null || styleSheet == null)
                {
                    throw new InvalidOperationException(
                        "DOTS Radial UXML/USS must be imported before the scene build.");
                }

                BuildThreeDimensionalScene(
                    catalog, panel, visualTree, styleSheet, forwardPlusIndex);
                BuildTwoDimensionalScene(
                    catalog, panel, visualTree, styleSheet, renderer2DIndex);
                BuildComparisonScene(catalog, forwardPlusIndex);
                AssetDatabase.SaveAssets();
                ValidateComparisonScene();
                return Validate();
            }
            finally
            {
                RestoreSceneSetup(previous);
            }
        }

        /// <summary>
        /// 既存のカタログとMaterialから経路比較Sceneだけを生成します。
        /// 他の生成資産とサンプルSceneは書き換えません。
        /// </summary>
        public static string BuildComparison()
        {
            RefuseDirtyScenes();
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                DotsRadialCatalogAsset catalog =
                    AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(CatalogPath);
                if (catalog == null || catalog.Entries.Count != 22)
                {
                    throw new InvalidOperationException(
                        "Build the DOTS Radial sample before the route comparison scene.");
                }

                int forwardPlusIndex = EnsureForwardPlusRenderer(ResolvePipeline());
                BuildComparisonScene(catalog, forwardPlusIndex);
                return ValidateComparisonScene();
            }
            finally
            {
                RestoreSceneSetup(previous);
            }
        }

        /// <summary>経路比較Sceneを開き、自動化向け要約を返します。</summary>
        public static string OpenComparisonAndReport()
        {
            EditorSceneManager.OpenScene(ComparisonScenePath, OpenSceneMode.Single);
            return "Opened DOTS Radial route comparison scene: " + ComparisonScenePath;
        }

        /// <summary>3D Sceneを開きます。</summary>
        public static void OpenThreeDimensional()
        {
            EditorSceneManager.OpenScene(ThreeDimensionalScenePath, OpenSceneMode.Single);
        }

        /// <summary>2D Sceneを開きます。</summary>
        public static void OpenTwoDimensional()
        {
            EditorSceneManager.OpenScene(TwoDimensionalScenePath, OpenSceneMode.Single);
        }

        /// <summary>3D Sceneを開き、自動化向け要約を返します。</summary>
        public static string OpenThreeDimensionalAndReport()
        {
            OpenThreeDimensional();
            return "Opened DOTS Radial 3D scene: " + ThreeDimensionalScenePath;
        }

        /// <summary>2D Sceneを開き、自動化向け要約を返します。</summary>
        public static string OpenTwoDimensionalAndReport()
        {
            OpenTwoDimensional();
            return "Opened DOTS Radial 2D scene: " + TwoDimensionalScenePath;
        }

        /// <summary>カタログ・Scene構造・Renderer種別を検証し、要約を返します。</summary>
        public static string Validate()
        {
            DotsRadialCatalogAsset catalog =
                AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(CatalogPath);
            if (catalog == null || catalog.Entries.Count != 22)
            {
                throw new InvalidOperationException("Generated DOTS Radial catalog must contain 22 entries.");
            }

            var shaderNames = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < catalog.Entries.Count; index++)
            {
                DotsRadialCatalogAsset.Entry entry = catalog.Entries[index];
                if (entry.Material == null || entry.Mesh == null || entry.Material.shader == null ||
                    !string.Equals(entry.Material.shader.name, entry.ShaderName, StringComparison.Ordinal) ||
                    !shaderNames.Add(entry.ShaderName))
                {
                    throw new InvalidOperationException(
                        "Invalid or duplicate catalog entry at index " + index + ".");
                }
            }

            ValidateSceneStructure(ThreeDimensionalScenePath, expectTwoDimensional: false);
            ValidateSceneStructure(TwoDimensionalScenePath, expectTwoDimensional: true);
            UniversalRendererData forward =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(ForwardPlusRendererPath);
            Renderer2DData twoDimensional =
                AssetDatabase.LoadAssetAtPath<Renderer2DData>(Renderer2DPath);
            if (forward == null || forward.renderingMode != RenderingMode.ForwardPlus ||
                forward.rendererFeatures.Any(feature => feature == null) ||
                forward.rendererFeatures.Any(feature =>
                    string.Equals(feature.name, "DOTS Radial Camera Packet",
                        StringComparison.Ordinal)) ||
                !forward.rendererFeatures.Any(feature => feature is DotsRadialExplicitRendererFeature))
            {
                throw new InvalidOperationException(
                    "The 3D sample renderer must be Forward+ with the explicit fallback feature.");
            }

            if (twoDimensional == null ||
                twoDimensional.rendererFeatures.Any(feature => feature == null) ||
                twoDimensional.rendererFeatures.Any(feature =>
                    string.Equals(feature.name, "DOTS Radial Camera Packet",
                        StringComparison.Ordinal)) ||
                !twoDimensional.rendererFeatures.Any(feature => feature is DotsRadial2DRendererFeature))
            {
                throw new InvalidOperationException(
                    "The 2D sample renderer must contain its Development adapter feature.");
            }

            return "DOTS Radial sample built: catalog=22, 3D=6 Entities Graphics + " +
                   "11 entity-owned explicit material shaders, 2D=5 entity-owned " +
                   "Renderer2D material shaders, scenes=2.";
        }

        private static DotsRadialCatalogAsset CreateCatalog(in MeshSet meshes)
        {
            DotsRadialCatalogAsset catalog =
                AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<DotsRadialCatalogAsset>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }

            IReadOnlyList<DotsRadialShaderDefinition> definitions =
                DotsRadialShaderDefinitions.All;
            var entries = new DotsRadialCatalogAsset.Entry[definitions.Count];
            for (int index = 0; index < definitions.Count; index++)
            {
                DotsRadialShaderDefinition definition = definitions[index];
                Material material = CreateMaterial(definition, index);
                Mesh mesh = SelectMesh(definition.Family, index, in meshes);
                GetExhibitTransform(
                    definition.Family,
                    index,
                    out UnityEngine.Vector3 position,
                    out UnityEngine.Vector3 scale);
                Color color = Color.HSVToRGB(index / 22f, 0.54f, 0.92f);
                var entry = new DotsRadialCatalogAsset.Entry();
                entry.Configure(
                    in definition,
                    material,
                    mesh,
                    position.x.ToString("R", CultureInfo.InvariantCulture),
                    position.y.ToString("R", CultureInfo.InvariantCulture),
                    position.z.ToString("R", CultureInfo.InvariantCulture),
                    scale,
                    color);
                entries[index] = entry;
            }

            catalog.ReplaceEntries(entries);
            EditorUtility.SetDirty(catalog);
            return catalog;
        }

        private static Material CreateMaterial(
            in DotsRadialShaderDefinition definition,
            int index)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(definition.AssetPath);
            shader ??= Shader.Find(definition.ShaderName);
            if (shader == null)
            {
                throw new InvalidOperationException(
                    "Manufactured Radial shader is missing: " + definition.ShaderName);
            }

            string path = MaterialRoot + "/" + definition.Id + "_" +
                          definition.DisplayName + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader)
                {
                    name = definition.Id + " " + definition.DisplayName,
                };
                AssetDatabase.CreateAsset(material, path);
            }
            else
            {
                material.shader = shader;
            }

            Color color = Color.HSVToRGB(index / 22f, 0.54f, 0.92f);
            SetColorIfPresent(material, "_BaseColor", color);
            SetColorIfPresent(material, "_Color", color);
            SetColorIfPresent(material, "_TintColor", color);
            SetColorIfPresent(material, "_RendererColor", Color.white);
            SetTextureIfPresent(material, "_BaseMap", Texture2D.whiteTexture);
            SetTextureIfPresent(material, "_MainTex", Texture2D.whiteTexture);
            SetTextureIfPresent(material, "_BaseColorMap", Texture2D.whiteTexture);
            SetFloatIfPresent(material, "_Smoothness", 0.32f);
            SetFloatIfPresent(material, "_Metallic", 0.08f);
            SetFloatIfPresent(material, "_Cutoff", 0.25f);
            SetFloatIfPresent(material, "_RadialGlobal_LabelVisible", 1f);
            material.enableInstancing =
                definition.Route == DotsRadialRenderRoute.EntitiesGraphics;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void BuildThreeDimensionalScene(
            DotsRadialCatalogAsset catalog,
            PanelSettings panel,
            VisualTreeAsset visualTree,
            StyleSheet styleSheet,
            int rendererIndex)
        {
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "DotsRadialResearchBase";
            var root = new GameObject("DOTS Radial Research Base");
            AddLogicalRoot(root);
            var runtime = new GameObject("Runtime");
            runtime.transform.SetParent(root.transform, false);
            var bootstrap = runtime.AddComponent<DotsRadialBootstrap>();

            Camera camera = CreateCamera(
                root.transform,
                "Research Camera",
                new UnityEngine.Vector3(0f, 10f, -22f),
                new UnityEngine.Vector3(0f, 3f, 36f),
                rendererIndex,
                orthographic: false);
            camera.backgroundColor = new Color(0.24f, 0.28f, 0.34f, 1f);
            camera.farClipPlane = 4000f;
            bootstrap.Configure(catalog, camera, DotsRadialLoadPreset.Gallery);
            CreateThreeDimensionalLights(root.transform);
            CreateHud(root.transform, panel, visualTree, styleSheet, bootstrap, null);
            if (!EditorSceneManager.SaveScene(scene, ThreeDimensionalScenePath, false))
            {
                throw new IOException("Could not save DOTS Radial 3D scene.");
            }
        }

        private static void BuildTwoDimensionalScene(
            DotsRadialCatalogAsset catalog,
            PanelSettings panel,
            VisualTreeAsset visualTree,
            StyleSheet styleSheet,
            int rendererIndex)
        {
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "DotsRadial2DLab";
            var root = new GameObject("DOTS Radial 2D Laboratory");
            AddLogicalRoot(root);
            var runtime = new GameObject("Runtime");
            runtime.transform.SetParent(root.transform, false);
            var bootstrap = runtime.AddComponent<DotsRadial2DBootstrap>();

            Camera camera = CreateCamera(
                root.transform,
                "2D Laboratory Camera",
                new UnityEngine.Vector3(0f, 0f, -18f),
                new UnityEngine.Vector3(0f, 0f, 20f),
                rendererIndex,
                orthographic: false);
            bootstrap.Configure(catalog, camera);
            camera.backgroundColor = new Color(0.09f, 0.06f, 0.14f, 1f);
            CreateTwoDimensionalLights(root.transform);
            CreateHud(root.transform, panel, visualTree, styleSheet, null, bootstrap);
            if (!EditorSceneManager.SaveScene(scene, TwoDimensionalScenePath, false))
            {
                throw new IOException("Could not save DOTS Radial 2D scene.");
            }
        }

        /// <summary>
        /// Research Baseと同じCamera・Lightで、同じ展示をGameObject版とDOTS版の両方に置きます。
        /// GameObject版はScene BRGから除外し、製品の通常Radial MeshRenderer経路を基準にします。
        /// </summary>
        private static void BuildComparisonScene(
            DotsRadialCatalogAsset catalog,
            int rendererIndex)
        {
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "DotsRadialRouteComparison";
            var root = new GameObject("DOTS Radial Route Comparison");
            AddLogicalRoot(root);

            Camera camera = CreateCamera(
                root.transform,
                "Research Camera",
                new UnityEngine.Vector3(0f, 10f, -22f),
                new UnityEngine.Vector3(0f, 3f, 36f),
                rendererIndex,
                orthographic: false);
            camera.backgroundColor = new Color(0.24f, 0.28f, 0.34f, 1f);
            camera.farClipPlane = 4000f;
            CreateThreeDimensionalLights(root.transform);

            var dotsOwner = new GameObject("DOTS Route");
            dotsOwner.transform.SetParent(root.transform, false);
            var bootstrap = dotsOwner.AddComponent<DotsRadialBootstrap>();
            bootstrap.Configure(catalog, camera, DotsRadialLoadPreset.Gallery);
            bootstrap.ConfigureExhibitSubset(ComparisonCatalogIndices, includeArchitecture: false);

            var gameObjectRoute = new GameObject("GameObject Route");
            gameObjectRoute.transform.SetParent(root.transform, false);
            AddLogicalRoot(gameObjectRoute);
            foreach (int catalogIndex in ComparisonCatalogIndices)
            {
                CreateGameObjectExhibit(gameObjectRoute.transform, catalog.Entries[catalogIndex]);
            }

            DotsRadialRouteComparison comparison =
                root.AddComponent<DotsRadialRouteComparison>();
            comparison.Configure(
                gameObjectRoute, bootstrap, camera.GetComponent<Omni.RadialCamera>());
            comparison.Apply(DotsRadialComparisonRoute.Dots, true);
            if (!EditorSceneManager.SaveScene(scene, ComparisonScenePath, false))
            {
                throw new IOException("Could not save DOTS Radial route comparison scene.");
            }
        }

        private static void CreateGameObjectExhibit(
            Transform parent,
            DotsRadialCatalogAsset.Entry entry)
        {
            if (!entry.TryGetLogicalPosition(out Omni.Logical.Position3 position) ||
                !position.TryToFloat3(out float3 finitePosition) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    finitePosition, out Omni.Logical.Vector3 logicalPosition) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(entry.LogicalScale.x, entry.LogicalScale.y, entry.LogicalScale.z),
                    out Omni.Logical.Vector3 logicalScale))
            {
                throw new InvalidOperationException(
                    "Comparison exhibit has no finite Logical pose: " + entry.Id);
            }

            var owner = new GameObject(entry.Id + " " + entry.DisplayName);
            owner.transform.SetParent(parent, false);
            owner.AddComponent<MeshFilter>().sharedMesh = entry.Mesh;
            MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = entry.Material;
            // DOTS版のRenderMeshDescriptionと同じ影・Probe・MotionVector設定です。
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            owner.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();

            Omni.Logical.Transform logical = owner.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = logicalPosition;
            logical.LocalRotation = Omni.Logical.Quaternion.Identity;
            logical.LocalScale = logicalScale;
            logical.SyncUnityTransform();
        }

        /// <summary>経路比較Sceneの構造を検証します。</summary>
        private static string ValidateComparisonScene()
        {
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene scene = EditorSceneManager.OpenScene(
                    ComparisonScenePath, OpenSceneMode.Single);
                DotsRadialRouteComparison comparison = null;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    comparison ??= root.GetComponentInChildren<DotsRadialRouteComparison>(true);
                }

                int renderers = comparison != null && comparison.GameObjectRoute != null
                    ? comparison.GameObjectRoute.GetComponentsInChildren<MeshRenderer>(true).Length
                    : 0;
                int excluded = comparison != null && comparison.GameObjectRoute != null
                    ? comparison.GameObjectRoute
                        .GetComponentsInChildren<Omni.BatchRendering.RadialSceneBatchRendererExclusion>(true)
                        .Length
                    : 0;
                if (comparison == null || comparison.DotsRoute == null ||
                    comparison.ComparisonCamera == null ||
                    renderers != ComparisonCatalogIndices.Length ||
                    excluded != ComparisonCatalogIndices.Length)
                {
                    throw new InvalidOperationException(
                        "Route comparison scene is incomplete: renderers=" + renderers +
                        ", excluded=" + excluded + ".");
                }

                return "DOTS Radial route comparison scene built: exhibits=" +
                       ComparisonCatalogIndices.Length + ", gameObjectRenderers=" + renderers +
                       ", sceneBrgExcluded=" + excluded + ".";
            }
            finally
            {
                RestoreSceneSetup(previous);
            }
        }

        private static Camera CreateCamera(
            Transform parent,
            string name,
            UnityEngine.Vector3 position,
            UnityEngine.Vector3 lookAt,
            int rendererIndex,
            bool orthographic)
        {
            var owner = new GameObject(name);
            owner.tag = "MainCamera";
            owner.transform.SetParent(parent, false);
            Quaternion rotation = Quaternion.LookRotation(
                lookAt - position, UnityEngine.Vector3.up);
            owner.transform.SetPositionAndRotation(position, rotation);
            Camera camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 2000f;
            camera.fieldOfView = 58f;
            camera.orthographic = orthographic;
            camera.allowHDR = true;
            camera.allowMSAA = true;

            Omni.RadialCamera radial = Omni.RadialCamera.GetOrAdd(camera);
            radial.mode = Omni.RadialMode.ThresholdLinearLog;
            radial.linearRadius = 24f;
            radial.autoRadialScale = true;
            radial.SetIdentityViewScale();

            Omni.Logical.Transform logical = owner.AddComponent<Omni.Logical.Transform>();
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(position.x, position.y, position.z),
                    out Omni.Logical.Vector3 logicalPosition) ||
                !Omni.Logical.Quaternion.TryFromFloat4(
                    rotation.x, rotation.y, rotation.z, rotation.w,
                    out Omni.Logical.Quaternion logicalRotation))
            {
                throw new InvalidOperationException("Could not encode sample Camera Logical pose.");
            }

            logical.LocalPosition = logicalPosition;
            logical.LocalRotation = logicalRotation;
            logical.LocalScale = Omni.Logical.Vector3.One;
            logical.SyncUnityTransform();
            DotsRadialFlyCamera fly = owner.AddComponent<DotsRadialFlyCamera>();
            fly.ConfigureMovementSpeed(28f);
            camera.GetUniversalAdditionalCameraData().SetRenderer(rendererIndex);
            return camera;
        }

        private static void AddLogicalRoot(GameObject owner)
        {
            Omni.Logical.Transform logical = owner.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Omni.Logical.Vector3.Zero;
            logical.LocalRotation = Omni.Logical.Quaternion.Identity;
            logical.LocalScale = Omni.Logical.Vector3.One;
            logical.SyncUnityTransform();
        }

        private static void CreateThreeDimensionalLights(Transform parent)
        {
            var sunOwner = new GameObject("Research Sun");
            sunOwner.transform.SetParent(parent, false);
            sunOwner.transform.rotation = Quaternion.Euler(38f, -32f, 0f);
            Light sun = sunOwner.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(0.86f, 0.92f, 1f);
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;

            var beaconOwner = new GameObject("Cyan Research Beacon");
            beaconOwner.transform.SetParent(parent, false);
            beaconOwner.transform.position = new UnityEngine.Vector3(0f, 8f, 28f);
            Light beacon = beaconOwner.AddComponent<Light>();
            beacon.type = LightType.Point;
            beacon.color = new Color(0.15f, 0.75f, 1f);
            beacon.range = 32f;
            beacon.intensity = 2600f;
        }

        private static void CreateTwoDimensionalLights(Transform parent)
        {
            var globalOwner = new GameObject("Global 2D Laboratory Light");
            globalOwner.transform.SetParent(parent, false);
            Light2D global = globalOwner.AddComponent<Light2D>();
            global.lightType = Light2D.LightType.Global;
            global.color = new Color(0.48f, 0.61f, 0.92f);
            global.intensity = 0.8f;

            var pointOwner = new GameObject("Radial 2D Probe Light");
            pointOwner.transform.SetParent(parent, false);
            pointOwner.transform.position = new UnityEngine.Vector3(-3f, 2f, 0f);
            Light2D point = pointOwner.AddComponent<Light2D>();
            point.lightType = Light2D.LightType.Point;
            point.color = new Color(0.2f, 0.9f, 1f);
            point.intensity = 1.4f;
            point.pointLightOuterRadius = 9f;
        }

        private static void CreateHud(
            Transform parent,
            PanelSettings panel,
            VisualTreeAsset visualTree,
            StyleSheet styleSheet,
            DotsRadialBootstrap threeDimensional,
            DotsRadial2DBootstrap twoDimensional)
        {
            // Opening the second generated Scene can unload an asset-backed wrapper
            // that was only referenced by the first Scene. Resolve fresh objects at
            // assignment time so the 2D UIDocument cannot serialize a null panel.
            panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            visualTree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (panel == null || visualTree == null || styleSheet == null)
            {
                throw new InvalidOperationException(
                    "DOTS Radial HUD assets must exist before a Scene is generated.");
            }

            var owner = new GameObject("DOTS Radial HUD");
            owner.transform.SetParent(parent, false);
            UIDocument document = owner.AddComponent<UIDocument>();
            document.panelSettings = panel;
            document.visualTreeAsset = visualTree;
            document.sortingOrder = 100;
            DotsRadialHudController controller =
                owner.AddComponent<DotsRadialHudController>();
            controller.Configure(threeDimensional, twoDimensional, styleSheet);
            DotsRadialExplanationController explanation =
                owner.AddComponent<DotsRadialExplanationController>();
            explanation.Configure(threeDimensional, twoDimensional);
        }

        private static int EnsureForwardPlusRenderer(UniversalRenderPipelineAsset pipeline)
        {
            UniversalRendererData source = FindUniversalRendererData(pipeline);
            UniversalRendererData target =
                AssetDatabase.LoadAssetAtPath<UniversalRendererData>(ForwardPlusRendererPath);
            if (target == null)
            {
                target = Object.Instantiate(source);
                target.name = "DotsRadialForwardPlusRenderer";
                AssetDatabase.CreateAsset(target, ForwardPlusRendererPath);
            }
            else
            {
                EditorUtility.CopySerialized(source, target);
                target.name = "DotsRadialForwardPlusRenderer";
            }

            target.renderingMode = RenderingMode.ForwardPlus;
            EnsureFeature<DotsRadialExplicitRendererFeature>(
                target, ForwardPlusRendererPath, "DOTS Radial Explicit 3D Adapter");
            EditorUtility.SetDirty(target);
            return AppendRendererData(pipeline, target);
        }

        private static int EnsureRenderer2D(UniversalRenderPipelineAsset pipeline)
        {
            Renderer2DData data =
                AssetDatabase.LoadAssetAtPath<Renderer2DData>(Renderer2DPath);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<Renderer2DData>();
                data.name = "DotsRadialRenderer2D";
                AssetDatabase.CreateAsset(data, Renderer2DPath);
            }

            EnsureFeature<DotsRadial2DRendererFeature>(
                data, Renderer2DPath, "DOTS Radial Renderer2D Adapter");
            EditorUtility.SetDirty(data);
            return AppendRendererData(pipeline, data);
        }

        private static void EnsureFeature<T>(
            ScriptableRendererData rendererData,
            string assetPath,
            string name)
            where T : ScriptableRendererFeature
        {
            T feature = AssetDatabase.LoadAllAssetsAtPath(assetPath)
                .OfType<T>()
                .FirstOrDefault();
            if (feature == null)
            {
                feature = ScriptableObject.CreateInstance<T>();
                feature.name = name;
                AssetDatabase.AddObjectToAsset(feature, rendererData);
            }

            rendererData.rendererFeatures.RemoveAll(value => value is T);
            rendererData.rendererFeatures.Add(feature);
            feature.SetActive(true);
            EditorUtility.SetDirty(feature);
            EditorUtility.SetDirty(rendererData);
        }

        private static UniversalRendererData FindUniversalRendererData(
            UniversalRenderPipelineAsset pipeline)
        {
            var serialized = new SerializedObject(pipeline);
            SerializedProperty list = serialized.FindProperty("m_RendererDataList");
            if (list == null)
            {
                throw new InvalidOperationException(
                    "URP did not expose m_RendererDataList.");
            }

            for (int index = 0; index < list.arraySize; index++)
            {
                if (list.GetArrayElementAtIndex(index).objectReferenceValue is
                    UniversalRendererData data)
                {
                    return data;
                }
            }

            throw new InvalidOperationException(
                "Current URP pipeline has no UniversalRendererData to clone.");
        }

        private static int AppendRendererData(
            UniversalRenderPipelineAsset pipeline,
            ScriptableRendererData rendererData)
        {
            var serialized = new SerializedObject(pipeline);
            SerializedProperty list = serialized.FindProperty("m_RendererDataList");
            if (list == null)
            {
                throw new InvalidOperationException(
                    "URP did not expose m_RendererDataList.");
            }

            for (int index = 0; index < list.arraySize; index++)
            {
                if (ReferenceEquals(
                        list.GetArrayElementAtIndex(index).objectReferenceValue,
                        rendererData))
                {
                    return index;
                }
            }

            int appended = list.arraySize;
            list.InsertArrayElementAtIndex(appended);
            list.GetArrayElementAtIndex(appended).objectReferenceValue = rendererData;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(pipeline);
            return appended;
        }

        private static UniversalRenderPipelineAsset ResolvePipeline()
        {
            if (GraphicsSettings.currentRenderPipeline is
                UniversalRenderPipelineAsset pipeline)
            {
                return pipeline;
            }

            throw new InvalidOperationException(
                "The active Render Pipeline must be URP before building the DOTS Radial sample.");
        }

        private static PanelSettings CreatePanelSettings()
        {
            PanelSettings panel =
                AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.name = "DotsRadialPanelSettings";
                AssetDatabase.CreateAsset(panel, PanelSettingsPath);
            }

            panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            panel.scale = 1f;
            panel.referenceResolution = new Vector2Int(1920, 1080);
            panel.sortingOrder = 100f;
            EditorUtility.SetDirty(panel);
            return panel;
        }

        private static MeshSet CreateMeshes()
        {
            return new MeshSet(
                CreatePrimitiveMesh("Sphere", PrimitiveType.Sphere),
                CreatePrimitiveMesh("Cube", PrimitiveType.Cube),
                CreatePrimitiveMesh("Capsule", PrimitiveType.Capsule),
                CreatePrimitiveMesh("Quad", PrimitiveType.Quad),
                CreateGridMesh());
        }

        private static Mesh CreatePrimitiveMesh(string name, PrimitiveType type)
        {
            string path = MeshRoot + "/" + name + ".asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh != null)
            {
                return mesh;
            }

            GameObject temporary = GameObject.CreatePrimitive(type);
            Mesh source = temporary.GetComponent<MeshFilter>().sharedMesh;
            mesh = Object.Instantiate(source);
            mesh.name = "DotsRadial" + name;
            Object.DestroyImmediate(temporary);
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static Mesh CreateGridMesh()
        {
            const int cells = 16;
            string path = MeshRoot + "/Grid.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh != null)
            {
                return mesh;
            }

            int side = cells + 1;
            var vertices = new UnityEngine.Vector3[side * side];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[cells * cells * 6];
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    int index = z * side + x;
                    float fx = x / (float)cells;
                    float fz = z / (float)cells;
                    vertices[index] = new UnityEngine.Vector3(
                        fx - 0.5f,
                        Mathf.Sin(fx * Mathf.PI * 4f) * Mathf.Sin(fz * Mathf.PI * 3f) * 0.045f,
                        fz - 0.5f);
                    uv[index] = new Vector2(fx, fz);
                }
            }

            int triangle = 0;
            for (int z = 0; z < cells; z++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int first = z * side + x;
                    triangles[triangle++] = first;
                    triangles[triangle++] = first + side;
                    triangles[triangle++] = first + 1;
                    triangles[triangle++] = first + 1;
                    triangles[triangle++] = first + side;
                    triangles[triangle++] = first + side + 1;
                }
            }

            mesh = new Mesh
            {
                name = "DotsRadialGrid",
                vertices = vertices,
                uv = uv,
                triangles = triangles,
            };
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static Mesh SelectMesh(
            DotsRadialShaderFamily family,
            int index,
            in MeshSet meshes)
        {
            return family switch
            {
                DotsRadialShaderFamily.Surface => index % 2 == 0 ? meshes.Sphere : meshes.Cube,
                DotsRadialShaderFamily.Vegetation => meshes.Capsule,
                DotsRadialShaderFamily.Particle => meshes.Quad,
                DotsRadialShaderFamily.SpatialMapping => meshes.Cube,
                DotsRadialShaderFamily.Terrain => meshes.Grid,
                DotsRadialShaderFamily.Renderer2D => meshes.Quad,
                _ => meshes.Cube,
            };
        }

        private static void GetExhibitTransform(
            DotsRadialShaderFamily family,
            int index,
            out UnityEngine.Vector3 position,
            out UnityEngine.Vector3 scale)
        {
            if (family == DotsRadialShaderFamily.Renderer2D)
            {
                int twoDimensionalIndex = index - 17;
                position = new UnityEngine.Vector3(
                    (twoDimensionalIndex - 2) * 4.2f,
                    0f,
                    16f + Mathf.Abs(twoDimensionalIndex - 2) * 2f);
                scale = new UnityEngine.Vector3(3.2f, 3.2f, 1f);
                return;
            }

            int column = index % 5;
            int row = index / 5;
            position = new UnityEngine.Vector3(
                (column - 2) * 6f,
                family switch
                {
                    DotsRadialShaderFamily.Terrain => 0.25f,
                    DotsRadialShaderFamily.Particle => 3.2f,
                    DotsRadialShaderFamily.Vegetation => 3.4f,
                    _ => 2.4f,
                },
                18f + row * 11f);
            scale = family switch
            {
                DotsRadialShaderFamily.Vegetation => new UnityEngine.Vector3(1.8f, 3.6f, 1.8f),
                DotsRadialShaderFamily.Particle => new UnityEngine.Vector3(3.4f, 3.4f, 1f),
                DotsRadialShaderFamily.Terrain => new UnityEngine.Vector3(6f, 1.5f, 6f),
                DotsRadialShaderFamily.SpatialMapping => new UnityEngine.Vector3(2.8f, 2.8f, 2.8f),
                _ => new UnityEngine.Vector3(2.5f, 2.5f, 2.5f),
            };
        }

        private static void ValidateSceneStructure(
            string path,
            bool expectTwoDimensional)
        {
            if (!File.Exists(Path.GetFullPath(path)))
            {
                throw new FileNotFoundException("Generated scene is missing.", path);
            }

            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            GameObject[] roots = scene.GetRootGameObjects();
            int forbidden = roots.Sum(root =>
                root.GetComponentsInChildren<MeshRenderer>(true).Length +
                root.GetComponentsInChildren<Terrain>(true).Length +
                root.GetComponentsInChildren<ParticleSystem>(true).Length +
                root.GetComponentsInChildren<SpriteRenderer>(true).Length);
            if (forbidden != 0)
            {
                throw new InvalidOperationException(
                    path + " contains GameObject geometry components; DOTS ownership was lost.");
            }

            bool hasThreeDimensional = roots.Any(root =>
                root.GetComponentInChildren<DotsRadialBootstrap>(true) != null);
            bool hasTwoDimensional = roots.Any(root =>
                root.GetComponentInChildren<DotsRadial2DBootstrap>(true) != null);
            if (hasTwoDimensional != expectTwoDimensional ||
                hasThreeDimensional == expectTwoDimensional)
            {
                throw new InvalidOperationException(
                    path + " has the wrong DOTS Radial bootstrap type.");
            }

            UIDocument[] documents = roots
                .SelectMany(root => root.GetComponentsInChildren<UIDocument>(true))
                .ToArray();
            DotsRadialExplanationController[] explanations = roots
                .SelectMany(root =>
                    root.GetComponentsInChildren<DotsRadialExplanationController>(true))
                .ToArray();
            if (documents.Length != 1 ||
                explanations.Length != 1 ||
                documents[0].panelSettings == null ||
                documents[0].visualTreeAsset == null ||
                !string.Equals(
                    AssetDatabase.GetAssetPath(documents[0].panelSettings),
                    PanelSettingsPath,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    AssetDatabase.GetAssetPath(documents[0].visualTreeAsset),
                    UxmlPath,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    path + " must retain the generated PanelSettings, HUD UXML, " +
                    "and explanation controller references.");
            }
        }

        private static void SetColorIfPresent(Material material, string name, Color value)
        {
            if (material.HasProperty(name)) material.SetColor(name, value);
        }

        private static void SetTextureIfPresent(Material material, string name, Texture value)
        {
            if (material.HasProperty(name)) material.SetTexture(name, value);
        }

        private static void SetFloatIfPresent(Material material, string name, float value)
        {
            if (material.HasProperty(name)) material.SetFloat(name, value);
        }

        private static void EnsureFolders()
        {
            foreach (string path in new[]
                     {
                         Root,
                         Root + "/Scenes",
                         GeneratedRoot,
                         MaterialRoot,
                         MeshRoot,
                         GeneratedRoot + "/Rendering",
                         GeneratedRoot + "/UI",
                     })
            {
                EnsureFolder(path);
            }
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string name = Path.GetFileName(path);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
            {
                throw new InvalidOperationException("Invalid folder path: " + path);
            }

            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }

        private static void RefuseDirtyScenes()
        {
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)
                .ToArray();
            if (dirty.Length > 0)
            {
                throw new InvalidOperationException(
                    "DOTS Radial build refused because loaded Scenes have unsaved changes: " +
                    string.Join(", ", dirty));
            }
        }

        private static void RestoreSceneSetup(SceneSetup[] setup)
        {
            if (setup != null && setup.Any(item => !string.IsNullOrEmpty(item.path)))
            {
                EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
            else
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        private readonly struct MeshSet
        {
            internal MeshSet(Mesh sphere, Mesh cube, Mesh capsule, Mesh quad, Mesh grid)
            {
                Sphere = sphere;
                Cube = cube;
                Capsule = capsule;
                Quad = quad;
                Grid = grid;
            }

            internal Mesh Sphere { get; }
            internal Mesh Cube { get; }
            internal Mesh Capsule { get; }
            internal Mesh Quad { get; }
            internal Mesh Grid { get; }
        }
    }
}
