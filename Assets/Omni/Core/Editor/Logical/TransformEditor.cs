using Omni.Editor;
using System;
using Omni.Core;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// <see cref="Omni.Logical.Transform"/> のインスペクタです。
    /// <para>
    /// 既定のインスペクタは固定小数点の生limb配列(<c>ulong[]</c>)をそのまま表示してしまい
    /// 編集できません。標準Transformと同じ「Position/Rotation/ScaleがそれぞれX/Y/Zの1行」
    /// レイアウトで表示します。
    /// </para>
    /// <para>
    /// Position/Scaleは<see cref="Omni.Logical.Scalar.ToString"/>/<see cref="Omni.Logical.Scalar.TryParse"/>
    /// を使い、Logical正本のまま任意精度10進文字列として編集します。
    /// Rotationは向きの精度要件がPosition/Scaleほど厳しくないため、
    /// 標準の<c>EditorGUILayout.Vector3Field(string, global::UnityEngine.Vector3)</c>(float精度)をそのまま使います。
    /// </para>
    /// <para>
    /// Position/ScaleのX/Y/Zラベルは、<see cref="Omni.Logical.ScalarDragHandle"/>により標準Transformと
    /// 同じ「ラベルをドラッグして値をスクラブ」操作にも対応しています。
    /// </para>
    /// </summary>
    [CustomEditor(typeof(Omni.Logical.Transform))]
    [CanEditMultipleObjects]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor", sourceAssembly: null, sourceClassName: "LogicalTransformEditor")]
    public sealed class TransformEditor : UnityEditor.Editor
    {
        private const float ScaleLinkButtonWidth = 16f;
        private const float ScaleLinkButtonGap = 2f;

        private bool m_ScaleLinked;

        public override void OnInspectorGUI()
        {
            EditorGUILayout.LabelField("Logical Transform", EditorStyles.boldLabel);
            if (serializedObject.isEditingMultipleObjects)
            {
                DrawMultiEdit();
                return;
            }

            var logicalTransform = (Omni.Logical.Transform)target;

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
            DrawNearPatch(logicalTransform);
            DrawTransformSyncStatus(logicalTransform);
        }

        /// <summary>
        /// 「視点の近くの長い三角形を作り直す」チェックボックス。中身は別の部品 <see cref="Omni.OmniNearPatch"/>(付け外しする)。
        /// MeshFilter のある物だけに出す。設計: DevelopmentDocs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md
        /// </summary>
        private static void DrawNearPatch(Omni.Logical.Transform logicalTransform)
        {
            MeshFilter filter = logicalTransform.GetComponent<MeshFilter>();
            if (filter == null) return;
            Omni.OmniNearPatch patch = logicalTransform.GetComponent<Omni.OmniNearPatch>();
            EditorGUI.BeginChangeCheck();
            bool enabled = EditorGUILayout.Toggle(
                new GUIContent(OmniL10n.Tr("Near cut-out of long triangles"),
                    OmniL10n.Tr("Adds OmniNearPatch (near cut-out): the parts of triangles longer than 100 km near the camera are cut out on the CPU so they are not partly missing.")),
                patch != null);
            if (EditorGUI.EndChangeCheck())
            {
                if (enabled && patch == null) AddNearPatch(filter);
                else if (!enabled && patch != null) Undo.DestroyObjectImmediate(patch);
            }
        }

        private static void AddNearPatch(MeshFilter filter)
        {
            Omni.OmniNearPatch patch = Undo.AddComponent<Omni.OmniNearPatch>(filter.gameObject);
            if (patch != null) patch.Bake();
        }

        /// <summary>
        /// 大きな倍率を入れた時、この物と子の、長い三角形を持つのに <see cref="Omni.OmniNearPatch"/> の無い物へ自動で付けて知らせます。
        /// </summary>
        private static void AddNearPatchWhereNeeded(Omni.Logical.Transform logicalTransform)
        {
            foreach (MeshFilter filter in logicalTransform.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.GetComponent<Omni.OmniNearPatch>() != null || !Omni.OmniNearPatchSystem.NeedsPatch(filter)) continue;
                AddNearPatch(filter);
                Debug.Log(OmniL10n.Tr(
                    "Added OmniNearPatch to {0}: it now has triangles longer than 100 km, whose parts near the camera are cut out (near cut-out) so they are not partly missing.",
                    filter.name), filter);
            }
        }

        /// <summary>
        /// Unity Transformへの同期状態を補足します。安全域内では何も表示しません
        /// （大半の対象がここに該当するため、正常時に毎回表示すると煩雑になります）。
        /// </summary>
        private static void DrawTransformSyncStatus(Omni.Logical.Transform logicalTransform)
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
            var logicalTransforms = new Omni.Logical.Transform[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                logicalTransforms[i] = (Omni.Logical.Transform)targets[i];
            }

            DrawVector3RowMulti(
                OmniL10n.Tr("Position"),
                logicalTransforms,
                value => value.LocalPosition,
                (value, position) => value.LocalPosition = position,
                OmniL10n.Tr("Move Logical Transforms"));
            DrawRotationMulti(logicalTransforms);
            DrawVector3RowMulti(
                OmniL10n.Tr("Scale"),
                logicalTransforms,
                value => value.LocalScale,
                (value, scale) => value.LocalScale = scale,
                OmniL10n.Tr("Scale Logical Transforms"));
        }

        /// <summary>
        /// <paramref name="logicalTransform"/>と、<see cref="Omni.Logical.Transform.SyncUnityTransform()"/>
        /// が書き込む先の実際のUnity<see cref="global::UnityEngine.Transform"/>を、同じUndoグループへまとめて記録します。
        /// Transform側もここで記録しないと、UndoでLogicalTransformの論理値だけが戻り、
        /// SyncUnityTransformが書いたTransformの変更はUndo管理外のまま残るため、
        /// Undoしてもシーンのdirty(*)表示が消えません。
        /// </summary>
        private static void RecordUndo(Omni.Logical.Transform logicalTransform, string name)
        {
            Undo.RecordObjects(new UnityEngine.Object[] { logicalTransform, logicalTransform.transform }, name);
        }

        /// <summary>
        /// <see cref="RecordUndo(Omni.Logical.Transform, string)"/>の複数選択版です。
        /// </summary>
        private static void RecordUndo(Omni.Logical.Transform[] logicalTransforms, string name)
        {
            var targets = new UnityEngine.Object[logicalTransforms.Length * 2];
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                targets[i * 2] = logicalTransforms[i];
                targets[(i * 2) + 1] = logicalTransforms[i].transform;
            }

            Undo.RecordObjects(targets, name);
        }

        private static void DrawPosition(Omni.Logical.Transform logicalTransform)
        {
            Omni.Logical.Vector3 position = logicalTransform.LocalPosition;

            EditorGUI.BeginChangeCheck();
            Omni.Logical.Vector3 newPosition = DrawVector3Row(OmniL10n.Tr("Position"), position);
            if (EditorGUI.EndChangeCheck())
            {
                RecordUndo(logicalTransform, OmniL10n.Tr("Move Logical Transform"));
                logicalTransform.LocalPosition = newPosition;
                logicalTransform.SyncUnityTransform();
            }
        }

        private static void DrawRotation(Omni.Logical.Transform logicalTransform)
        {
            Omni.Logical.Quaternion rotation = logicalTransform.LocalRotation;
            global::UnityEngine.Quaternion unityRotation = global::UnityEngine.Quaternion.identity;
            if (rotation.TryToFloat4(out float x, out float y, out float z, out float w))
            {
                unityRotation = new global::UnityEngine.Quaternion(x, y, z, w);
            }

            global::UnityEngine.Vector3 euler = unityRotation.eulerAngles;

            EditorGUI.BeginChangeCheck();
            global::UnityEngine.Vector3 newEuler = EditorGUILayout.Vector3Field(OmniL10n.Tr("Rotation"), euler);
            if (EditorGUI.EndChangeCheck())
            {
                global::UnityEngine.Quaternion newUnityRotation = global::UnityEngine.Quaternion.Euler(newEuler);
                if (!TryFromUnityQuaternion(newUnityRotation, out Omni.Logical.Quaternion newRotation))
                {
                    return;
                }

                RecordUndo(logicalTransform, OmniL10n.Tr("Rotate Logical Transform"));
                logicalTransform.LocalRotation = newRotation;
                logicalTransform.SyncUnityTransform();
            }
        }

        private void DrawScale(Omni.Logical.Transform logicalTransform)
        {
            Omni.Logical.Vector3 scale = logicalTransform.LocalScale;

            EditorGUI.BeginChangeCheck();
            Omni.Logical.Vector3 newScaleVector = DrawScaleRow(scale, ref m_ScaleLinked);
            if (EditorGUI.EndChangeCheck())
            {
                RecordUndo(logicalTransform, OmniL10n.Tr("Scale Logical Transform"));
                logicalTransform.LocalScale = newScaleVector;
                logicalTransform.SyncUnityTransform();
                AddNearPatchWhereNeeded(logicalTransform);
            }
        }

        private static void DrawVector3RowMulti(
            string label,
            Omni.Logical.Transform[] logicalTransforms,
            Func<Omni.Logical.Transform, Omni.Logical.Vector3> getter,
            Action<Omni.Logical.Transform, Omni.Logical.Vector3> setter,
            string undoName)
        {
            Omni.Logical.Vector3 first = getter(logicalTransforms[0]);
            Omni.Logical.Scalar[] shown = { first.X, first.Y, first.Z };
            Omni.Logical.Scalar[] dragStart = { first.X, first.Y, first.Z };
            bool[] mixed = new bool[3];
            for (int i = 1; i < logicalTransforms.Length; i++)
            {
                Omni.Logical.Vector3 value = getter(logicalTransforms[i]);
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
                if (Omni.Logical.ScalarDragHandle.TryHandleDrag(axisRect, axisLabelWidth, shown[axis], out Omni.Logical.Scalar dragged))
                {
                    shown[axis] = dragged;
                    changed[axis] = true;
                    isDragChange[axis] = true;
                }

                EditorGUIUtility.labelWidth = axisLabelWidth;
                EditorGUI.showMixedValue = mixed[axis];
                EditorGUI.BeginChangeCheck();
                string text = EditorGUI.DelayedTextField(
                    axisRect, axisLabels[axis], shown[axis].ToString());
                if (EditorGUI.EndChangeCheck() &&
                    Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar parsed))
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

            Omni.Logical.Scalar ApplyAxis(int axis, Omni.Logical.Scalar currentValue)
            {
                if (!changed[axis])
                {
                    return currentValue;
                }

                if (!isDragChange[axis])
                {
                    return shown[axis];
                }

                return Omni.Logical.Scalar.TrySubtract(shown[axis], dragStart[axis], out Omni.Logical.Scalar delta) &&
                    Omni.Logical.Scalar.TryAdd(currentValue, delta, out Omni.Logical.Scalar next)
                    ? next
                    : currentValue;
            }

            RecordUndo(logicalTransforms, undoName);
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                Omni.Logical.Vector3 current = getter(logicalTransforms[i]);
                var next = new Omni.Logical.Vector3(
                    ApplyAxis(0, current.X),
                    ApplyAxis(1, current.Y),
                    ApplyAxis(2, current.Z));
                setter(logicalTransforms[i], next);
                logicalTransforms[i].SyncUnityTransform();
            }
        }

        private static void DrawRotationMulti(Omni.Logical.Transform[] logicalTransforms)
        {
            Omni.Logical.Quaternion first = logicalTransforms[0].LocalRotation;
            bool mixed = false;
            for (int i = 1; i < logicalTransforms.Length; i++)
            {
                mixed |= !logicalTransforms[i].LocalRotation.Equals(first);
            }

            global::UnityEngine.Quaternion firstUnity = global::UnityEngine.Quaternion.identity;
            if (first.TryToFloat4(out float x, out float y, out float z, out float w))
            {
                firstUnity = new global::UnityEngine.Quaternion(x, y, z, w);
            }
            EditorGUI.showMixedValue = mixed;
            EditorGUI.BeginChangeCheck();
            global::UnityEngine.Vector3 euler = EditorGUILayout.Vector3Field(OmniL10n.Tr("Rotation"), firstUnity.eulerAngles);
            bool changed = EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue = false;
            if (!changed ||
                !TryFromUnityQuaternion(global::UnityEngine.Quaternion.Euler(euler), out Omni.Logical.Quaternion rotation))
            {
                return;
            }

            RecordUndo(logicalTransforms, OmniL10n.Tr("Rotate Logical Transforms"));
            for (int i = 0; i < logicalTransforms.Length; i++)
            {
                logicalTransforms[i].LocalRotation = rotation;
                logicalTransforms[i].SyncUnityTransform();
            }
        }

        /// <summary>
        /// 標準Transformの Vector3Field と同じ「ラベル + X/Y/Zが1行に並ぶ」見た目で、
        /// 任意精度10進文字列(<see cref="Omni.Logical.Scalar.ToString"/>)による編集行を描画します。
        /// </summary>
        private static Omni.Logical.Vector3 DrawVector3Row(string label, Omni.Logical.Vector3 value)
        {
            Rect rowRect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            Rect fieldsRect = EditorGUI.PrefixLabel(rowRect, new GUIContent(label));

            Omni.Logical.Scalar[] components = { value.X, value.Y, value.Z };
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
                if (Omni.Logical.ScalarDragHandle.TryHandleDrag(axisRect, axisLabelWidth, components[i], out Omni.Logical.Scalar dragged))
                {
                    components[i] = dragged;
                }

                EditorGUIUtility.labelWidth = axisLabelWidth;
                string text = EditorGUI.DelayedTextField(
                    axisRect, axisLabels[i], components[i].ToString());

                if (Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar parsed))
                {
                    components[i] = parsed;
                }
                // 変換に失敗した入力は無視し、直前の値を保持します
                // （このAPI全体の「失敗時は直前値を保持」方針に合わせています）。
            }

            EditorGUIUtility.labelWidth = savedLabelWidth;
            EditorGUI.indentLevel = savedIndentLevel;

            return new Omni.Logical.Vector3(components[0], components[1], components[2]);
        }

        /// <summary>
        /// Scale行を描画します。<paramref name="linked"/>がtrueの間は、
        /// いずれか1軸の値が変化した倍率(新値/直前値)を他の2軸にも掛け合わせ、
        /// 標準Transformの「Constrain Proportions」と同じ比例スケールを行います。
        /// 直前値が0の軸を編集した場合は倍率が定義できないため、連動は行いません。
        /// </summary>
        private static Omni.Logical.Vector3 DrawScaleRow(Omni.Logical.Vector3 value, ref bool linked)
        {
            Rect rowRect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            Rect fieldsRect = EditorGUI.PrefixLabel(rowRect, new GUIContent(OmniL10n.Tr("Scale")));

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

            Omni.Logical.Scalar[] components = { value.X, value.Y, value.Z };
            Omni.Logical.Scalar[] previous = { value.X, value.Y, value.Z };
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
                if (Omni.Logical.ScalarDragHandle.TryHandleDrag(axisRect, axisLabelWidth, components[i], out Omni.Logical.Scalar dragged))
                {
                    components[i] = dragged;
                }

                EditorGUIUtility.labelWidth = axisLabelWidth;
                string text = EditorGUI.DelayedTextField(
                    axisRect, axisLabels[i], components[i].ToString());

                if (Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar parsed))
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

            return new Omni.Logical.Vector3(components[0], components[1], components[2]);
        }

        /// <summary>
        /// <paramref name="components"/>のうち<paramref name="previous"/>から変化した軸を検出し、
        /// その倍率(新値/直前値)を他の軸へも掛け合わせます。
        /// </summary>
        private static void ApplyLinkedScaleRatio(Omni.Logical.Scalar[] components, Omni.Logical.Scalar[] previous)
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

            if (!Omni.Logical.Scalar.TryDivide(components[editedAxis], previous[editedAxis], out Omni.Logical.Scalar ratio))
            {
                return;
            }

            for (int i = 0; i < 3; i++)
            {
                if (i == editedAxis)
                {
                    continue;
                }

                if (Omni.Logical.Scalar.TryMultiply(previous[i], ratio, out Omni.Logical.Scalar scaled))
                {
                    components[i] = scaled;
                }
                // 掛け算が失敗した場合(精度上限など)は直前値を保持します。
            }
        }

        private static bool TryFromUnityQuaternion(global::UnityEngine.Quaternion value, out Omni.Logical.Quaternion result)
        {
            result = Omni.Logical.Quaternion.Identity;

            float lengthSquared = (value.x * value.x) + (value.y * value.y) +
                (value.z * value.z) + (value.w * value.w);
            if (float.IsNaN(lengthSquared) || float.IsInfinity(lengthSquared) || lengthSquared <= 0f)
            {
                return false;
            }

            return Omni.Logical.Quaternion.TryFromFloat4(value.x, value.y, value.z, value.w, out result);
        }
    }
}
