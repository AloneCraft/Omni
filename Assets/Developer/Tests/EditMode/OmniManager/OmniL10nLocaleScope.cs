using System;
using Omni.Localization;
using UnityEditor;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// テストの間だけ Omni の表示言語を固定し、終わったら利用者の設定（自動を含む）へ戻します。
    /// 訳した文そのものを確かめるテストは、Editor の言語に依らず同じ結果になるよう、これで言語を決めます。
    /// </summary>
    /// <remarks>
    /// <see cref="OmniL10n.CurrentLocale"/> は解決後の言語なので、それで戻すと「自動」だった設定が明示の言語に変わります。
    /// 戻す値は <see cref="OmniL10n"/> と同じ EditorPrefs のキーから読みます。
    /// </remarks>
    internal sealed class OmniL10nLocaleScope : IDisposable
    {
        /// <summary><see cref="OmniL10n"/> が表示言語の上書きを保存するキーです（同じ値でなければなりません）。</summary>
        internal const string EditorPrefsLocaleKey = "Omni.L10n.Locale";

        private readonly string m_Previous;
        private bool m_Disposed;

        internal OmniL10nLocaleScope(string locale)
        {
            m_Previous = EditorPrefs.GetString(EditorPrefsLocaleKey, string.Empty);
            OmniL10n.SetLocale(locale);
        }

        public void Dispose()
        {
            if (m_Disposed)
            {
                return;
            }

            m_Disposed = true;
            OmniL10n.SetLocale(m_Previous);
        }
    }
}
