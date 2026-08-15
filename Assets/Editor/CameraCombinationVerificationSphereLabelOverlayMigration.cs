#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// CameraCombinationVerificationシーンへ、球ラベルのGame Viewオーバーレイ
/// (<see cref="SphereLabelGameViewOverlay"/>)を1個だけ配置します。
/// </summary>
/// <remarks>
/// SceneView側(<see cref="SphereLabelSceneViewOverlay"/>)は<c>[InitializeOnLoad]</c>で
/// 自動的に有効化されるためシーンへの配置は不要です。Game View側だけがMonoBehaviourとして
/// シーンに実体を持つ必要があります。
/// </remarks>
public static class CameraCombinationVerificationSphereLabelOverlayMigration
{
    internal const string TargetScenePath =
        "Assets/Scenes/CameraCombinationVerification/CameraCombinationVerification.unity";
    private const string MenuPath =
        "Omni/Migration/CameraCombinationVerification/球ラベルのGame Viewオーバーレイを配置";
    private const string OverlayObjectName = "SphereLabelGameViewOverlay";

    [MenuItem(MenuPath)]
    private static void PlaceInActiveScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(scene.path, TargetScenePath, StringComparison.Ordinal))
        {
            Debug.LogError($"{MenuPath}: {TargetScenePath} を開いてから実行してください。");
            return;
        }

        if (Place(scene, true))
        {
            Debug.Log($"{MenuPath}: {OverlayObjectName} を配置しました。");
            return;
        }

        Debug.Log($"{MenuPath}: 既に配置済みのため何もしませんでした。");
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidatePlaceInActiveScene()
    {
        return string.Equals(SceneManager.GetActiveScene().path, TargetScenePath, StringComparison.Ordinal);
    }

    /// <summary>
    /// 指定シーンにオーバーレイが無ければ1個追加します。EditModeテストではsaveScene=falseを指定します。
    /// </summary>
    /// <returns>追加した場合はtrue。既に存在した場合はfalse。</returns>
    public static bool Place(Scene scene, bool saveScene)
    {
        if (!scene.IsValid() || !scene.isLoaded)
        {
            throw new ArgumentException("ロード済みの有効なSceneを指定してください。", nameof(scene));
        }

        GameObject[] roots = scene.GetRootGameObjects();
        for (int index = 0; index < roots.Length; index++)
        {
            if (roots[index].GetComponentInChildren<SphereLabelGameViewOverlay>(true) != null)
            {
                return false;
            }
        }

        var overlayObject = new GameObject(OverlayObjectName);
        overlayObject.AddComponent<SphereLabelGameViewOverlay>();
        Undo.RegisterCreatedObjectUndo(overlayObject, "球ラベルのGame Viewオーバーレイを配置");
        SceneManager.MoveGameObjectToScene(overlayObject, scene);

        EditorSceneManager.MarkSceneDirty(scene);
        if (saveScene)
        {
            EditorSceneManager.SaveScene(scene);
        }

        return true;
    }
}
#endif
