using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Converter.Guarantees;
using Omni.Localization;
using Omni.VersionedConversion;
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

        private const string AcceptanceSignatureKey = "Omni.VersionSupport.AcceptanceSignature";
        private static List<OmniVersionSupportFinding> s_Cached;
        private static string s_AcceptanceDetail;
        private static bool s_AcceptanceChecked;

        static OmniVersionSupportNotices()
        {
            Events.registeredPackages += _ =>
            {
                s_Cached = null;
                s_AcceptanceChecked = false;
                ScheduleWarnings();
            };
            ScheduleWarnings();
        }

        private static void ScheduleWarnings()
        {
            EditorApplication.delayCall -= LogStartupWarnings;
            EditorApplication.delayCall += LogStartupWarnings;
        }

        private static void LogStartupWarnings()
        {
            WarnOnce(Current(), Debug.LogWarning);
            string detail = AcceptanceDetail();
            if (detail == null || SessionState.GetString(AcceptanceSignatureKey, string.Empty) == detail)
                return;
            SessionState.SetString(AcceptanceSignatureKey, detail);
            Debug.LogWarning("[Omni] " + detail);
        }

        private static string AcceptanceDetail()
        {
            if (!s_AcceptanceChecked)
            {
                s_AcceptanceDetail = CheckInstalledAcceptance();
                s_AcceptanceChecked = true;
            }
            return s_AcceptanceDetail;
        }

        private static string CheckInstalledAcceptance()
        {
            if (!OmniProductPaths.IsPackage)
                return null;

            string unity = Application.unityVersion;
            string urp = OmniConversionRuleRegistry.InstalledPackageVersion(UrpProfileCompatibility.Urp);
            string profileId = unity + "-URP" + urp;
            if (UrpProfileVersion.TryParseId(profileId, out _, out _))
            {
                try
                {
                    var store = new UrpProfileStore(OmniProductPaths.CombineAbsolute("VersionedUrp~"));
                    var candidate = store.ReadCandidate(profileId);
                    if (candidate.IntegrityError == null &&
                        candidate.Profile?.verification?.Any(record =>
                            !string.IsNullOrWhiteSpace(record?.formalAcceptanceRunId)) == true &&
                        UrpProfileSelection.HasFormalAcceptance(candidate, OmniUrpProfiles.Observe(new[] { candidate }, fresh: false)))
                        return null;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                    error is ArgumentException || error is InvalidOperationException)
                {
                    // 環境の実体を確認できなければ、正式な合格とは扱わない。
                }
            }

            return string.Format(OmniL10n.Tr(
                "This Unity/URP combination has no matching formal Omni acceptance record. Unity: {0}; URP: {1}."),
                unity, string.IsNullOrEmpty(urp) ? OmniL10n.Tr("Unknown") : urp);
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
            string detail = AcceptanceDetail();
            if (detail != null)
                notices.Add(new OmniManagerNotice(OmniNoticeSeverity.Warning, detail, tooltip: detail, details: detail));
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
            SessionState.EraseString(AcceptanceSignatureKey);
            s_AcceptanceChecked = false;
            s_AcceptanceDetail = null;
        }
    }
}
