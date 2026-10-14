using Omni.Editor;
using Omni.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Logical
{
    /// <summary>
    /// <see cref="Omni.Logical.ScalarField"/>のInspector表示です。
    /// <para>
    /// 既定のインスペクタは内部のlimb配列(<c>ulong[]</c>)をそのまま表示してしまい編集できません。
    /// <see cref="Omni.Logical.TransformEditor"/>と同様に、<see cref="Omni.Logical.Scalar.ToString"/>/
    /// 共通の論理数式評価器で編集します。式自体は保存せず評価した数値だけを保存します。
    /// ラベルは<see cref="Omni.Logical.ScalarDragHandle"/>により標準Transformと同じ
    /// 「ラベルをドラッグして値をスクラブ」操作にも対応しています。
    /// </para>
    /// </summary>
    [CustomPropertyDrawer(typeof(Omni.Logical.ScalarField))]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor", sourceAssembly: null, sourceClassName: "LogicalScalarFieldDrawer")]
    public sealed class ScalarFieldDrawer : PropertyDrawer
    {
        // PropertyDrawerはInspectorの再構築時に作り直されることがあるため、編集中の式は
        // Drawerインスタンスではなく対象Object群とProperty Pathに結び付けます。
        private static readonly Dictionary<string, Omni.Logical.ExpressionEditState> States =
            new Dictionary<string, Omni.Logical.ExpressionEditState>();

        internal static Omni.Logical.ExpressionEditState State(SerializedProperty property)
        {
            string key = BuildStateKey(property);
            var value = ReadValue(property.FindPropertyRelative("m_Limbs"));
            if (!States.TryGetValue(key, out var state))
            {
                // Drawerの再利用で破棄済みInspectorの入力を無制限に保持しません。
                if (States.Count > 128) States.Clear();
                States[key] = state = new Omni.Logical.ExpressionEditState(value);
            }
            state.Synchronize(value);
            return state;
        }

        /// <summary>
        /// 同じ対象を指すSerializedObjectを作り直しても同じになり、別の対象または
        /// Property Pathとは衝突しないEditorセッション内キーを構築します。
        /// </summary>
        internal static string BuildStateKey(SerializedProperty property)
        {
            if (property == null) throw new ArgumentNullException(nameof(property));

            UnityEngine.Object[] targets = property.serializedObject.targetObjects;
            var identifiers = new string[targets.Length];
            for (int index = 0; index < targets.Length; index++)
            {
                UnityEngine.Object target = targets[index];
                if (target == null)
                {
                    identifiers[index] = "null";
                    continue;
                }

                GlobalObjectId globalId = GlobalObjectId.GetGlobalObjectIdSlow(target);
                identifiers[index] = globalId.Equals(default(GlobalObjectId))
                    ? "instance:" + EntityId.ToULong(target.GetEntityId()).ToString(CultureInfo.InvariantCulture)
                    : "global:" + globalId;
            }

            // 複数選択の選択順が変わっても同じ編集対象として扱います。
            Array.Sort(identifiers, StringComparer.Ordinal);
            var builder = new StringBuilder(property.propertyPath.Length + identifiers.Length * 64);
            AppendKeyPart(builder, property.propertyPath);
            for (int index = 0; index < identifiers.Length; index++)
            {
                AppendKeyPart(builder, identifiers[index]);
            }
            return builder.ToString();
        }

        private static void AppendKeyPart(StringBuilder builder, string value)
        {
            builder.Append(value.Length).Append(':').Append(value).Append(';');
        }

        internal static void ClearEditStatesForTests()
        {
            States.Clear();
        }

        /// <summary>UI Toolkit Inspectorでも同じIMGUI入力をホストし、確定・取消の挙動を統一します。</summary>
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            var copy = property.Copy();
            return new IMGUIContainer(() =>
            {
                if (copy.serializedObject.targetObject == null) return;
                var label = new GUIContent(copy.displayName, copy.tooltip);
                OnGUI(EditorGUILayout.GetControlRect(false, GetPropertyHeight(copy, label)), copy, label);
            });
        }

        // 数値欄は左詰めで表示します（Unity標準の数値欄は右詰めのため、Logical値だけ揃えません）。
        // EditorStylesを初回参照時に複製するため、static フィールドにキャッシュします。
        private static GUIStyle s_LeftAlignedTextField;
        private static GUIStyle LeftAlignedTextField =>
            s_LeftAlignedTextField ??= new GUIStyle(EditorStyles.textField) { alignment = TextAnchor.MiddleLeft };

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            SerializedProperty limbsProperty = property.FindPropertyRelative("m_Limbs");
            Omni.Logical.Scalar value = ReadValue(limbsProperty);
            var state = State(property);
            var fieldRect = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            string controlName = "OmniLogicalExpression:" + BuildStateKey(property);

            EditorGUI.BeginProperty(position, label, property);
            bool previousMixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape &&
                GUI.GetNameOfFocusedControl() == controlName)
            {
                state.Cancel(); GUI.FocusControl(null); Event.current.Use();
            }

            // ラベルのドラッグスクラブは、テキストフィールドより先に処理する
            // （先にMouseDownを消費し、ラベルクリックがテキスト編集モードへ入るのを防ぐ）。
            if (Omni.Logical.ScalarDragHandle.TryHandleDrag(fieldRect, EditorGUIUtility.labelWidth, value, out Omni.Logical.Scalar dragged))
            {
                WriteValue(limbsProperty, dragged);
                state.Synchronize(dragged); state.Cancel();
            }

            EditorGUI.BeginChangeCheck();
            GUI.SetNextControlName(controlName);
            string text = EditorGUI.DelayedTextField(fieldRect, label, state.Text, LeftAlignedTextField);
            if (EditorGUI.EndChangeCheck() && state.TryCommit(text, out Omni.Logical.Scalar parsed))
            {
                WriteValue(limbsProperty, parsed);
            }
            EditorGUI.showMixedValue = previousMixed;
            if (state.Error != null)
                EditorGUI.HelpBox(new Rect(position.x, fieldRect.yMax + 2, position.width, 40), state.Error, MessageType.Error);
            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUIUtility.singleLineHeight + (State(property).Error == null ? 0 : 42);
        }

        internal static Omni.Logical.Scalar ReadValue(SerializedProperty limbsProperty)
        {
            // 旧形式（Q95.32の2 limb）の保存値も同じ数値として読みます（ScalarFieldの読み込みと同じ規約）。
            int length = limbsProperty.arraySize == Omni.Logical.IntRaw.LegacyLimbCount
                ? Omni.Logical.IntRaw.LegacyLimbCount
                : Omni.Logical.Precision.LimbCount;
            var limbs = new ulong[length];
            int count = Mathf.Min(limbs.Length, limbsProperty.arraySize);
            for (int i = 0; i < count; i++)
            {
                limbs[i] = unchecked((ulong)limbsProperty.GetArrayElementAtIndex(i).longValue);
            }

            return new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromSerializedLimbs(limbs));
        }

        internal static void WriteValue(SerializedProperty limbsProperty, Omni.Logical.Scalar value)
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
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor", sourceAssembly: null, sourceClassName: "LogicalExpressionEditState")]

    /// <summary>式編集中の文字列とエラー。値が外部変更されたときはUndo等の結果を優先します。</summary>
    internal sealed class ExpressionEditState
    {
        internal string Text { get; private set; }
        internal string Error { get; private set; }
        internal Omni.Logical.Scalar Value { get; private set; }
        internal ExpressionEditState(Omni.Logical.Scalar value) { Value = value; Cancel(); }
        internal void Synchronize(Omni.Logical.Scalar value)
        { if (value != Value) { Value = value; Cancel(); } }
        internal void Cancel() { Text = Value.ToString(); Error = null; }
        internal bool TryCommit(string text, out Omni.Logical.Scalar value)
        {
            Text = text;
            if (!Omni.Logical.ScalarExpression.TryEvaluate(text, out value, out var error)) { Error = error; return false; }
            Value = value; Cancel(); return true;
        }
    }
}
