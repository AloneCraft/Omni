using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// Transform の Inspector に LogicalTransform 管理の表示切り替えを差し込みます。
    /// <para>
    /// LogicalTransform が付いている間は論理値が正本で Transform は出力先なので、
    /// 直接編集を防ぐため読み取り専用（グレーアウト）にします。
    /// 付いていない通常のGameObjectでは標準のTransform Inspectorと同じ見た目で
    /// 編集可能なまま表示します。
    /// </para>
    /// </summary>
    /// <remarks>
    /// この CustomEditor はプロジェクト全体の Transform Inspector を置き換えるため、
    /// LogicalTransform と無関係なオブジェクトでは既定の描画以外に何も足しません。
    /// </remarks>
    [CustomEditor(typeof(Transform), true)]
    [CanEditMultipleObjects]
    public sealed class LogicalTransformReadOnlyEditor : UnityEditor.Editor
    {
        /// <summary>
        /// 「Constrain Proportions」が途中で切れずに収まるラベル幅です。
        /// </summary>
        private const float ConstrainProportionsLabelWidth = 170.0f;

        private static readonly GUIContent PositionLabel = new("Position");
        private static readonly GUIContent RotationLabel = new("Rotation");
        private static readonly GUIContent ScaleLabel = new("Scale");
        private static readonly GUIContent ConstrainProportionsLabel = new("Constrain Proportions");

        private bool m_IsLogicalTransformObject;

        private void OnEnable()
        {
            m_IsLogicalTransformObject = false;

            foreach (Object t in targets)
            {
                if (t is Component c && c.TryGetComponent<LogicalTransform>(out _))
                {
                    m_IsLogicalTransformObject = true;
                    break;
                }
            }
        }

        public override void OnInspectorGUI()
        {
            if (!m_IsLogicalTransformObject)
            {
                DrawPositionRotationScale(editable: true);
                return;
            }

            DrawPositionRotationScale(editable: false);

            EditorGUILayout.HelpBox(
                "この Transform は LogicalTransform によって管理されています。\n" +
                "位置・回転・スケールは LogicalTransform コンポーネントで編集してください。",
                MessageType.Info);
        }

        /// <summary>
        /// Unity 標準の Transform Inspector と同じ並び・名前（Position, Rotation, Scale）で
        /// 描画します。<c>DrawDefaultInspector</c> は生の直列化順・フィールド名
        /// （m_LocalRotation, m_LocalPosition, m_LocalScale →「ローカル回転」「ローカル位置」
        /// 「ローカルスケール」）のまま出てしまい、標準 Transform Inspector と見た目が食い違います。
        /// LogicalTransform の有無に関わらず<b>同じ並び・同じ名前</b>にするため、
        /// 読み取り専用（LogicalTransform 管理下）と編集可能の双方でこれを使います。
        /// </summary>
        /// <param name="editable">
        /// false のとき全フィールドをグレーアウトします（LogicalTransform が正本のため）。
        /// </param>
        private void DrawPositionRotationScale(bool editable)
        {
            serializedObject.Update();

            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && editable;

            // Position / Scale は SerializedProperty 経由にします。複数選択時の
            // 混在値表示と Undo が Unity 側で正しく処理されるためです。
            SerializedProperty position = serializedObject.FindProperty("m_LocalPosition");
            if (position != null)
            {
                EditorGUILayout.PropertyField(position, PositionLabel);
            }

            // 回転だけは直列化形式が Quaternion で、標準 Inspector と同じオイラー角表示に
            // するため Transform から読み直します。
            var transformTarget = target as Transform;
            if (transformTarget != null)
            {
                EditorGUI.BeginChangeCheck();
                Vector3 euler = EditorGUILayout.Vector3Field(
                    RotationLabel, transformTarget.localEulerAngles);
                if (EditorGUI.EndChangeCheck() && editable)
                {
                    Undo.RecordObjects(targets, "Rotate Transform");
                    foreach (Object each in targets)
                    {
                        if (each is Transform eachTransform)
                        {
                            eachTransform.localEulerAngles = euler;
                        }
                    }
                }
            }

            SerializedProperty scale = serializedObject.FindProperty("m_LocalScale");
            if (scale != null)
            {
                EditorGUILayout.PropertyField(scale, ScaleLabel);
            }

            GUI.enabled = previousEnabled;

            DrawConstrainProportions(editable);

            if (editable)
            {
                serializedObject.ApplyModifiedProperties();
            }
        }

        /// <summary>
        /// Constrain Proportions を、ラベルが途中で切れないだけの幅を確保して描きます。
        /// </summary>
        /// <remarks>
        /// 既定の <see cref="EditorGUIUtility.labelWidth"/> だと「Constrain Proportions Sc…」
        /// のように切れ、チェックボックスと重なって読めません。この行だけラベル幅を広げ、
        /// チェックボックスを右へ寄せます。
        /// </remarks>
        private void DrawConstrainProportions(bool editable)
        {
            SerializedProperty constrain =
                serializedObject.FindProperty("m_ConstrainProportionsScale");
            if (constrain == null)
            {
                return;
            }

            float previousLabelWidth = EditorGUIUtility.labelWidth;
            bool previousEnabled = GUI.enabled;
            try
            {
                EditorGUIUtility.labelWidth = ConstrainProportionsLabelWidth;
                GUI.enabled = previousEnabled && editable;
                EditorGUILayout.PropertyField(constrain, ConstrainProportionsLabel);
            }
            finally
            {
                GUI.enabled = previousEnabled;
                EditorGUIUtility.labelWidth = previousLabelWidth;
            }
        }
    }
}
