using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// LogicalOriginalTransformなどの通常Transform編集をUnity標準Inspectorへ委譲し、
    /// LogicalTransformの出力先だけを読み取り専用にします。
    /// </summary>
    [CustomEditor(typeof(Transform), true)]
    [CanEditMultipleObjects]
    public sealed class LogicalTransformReadOnlyEditor : UnityEditor.Editor
    {
        private UnityEditor.Editor m_NativeEditor;
        private LogicalTransform m_LogicalTransform;

        private void OnEnable()
        {
            // 明示したEditor型で生成し、このCustomEditorへの再帰を避けます。
            var nativeType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.TransformInspector");
            if (nativeType != null)
                m_NativeEditor = CreateEditor(targets, nativeType);
        }

        private void OnDisable()
        {
            if (m_NativeEditor != null)
                DestroyImmediate(m_NativeEditor);
            m_NativeEditor = null;
        }

        public override void OnInspectorGUI()
        {
            if (m_NativeEditor == null)
            {
                EditorGUILayout.HelpBox("Unity TransformInspector is unavailable.", MessageType.Error);
                return;
            }

            // Inspectorを開いたままLogicalTransformを追加・削除した場合も再判定します。
            bool managed = false;
            m_LogicalTransform = null;
            foreach (Object item in targets)
                if (item is Transform transform && transform.TryGetComponent(out LogicalTransform logical))
                {
                    managed = true;
                    if (targets.Length == 1) m_LogicalTransform = logical;
                }

            using (new EditorGUI.DisabledScope(managed))
                m_NativeEditor.OnInspectorGUI();
            if (managed)
                EditorGUILayout.HelpBox(OmniL10n.Tr(
                    "This Transform is managed by LogicalTransform.\n" +
                    "Edit position/rotation/scale in the LogicalTransform component.") +
                    ResolveLogicalManagedDetail(), MessageType.Info);
        }

        private string ResolveLogicalManagedDetail()
        {
            if (m_LogicalTransform == null)
            {
                return string.Empty;
            }

            if (m_LogicalTransform.HasDetectedConflictingWriter)
            {
                return OmniL10n.Tr(
                    "\n\n⚠ The Transform diverges from the logical value (another writer was " +
                    "detected). Check the Console error.");
            }

            if (m_LogicalTransform.IsUnityTransformPlaceholder)
            {
                return OmniL10n.Tr(
                    "\n\nThis target is outside the real-space extent (object) and cannot be " +
                    "represented by a Unity Transform, so the values above are a placeholder (0 / 1), " +
                    "not the actual position/scale.");
            }

            if (m_LogicalTransform.IsPoseNeutralizedForFiniteProxy)
            {
                return OmniL10n.Tr(
                    "\n\nThis target is outside the real-space extent (object), so the values above " +
                    "are a reduced-precision real value.");
            }

            return string.Empty;
        }

    }
}
