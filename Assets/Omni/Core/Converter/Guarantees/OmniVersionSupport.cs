using System;
using System.Collections.Generic;
using System.Text;
using Omni.Localization;

namespace Omni.Converter.Guarantees
{
    /// <summary>対応範囲の外にある、導入済みの Unity またはパッケージの版です。</summary>
    public sealed class OmniVersionSupportFinding
    {
        public OmniVersionSupportFinding(string subject, string installed, string supported, bool newer)
        {
            Subject = subject;
            Installed = installed;
            Supported = supported;
            Newer = newer;
        }

        /// <summary>表示名（Unity、URP など）。</summary>
        public string Subject { get; }
        public string Installed { get; }
        /// <summary>変換規約を検証した版の範囲を、利用者向けに書いた文字列です。</summary>
        public string Supported { get; }
        /// <summary>導入した版が、対応範囲より新しいとき true。</summary>
        public bool Newer { get; }
    }

    /// <summary>
    /// 導入済みの Unity と URP／Shader Graph／VFX Graph の版が、Omni の変換規約を検証した範囲の内かを調べます。
    /// </summary>
    /// <remarks>
    /// 変換規約は URP の HLSL を文字列として書き換えるので、規約の範囲より新しい版では書き換え位置が合わず、
    /// Fail Closed で変換不能になります（Unity 7.0／URP 17.7.0 の URP Package Samples で確認）。
    /// 切替のあとにログを掘らなくても分かるよう、版の組み合わせの時点で知らせるための判定です。
    /// 変換そのものは止めません（範囲より新しい版は従来どおり最新の規約で試します）。
    /// </remarks>
    public static class OmniVersionSupport
    {
        /// <summary>Omni を検証した Unity の系統です（package.json の <c>unity</c> と同じ値）。</summary>
        public const string VerifiedUnityLine = "6000.6";

        private static readonly OmniConversionFamily[] s_PackageFamilies =
        {
            OmniConversionFamily.UrpShaderLab,
            OmniConversionFamily.UrpShaderGraph,
            OmniConversionFamily.Vfx,
        };

        /// <summary>
        /// 範囲の外の版を返します。パッケージが入っていない系統（版が取れない）は対象にしません。
        /// 規約と版の取得を引数で受けるので、EditMode テストが任意の版で試せます。
        /// </summary>
        public static List<OmniVersionSupportFinding> Evaluate(
            string unityVersion, IReadOnlyList<OmniConversionRule> rules, Func<string, string> installedVersionOf)
        {
            var findings = new List<OmniVersionSupportFinding>();
            AddUnity(findings, unityVersion);
            if (rules == null || installedVersionOf == null) return findings;

            var seenPackages = new HashSet<string>(StringComparer.Ordinal);
            foreach (OmniConversionFamily family in s_PackageFamilies)
            {
                if (!TryPackageOf(rules, family, out string package) || !seenPackages.Add(package)) continue;
                string installed = installedVersionOf(package);
                if (string.IsNullOrEmpty(installed)) continue;

                OmniRuleSelection selection = OmniConversionRuleRegistry.Select(rules, family, installed, null);
                if (selection.Match == OmniRuleMatch.InRange) continue;
                findings.Add(new OmniVersionSupportFinding(
                    DisplayName(package), installed, PackageRangeText(rules, family),
                    selection.Match == OmniRuleMatch.NewerThanLatest));
            }
            return findings;
        }

        /// <summary>現在の環境の判定です。</summary>
        public static List<OmniVersionSupportFinding> EvaluateInstalled()
        {
            return Evaluate(UnityEngine.Application.unityVersion, OmniConversionRuleRegistry.All,
                OmniConversionRuleRegistry.InstalledPackageVersion);
        }

        /// <summary>同じ版の組み合わせで警告を繰り返さないための署名です。</summary>
        public static string Signature(IReadOnlyList<OmniVersionSupportFinding> findings)
        {
            var builder = new StringBuilder();
            if (findings != null)
            {
                foreach (OmniVersionSupportFinding finding in findings)
                    builder.Append(finding.Subject).Append('=').Append(finding.Installed).Append(';');
            }
            return builder.ToString();
        }

        /// <summary>見出し（1行）です。</summary>
        public static string Headline()
        {
            return OmniL10n.Tr("Omni has not been verified for the installed Unity / package versions.");
        }

        /// <summary>版ごとの1行と、起こりうる影響をまとめた全文です。</summary>
        public static string Describe(IReadOnlyList<OmniVersionSupportFinding> findings)
        {
            if (findings == null || findings.Count == 0) return string.Empty;
            var builder = new StringBuilder();
            foreach (OmniVersionSupportFinding finding in findings)
            {
                builder.AppendLine(OmniL10n.Tr(
                    finding.Newer
                        ? "{0} {1} is newer than the version Omni's conversion rules were verified for ({2})."
                        : "{0} {1} is outside the version range Omni's conversion rules cover ({2}).",
                    finding.Subject, finding.Installed, finding.Supported));
            }
            builder.Append(OmniL10n.Tr(
                "Switching to Radial can leave URP shaders (Lit, Particles, SSAO and others) unconvertible: the affected materials show diagnostic shaders and Player Build stops. Use a supported version, or wait for an Omni release that supports this one."));
            return builder.ToString();
        }

        /// <summary>
        /// 変換が失敗した判定の詳細へ足す、版が原因かもしれない旨の文です。範囲内なら null です。
        /// </summary>
        public static string FailureHint(OmniRuleMatch match, string ruleId, string installedVersion)
        {
            if (match != OmniRuleMatch.NewerThanLatest) return null;
            string range = OmniConversionRuleRegistry.TryGet(ruleId, out OmniConversionRule rule)
                ? "[" + rule.MinVersion + ", " + rule.MaxVersionExclusive + ")"
                : "the verified range";
            return "The installed package version " + (installedVersion ?? "<unknown>") + " is newer than the range " + range +
                " that rule " + ruleId + " was verified for; the source text it rewrites has probably changed.";
        }

        private static void AddUnity(List<OmniVersionSupportFinding> findings, string unityVersion)
        {
            if (!TryParseLine(unityVersion, out int major, out int minor) ||
                !TryParseLine(VerifiedUnityLine, out int verifiedMajor, out int verifiedMinor))
                return;
            if (major == verifiedMajor && minor == verifiedMinor) return;
            bool newer = major > verifiedMajor || (major == verifiedMajor && minor > verifiedMinor);
            findings.Add(new OmniVersionSupportFinding("Unity", unityVersion, VerifiedUnityLine + ".x", newer));
        }

        /// <summary>"6000.6.4f1"、"7000.0.0a8" の先頭2つの数を読みます。</summary>
        internal static bool TryParseLine(string version, out int major, out int minor)
        {
            major = 0;
            minor = 0;
            if (string.IsNullOrEmpty(version)) return false;
            string[] parts = version.Split('.');
            return parts.Length >= 2 && int.TryParse(parts[0], out major) && int.TryParse(LeadingDigits(parts[1]), out minor);
        }

        private static string LeadingDigits(string text)
        {
            int length = 0;
            while (length < text.Length && char.IsDigit(text[length])) length++;
            return text.Substring(0, length);
        }

        private static bool TryPackageOf(IReadOnlyList<OmniConversionRule> rules, OmniConversionFamily family, out string package)
        {
            foreach (OmniConversionRule rule in rules)
            {
                if (rule == null || rule.Family != family || rule.Retired) continue;
                package = rule.PackageName;
                return true;
            }
            package = null;
            return false;
        }

        private static string PackageRangeText(IReadOnlyList<OmniConversionRule> rules, OmniConversionFamily family)
        {
            string min = null, max = null;
            int[] minParsed = null, maxParsed = null;
            foreach (OmniConversionRule rule in rules)
            {
                if (rule == null || rule.Family != family || rule.Retired) continue;
                if (!OmniConversionRuleRegistry.TryParseVersion(rule.MinVersion, out int[] lo) ||
                    !OmniConversionRuleRegistry.TryParseVersion(rule.MaxVersionExclusive, out int[] hi))
                    continue;
                if (minParsed == null || Compare(lo, minParsed) < 0) { minParsed = lo; min = rule.MinVersion; }
                if (maxParsed == null || Compare(hi, maxParsed) > 0) { maxParsed = hi; max = rule.MaxVersionExclusive; }
            }
            return min == null ? "?" : OmniL10n.Tr("{0} or newer, below {1}", min, max);
        }

        private static int Compare(int[] left, int[] right)
        {
            for (int i = 0; i < 3; i++)
            {
                int c = left[i].CompareTo(right[i]);
                if (c != 0) return c;
            }
            return 0;
        }

        private static string DisplayName(string package)
        {
            switch (package)
            {
                case OmniConversionRuleRegistry.UrpPackage: return "URP";
                case OmniConversionRuleRegistry.ShaderGraphPackage: return "Shader Graph";
                case OmniConversionRuleRegistry.VfxPackage: return "VFX Graph";
                default: return package;
            }
        }
    }
}
