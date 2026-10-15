using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 確認済みの表の Inspector。項目は通常の一覧として編集・削除でき、上に「確認済みをすべて解除」のボタンを出します。
    /// </summary>
    [CustomEditor(typeof(OmniRadialGraphWarningAcknowledgements))]
    internal sealed class OmniRadialGraphWarningAcknowledgementsEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var registry = (OmniRadialGraphWarningAcknowledgements)target;
            EditorGUILayout.HelpBox(
                OmniL10n.Tr("Shader Graphs listed here do not show the Radial view-direction warning while their content matches the recorded fingerprint. Remove an entry, or clear all, to bring the warnings back."),
                MessageType.Info);
            using (new EditorGUI.DisabledScope(registry.Entries.Count == 0))
            {
                if (GUILayout.Button(OmniL10n.Tr("Clear All Handled Marks")) &&
                    EditorUtility.DisplayDialog(
                        OmniL10n.Tr("Clear All Handled Marks"),
                        OmniL10n.Tr("Remove all {0} handled marks? The view-direction warnings of those Shader Graphs come back. You can undo this.", registry.Entries.Count),
                        OmniL10n.Tr("Clear"),
                        OmniL10n.Tr("Cancel")))
                {
                    registry.Clear();
                }
            }

            EditorGUILayout.Space();
            serializedObject.Update();
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("entries"), true);
            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                // 項目の削除・編集も、ボタンと同じくその場でファイルへ保存し、Shaders タブへ知らせる。
                AssetDatabase.SaveAssetIfDirty(registry);
                OmniRadialGraphWarningAcknowledgements.NotifyChanged();
            }
        }
    }
}
