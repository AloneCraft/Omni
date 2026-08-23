using System;
using Omni.Core;
using Omni.Localization;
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
    /// <para>
    /// Position/ScaleのX/Y/Zラベルは、<see cref="LogicalScalarDragHandle"/>により標準Transformと
    /// 同じ「ラベルをドラッグして値をスクラブ」操作にも対応しています。
    /// </para>
    /// </summary>
    [CustomEditor(typeof(LogicalTransform))]
    [CanEditMultipleObjects]
    public sealed class LogicalTransformEditor : UnityEditor.Editor
    {
        private const float ScaleLinkButtonWidth = 16f;
        private const float ScaleLinkButtonGap = 2f;

        private bool m_ScaleLinked;

        public override void OnInspectorGUI()
        {
            if (serializedObject.isEditingMultipleObjects)
            {
                DrawMultiEdit();
                return;
            }

            var logicalTransform = (LogicalTransform)target;

            if (logicalTransform.IsInForbiddenHierarchyPlacement())
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Invalid hierarchy (LogicalTransform → ordinary Transform → LogicalTransform " +
                        "resumes). Check the Console error for details."),
                    MessageType.Error);
                EditorGUILayout.Space();
            }

            DrawPosition(logicalTransform);
            DrawRotation(logicalTransform);
            DrawScale(logicalTransform);
            DrawTransformSyncStatus(logicalTransform);
        }

        /// <summary>
        /// Unity Transformへの同期状態を補足します。安全域内では何も表示しません
        /// （大半の対象がここに該当するため、正常時に毎回表示すると煩雑になります）。
        /// </summary>
        private static void DrawTransformSyncStatus(LogicalTransform logicalTransform)
        {
            if (logicalTransform.HasDetectedConflictingWriter)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Transform: diverges from the logical value (another writer was detected). " +
                        "Check the Console error."),
                    MessageType.Error);
                return;
            }

            if (logicalTransform.IsUnityTransformPlaceholder)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Transform: outside the real-space extent (object) and unrepresentable, so " +
                        "this is a placeholder (position 0, scale 1)."),
                    MessageType.Warning);
                return;
            }

            if (logicalTransform.IsPoseNeutralizedForFiniteProxy)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Transform: outside the real-space extent (object), so this holds a reduced-" +
                        "precision real value."),
                    MessageType.Info);
            }
        }

        private void DrawMultiEdit()
        {
            var logicalTransforms = new LogicalTransform[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                logicalTransforms[i] = (LogicalTransform)targets[i];
            }

            DrawExactVector3RowMulti(
                "Position",
                logicalTransforms,
                value => value.ExactLocalPosition,
                (value, position) => value.ExactLocalPosition = position,
                "Move Logical Transforms");
            DrawRotationMulti(logicalTransforms);
            DrawExactVector3RowMulti(
                "Scale",
                logicalTransforms,
                value => value.ExactLocalScale,
                (value, scale) => value.ExactLocalScale = scale,
                "Scale Logical Transforms");
        }

        /// <summary>
        /// <paramref name="logicalTransform"/>と、<see cref="LogicalTransform.SyncUnityTransform()"/>
        /// が書き込む先の実際のUnity<see cref="Transform"/>を、同じUndoグループへまとめて記録します。
        /// Transform側もここで記録しないと、UndoでLogicalTransformの論理値だけが戻り、
        /// SyncUnityTransformが書いたTransformの変更はUndo管理外のまま残るため、
        /// Undoしてもシーンのdirty(*)表示が消えません。
        /// </summary>
        private static void RecordUndo(LogicalTransform logicalTransform, string name)
        {
            Undo.RecordObjects(new UnityEngine.Object[] { logicalTransform, logicalTransform.transform }, name);
        }

        /// <summary>
        /// <see cref="RecordUndo(LogicalTransform, string)"/>の複数選択版です。
        /// </summary>
        private static void RecordUndo(LogicalTransform[] logicalTransforms, string name)
        {
            var targets = new UnityEngine.Object[logicalTransforms.Length * 2];
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                targets[i * 2] = logicalTransforms[i];
                targets[(i * 2) + 1] = logicalTransforms[i].transform;
            }

            Undo.RecordObjects(targets, name);
        }

        private static void DrawPosition(LogicalTransform logicalTransform)
        {
            LogicalVector3 position = logicalTransform.ExactLocalPosition;

            EditorGUI.BeginChangeCheck();
            LogicalVector3 newPosition = DrawExactVector3Row("Position", position);
            if (EditorGUI.EndChangeCheck())
            {
                RecordUndo(logicalTransform, "Move Logical Transform");
                logicalTransform.ExactLocalPosition = newPosition;
                logicalTransform.SyncUnityTransform();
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

                RecordUndo(logicalTransform, "Rotate Logical Transform");
                logicalTransform.ExactLocalRotation = newRotation;
                logicalTransform.SyncUnityTransform();
            }
        }

        private void DrawScale(LogicalTransform logicalTransform)
        {
            LogicalVector3 scale = logicalTransform.ExactLocalScale;

            EditorGUI.BeginChangeCheck();
            LogicalVector3 newScaleVector = DrawExactScaleRow(scale, ref m_ScaleLinked);
            if (EditorGUI.EndChangeCheck())
            {
                RecordUndo(logicalTransform, "Scale Logical Transform");
                logicalTransform.ExactLocalScale = newScaleVector;
                logicalTransform.SyncUnityTransform();
            }
        }

        private static void DrawExactVector3RowMulti(
            string label,
            LogicalTransform[] logicalTransforms,
            Func<LogicalTransform, LogicalVector3> getter,
            Action<LogicalTransform, LogicalVector3> setter,
            string undoName)
        {
            LogicalVector3 first = getter(logicalTransforms[0]);
            LogicalScalar[] shown = { first.X, first.Y, first.Z };
            LogicalScalar[] dragStart = { first.X, first.Y, first.Z };
            bool[] mixed = new bool[3];
            for (int i = 1; i < logicalTransforms.Length; i++)
            {
                LogicalVector3 value = getter(logicalTransforms[i]);
                mixed[0] |= !value.X.Equals(shown[0]);
                mixed[1] |= !value.Y.Equals(shown[1]);
                mixed[2] |= !value.Z.Equals(shown[2]);
            }

            Rect rowRect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            Rect fieldsRect = EditorGUI.PrefixLabel(rowRect, new GUIContent(label));
            string[] axisLabels = { "X", "Y", "Z" };
            float axisWidth = fieldsRect.width / 3f;
            bool[] changed = new bool[3];
            bool[] isDragChange = new bool[3];

            float savedLabelWidth = EditorGUIUtility.labelWidth;
            int savedIndentLevel = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            const float axisLabelWidth = 13f;
            for (int axis = 0; axis < 3; axis++)
            {
                var axisRect = new Rect(
                    fieldsRect.x + (axisWidth * axis), fieldsRect.y, axisWidth, fieldsRect.height);

                // ラベルのドラッグスクラブは、テキストフィールドより先に処理する
                // （先にMouseDownを消費し、ラベルクリックがテキスト編集モードへ入るのを防ぐ）。
                // 複数選択時は、標準Transformと同様「ドラッグ＝先頭オブジェクト基準の相対差分」
                // として扱う（テキスト入力＝全対象への絶対値上書きとは別モード）。
                if (LogicalScalarDragHandle.TryHandleDrag(axisRect, axisLabelWidth, shown[axis], out LogicalScalar dragged))
                {
                    shown[axis] = dragged;
                    changed[axis] = true;
                    isDragChange[axis] = true;
                }

                EditorGUIUtility.labelWidth = axisLabelWidth;
                EditorGUI.showMixedValue = mixed[axis];
                EditorGUI.BeginChangeCheck();
                string text = EditorGUI.DelayedTextField(
                    axisRect, axisLabels[axis], shown[axis].ToExactString());
                if (EditorGUI.EndChangeCheck() &&
                    LogicalScalar.TryParseExact(text, out LogicalScalar parsed))
                {
                    shown[axis] = parsed;
                    changed[axis] = true;
                    isDragChange[axis] = false;
                }
            }

            EditorGUI.showMixedValue = false;
            EditorGUIUtility.labelWidth = savedLabelWidth;
            EditorGUI.indentLevel = savedIndentLevel;
            if (!changed[0] && !changed[1] && !changed[2])
            {
                return;
            }

            LogicalScalar ApplyAxis(int axis, LogicalScalar currentValue)
            {
                if (!changed[axis])
                {
                    return currentValue;
                }

                if (!isDragChange[axis])
                {
                    return shown[axis];
                }

                double delta = shown[axis].ToDouble() - dragStart[axis].ToDouble();
                return LogicalScalar.TryFromDouble(currentValue.ToDouble() + delta, out LogicalScalar next)
                    ? next
                    : currentValue;
            }

            RecordUndo(logicalTransforms, undoName);
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                LogicalVector3 current = getter(logicalTransforms[i]);
                var next = new LogicalVector3(
                    ApplyAxis(0, current.X),
                    ApplyAxis(1, current.Y),
                    ApplyAxis(2, current.Z));
                setter(logicalTransforms[i], next);
                logicalTransforms[i].SyncUnityTransform();
            }
        }

        private static void DrawRotationMulti(LogicalTransform[] logicalTransforms)
        {
            LogicalQuaternion first = logicalTransforms[0].ExactLocalRotation;
            bool mixed = false;
            for (int i = 1; i < logicalTransforms.Length; i++)
            {
                mixed |= !logicalTransforms[i].ExactLocalRotation.Equals(first);
            }

            Quaternion firstUnity = new(
                (float)first.X.ToDouble(),
                (float)first.Y.ToDouble(),
                (float)first.Z.ToDouble(),
                (float)first.W.ToDouble());
            EditorGUI.showMixedValue = mixed;
            EditorGUI.BeginChangeCheck();
            Vector3 euler = EditorGUILayout.Vector3Field("Rotation", firstUnity.eulerAngles);
            bool changed = EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue = false;
            if (!changed ||
                !TryFromUnityQuaternion(Quaternion.Euler(euler), out LogicalQuaternion rotation))
            {
                return;
            }

            RecordUndo(logicalTransforms, "Rotate Logical Transforms");
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                logicalTransforms[i].ExactLocalRotation = rotation;
                logicalTransforms[i].SyncUnityTransform();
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

            const float axisLabelWidth = 13f;
            for (int i = 0; i < 3; i++)
            {
                var axisRect = new Rect(
                    fieldsRect.x + (axisWidth * i), fieldsRect.y, axisWidth, fieldsRect.height);

                // ラベル("X"/"Y"/"Z")のドラッグスクラブは、テキストフィールドより先に処理する
                // （先にMouseDownを消費し、ラベルクリックがテキスト編集モードへ入るのを防ぐ）。
                if (LogicalScalarDragHandle.TryHandleDrag(axisRect, axisLabelWidth, components[i], out LogicalScalar dragged))
                {
                    components[i] = dragged;
                }

                EditorGUIUtility.labelWidth = axisLabelWidth;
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

        /// <summary>
        /// Scale行を描画します。<paramref name="linked"/>がtrueの間は、
        /// いずれか1軸の値が変化した倍率(新値/直前値)を他の2軸にも掛け合わせ、
        /// 標準Transformの「Constrain Proportions」と同じ比例スケールを行います。
        /// 直前値が0の軸を編集した場合は倍率が定義できないため、連動は行いません。
        /// </summary>
        private static LogicalVector3 DrawExactScaleRow(LogicalVector3 value, ref bool linked)
        {
            Rect rowRect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            Rect fieldsRect = EditorGUI.PrefixLabel(rowRect, new GUIContent("Scale"));

            var linkButtonRect = new Rect(fieldsRect.x, fieldsRect.y, ScaleLinkButtonWidth, fieldsRect.height);
            var linkButtonStyle = new GUIStyle(GUI.skin.button) { padding = new RectOffset(1, 1, 1, 1) };
            GUIContent linkIcon = EditorGUIUtility.IconContent(
                linked ? "LockIcon-On" : "LockIcon",
                OmniL10n.Tr(
                    "While ON, changing any one axis applies the same multiplier to the other axes"));
            if (GUI.Button(linkButtonRect, linkIcon, linkButtonStyle))
            {
                linked = !linked;
            }

            fieldsRect.x += ScaleLinkButtonWidth + ScaleLinkButtonGap;
            fieldsRect.width -= ScaleLinkButtonWidth + ScaleLinkButtonGap;

            LogicalScalar[] components = { value.X, value.Y, value.Z };
            LogicalScalar[] previous = { value.X, value.Y, value.Z };
            string[] axisLabels = { "X", "Y", "Z" };
            float axisWidth = fieldsRect.width / 3f;

            float savedLabelWidth = EditorGUIUtility.labelWidth;
            int savedIndentLevel = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;

            const float axisLabelWidth = 13f;
            for (int i = 0; i < 3; i++)
            {
                var axisRect = new Rect(
                    fieldsRect.x + (axisWidth * i), fieldsRect.y, axisWidth, fieldsRect.height);

                // ラベル("X"/"Y"/"Z")のドラッグスクラブは、テキストフィールドより先に処理する
                // （先にMouseDownを消費し、ラベルクリックがテキスト編集モードへ入るのを防ぐ）。
                if (LogicalScalarDragHandle.TryHandleDrag(axisRect, axisLabelWidth, components[i], out LogicalScalar dragged))
                {
                    components[i] = dragged;
                }

                EditorGUIUtility.labelWidth = axisLabelWidth;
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

            if (linked)
            {
                ApplyLinkedScaleRatio(components, previous);
            }

            return new LogicalVector3(components[0], components[1], components[2]);
        }

        /// <summary>
        /// <paramref name="components"/>のうち<paramref name="previous"/>から変化した軸を検出し、
        /// その倍率(新値/直前値)を他の軸へも掛け合わせます。
        /// </summary>
        private static void ApplyLinkedScaleRatio(LogicalScalar[] components, LogicalScalar[] previous)
        {
            int editedAxis = -1;
            for (int i = 0; i < 3; i++)
            {
                if (!components[i].Equals(previous[i]))
                {
                    editedAxis = i;
                }
            }

            if (editedAxis < 0 || previous[editedAxis].IsZero)
            {
                return;
            }

            if (!LogicalScalar.TryDivide(components[editedAxis], previous[editedAxis], out LogicalScalar ratio))
            {
                return;
            }

            for (int i = 0; i < 3; i++)
            {
                if (i == editedAxis)
                {
                    continue;
                }

                if (LogicalScalar.TryMultiply(previous[i], ratio, out LogicalScalar scaled))
                {
                    components[i] = scaled;
                }
                // 掛け算が失敗した場合(精度上限など)は直前値を保持します。
            }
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
