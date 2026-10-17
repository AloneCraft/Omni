using System;
using System.Collections.Generic;

namespace Omni.Editor.Manager
{
    internal enum OmniNoticeSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2,
    }

    /// <summary>
    /// Omni Managerの通知パネルに出す1項目です。通知は縦の通常フローへ積まず、固定寸法のパネルに集めます。
    /// 条件付きの警告が出入りしても、タブ本体の位置が動かないようにするためです。
    /// </summary>
    internal sealed class OmniManagerNotice
    {
        internal OmniManagerNotice(
            OmniNoticeSeverity severity,
            string text,
            string tooltip = null,
            string actionLabel = null,
            Action action = null,
            string details = null)
        {
            Severity = severity;
            Text = text ?? string.Empty;
            Tooltip = tooltip;
            ActionLabel = actionLabel;
            Action = action;
            Details = details;
        }

        internal OmniNoticeSeverity Severity { get; }
        internal string Text { get; }
        internal string Tooltip { get; }
        internal string ActionLabel { get; }
        internal Action Action { get; }

        /// <summary>折りたたみで見せる長い詳細です。null なら折りたたみを出しません。</summary>
        internal string Details { get; }
    }

    /// <summary>
    /// 通知パネルの並びと寸法の計算です。Unity APIを持たない純関数にして、EditModeテストで固定します。
    /// </summary>
    internal static class OmniManagerNoticeLayout
    {
        /// <summary>重大度の高い順に並べます。同じ重大度の中では追加順を保ちます。</summary>
        internal static void SortBySeverity(List<OmniManagerNotice> notices)
        {
            for (int index = 1; index < notices.Count; index++)
            {
                OmniManagerNotice current = notices[index];
                int target = index - 1;
                while (target >= 0 && notices[target].Severity < current.Severity)
                {
                    notices[target + 1] = notices[target];
                    target--;
                }

                notices[target + 1] = current;
            }
        }

        /// <summary>
        /// 通知パネルをヘッダの右に置けるかを返します。左のヘッダが必要とする幅を先に確保し、
        /// 残りがパネルの最小幅に満たなければ、ヘッダの下に置きます。
        /// </summary>
        internal static bool PlacesBeside(
            float windowWidth, float headerRequiredWidth, float minPanelWidth, float gutter)
        {
            return windowWidth - headerRequiredWidth - gutter >= minPanelWidth;
        }

        /// <summary>右に置くときのパネル幅です。残りの幅を使い、広すぎるときは上限で止めます。</summary>
        internal static float PanelWidth(
            float windowWidth, float headerRequiredWidth, float minPanelWidth,
            float maxPanelWidth, float gutter)
        {
            float available = windowWidth - headerRequiredWidth - gutter;
            if (available < minPanelWidth)
            {
                return minPanelWidth;
            }

            return available > maxPanelWidth ? maxPanelWidth : available;
        }

        /// <summary>
        /// 通知を全件まとめて、貼り付けられる本文にします。並びは表示と同じ（重大度順）です。
        /// 形式は <c>[Severity] 本文</c>、詳細は次の行に2つ字下げで続けます。Tooltip と ActionLabel は含めません。
        /// </summary>
        internal static string CopyAllText(IReadOnlyList<OmniManagerNotice> notices)
        {
            if (notices == null || notices.Count == 0)
            {
                return string.Empty;
            }

            var builder = new System.Text.StringBuilder();
            for (int index = 0; index < notices.Count; index++)
            {
                OmniManagerNotice notice = notices[index];
                if (index > 0)
                {
                    builder.AppendLine();
                }

                builder.Append('[').Append(notice.Severity).Append("] ").Append(notice.Text);
                if (!string.IsNullOrEmpty(notice.Details))
                {
                    foreach (string line in notice.Details.Replace("\r\n", "\n").Split('\n'))
                    {
                        builder.AppendLine().Append("  ").Append(line);
                    }
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// 行数から枠の外寸の高さを返します。行数は固定なので、通知の有無に依らず同じ値になります。
        /// </summary>
        internal static float BoxHeight(int rows, float rowHeight, float spacing, float verticalPadding)
        {
            return rows * (rowHeight + spacing) + verticalPadding;
        }
    }
}
