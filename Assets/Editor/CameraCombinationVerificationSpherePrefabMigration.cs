#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// CameraCombinationVerificationの球生成器を Sphere.prefab 方式へ移行し、生成数を50個へ統一します。
/// </summary>
/// <remarks>
/// <para>
/// 変更はUnity Editor APIだけで行い、シーンYAMLを直接編集しません
/// （<see cref="CameraCombinationVerificationCreateSphereMigration"/>と同じ方針です）。
/// </para>
/// <para>
/// 生成器のシリアライズ済みフィールドは <c>LabelFont</c>/<c>LabelMaterial</c> から
/// <c>Prefab</c> へ置き換わったため、シーンを開いた時点で <c>Prefab</c> は必ず未設定です。
/// 未設定のままだと <c>Regenerate</c> が即失敗して球もラベルも作られないので、
/// この移行を通さないとシーンは空のままになります。
/// </para>
/// </remarks>
public static class CameraCombinationVerificationSpherePrefabMigration
{
    internal const string TargetScenePath =
        "Assets/Scenes/CameraCombinationVerification/CameraCombinationVerification.unity";
    internal const string SpherePrefabPath =
        "Assets/Scenes/CameraCombinationVerification/Sphere.prefab";
    internal const int UnifiedCount = 50;

    private const string MenuPath =
        "Omni/Migration/CameraCombinationVerification/Migrate to Prefab and Unify to 50";

    /// <summary>親を持たない旧世代の生成Rootに付いていた名前です。これだけを削除対象にします。</summary>
    private const string LegacyRootName = "CreateShpere Root";

    [MenuItem(MenuPath)]
    private static void MigrateActiveScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(scene.path, TargetScenePath, StringComparison.Ordinal))
        {
            Debug.LogError(OmniL10n.Tr("{0}: Open {1} before running this.", MenuPath, TargetScenePath));
            return;
        }

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SpherePrefabPath);
        if (prefab == null)
        {
            Debug.LogError(OmniL10n.Tr(
                "{0}: {1} was not found. Run \"Rebuild Sphere.prefab\" first.", MenuPath, SpherePrefabPath));
            return;
        }

        (int migrated, int removed) = Migrate(scene, prefab, true);
        Debug.Log(OmniL10n.Tr(
            "{0}: Assigned the Prefab to {1} generator(s) and unified Count={2}, " +
            "and removed {3} legacy Root(s).", MenuPath, migrated, UnifiedCount, removed));
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateMigrateActiveScene()
    {
        return string.Equals(SceneManager.GetActiveScene().path, TargetScenePath, StringComparison.Ordinal);
    }

    /// <summary>
    /// 指定シーンを移行します。EditModeテストではsaveScene=falseを指定します。
    /// </summary>
    /// <returns>(Prefabを割り当てた生成器の数, 削除したレガシーRootの数)</returns>
    public static (int Migrated, int Removed) Migrate(Scene scene, GameObject prefab, bool saveScene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
        {
            throw new ArgumentException(OmniL10n.Tr("Specify a valid, loaded Scene."), nameof(scene));
        }

        if (prefab == null)
        {
            throw new ArgumentNullException(nameof(prefab));
        }

        List<CreateSphereBehaviour> generators = CollectGenerators(scene);

        Undo.SetCurrentGroupName(OmniL10n.Tr("Migrate to Sphere.prefab"));
        int undoGroup = Undo.GetCurrentGroup();
        int migrated = 0;
        int removed = 0;
        try
        {
            for (int index = 0; index < generators.Count; index++)
            {
                CreateSphereBehaviour generator = generators[index];
                if (generator == null)
                {
                    continue;
                }

                if (IsLegacyRoot(generator))
                {
                    Undo.DestroyObjectImmediate(generator.gameObject);
                    removed++;
                    continue;
                }

                if (ApplyPrefabAndCount(generator, prefab))
                {
                    migrated++;
                }
            }
        }
        finally
        {
            Undo.CollapseUndoOperations(undoGroup);
        }

        if (migrated > 0 || removed > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            if (saveScene)
            {
                EditorSceneManager.SaveScene(scene);
            }
        }

        return (migrated, removed);
    }

    private static List<CreateSphereBehaviour> CollectGenerators(Scene scene)
    {
        var generators = new List<CreateSphereBehaviour>();
        GameObject[] roots = scene.GetRootGameObjects();
        for (int index = 0; index < roots.Length; index++)
        {
            generators.AddRange(roots[index].GetComponentsInChildren<CreateSphereBehaviour>(true));
        }

        return generators;
    }

    /// <summary>
    /// カメラセル配下ではない、旧世代の孤立した生成Rootかどうかを判定します。
    /// </summary>
    /// <remarks>
    /// 親を持たないことと名前の両方を条件にします。Countや未設定Materialで推測すると、
    /// 設定途中の本番Rootを巻き込んで削除する恐れがあるためです。
    /// </remarks>
    private static bool IsLegacyRoot(CreateSphereBehaviour generator)
    {
        return generator.transform.parent == null &&
            string.Equals(generator.gameObject.name, LegacyRootName, StringComparison.Ordinal);
    }

    private static bool ApplyPrefabAndCount(CreateSphereBehaviour generator, GameObject prefab)
    {
        SerializedObject serialized = new(generator);
        SerializedProperty prefabProperty = serialized.FindProperty("Prefab");
        SerializedProperty countProperty = serialized.FindProperty("Count");
        if (prefabProperty == null || countProperty == null)
        {
            Debug.LogError(
                OmniL10n.Tr("{0}: The Prefab or Count field was not found.", generator.gameObject.name),
                generator);
            return false;
        }

        Undo.RecordObject(generator, OmniL10n.Tr("Migrate Sphere Generation Settings"));
        generator.enabled = false;
        prefabProperty.objectReferenceValue = prefab;
        countProperty.intValue = UnifiedCount;
        serialized.ApplyModifiedProperties();

        // 既存の子は作り直します。hideFlagsが効いていなかった時期のラベルがシーンへ
        // 保存されたまま残っており、子を再利用するとフォントやマテリアルが未設定の
        // 古いラベルがそのまま生き残ってしまうためです。
        DestroyChildren(generator.transform);

        if (!generator.TryRegenerateNow(out string reason))
        {
            Debug.LogError(
                OmniL10n.Tr("{0}: Sphere regeneration failed: {1}", generator.gameObject.name, reason),
                generator);
            generator.enabled = true;
            return false;
        }

        generator.enabled = true;
        EditorUtility.SetDirty(generator.gameObject);
        return true;
    }

    private static void DestroyChildren(Transform root)
    {
        for (int index = root.childCount - 1; index >= 0; index--)
        {
            Undo.DestroyObjectImmediate(root.GetChild(index).gameObject);
        }
    }
}
#endif
