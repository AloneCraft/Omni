using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.UI;
using UnityEditor.SceneManagement;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using PackageSource = UnityEditor.PackageManager.PackageSource;

namespace OmniPackageValidation
{
    /// <summary>
    /// 配布物を実際に Unity へ入れたプロジェクトで、Package Manager から使えることを確かめる検査です。
    /// プロジェクトの直下の <c>OmniExpected.json</c>（make_validation_project.py が書く）に期待値があります。
    /// このテストが走ること自体が「配布物が正しくコンパイルできた」ことの証拠です（コンパイルできなければテストが読み込めません）。
    /// </summary>
    public sealed class OmniPackageValidationTests
    {
        private const string CoreName = "com.omni.rendering";
        private const string SamplesName = "com.omni.rendering.samples";

        [Serializable]
        private sealed class Expected
        {
            public string version;
            public bool core;
            public bool samples;
            public bool demo;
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
                         "Omni.BatchRendering.Runtime", "OmniVerification.Runtime" })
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
        public void HubSceneCanBeLoadedFromThePackage()
        {
            Expected expected = Load();
            if (!expected.core)
            {
                Assert.Ignore("This project does not install the core package.");
            }

            string hub = "Packages/" + CoreName + "/Verification/Hub.unity";
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(hub), Is.Not.Null, "Hub scene is not imported.");
            // 読み取り専用の package の Scene は、開くときにダイアログが出て自動実行が止まるので、複製して開く。
            string copy = "Assets/OmniValidation/HubCopy.unity";
            AssetDatabase.DeleteAsset(copy);
            Assert.That(AssetDatabase.CopyAsset(hub, copy), Is.True);
            var scene = EditorSceneManager.OpenScene(copy, OpenSceneMode.Single);
            Assert.That(scene.isLoaded, Is.True);
            Assert.That(CountMissingScripts(scene), Is.Zero, "Hub has missing scripts.");
        }

        [Test]
        public void DevelopmentMenusAreNotRegistered()
        {
            Expected expected = Load();
            if (!expected.core)
            {
                Assert.Ignore("This project does not install the core package.");
            }

            // 開発用のメニュー（Window/Omni Development/）は、開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する。
            // 配布のパッケージを入れた利用者のメニューには出ない。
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
                            if (attribute.menuItem.StartsWith("Window/Omni Development/", StringComparison.Ordinal))
                            {
                                registered.Add(attribute.menuItem + " (" + type.FullName + "." + method.Name + ")");
                            }
                        }
                    }
                }
            }

            Assert.That(inspected, Does.Contain("OmniVerification.Editor"),
                "The Omni editor assemblies were not found, so this check would pass without looking at anything.");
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
