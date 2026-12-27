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
            HashSet<string> productAssemblyNames = GetProductAssemblyNames();

            Assert.That(
                productAssemblyNames,
                Does.Contain("Omni.Manager"),
                "Assets/Omni配下のアセンブリを列挙できませんでした。");

            foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
            {
                if (!productAssemblyNames.Contains(assembly.GetName().Name))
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

        /// <summary>
        /// 開発用のコード(Assets/Developer。配布に入らない)は、右クリックの Create とプロジェクトウィンドウのメニューを
        /// 製品の「Omni」ではなく「Omni Development」の下に出す(開発用と分かるように。2026-11-17 利用者の指示)。
        /// </summary>
        [Test]
        public void DevelopmentCode_UsesDevelopmentAssetMenus()
        {
            // 文字列の検索では資産のパス("Assets/Developer/...")とメニューを区別できないので、登録された属性を読む。
            string projectRoot = GetProjectRoot();
            string developmentRoot = Path.GetFullPath(Path.Combine(projectRoot, "Assets", "Developer"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var developmentAssemblies = new HashSet<string>(StringComparer.Ordinal);
            foreach (var type in new[] { UnityEditor.Compilation.AssembliesType.Editor, UnityEditor.Compilation.AssembliesType.PlayerWithoutTestAssemblies })
            {
                foreach (UnityEditor.Compilation.Assembly assembly in UnityEditor.Compilation.CompilationPipeline.GetAssemblies(type))
                {
                    if (assembly.sourceFiles.Length > 0 && assembly.sourceFiles.All(file =>
                            IsUnderAssets(file, projectRoot, developmentRoot)))
                    {
                        developmentAssemblies.Add(assembly.name);
                    }
                }
            }
            Assert.That(developmentAssemblies, Is.Not.Empty, "Assets/Developer のアセンブリを列挙できませんでした。");
            var violations = new List<string>();
            foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
            {
                if (!developmentAssemblies.Contains(assembly.GetName().Name))
                {
                    continue;
                }
                foreach (Type type in GetLoadableTypes(assembly))
                {
                    foreach (UnityEngine.CreateAssetMenuAttribute create in type.GetCustomAttributes<UnityEngine.CreateAssetMenuAttribute>(false))
                    {
                        if (create.menuName != null && create.menuName.StartsWith("Omni/", StringComparison.Ordinal))
                        {
                            violations.Add($"Create/{create.menuName} ({type.FullName})");
                        }
                    }
                    foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
                    {
                        foreach (MenuItem item in method.GetCustomAttributes<MenuItem>(false))
                        {
                            if (item.menuItem.StartsWith("Assets/Create/Omni/", StringComparison.Ordinal) ||
                                item.menuItem.StartsWith("Assets/Omni/", StringComparison.Ordinal))
                            {
                                violations.Add($"{item.menuItem} ({type.FullName}.{method.Name})");
                            }
                        }
                    }
                }
            }
            Assert.That(violations, Is.Empty,
                "開発用のメニューが製品の「Omni」の下にあります(「Omni Development」へ移す):" +
                Environment.NewLine + string.Join(Environment.NewLine, violations));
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
                Path.Combine("Assets", "Omni", "Core", "Runtime", "Celestial", "Runtime", "CelestialCatalogAsset.cs"),
                "[CreateAssetMenu(fileName=\"CelestialCatalog\",menuName=\"Omni/Celestial/Catalog\")]");
        }

        [Test]
        public void GalaxyAutomation_DoesNotDependOnMenuPaths()
        {
            string root = GetProjectRoot();
            string automationPath = Path.Combine(
                root, "Assets", "Developer", "Editor", "ProjectAutomation",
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

        // 層の参照の決まりの、今ある例外（直すかは利用者が決める。直したら消す）。
        private static readonly HashSet<string> s_KnownLayerExceptions = new HashSet<string>(StringComparer.Ordinal)
        {
            // 試験段階の見本どうしの参照(VoidDebris が VoidMegastructure の部品を使う)。共通の部品へ移すかは未定。
            "Omni.PcgWfc.Dots -> Omni.PcgWfc.VirtualObject",
            "Omni.PcgWfc.Dots.Editor -> Omni.PcgWfc.VirtualObject",
            // 2026-11-19 に月の共通の部品を Demos/Shared/Moon（Omni.Demos.Moon）へ移し、EarthToMoon → Moon の例外は無くなった。
        };

        /// <summary>
        /// 一部分だけを取り込んでもコンパイルできるように、層の参照の向きを守る（DevelopmentDocs/Architecture.md の「層と組み合わせ」）。
        /// Core はほかの層を参照しない。Extensions・Experimental の部品は Core（と Extensions）だけ。VirtualGeometry と VirtualObject は互いを参照せず、
        /// 両方を参照してよいのは橋渡し（Experimental/Core/VirtualGeometry/VirtualObjectBridge）だけ。デモは Core・Extensions・Experimental・Demos/Shared だけ。
        /// </summary>
        [Test]
        public void DistributedLayers_ReferenceOnlyAllowedLayers()
        {
            string omniRoot = Path.Combine(GetProjectRoot(), "Assets", "Omni");
            var parts = new Dictionary<string, string>(StringComparer.Ordinal);
            var references = new Dictionary<string, string[]>(StringComparer.Ordinal);
            var guids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(omniRoot, "*.asmdef", SearchOption.AllDirectories))
            {
                string relative = file.Substring(omniRoot.Length + 1).Replace('\\', '/');
                string[] segments = relative.Split('/');
                var definition = JsonUtility.FromJson<AssemblyDefinitionText>(File.ReadAllText(file));
                string part = segments[0] == "Core" ? segments[0]
                    : segments[0] == "Experimental" ? string.Join("/", segments.Take(3)) : segments[0] + "/" + segments[1];
                if (relative.StartsWith(BridgePart + "/", StringComparison.Ordinal)) part = BridgePart;
                parts[definition.name] = part;
                references[definition.name] = definition.references ?? Array.Empty<string>();
                string meta = File.ReadAllText(file + ".meta");
                int guidAt = meta.IndexOf("guid: ", StringComparison.Ordinal);
                if (guidAt >= 0) guids["GUID:" + meta.Substring(guidAt + 6, 32)] = definition.name;
            }
            Assert.That(parts.ContainsValue("Experimental/Core/VirtualGeometry") && parts.ContainsValue("Experimental/Core/VirtualObject") && parts.ContainsValue(BridgePart),
                Is.True, "VirtualGeometry・VirtualObject・橋渡しの asmdef を見つけられませんでした。");

            var violations = new List<string>();
            foreach (KeyValuePair<string, string> pair in parts)
            {
                foreach (string raw in references[pair.Key])
                {
                    string target = guids.TryGetValue(raw, out string named) ? named : raw;
                    if (!parts.TryGetValue(target, out string targetPart) || targetPart == pair.Value) continue;
                    string edge = pair.Key + " -> " + target;
                    if (!IsAllowedLayerReference(pair.Value, targetPart) && !s_KnownLayerExceptions.Contains(edge))
                    {
                        violations.Add(edge + " (" + pair.Value + " -> " + targetPart + ")");
                    }
                }
            }
            Assert.That(violations, Is.Empty, "層の参照の決まりに反しています:\n" + string.Join("\n", violations));
        }

        private const string BridgePart = "Experimental/Core/VirtualGeometry/VirtualObjectBridge";

        private static bool IsAllowedLayerReference(string from, string to)
        {
            if (from == "Core") return false;
            if (to == "Core") return true;
            if (from == BridgePart) return to == "Experimental/Core/VirtualGeometry" || to == "Experimental/Core/VirtualObject";
            if (from.StartsWith("Extensions/", StringComparison.Ordinal)) return false;
            if (from.StartsWith("Experimental/Core/", StringComparison.Ordinal)) return to.StartsWith("Extensions/", StringComparison.Ordinal);
            if (from.StartsWith("Demos/", StringComparison.Ordinal) || from.StartsWith("Experimental/Demos/", StringComparison.Ordinal))
            {
                return to.StartsWith("Extensions/", StringComparison.Ordinal) ||
                       to.StartsWith("Experimental/Core/", StringComparison.Ordinal) ||
                       to == "Demos/Shared";
            }
            return false;
        }

        [Serializable]
        private sealed class AssemblyDefinitionText
        {
            public string name;
            public string[] references;
        }

        private static string GetProjectRoot()
        {
            string root = Directory.GetParent(Application.dataPath)?.FullName;
            Assert.That(root, Is.Not.Null.And.Not.Empty);
            return root;
        }

        /// <summary>配る側(Assets/Omni)のコードを含むアセンブリです。配らない Assets/Developer の道具と試験は対象にしません。</summary>
        private static HashSet<string> GetProductAssemblyNames()
        {
            string projectRoot = GetProjectRoot();
            string assetsRoot = Path.GetFullPath(Path.Combine(projectRoot, "Assets", "Omni"))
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
                string.Equals(menuPath, "Tools/Open Verification Scene", StringComparison.Ordinal);
        }

        private static void AssertSourceContains(string root,string relativePath,string expected)
        {
            string path = Path.Combine(root, relativePath);
            Assert.That(File.Exists(path), Is.True, $"販売用オーサリング定義が見つかりません: {path}");
            Assert.That(File.ReadAllText(path), Does.Contain(expected));
        }
    }
}
