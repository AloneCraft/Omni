using System.Collections.Generic;
using Omni.Converter.Guarantees;
using Omni.Localization;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 変換保証の判定を、Omni Manager の通知パネルの項目にします。
    /// </summary>
    /// <remarks>
    /// 通知は描画のたびに組み立て直すので、ここでは判定の写しと読み込み済みの表の状態だけを読みます。
    /// 指紋の計算、生成、Scene の走査はしません（判定は生成の門の中でだけ作ります）。
    /// 保証は「変換が再現すること（入力が検証済みと同じなら同じ出力）」で、見た目の正しさの保証ではありません。
    /// 通知の tooltip の先頭に、その意味（<see cref="OmniConversionReport.GuaranteeMeaningText"/>）を出します。
    /// </remarks>
    internal static class OmniConversionGuaranteeNotices
    {
        /// <summary>通知の折りたたみに出す最大の行数です。</summary>
        internal const int DetailLines = 10;

        /// <summary>現在の判定と表の状態から通知を足します。</summary>
        internal static void Collect(List<OmniManagerNotice> notices)
        {
            Collect(notices, OmniConversionGuarantee.Snapshot, OmniConversionGuarantee.LoadedTable);
        }

        /// <summary>
        /// 表が壊れていれば Error、「変換不能」があれば Error、「検査のみ合格」があれば Warning を、それぞれ1件だけ足します。
        /// <paramref name="table"/> が null（まだ評価していない）なら表の通知は出しません。
        /// </summary>
        internal static void Collect(
            List<OmniManagerNotice> notices,
            IReadOnlyList<OmniConversionVerdict> verdicts,
            OmniConversionGuaranteeTable table)
        {
            if (table != null && !table.IsValid)
            {
                notices.Add(new OmniManagerNotice(
                    OmniNoticeSeverity.Error,
                    OmniConversionReport.TableUnavailableText(table.Error)));
            }

            AddKind(notices, verdicts, OmniConversionVerdictKind.Unconvertible, OmniNoticeSeverity.Error);
            AddKind(notices, verdicts, OmniConversionVerdictKind.ValidatedOnly, OmniNoticeSeverity.Warning);
        }

        private static void AddKind(
            List<OmniManagerNotice> notices,
            IReadOnlyList<OmniConversionVerdict> verdicts,
            OmniConversionVerdictKind kind,
            OmniNoticeSeverity severity)
        {
            if (verdicts == null) return;
            var matching = new List<OmniConversionVerdict>();
            foreach (OmniConversionVerdict verdict in verdicts)
            {
                if (verdict != null && verdict.kind == kind) matching.Add(verdict);
            }

            // 除外（採点器が無い、Unity 側の既知の問題）だけの判定は、利用者が直せないので警告にしない。
            if (kind == OmniConversionVerdictKind.ValidatedOnly) matching = OmniConversionReport.WithoutExcludedOnly(matching);
            if (matching.Count == 0) return;
            notices.Add(new OmniManagerNotice(
                severity,
                OmniConversionReport.NoticeText(kind, matching),
                tooltip: kind == OmniConversionVerdictKind.Unconvertible
                    ? OmniConversionReport.TooltipText(matching)
                    : OmniConversionReport.GuaranteeMeaningText() + "\n" + OmniConversionReport.TooltipText(matching),
                actionLabel: OmniL10n.Tr("Details in Console"),
                action: () => OmniConversionReport.LogDetailsToConsole(matching),
                details: OmniConversionReport.Details(matching, DetailLines)));
        }
    }
}
