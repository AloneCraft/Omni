using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Core・デモに含まれる開発メニュー（<c>Window/Omni Development/</c>）は、開発プロジェクトが <c>OMNI_DEVELOPMENT</c> を
    /// 定義したときだけ登録します（配布のパッケージには出しません。囲み方は <c>Packaging/validate_packages.py</c> が配布物で検査します）。
    /// Editor のコードは有効なビルドターゲットの Scripting Define Symbols でコンパイルされるため、
    /// このプロジェクトでビルドする全てのプラットフォームに定義が要ります（定義の無いターゲットへ切り替えるとメニューが消えます）。
    /// </summary>
    public sealed class OmniDevelopmentMenuTests
    {
        private const string Symbol = "OMNI_DEVELOPMENT";

        /// <summary>開発メニューに直接表示する入口。</summary>
        private static readonly string[] DirectMenus =
        {
            "Window/Omni Development/Menu Inventory",
            "Window/Omni Development/Export Omni Package (UPM + Demos)",
            "Window/Omni Development/Export Omni Core (Signed UPM)",
        };

        [TestCase("Standalone")]
        [TestCase("WebGL")]
        public void DevelopmentProject_DefinesOmniDevelopmentForEveryBuiltPlatform(string platform)
        {
            NamedBuildTarget target = platform == "WebGL" ? NamedBuildTarget.WebGL : NamedBuildTarget.Standalone;
            string[] symbols = PlayerSettings.GetScriptingDefineSymbols(target).Split(';');

            Assert.That(
                symbols,
                Does.Contain(Symbol),
                $"{platform} の Scripting Define Symbols に {Symbol} がありません。開発メニューが消えます（Project Settings > Player > Other Settings）。");
        }

        [Test]
        public void DevelopmentMenus_AreRegisteredInTheDevelopmentProject()
        {
            HashSet<string> registered = GetRegisteredMenus();
            Assert.That(registered.Where(menu => menu.StartsWith("Window/Omni Development/", StringComparison.Ordinal)),
                Is.EquivalentTo(DirectMenus));
        }

        [Test]
        public void MenuInventory_RegistersAlongsideBothExportsAndReplacesOldSolarMenus()
        {
            HashSet<string> registered = GetRegisteredMenus();
            Assert.That(registered, Does.Contain("Window/Omni Development/Menu Inventory"));
            Assert.That(registered, Does.Contain("Window/Omni Development/Export Omni Package (UPM + Demos)"));
            Assert.That(registered, Does.Contain("Window/Omni Development/Export Omni Core (Signed UPM)"));
            Assert.That(registered, Does.Not.Contain("Window/Omni/Solar Catalog/Show"));
            Assert.That(registered, Does.Not.Contain("Window/Omni/Solar Catalog/Status"));
            Assert.That(registered, Does.Not.Contain("Window/Omni/SolarSystem/Author Mars Dust"));
            Assert.That(registered, Does.Not.Contain("Window/Omni/SolarSystem/Capture Dust Scale Comparison"));
        }

        [Test]
        public void MenuInventory_ResolvesEveryMovedToolAndProtectsSceneResets()
        {
            const BindingFlags staticMembers = BindingFlags.NonPublic | BindingFlags.Static;
            const BindingFlags entryMembers = BindingFlags.NonPublic | BindingFlags.Instance;
            Type inventory = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
                .Select(assembly => assembly.GetType("Omni.Development.MenuInventory.OmniMenuInventoryWindow"))
                .Single(type => type != null);
            var entries = (Array)inventory.GetField("Integrated", staticMembers).GetValue(null);
            var resolve = inventory.GetMethod("ResolveTool", staticMembers);
            var registered = GetRegisteredMenus();
            Assert.That(entries.Length, Is.GreaterThan(0));
            foreach (object entry in entries)
            {
                object Read(string name) => entry.GetType().GetProperty(name, entryMembers).GetValue(entry);
                string oldPath = (string)Read("Path");
                Assert.That(registered, Does.Not.Contain(oldPath));
                Assert.That(resolve.Invoke(null, new[] { Read("TargetType"), Read("TargetMethod") }), Is.Not.Null, oldPath);
                if (Read("Outputs") is string[] outputs)
                {
                    Assert.That(outputs[0], Does.EndWith(".unity"), oldPath);
                    foreach (string output in outputs)
                        Assert.That((string)Read("Confirmation"), Does.Contain(output), oldPath);
                }
            }

            bool hasUntitled = Enumerable.Range(0, UnityEngine.SceneManagement.SceneManager.sceneCount)
                .Select(UnityEngine.SceneManagement.SceneManager.GetSceneAt)
                .Any(scene => scene.isLoaded && string.IsNullOrEmpty(scene.path));
            var temporary = hasUntitled
                ? default
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                var block = inventory.GetMethod("BlockReason", staticMembers);
                Assert.That((string)block.Invoke(null, new object[] { true, false }), Does.Contain("未保存"));
            }
            finally
            {
                if (temporary.IsValid())
                    EditorSceneManager.CloseScene(temporary, true);
            }
        }

        [Test]
        public void SceneTutorial_RecognizesTheSampleAssetsAndIgnoresSameNamedCopies()
        {
            string quickStart = AssetDatabase.GUIDToAssetPath(OmniSceneTutorial.QuickStartGuid);
            string solarSystem = AssetDatabase.GUIDToAssetPath(OmniSceneTutorial.SolarSystemGuid);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(quickStart), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(solarSystem), Is.Not.Null);
            Assert.That(OmniSceneTutorial.GetLesson(quickStart, quickStart, solarSystem), Is.EqualTo(OmniSceneTutorial.QuickStartGuid));
            Assert.That(OmniSceneTutorial.GetLesson(solarSystem, quickStart, solarSystem), Is.EqualTo(OmniSceneTutorial.SolarSystemGuid));
            Assert.That(OmniSceneTutorial.GetLesson("Assets/Other/SolarSystem.unity", quickStart, solarSystem), Is.Null);
            Assert.That(OmniSceneTutorial.GetLesson(string.Empty, string.Empty, solarSystem), Is.Null);
        }

        private static HashSet<string> GetRegisteredMenus()
        {
            string projectRoot = System.IO.Directory.GetParent(UnityEngine.Application.dataPath)?.FullName;
            Assert.That(projectRoot, Is.Not.Null.And.Not.Empty);
            string assetsRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(projectRoot, "Assets"))
                .TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar) +
                System.IO.Path.DirectorySeparatorChar;

            HashSet<string> assemblyNames = UnityEditor.Compilation.CompilationPipeline
                .GetAssemblies(UnityEditor.Compilation.AssembliesType.Editor)
                .Where(assembly => assembly.sourceFiles.Any(file =>
                    System.IO.Path.GetFullPath(System.IO.Path.IsPathRooted(file) ? file : System.IO.Path.Combine(projectRoot, file))
                        .StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase)))
                .Select(assembly => assembly.name)
                .ToHashSet(StringComparer.Ordinal);

            var registered = new HashSet<string>(StringComparer.Ordinal);
            foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
            {
                if (!assemblyNames.Contains(assembly.GetName().Name))
                {
                    continue;
                }

                foreach (Type type in GetLoadableTypes(assembly))
                {
                    foreach (MethodInfo method in type.GetMethods(
                                 BindingFlags.Public | BindingFlags.NonPublic |
                                 BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        foreach (MenuItem attribute in method.GetCustomAttributes<MenuItem>(false))
                        {
                            registered.Add(attribute.menuItem);
                        }
                    }
                }
            }

            return registered;
        }

        private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                return exception.Types.Where(type => type != null);
            }
        }
    }
}
