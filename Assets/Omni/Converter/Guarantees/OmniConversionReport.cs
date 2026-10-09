using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter.Guarantees
{
    /// <summary>
    /// 変換保証の判定を、Omni Manager の通知・Console・ビルドログの文面にします。
    /// 判定の写しを読むだけで、指紋の計算や生成はしません。
    /// </summary>
    /// <remarks>
    /// 同じ項目の判定が重なって渡されても1件として数えます（後の判定を使います）。
    /// 「保証済み」は Console へ出しません（決定2: 表示は警告と変換不能だけ）。
    /// 保証の意味（2026-10-09 のユーザー判断）: 変換が再現すること、つまり変換の入力が検証済みのものと同じなら同じ出力になること。
    /// 見た目の正しさの保証ではありません（<see cref="GuaranteeMeaningText"/>）。Shader Graph の視線の警告（変換器が直せない使い方）は
    /// 見た目についての別の軸なので、保証済みの Graph（URP 同梱の SpeedTree の Graph など）に出ても矛盾しません。
    /// </remarks>
    public static class OmniConversionReport
    {
        private const string ConsolePrefix = "[OmniConversion] ";
        private const string BuildLogPrefix = "[Omni][Build Preparation] ";
        private const string ReportedSignaturesKey = "Omni.ConversionReport.ReportedSignatures";
        private const int NoticeFileLimit = 2;
        private const int NoticeItemLimit = 3;
        private const int LineFileLimit = 3;
        private const int ConsoleItemLimit = 5;
        private const int ContractPrefixLength = 12;

        private static bool s_ConsoleReportScheduled;

        /// <summary>系統の表示名です（固有名なので訳しません）。</summary>
        public static string FamilyLabel(OmniConversionFamily family)
        {
            switch (family)
            {
                case OmniConversionFamily.UrpShaderLab: return "URP ShaderLab";
                case OmniConversionFamily.UrpShaderGraph: return "URP Shader Graph";
                case OmniConversionFamily.Vfx: return "VFX Graph";
                case OmniConversionFamily.Tmp: return "TextMesh Pro";
                default: return family.ToString();
            }
        }

        /// <summary>
        /// 変換保証の意味の1文です（通知の本文の末尾、通知の tooltip、Console の詳細に添えます）。
        /// 保証は「変換が再現すること」で、見た目の正しさの保証ではありません。
        /// </summary>
        public static string GuaranteeMeaningText()
        {
            return OmniL10n.Tr(
                "The conversion guarantee means that the same inputs as the verified ones reproduce the same output. " +
                "It is not a guarantee that the result looks correct.");
        }

        /// <summary>
        /// 判定の種類ごとの通知の本文です。該当する判定が無いとき、または「保証済み」のときは空文字です。
        /// 「検査のみ合格」の本文には、保証の意味（<see cref="GuaranteeMeaningText"/>）を添えます（保証が適用されないことを、
        /// 見た目の誤りが見つかったと読ませないため）。
        /// </summary>
        public static string NoticeText(OmniConversionVerdictKind kind, IReadOnlyList<OmniConversionVerdict> verdicts)
        {
            string text = NoticeBody(kind, verdicts);
            if (kind != OmniConversionVerdictKind.ValidatedOnly || string.IsNullOrEmpty(text)) return text;
            return text + "\n" + GuaranteeMeaningText();
        }

        private static string NoticeBody(OmniConversionVerdictKind kind, IReadOnlyList<OmniConversionVerdict> verdicts)
        {
            if (kind == OmniConversionVerdictKind.Guaranteed) return string.Empty;
            List<OmniConversionVerdict> matching = Unique(verdicts, kind);
            if (kind == OmniConversionVerdictKind.ValidatedOnly) matching = WithoutExcludedOnly(matching);
            if (matching.Count == 0) return string.Empty;

            if (kind == OmniConversionVerdictKind.Unconvertible)
            {
                var names = new List<string>(matching.Count);
                foreach (OmniConversionVerdict verdict in matching) names.Add(ShortName(verdict.item));
                var text = new StringBuilder(OmniL10n.Tr(
                    "{0} item(s) cannot be converted to logarithmic rendering: {1}. " +
                    "See [OmniShaderGen] in the Console for the anchor that failed.",
                    matching.Count, JoinLimited(names, NoticeItemLimit)));
                foreach (string version in RetiredTmpVersions(matching))
                {
                    text.Append('\n').Append(OmniL10n.Tr(
                        "This TextMesh Pro copy comes from ugui {0}, whose rule is retired. " +
                        "Re-import TMP Essential Resources.",
                        version));
                }

                return text.ToString();
            }

            string verified = VerifiedOf(matching, null);
            if (string.IsNullOrEmpty(verified))
            {
                // 照合できる検証済みの行が無い（同梱の表が空、系統の行がまだ無い、表を読めないなど）ときは、「検証済みの - と
                // 入力が違う」と読める文にしません。違うファイルの一覧も、比べた検証済みのファイルが無いので出しません。
                return OmniL10n.Tr(
                    "Validated only: {0}. The conversion guarantee table has no verified record to compare with this Unity ({1}). " +
                    "Rendering is available.",
                    FamilyCounts(matching), UnityOf(matching));
            }

            // 検証した Unity と今の Unity が同じ版なら、「この Unity は検証済みの同じ版と入力が違う」と同じ版を2回並べず、
            // ファイルの中身が違うことを言います（例: プロジェクトに埋め込んだ universal-config）。
            if (string.Equals(verified, UnityOf(matching), StringComparison.Ordinal))
            {
                if (DifferingFiles(matching).Count > 0)
                {
                    return OmniL10n.Tr(
                        "Validated only: {0}. Some files differ from the verified record of this Unity ({1}), so the guarantee does not apply. " +
                        "Rendering is available. Differing files: {2}",
                        FamilyCounts(matching), verified,
                        DifferingFilesSummary(matching, NoticeFileLimit, true, "-"));
                }

                // ファイルの差が無いのに同じ版なら、理由は変換の契約・出力の指紋・VFX の出力の種類などで、「ファイルが違う」とは言えない。
                return OmniL10n.Tr(
                    "Validated only: {0}. The conversion contract or output for this Unity ({1}) differs from the verified record, " +
                    "so the guarantee does not apply. Rendering is available.",
                    FamilyCounts(matching), verified);
            }

            return OmniL10n.Tr(
                "Validated only: {0}. This Unity ({1}) differs in inputs from the verified {2}. " +
                "Rendering is available. Differing files: {3}",
                FamilyCounts(matching), UnityOf(matching), verified,
                DifferingFilesSummary(matching, NoticeFileLimit, true, "-"));
        }

        /// <summary>
        /// 除外（採点器が無い、Unity 側の既知の問題など）だけが理由の「検査のみ合格」かを返します。
        /// 利用者が直せないので、Manager の警告と Console の警告には数えません（ビルドログには別に数えて出します）。
        /// </summary>
        internal static bool IsExcludedOnly(OmniConversionVerdict verdict)
        {
            if (verdict == null || verdict.kind != OmniConversionVerdictKind.ValidatedOnly) return false;
            if (verdict.reasons == null || verdict.reasons.Count == 0) return false;
            foreach (OmniVerdictReason reason in verdict.reasons)
            {
                if (reason != OmniVerdictReason.Excluded) return false;
            }

            return true;
        }

        /// <summary>除外だけが理由の判定（<see cref="IsExcludedOnly"/>）を除いた一覧です。</summary>
        internal static List<OmniConversionVerdict> WithoutExcludedOnly(IEnumerable<OmniConversionVerdict> verdicts)
        {
            var kept = new List<OmniConversionVerdict>();
            foreach (OmniConversionVerdict verdict in verdicts)
            {
                if (!IsExcludedOnly(verdict)) kept.Add(verdict);
            }

            return kept;
        }

        /// <summary>変換保証表を読めないときの通知の本文です。</summary>
        public static string TableUnavailableText(string error)
        {
            return OmniL10n.Tr(
                "The Omni conversion guarantee table cannot be read ({0}). " +
                "Nothing is treated as guaranteed. Reinstall Omni.",
                string.IsNullOrEmpty(error) ? "-" : error);
        }

        /// <summary>
        /// 1項目1行の詳細です。<paramref name="maxLines"/> を超えるときは、最後の行を残りの件数にします。
        /// 0 以下なら全てを出します。
        /// </summary>
        public static string Details(IReadOnlyList<OmniConversionVerdict> verdicts, int maxLines)
        {
            List<OmniConversionVerdict> unique = Unique(verdicts, null);
            int shown = maxLines > 0 && unique.Count > maxLines ? maxLines - 1 : unique.Count;
            var builder = new StringBuilder();
            for (int index = 0; index < shown; index++)
            {
                if (builder.Length > 0) builder.Append('\n');
                AppendDetailLine(builder, unique[index]);
            }

            if (shown < unique.Count)
            {
                if (builder.Length > 0) builder.Append('\n');
                builder.Append("… (+").Append(unique.Count - shown).Append(')');
            }

            return builder.ToString();
        }

        /// <summary>
        /// 系統ごとの規約、約束の版の先頭12桁、検証した Unity、Run ID、パッケージの版です（通知の tooltip）。
        /// </summary>
        public static string TooltipText(IReadOnlyList<OmniConversionVerdict> verdicts)
        {
            List<OmniConversionVerdict> unique = Unique(verdicts, null);
            var builder = new StringBuilder();
            foreach (OmniConversionFamily family in Families(unique))
            {
                List<OmniConversionVerdict> members = OfFamily(unique, family);
                var contracts = new List<string>();
                foreach (OmniConversionVerdict verdict in members)
                {
                    if (string.IsNullOrEmpty(verdict.contract)) continue;
                    contracts.Add(verdict.contract.Length > ContractPrefixLength
                        ? verdict.contract.Substring(0, ContractPrefixLength)
                        : verdict.contract);
                }

                if (builder.Length > 0) builder.Append('\n');
                builder.Append(FamilyLabel(family))
                    .Append(": rule=").Append(JoinDistinct(Collect(members, v => v.ruleId), "-"))
                    .Append(" contract=").Append(JoinDistinct(contracts, "-"))
                    .Append(" unity=").Append(UnityOf(members))
                    .Append(" verified=").Append(VerifiedOf(members, "-"))
                    .Append(" run=").Append(JoinDistinct(Collect(members, v => v.runId), "-"))
                    .Append(" packages=").Append(JoinDistinct(CollectMany(members, v => v.packageVersions), "-"));
            }

            return builder.ToString();
        }

        /// <summary>
        /// ビルドログの1行です（ほかの <c>[Omni][Build Preparation]</c> の行と同じく、英語の原文を Omni の表示言語へ訳します）。
        /// <paramref name="family"/> の判定だけを数えます。
        /// </summary>
        public static string BuildLogLine(OmniConversionFamily family, IReadOnlyList<OmniConversionVerdict> verdicts)
        {
            List<OmniConversionVerdict> members = OfFamily(Unique(verdicts, null), family);
            int guaranteed = 0;
            int validatedOnly = 0;
            int excluded = 0;
            var unconvertible = new List<string>();
            foreach (OmniConversionVerdict verdict in members)
            {
                switch (verdict.kind)
                {
                    case OmniConversionVerdictKind.Guaranteed: guaranteed++; break;
                    case OmniConversionVerdictKind.ValidatedOnly:
                        if (IsExcludedOnly(verdict)) excluded++;
                        else validatedOnly++;
                        break;
                    default: unconvertible.Add(verdict.item); break;
                }
            }

            var line = new StringBuilder(OmniL10n.Tr(
                "{0}Conversion guarantee {1}: guaranteed {2} / validated only {3} / unconvertible {4} " +
                "({5}, verified {6}). Differing files: {7}",
                BuildLogPrefix, family, guaranteed, validatedOnly, unconvertible.Count,
                JoinDistinct(Collect(members, v => v.ruleId), OmniL10n.Tr("no rule")),
                VerifiedOf(members, OmniL10n.Tr("not verified")),
                DifferingFilesSummary(members, LineFileLimit, false, OmniL10n.Tr("none"))));
            if (unconvertible.Count > 0)
            {
                line.Append(OmniL10n.Tr(". Unconvertible: {0}", JoinLimited(unconvertible, LineFileLimit)));
            }

            if (excluded > 0)
            {
                line.Append(OmniL10n.Tr(". Excluded from automatic verification: {0}", excluded));
            }

            return line.ToString();
        }

        /// <summary>Manager の「Console に詳細」の操作です。全項目と保証の意味を1回の Log にまとめます。</summary>
        public static void LogDetailsToConsole(IReadOnlyList<OmniConversionVerdict> verdicts)
        {
            Debug.Log(ConsolePrefix + "details\n" + Details(verdicts, 0) + "\n" + TooltipText(verdicts) + "\n" +
                GuaranteeMeaningText());
        }

        /// <summary>
        /// 系統と判定の組ごとに、Console へ1行ずつ出します。同じ署名（系統・判定・規約・違うファイル、
        /// 変換不能では項目も）はセッションで1回だけです。出した行の数を返します。
        /// </summary>
        internal static int ReportToConsole(IReadOnlyList<OmniConversionVerdict> verdicts)
        {
            List<OmniConversionVerdict> unique = Unique(verdicts, null);
            HashSet<string> reported = ReadReportedSignatures();
            int logged = 0;
            foreach (OmniConversionFamily family in Families(unique))
            {
                List<OmniConversionVerdict> members = OfFamily(unique, family);
                foreach (OmniConversionVerdictKind kind in new[]
                         {
                             OmniConversionVerdictKind.Unconvertible, OmniConversionVerdictKind.ValidatedOnly,
                         })
                {
                    List<OmniConversionVerdict> group = Unique(members, kind);
                    if (kind == OmniConversionVerdictKind.ValidatedOnly) group = WithoutExcludedOnly(group);
                    if (group.Count == 0) continue;
                    if (!reported.Add(Signature(family, kind, group))) continue;

                    string line = ConsoleLine(family, kind, group);
                    if (kind == OmniConversionVerdictKind.Unconvertible) Debug.LogError(line);
                    else Debug.LogWarning(line);
                    logged++;
                }
            }

            if (logged > 0) WriteReportedSignatures(reported);
            return logged;
        }

        /// <summary>Console に出した署名の保存値です（テストが退避して戻すために使います）。</summary>
        internal static string ReportedSignaturesForTests
        {
            get => SessionState.GetString(ReportedSignaturesKey, string.Empty);
            set => SessionState.SetString(ReportedSignaturesKey, value ?? string.Empty);
        }

        // 判定は切替の準備などでまとめて記録されるので、記録のたびではなく次の Editor 更新で1回にまとめます。
        // 起動時には購読するだけで、判定の計算はしません。
        [InitializeOnLoadMethod]
        private static void SubscribeConsoleReport()
        {
            OmniConversionGuarantee.Changed -= ScheduleConsoleReport;
            OmniConversionGuarantee.Changed += ScheduleConsoleReport;
        }

        private static void ScheduleConsoleReport()
        {
            if (s_ConsoleReportScheduled) return;
            s_ConsoleReportScheduled = true;
            EditorApplication.delayCall += FlushConsoleReport;
        }

        private static void FlushConsoleReport()
        {
            s_ConsoleReportScheduled = false;
            ReportToConsole(OmniConversionGuarantee.Snapshot);
        }

        private static string ConsoleLine(
            OmniConversionFamily family, OmniConversionVerdictKind kind, List<OmniConversionVerdict> group)
        {
            var line = new StringBuilder(ConsolePrefix)
                .Append(kind)
                .Append(" family=").Append(family)
                .Append(" rule=").Append(JoinDistinct(Collect(group, v => v.ruleId), "-"))
                .Append(" items=").Append(group.Count)
                .Append(" unity=").Append(UnityOf(group))
                .Append(" verified=").Append(VerifiedOf(group, "-"));
            if (kind == OmniConversionVerdictKind.Unconvertible)
            {
                var reasons = new List<string>();
                var items = new List<string>();
                string detail = null;
                foreach (OmniConversionVerdict verdict in group)
                {
                    items.Add(verdict.item);
                    if (verdict.reasons != null)
                    {
                        foreach (OmniVerdictReason reason in verdict.reasons) reasons.Add(reason.ToString());
                    }

                    if (detail == null && !string.IsNullOrEmpty(verdict.detail)) detail = verdict.detail;
                }

                line.Append(" reasons=").Append(JoinDistinct(reasons, "-"))
                    .Append(" sources=").Append(JoinLimited(items, ConsoleItemLimit));
                if (detail != null) line.Append(" detail=").Append(detail);
                return line.ToString();
            }

            List<string> files = DifferingFiles(group);
            line.Append(" changed=").Append(files.Count == 0 ? "-" : StripChanged(files[0]))
                .Append(" (+").Append(files.Count == 0 ? 0 : files.Count - 1).Append(')');
            return line.ToString();
        }

        private static string Signature(
            OmniConversionFamily family, OmniConversionVerdictKind kind, List<OmniConversionVerdict> group)
        {
            var signature = new StringBuilder()
                .Append(family).Append('|').Append(kind).Append('|')
                .Append(JoinDistinct(Collect(group, v => v.ruleId), "-")).Append('|')
                .Append(string.Join(",", DifferingFiles(group)));
            if (kind == OmniConversionVerdictKind.Unconvertible)
            {
                signature.Append('|').Append(JoinDistinct(Collect(group, v => v.item), "-"));
            }

            // 署名は改行区切りで保存するため、本文の改行は畳みます。
            return signature.ToString().Replace('\n', ' ').Replace('\r', ' ');
        }

        private static HashSet<string> ReadReportedSignatures()
        {
            var signatures = new HashSet<string>(StringComparer.Ordinal);
            foreach (string signature in ReportedSignaturesForTests.Split('\n'))
            {
                if (signature.Length > 0) signatures.Add(signature);
            }

            return signatures;
        }

        private static void WriteReportedSignatures(HashSet<string> signatures)
        {
            var sorted = new List<string>(signatures);
            sorted.Sort(StringComparer.Ordinal);
            ReportedSignaturesForTests = string.Join("\n", sorted);
        }

        private static void AppendDetailLine(StringBuilder builder, OmniConversionVerdict verdict)
        {
            builder.Append(FamilyLabel(verdict.family)).Append(": ").Append(verdict.item)
                .Append(" — ").Append(verdict.kind);
            if (verdict.reasons != null && verdict.reasons.Count > 0)
            {
                var reasons = new List<string>(verdict.reasons.Count);
                foreach (OmniVerdictReason reason in verdict.reasons) reasons.Add(reason.ToString());
                builder.Append(" [").Append(string.Join(", ", reasons)).Append(']');
            }

            if (!string.IsNullOrEmpty(verdict.ruleId)) builder.Append(' ').Append(verdict.ruleId);
            if (verdict.differingFiles != null && verdict.differingFiles.Count > 0)
            {
                builder.Append(" files=").Append(JoinLimited(verdict.differingFiles, LineFileLimit));
            }

            if (!string.IsNullOrEmpty(verdict.detail))
            {
                builder.Append(" — ").Append(verdict.detail.Replace('\n', ' ').Replace('\r', ' '));
            }
        }

        // 同じ項目は1件にします。並びは系統、項目の Ordinal 順で、呼ぶたびに同じ文面になるようにします。
        private static List<OmniConversionVerdict> Unique(
            IReadOnlyList<OmniConversionVerdict> verdicts, OmniConversionVerdictKind? kind)
        {
            var byItem = new Dictionary<string, OmniConversionVerdict>(StringComparer.Ordinal);
            if (verdicts != null)
            {
                foreach (OmniConversionVerdict verdict in verdicts)
                {
                    if (verdict == null) continue;
                    byItem[((int)verdict.family).ToString(CultureInfo.InvariantCulture) + "|" + verdict.item] = verdict;
                }
            }

            var unique = new List<OmniConversionVerdict>(byItem.Count);
            foreach (OmniConversionVerdict verdict in byItem.Values)
            {
                if (kind == null || verdict.kind == kind.Value) unique.Add(verdict);
            }

            unique.Sort((left, right) =>
            {
                int byFamily = left.family.CompareTo(right.family);
                return byFamily != 0 ? byFamily : string.CompareOrdinal(left.item, right.item);
            });
            return unique;
        }

        private static List<OmniConversionFamily> Families(List<OmniConversionVerdict> verdicts)
        {
            var families = new List<OmniConversionFamily>();
            foreach (OmniConversionVerdict verdict in verdicts)
            {
                if (!families.Contains(verdict.family)) families.Add(verdict.family);
            }

            return families;
        }

        private static List<OmniConversionVerdict> OfFamily(List<OmniConversionVerdict> verdicts, OmniConversionFamily family)
        {
            return verdicts.FindAll(verdict => verdict.family == family);
        }

        private static string FamilyCounts(List<OmniConversionVerdict> verdicts)
        {
            var parts = new List<string>();
            foreach (OmniConversionFamily family in Families(verdicts))
            {
                parts.Add(FamilyLabel(family) + " " + OfFamily(verdicts, family).Count.ToString(CultureInfo.InvariantCulture));
            }

            return string.Join(", ", parts);
        }

        private static string UnityOf(List<OmniConversionVerdict> verdicts)
        {
            foreach (OmniConversionVerdict verdict in verdicts)
            {
                if (!string.IsNullOrEmpty(verdict.unityVersion)) return verdict.unityVersion;
            }

            return Application.unityVersion;
        }

        private static string VerifiedOf(List<OmniConversionVerdict> verdicts, string none)
        {
            return JoinDistinct(Collect(verdicts, verdict => verdict.verifiedUnity), none);
        }

        private static List<string> DifferingFiles(List<OmniConversionVerdict> verdicts)
        {
            List<string> files = CollectMany(verdicts, verdict => verdict.differingFiles);
            var unique = new List<string>(new HashSet<string>(files, StringComparer.Ordinal));
            unique.Sort(StringComparer.Ordinal);
            return unique;
        }

        private static string DifferingFilesSummary(List<OmniConversionVerdict> verdicts, int limit, bool shortNames, string none)
        {
            List<string> files = DifferingFiles(verdicts);
            if (files.Count == 0) return none;
            if (shortNames)
            {
                for (int index = 0; index < files.Count; index++) files[index] = ShortName(StripChanged(files[index]));
            }

            return JoinLimited(files, limit);
        }

        private static IEnumerable<string> RetiredTmpVersions(List<OmniConversionVerdict> verdicts)
        {
            var versions = new List<string>();
            foreach (OmniConversionVerdict verdict in verdicts)
            {
                if (verdict.family != OmniConversionFamily.Tmp || verdict.match != OmniRuleMatch.RetiredOnly) continue;
                string version = !string.IsNullOrEmpty(verdict.ruleId) &&
                                 OmniConversionRuleRegistry.TryGet(verdict.ruleId, out OmniConversionRule rule)
                    ? rule.MinVersion
                    : verdict.ruleId;
                if (string.IsNullOrEmpty(version)) version = "-";
                if (!versions.Contains(version)) versions.Add(version);
            }

            return versions;
        }

        // "changed:" は違う hash の印なので、表示では外します。"new:"（表に無い鍵）はそのまま残します。
        private static string StripChanged(string entry)
        {
            const string changed = "changed:";
            return entry != null && entry.StartsWith(changed, StringComparison.Ordinal)
                ? entry.Substring(changed.Length)
                : entry;
        }

        private static string ShortName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "-";
            int slash = path.LastIndexOf('/');
            return slash >= 0 && slash < path.Length - 1 ? path.Substring(slash + 1) : path;
        }

        private static List<string> Collect(List<OmniConversionVerdict> verdicts, Func<OmniConversionVerdict, string> select)
        {
            var values = new List<string>(verdicts.Count);
            foreach (OmniConversionVerdict verdict in verdicts) values.Add(select(verdict));
            return values;
        }

        private static List<string> CollectMany(
            List<OmniConversionVerdict> verdicts, Func<OmniConversionVerdict, List<string>> select)
        {
            var values = new List<string>();
            foreach (OmniConversionVerdict verdict in verdicts)
            {
                List<string> selected = select(verdict);
                if (selected != null) values.AddRange(selected);
            }

            return values;
        }

        private static string JoinDistinct(List<string> values, string none)
        {
            var distinct = new List<string>();
            foreach (string value in values)
            {
                if (!string.IsNullOrEmpty(value) && !distinct.Contains(value)) distinct.Add(value);
            }

            distinct.Sort(StringComparer.Ordinal);
            return distinct.Count == 0 ? none : string.Join(",", distinct);
        }

        private static string JoinLimited(IReadOnlyList<string> values, int limit)
        {
            if (values.Count <= limit) return string.Join(", ", values);
            var shown = new List<string>(limit);
            for (int index = 0; index < limit; index++) shown.Add(values[index]);
            return string.Join(", ", shown) + " (+" + (values.Count - limit).ToString(CultureInfo.InvariantCulture) + ")";
        }
    }
}
