using System;
using System.IO;
using NUnit.Framework;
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
            string[] files = Directory.GetFiles(omniRoot, "*.cs", SearchOption.AllDirectories);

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
        public void ProductCode_DoesNotRegisterToolsOmniMenu()
        {
            string root = GetProjectRoot();
            string assetsRoot = Path.Combine(root, "Assets");
            string[] files = Directory.GetFiles(assetsRoot, "*.cs", SearchOption.AllDirectories);

            foreach (string file in files)
            {
                if (file.Contains(Path.DirectorySeparatorChar + "Tests" + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string source = File.ReadAllText(file);
                Assert.That(
                    source.Contains("Tools/Omni", StringComparison.Ordinal),
                    Is.False,
                    $"削除対象の Tools/Omni が残っています: {file}");
            }
        }

        [Test]
        public void GalaxyAutomation_DoesNotDependOnMenuPaths()
        {
            string root = GetProjectRoot();
            string automationPath = Path.Combine(
                root, "Assets", "_Project", "Editor", "OmniOpenEditorAutomation.cs");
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
    }
}
