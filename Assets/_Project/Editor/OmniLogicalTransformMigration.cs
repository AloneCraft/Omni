using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 既存Scene/PrefabのLogicalTransformをXYZ Scale schemaとTransform snapshotへ移行します。
/// </summary>
public static class OmniLogicalTransformMigration
{
    private static readonly string[] ScenePaths =
    {
        "Assets/Scenes/CameraCombinationVerification/CameraCombinationVerification.unity",
        "Assets/Scenes/LogicalRadialTransform/LogicalRadialTransform.unity",
        "Assets/Scenes/LogicalTransform/LogicalTransform.unity",
        "Assets/Scenes/LogicalOriginalTransform/LogicalOriginalTransform.unity",
    };

    [MenuItem("Tools/Omni/Migrate LogicalTransform Ownership")]
    public static void RunFromMenu()
    {
        string report = Run();
        EditorUtility.DisplayDialog("Omni LogicalTransform Migration", report, "OK");
    }

    /// <summary>自動化ブリッジとMenuが共有する非対話移行入口です。</summary>
    public static string Run()
    {
        string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string backupRoot = Path.Combine(
            projectRoot, "Temp", "OmniLogicalTransformMigration", stamp);
        Directory.CreateDirectory(backupRoot);

        var report = new StringBuilder();
        report.AppendLine($"Backup: {backupRoot}");
        int sceneCount = 0;
        int prefabCount = 0;
        int objectCount = 0;

        foreach (string scenePath in ScenePaths)
        {
            if (!File.Exists(Path.Combine(projectRoot, scenePath)))
            {
                report.AppendLine($"SKIP missing scene: {scenePath}");
                continue;
            }

            BackupAsset(projectRoot, backupRoot, scenePath);
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            bool openedByMigration = !scene.IsValid() || !scene.isLoaded;
            if (openedByMigration)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            }

            int migrated = MigrateScene(scene);
            if (migrated > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
            }

            if (!EditorSceneManager.SaveScene(scene))
            {
                throw new InvalidOperationException($"Scene save failed: {scenePath}");
            }

            sceneCount++;
            objectCount += migrated;
            report.AppendLine($"SCENE {scenePath}: LogicalTransform={migrated}");
            if (openedByMigration)
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        foreach (string prefabPath in FindLogicalTransformPrefabPaths(projectRoot))
        {
            BackupAsset(projectRoot, backupRoot, prefabPath);
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                LogicalTransform[] logicalTransforms =
                    root.GetComponentsInChildren<LogicalTransform>(true);
                for (int i = 0; i < logicalTransforms.Length; i++)
                {
                    MigrateObject(logicalTransforms[i]);
                }

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                prefabCount++;
                objectCount += logicalTransforms.Length;
                report.AppendLine(
                    $"PREFAB {prefabPath}: LogicalTransform={logicalTransforms.Length}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        AssetDatabase.SaveAssets();
        report.AppendLine(
            $"COMPLETE scenes={sceneCount}, prefabs={prefabCount}, objects={objectCount}");
        string reportText = report.ToString();
        string reportPath = Path.Combine(
            projectRoot, "Logs", $"OmniLogicalTransformMigration-{stamp}.log");
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath) ?? projectRoot);
        File.WriteAllText(reportPath, reportText, new UTF8Encoding(false));
        Debug.Log(reportText);
        return reportText + $"Report: {reportPath}";
    }

    private static int MigrateScene(Scene scene)
    {
        int migrated = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            LogicalTransform[] logicalTransforms =
                root.GetComponentsInChildren<LogicalTransform>(true);
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                MigrateObject(logicalTransforms[i]);
                migrated++;
            }
        }

        return migrated;
    }

    private static void MigrateObject(LogicalTransform logicalTransform)
    {
        if (logicalTransform == null)
        {
            return;
        }

        // OnEnable/OnValidateが旧Uniform schemaをXYZへ複製済みです。setterを通して
        // schema値をdirty化し、通常Unity座標のlossy Transform snapshotも再構築します。
        logicalTransform.ExactLocalScale = logicalTransform.ExactLocalScale;
        logicalTransform.SyncUnityTransform();
        EditorUtility.SetDirty(logicalTransform);
        EditorUtility.SetDirty(logicalTransform.transform);
        PrefabUtility.RecordPrefabInstancePropertyModifications(logicalTransform);
        PrefabUtility.RecordPrefabInstancePropertyModifications(logicalTransform.transform);
    }

    private static IEnumerable<string> FindLogicalTransformPrefabPaths(string projectRoot)
    {
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string fullPath = Path.Combine(projectRoot, path);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            string text = File.ReadAllText(fullPath);
            if (text.Contains("m_ExactUniformScale") ||
                text.Contains("m_ExactScaleX"))
            {
                yield return path;
            }
        }
    }

    private static void BackupAsset(
        string projectRoot, string backupRoot, string assetPath)
    {
        string source = Path.Combine(projectRoot, assetPath);
        string destination = Path.Combine(backupRoot, assetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? backupRoot);
        File.Copy(source, destination, true);
        string sourceMeta = source + ".meta";
        if (File.Exists(sourceMeta))
        {
            File.Copy(sourceMeta, destination + ".meta", true);
        }
    }
}
