using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 撮影・テスト・計測などの観測の結果です。値は外部ランナーの終了コードと一致します。
    /// </summary>
    public enum OmniObservationOutcome
    {
        /// <summary>観測が有効で、検査が合格しました。</summary>
        Passed = 0,

        /// <summary>観測が有効で、検査が不合格でした。製品の不具合の証拠になり得ます。</summary>
        Failed = 1,

        /// <summary>観測そのものが無効でした。合格でも不合格でもない非成功です。</summary>
        Unavailable = 2,
    }

    /// <summary>
    /// 観測を無効（<see cref="OmniObservationOutcome.Unavailable"/>）にした理由です。
    /// JSON と応答のマーカー行には名前で書くため、既存の名前は変えずに末尾へ追加だけします。
    /// </summary>
    public enum OmniObservationReason
    {
        /// <summary>期待した集合の外の Scene が読み込まれていました。</summary>
        ExtraSceneLoaded,

        /// <summary>期待した Scene が読み込まれていませんでした。</summary>
        ExpectedSceneMissing,

        /// <summary>未保存の変更を持つ Scene が読み込まれていました。</summary>
        DirtySceneLoaded,

        /// <summary>Play Mode 中、または Play Mode へ切り替わる途中でした。</summary>
        PlayModeActive,

        /// <summary>スクリプトのコンパイル中でした。</summary>
        Compiling,

        /// <summary>AssetDatabase の更新中でした。</summary>
        AssetDatabaseUpdating,

        /// <summary>直近のスクリプトのコンパイルが失敗しており、古い assembly が動いていました。</summary>
        ScriptCompilationFailed,

        /// <summary>別のテスト実行が進行中でした。</summary>
        TestRunActive,

        /// <summary>外部要求の refresh が完了していませんでした。</summary>
        RefreshPending,

        /// <summary>同じ観測が既に実行中でした。</summary>
        ObservationAlreadyRunning,

        /// <summary>Editor が前面にありませんでした。</summary>
        EditorNotForeground,

        /// <summary>観測の途中で Editor が前面を失いました。</summary>
        ForegroundLostDuringObservation,

        /// <summary>Editor が前面にあるかを判定できませんでした。</summary>
        ForegroundUnknown,

        /// <summary>観測窓の間に、対象の描画回数が要求した数だけ進みませんでした。</summary>
        FramesDidNotAdvance,

        /// <summary>観測窓の間に、BRG の culling 世代と順番が進みませんでした。</summary>
        BrgSequenceDidNotAdvance,

        /// <summary>Omni Overlay が展開されたままで、画面の撮影に写り得ました。</summary>
        OccludedByOverlay,

        /// <summary>測定に使った画素の領域に、浮いた EditorWindow が重なっていました。</summary>
        OccludedByFloatingWindow,

        /// <summary>実行されたテストの総数が 0 でした。</summary>
        ZeroTests,

        /// <summary>テストは選ばれましたが、合格・不合格のどちらにもなったものがありませんでした。</summary>
        NoTestExecuted,

        /// <summary>要求したテスト名に一致し、実行されたテストがありませんでした。</summary>
        UnmatchedTestFilter,

        /// <summary>比較の対象の画素が 0（または下限未満）でした。</summary>
        ForegroundPixelsZero,

        /// <summary>画像に背景以外の画素がありませんでした。</summary>
        BackgroundOnly,

        /// <summary>既知の正解を持つ対照が期待どおりではありませんでした。</summary>
        ControlMismatch,

        /// <summary>観測に使う Scene View を得られませんでした。</summary>
        SceneViewUnavailable,

        /// <summary>観測が対象としない Scene でした。</summary>
        UnsupportedScene,

        /// <summary>Scene の描画 backend が観測の要求と違いました。</summary>
        BackendMismatch,

        /// <summary>観測の途中で assembly の再読み込み（Domain Reload）が始まり、観測を打ち切りました。</summary>
        AssemblyReloadInterrupted,

        /// <summary>入力を送った前後で、Unity が受けた入力イベントが 0 件（または期待した操作のイベントが 0 件）でした。入力が Unity に届いていません。</summary>
        InputNotDelivered,

        /// <summary>観測の間に、別の自動化の要求が受理されました。その要求が送る合成イベントを、届いた入力と区別できません。</summary>
        ConcurrentAutomationRequest,

        /// <summary>要求したテスト名を読めませんでした。要求の記録が無く、全件か名前付きかを区別できません。</summary>
        TestFilterStateUnknown,

        /// <summary>比較ケースの中に未実行または有効な測定結果のないケースがありました。</summary>
        IncompleteComparisonCases,
    }

    /// <summary>
    /// JsonUtility で保存できる観測の報告です。enum は読みやすさのため名前の文字列で持ちます。
    /// </summary>
    [Serializable]
    public sealed class OmniObservationReport
    {
        /// <summary>この報告の JSON 形式の版です。</summary>
        public const int CurrentSchemaVersion = 1;

        /// <summary>応答本文の 1 行目に置くマーカー行の接頭辞です。</summary>
        public const string MarkerPrefix = "omni-observation-outcome=";

        private const string ReasonsSeparator = "; reasons=";
        private const string NoReasons = "none";
        private static readonly Regex s_MarkerPattern = new Regex(
            "^omni-observation-outcome=(Passed|Failed|Unavailable); " +
            "reasons=(none|[A-Za-z]+(?:,[A-Za-z]+)*)\\r?$",
            RegexOptions.CultureInvariant);

        public int schemaVersion = CurrentSchemaVersion;
        public string observer = string.Empty;
        public string outcome = string.Empty;
        public string[] reasons = Array.Empty<string>();
        public string detail = string.Empty;
        public string capturedAtUtc = string.Empty;
        public OmniObservationEnvironment environment;

        /// <summary>
        /// <see cref="outcome"/> の文字列から復元した結果です。JSON から読み戻した後も同じ値になるよう、
        /// 保存はせずに毎回計算します。読めない値は成功側へ倒さず <see cref="OmniObservationOutcome.Failed"/> にします。
        /// </summary>
        public OmniObservationOutcome Outcome => ParseOutcome(outcome);

        /// <summary>外部ランナーの終了コード（0/1/2）です。</summary>
        public int ExitCode => (int)Outcome;

        /// <summary>合格したときだけ true です。</summary>
        public bool IsPassed => Outcome == OmniObservationOutcome.Passed;

        /// <summary>
        /// 報告を作ります。理由は重複を除いて enum の宣言順に並べるため、同じ入力からは同じ文字列になります。
        /// </summary>
        /// <param name="observer">観測した入口の名前です。</param>
        /// <param name="outcome">観測の結果です。</param>
        /// <param name="reasons">観測を無効にした理由です。Passed では空でなければなりません。</param>
        /// <param name="detail">人が読む補足です。</param>
        /// <exception cref="ArgumentException">Passed に理由がある、または Unavailable に理由が無い場合。</exception>
        public static OmniObservationReport Create(
            string observer,
            OmniObservationOutcome outcome,
            IReadOnlyList<OmniObservationReason> reasons,
            string detail)
        {
            OmniObservationReason[] ordered = NormalizeReasons(reasons);
            if (outcome == OmniObservationOutcome.Passed && ordered.Length > 0)
            {
                throw new ArgumentException(
                    "A passed observation cannot carry reasons.", nameof(reasons));
            }
            if (outcome == OmniObservationOutcome.Unavailable && ordered.Length == 0)
            {
                throw new ArgumentException(
                    "An unavailable observation needs at least one reason.", nameof(reasons));
            }
            if (!Enum.IsDefined(typeof(OmniObservationOutcome), outcome))
            {
                throw new ArgumentOutOfRangeException(nameof(outcome));
            }

            var names = new string[ordered.Length];
            for (int index = 0; index < ordered.Length; index++)
            {
                names[index] = ordered[index].ToString();
            }

            return new OmniObservationReport
            {
                observer = observer ?? string.Empty,
                outcome = outcome.ToString(),
                reasons = names,
                detail = detail ?? string.Empty,
                capturedAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            };
        }

        /// <summary>
        /// 保存された理由の名前を enum として返します。未知の名前は読み飛ばします。
        /// </summary>
        public OmniObservationReason[] GetReasons()
        {
            var parsed = new List<OmniObservationReason>();
            if (reasons != null)
            {
                foreach (string name in reasons)
                {
                    if (TryParseReason(name, out OmniObservationReason reason))
                    {
                        parsed.Add(reason);
                    }
                }
            }

            return NormalizeReasons(parsed);
        }

        /// <summary>JsonUtility で JSON にします。</summary>
        public string ToJson(bool prettyPrint = true)
        {
            return JsonUtility.ToJson(this, prettyPrint);
        }

        /// <summary>JSON から報告を読み戻します。形式が違う場合は false を返します。</summary>
        public static bool TryFromJson(string json, out OmniObservationReport report)
        {
            report = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                report = JsonUtility.FromJson<OmniObservationReport>(json);
            }
            catch (ArgumentException)
            {
                report = null;
            }

            if (report == null || report.schemaVersion != CurrentSchemaVersion ||
                !TryParseOutcomeName(report.outcome, out _))
            {
                report = null;
                return false;
            }

            report.reasons ??= Array.Empty<string>();
            report.observer ??= string.Empty;
            report.detail ??= string.Empty;
            report.capturedAtUtc ??= string.Empty;
            return true;
        }

        /// <summary>
        /// 応答本文の 1 行目に置くマーカー行です。例 "omni-observation-outcome=Unavailable; reasons=ZeroTests"。
        /// </summary>
        public string ToMarkerLine()
        {
            string reasonText = reasons != null && reasons.Length > 0
                ? string.Join(",", reasons)
                : NoReasons;
            return MarkerPrefix + Outcome + ReasonsSeparator + reasonText;
        }

        /// <summary>マーカー行を読みます。書式が違う行は false です。</summary>
        public static bool TryParseMarkerLine(
            string line, out OmniObservationOutcome outcome, out string[] reasons)
        {
            outcome = OmniObservationOutcome.Failed;
            reasons = Array.Empty<string>();
            if (line == null)
            {
                return false;
            }

            Match match = s_MarkerPattern.Match(line);
            if (!match.Success || !TryParseOutcomeName(match.Groups[1].Value, out outcome))
            {
                outcome = OmniObservationOutcome.Failed;
                return false;
            }

            string reasonText = match.Groups[2].Value;
            reasons = string.Equals(reasonText, NoReasons, StringComparison.Ordinal)
                ? Array.Empty<string>()
                : reasonText.Split(',');
            return true;
        }

        /// <summary>
        /// マーカー行、改行、本文の順に連結します。本文が既にマーカー行で始まる場合は、その行をこの報告の行で
        /// 置き換え、マーカー行を二重にしません。
        /// </summary>
        public string PrependMarker(string body)
        {
            string remaining = body ?? string.Empty;
            if (remaining.StartsWith(MarkerPrefix, StringComparison.Ordinal))
            {
                int lineBreak = remaining.IndexOf('\n');
                remaining = lineBreak >= 0 ? remaining.Substring(lineBreak + 1) : string.Empty;
            }

            var builder = new StringBuilder(ToMarkerLine());
            builder.Append('\n').Append(remaining);
            return builder.ToString();
        }

        internal static OmniObservationReason[] NormalizeReasons(
            IEnumerable<OmniObservationReason> reasons)
        {
            if (reasons == null)
            {
                return Array.Empty<OmniObservationReason>();
            }

            var unique = new SortedSet<OmniObservationReason>();
            foreach (OmniObservationReason reason in reasons)
            {
                if (!Enum.IsDefined(typeof(OmniObservationReason), reason))
                {
                    throw new ArgumentOutOfRangeException(nameof(reasons));
                }
                unique.Add(reason);
            }

            var ordered = new OmniObservationReason[unique.Count];
            unique.CopyTo(ordered);
            return ordered;
        }

        private static bool TryParseReason(string name, out OmniObservationReason reason)
        {
            reason = default;
            return !string.IsNullOrEmpty(name) &&
                   Enum.TryParse(name, false, out reason) &&
                   Enum.IsDefined(typeof(OmniObservationReason), reason) &&
                   string.Equals(reason.ToString(), name, StringComparison.Ordinal);
        }

        private static OmniObservationOutcome ParseOutcome(string name)
        {
            return TryParseOutcomeName(name, out OmniObservationOutcome parsed)
                ? parsed
                : OmniObservationOutcome.Failed;
        }

        private static bool TryParseOutcomeName(string name, out OmniObservationOutcome outcome)
        {
            switch (name)
            {
                case nameof(OmniObservationOutcome.Passed):
                    outcome = OmniObservationOutcome.Passed;
                    return true;
                case nameof(OmniObservationOutcome.Failed):
                    outcome = OmniObservationOutcome.Failed;
                    return true;
                case nameof(OmniObservationOutcome.Unavailable):
                    outcome = OmniObservationOutcome.Unavailable;
                    return true;
                default:
                    outcome = OmniObservationOutcome.Failed;
                    return false;
            }
        }
    }
}
