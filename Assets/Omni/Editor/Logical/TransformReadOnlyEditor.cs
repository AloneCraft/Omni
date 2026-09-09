using Omni.Editor;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// LogicalOriginalTransformなどの通常Transform編集をUnity標準Inspectorへ委譲し、
    /// LogicalTransformの出力先だけを読み取り専用にします。
    /// </summary>
    [CustomEditor(typeof(global::UnityEngine.Transform), true)]
    [CanEditMultipleObjects]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor", sourceAssembly: null, sourceClassName: "LogicalTransformReadOnlyEditor")]
    public sealed class TransformReadOnlyEditor : UnityEditor.Editor
    {
        private UnityEditor.Editor m_NativeEditor;
        private Omni.Logical.Transform m_Transform;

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
            m_Transform = null;
            foreach (Object item in targets)
                if (item is global::UnityEngine.Transform transform && transform.TryGetComponent(out Omni.Logical.Transform logical))
                {
                    managed = true;
                    if (targets.Length == 1) m_Transform = logical;
                }

            using (new EditorGUI.DisabledScope(managed))
                m_NativeEditor.OnInspectorGUI();
            if (managed)
                EditorGUILayout.HelpBox(OmniL10n.Tr(
                    "This Transform is managed by LogicalTransform.\n" +
                    "Edit position/rotation/scale in the LogicalTransform component.") +
                    ResolveManagedDetail(), MessageType.Info);
        }

        private string ResolveManagedDetail()
        {
            if (m_Transform == null)
            {
                return string.Empty;
            }

            if (m_Transform.HasDetectedConflictingWriter)
            {
                return OmniL10n.Tr(
                    "\n\n⚠ The Transform diverges from the logical value (another writer was " +
                    "detected). Check the Console error.");
            }

            if (m_Transform.IsUnityTransformPlaceholder)
            {
                return OmniL10n.Tr(
                    "\n\nThis target is outside the real-space extent (object) and cannot be " +
                    "represented by a Unity Transform, so the values above are a placeholder (0 / 1), " +
                    "not the actual position/scale.");
            }

            if (m_Transform.IsPoseNeutralizedForFiniteProxy)
            {
                return OmniL10n.Tr(
                    "\n\nThis target is outside the real-space extent (object), so the values above " +
                    "are a reduced-precision real value.");
            }

            return string.Empty;
        }

    }
}
