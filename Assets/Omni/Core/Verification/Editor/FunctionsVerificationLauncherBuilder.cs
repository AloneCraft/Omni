using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Fixtures にある検証 Scene の入口（<see cref="EntryScenePath"/>）を作ります。
    /// 一覧はフォルダを走査して作るため、Sceneを追加・削除したら作り直します（テストが一致を検査します）。
    /// </summary>
    public static class FunctionsVerificationLauncherBuilder
    {
        public static readonly string EntryScenePath = RenderingRegressionSceneBuilder.Fixtures + "/FunctionsVerification.unity";
        private const string LauncherObjectName = "Functions Verification Launcher";
        private const string CameraObjectName = "Launcher Camera";

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する（配布のパッケージには出さない。DevelopmentDocs/Verification.md）。
        public static void BuildMenu()
        {
            Debug.Log(Build());
        }

        /// <summary>入口を除く検証 Scene を、相対フォルダ順・ファイル名順に返します。</summary>
        public static IReadOnlyList<FunctionsVerificationLauncher.Entry> CollectEntries()
        {
            string fixtures = RenderingRegressionSceneBuilder.Fixtures;
            if (!AssetDatabase.IsValidFolder(fixtures))
            {
                return Array.Empty<FunctionsVerificationLauncher.Entry>();
            }

            return AssetDatabase.FindAssets("t:SceneAsset", new[] { fixtures })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.EndsWith(".unity", StringComparison.Ordinal))
                .Where(path => !string.Equals(path, EntryScenePath, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .Select(path => new FunctionsVerificationLauncher.Entry(GetGroup(path), path))
                .OrderBy(entry => entry.Group, StringComparer.Ordinal)
                .ThenBy(entry => entry.ScenePath, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>入口Sceneを作成または更新して保存します。ロード済みSceneに未保存の変更があれば中止します。</summary>
        public static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Exit Play Mode before building the Functions verification list.");
            }

            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)
                .ToArray();
            if (dirty.Length > 0)
            {
                throw new InvalidOperationException(
                    "Functions verification list build refused because loaded Scenes have unsaved changes: " +
                    string.Join(", ", dirty));
            }

            IReadOnlyList<FunctionsVerificationLauncher.Entry> entries = CollectEntries();
            Scene scene;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(EntryScenePath) != null)
            {
                scene = EditorSceneManager.OpenScene(EntryScenePath, OpenSceneMode.Single);
            }
            else
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                CreateCamera();
            }

            FunctionsVerificationLauncher launcher = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<FunctionsVerificationLauncher>(true))
                .FirstOrDefault();
            if (launcher == null)
            {
                var owner = new GameObject(LauncherObjectName);
                SceneManager.MoveGameObjectToScene(owner, scene);
                launcher = owner.AddComponent<FunctionsVerificationLauncher>();
            }

            ThemeStyleSheet theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(
                OmniVerificationSceneControls.DefaultThemePath);
            launcher.Configure(entries, theme);
            EditorUtility.SetDirty(launcher);
            if (!EditorSceneManager.SaveScene(scene, EntryScenePath, false))
            {
                throw new IOException("Could not save the Functions verification list: " + EntryScenePath);
            }

            return $"Functions verification list built: scenes={entries.Count}, path={EntryScenePath}";
        }

        internal static string GetGroup(string scenePath)
        {
            string directory = Path.GetDirectoryName(scenePath)?.Replace('\\', '/') ?? string.Empty;
            string fixtures = RenderingRegressionSceneBuilder.Fixtures;
            if (string.Equals(directory, fixtures, StringComparison.Ordinal))
            {
                return "Fixtures";
            }
            return directory.Substring(fixtures.Length + 1);
        }

        private static void CreateCamera()
        {
            var cameraObject = new GameObject(CameraObjectName);
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.025f, 0.035f, 0.055f, 1f);
        }
    }
}
