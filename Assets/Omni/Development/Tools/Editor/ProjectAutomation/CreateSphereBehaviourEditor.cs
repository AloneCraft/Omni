using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// CameraCombinationVerificationなどで使用するCreateSphere系生成器の共通Inspectorです。
/// 入力途中の値ではHierarchyを変更せず、生成ボタンが押された時だけSphere列を同期します。
/// </summary>
[CustomEditor(typeof(CreateSphereBehaviour), true)]
[CanEditMultipleObjects]
public sealed class CreateSphereBehaviourEditor : UnityEditor.Editor
{
    /// <summary>生成設定と、明示的にSphere列を生成するボタンを描画します。</summary>
    public override void OnInspectorGUI()
    {
        serializedObject.UpdateIfRequiredOrScript();
        DrawPropertiesExcluding(serializedObject, "m_Script");
        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space();
        if (GUILayout.Button(OmniL10n.Tr("Generate Spheres")))
        {
            GenerateTargets(targets);
        }
    }

    /// <summary>
    /// 選択中のCreateSphere系コンポーネントへ、現在のInspector設定を一度だけ反映します。
    /// </summary>
    /// <param name="selectedTargets">生成対象。CreateSphereBehaviour以外とnullは無視します。</param>
    internal static void GenerateTargets(Object[] selectedTargets)
    {
        GenerateTargets(selectedTargets, true);
    }

    /// <summary>
    /// EditModeテストで生成ボタンと同じ生成処理を検証します。Unity Test Framework自身の
    /// Undo復元と二重管理しないため、テスト用一時Hierarchyには製品Undoを登録しません。
    /// </summary>
    internal static void GenerateTargetsWithoutUndoForTesting(Object[] selectedTargets)
    {
        GenerateTargets(selectedTargets, false);
    }

    private static void GenerateTargets(Object[] selectedTargets, bool registerUndo)
    {
        if (selectedTargets == null || selectedTargets.Length == 0)
        {
            return;
        }

        int undoGroup = -1;
        if (registerUndo)
        {
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(OmniL10n.Tr("Generate Spheres"));
        }
        try
        {
            for (int index = 0; index < selectedTargets.Length; index++)
            {
                if (!(selectedTargets[index] is CreateSphereBehaviour generator))
                {
                    continue;
                }

                if (registerUndo)
                {
                    Undo.RegisterFullObjectHierarchyUndo(
                        generator.gameObject, OmniL10n.Tr("Generate Spheres"));
                }
                bool generated = registerUndo
                    ? generator.TryRegenerateNowWithEditorUndo(out string reason)
                    : generator.TryRegenerateNow(out reason);
                if (!generated)
                {
                    Debug.LogWarning($"{generator.GetType().Name}: {reason}", generator);
                    continue;
                }

                EditorUtility.SetDirty(generator);
                if (!Application.isPlaying && generator.gameObject.scene.IsValid())
                {
                    EditorSceneManager.MarkSceneDirty(generator.gameObject.scene);
                }
            }
        }
        finally
        {
            if (registerUndo)
            {
                Undo.CollapseUndoOperations(undoGroup);
            }
        }
    }
}
