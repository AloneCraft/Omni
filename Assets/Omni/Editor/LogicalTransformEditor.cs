using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// <see cref="LogicalTransform"/> のインスペクタです。
    /// <para>
    /// 既定のインスペクタは固定小数点の生limb配列(<c>ulong[]</c>)をそのまま表示してしまい
    /// 編集できません。標準Transformと同じ「Position/Rotation/ScaleがそれぞれX/Y/Zの1行」
    /// レイアウトで表示します。
    /// </para>
    /// <para>
    /// Position/Scaleは<see cref="LogicalScalar.ToExactString"/>/<see cref="LogicalScalar.TryParseExact"/>
    /// を使い、doubleを経由しない任意精度の10進文字列として編集します
    /// （<see cref="LogicalTransform.LogicalLocalPosition"/> はdoubleへ丸めてしまうため、
    /// このプロジェクト設定のフル精度編集には<see cref="LogicalTransform.ExactLocalPosition"/>等の
    /// 固定小数点のままのAPIを使う必要があります）。
    /// Rotationは向きの精度要件がPosition/Scaleほど厳しくないため、
    /// 標準の<see cref="EditorGUILayout.Vector3Field(string, Vector3)"/>(float精度)をそのまま使います。
    /// </para>
    /// </summary>
    [CustomEditor(typeof(LogicalTransform))]
    [CanEditMultipleObjects]
    public sealed class LogicalTransformEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (serializedObject.isEditingMultipleObjects)
            {
                DrawMultiEditWarning();
                return;
            }

            var logicalTransform = (LogicalTransform)target;

            if (logicalTransform.IsInForbiddenHierarchyPlacement())
            {
                EditorGUILayout.HelpBox(
                    "階層が不正です（LogicalTransform → 通常Transform → LogicalTransformの再開）。" +
                    "詳細はConsoleのエラーを確認してください。",
                    MessageType.Error);
                EditorGUILayout.Space();
            }

            DrawPosition(logicalTransform);
            DrawRotation(logicalTransform);
            DrawScale(logicalTransform);
        }

        private static void DrawMultiEditWarning()
        {
            EditorGUILayout.HelpBox(
                "複数選択時はフル精度編集を提供しません（食い違った値を混ぜて表示すると誤解を招くため）。" +
                "1つずつ選択して編集してください。",
                MessageType.Info);
        }

        private static void DrawPosition(LogicalTransform logicalTransform)
        {
            LogicalVector3 position = logicalTransform.ExactLocalPosition;

            EditorGUI.BeginChangeCheck();
            LogicalVector3 newPosition = DrawExactVector3Row("Position", position);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObjects(
                    new Object[] { logicalTransform, logicalTransform.transform }, "Move Logical Transform");
                logicalTransform.ExactLocalPosition = newPosition;
                logicalTransform.SyncUnityTransform();
                EditorUtility.SetDirty(logicalTransform);
            }
        }

        private static void DrawRotation(LogicalTransform logicalTransform)
        {
            LogicalQuaternion rotation = logicalTransform.ExactLocalRotation;
            var unityRotation = new Quaternion(
                (float)rotation.X.ToDouble(),
                (float)rotation.Y.ToDouble(),
                (float)rotation.Z.ToDouble(),
                (float)rotation.W.ToDouble());
            Vector3 euler = unityRotation.eulerAngles;

            EditorGUI.BeginChangeCheck();
            Vector3 newEuler = EditorGUILayout.Vector3Field("Rotation", euler);
            if (EditorGUI.EndChangeCheck())
            {
                Quaternion newUnityRotation = Quaternion.Euler(newEuler);
                if (!TryFromUnityQuaternion(newUnityRotation, out LogicalQuaternion newRotation))
                {
                    return;
                }

                Undo.RecordObjects(
                    new Object[] { logicalTransform, logicalTransform.transform }, "Rotate Logical Transform");
                logicalTransform.ExactLocalRotation = newRotation;
                logicalTransform.SyncUnityTransform();
                EditorUtility.SetDirty(logicalTransform);
            }
        }

        private static void DrawScale(LogicalTransform logicalTransform)
        {
            LogicalScalar scale = logicalTransform.ExactLocalUniformScale;
            var scaleVector = new LogicalVector3(scale, scale, scale);

            EditorGUI.BeginChangeCheck();
            LogicalVector3 newScaleVector = DrawExactVector3Row("Scale", scaleVector);
            if (EditorGUI.EndChangeCheck())
            {
                // 実体は1つのUniform Scaleなので、3軸のうち既定値から変わった最初のものを採用する。
                LogicalScalar newScale =
                    !newScaleVector.X.Equals(scale) ? newScaleVector.X :
                    !newScaleVector.Y.Equals(scale) ? newScaleVector.Y :
                    newScaleVector.Z;

                Undo.RecordObjects(
                    new Object[] { logicalTransform, logicalTransform.transform }, "Scale Logical Transform");
                logicalTransform.ExactLocalUniformScale = newScale;
                logicalTransform.SyncUnityTransform();
                EditorUtility.SetDirty(logicalTransform);
            }
        }

        /// <summary>
        /// 標準Transformの Vector3Field と同じ「ラベル + X/Y/Zが1行に並ぶ」見た目で、
        /// 任意精度10進文字列(<see cref="LogicalScalar.ToExactString"/>)による編集行を描画します。
        /// </summary>
        private static LogicalVector3 DrawExactVector3Row(string label, LogicalVector3 value)
        {
            Rect rowRect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            Rect fieldsRect = EditorGUI.PrefixLabel(rowRect, new GUIContent(label));

            LogicalScalar[] components = { value.X, value.Y, value.Z };
            string[] axisLabels = { "X", "Y", "Z" };
            float axisWidth = fieldsRect.width / 3f;

            float savedLabelWidth = EditorGUIUtility.labelWidth;
            int savedIndentLevel = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;

            for (int i = 0; i < 3; i++)
            {
                var axisRect = new Rect(
                    fieldsRect.x + (axisWidth * i), fieldsRect.y, axisWidth, fieldsRect.height);

                EditorGUIUtility.labelWidth = 13f;
                string text = EditorGUI.DelayedTextField(
                    axisRect, axisLabels[i], components[i].ToExactString());

                if (LogicalScalar.TryParseExact(text, out LogicalScalar parsed))
                {
                    components[i] = parsed;
                }
                // 変換に失敗した入力は無視し、直前の値を保持します
                // （このAPI全体の「失敗時は直前値を保持」方針に合わせています）。
            }

            EditorGUIUtility.labelWidth = savedLabelWidth;
            EditorGUI.indentLevel = savedIndentLevel;

            return new LogicalVector3(components[0], components[1], components[2]);
        }

        private static bool TryFromUnityQuaternion(Quaternion value, out LogicalQuaternion result)
        {
            result = LogicalQuaternion.Identity;

            float lengthSquared = (value.x * value.x) + (value.y * value.y) +
                (value.z * value.z) + (value.w * value.w);
            if (float.IsNaN(lengthSquared) || float.IsInfinity(lengthSquared) || lengthSquared <= 0f)
            {
                return false;
            }

            if (!LogicalRotationScalar.TryFromDouble(value.x, out LogicalRotationScalar x) ||
                !LogicalRotationScalar.TryFromDouble(value.y, out LogicalRotationScalar y) ||
                !LogicalRotationScalar.TryFromDouble(value.z, out LogicalRotationScalar z) ||
                !LogicalRotationScalar.TryFromDouble(value.w, out LogicalRotationScalar w))
            {
                return false;
            }

            return LogicalQuaternion.TryNormalize(new LogicalQuaternion(x, y, z, w), out result);
        }
    }
}
