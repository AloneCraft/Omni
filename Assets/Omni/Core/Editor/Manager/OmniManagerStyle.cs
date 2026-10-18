using System;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni Manager の文字の大きさの一元管理です。Editor 標準の文字は小さいので、Manager の描画の間だけ
    /// 標準のスタイルの文字を <see cref="FontStepUp"/> pt 大きくし、描き終えたら元へ戻します（ほかの窓には影響しません）。
    /// 行の高さの余白は IMGUI のレイアウトの既定（<see cref="EditorGUIUtility.standardVerticalSpacing"/>）で、Manager 側では増やしません。
    /// </summary>
    internal static class OmniManagerStyle
    {
        /// <summary>標準より大きくする量（pt）。2 段階。</summary>
        internal const int FontStepUp = 2;

        /// <summary>設定が 0（既定）のスタイルの基準サイズです。</summary>
        private const int DefaultFontSize = 12;

        /// <summary>Manager の描画の間だけ、標準のスタイルの文字を大きくします。<c>using</c> で囲みます。</summary>
        internal static IDisposable Scope() => new FontScope();

        private sealed class FontScope : IDisposable
        {
            private readonly GUIStyle[] m_Styles;
            private readonly int[] m_Original;

            internal FontScope()
            {
                m_Styles = new[]
                {
                    EditorStyles.label, EditorStyles.boldLabel, EditorStyles.miniLabel, EditorStyles.wordWrappedLabel,
                    EditorStyles.wordWrappedMiniLabel, EditorStyles.linkLabel, EditorStyles.helpBox, EditorStyles.toolbarButton,
                    EditorStyles.toolbarSearchField, EditorStyles.radioButton, EditorStyles.toggle, EditorStyles.popup,
                    EditorStyles.textField, EditorStyles.miniButton, EditorStyles.foldout, EditorStyles.numberField,
                    EditorStyles.centeredGreyMiniLabel,
                };
                m_Original = new int[m_Styles.Length];
                for (int i = 0; i < m_Styles.Length; i++)
                {
                    GUIStyle style = m_Styles[i];
                    m_Original[i] = style.fontSize;
                    style.fontSize = (style.fontSize > 0 ? style.fontSize : DefaultFontSize) + FontStepUp;
                }
            }

            public void Dispose()
            {
                for (int i = 0; i < m_Styles.Length; i++)
                {
                    m_Styles[i].fontSize = m_Original[i];
                }
            }
        }
    }
}
