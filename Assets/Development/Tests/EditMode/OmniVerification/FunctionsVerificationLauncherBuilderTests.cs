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
    /// <summary>Functions検証の入口Sceneが、Functions配下の全Sceneを漏れなく一覧にしていることを固定します。</summary>
    public sealed class FunctionsVerificationLauncherBuilderTests
    {
        [Test]
        public void CollectEntries_CoversEveryFunctionsSceneExceptEntry()
        {
            string[] expected = Directory.GetFiles(
                    Path.GetFullPath(FunctionsVerificationLauncherBuilder.FunctionsRoot), "*.unity", SearchOption.AllDirectories)
                .Select(ToAssetPath)
                .Where(path => path != FunctionsVerificationLauncherBuilder.EntryScenePath)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            var entries = FunctionsVerificationLauncherBuilder.CollectEntries();

            Assert.That(expected, Is.Not.Empty);
            Assert.That(entries.Select(entry => entry.ScenePath), Is.EquivalentTo(expected));
            Assert.That(entries.Select(entry => entry.Group), Has.None.Null.And.None.Empty);
            {
                //直下のSceneは Functions、下位フォルダのSceneはFunctionsからの相対フォルダで分類します
                Assert.That(FunctionsVerificationLauncherBuilder.GetGroup(
                    FunctionsVerificationLauncherBuilder.FunctionsRoot + "/Decal.unity"), Is.EqualTo("Functions"));
                Assert.That(FunctionsVerificationLauncherBuilder.GetGroup(
                    FunctionsVerificationLauncherBuilder.FunctionsRoot + "/Shaders/Modules/01_BakedLit.unity"), Is.EqualTo("Shaders/Modules"));
            }
        }

        [Test]
        public void EntryScene_ListMatchesFunctionsFolder()
        {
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
                Assert.That(launchers[0].Entries.Select(entry => entry.ScenePath),
                    Is.EqualTo(FunctionsVerificationLauncherBuilder.CollectEntries().Select(entry => entry.ScenePath)),
                    "Functions配下のSceneが変わったら一覧を作り直します。");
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
