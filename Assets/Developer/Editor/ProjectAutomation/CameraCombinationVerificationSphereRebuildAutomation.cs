#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// CameraCombinationVerification の全 CreateSphere Root を再生成し、
/// 保存・再読込後まで構造を検証する限定自動化入口です。
/// </summary>
internal static class CameraCombinationVerificationSphereRebuildAutomation
{
    private static readonly string ScenePath =
        "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity";
    private const string PrefabPath =
        "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/Sphere.prefab";
    private const int ExpectedCount = 50;

    internal static string Execute()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            throw new InvalidOperationException($"Sphere prefab was not found: {PrefabPath}");
        }

        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        (int migrated, int removed) =
            CameraCombinationVerificationSpherePrefabMigration.Migrate(scene, prefab, false);
        int generatorCount = Validate(scene, prefab);

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
        {
            throw new InvalidOperationException($"Failed to save the scene: {ScenePath}");
        }

        AssetDatabase.SaveAssets();
        Scene reloaded = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        int reloadedGeneratorCount = Validate(reloaded, prefab);
        if (reloadedGeneratorCount != generatorCount)
        {
            throw new InvalidOperationException(
                $"Generator count changed after reload: before={generatorCount}, after={reloadedGeneratorCount}");
        }

        return $"CameraCombinationVerification spheres rebuilt: generators={generatorCount}, " +
            $"migrated={migrated}, removedLegacyRoots={removed}, " +
            $"childrenPerGenerator={ExpectedCount}, reload=passed.";
    }

    private static int Validate(Scene scene, GameObject expectedPrefab)
    {
        if (!scene.IsValid() || !scene.isLoaded)
        {
            throw new InvalidOperationException("CameraCombinationVerification scene is not loaded.");
        }

        var generators = new List<CreateSphereBehaviour>();
        GameObject[] roots = scene.GetRootGameObjects();
        for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
        {
            GameObject root = roots[rootIndex];
            generators.AddRange(root.GetComponentsInChildren<CreateSphereBehaviour>(true));
            ValidateNoMissingScripts(root);
        }

        if (generators.Count == 0)
        {
            throw new InvalidOperationException("No CreateSphere generators were found.");
        }

        for (int generatorIndex = 0; generatorIndex < generators.Count; generatorIndex++)
        {
            CreateSphereBehaviour generator = generators[generatorIndex];
            if (generator == null || generator is CreateShpere)
            {
                throw new InvalidOperationException("A missing or legacy CreateShpere generator remains.");
            }

            SerializedObject serialized = new SerializedObject(generator);
            SerializedProperty count = serialized.FindProperty("Count");
            SerializedProperty prefab = serialized.FindProperty("Prefab");
            if (count == null || count.intValue != ExpectedCount ||
                prefab == null || prefab.objectReferenceValue != expectedPrefab)
            {
                throw new InvalidOperationException(
                    $"{generator.gameObject.name}: Prefab/Count is not the expected value.");
            }

            bool usesPreciseTransform =
                generator.gameObject.TryGetComponent(out Omni.Logical.Transform _);
            if (usesPreciseTransform != (generator is Omni.Logical.CreateSphere) ||
                generator.transform.childCount != ExpectedCount)
            {
                throw new InvalidOperationException(
                    $"{generator.gameObject.name}: generator type or child count is invalid.");
            }

            for (int childIndex = 0; childIndex < generator.transform.childCount; childIndex++)
            {
                UnityEngine.Transform child = generator.transform.GetChild(childIndex);
                int logicalTransformCount =
                    child.GetComponents<Omni.Logical.Transform>().Length;
                if ((usesPreciseTransform && logicalTransformCount != 1) ||
                    (!usesPreciseTransform && logicalTransformCount != 0))
                {
                    throw new InvalidOperationException(
                        $"{generator.gameObject.name}/{child.name}: Logical.Transform count is invalid.");
                }
            }
        }

        return generators.Count;
    }

    private static void ValidateNoMissingScripts(GameObject root)
    {
        if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(root) != 0)
        {
            throw new InvalidOperationException($"{root.name}: missing scripts were found.");
        }

        UnityEngine.Transform transform = root.transform;
        for (int index = 0; index < transform.childCount; index++)
        {
            ValidateNoMissingScripts(transform.GetChild(index).gameObject);
        }
    }
}
#endif
