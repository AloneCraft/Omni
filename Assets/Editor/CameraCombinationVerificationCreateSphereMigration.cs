#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// CameraCombinationVerificationの旧CreateShpereを、Root種別に応じた具体生成器へ置換します。
/// 変更・保存はUnity Editor APIだけで行い、シーンYAMLを直接編集しません。
/// </summary>
public static class CameraCombinationVerificationCreateSphereMigration
{
    internal const string TargetScenePath = "Assets/Scenes/CameraCombinationVerification/CameraCombinationVerification.unity";
    private const string MenuPath = "Omni/Migration/CameraCombinationVerification/CreateSphereを具体生成器へ置換";
    private const string LegacyCreateShpereGuid = "b738487b18aa0ec4a83792f12de38ffe";

    [MenuItem(MenuPath + " %#m")]
    private static void MigrateActiveScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(scene.path, TargetScenePath, StringComparison.Ordinal))
        {
            Debug.LogError($"{MenuPath}: {TargetScenePath} を開いてから実行してください。");
            return;
        }

        int migrated = MigrateScene(scene, true);
        Debug.Log($"{MenuPath}: {migrated}個のCreateShpereを具体生成器へ置換しました。");
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateMigrateActiveScene()
    {
        return string.Equals(SceneManager.GetActiveScene().path, TargetScenePath, StringComparison.Ordinal);
    }

    /// <summary>
    /// 指定シーンの旧CreateShpereを全て置換します。EditModeテストではsaveScene=falseを指定します。
    /// </summary>
    public static int MigrateScene(Scene scene, bool saveScene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
        {
            throw new ArgumentException("ロード済みの有効なSceneを指定してください。", nameof(scene));
        }

        CreateShpere[] legacyGenerators = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<CreateShpere>(true))
            .ToArray();

        Undo.SetCurrentGroupName("CreateSphereを具体生成器へ置換");
        int undoGroup = Undo.GetCurrentGroup();
        int migrated = 0;
        try
        {
            foreach (CreateShpere legacy in legacyGenerators)
            {
                if (MigrateLegacy(legacy))
                {
                    migrated++;
                }
            }

            // 旧ジェネリック基底を経由したDomain Reload後は、Unityが旧コンポーネントを
            // Missing Scriptとしてメモリから外す場合があります。その場合も、未編集の既存
            // シーンデータを読み取ってMaterial/Countを復元し、Unity APIで置換します。
            if (legacyGenerators.Length == 0 && string.Equals(scene.path, TargetScenePath, StringComparison.Ordinal))
            {
                migrated += MigrateMissingLegacyGenerators(scene);
            }
        }
        finally
        {
            Undo.CollapseUndoOperations(undoGroup);
        }

        if (migrated > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            if (saveScene)
            {
                EditorSceneManager.SaveScene(scene);
            }
        }

        return migrated;
    }

    /// <summary>旧生成器1個をRootのLogicalTransform有無に応じて具体生成器へ置換します。</summary>
    public static bool MigrateLegacy(CreateShpere legacy)
    {
        if (legacy == null)
        {
            return false;
        }

        SerializedObject legacyObject = new(legacy);
        Material material = legacyObject.FindProperty("Material").objectReferenceValue as Material;
        int count = legacyObject.FindProperty("Count").intValue;
        SerializedProperty prefabProperty = legacyObject.FindProperty("Prefab");
        GameObject prefab = prefabProperty != null
            ? prefabProperty.objectReferenceValue as GameObject
            : null;
        return MigrateRoot(legacy.gameObject, material, count, prefab, legacy);
    }

    private static int MigrateMissingLegacyGenerators(Scene scene)
    {
        Dictionary<ulong, LegacySettings> settingsByRootId = ReadLegacySettings();
        if (settingsByRootId.Count == 0)
        {
            return 0;
        }

        Transform[] roots = scene.GetRootGameObjects()
            .SelectMany(gameObject => gameObject.GetComponentsInChildren<Transform>(true))
            .ToArray();
        int migrated = 0;
        foreach (Transform root in roots)
        {
            if (root == null || root.TryGetComponent(out CreateShpere _))
            {
                continue;
            }

            ulong rootId = GlobalObjectId.GetGlobalObjectIdSlow(root.gameObject).targetObjectId;
            if (!settingsByRootId.TryGetValue(rootId, out LegacySettings settings))
            {
                continue;
            }

            // 前回の試行で付与された具体生成器も同じ設定で再同期できるようにします。
            // この経路は旧シーンYAMLから設定を読むため、Prefabの記録がありません。
            // 既定のSphere.prefabへフォールバックします（MigrateRoot内で解決）。
            if (MigrateRoot(root.gameObject, settings.Material, settings.Count, null, null))
            {
                migrated++;
            }
        }

        return migrated;
    }

    private static bool MigrateRoot(
        GameObject root, Material material, int count, GameObject prefab, CreateShpere legacy)
    {
        bool isLogical = root.TryGetComponent(out LogicalTransform _);

        // Prefabが未指定なら既定のSphere.prefabを使います。生成器はPrefabがnullだと
        // 何も生成しないため、ここで解決できないと置換検証が必ず失敗します。
        if (prefab == null)
        {
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                CameraCombinationVerificationSpherePrefabMigration.SpherePrefabPath);
        }

        if (legacy != null)
        {
            Undo.RecordObject(legacy, "旧CreateShpereを停止");
            legacy.enabled = false;
        }

        CreateSphereBehaviour concrete = isLogical
            ? root.GetComponent<LogicalCreateSphere>()
            : root.GetComponent<FloatCreateSphere>();
        if (concrete == null)
        {
            concrete = isLogical
                ? Undo.AddComponent<LogicalCreateSphere>(root)
                : Undo.AddComponent<FloatCreateSphere>(root);
        }

        bool settingsApplied = CopySettingsAndRegenerate(concrete, material, count, prefab);
        bool valid = settingsApplied && ValidateMigration(root.transform, concrete, count, isLogical);
        if (!valid)
        {
            if (legacy != null)
            {
                Undo.RecordObject(legacy, "旧CreateShpereを復帰");
                legacy.enabled = true;
            }

            Debug.LogError(
                $"{root.name}: 具体生成器への置換検証に失敗しました。" +
                $" expectedCount={count}, actualCount={root.transform.childCount}, " +
                $"logical={isLogical}, concrete={concrete.GetType().Name}, settingsApplied={settingsApplied}",
                root);
            return false;
        }

        if (legacy != null)
        {
            Undo.DestroyObjectImmediate(legacy);
        }
        else
        {
            // シーン内の旧CreateShpereレコードで特定した1要素だけを除去します。
            // null判定で他コンポーネントを推測することはしません。
            int removedMissingScripts = RemoveLegacyComponentReference(root);
            Debug.Log($"{root.name}: Missing CreateShpereスロットを{removedMissingScripts}個除去しました。", root);
        }

        EditorUtility.SetDirty(root);
        return true;
    }

    /// <summary>
    /// このRootに紐づく旧CreateShpereのコンポーネントIDをシーン記録から取得し、
    /// 対応するm_Component配列の1要素だけをUnity SerializedObjectで除去します。
    /// </summary>
    private static int RemoveLegacyComponentReference(GameObject root)
    {
        ulong rootId = GlobalObjectId.GetGlobalObjectIdSlow(root).targetObjectId;
        if (!ReadLegacySettings().TryGetValue(rootId, out LegacySettings settings) ||
            settings.ComponentIndex < 0)
        {
            return 0;
        }

        SerializedObject rootObject = new(root);
        SerializedProperty components = rootObject.FindProperty("m_Component");
        if (components == null || !components.isArray || settings.ComponentIndex >= components.arraySize)
        {
            return 0;
        }

        Undo.RegisterCompleteObjectUndo(root, "Missing CreateShpereを除去");
        int sizeBeforeDelete = components.arraySize;
        components.DeleteArrayElementAtIndex(settings.ComponentIndex);
        if (components.arraySize == sizeBeforeDelete)
        {
            components.DeleteArrayElementAtIndex(settings.ComponentIndex);
        }

        rootObject.ApplyModifiedProperties();
        return 1;
    }
    private static bool CopySettingsAndRegenerate(
        CreateSphereBehaviour concrete, Material material, int count, GameObject prefab)
    {
        SerializedObject concreteObject = new(concrete);
        SerializedProperty materialProperty = concreteObject.FindProperty("Material");
        SerializedProperty countProperty = concreteObject.FindProperty("Count");
        SerializedProperty prefabProperty = concreteObject.FindProperty("Prefab");
        if (materialProperty == null || countProperty == null || prefabProperty == null)
        {
            return false;
        }

        Undo.RecordObject(concrete, "CreateSphere設定を移行");
        concrete.enabled = false;
        materialProperty.objectReferenceValue = material;
        countProperty.intValue = count;
        prefabProperty.objectReferenceValue = prefab;
        concreteObject.ApplyModifiedProperties();
        concrete.enabled = true;
        return true;
    }

    private static bool ValidateMigration(
        Transform root, CreateSphereBehaviour concrete, int expectedCount, bool isLogical)
    {
        if (concrete == null || root.childCount != Mathf.Max(0, expectedCount))
        {
            return false;
        }

        if (isLogical != (concrete is LogicalCreateSphere))
        {
            return false;
        }

        for (int index = 0; index < root.childCount; index++)
        {
            LogicalTransform[] logicalTransforms = root.GetChild(index).GetComponents<LogicalTransform>();
            if (isLogical && logicalTransforms.Length != 1)
            {
                return false;
            }

            if (!isLogical && logicalTransforms.Length != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static Dictionary<ulong, LegacySettings> ReadLegacySettings()
    {
        string absoluteScenePath = Path.GetFullPath(TargetScenePath);
        if (!File.Exists(absoluteScenePath))
        {
            return new Dictionary<ulong, LegacySettings>();
        }

        string sceneYaml = File.ReadAllText(absoluteScenePath);
        Dictionary<ulong, LegacySettings> result = new();
        foreach (Match componentMatch in Regex.Matches(
                     sceneYaml,
                     @"--- !u!114 &\d+\r?\nMonoBehaviour:\r?\n(?<body>(?:(?!\r?\n--- !u!).)*)",
                     RegexOptions.Singleline))
        {
            string body = componentMatch.Groups["body"].Value;
            Match scriptMatch = Regex.Match(body, @"m_Script: \{fileID: 11500000, guid: (?<guid>[0-9a-f]+), type: 3\}");
            if (!scriptMatch.Success || !string.Equals(scriptMatch.Groups["guid"].Value, LegacyCreateShpereGuid, StringComparison.Ordinal))
            {
                continue;
            }

            Match rootMatch = Regex.Match(body, @"m_GameObject: \{fileID: (?<id>\d+)\}");
            Match countMatch = Regex.Match(body, @"\r?\n  Count: (?<count>-?\d+)");
            Match materialMatch = Regex.Match(body, @"\r?\n  Material: \{fileID: (?<fileId>-?\d+)(?:, guid: (?<guid>[0-9a-f]+), type: 2)?\}");
            if (!rootMatch.Success || !countMatch.Success || !materialMatch.Success ||
                !ulong.TryParse(rootMatch.Groups["id"].Value, out ulong rootId) ||
                !int.TryParse(countMatch.Groups["count"].Value, out int count))
            {
                continue;
            }

            Material material = null;
            string materialGuid = materialMatch.Groups["guid"].Value;
            if (!string.IsNullOrEmpty(materialGuid))
            {
                string materialPath = AssetDatabase.GUIDToAssetPath(materialGuid);
                material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            }

            result[rootId] = new LegacySettings(
                material,
                count,
                FindLegacyComponentIndex(sceneYaml, rootId, componentMatch.Value));
        }

        return result;
    }

    private static int FindLegacyComponentIndex(string sceneYaml, ulong rootId, string componentRecord)
    {
        Match componentIdMatch = Regex.Match(componentRecord, @"--- !u!114 &(?<id>\d+)");
        if (!componentIdMatch.Success)
        {
            return -1;
        }

        string componentId = componentIdMatch.Groups["id"].Value;
        Match rootRecord = Regex.Match(
            sceneYaml,
            $@"--- !u!1 &{rootId}\r?\nGameObject:\r?\n(?<body>(?:(?!\r?\n--- !u!).)*)",
            RegexOptions.Singleline);
        if (!rootRecord.Success)
        {
            return -1;
        }

        MatchCollection references = Regex.Matches(rootRecord.Groups["body"].Value, @"component: \{fileID: (?<id>\d+)\}");
        for (int index = 0; index < references.Count; index++)
        {
            if (string.Equals(references[index].Groups["id"].Value, componentId, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }
    private readonly struct LegacySettings
    {
        public LegacySettings(Material material, int count, int componentIndex)
        {
            Material = material;
            Count = count;
            ComponentIndex = componentIndex;
        }

        public Material Material { get; }
        public int Count { get; }
        public int ComponentIndex { get; }
    }
}

/// <summary>対象シーンがロード完了した後に一度だけ移行を実行します。</summary>
[InitializeOnLoad]
internal static class CameraCombinationVerificationCreateSphereMigrationBootstrap
{
    static CameraCombinationVerificationCreateSphereMigrationBootstrap()
    {
        if (EnsureLegacyScriptAssetName())
        {
            // スクリプト資産名の移動で再コンパイルされるため、次のDomain Reloadで移行します。
            return;
        }

        EditorApplication.update += MigrateWhenTargetSceneIsActive;
    }

    /// <summary>
    /// 既存SceneのGUIDがCreateShpere型を解決できるよう、AssetDatabaseで資産名を型名へ合わせます。
    /// GUIDはMoveAssetで保持され、シーンYAMLを直接変更しません。
    /// </summary>
    private static bool EnsureLegacyScriptAssetName()
    {
        const string oldPath = "Assets/Scripts/CreateSphere.cs";
        const string newPath = "Assets/Scripts/CreateShpere.cs";
        if (!AssetDatabase.LoadAssetAtPath<MonoScript>(oldPath) || AssetDatabase.LoadAssetAtPath<MonoScript>(newPath))
        {
            return false;
        }

        string error = AssetDatabase.MoveAsset(oldPath, newPath);
        if (!string.IsNullOrEmpty(error))
        {
            Debug.LogError($"CreateShpere互換スクリプトの移動に失敗しました: {error}");
            return false;
        }

        AssetDatabase.SaveAssets();
        Debug.Log("CreateShpere互換スクリプトをGUIDを保持したままCreateShpere.csへ移動しました。");
        return true;
    }

    private static void MigrateWhenTargetSceneIsActive()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(scene.path, CameraCombinationVerificationCreateSphereMigration.TargetScenePath, StringComparison.Ordinal))
        {
            return;
        }

        EditorApplication.update -= MigrateWhenTargetSceneIsActive;
        int migrated = CameraCombinationVerificationCreateSphereMigration.MigrateScene(scene, true);
        if (migrated > 0)
        {
            Debug.Log($"CameraCombinationVerification: {migrated}個のCreateShpereを具体生成器へ移行しました。");
        }
    }
}
#endif