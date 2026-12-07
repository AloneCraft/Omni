using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Tests
{
    /// <summary>検証一覧から Fixtures の Scene を開けることを確認します。</summary>
    public sealed class FunctionsVerificationLauncherBuilderTests
    {
        [Test]
        public void CollectEntries_CoversFixturesExceptEntry()
        {
            string fixtures = Path.GetFullPath("Assets/Developer/Verification/Core/Fixtures");
            string[] expected = Directory.GetFiles(fixtures, "*.unity", SearchOption.AllDirectories)
                .Select(ToAssetPath)
                .Where(path => path != FunctionsVerificationLauncherBuilder.EntryScenePath)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            var entries = FunctionsVerificationLauncherBuilder.CollectEntries();

            Assert.That(expected, Is.Not.Empty);
            Assert.That(entries.Select(entry => entry.ScenePath), Is.EquivalentTo(expected));
            Assert.That(entries.Select(entry => entry.Group), Has.None.Null.And.None.Empty);
            {
                Assert.That(FunctionsVerificationLauncherBuilder.GetGroup(
                    DecalVerificationSceneBuilder.ScenePath), Is.EqualTo("RenderingCoverage"));
                Assert.That(FunctionsVerificationLauncherBuilder.GetGroup(
                    RenderingRegressionSceneBuilder.Fixtures + "/Shaders/StandardModules/01_BakedLit.unity"),
                    Is.EqualTo("Shaders/StandardModules"));
                Assert.That(FunctionsVerificationLauncherBuilder.GetGroup(
                    RenderingRegressionSceneBuilder.EditorScene), Is.EqualTo("Diagnostics"));
            }
        }

        [Test]
        public void EntryScene_ListMatchesVerificationFolders()
        {
            Assert.That(FunctionsVerificationLauncherBuilder.EntryScenePath,
                Is.EqualTo("Assets/Developer/Verification/Core/Fixtures/FunctionsVerification.unity"));
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(FunctionsVerificationLauncherBuilder.EntryScenePath), Is.Not.Null,
                "入口Sceneがありません。Window/Omni Development/Verification/Build Functions Verification List で作成します。");
            Scene scene = SceneManager.GetSceneByPath(FunctionsVerificationLauncherBuilder.EntryScenePath);
            bool openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest)
            {
                scene = EditorSceneManager.OpenScene(FunctionsVerificationLauncherBuilder.EntryScenePath, OpenSceneMode.Additive);
            }

            try
            {
                FunctionsVerificationLauncher[] launchers = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<FunctionsVerificationLauncher>(true))
                    .ToArray();
                Assert.That(launchers, Has.Length.EqualTo(1));
                Assert.That(launchers[0].Entries.Select(entry => (entry.Group, entry.ScenePath)),
                    Is.EqualTo(FunctionsVerificationLauncherBuilder.CollectEntries().Select(entry => (entry.Group, entry.ScenePath))),
                    "Fixtures の Scene が変わったら一覧を作り直します。");
                Assert.That(scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>(true)).Count(),
                    Is.EqualTo(1), "一覧のPlay表示にはCameraが1台必要です。");
            }
            finally
            {
                if (openedForTest)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        private static string ToAssetPath(string absolute)
        {
            string project = Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return absolute.Substring(project.Length).Replace('\\', '/');
        }
    }
}
