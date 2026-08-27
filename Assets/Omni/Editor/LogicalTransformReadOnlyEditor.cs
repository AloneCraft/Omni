using Omni.Localization;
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

        // GUIContentはTr()結果を含むためstatic readonlyにせず、参照のたびに組み立てる
        // プロパティにする（固定キャッシュすると言語切替に追随しない）。
        private static GUIContent PositionLabel => new(OmniL10n.Tr("Position"));
        private static GUIContent RotationLabel => new(OmniL10n.Tr("Rotation"));
        private static GUIContent ScaleLabel => new(OmniL10n.Tr("Scale"));
        private static GUIContent ConstrainProportionsLabel => new(OmniL10n.Tr("Constrain Proportions"));

        private bool m_IsLogicalTransformObject;

        // 単一選択のときだけ、診断表示(ResolveLogicalManagedDetail)のために保持します。
        // 複数選択時は対象ごとに状態が異なり得るため、診断は出しません。
        private LogicalTransform m_LogicalTransform;

        private void OnEnable()
        {
            m_IsLogicalTransformObject = false;
            m_LogicalTransform = null;

            foreach (Object t in targets)
            {
                if (t is Component c && c.TryGetComponent(out LogicalTransform logical))
                {
                    m_IsLogicalTransformObject = true;
                    if (targets.Length == 1)
                    {
                        m_LogicalTransform = logical;
                    }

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
                OmniL10n.Tr(
                    "This Transform is managed by LogicalTransform.\n" +
                    "Edit position/rotation/scale in the LogicalTransform component.") +
                ResolveLogicalManagedDetail(),
                MessageType.Info);
        }

        /// <summary>
        /// 安全域外の対象で、上に表示された値が「精度を落とした実値」か
        /// 「表現不能なプレースホルダ」か「論理値と食い違っているバグ」かを、
        /// Consoleを見なくても分かるよう1行で補足します。
        /// </summary>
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
                    Undo.RecordObjects(targets, OmniL10n.Tr("Rotate Transform"));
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
