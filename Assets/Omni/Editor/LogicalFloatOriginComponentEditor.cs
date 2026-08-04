using Omni.Core;
using UnityEditor;

namespace Omni.Editor
{
    /// <summary>
    /// <see cref="LogicalFloatOriginComponent"/> のインスペクタです。
    /// <para>
    /// 既定インスペクタは全フィールドを常に出しますが、Max Local Range は
    /// <see cref="LogicalFloatOriginMode.Threshold"/> のときしか読まれません
    /// （<see cref="LogicalFloatOriginComponent"/> の <c>Update()</c> 参照。Continuous では
    /// <c>UpdateOriginContinuous</c> に Anchor Grid Size しか渡していません）。
    /// Continuous を選んでいる間も表示したままだと「変えても何も起きない」項目に見え、
    /// 原因の分からない混乱の元になるため、Threshold のときだけ表示します。
    /// </para>
    /// </summary>
    [CustomEditor(typeof(LogicalFloatOriginComponent))]
    [CanEditMultipleObjects]
    public sealed class LogicalFloatOriginComponentEditor : UnityEditor.Editor
    {
        private SerializedProperty m_Mode;
        private SerializedProperty m_MaxLocalRange;
        private SerializedProperty m_AnchorGridSize;

        private void OnEnable()
        {
            m_Mode = serializedObject.FindProperty("m_Mode");
            m_MaxLocalRange = serializedObject.FindProperty("m_MaxLocalRange");
            m_AnchorGridSize = serializedObject.FindProperty("m_AnchorGridSize");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(m_Mode);

            // モードが混在していると「どれが有効か」を一意に決められないため、
            // その場合だけ Max Local Range も出しておきます。
            bool showMaxLocalRange = m_Mode.hasMultipleDifferentValues ||
                (LogicalFloatOriginMode)m_Mode.enumValueIndex == LogicalFloatOriginMode.Threshold;

            if (showMaxLocalRange)
            {
                EditorGUILayout.PropertyField(m_MaxLocalRange);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "Continuous モードでは Max Local Range は使われません" +
                    "（毎フレーム Anchor Grid Size のグリッド点へ追従するため、" +
                    "距離の閾値という概念がありません）。",
                    MessageType.None);
            }

            EditorGUILayout.PropertyField(m_AnchorGridSize);

            serializedObject.ApplyModifiedProperties();
        }
    }
}
