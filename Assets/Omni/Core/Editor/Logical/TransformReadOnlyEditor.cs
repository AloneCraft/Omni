using Omni.Editor;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityVector3 = UnityEngine.Vector3;

namespace Omni.Logical
{
    /// <summary>
    /// Transformの位置・回転・拡大率の3つの欄を公開APIだけで描き、
    /// LogicalTransformの出力先だけを読み取り専用にします。
    /// </summary>
    [CustomEditor(typeof(global::UnityEngine.Transform), true)]
    [CanEditMultipleObjects]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor", sourceAssembly: null, sourceClassName: "LogicalTransformReadOnlyEditor")]
    public sealed class TransformReadOnlyEditor : UnityEditor.Editor
    {
        private const float WorldPositionWarningDistance = 100000f;
        private const float AxisSpacing = 4f;
        private static readonly GUIContent[] AxisLabels = { new("X"), new("Y"), new("Z") };

        private SerializedProperty m_Position;
        private SerializedProperty m_Rotation;
        private SerializedProperty m_Scale;
        private SerializedProperty m_ConstrainProportions;
        // 比率を保つ編集の基準です。「0.5」を打つ途中で0になっても、比率を失わないように持ち続けます。
        private UnityVector3[] m_ScaleReferences;
        private UnityVector3[] m_WrittenScales;
        private Omni.Logical.Transform m_Transform;

        private void OnEnable()
        {
            m_Position = serializedObject.FindProperty("m_LocalPosition");
            m_Rotation = serializedObject.FindProperty("m_LocalRotation");
            m_Scale = serializedObject.FindProperty("m_LocalScale");
            m_ConstrainProportions = serializedObject.FindProperty("m_ConstrainProportionsScale");
        }

        public override void OnInspectorGUI()
        {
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
                DrawFields();
            if (managed)
                EditorGUILayout.HelpBox(OmniL10n.Tr(
                    "This Transform is managed by LogicalTransform.\n" +
                    "Edit position/rotation/scale in the LogicalTransform component.") +
                    ResolveManagedDetail(), MessageType.Info);
        }

        private void DrawFields()
        {
            if (!EditorGUIUtility.wideMode)
            {
                EditorGUIUtility.wideMode = true;
                EditorGUIUtility.labelWidth = EditorGUIUtility.currentViewWidth - 212f;
            }

            // 文言はUnity自身の訳を使い、標準の欄と同じ表記にします。
            serializedObject.Update();
            EditorGUILayout.PropertyField(m_Position, L10nContent(
                "Position", "The local position of this GameObject relative to the parent."));
            serializedObject.ApplyModifiedProperties();
            DrawRotation(L10nContent("Rotation", "The local rotation of this GameObject relative to the parent."));
            DrawScale(L10nContent("Scale", "The local scaling of this GameObject relative to the parent."));

            UnityVector3 world = ((global::UnityEngine.Transform)target).position;
            if (Mathf.Max(Mathf.Abs(world.x), Mathf.Abs(world.y), Mathf.Abs(world.z)) > WorldPositionWarningDistance)
                EditorGUILayout.HelpBox(L10n.Tr(
                    "Due to floating-point precision limitations, it is recommended to bring the world coordinates " +
                    "of the GameObject within a smaller range."), MessageType.Warning);
            EditorGUIUtility.labelWidth = 0f;
        }

        private static GUIContent L10nContent(string text, string tooltip) => new(L10n.Tr(text), L10n.Tr(tooltip));

        private void DrawRotation(GUIContent label)
        {
            Rect rect = EditorGUILayout.GetControlRect();
            label = EditorGUI.BeginProperty(rect, label, m_Rotation);
            var values = new UnityVector3[targets.Length];
            for (int i = 0; i < targets.Length; i++)
                values[i] = TransformUtils.GetInspectorRotation((global::UnityEngine.Transform)targets[i]);
            if (DrawAxes(rect, label, values, out int axis, out float value))
                SetRotationAxis(targets, axis, value);
            EditorGUI.EndProperty();
        }

        private void DrawScale(GUIContent label)
        {
            serializedObject.Update();
            Rect rect = EditorGUILayout.GetControlRect();
            if (m_ConstrainProportions == null || m_ConstrainProportions.hasMultipleDifferentValues ||
                !m_ConstrainProportions.boolValue)
            {
                m_ScaleReferences = null;
                EditorGUI.PropertyField(rect, m_Scale, label);
            }
            else
            {
                label = EditorGUI.BeginProperty(rect, label, m_Scale);
                var values = new UnityVector3[targets.Length];
                for (int i = 0; i < targets.Length; i++)
                    values[i] = ((global::UnityEngine.Transform)targets[i]).localScale;
                if (m_ScaleReferences == null || !Matches(values, m_WrittenScales))
                {
                    m_ScaleReferences = values;
                    m_WrittenScales = values;
                }
                if (DrawAxes(rect, label, values, out int axis, out float value))
                {
                    SetProportionalScale(targets, m_ScaleReferences, axis, value);
                    m_WrittenScales = new UnityVector3[targets.Length];
                    for (int i = 0; i < targets.Length; i++)
                        m_WrittenScales[i] = ((global::UnityEngine.Transform)targets[i]).localScale;
                }
                EditorGUI.EndProperty();
            }
            DrawConstrainToggle(rect);
            serializedObject.ApplyModifiedProperties();
        }

        private void DrawConstrainToggle(Rect row)
        {
            if (m_ConstrainProportions == null) return;
            bool linked = m_ConstrainProportions.boolValue && !m_ConstrainProportions.hasMultipleDifferentValues;
            var rect = new Rect(row.x + EditorGUIUtility.labelWidth - 20f, row.y, 18f, row.height);
            GUIContent icon = EditorGUIUtility.IconContent(linked ? "Linked" : "Unlinked");
            var content = new GUIContent(icon.image, L10n.Tr(
                linked ? "Disable constrained proportions" : "Enable constrained proportions"));
            if (GUI.Button(rect, content, EditorStyles.iconButton)) m_ConstrainProportions.boolValue = !linked;
        }

        private static bool Matches(UnityVector3[] left, UnityVector3[] right)
        {
            if (right == null || left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++)
                if (!left[i].Equals(right[i])) return false;
            return true;
        }

        private static bool DrawAxes(Rect rect, GUIContent label, UnityVector3[] values, out int changedAxis, out float changed)
        {
            changedAxis = -1;
            changed = 0f;
            Rect fields = EditorGUI.PrefixLabel(rect, label);
            float labelWidth = EditorGUIUtility.labelWidth;
            int indent = EditorGUI.indentLevel;
            bool mixed = EditorGUI.showMixedValue;
            EditorGUI.indentLevel = 0;
            float width = (fields.width - AxisSpacing * 2f) / 3f;
            for (int axis = 0; axis < 3; axis++)
            {
                var field = new Rect(fields.x + axis * (width + AxisSpacing), fields.y, width, fields.height);
                EditorGUIUtility.labelWidth = EditorStyles.label.CalcSize(AxisLabels[axis]).x + 2f;
                EditorGUI.showMixedValue = false;
                foreach (UnityVector3 value in values)
                    if (value[axis] != values[0][axis]) EditorGUI.showMixedValue = true;
                EditorGUI.BeginChangeCheck();
                float edited = EditorGUI.FloatField(field, AxisLabels[axis], values[0][axis]);
                if (EditorGUI.EndChangeCheck())
                {
                    changedAxis = axis;
                    changed = edited;
                }
            }
            EditorGUI.showMixedValue = mixed;
            EditorGUI.indentLevel = indent;
            EditorGUIUtility.labelWidth = labelWidth;
            return changedAxis >= 0;
        }

        /// <summary>触った軸だけを書き、他の軸は対象ごとの値を残します。360度を超える入力もそのまま保ちます。</summary>
        internal static void SetRotationAxis(Object[] targets, int axis, float value)
        {
            Undo.RecordObjects(targets, "Set Rotation");
            foreach (Object item in targets)
            {
                var transform = (global::UnityEngine.Transform)item;
                UnityVector3 euler = TransformUtils.GetInspectorRotation(transform);
                euler[axis] = value;
                TransformUtils.SetInspectorRotation(transform, euler);
            }
        }

        /// <summary>触った軸を<paramref name="value"/>にし、他の軸を基準の比率で変えます。基準が0の軸を触ったときは、その軸だけを変えます。</summary>
        internal static void SetProportionalScale(Object[] targets, UnityVector3[] references, int axis, float value)
        {
            Undo.RecordObjects(targets, "Set Scale");
            for (int i = 0; i < targets.Length; i++)
            {
                UnityVector3 scale = references[i];
                if (scale[axis] != 0f) scale *= value / scale[axis];
                scale[axis] = value;
                ((global::UnityEngine.Transform)targets[i]).localScale = scale;
            }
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
