using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 自作 Shader の変換の確認済みの表の Inspector。項目は通常の一覧として編集・削除でき、上に「確認済みをすべて解除」のボタンを出します。
    /// </summary>
    [CustomEditor(typeof(OmniCustomShaderConversionConfirmations))]
    internal sealed class OmniCustomShaderConversionConfirmationsEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var registry = (OmniCustomShaderConversionConfirmations)target;
            EditorGUILayout.HelpBox(
                OmniL10n.Tr("Custom Shaders listed here show as confirmed while their source and generated output match the recorded fingerprints. Approved detections are kept per Shader. Remove an entry, or clear all, to bring the confirmation prompts back."),
                MessageType.Info);
            using (new EditorGUI.DisabledScope(registry.Entries.Count == 0))
            {
                if (GUILayout.Button(OmniL10n.Tr("Clear All Confirmations")) &&
                    EditorUtility.DisplayDialog(
                        OmniL10n.Tr("Clear All Confirmations"),
                        OmniL10n.Tr("Remove the confirmations of all {0} entries? The Shaders go back to unconfirmed (approved detections are kept). You can undo this.", registry.Entries.Count),
                        OmniL10n.Tr("Clear"),
                        OmniL10n.Tr("Cancel")))
                {
                    registry.ClearConfirmations();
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
                OmniCustomShaderConversionConfirmations.NotifyChanged();
            }
        }
    }
}
