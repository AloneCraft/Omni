using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 販売用の新規アセットとして、旧シリアライズ互換とデバッグ用 Tools メニューを
    /// 製品コードへ再導入しないことを検証します。
    /// </summary>
    public sealed class OmniEditorPolicyTests
    {
        [Test]
        public void ProductCode_DoesNotUseFormerlySerializedAs()
        {
            string root = GetProjectRoot();
            string omniRoot = Path.Combine(root, "Assets", "Omni");
            var fileList = new System.Collections.Generic.List<string>();
            foreach (string product in new[] { "Core", "Demos" })
            {
                fileList.AddRange(Directory.GetFiles(Path.Combine(omniRoot, product), "*.cs", SearchOption.AllDirectories));
            }
            string[] files = fileList.ToArray();

            foreach (string file in files)
            {
                if (file.Contains(Path.DirectorySeparatorChar + "Tests" + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string source = File.ReadAllText(file);
                Assert.That(
                    source.Contains("FormerlySerializedAs", StringComparison.Ordinal),
                    Is.False,
                    $"旧互換属性が製品コードに残っています: {file}");
            }
        }

        [Test]
        public void ProductCode_DoesNotRegisterDebugMenus()
        {
            var forbiddenMenus = new List<string>();
            HashSet<string> projectEditorAssemblyNames =
                GetProjectEditorAssemblyNames();

            Assert.That(
                projectEditorAssemblyNames,
                Is.Not.Empty,
                "Assets配下のEditorアセンブリを列挙できませんでした。");

            foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
            {
                if (!projectEditorAssemblyNames.Contains(assembly.GetName().Name))
                {
                    continue;
                }

                foreach (Type type in GetLoadableTypes(assembly))
                {
                    MethodInfo[] methods = type.GetMethods(
                        BindingFlags.Public |
                        BindingFlags.NonPublic |
                        BindingFlags.Static |
                        BindingFlags.Instance);
                    foreach (MethodInfo method in methods)
                    {
                        foreach (MenuItem attribute in method.GetCustomAttributes<MenuItem>(false))
                        {
                            if (IsForbiddenMenuPath(attribute.menuItem))
                            {
                                forbiddenMenus.Add(
                                    $"{attribute.menuItem} ({type.FullName}.{method.Name})");
                            }
                        }
                    }
                }
            }

            Assert.That(
                forbiddenMenus,
                Is.Empty,
                "販売コードにデバッグ／検証メニューが登録されています:" +
                Environment.NewLine + string.Join(Environment.NewLine, forbiddenMenus));
        }

        [Test]
        public void ProductAuthoringMenus_RemainAvailable()
        {
            string root = GetProjectRoot();
            AssertSourceContains(
                root,
                Path.Combine("Assets", "Omni", "Core", "Runtime", "Logical", "Transform.cs"),
                "[AddComponentMenu(\"Omni/Logical Transform\")]");
            AssertSourceContains(
                root,
                Path.Combine("Assets", "Omni", "Demos", "PlanetSurface", "Runtime", "PlanetSurfaceDefinition.cs"),
                "[CreateAssetMenu(menuName = \"Omni/Planet Surface Definition\")]");
            AssertSourceContains(
                root,
                Path.Combine("Assets", "Omni", "Core", "Runtime", "Celestial", "Runtime", "CelestialCatalogAsset.cs"),
                "[CreateAssetMenu(fileName=\"CelestialCatalog\",menuName=\"Omni/Celestial/Catalog\")]");
        }

        [Test]
        public void GalaxyAutomation_DoesNotDependOnMenuPaths()
        {
            string root = GetProjectRoot();
            string automationPath = Path.Combine(
                root, "Assets", "Omni", "Development", "Tools", "Editor", "ProjectAutomation",
                "OmniOpenEditorAutomation.cs");
            string source = File.ReadAllText(automationPath);

            Assert.That(
                source.Contains("ExecuteMenuItem", StringComparison.Ordinal),
                Is.False,
                "Galaxy automation must call builders directly instead of editor menu paths.");
            Assert.That(
                source.Contains("Rebuild Sphere Meshes", StringComparison.Ordinal),
                Is.False,
                "Galaxy sphere automation must not embed a menu path.");
            Assert.That(
                source.Contains("Rebuild Shows", StringComparison.Ordinal),
                Is.False,
                "Galaxy show automation must not embed a menu path.");
        }

        private static string GetProjectRoot()
        {
            string root = Directory.GetParent(Application.dataPath)?.FullName;
            Assert.That(root, Is.Not.Null.And.Not.Empty);
            return root;
        }

        private static HashSet<string> GetProjectEditorAssemblyNames()
        {
            string projectRoot = GetProjectRoot();
            string assetsRoot = Path.GetFullPath(Path.Combine(projectRoot, "Assets"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;

            return UnityEditor.Compilation.CompilationPipeline
                .GetAssemblies(UnityEditor.Compilation.AssembliesType.Editor)
                .Where(assembly => assembly.sourceFiles.Any(sourceFile =>
                    IsUnderAssets(sourceFile, projectRoot, assetsRoot)))
                .Select(assembly => assembly.name)
                .ToHashSet(StringComparer.Ordinal);
        }

        private static bool IsUnderAssets(
            string sourceFile,
            string projectRoot,
            string assetsRoot)
        {
            string fullPath = Path.IsPathRooted(sourceFile)
                ? Path.GetFullPath(sourceFile)
                : Path.GetFullPath(Path.Combine(projectRoot, sourceFile));
            return fullPath.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase);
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

        /// <summary>
        /// 開発ツールは <c>Window/Omni Development/</c>、検証Scene固有の操作はそのSceneのOverlay／Inspectorに置くため、
        /// <c>Tools/Omni/</c> 配下は検証・開発用途を含めて登録しません。
        /// </summary>
        private static bool IsForbiddenMenuPath(string menuPath)
        {
            return menuPath.StartsWith("Omni/", StringComparison.Ordinal) ||
                menuPath.StartsWith("Tools/Omni/", StringComparison.Ordinal) ||
                menuPath.StartsWith("Window/Omni/", StringComparison.Ordinal) ||
                string.Equals(menuPath, "Tools/Open Verification Scene", StringComparison.Ordinal) ||
                menuPath.StartsWith("Tools/MetaHuman/", StringComparison.Ordinal);
        }

        private static void AssertSourceContains(string root,string relativePath,string expected)
        {
            string path = Path.Combine(root, relativePath);
            Assert.That(File.Exists(path), Is.True, $"販売用オーサリング定義が見つかりません: {path}");
            Assert.That(File.ReadAllText(path), Does.Contain(expected));
        }
    }
}
