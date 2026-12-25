using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Omni.Localization;

namespace Omni.Converter.Guarantees
{
    /// <summary>
    /// 変換保証の指紋に使う本文の正規化と SHA-256 です。
    /// <para>
    /// 改行と BOM だけを揃えます。Git の改行の変換や編集器の BOM で、同じ内容の指紋が変わらないようにするためです。
    /// それ以上の正規化（空白・大小文字）はしません。変換器が見る本文の違いを指紋が見落とさないためです。
    /// </para>
    /// </summary>
    public static class OmniFingerprintText
    {
        public const string Algorithm = "omni-fp/1";
        public const string OmniRootToken = "{omni}/";

        private static readonly UTF8Encoding s_Utf8NoBom = new UTF8Encoding(false);
        private static readonly Dictionary<string, string> s_FileHashes =
            new Dictionary<string, string>(StringComparer.Ordinal);

        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            // U+FEFF を文字のまま書くと見えず、編集器や変換で消えることがあるので、エスケープで書きます。
            if (text[0] == '\uFEFF') text = text.Substring(1);
            return text.Replace("\r\n", "\n").Replace("\r", "\n");
        }

        /// <summary>
        /// 本文に入った本体の根（開発では <c>Assets/Omni</c>、配布では <c>Packages/com.alonecraft.omni</c>）を
        /// <see cref="OmniRootToken"/> へ置き換えます。生成物は根の資産パスを本文へ書くため、置き換えないと
        /// 開発環境と配布物で同じ変換の指紋が一致しません。
        /// </summary>
        public static bool TryNormalizeOmniRoot(string normalizedText, string omniRoot, out string result)
        {
            result = null;
            if (normalizedText == null || string.IsNullOrEmpty(omniRoot)) return false;

            // 元から印を含む本文は、置き換えた結果と区別できないので指紋を取りません。
            if (normalizedText.IndexOf(OmniRootToken, StringComparison.Ordinal) >= 0) return false;

            result = normalizedText.Replace(omniRoot.TrimEnd('/') + "/", OmniRootToken);
            return true;
        }

        public static string HashText(string text)
        {
            return HashUtf8(Normalize(text));
        }

        public static bool TryHashFile(string fullPath, bool replaceOmniRoot, out string hash, out string error)
        {
            hash = null;
            error = null;
            if (string.IsNullOrEmpty(fullPath))
            {
                error = OmniL10n.Tr("Fingerprint input path is empty.");
                return false;
            }

            string cacheKey;
            try
            {
                var info = new FileInfo(fullPath);
                if (!info.Exists)
                {
                    error = OmniL10n.Tr("File not found: {0}", fullPath);
                    return false;
                }

                cacheKey = info.FullName + "|" + (replaceOmniRoot ? "1" : "0") + "|" +
                    info.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" +
                    info.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (s_FileHashes.TryGetValue(cacheKey, out hash)) return true;

                string text = Normalize(File.ReadAllText(info.FullName, Encoding.UTF8));
                if (replaceOmniRoot && !TryNormalizeOmniRoot(text, OmniProductPaths.Root, out text))
                {
                    error = OmniL10n.Tr("{0} contains {1} and cannot be fingerprinted.", fullPath, OmniRootToken);
                    return false;
                }

                hash = HashUtf8(text);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                                              exception is ArgumentException || exception is NotSupportedException)
            {
                error = OmniL10n.Tr("Cannot read {0}: {1}", fullPath, exception.Message);
                hash = null;
                return false;
            }

            s_FileHashes[cacheKey] = hash;
            return true;
        }

        internal static void ClearCacheForTests()
        {
            s_FileHashes.Clear();
        }

        internal static string HashUtf8(string normalizedText)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(s_Utf8NoBom.GetBytes(normalizedText ?? string.Empty));
                var builder = new StringBuilder(bytes.Length * 2);
                for (int i = 0; i < bytes.Length; i++)
                    builder.Append(bytes[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
                return builder.ToString();
            }
        }

        internal static bool IsHash(string value)
        {
            if (value == null || value.Length != 64) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }
            return true;
        }
    }

    public enum OmniFingerprintEntryKind
    {
        Attribute,
        Engine,
        File,
        Unresolved,
    }

    public readonly struct OmniFingerprintEntry : IEquatable<OmniFingerprintEntry>
    {
        public readonly OmniFingerprintEntryKind Kind;
        public readonly string Key;
        // File の行だけが hash を持つ。
        public readonly string Hash;

        public OmniFingerprintEntry(OmniFingerprintEntryKind kind, string key, string hash)
        {
            Kind = kind;
            Key = key;
            Hash = hash;
        }

        public bool Equals(OmniFingerprintEntry other)
        {
            return Kind == other.Kind &&
                string.Equals(Key, other.Key, StringComparison.Ordinal) &&
                string.Equals(Hash, other.Hash, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is OmniFingerprintEntry other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind;
                hash = hash * 397 ^ (Key == null ? 0 : StringComparer.Ordinal.GetHashCode(Key));
                hash = hash * 397 ^ (Hash == null ? 0 : StringComparer.Ordinal.GetHashCode(Hash));
                return hash;
            }
        }

        internal char KindLetter
        {
            get
            {
                switch (Kind)
                {
                    case OmniFingerprintEntryKind.Attribute: return 'A';
                    case OmniFingerprintEntryKind.Engine: return 'E';
                    case OmniFingerprintEntryKind.File: return 'F';
                    default: return 'U';
                }
            }
        }

        internal string ToLine()
        {
            return Kind == OmniFingerprintEntryKind.File
                ? "F\t" + Key + "\t" + Hash
                : KindLetter + "\t" + Key;
        }
    }

    /// <summary>
    /// 行の集合から作る指紋です。行は重複を除いて (種類, 鍵) の Ordinal 順に並べるので、集めた順序に依りません。
    /// 文化依存の比較や <see cref="Environment.NewLine"/> を使わないのは、同じ入力が機械によらず同じ値になるためです。
    /// </summary>
    public sealed class OmniFingerprint
    {
        public string Value { get; private set; }
        public string Role { get; private set; }
        public string Kind { get; private set; }
        public IReadOnlyList<OmniFingerprintEntry> Entries { get; private set; }

        private OmniFingerprint()
        {
        }

        public static bool TryCompose(string role, string kind, IEnumerable<OmniFingerprintEntry> entries,
            out OmniFingerprint fingerprint, out string error)
        {
            fingerprint = null;
            error = null;
            if (!IsLineSafe(role) || !IsLineSafe(kind))
            {
                error = OmniL10n.Tr("Fingerprint entry is malformed: {0}", "role=" + role + " kind=" + kind);
                return false;
            }

            var unique = new List<OmniFingerprintEntry>();
            var seen = new HashSet<OmniFingerprintEntry>();
            var fileHashes = new Dictionary<string, string>(StringComparer.Ordinal);
            if (entries != null)
            {
                foreach (OmniFingerprintEntry entry in entries)
                {
                    if (!TryValidate(entry, out error)) return false;
                    if (entry.Kind == OmniFingerprintEntryKind.File)
                    {
                        if (fileHashes.TryGetValue(entry.Key, out string known))
                        {
                            if (!string.Equals(known, entry.Hash, StringComparison.Ordinal))
                            {
                                // 同じ鍵が別の本文を指すのは、鍵の作り方か読み取りの食い違いなので指紋にしません。
                                error = OmniL10n.Tr("Fingerprint key has two different hashes: {0}", entry.Key);
                                return false;
                            }
                            continue;
                        }
                        fileHashes.Add(entry.Key, entry.Hash);
                    }

                    if (seen.Add(entry)) unique.Add(entry);
                }
            }

            unique.Sort(CompareEntries);

            var builder = new StringBuilder();
            builder.Append(OmniFingerprintText.Algorithm).Append('\n');
            builder.Append("role=").Append(role).Append('\n');
            builder.Append("kind=").Append(kind).Append('\n');
            for (int i = 0; i < unique.Count; i++)
                builder.Append(unique[i].ToLine()).Append('\n');

            fingerprint = new OmniFingerprint
            {
                Value = OmniFingerprintText.HashUtf8(builder.ToString()),
                Role = role,
                Kind = kind,
                Entries = unique.AsReadOnly(),
            };
            return true;
        }

        private static int CompareEntries(OmniFingerprintEntry a, OmniFingerprintEntry b)
        {
            int kind = a.KindLetter.CompareTo(b.KindLetter);
            return kind != 0 ? kind : string.CompareOrdinal(a.Key, b.Key);
        }

        private static bool TryValidate(OmniFingerprintEntry entry, out string error)
        {
            error = null;
            if (!IsLineSafe(entry.Key) || entry.Key.IndexOf('\t') >= 0)
            {
                error = OmniL10n.Tr("Fingerprint entry is malformed: {0}", entry.Kind + " " + entry.Key);
                return false;
            }

            switch (entry.Kind)
            {
                case OmniFingerprintEntryKind.File:
                    if (!OmniFingerprintText.IsHash(entry.Hash))
                    {
                        error = OmniL10n.Tr("Fingerprint entry is malformed: {0}", entry.Key);
                        return false;
                    }
                    return true;
                case OmniFingerprintEntryKind.Attribute:
                    if (entry.Key.IndexOf('=') <= 0)
                    {
                        error = OmniL10n.Tr("Fingerprint entry is malformed: {0}", entry.Key);
                        return false;
                    }
                    break;
                case OmniFingerprintEntryKind.Engine:
                case OmniFingerprintEntryKind.Unresolved:
                    break;
                default:
                    error = OmniL10n.Tr("Fingerprint entry is malformed: {0}", entry.Kind);
                    return false;
            }

            if (!string.IsNullOrEmpty(entry.Hash))
            {
                error = OmniL10n.Tr("Fingerprint entry is malformed: {0}", entry.Key);
                return false;
            }
            return true;
        }

        private static bool IsLineSafe(string value)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf('\n') < 0 && value.IndexOf('\r') < 0;
        }
    }

    /// <summary>
    /// 資産パスを、機械や配置によらない指紋の鍵にします。
    /// パッケージは <c>@hash</c> の無い論理パス、本体は <c>omni:</c>、生成物は <c>Assets/Radial/</c> のまま、
    /// それ以外の <c>Assets/</c> は基準のフォルダからの相対（<c>asset:</c>）です。小文字化はしません。
    /// </summary>
    public static class OmniLogicalKey
    {
        public const string OmniPrefix = "omni:";
        public const string AssetPrefix = "asset:";
        public const string GeneratedPrefix = "Assets/Radial/";

        /// <summary>
        /// 利用者の <c>Assets/</c> のファイルの鍵の接頭辞です。自作 Shader の確認済みの表は、同じプロジェクトの中で
        /// 共有するものなので、プロジェクト相対のパスをそのまま鍵にします（標準の Shader の指紋では使いません）。
        /// </summary>
        public const string ProjectPrefix = "project:";

        public static bool TryFromAssetPath(string assetPath, string assetRelativeBase, out string key, out string error)
        {
            return TryFromAssetPath(assetPath, assetRelativeBase, false, out key, out error);
        }

        /// <param name="allowProjectAssets">
        /// true のとき、基準が無い <c>Assets/</c> のパスを <see cref="ProjectPrefix"/> 付きの鍵にします。
        /// </param>
        public static bool TryFromAssetPath(string assetPath, string assetRelativeBase, bool allowProjectAssets,
            out string key, out string error)
        {
            key = null;
            if (!TryCollapse(assetPath, out string path, out error)) return false;

            // 配布では本体が Packages の下にあるので、Packages より先に見ます。
            string root = OmniProductPaths.Root.TrimEnd('/') + "/";
            if (path.StartsWith(root, StringComparison.Ordinal) && path.Length > root.Length)
            {
                key = OmniPrefix + path.Substring(root.Length);
                return true;
            }

            if (path.StartsWith("Packages/", StringComparison.Ordinal) ||
                path.StartsWith(GeneratedPrefix, StringComparison.Ordinal))
            {
                key = path;
                return true;
            }

            if (allowProjectAssets && path.StartsWith("Assets/", StringComparison.Ordinal))
            {
                key = ProjectPrefix + path;
                return true;
            }

            if (path.StartsWith("Assets/", StringComparison.Ordinal) && !string.IsNullOrEmpty(assetRelativeBase))
            {
                if (!TryCollapse(assetRelativeBase, out string baseDir, out error)) return false;
                string prefix = baseDir.TrimEnd('/') + "/";
                if (path.StartsWith(prefix, StringComparison.Ordinal) && path.Length > prefix.Length)
                {
                    key = AssetPrefix + path.Substring(prefix.Length);
                    return true;
                }

                error = OmniL10n.Tr("Path has no portable fingerprint key: {0}", assetPath);
                return false;
            }

            error = OmniL10n.Tr("Path has no portable fingerprint key: {0}", assetPath);
            return false;
        }

        private static bool TryCollapse(string path, out string collapsed, out string error)
        {
            collapsed = null;
            error = null;
            if (string.IsNullOrEmpty(path))
            {
                error = OmniL10n.Tr("Fingerprint input path is empty.");
                return false;
            }

            string p = path.Replace('\\', '/');
            if (p.StartsWith("/", StringComparison.Ordinal) || p.IndexOf(':') >= 0)
            {
                error = OmniL10n.Tr("Path has no portable fingerprint key: {0}", path);
                return false;
            }

            var parts = new List<string>();
            foreach (string segment in p.Split('/'))
            {
                if (segment.Length == 0 || segment == ".") continue;
                if (segment == "..")
                {
                    if (parts.Count == 0)
                    {
                        error = OmniL10n.Tr("Path has no portable fingerprint key: {0}", path);
                        return false;
                    }
                    parts.RemoveAt(parts.Count - 1);
                    continue;
                }
                parts.Add(segment);
            }

            if (parts.Count == 0)
            {
                error = OmniL10n.Tr("Fingerprint input path is empty.");
                return false;
            }

            collapsed = string.Join("/", parts);
            return true;
        }
    }
}
