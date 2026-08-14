using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// <see cref="LogicalScalarField"/>のInspector表示です。
    /// <para>
    /// 既定のインスペクタは内部のlimb配列(<c>ulong[]</c>)をそのまま表示してしまい編集できません。
    /// <see cref="LogicalTransformEditor"/>と同様に、<see cref="LogicalScalar.ToExactString"/>/
    /// <see cref="LogicalScalar.TryParseExact"/>による任意精度の10進文字列として1行で編集します。
    /// ラベルは<see cref="LogicalScalarDragHandle"/>により標準Transformと同じ
    /// 「ラベルをドラッグして値をスクラブ」操作にも対応しています。
    /// </para>
    /// </summary>
    [CustomPropertyDrawer(typeof(LogicalScalarField))]
    public sealed class LogicalScalarFieldDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            SerializedProperty limbsProperty = property.FindPropertyRelative("m_Limbs");
            LogicalScalar value = ReadValue(limbsProperty);

            EditorGUI.BeginProperty(position, label, property);

            // ラベルのドラッグスクラブは、テキストフィールドより先に処理する
            // （先にMouseDownを消費し、ラベルクリックがテキスト編集モードへ入るのを防ぐ）。
            if (LogicalScalarDragHandle.TryHandleDrag(position, EditorGUIUtility.labelWidth, value, out LogicalScalar dragged))
            {
                WriteValue(limbsProperty, dragged);
                value = dragged;
            }

            EditorGUI.BeginChangeCheck();
            string text = EditorGUI.DelayedTextField(position, label, value.ToExactString());
            if (EditorGUI.EndChangeCheck() &&
                LogicalScalar.TryParseExact(text, out LogicalScalar parsed))
            {
                WriteValue(limbsProperty, parsed);
            }

            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUIUtility.singleLineHeight;
        }

        private static LogicalScalar ReadValue(SerializedProperty limbsProperty)
        {
            var limbs = new ulong[LogicalPrecision.LimbCount];
            int count = Mathf.Min(limbs.Length, limbsProperty.arraySize);
            for (int i = 0; i < count; i++)
            {
                limbs[i] = unchecked((ulong)limbsProperty.GetArrayElementAtIndex(i).longValue);
            }

            return new LogicalScalar(LogicalIntRaw.FromLimbArray(limbs));
        }

        private static void WriteValue(SerializedProperty limbsProperty, LogicalScalar value)
        {
            ulong[] limbs = value.Raw.ToLimbArray();
            limbsProperty.arraySize = limbs.Length;
            for (int i = 0; i < limbs.Length; i++)
            {
                limbsProperty.GetArrayElementAtIndex(i).longValue = unchecked((long)limbs[i]);
            }

            limbsProperty.serializedObject.ApplyModifiedProperties();
        }
    }
}
