using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 開発用の Omni メニューを Developer の再表示入口に集約し、既存の操作に到達できることを確認します。
    /// Editor のコードは有効なビルドターゲットの Scripting Define Symbols でコンパイルされるため、
    /// このプロジェクトでビルドする全てのプラットフォームに定義が要ります（定義の無いターゲットへ切り替えるとメニューが消えます）。
    /// </summary>
    public sealed class OmniDevelopmentMenuTests
    {
        private const string Symbol = "OMNI_DEVELOPMENT";

        private const string DeveloperMenu = "Window/Omni Developer";

        [Test]
        public void DeveloperWindow_FilePickersHaveAValidDirectoryBeforeFirstSelection()
        {
            var type = Type.GetType("Omni.Development.MenuInventory.OmniDeveloperCommands, Omni.MenuInventory", true);
            var resolve = type.GetMethod("PickerDirectory", BindingFlags.Static | BindingFlags.NonPublic);
            string fallback = UnityEngine.Application.dataPath;
            foreach (string unset in new[] { null, "", " ", "invalid\0file.tgz" })
                Assert.That(resolve.Invoke(null, new object[] { unset, false, fallback }), Is.EqualTo(fallback));
            string project = System.IO.Path.GetDirectoryName(fallback);
            string manifest = System.IO.Path.Combine(project, "Packages", "manifest.json");
            Assert.That(resolve.Invoke(null, new object[] { manifest, false, fallback }),
                Is.EqualTo(System.IO.Path.GetDirectoryName(manifest)));
        }

        [Test]
        public void DeveloperWindow_ShowsInputsAndProjectScopeAtNarrowWidth()
        {
            var type = Type.GetType("Omni.Development.MenuInventory.OmniMenuInventoryWindow, Omni.MenuInventory", true);
            var window = (EditorWindow)UnityEngine.ScriptableObject.CreateInstance(type);
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            try
            {
                window.position = new UnityEngine.Rect(0, 0, 500, 600);
                type.GetMethod("CreateGUI", members).Invoke(window, null);
                var section = type.GetField("m_Section", members);
                void Open(string name)
                {
                    section.SetValue(window, Enum.Parse(section.FieldType, name));
                    type.GetMethod("ShowSection", members).Invoke(window, null);
                }
                bool HasButton(string text) => window.rootVisualElement.Query<Button>().ToList().Any(b => b.text == text);
                Open("Urp");
                Assert.That(HasButton("選んだ Unity 用のシェーダーを作る"), Is.True);
                Assert.That(window.rootVisualElement.Query<Label>().ToList().Any(l =>
                    l.text.Contains("今開いているプロジェクト") && l.text.Contains(UnityEngine.Application.unityVersion)), Is.True);
                Assert.That(window.rootVisualElement.Query<Button>().ToList().Single(b =>
                    b.text == "この変更を Omni の配布物に反映する").enabledSelf, Is.False);
                Open("Verification");
                Assert.That(HasButton("起動する Unity Editor（Unity.exe）を選ぶ…"), Is.True);
                Assert.That(HasButton("テストする Omni 本体（.tgz）を選ぶ…"), Is.True);
                Assert.That(HasButton("読み込みプロジェクトのフォルダーを選ぶ…"), Is.True);
                Open("Distribution");
                Assert.That(HasButton("Omni 本体のみを書き出す"), Is.True);
                Assert.That(HasButton("Quick Start：初期状態に戻す"), Is.False);
                Open("Tools");
                Assert.That(HasButton("Quick Start：初期状態に戻す"), Is.True);
            }
            // 表示していない窓なので、Close ではなく破棄します(Close は親の窓が無いと例外になります)。
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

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
        public void DeveloperWindow_IsTheOnlyOmniDevelopmentMenu()
        {
            HashSet<string> registered = GetRegisteredMenus();
            Assert.That(registered, Does.Contain(DeveloperMenu));
            Assert.That(registered.Where(menu => menu.StartsWith("Window/Omni Development/", StringComparison.Ordinal) ||
                menu.StartsWith("Window/Omni/", StringComparison.Ordinal) || menu.StartsWith("Omni/", StringComparison.Ordinal)),
                Is.Empty);
            Assert.That(AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Developer/Editor/MenuInventory/OmniMenuInventoryWindow.cs"),
                Is.Not.Null);
        }

        [Test]
        public void DeveloperWindow_ResolvesEveryMovedToolAndProtectsSceneResets()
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
                if (oldPath == "Window/Omni Development/対数レンダリングの描画確認" &&
                    UnityEngine.Application.platform != UnityEngine.RuntimePlatform.WindowsEditor)
                    continue;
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
