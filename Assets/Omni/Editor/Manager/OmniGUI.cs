using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 相互排他な選択肢をラジオボタンの見た目で描画する小さなヘルパーです。
    /// <para>
    /// <c>GUILayout.Toolbar</c> の代替として使います。Materials/Shaders タブの
    /// スコープ切替（シーン使用中／Assets全体）やワープの有効/一時停止など、
    /// 択一設定の見た目を <see cref="OmniManagerWindow"/> の
    /// 「Unityレンダリング／Radialレンダリング」と統一するためのものです。
    /// </para>
    /// </summary>
    internal static class OmniGUI
    {
        internal readonly struct Option
        {
            internal readonly string Label;
            internal readonly float Width;

            internal Option(string label, float width)
            {
                Label = label;
                Width = width;
            }

            public static implicit operator Option((string label, float width) t) =>
                new Option(t.label, t.width);
        }

        /// <summary>
        /// ラジオボタンの列を描画し、選択されているインデックスを返します。
        /// 呼び出し側は戻り値が引数と変わったかどうかで「選択が変わったか」を判定してください。
        /// </summary>
        internal static int RadioGroup(int selected, params Option[] options)
        {
            int result = selected;
            for (int i = 0; i < options.Length; i++)
            {
                bool isOn = GUILayout.Toggle(
                    selected == i, options[i].Label, EditorStyles.radioButton,
                    GUILayout.Width(options[i].Width));
                if (isOn && selected != i) result = i;
            }
            return result;
        }
    }
}
