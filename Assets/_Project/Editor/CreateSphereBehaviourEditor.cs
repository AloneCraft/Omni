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
        if (selectedTargets == null || selectedTargets.Length == 0)
        {
            return;
        }

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(OmniL10n.Tr("Generate Spheres"));
        try
        {
            for (int index = 0; index < selectedTargets.Length; index++)
            {
                if (!(selectedTargets[index] is CreateSphereBehaviour generator))
                {
                    continue;
                }

                Undo.RegisterFullObjectHierarchyUndo(
                    generator.gameObject, OmniL10n.Tr("Generate Spheres"));
                if (!generator.TryRegenerateNow(out string reason))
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
            Undo.CollapseUndoOperations(undoGroup);
        }
    }
}
