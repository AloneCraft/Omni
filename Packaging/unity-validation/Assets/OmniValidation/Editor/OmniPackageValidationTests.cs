using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.UI;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using PackageSource = UnityEditor.PackageManager.PackageSource;

namespace OmniPackageValidation
{
    /// <summary>
    /// 配布物を実際に Unity へ入れたプロジェクトで、Package Manager から使えることを確かめる検査です。
    /// Developer CLI の <c>release prepare-validation</c> がプロジェクトの直下に <c>OmniExpected.json</c> を書きます。
    /// このテストが走ること自体が「配布物が正しくコンパイルできた」ことの証拠です（コンパイルできなければテストが読み込めません）。
    /// </summary>
    public sealed class OmniPackageValidationTests
    {
        private const string CoreName = "com.alonecraft.omni";
        private const string SamplesName = "com.alonecraft.omni.samples";

        [Serializable]
        private sealed class Expected
        {
            public string version = null;
            public string unity = null;
            public string urp = null;
            public string coreSha256 = null;
            public bool core = false;
            public bool coreOnly = false;
            public bool samples = false;
            public bool demo = false;
        }

        private static Expected Load()
        {
            string path = Path.GetFullPath("OmniExpected.json");
            Assert.That(File.Exists(path), Is.True, "OmniExpected.json is missing.");
            return JsonUtility.FromJson<Expected>(File.ReadAllText(path));
        }

        [Test]
        public void ScriptsCompileWithoutErrors()
        {
            Assert.That(EditorUtility.scriptCompilationFailed, Is.False, "Script compilation failed.");
        }

        [Test]
        public void CorePackageIsRecognizedByThePackageManager()
        {
            Expected expected = Load();
            if (!expected.core)
            {
                Assert.Ignore("This project does not install the core package.");
            }

            PackageInfo info = PackageInfo.FindForPackageName(CoreName);
            Assert.That(info, Is.Not.Null, CoreName + " is not known to the Package Manager.");
            Assert.That(info.version, Is.EqualTo(expected.version));
            Assert.That(info.source, Is.EqualTo(PackageSource.LocalTarball).Or.EqualTo(PackageSource.Local),
                "The package should come from a tarball.");
            Assert.That(info.assetPath, Is.EqualTo("Packages/" + CoreName));
            Assert.That(info.displayName, Is.EqualTo("Omni"));
            CollectionAssert.IsSubsetOf(
                new[] { "com.unity.render-pipelines.universal", "com.unity.inputsystem" },
                info.dependencies.Select(dependency => dependency.name).ToArray());

            if (!string.IsNullOrEmpty(expected.unity))
            {
                Assert.That(Application.unityVersion, Is.EqualTo(expected.unity));
                foreach (string name in new[] { "com.unity.render-pipelines.universal", "com.unity.visualeffectgraph" })
                {
                    PackageInfo dependency = PackageInfo.FindForPackageName(name);
                    Assert.That(dependency, Is.Not.Null, name);
                    Assert.That(dependency.version, Is.EqualTo(expected.urp), name);
                }
                using var archive = File.OpenRead(Path.Combine("Packages", $"Omni-{expected.version}.tgz"));
                using var sha256 = SHA256.Create();
                string observed = BitConverter.ToString(sha256.ComputeHash(archive)).Replace("-", "").ToLowerInvariant();
                Assert.That(observed, Is.EqualTo(expected.coreSha256), "Core archive used by this validation project");
            }
        }

        [Test]
        public void CoreRuntimeAssembliesAreLoaded()
        {
            Expected expected = Load();
            if (!expected.core)
            {
                Assert.Ignore("This project does not install the core package.");
            }

            string[] loaded = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetName().Name).ToArray();
            foreach (string assembly in new[] { "Radial.Runtime", "Omni.Converter", "Omni.Editor", "Omni.Manager",
                         "Omni.BatchRendering.Runtime" })
            {
                CollectionAssert.Contains(loaded, assembly, assembly + " is not loaded.");
            }

            Type camera = Type.GetType("Omni.RadialCamera, Radial.Runtime");
            Assert.That(camera, Is.Not.Null, "Omni.RadialCamera could not be resolved.");
            Assert.That(typeof(MonoBehaviour).IsAssignableFrom(camera), Is.True);
            Assert.That(Type.GetType("Omni.Logical.Transform, Radial.Runtime"), Is.Not.Null);
            Type paths = Type.GetType("Omni.OmniProductPaths, Radial.Runtime");
            Assert.That(paths, Is.Not.Null);
            Assert.That(paths.GetProperty("Root").GetValue(null), Is.EqualTo("Packages/" + CoreName),
                "The product root must resolve to the installed package.");
        }

        [Test]
        public void CoreComparisonSceneOpensWithStandardCamera()
        {
            Expected expected = Load();
            if (!expected.coreOnly)
            {
                Assert.Ignore("Run this test in the isolated Core installation.");
            }

            foreach (string optional in new[] { "com.unity.cinemachine", "com.unity.timeline", "com.unity.entities" })
            {
                Assert.That(PackageInfo.FindForPackageName(optional), Is.Null, optional);
            }

            Assert.That(AssetDatabase.GUIDToAssetPath("8fff3a104c875574f981785a8f094381"), Is.Empty,
                "The Cinemachine prefab must stay unimported in a clean standard-camera installation.");
            Sample sample = Sample.FindByPackage(CoreName, null).Single(item => item.displayName == "Quick Start");
            Assert.That(sample.Import(Sample.ImportOptions.OverridePreviousImports), Is.True);
            AssetDatabase.Refresh();
            string scenePath = Path.GetRelativePath(Path.GetFullPath("."), Path.GetFullPath(sample.importPath)).Replace('\\', '/') + "/QuickStart.unity";
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Assert.That(scene.isLoaded, Is.True);
            Assert.That(CountMissingScripts(scene), Is.Zero);
            Assert.That(scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>()), Is.Not.Empty);
            Assert.That(scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>()), Is.Not.Empty);
            Assert.That(GraphicsSettings.currentRenderPipeline?.GetType().Name, Is.EqualTo("UniversalRenderPipelineAsset"));
            Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null),
                "This acceptance test requires a graphics device.");
            Camera camera = Camera.main;
            Assert.That(camera, Is.Not.Null, "Quick Start requires a tagged Main Camera.");
            var subject = GameObject.Find("Sphere 10 m");
            Assert.That(subject, Is.Not.Null, "The near comparison sphere is missing.");
            var nearBody = subject.GetComponent<Renderer>();
            Assert.That(nearBody, Is.Not.Null);
            Assert.That(nearBody.enabled, Is.True);
            var target = RenderTexture.GetTemporary(256, 256, 24, RenderTextureFormat.ARGB32);
            var readback = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try
            {
                var request = new RenderPipeline.StandardRequest { destination = target };
                Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
                Color32[] Capture()
                {
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    RenderTexture.active = target;
                    readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    return readback.GetPixels32();
                }

                var visible = Capture();
                nearBody.enabled = false;
                var hidden = Capture();
                int changed = 0;
                for (int i = 0; i < visible.Length; i++)
                {
                    if (Math.Abs(visible[i].r - hidden[i].r) + Math.Abs(visible[i].g - hidden[i].g) +
                        Math.Abs(visible[i].b - hidden[i].b) > 12)
                    {
                        changed++;
                    }
                }
                Assert.That(changed, Is.GreaterThan(16), "Hiding the near sphere must change the rendered image.");
            }
            finally
            {
                nearBody.enabled = true;
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(readback);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        [Test]
        public void DevelopmentMenusAreNotRegistered()
        {
            Expected expected = Load();
            if (!expected.core)
            {
                Assert.Ignore("This project does not install the core package.");
            }

            // 配布先では開発ウィンドウの再表示入口も従来の開発メニューも登録されない。
            var registered = new List<string>();
            var inspected = new List<string>();
            foreach (var assembly in CompilationPipeline.GetAssemblies(AssembliesType.Editor))
            {
                if (!assembly.sourceFiles.Any(file => file.StartsWith("Packages/" + CoreName + "/", StringComparison.Ordinal) ||
                                                      file.StartsWith("Assets/Samples/Omni/", StringComparison.Ordinal)))
                {
                    continue;
                }

                System.Reflection.Assembly loaded = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(candidate => candidate.GetName().Name == assembly.name);
                if (loaded == null)
                {
                    continue;
                }

                inspected.Add(assembly.name);
                foreach (Type type in LoadableTypes(loaded))
                {
                    foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                  BindingFlags.Static | BindingFlags.Instance |
                                                                  BindingFlags.DeclaredOnly))
                    {
                        foreach (MenuItem attribute in method.GetCustomAttributes<MenuItem>(false))
                        {
                            if (attribute.menuItem == "Window/Omni Developer" ||
                                attribute.menuItem.StartsWith("Window/Omni Development/", StringComparison.Ordinal))
                            {
                                registered.Add(attribute.menuItem + " (" + type.FullName + "." + method.Name + ")");
                            }
                        }
                    }
                }
            }

            Assert.That(inspected, Does.Contain("Omni.Editor"),
                "The Omni editor assemblies were not found, so this check would pass without looking at anything.");
            Assert.That(AppDomain.CurrentDomain.GetAssemblies().Any(assembly =>
                assembly.GetName().Name == "Omni.MenuInventory"), Is.False,
                "The developer-only window assembly must not be shipped.");
            Assert.That(registered, Is.Empty,
                "Development menus must be registered only under OMNI_DEVELOPMENT:\n" + string.Join("\n", registered));
        }

        private static Type[] LoadableTypes(System.Reflection.Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                return exception.Types.Where(type => type != null).ToArray();
            }
        }

        [Test]
        public void SamplesAreListedAndCanBeImported()
        {
            Expected expected = Load();
            if (!expected.samples)
            {
                Assert.Ignore("This project does not install the samples package.");
            }

            PackageInfo info = PackageInfo.FindForPackageName(SamplesName);
            Assert.That(info, Is.Not.Null, SamplesName + " is not known to the Package Manager.");
            Assert.That(info.version, Is.EqualTo(expected.version));
            Assert.That(info.dependencies.Any(dependency => dependency.name == CoreName && dependency.version == expected.version),
                Is.True, "The samples package must depend on the same version of the core package.");

            var samples = Sample.FindByPackage(SamplesName, null).ToList();
            Assert.That(samples.Count, Is.GreaterThan(0), "No sample is listed.");
            Sample quickStart = samples.FirstOrDefault(sample => sample.displayName == "Quick Start");
            Assert.That(quickStart.displayName, Is.EqualTo("Quick Start"));
            Assert.That(quickStart.Import(Sample.ImportOptions.OverridePreviousImports), Is.True, "Sample.Import failed.");
            AssetDatabase.Refresh();

            string import = quickStart.importPath.Replace('\\', '/');
            string root = Path.GetFullPath(".").Replace('\\', '/').TrimEnd('/') + "/";
            if (import.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                import = import.Substring(root.Length);
            }

            string scenePath = import + "/QuickStart.unity";
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath), Is.Not.Null, scenePath);
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Assert.That(CountMissingScripts(scene), Is.Zero, "The sample scene has missing scripts.");
            int logical = scene.GetRootGameObjects()
                .SelectMany(root2 => root2.GetComponentsInChildren<Component>(true))
                .Count(component => component != null && component.GetType().FullName == "Omni.Logical.Transform");
            Assert.That(logical, Is.GreaterThanOrEqualTo(4));
        }

        [Test]
        public void DemoScenesOpenWithoutMissingScripts()
        {
            Expected expected = Load();
            if (!expected.demo)
            {
                Assert.Ignore("This project is not the demo project.");
            }

            Assert.That(GraphicsSettings.defaultRenderPipeline?.GetType().Name,
                Is.EqualTo("UniversalRenderPipelineAsset"), "The demo project's default URP asset did not resolve.");
            Assert.That(GraphicsSettings.currentRenderPipeline?.GetType().Name,
                Is.EqualTo("UniversalRenderPipelineAsset"), "The demo project's active quality must use URP.");
            var pipeline = new SerializedObject(GraphicsSettings.currentRenderPipeline);
            SerializedProperty renderers = pipeline.FindProperty("m_RendererDataList");
            int rendererIndex = pipeline.FindProperty("m_DefaultRendererIndex").intValue;
            Assert.That(rendererIndex, Is.InRange(0, renderers.arraySize - 1));
            UnityEngine.Object renderer = renderers.GetArrayElementAtIndex(rendererIndex).objectReferenceValue;
            Assert.That(renderer, Is.Not.Null, "The demo's default Universal Renderer did not resolve.");
            SerializedProperty features = new SerializedObject(renderer).FindProperty("m_RendererFeatures");
            Assert.That(Enumerable.Range(0, features.arraySize)
                .Select(i => features.GetArrayElementAtIndex(i).objectReferenceValue)
                .Any(feature => feature != null && feature.GetType().FullName ==
                    "VirtualizedGeometry.VirtualGeometryRenderFeature" &&
                    new SerializedObject(feature).FindProperty("m_Active").boolValue),
                Is.True, "The demo's default renderer must draw Virtual Geometry.");
            string moonPacks = Path.Combine(Application.streamingAssetsPath, "MoonPacks");
            foreach (string layer in new[] { "height", "albedo" })
            {
                for (int face = 0; face < 6; face++)
                {
                    string pack = Path.Combine(moonPacks, $"moon-{layer}-f{face}.otp");
                    Assert.That(File.Exists(pack), Is.True, $"The demo's Moon pack is missing: {pack}");
                }
            }

            string root = "Assets/Samples/Omni/" + expected.version + "/Demos";
            Assert.That(AssetDatabase.IsValidFolder(root), Is.True, root);
            string[] scenes = AssetDatabase.FindAssets("t:Scene", new[] { root })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            Assert.That(scenes.Length, Is.GreaterThanOrEqualTo(3));
            foreach (string path in scenes)
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                Assert.That(CountMissingScripts(scene), Is.Zero, path + " has missing scripts.");
            }

            foreach (string name in new[] { "EarthToMoon/EarthToMoon.unity", "SolarSystem/SolarSystem.unity", "CosmicScale/CosmicScale.unity" })
            {
                CollectionAssert.Contains(scenes, root + "/" + name);
            }
        }

        private static int CountMissingScripts(UnityEngine.SceneManagement.Scene scene)
        {
            int missing = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                {
                    missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject);
                }
            }

            return missing;
        }
    }
}
