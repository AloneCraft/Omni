using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Omni.VersionedConversion
{
    /// <summary>変換器を選ぶための、パッケージの版と解決済み内容の識別情報です。</summary>
    public sealed class PackageIdentity
    {
        public PackageIdentity(string name, string version, string contentSha256)
        {
            Name = name;
            Version = version;
            ContentSha256 = contentSha256;
        }

        public string Name { get; }
        public string Version { get; }
        public string ContentSha256 { get; }
    }

    /// <summary>特定の Editor と依存実体に対して検証された変換器の候補です。</summary>
    public sealed class ConverterCandidate
    {
        public ConverterCandidate(string id, string editorVersion, string editorRevision, string folderName,
            bool qualified, IEnumerable<PackageIdentity> packages)
        {
            Id = id;
            EditorVersion = editorVersion;
            EditorRevision = editorRevision;
            FolderName = folderName;
            Qualified = qualified;
            Packages = packages == null ? null : new List<PackageIdentity>(packages).AsReadOnly();
        }

        public string Id { get; }
        public string EditorVersion { get; }
        public string EditorRevision { get; }
        public string FolderName { get; }
        public bool Qualified { get; }
        public IReadOnlyList<PackageIdentity> Packages { get; }
    }

    /// <summary>完全に一致する検証済み候補が一つだけの場合に選択します。</summary>
    public static class VersionedConverterSelection
    {
        private const string UrpPackage = "com.unity.render-pipelines.universal";
        private static readonly Regex EditorVersionPattern = new Regex(
            @"\A([0-9]{4})\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)f(0|[1-9][0-9]*)\z", RegexOptions.CultureInvariant);

        /// <summary>例: 6000.6.6f1 を 6.6.6f1 へ変換します。</summary>
        public static bool TryGetFolderName(string editorVersion, out string folderName)
        {
            folderName = null;
            if (string.IsNullOrEmpty(editorVersion)) return false;
            Match match = EditorVersionPattern.Match(editorVersion);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None,
                    CultureInfo.InvariantCulture, out int major) || major < 6000 || major % 1000 != 0)
                return false;
            folderName = (major / 1000).ToString(CultureInfo.InvariantCulture) + "." +
                match.Groups[2].Value + "." + match.Groups[3].Value + "f" + match.Groups[4].Value;
            return true;
        }

        /// <summary>Editor の完全版表示から revision を取り出し、版番号も一致させます。</summary>
        public static bool TryGetEditorRevision(string editorVersion, string fullEditorVersion, out string revision)
        {
            revision = null;
            if (!TryGetFolderName(editorVersion, out _) || string.IsNullOrEmpty(fullEditorVersion)) return false;
            string prefix = editorVersion + " (";
            if (!fullEditorVersion.StartsWith(prefix, StringComparison.Ordinal) ||
                !fullEditorVersion.EndsWith(")", StringComparison.Ordinal)) return false;
            string value = fullEditorVersion.Substring(prefix.Length, fullEditorVersion.Length - prefix.Length - 1);
            if (!IsRevision(value)) return false;
            revision = value;
            return true;
        }

        /// <summary>手動指定がある場合も、同じ Editor と全依存の検査を行います。</summary>
        public static bool TrySelect(IEnumerable<ConverterCandidate> candidates, string editorVersion, string editorRevision,
            IEnumerable<PackageIdentity> installedPackages, string requestedId,
            out ConverterCandidate selected, out string reason)
        {
            selected = null;
            reason = null;
            if (!TryGetFolderName(editorVersion, out string folder))
            {
                reason = "Unsupported or unknown Unity Editor version: " + (editorVersion ?? "<missing>");
                return false;
            }
            if (!IsRevision(editorRevision))
            {
                reason = "Unity " + editorVersion + ": Editor revision is missing or invalid.";
                return false;
            }
            if (!TryPackageMap(installedPackages, out Dictionary<string, PackageIdentity> installed, out reason))
            {
                reason = "Unity " + editorVersion + ": " + reason;
                return false;
            }
            if (!installed.ContainsKey(UrpPackage))
            {
                reason = "Unity " + editorVersion + ": required package is missing: " + UrpPackage;
                return false;
            }
            if (candidates == null)
            {
                reason = "Unity " + editorVersion + ": converter candidate list is missing.";
                return false;
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var editorLines = new HashSet<string>(StringComparer.Ordinal);
            string mismatch = null;
            foreach (ConverterCandidate candidate in candidates)
            {
                if (candidate == null || string.IsNullOrWhiteSpace(candidate.Id) || !ids.Add(candidate.Id) ||
                    !TryGetFolderName(candidate.EditorVersion, out string expectedFolder) || !IsRevision(candidate.EditorRevision) ||
                    !string.Equals(expectedFolder, candidate.FolderName, StringComparison.Ordinal))
                {
                    reason = "Unity " + editorVersion + ": invalid or duplicate converter candidate: " + (candidate?.Id ?? "<missing>");
                    selected = null;
                    return false;
                }
                string editorLine = GetEditorLine(candidate.EditorVersion);
                if (!editorLines.Add(editorLine))
                {
                    reason = "Unity " + editorVersion + ": multiple converter candidates exist for Unity line " + editorLine + ".";
                    selected = null;
                    return false;
                }
                if (!TryPackageMap(candidate.Packages, out Dictionary<string, PackageIdentity> required, out reason) ||
                    !required.ContainsKey(UrpPackage))
                {
                    reason = "Unity " + editorVersion + ": invalid package requirements for converter " + candidate.Id + ": " +
                        (reason ?? ("Required package is missing: " + UrpPackage));
                    selected = null;
                    return false;
                }
                if (!string.Equals(candidate.EditorVersion, editorVersion, StringComparison.Ordinal) ||
                    !string.Equals(candidate.FolderName, folder, StringComparison.Ordinal)) continue;
                if (!string.Equals(candidate.EditorRevision, editorRevision, StringComparison.OrdinalIgnoreCase))
                {
                    mismatch = "Editor revision " + editorRevision + " does not match converter " + candidate.Id +
                        " revision " + candidate.EditorRevision + ".";
                    continue;
                }
                if (!candidate.Qualified)
                {
                    mismatch = "Converter " + candidate.Id + " is not qualified for Unity " + editorVersion + ".";
                    continue;
                }
                if (!PackagesMatch(required, installed, out mismatch)) continue;
                if (selected != null)
                {
                    reason = "Multiple qualified converters match Unity " + editorVersion + ".";
                    selected = null;
                    return false;
                }
                selected = candidate;
            }
            if (selected == null)
            {
                reason = mismatch == null ? "No qualified converter matches Unity " + editorVersion + " and the resolved packages."
                    : "Unity " + editorVersion + ": " + mismatch;
                return false;
            }
            if (!string.IsNullOrEmpty(requestedId) && !string.Equals(requestedId, selected.Id, StringComparison.Ordinal))
            {
                reason = "Unity " + editorVersion + ": requested converter does not match the actual environment: " + requestedId;
                selected = null;
                return false;
            }
            return true;
        }

        private static bool TryPackageMap(IEnumerable<PackageIdentity> packages,
            out Dictionary<string, PackageIdentity> result, out string reason)
        {
            result = new Dictionary<string, PackageIdentity>(StringComparer.Ordinal);
            reason = null;
            if (packages == null) { reason = "Package identities are missing."; return false; }
            foreach (PackageIdentity package in packages)
            {
                if (package == null || string.IsNullOrWhiteSpace(package.Name) ||
                    string.IsNullOrWhiteSpace(package.Version) || !IsSha256(package.ContentSha256) ||
                    result.ContainsKey(package.Name))
                {
                    reason = "Invalid or duplicate package identity: " + (package?.Name ?? "<missing>");
                    return false;
                }
                result.Add(package.Name, package);
            }
            return true;
        }

        private static string GetEditorLine(string editorVersion)
        {
            Match match = EditorVersionPattern.Match(editorVersion);
            return match.Groups[1].Value + "." + match.Groups[2].Value;
        }

        private static bool PackagesMatch(Dictionary<string, PackageIdentity> required,
            Dictionary<string, PackageIdentity> installed, out string reason)
        {
            reason = null;
            foreach (KeyValuePair<string, PackageIdentity> entry in required)
            {
                if (!installed.TryGetValue(entry.Key, out PackageIdentity actual))
                {
                    reason = "Required package is missing: " + entry.Key + ".";
                    return false;
                }
                if (!string.Equals(entry.Value.Version, actual.Version, StringComparison.Ordinal))
                {
                    reason = "Package " + entry.Key + " has version " + actual.Version +
                        "; the converter requires " + entry.Value.Version + ".";
                    return false;
                }
                if (!string.Equals(entry.Value.ContentSha256, actual.ContentSha256, StringComparison.OrdinalIgnoreCase))
                {
                    reason = "Package " + entry.Key + " " + actual.Version +
                        " has different content (SHA-256 " + actual.ContentSha256 + ").";
                    return false;
                }
            }
            return true;
        }

        private static bool IsSha256(string value)
        {
            if (value == null || value.Length != 64) return false;
            foreach (char c in value)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                    return false;
            return true;
        }

        private static bool IsRevision(string value)
        {
            if (value == null || value.Length != 12) return false;
            foreach (char c in value)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                    return false;
            return true;
        }
    }
}
