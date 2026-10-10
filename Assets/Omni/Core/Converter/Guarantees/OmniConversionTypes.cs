using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Omni.Converter.Guarantees
{
    /// <summary>変換規約の系統です。系統ごとに別のライフサイクル（パッケージの版）を持ちます。</summary>
    public enum OmniConversionFamily
    {
        UrpShaderLab,
        UrpShaderGraph,
        Vfx,
        Tmp,
    }

    /// <summary>変換の判定です。</summary>
    public enum OmniConversionVerdictKind
    {
        Guaranteed,
        ValidatedOnly,
        Unconvertible,
    }

    /// <summary>インストールされたパッケージの版と、変換規約の範囲の合い方です。</summary>
    public enum OmniRuleMatch
    {
        InRange,
        NewerThanLatest,
        RetiredOnly,
        NoRule,
    }

    /// <summary>判定の理由です。Guaranteed には理由がありません。</summary>
    public enum OmniVerdictReason
    {
        ConversionFailed,
        RetiredRuleOnly,
        NoRule,
        HookUnavailable,
        NotPatched,
        NewerThanRange,
        TableUnavailable,
        FingerprintUnavailable,
        Excluded,
        SourceNotVerified,
        ContractChanged,
        OutputMismatch,
        VfxOutputNotVerified,
    }

    /// <summary>
    /// 版つきの変換規約です。公開した規約は凍結し、書き換えません（不具合は改訂した規約を足して直します）。
    /// </summary>
    public sealed class OmniConversionRule
    {
        public string Id { get; }
        public OmniConversionFamily Family { get; }
        public string PackageName { get; }
        public string MinVersion { get; }
        public string MaxVersionExclusive { get; }
        public bool Retired { get; }
        public string OutputFormat { get; }
        public string TemplateSetId { get; }
        public IReadOnlyList<string> Anchors { get; }
        // TMP: 名前 → Graph 本文の指紋。
        public IReadOnlyDictionary<string, string> KnownSources { get; }

        public OmniConversionRule(string id, OmniConversionFamily family, string packageName, string minVersion,
            string maxVersionExclusive, bool retired, string outputFormat, string templateSetId,
            IReadOnlyList<string> anchors, IReadOnlyDictionary<string, string> knownSources)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("Rule id is required.", nameof(id));
            if (string.IsNullOrEmpty(packageName)) throw new ArgumentException("Package name is required.", nameof(packageName));
            Id = id;
            Family = family;
            PackageName = packageName;
            MinVersion = minVersion;
            MaxVersionExclusive = maxVersionExclusive;
            Retired = retired;
            OutputFormat = outputFormat;
            TemplateSetId = templateSetId;
            // 呼び出し側の配列や辞書を後から書き換えられても、凍結した規約が変わらないように写します。
            Anchors = Array.AsReadOnly(anchors != null ? new List<string>(anchors).ToArray() : Array.Empty<string>());
            var known = new Dictionary<string, string>(StringComparer.Ordinal);
            if (knownSources != null)
            {
                foreach (KeyValuePair<string, string> pair in knownSources) known[pair.Key] = pair.Value;
            }
            KnownSources = new ReadOnlyDictionary<string, string>(known);
        }
    }

    /// <summary>
    /// 保証表の対象として分類した元です。<see cref="Item"/> は判定の鍵（元の資産パス）、<see cref="RowItem"/> は保証表の行の鍵です。
    /// <see cref="UnitSources"/> は1回の変換で一緒に生成する元（TerrainLit は4本の閉包）です。
    /// </summary>
    public sealed class OmniConversionItem
    {
        public string Item { get; }
        public string RowItem { get; }
        public OmniConversionFamily Family { get; }
        public IReadOnlyList<string> UnitSources { get; }
        public string KnownSourceRuleId { get; }

        public OmniConversionItem(string item, string rowItem, OmniConversionFamily family,
            IReadOnlyList<string> unitSources, string knownSourceRuleId)
        {
            if (string.IsNullOrEmpty(item)) throw new ArgumentException("Item is required.", nameof(item));
            Item = item;
            RowItem = string.IsNullOrEmpty(rowItem) ? item : rowItem;
            Family = family;
            UnitSources = Array.AsReadOnly(unitSources != null && unitSources.Count > 0
                ? new List<string>(unitSources).ToArray()
                : new[] { item });
            KnownSourceRuleId = string.IsNullOrEmpty(knownSourceRuleId) ? null : knownSourceRuleId;
        }
    }

    public readonly struct OmniRuleSelection
    {
        public readonly OmniConversionRule Rule;
        public readonly OmniRuleMatch Match;
        public readonly string InstalledVersion;

        public OmniRuleSelection(OmniConversionRule rule, OmniRuleMatch match, string installedVersion)
        {
            Rule = rule;
            Match = match;
            InstalledVersion = installedVersion;
        }
    }

    /// <summary>1つの元の判定です（SessionState へ写すため Serializable）。</summary>
    [Serializable]
    public sealed class OmniConversionVerdict
    {
        public OmniConversionVerdictKind kind;
        public OmniConversionFamily family;
        public OmniRuleMatch match;
        public string item, rowItem, ruleId, detail, sourceFingerprint, outputFingerprint, contract, unityVersion, verifiedUnity, runId;
        public List<OmniVerdictReason> reasons = new List<OmniVerdictReason>();
        public List<string> differingFiles = new List<string>();
        public List<string> packageVersions = new List<string>();
        public bool restored;
    }
}
