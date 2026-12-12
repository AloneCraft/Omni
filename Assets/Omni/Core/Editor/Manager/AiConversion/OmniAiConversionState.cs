using System;
using Omni.Localization;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>自作 Shader 1 本の「AI 変換依頼」の状態です。Shaders タブのアイコンと詳細欄の見出しになります。</summary>
    public enum OmniAiConversionStatus
    {
        /// <summary>判定結果も依頼も無い（まだ判定していない、または判定が今の内容に対するものではない）。</summary>
        None,

        /// <summary>変換不能。依頼が無く、機械判定が失敗している。</summary>
        Unconvertible,

        /// <summary>AI 依頼中。依頼の後に元がまだ変わっておらず、AI の結果（対応不可）も来ていない。</summary>
        AiPending,

        /// <summary>AI 判定: 対応不可。AI が「書き換えない」と答え、元は依頼のときのまま。</summary>
        AiNotApplicable,

        /// <summary>AI が元を直した後の判定も失敗した（n 回目）。</summary>
        AiFailedAgain,

        /// <summary>機械判定は成功したが、利用者がまだ「確認済み」にしていない（または確認の後に内容が変わった）。</summary>
        ConvertedUnconfirmed,

        /// <summary>機械判定が成功し、利用者が確認済みにした内容と一致している。</summary>
        Confirmed,

        /// <summary>今の依頼に対する Shader Graph の修正手順を受信した。</summary>
        AiInstructionsReceived,
    }

    /// <summary><see cref="OmniAiConversionState.Evaluate"/> への入力です。呼び出し側が、保存済みのデータから 1 本ぶん組み立てます。</summary>
    public struct OmniAiConversionInputs
    {
        /// <summary>この Shader への AI 依頼（request.json）が有る。</summary>
        public bool HasRequest;

        /// <summary>依頼の試行回数（1 始まり）。<see cref="HasRequest"/> が false のときは使わない。</summary>
        public int Attempt;

        /// <summary>依頼したときの元の指紋。</summary>
        public string RequestSourceFingerprint;

        /// <summary>依頼が実験的な経路（Deferred の振り分け I）を有効にしていた。表示の「β」にだけ使う。</summary>
        public bool Experimental;

        /// <summary>今の依頼（試行回数が一致するもの）に対する AI の結果が取り込み済みである。</summary>
        public bool HasResult;

        /// <summary>AI の結果に記録された action（"modified" か "none"）。</summary>
        public string ResultAction;

        /// <summary>取り込み済みの結果に修正手順がある。</summary>
        public bool HasManualSteps;

        /// <summary>機械判定の結果（judge.json）が有る。</summary>
        public bool HasJudge;

        /// <summary>機械判定が成功した。</summary>
        public bool JudgePassed;

        /// <summary>判定したときの元の指紋。今の指紋と違えば、その判定は今の内容に対するものではない。</summary>
        public string JudgeSourceFingerprint;

        /// <summary>判定したときの出力（生成物）の指紋。生成物が無い間は空。</summary>
        public string JudgeOutputFingerprint;

        /// <summary>確認済みの表に、この Shader の記録が有る。</summary>
        public bool HasConfirmation;

        /// <summary>確認済みにしたときの元の指紋。</summary>
        public string ConfirmedSourceFingerprint;

        /// <summary>確認済みにしたときの出力の指紋。空なら「生成待ち」（元の指紋の一致だけで確認済みとみなす）。</summary>
        public string ConfirmedOutputFingerprint;

        /// <summary>今の元の指紋。</summary>
        public string CurrentSourceFingerprint;
    }

    /// <summary>
    /// 状態を決める純粋関数です（UnityEngine を使わない）。順序:
    /// 今の元に対する機械判定が成功なら、依頼・AI の結果に関係なく「変換済み」系（機械判定が最終）。
    /// 今の依頼に修正手順が届いていれば「修正手順を受信」。それ以外は、機械判定の失敗、元の変更、AI の返事から求めます。
    /// </summary>
    public static class OmniAiConversionState
    {
        public const string ActionModified = "modified";
        public const string ActionNone = "none";

        public static OmniAiConversionStatus Evaluate(in OmniAiConversionInputs i)
        {
            bool judgeIsCurrent = i.HasJudge && SameFingerprint(i.JudgeSourceFingerprint, i.CurrentSourceFingerprint);
            bool sourceChangedSinceRequest = i.HasRequest &&
                !SameFingerprint(i.RequestSourceFingerprint, i.CurrentSourceFingerprint);

            if (judgeIsCurrent && i.JudgePassed)
            {
                return IsConfirmed(in i) ? OmniAiConversionStatus.Confirmed : OmniAiConversionStatus.ConvertedUnconfirmed;
            }

            if (i.HasRequest && i.HasResult && i.HasManualSteps)
                return OmniAiConversionStatus.AiInstructionsReceived;

            if (judgeIsCurrent)
            {
                // 失敗。
                if (!i.HasRequest) return OmniAiConversionStatus.Unconvertible;
                if (sourceChangedSinceRequest) return OmniAiConversionStatus.AiFailedAgain;
                return NotApplicableOrPending(in i);
            }

            // 今の元に対する判定が無い（まだ判定していない、または元が変わって再判定を待っている）。
            if (!i.HasRequest) return OmniAiConversionStatus.None;
            if (sourceChangedSinceRequest) return OmniAiConversionStatus.AiPending;
            return NotApplicableOrPending(in i);
        }

        private static OmniAiConversionStatus NotApplicableOrPending(in OmniAiConversionInputs i)
        {
            if (i.HasResult && string.Equals(i.ResultAction, ActionNone, StringComparison.Ordinal))
                return OmniAiConversionStatus.AiNotApplicable;
            return OmniAiConversionStatus.AiPending;
        }

        private static bool IsConfirmed(in OmniAiConversionInputs i)
        {
            if (!i.HasConfirmation) return false;
            if (!SameFingerprint(i.ConfirmedSourceFingerprint, i.CurrentSourceFingerprint)) return false;

            // 確認の記録に出力の指紋が無い（生成物が無い clone 直後に確認した）、または今の判定に出力の指紋が無いときは、
            // 比べる相手が無いので、元の指紋の一致だけで確認済みとみなす。
            if (string.IsNullOrEmpty(i.ConfirmedOutputFingerprint) || string.IsNullOrEmpty(i.JudgeOutputFingerprint))
                return true;
            return SameFingerprint(i.ConfirmedOutputFingerprint, i.JudgeOutputFingerprint);
        }

        private static bool SameFingerprint(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 状態の表示（見出し・アイコン名・ツールチップ）です。アイコンは Unity 組込み（<c>EditorGUIUtility.IconContent</c> の名前）で、
    /// 色は呼び出し側が <see cref="OmniAiConversionIconColor"/> から決めます。
    /// </summary>
    public static class OmniAiConversionStatusText
    {
        /// <summary>アイコンの色の分類（実際の色は呼び出し側の配色に合わせる）。</summary>
        public static OmniAiConversionIconColor ColorOf(OmniAiConversionStatus status)
        {
            switch (status)
            {
                case OmniAiConversionStatus.Unconvertible:
                case OmniAiConversionStatus.AiFailedAgain:
                    return OmniAiConversionIconColor.Red;
                case OmniAiConversionStatus.AiPending:
                    return OmniAiConversionIconColor.Yellow;
                case OmniAiConversionStatus.AiNotApplicable:
                case OmniAiConversionStatus.AiInstructionsReceived:
                    return OmniAiConversionIconColor.Gray;
                case OmniAiConversionStatus.ConvertedUnconfirmed:
                    return OmniAiConversionIconColor.Blue;
                case OmniAiConversionStatus.Confirmed:
                    return OmniAiConversionIconColor.Green;
                default:
                    return OmniAiConversionIconColor.None;
            }
        }

        /// <summary>Unity 組込みアイコンの名前（<c>None</c> は空文字＝アイコンなし）。</summary>
        public static string IconName(OmniAiConversionStatus status)
        {
            switch (status)
            {
                case OmniAiConversionStatus.Unconvertible:
                case OmniAiConversionStatus.AiFailedAgain:
                    return "TestFailed";
                case OmniAiConversionStatus.AiPending:
                    return "WaitSpin00";
                case OmniAiConversionStatus.AiNotApplicable:
                    return "TestIgnored";
                case OmniAiConversionStatus.AiInstructionsReceived:
                    return "TextAsset Icon";
                case OmniAiConversionStatus.ConvertedUnconfirmed:
                case OmniAiConversionStatus.Confirmed:
                    return "TestPassed";
                default:
                    return string.Empty;
            }
        }

        /// <summary>アイコンに数字（n 回目）を添える状態か。</summary>
        public static bool ShowsAttempt(OmniAiConversionStatus status) => status == OmniAiConversionStatus.AiFailedAgain;

        /// <summary>状態の短い名前（表の「状態」欄・詳細欄の見出し）。</summary>
        public static string Label(OmniAiConversionStatus status, int attempt = 0)
        {
            switch (status)
            {
                case OmniAiConversionStatus.Unconvertible:
                    return OmniL10n.Tr("Cannot convert");
                case OmniAiConversionStatus.AiPending:
                    return OmniL10n.Tr("AI request pending");
                case OmniAiConversionStatus.AiInstructionsReceived:
                    return OmniL10n.Tr("Repair instructions received");
                case OmniAiConversionStatus.AiNotApplicable:
                    return OmniL10n.Tr("AI verdict: not applicable");
                case OmniAiConversionStatus.AiFailedAgain:
                    return OmniL10n.Tr("Still cannot convert after AI edit (attempt {0})", Math.Max(1, attempt));
                case OmniAiConversionStatus.ConvertedUnconfirmed:
                    return OmniL10n.Tr("Converted, not confirmed");
                case OmniAiConversionStatus.Confirmed:
                    return OmniL10n.Tr("Confirmed");
                default:
                    return OmniL10n.Tr("Not judged");
            }
        }

        /// <summary>ツールチップ。状態名に、実験的経路の印と、最初の失敗の理由を添えます。</summary>
        public static string Tooltip(OmniAiConversionStatus status, int attempt, bool experimental, string firstFailure)
        {
            string text = Label(status, attempt);
            if (experimental)
                text += "\n" + OmniL10n.Tr("Experimental route (beta)");
            bool failing = status == OmniAiConversionStatus.Unconvertible ||
                           status == OmniAiConversionStatus.AiFailedAgain ||
                           status == OmniAiConversionStatus.AiNotApplicable ||
                           status == OmniAiConversionStatus.AiPending;
            if (failing && !string.IsNullOrEmpty(firstFailure))
                text += "\n" + OmniL10n.Tr("First failure: {0}", firstFailure);
            return text;
        }
    }

    /// <summary>アイコンの色の分類です。</summary>
    public enum OmniAiConversionIconColor
    {
        None,
        Red,
        Yellow,
        Gray,
        Blue,
        Green,
    }
}
