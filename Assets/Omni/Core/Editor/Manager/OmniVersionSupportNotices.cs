using System;
using System.Collections.Generic;
using Omni.Converter.Guarantees;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 対応範囲の外の Unity／URP に Omni を入れたとき、Console と Omni Manager の通知パネルで知らせます。
    /// </summary>
    /// <remarks>
    /// 判定は <see cref="OmniVersionSupport"/>。警告であって停止ではありません（変換は従来どおり試し、合わなければ Fail Closed）。
    /// Console への警告は、同じ版の組み合わせにつき Editor の起動ごとに1回です（ドメインの再読み込みでは繰り返しません）。
    /// 通知パネルは、範囲の外である間ずっと出します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniVersionSupportNotices
    {
        private const string WarnedSignatureKey = "Omni.VersionSupport.WarnedSignature";

        private static List<OmniVersionSupportFinding> s_Cached;

        static OmniVersionSupportNotices()
        {
            Events.registeredPackages += _ => s_Cached = null;
            EditorApplication.delayCall += () => WarnOnce(Current(), Debug.LogWarning);
        }

        /// <summary>導入済みの版の判定です（パッケージの構成が変わるまで使い回します）。</summary>
        internal static IReadOnlyList<OmniVersionSupportFinding> Current()
        {
            return s_Cached ??= OmniVersionSupport.EvaluateInstalled();
        }

        /// <summary>範囲の外なら、通知パネルへ警告を1件足します。</summary>
        internal static void Collect(List<OmniManagerNotice> notices)
        {
            Collect(notices, Current());
        }

        internal static void Collect(List<OmniManagerNotice> notices, IReadOnlyList<OmniVersionSupportFinding> findings)
        {
            if (findings == null || findings.Count == 0) return;
            notices.Add(new OmniManagerNotice(
                OmniNoticeSeverity.Warning,
                OmniVersionSupport.Headline(),
                tooltip: OmniVersionSupport.Describe(findings),
                details: OmniVersionSupport.Describe(findings)));
        }

        /// <summary>
        /// 同じ署名では2回目を出しません。出したら true。<paramref name="log"/> には [Omni] 付きの全文を渡します。
        /// </summary>
        internal static bool WarnOnce(IReadOnlyList<OmniVersionSupportFinding> findings, Action<string> log)
        {
            if (findings == null || findings.Count == 0) return false;
            string signature = OmniVersionSupport.Signature(findings);
            if (SessionState.GetString(WarnedSignatureKey, string.Empty) == signature) return false;
            SessionState.SetString(WarnedSignatureKey, signature);
            log(FormatLog(findings));
            return true;
        }

        /// <summary>切替の直前に、同じ内容を（回数の制限なしに）もう一度出します。切替のログの直前に原因が見えるようにします。</summary>
        internal static void LogBeforeSwitch()
        {
            IReadOnlyList<OmniVersionSupportFinding> findings = Current();
            if (findings.Count > 0) Debug.LogWarning(FormatLog(findings));
        }

        internal static string FormatLog(IReadOnlyList<OmniVersionSupportFinding> findings)
        {
            return "[Omni] " + OmniVersionSupport.Headline() + "\n" + OmniVersionSupport.Describe(findings);
        }

        /// <summary>テストが、署名の記録を消して最初の起動に戻すために使います。</summary>
        internal static void ResetForTesting()
        {
            s_Cached = null;
            SessionState.EraseString(WarnedSignatureKey);
        }
    }
}
