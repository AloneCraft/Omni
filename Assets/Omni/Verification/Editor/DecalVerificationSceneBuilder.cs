using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>固定64分割fixtureと、保存可能な目視用Terminal checkerデモを別Sceneへ生成します。</summary>
    public static class DecalVerificationSceneBuilder
    {
        public const string ScenePath = RenderingRegressionSceneBuilder.Scenes + "/Decal.unity";
        internal const string DemoScenePath = RenderingRegressionSceneBuilder.Scenes + "/DecalDemo.unity";
        public const string CameraName = "Decal Verification Camera";
        public const string ReceiverName = "Decal Checker Receiver";
        public const string ProjectorName = "Decal Checker Projector";
        public const string CheckerTexturePath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalChecker_Texture.asset";
        public const string CheckerMaterialPath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalChecker_Source.mat";
        public const string SurfaceCheckerTexturePath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalSurfaceChecker_Texture.asset";
        public const string SurfaceCheckerMaterialPath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalSurfaceChecker_Source.mat";
        public const string NormalCheckerMaterialPath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalNormalChecker_Source.mat";
        public const string AlphaCheckerMaterialPath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalAlphaChecker_Source.mat";
        public const string LightmapCheckerMaterialPath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalLightmapChecker_Source.mat";
        public const string LightmapCheckerTexturePath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalLightmapChecker_Texture.asset";
        internal const string TerminalGraphPath = "Assets/Scenes/Terminal/Shaders/Decal_Graph.shadergraph";
        internal const string TerminalCheckerTexturePath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalTerminalChecker_Texture.asset";
        internal const string TerminalCheckerMaskTexturePath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalTerminalChecker_Mask.asset";
        internal const string TerminalCheckerMaterialPath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalTerminalChecker_Source.mat";
        internal static string TerminalCheckerRadialMaterialPath => RadialMaterialConverter.GetOmniOutputPath(TerminalCheckerMaterialPath);
        internal static string TerminalCheckerRadialShaderPath => RadialMaterialConverter.GetOmniOutputPath(TerminalGraphPath);
        private const string CheckerGraphPath = RenderingRegressionSceneBuilder.Generated + "/Shaders/DecalChecker_Source.shadergraph";
        private const string PackageDecalGraphPath = "Packages/com.unity.render-pipelines.universal/Shaders/Decal.shadergraph";
        private const string ReceiverMaterialPath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalReceiver_Source.mat";
        private const string MarkerMaterialPath = RenderingRegressionSceneBuilder.Generated + "/Materials/DecalMarker_Source.mat";

        [MenuItem("Window/Omni Development/Verification/Build Decal Verification")]
        private static void BuildMenu() => Debug.Log(Build());

        /// <summary>専用の2 Sceneだけを加算生成し、元Sceneの未保存内容とactive Sceneを保持します。</summary>
        public static string Build()
        {
            ValidateEditorState();
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            Scene previousActive = SceneManager.GetActiveScene();
            Scene previousTarget = SceneManager.GetSceneByPath(ScenePath);
            Scene previousDemo = SceneManager.GetSceneByPath(DemoScenePath);
            bool reloadsSetup = (previousTarget.IsValid() && previousTarget.isLoaded) ||
                (previousDemo.IsValid() && previousDemo.isLoaded);
            // Additive生成・終了でUnityのactive Lightmap配列が変わっても、元Sceneをreloadせず戻します。
            LightmapsMode previousLightmapsMode = LightmapSettings.lightmapsMode;
            LightmapData[] previousLightmaps = CopyLightmaps(LightmapSettings.lightmaps);
            string[] paths = { ScenePath, DemoScenePath };
            Scene[] previousTargets = { previousTarget, previousDemo };
            Scene[] generatedScenes = new Scene[paths.Length];
            try
            {
                EnsureFolder(RenderingRegressionSceneBuilder.Scenes);
                EnsureFolder(RenderingRegressionSceneBuilder.Generated + "/Materials");
                EnsureFolder(RenderingRegressionSceneBuilder.Generated + "/Shaders");
                Material decal = CreateCheckerMaterial(CreateCheckerTexture());
                Material receiver = CreateSurfaceMaterial(SurfaceCheckerMaterialPath,
                    "Universal Render Pipeline/Lit", Color.white, CreateSurfaceCheckerTexture());
                Material marker = CreateSurfaceMaterial(MarkerMaterialPath,
                    "Universal Render Pipeline/Unlit", new Color(1f, 0.85f, 0.08f, 1f));
                CreateInputCheckerMaterials();
                Material terminalDecal = CreateTerminalCheckerMaterial();
                RadialMaterialConverter.SaveGuidManifest();
                for (int index = 0; index < paths.Length; index++)
                {
                    string previousGuid = AssetDatabase.AssetPathToGUID(paths[index]);
                    Scene scene = generatedScenes[index] = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                    SceneManager.SetActiveScene(scene);
                    if (previousTargets[index].IsValid() && previousTargets[index].isLoaded)
                        EditorSceneManager.CloseScene(previousTargets[index], true);
                    PopulateScene(index == 0 ? decal : terminalDecal, receiver, marker);
                    if (!EditorSceneManager.SaveScene(scene, paths[index]))
                        throw new IOException("Could not save Decal scene: " + paths[index]);
                    if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(paths[index]) != previousGuid)
                        throw new IOException("Decal scene GUID changed during regeneration: " + paths[index]);
                }
            }
            finally
            {
                try
                {
                    if (reloadsSetup)
                        EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                    else
                    {
                        if (previousActive.IsValid() && previousActive.isLoaded)
                            SceneManager.SetActiveScene(previousActive);
                        for (int index = generatedScenes.Length - 1; index >= 0; index--)
                            if (generatedScenes[index].IsValid() && generatedScenes[index].isLoaded)
                                EditorSceneManager.CloseScene(generatedScenes[index], true);
                    }
                }
                finally { RestoreLightmaps(previousLightmapsMode, previousLightmaps); }
            }
            return "Built fixed Decal verification: " + ScenePath + "; visual Terminal checker demo: " + DemoScenePath +
                "; restored lightmaps=" + previousLightmaps.Length + ", mode=" + previousLightmapsMode;
        }

        private static LightmapData[] CopyLightmaps(LightmapData[] source)
        {
            if (source == null) return Array.Empty<LightmapData>();
            var result = new LightmapData[source.Length];
            for (int index = 0; index < source.Length; index++)
            {
                LightmapData data = source[index];
                result[index] = data == null ? null : new LightmapData
                {
                    lightmapColor = data.lightmapColor, lightmapDir = data.lightmapDir, shadowMask = data.shadowMask
                };
            }
            return result;
        }

        private static bool LightmapsMatch(LightmapData[] expected, LightmapData[] actual)
        {
            if (actual == null || expected.Length != actual.Length) return false;
            for (int index = 0; index < expected.Length; index++)
            {
                LightmapData a = expected[index];
                LightmapData b = actual[index];
                if (a == null || b == null)
                {
                    if (a != b) return false;
                    continue;
                }
                if (a.lightmapColor != b.lightmapColor || a.lightmapDir != b.lightmapDir || a.shadowMask != b.shadowMask)
                    return false;
            }
            return true;
        }

        private static void RestoreLightmaps(LightmapsMode mode, LightmapData[] lightmaps)
        {
            // mode変更も配列更新を伴い得るため先に戻し、全Scene終了後の最後にtexture参照を復元します。
            if (LightmapSettings.lightmapsMode != mode) LightmapSettings.lightmapsMode = mode;
            if (!LightmapsMatch(lightmaps, LightmapSettings.lightmaps)) LightmapSettings.lightmaps = lightmaps;
            if (LightmapSettings.lightmapsMode != mode || !LightmapsMatch(lightmaps, LightmapSettings.lightmaps))
                throw new InvalidOperationException("Decal generation could not restore the original LightmapSettings array/mode.");
        }

        private static void PopulateScene(Material decal, Material receiver, Material marker)
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.3f, 0.3f, 0.3f, 1f);
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.reflectionIntensity = 0f;
            var root = new GameObject("Decal Octave Verification");
            root.AddComponent<Omni.Logical.Transform>();
            CreateCamera(root.transform);
            CreatePrimitive(root.transform, PrimitiveType.Plane, ReceiverName,
                Vector3.zero, new Vector3(1.2f, 1f, 1.2f), receiver, excludeBrg: false);
            CreateProjector(root.transform, decal);
            CreateMarkers(root.transform, marker);
            CreateLight(root.transform);
        }

        private static void ValidateEditorState()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Decal verification generation requires Edit Mode.");
            Scene target = SceneManager.GetSceneByPath(ScenePath);
            Scene demo = SceneManager.GetSceneByPath(DemoScenePath);
            bool reloadsSetup = (target.IsValid() && target.isLoaded) || (demo.IsValid() && demo.isLoaded);
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                // Unityはuntitled Sceneとの加算生成を許可しないため、資産生成前に理由を返します。
                if (scene.isLoaded && string.IsNullOrEmpty(scene.path))
                    throw new InvalidOperationException(
                        "Decal verification generation requires every loaded scene to be saved once; an untitled scene is loaded: " + scene.name);
                // 初回生成は既存Sceneを閉じず、専用Sceneだけを加算して閉じます。
                // 既に開いている対象を再生成する場合だけ、全構成の再読込にcleanを要求します。
                if (scene.isDirty && (reloadsSetup || scene.path == ScenePath || scene.path == DemoScenePath))
                    throw new InvalidOperationException(
                        "Decal verification generation stopped because a loaded scene is dirty: " + scene.path);
            }
        }

        private static Camera CreateCamera(Transform parent)
        {
            var owner = new GameObject(CameraName);
            owner.transform.SetParent(parent, false);
            owner.transform.SetPositionAndRotation(new Vector3(0f, 8f, -9f),
                Quaternion.LookRotation(new Vector3(0f, -8f, 9f)));
            owner.tag = "MainCamera";
            owner.AddComponent<Omni.Logical.Transform>();
            Camera camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.02f, 0.02f, 0.025f, 1f);
            camera.fieldOfView = 55f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 1000f;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.requiresDepthTexture = true;
            data.antialiasing = AntialiasingMode.None;
            RadialCamera radial = owner.AddComponent<RadialCamera>();
            radial.mode = RadialMode.SmoothLinearLog;
            radial.autoRadialScale = false;
            radial.octaveStep = 1f;
            radial.linearRadius = 10f;
            radial.SetIdentityViewScale();
            OmniVerificationSceneControlsEditorUtility.Install(camera);
            if (!RenderingRegressionRendererModeSelector.TrySelect(camera,
                    RenderingRegressionRenderingMode.Forward, out string reason))
                throw new InvalidOperationException("Decal verification Forward renderer is unavailable: " + reason);
            return camera;
        }

        private static GameObject CreatePrimitive(Transform parent, PrimitiveType type,
            string name, Vector3 position, Vector3 scale, Material material,
            bool excludeBrg = true)
        {
            GameObject owner = GameObject.CreatePrimitive(type);
            owner.name = name;
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = position;
            owner.transform.localScale = scale;
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            owner.AddComponent<Omni.Logical.Transform>();
            if (excludeBrg)
                owner.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
            Renderer renderer = owner.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return owner;
        }

        private static void CreateProjector(Transform parent, Material material)
        {
            var owner = new GameObject(ProjectorName);
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = new Vector3(0f, 1f, 0f);
            owner.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            owner.AddComponent<Omni.Logical.Transform>();
            DecalProjector projector = owner.AddComponent<DecalProjector>();
            projector.material = material;
            projector.pivot = Vector3.zero;
            projector.size = new Vector3(8f, 8f, 4f);
            projector.drawDistance = 1000f;
            projector.fadeScale = 1f;
            projector.fadeFactor = 1f;
        }

        private static void CreateMarkers(Transform parent, Material material)
        {
            // 投影範囲の外側に置き、checker自体の色被覆率と境界の観察を両立させます。
            CreatePrimitive(parent, PrimitiveType.Cube, "Decal Footprint Left",
                new Vector3(-4.15f, 0.04f, 0f), new Vector3(0.08f, 0.08f, 8.3f), material);
            CreatePrimitive(parent, PrimitiveType.Cube, "Decal Footprint Right",
                new Vector3(4.15f, 0.04f, 0f), new Vector3(0.08f, 0.08f, 8.3f), material);
            CreatePrimitive(parent, PrimitiveType.Cube, "Decal Footprint Near",
                new Vector3(0f, 0.04f, -4.15f), new Vector3(8.3f, 0.08f, 0.08f), material);
            CreatePrimitive(parent, PrimitiveType.Cube, "Decal Footprint Far",
                new Vector3(0f, 0.04f, 4.15f), new Vector3(8.3f, 0.08f, 0.08f), material);
        }

        private static void CreateLight(Transform parent)
        {
            var owner = new GameObject("Decal Verification Directional Light");
            owner.transform.SetParent(parent, false);
            owner.transform.localRotation = Quaternion.Euler(55f, -25f, 0f);
            Light light = owner.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = 1f;
            light.shadows = LightShadows.None;
            RenderSettings.sun = light;
        }

        private static Texture2D CreateCheckerTexture()
        {
            const int size = 64;
            var generated = new Texture2D(size, size, TextureFormat.RGBA32, false, false)
            {
                name = "DecalChecker_Texture", filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp, anisoLevel = 0,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = ((x + y) & 1) == 0
                    ? new Color32(0, 255, 255, 255) : new Color32(255, 0, 255, 255);
            generated.SetPixels32(pixels);
            generated.Apply(false, false);
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(CheckerTexturePath);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, CheckerTexturePath);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        private static Texture2D CreateSurfaceCheckerTexture()
        {
            const int size = 64;
            var generated = new Texture2D(size, size, TextureFormat.RGBA32, false, false)
            {
                name = "DecalSurfaceChecker_Texture", filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp, anisoLevel = 0,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = ((x + y) & 1) == 0
                    ? new Color32(255, 32, 32, 255)
                    : new Color32(32, 255, 32, 255);
            generated.SetPixels32(pixels);
            generated.Apply(false, false);
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(SurfaceCheckerTexturePath);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, SurfaceCheckerTexturePath);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        private static Material CreateCheckerMaterial(Texture2D texture)
        {
            // Package shaderは同梱catalog以外の暗黙生成を拒否するため、検証用の元Graphを明示所有します。
            string sourcePath = UnityAssetPathResolver.GetFullPath(PackageDecalGraphPath);
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
                throw new FileNotFoundException("URP Decal Shader Graph was not found.", sourcePath);
            string sourceText = File.ReadAllText(sourcePath);
            if (!File.Exists(CheckerGraphPath) || File.ReadAllText(CheckerGraphPath) != sourceText)
            {
                File.WriteAllText(CheckerGraphPath, sourceText);
                AssetDatabase.ImportAsset(CheckerGraphPath,
                    ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            }
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(CheckerGraphPath);
            if (shader == null) throw new InvalidOperationException("Decal checker source Shader Graph was not imported.");
            Material source = CreateSourceMaterial(CheckerMaterialPath, shader);
            if (!source.HasProperty("Base_Map") || !source.HasProperty("Normal_Blend"))
                throw new InvalidOperationException("URP Decal checker property contract has changed.");
            source.SetTexture("Base_Map", texture);
            source.SetTextureScale("Base_Map", Vector2.one);
            source.SetTextureOffset("Base_Map", Vector2.zero);
            source.SetFloat("Normal_Blend", 0f);
            // 保存するSceneは元のMaterialだけを参照します（Radialの生成物は追跡しない）。
            return source;
        }

        /// <summary>Terminal元Graphを変更せず、同じ通常変換経路へ目視用orange/blue checkerを渡します。</summary>
        internal static Material CreateTerminalCheckerMaterial()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Terminal checker generation requires Edit Mode.");
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(TerminalGraphPath);
            if (shader == null) throw new InvalidOperationException("The original Terminal Decal Graph is unavailable.");
            RequireTerminalProperty(shader, "_BaseMap", ShaderPropertyType.Texture);
            RequireTerminalProperty(shader, "_MaskMap", ShaderPropertyType.Texture);
            RequireTerminalProperty(shader, "_Color", ShaderPropertyType.Color);
            string originalGraph = File.ReadAllText(TerminalGraphPath);
            string originalGuid = AssetDatabase.AssetPathToGUID(TerminalGraphPath);
            EnsureFolder(RenderingRegressionSceneBuilder.Generated + "/Materials");
            Material source = CreateSourceMaterial(TerminalCheckerMaterialPath, shader);
            source.SetTexture("_BaseMap", CreateTerminalCheckerTexture(TerminalCheckerTexturePath, false));
            source.SetTextureScale("_BaseMap", Vector2.one);
            source.SetTextureOffset("_BaseMap", Vector2.zero);
            source.SetColor("_Color", Color.white);
            // 元GraphはMAOSも投影するため、R=metal0/G=occlusion1/A=smoothness0を明示します。
            // BaseMapのalpha=1はAlphaとMAOSAlphaの両方へ元Graphどおり接続されます。
            source.SetTexture("_MaskMap", CreateTerminalCheckerTexture(TerminalCheckerMaskTexturePath, true));
            source.SetTextureScale("_MaskMap", Vector2.one);
            source.SetTextureOffset("_MaskMap", Vector2.zero);
            Material radial = PrepareRadialMaterial(source);
            if (AssetDatabase.GetAssetPath(radial.shader) != TerminalCheckerRadialShaderPath ||
                AssetDatabase.GetAssetPath(radial) != TerminalCheckerRadialMaterialPath ||
                File.ReadAllText(TerminalGraphPath) != originalGraph ||
                AssetDatabase.AssetPathToGUID(TerminalGraphPath) != originalGuid)
                throw new InvalidOperationException("Terminal checker conversion changed source identity or selected a different shader route.");
            RequireTerminalProperty(radial.shader, "_BaseMap", ShaderPropertyType.Texture);
            RequireTerminalProperty(radial.shader, "_MaskMap", ShaderPropertyType.Texture);
            RequireTerminalProperty(radial.shader, "_Color", ShaderPropertyType.Color);
            if (radial.GetTexture("_BaseMap") != source.GetTexture("_BaseMap") ||
                radial.GetTexture("_MaskMap") != source.GetTexture("_MaskMap") ||
                radial.GetColor("_Color") != Color.white || radial.FindPass("DBufferProjector") < 0)
                throw new InvalidOperationException("Terminal checker texture/color/Projector pass contract was not preserved.");
            RadialMaterialConverter.SaveGuidManifest();
            // Radial版の写し（TerminalCheckerRadialMaterialPath）は検証用に用意するだけで、Sceneは元のMaterialを保存します。
            return source;
        }

        /// <summary>
        /// Terminal checkerのRadial版の写しを用意して返します。Sceneが参照しないため、これを使う検証が先に呼びます。
        /// </summary>
        internal static Material EnsureTerminalCheckerRadialMaterial()
        {
            CreateTerminalCheckerMaterial();
            return AssetDatabase.LoadAssetAtPath<Material>(TerminalCheckerRadialMaterialPath);
        }

        /// <summary>元のMaterialのRadial版の写しを用意して返します（無ければ生成し、あれば作り直します）。</summary>
        internal static Material RadialVersionOf(Material source)
        {
            return PrepareRadialMaterial(source);
        }

        /// <summary>
        /// 保存済みのDecal Sceneは元のMaterialだけを参照します。Radial版の写しを参照するSceneを前提にした検証向けに、
        /// 開いたSceneのRendererとDecal Projectorの材質を、Radial版の写しへ差し替えます。Sceneは保存しません。
        /// </summary>
        internal static void UseRadialCopies(Scene scene)
        {
            var cache = new Dictionary<Material, Material>();
            Material Map(Material material)
            {
                if (material == null || RadialMaterialContract.DeclaresRadialTransform(material)) return material;
                if (!cache.TryGetValue(material, out Material radial))
                {
                    // 診断は開始前のasset状態と比べて復元を確かめるため、元のMaterialを保存し直さない。
                    if (!RadialMaterialPreparationService.TryEnsure(material, false,
                            out radial, out _, out string reason))
                        throw new InvalidOperationException("Could not prepare a Radial copy of " + material.name + ": " + reason);
                    cache[material] = radial;
                }
                return radial;
            }
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] materials = renderer.sharedMaterials;
                    bool changed = false;
                    for (int index = 0; index < materials.Length; index++)
                    {
                        Material mapped = Map(materials[index]);
                        if (mapped != materials[index]) { materials[index] = mapped; changed = true; }
                    }
                    if (changed) renderer.sharedMaterials = materials;
                }
                foreach (DecalProjector projector in root.GetComponentsInChildren<DecalProjector>(true))
                {
                    Material mapped = Map(projector.material);
                    if (mapped != projector.material) projector.material = mapped;
                }
            }
        }

        private static void RequireTerminalProperty(Shader shader, string name, ShaderPropertyType type)
        {
            int index = shader.FindPropertyIndex(name);
            if (index < 0 || shader.GetPropertyType(index) != type)
                throw new InvalidOperationException("Terminal Decal Graph property contract changed: " + name + " must be " + type + ".");
        }

        private static Texture2D CreateTerminalCheckerTexture(string path, bool neutralMask)
        {
            int size = neutralMask ? 1 : 16;
            var generated = new Texture2D(size, size, TextureFormat.RGBA32, false, neutralMask)
            {
                name = Path.GetFileNameWithoutExtension(path), filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp, anisoLevel = 0
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = neutralMask ? new Color32(0, 255, 0, 0) :
                    ((x + y) & 1) == 0 ? new Color32(255, 112, 0, 255) : new Color32(0, 80, 255, 255);
            generated.SetPixels32(pixels);
            generated.Apply(false, false);
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        /// <summary>Functions/Decal の各入力を単独で測る元材質を、通常の変換器で準備します。</summary>
        private static void CreateInputCheckerMaterials()
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new InvalidOperationException("URP Lit was not found.");
            string folder = RenderingRegressionSceneBuilder.Generated + "/Materials/";
            // DX11 の RG/AG normal unpack の両方で x が ±0.8 になるパックです。
            Texture2D normalTexture = CreateInputCheckerTexture(folder + "DecalNormalChecker_Texture.asset",
                new Color(.1f, .5f, 1f, 1f), new Color(.9f, .5f, 1f, 1f));
            Texture2D alphaTexture = CreateInputCheckerTexture(folder + "DecalAlphaChecker_Texture.asset",
                Color.white, new Color(1f, 1f, 1f, 0f));
            CreateInputCheckerTexture(LightmapCheckerTexturePath,
                new Color(1f, .03f, .03f, 1f), new Color(.03f, 1f, .03f, 1f));

            foreach (string path in new[] { NormalCheckerMaterialPath, AlphaCheckerMaterialPath, LightmapCheckerMaterialPath })
            {
                Material source = CreateSourceMaterial(path, lit);
                source.SetColor("_BaseColor", Color.white);
                source.SetFloat("_Metallic", 0f);
                source.SetFloat("_Smoothness", 0f);
                source.SetFloat("_EnvironmentReflections", 0f);
                source.SetFloat("_SpecularHighlights", 0f);
                source.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                source.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                if (path == NormalCheckerMaterialPath)
                {
                    source.SetTexture("_BumpMap", normalTexture);
                    source.SetFloat("_BumpScale", 1f);
                    source.EnableKeyword("_NORMALMAP");
                }
                else if (path == AlphaCheckerMaterialPath)
                {
                    source.SetTexture("_BaseMap", alphaTexture);
                    source.SetFloat("_AlphaClip", 1f);
                    source.SetFloat("_Cutoff", .5f);
                    source.EnableKeyword("_ALPHATEST_ON");
                    source.SetOverrideTag("RenderType", "TransparentCutout");
                    source.renderQueue = (int)RenderQueue.AlphaTest;
                }
                PrepareRadialMaterial(source);
            }
        }

        private static Texture2D CreateInputCheckerTexture(string path, Color even, Color odd)
        {
            const int size = 64;
            var generated = new Texture2D(size, size, TextureFormat.RGBAHalf, false, true)
            {
                name = Path.GetFileNameWithoutExtension(path),
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0
            };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = ((x + y) & 1) == 0 ? even : odd;
            generated.SetPixels(pixels);
            generated.Apply(false, false);
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        private static Material CreateSurfaceMaterial(string path, string shaderName, Color color,
            Texture2D baseMap = null)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null) throw new InvalidOperationException("Decal fixture source shader was not found: " + shaderName);
            Material source = CreateSourceMaterial(path, shader);
            source.SetColor("_BaseColor", color);
            if (baseMap != null) source.SetTexture("_BaseMap", baseMap);
            if (source.HasProperty("_Metallic")) source.SetFloat("_Metallic", 0f);
            if (source.HasProperty("_Smoothness")) source.SetFloat("_Smoothness", 0f);
            if (source.HasProperty("_EnvironmentReflections")) source.SetFloat("_EnvironmentReflections", 0f);
            return source;
        }

        private static Material CreateSourceMaterial(string path, Shader shader)
        {
            var generated = new Material(shader) { name = Path.GetFileNameWithoutExtension(path), enableInstancing = true };
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            return existing;
        }

        private static Material PrepareRadialMaterial(Material source)
        {
            EditorUtility.SetDirty(source);
            AssetDatabase.SaveAssetIfDirty(source);
            if (!RadialMaterialPreparationService.TryEnsure(source, true,
                    out Material radial, out _, out string reason))
                throw new InvalidOperationException("Could not prepare Decal verification material: " + reason);
            AssetDatabase.SaveAssetIfDirty(radial);
            return radial;
        }

        private static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
