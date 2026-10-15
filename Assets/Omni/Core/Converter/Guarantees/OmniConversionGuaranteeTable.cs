using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Omni.Converter.Guarantees
{
    /// <summary>
    /// 変換保証表（<c>OmniConversionGuarantees.json</c>）です。検証した Unity と元・出力・約束の版の指紋の組を行に持ちます。
    /// 本体の根からの相対パスで持ち、File IO で読みます（Resources には置きません）。表が1か所でも壊れていれば全体を使わず、
    /// どの項目も保証済みにしません（Fail Closed）。
    /// </summary>
    public sealed class OmniConversionGuaranteeTable
    {
        public const string Schema = "omni-conversion-guarantees/1";
        public const string RelativePath = "Converter/Guarantees/OmniConversionGuarantees.json";

        public sealed class Row
        {
            public OmniConversionFamily Family;
            public string Item, Rule, Contract, Source, Output, Unity, RunId;
            public IReadOnlyList<string> Outputs, Packages;
        }

        public sealed class Exclusion
        {
            public OmniConversionFamily Family;
            public string Item, Rule, Reason, RunId;
        }

        public sealed class FileEntry
        {
            public OmniConversionFamily Family;
            public string Key, Hash;
        }

        // JsonUtility で読むための写し。列挙は名前の文字列で持ち、数値や大文字小文字の違いを受け付けないように自分で照合する。
        [Serializable]
        private sealed class TableData
        {
            public string schema;
            public string fingerprint;
            public List<RowData> rows;
            public List<ExclusionData> exclusions;
            public List<FileData> files;
        }

        [Serializable]
        private sealed class RowData
        {
            public string family, item, rule, contract, source, output;
            public List<string> outputs;
            public string unity;
            public List<string> packages;
            public string runId;
        }

        [Serializable]
        private sealed class ExclusionData
        {
            public string family, item, rule, reason, runId;
        }

        [Serializable]
        private sealed class FileData
        {
            public string family, key, hash;
        }

        private static readonly Regex s_Hash = new Regex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);
        private static readonly Regex s_RunId = new Regex("^[0-9]{8}-[0-9]{6}$", RegexOptions.CultureInvariant);
        private static readonly Regex s_Unity = new Regex("^[0-9]+\\.[0-9]+\\.[0-9]+[abfp][0-9]+$", RegexOptions.CultureInvariant);

        // 個人のフォルダを示す形。配布物の .cs は配布ビルダーが個人名やフォルダの文字列を検査するので、その一覧はここに書けない。
        // ドライブ文字で始まる絶対パス、UNC、ホームの形で見分け、書き込み時は実行中の環境の名前とパスも見る。
        private static readonly Regex s_PersonalPath = new Regex(
            "(?<![A-Za-z])[A-Za-z]:[\\\\/]|\\\\\\\\|/Users/|\\\\Users\\\\|/home/",
            RegexOptions.CultureInvariant);

        private static readonly string[] s_KeyPrefixes = { "Packages/", "omni:", "asset:", "Assets/Radial/" };

        private static readonly object s_CacheLock = new object();
        private static OmniConversionGuaranteeTable s_Shipped;
        private static string s_ShippedPath;
        private static long s_ShippedLength = -1;
        private static DateTime s_ShippedWriteTimeUtc;
        private static Dictionary<string, OmniConversionFamily> s_ShippedRules;

        private readonly List<Row> m_Rows;
        private readonly List<Exclusion> m_Exclusions;
        private readonly List<FileEntry> m_Files;
        private readonly Dictionary<string, OmniConversionFamily> m_KnownRules;
        private readonly Dictionary<OmniConversionFamily, Dictionary<string, string>> m_FilesByFamily;

        private OmniConversionGuaranteeTable(bool isValid, string error, List<Row> rows, List<Exclusion> exclusions,
            List<FileEntry> files, Dictionary<string, OmniConversionFamily> knownRules)
        {
            IsValid = isValid;
            Error = error;
            m_Rows = rows;
            m_Exclusions = exclusions;
            m_Files = files;
            m_KnownRules = knownRules;
            m_FilesByFamily = new Dictionary<OmniConversionFamily, Dictionary<string, string>>();
            foreach (FileEntry file in files)
            {
                if (!m_FilesByFamily.TryGetValue(file.Family, out Dictionary<string, string> map))
                {
                    map = new Dictionary<string, string>(StringComparer.Ordinal);
                    m_FilesByFamily.Add(file.Family, map);
                }
                map[file.Key] = file.Hash;
            }
        }

        public bool IsValid { get; }

        /// <summary>無効な理由です。有効なら null です。</summary>
        public string Error { get; }

        public IReadOnlyList<Row> Rows => m_Rows;
        public IReadOnlyList<Exclusion> Exclusions => m_Exclusions;
        public IReadOnlyList<FileEntry> Files => m_Files;

        /// <summary>
        /// 同梱の表を読みます。ファイルの（長さ, 更新時刻）と登録済みの規約が前回と同じなら、前回の結果を返します。
        /// 読めない・壊れているときも null にせず、無効な表を返します。
        /// </summary>
        public static OmniConversionGuaranteeTable LoadShipped()
        {
            string fullPath = OmniProductPaths.CombineAbsolute(RelativePath);
            Dictionary<string, OmniConversionFamily> rules = RegisteredRules();
            long length = -1;
            DateTime writeTimeUtc = default;
            try
            {
                var info = new FileInfo(fullPath);
                if (info.Exists)
                {
                    length = info.Length;
                    writeTimeUtc = info.LastWriteTimeUtc;
                }
            }
            catch (Exception exception)
            {
                return Invalid("Cannot stat " + RelativePath + ": " + exception.Message);
            }

            lock (s_CacheLock)
            {
                if (s_Shipped != null &&
                    string.Equals(s_ShippedPath, fullPath, StringComparison.Ordinal) &&
                    s_ShippedLength == length &&
                    s_ShippedWriteTimeUtc == writeTimeUtc &&
                    SameRules(s_ShippedRules, rules))
                {
                    return s_Shipped;
                }
            }

            OmniConversionGuaranteeTable table = Load(fullPath, rules);
            lock (s_CacheLock)
            {
                s_Shipped = table;
                s_ShippedPath = fullPath;
                s_ShippedLength = length;
                s_ShippedWriteTimeUtc = writeTimeUtc;
                s_ShippedRules = rules;
            }
            return table;
        }

        /// <summary>指定のファイルを読みます。無い・読めないときは無効な表を返します。</summary>
        internal static OmniConversionGuaranteeTable Load(string fullPath, IReadOnlyDictionary<string, OmniConversionFamily> knownRules)
        {
            if (!File.Exists(fullPath))
            {
                return Invalid("Missing " + Path.GetFileName(fullPath));
            }
            string json;
            try
            {
                json = File.ReadAllText(fullPath, Encoding.UTF8);
            }
            catch (Exception exception)
            {
                return Invalid("Cannot read " + Path.GetFileName(fullPath) + ": " + exception.Message);
            }
            return Parse(json, knownRules);
        }

        public bool TryFindRow(OmniConversionFamily f, string item, string rule, string contract, string source, out Row row)
        {
            foreach (Row candidate in m_Rows)
            {
                if (candidate.Family == f &&
                    string.Equals(candidate.Item, item, StringComparison.Ordinal) &&
                    string.Equals(candidate.Rule, rule, StringComparison.Ordinal) &&
                    string.Equals(candidate.Contract, contract, StringComparison.Ordinal) &&
                    string.Equals(candidate.Source, source, StringComparison.Ordinal))
                {
                    row = candidate;
                    return true;
                }
            }
            row = null;
            return false;
        }

        public bool HasRowIgnoringContract(OmniConversionFamily f, string item, string rule, string source)
        {
            foreach (Row candidate in m_Rows)
            {
                if (candidate.Family == f &&
                    string.Equals(candidate.Item, item, StringComparison.Ordinal) &&
                    string.Equals(candidate.Rule, rule, StringComparison.Ordinal) &&
                    string.Equals(candidate.Source, source, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        public bool TryGetExclusion(OmniConversionFamily f, string item, string rule, out string reason)
        {
            foreach (Exclusion exclusion in m_Exclusions)
            {
                if (exclusion.Family == f &&
                    string.Equals(exclusion.Item, item, StringComparison.Ordinal) &&
                    string.Equals(exclusion.Rule, rule, StringComparison.Ordinal))
                {
                    reason = exclusion.Reason;
                    return true;
                }
            }
            reason = null;
            return false;
        }

        /// <summary>系統の「違うファイル」の比較に使う、鍵 → 指紋です。</summary>
        public IReadOnlyDictionary<string, string> FilesFor(OmniConversionFamily f)
        {
            return m_FilesByFamily.TryGetValue(f, out Dictionary<string, string> map)
                ? map
                : new Dictionary<string, string>(StringComparer.Ordinal);
        }

        /// <summary>系統の行が検証された Unity の版です。行が無ければ null、版が複数あれば Ordinal 順に「, 」でつなぎます。</summary>
        public string VerifiedUnityFor(OmniConversionFamily f)
        {
            var versions = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Row row in m_Rows)
            {
                if (row.Family == f)
                {
                    versions.Add(row.Unity);
                }
            }
            return versions.Count == 0 ? null : string.Join(", ", versions);
        }

        internal static OmniConversionGuaranteeTable Invalid(string error)
        {
            return new OmniConversionGuaranteeTable(false, string.IsNullOrEmpty(error) ? "Invalid table" : error,
                new List<Row>(), new List<Exclusion>(), new List<FileEntry>(),
                new Dictionary<string, OmniConversionFamily>(StringComparer.Ordinal));
        }

        internal static OmniConversionGuaranteeTable Parse(string json, IReadOnlyDictionary<string, OmniConversionFamily> knownRules)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return Invalid("Empty table");
            }
            TableData data;
            try
            {
                data = JsonUtility.FromJson<TableData>(json);
            }
            catch (Exception exception)
            {
                return Invalid("JSON: " + exception.Message);
            }
            if (data == null)
            {
                return Invalid("JSON: not an object");
            }
            if (!string.Equals(data.schema, Schema, StringComparison.Ordinal))
            {
                return Invalid("Unknown schema '" + data.schema + "'");
            }
            if (!string.Equals(data.fingerprint, OmniFingerprintText.Algorithm, StringComparison.Ordinal))
            {
                return Invalid("Unknown fingerprint '" + data.fingerprint + "'");
            }

            var rows = new List<Row>();
            if (data.rows != null)
            {
                for (int index = 0; index < data.rows.Count; index++)
                {
                    RowData source = data.rows[index];
                    if (source == null || !TryParseFamily(source.family, out OmniConversionFamily family))
                    {
                        return Invalid("rows[" + index + "].family is unknown");
                    }
                    rows.Add(new Row
                    {
                        Family = family,
                        Item = source.item,
                        Rule = source.rule,
                        Contract = source.contract,
                        Source = source.source,
                        Output = source.output,
                        Unity = source.unity,
                        RunId = source.runId,
                        Outputs = source.outputs ?? new List<string>(),
                        Packages = source.packages ?? new List<string>(),
                    });
                }
            }

            var exclusions = new List<Exclusion>();
            if (data.exclusions != null)
            {
                for (int index = 0; index < data.exclusions.Count; index++)
                {
                    ExclusionData source = data.exclusions[index];
                    if (source == null || !TryParseFamily(source.family, out OmniConversionFamily family))
                    {
                        return Invalid("exclusions[" + index + "].family is unknown");
                    }
                    exclusions.Add(new Exclusion
                    {
                        Family = family,
                        Item = source.item,
                        Rule = source.rule,
                        Reason = source.reason,
                        RunId = source.runId,
                    });
                }
            }

            var files = new List<FileEntry>();
            if (data.files != null)
            {
                for (int index = 0; index < data.files.Count; index++)
                {
                    FileData source = data.files[index];
                    if (source == null || !TryParseFamily(source.family, out OmniConversionFamily family))
                    {
                        return Invalid("files[" + index + "].family is unknown");
                    }
                    files.Add(new FileEntry { Family = family, Key = source.key, Hash = source.hash });
                }
            }

            return Create(rows, exclusions, files, knownRules);
        }

        /// <summary>
        /// 行・除外・files から表を作ります。Parse と同じ検査を通し、1か所でも外れたら無効な表を返します。
        /// 入力は写して持つので、後から呼び出し側の物を変えても表は変わりません。
        /// </summary>
        internal static OmniConversionGuaranteeTable Create(IEnumerable<Row> rows, IEnumerable<Exclusion> exclusions,
            IEnumerable<FileEntry> files, IReadOnlyDictionary<string, OmniConversionFamily> knownRules)
        {
            var rules = new Dictionary<string, OmniConversionFamily>(StringComparer.Ordinal);
            if (knownRules != null)
            {
                foreach (KeyValuePair<string, OmniConversionFamily> pair in knownRules)
                {
                    rules[pair.Key] = pair.Value;
                }
            }

            var rowCopies = new List<Row>();
            var rowKeys = new HashSet<string>(StringComparer.Ordinal);
            int rowIndex = 0;
            foreach (Row row in rows ?? Array.Empty<Row>())
            {
                string where = "rows[" + rowIndex++ + "]";
                if (row == null)
                {
                    return Invalid(where + " is null");
                }
                var copy = new Row
                {
                    Family = row.Family,
                    Item = row.Item,
                    Rule = row.Rule,
                    Contract = row.Contract,
                    Source = row.Source,
                    Output = row.Output,
                    Unity = row.Unity,
                    RunId = row.RunId,
                    Outputs = SortedCopy(row.Outputs),
                    Packages = SortedCopy(row.Packages),
                };
                string error = CheckFamilyItemRule(where, copy.Family, copy.Item, copy.Rule, rules) ??
                    CheckHash(where + ".contract", copy.Contract) ??
                    CheckHash(where + ".source", copy.Source) ??
                    CheckHash(where + ".output", copy.Output) ??
                    CheckPattern(where + ".unity", copy.Unity, s_Unity) ??
                    CheckPattern(where + ".runId", copy.RunId, s_RunId) ??
                    CheckStrings(where + ".outputs", copy.Outputs) ??
                    CheckStrings(where + ".packages", copy.Packages);
                if (error != null)
                {
                    return Invalid(error);
                }
                if (!rowKeys.Add(Join(copy.Family.ToString(), copy.Item, copy.Rule, copy.Contract, copy.Source)))
                {
                    return Invalid(where + " duplicates (family, item, rule, contract, source)");
                }
                rowCopies.Add(copy);
            }

            var exclusionCopies = new List<Exclusion>();
            var exclusionKeys = new HashSet<string>(StringComparer.Ordinal);
            int exclusionIndex = 0;
            foreach (Exclusion exclusion in exclusions ?? Array.Empty<Exclusion>())
            {
                string where = "exclusions[" + exclusionIndex++ + "]";
                if (exclusion == null)
                {
                    return Invalid(where + " is null");
                }
                var copy = new Exclusion
                {
                    Family = exclusion.Family,
                    Item = exclusion.Item,
                    Rule = exclusion.Rule,
                    Reason = exclusion.Reason,
                    RunId = exclusion.RunId,
                };
                string error = CheckFamilyItemRule(where, copy.Family, copy.Item, copy.Rule, rules) ??
                    CheckText(where + ".reason", copy.Reason) ??
                    CheckPattern(where + ".runId", copy.RunId, s_RunId);
                if (error != null)
                {
                    return Invalid(error);
                }
                // 同じ項目に理由が2つあると、どちらで除外したかが決まらない。
                if (!exclusionKeys.Add(Join(copy.Family.ToString(), copy.Item, copy.Rule)))
                {
                    return Invalid(where + " duplicates (family, item, rule)");
                }
                exclusionCopies.Add(copy);
            }

            var fileCopies = new List<FileEntry>();
            var fileKeys = new HashSet<string>(StringComparer.Ordinal);
            int fileIndex = 0;
            foreach (FileEntry file in files ?? Array.Empty<FileEntry>())
            {
                string where = "files[" + fileIndex++ + "]";
                if (file == null)
                {
                    return Invalid(where + " is null");
                }
                var copy = new FileEntry { Family = file.Family, Key = file.Key, Hash = file.Hash };
                string error = CheckFamily(where, copy.Family) ??
                    CheckKey(where + ".key", copy.Key) ??
                    CheckHash(where + ".hash", copy.Hash);
                if (error != null)
                {
                    return Invalid(error);
                }
                if (!fileKeys.Add(Join(copy.Family.ToString(), copy.Key)))
                {
                    return Invalid(where + " duplicates (family, key)");
                }
                fileCopies.Add(copy);
            }

            rowCopies.Sort(CompareRows);
            exclusionCopies.Sort(CompareExclusions);
            fileCopies.Sort(CompareFiles);
            return new OmniConversionGuaranteeTable(true, null, rowCopies, exclusionCopies, fileCopies, rules);
        }

        /// <summary>表を JSON にします。LF・BOM なし（呼び出し側で書く）・Ordinal 順で、同じ中身なら同じ文字列になります。</summary>
        internal static string Serialize(OmniConversionGuaranteeTable table)
        {
            if (table == null || !table.IsValid)
            {
                throw new ArgumentException("Cannot serialize an invalid table: " + table?.Error, nameof(table));
            }
            var builder = new StringBuilder();
            builder.Append("{\n");
            builder.Append("  \"schema\": ").Append(Quote(Schema)).Append(",\n");
            builder.Append("  \"fingerprint\": ").Append(Quote(OmniFingerprintText.Algorithm)).Append(",\n");

            builder.Append("  \"rows\": [");
            for (int index = 0; index < table.m_Rows.Count; index++)
            {
                Row row = table.m_Rows[index];
                builder.Append(index == 0 ? "\n" : ",\n");
                builder.Append("    {\"family\": ").Append(Quote(row.Family.ToString()))
                    .Append(", \"item\": ").Append(Quote(row.Item))
                    .Append(", \"rule\": ").Append(Quote(row.Rule))
                    .Append(", \"contract\": ").Append(Quote(row.Contract))
                    .Append(", \"source\": ").Append(Quote(row.Source))
                    .Append(", \"output\": ").Append(Quote(row.Output))
                    .Append(", \"outputs\": ").Append(QuoteArray(row.Outputs))
                    .Append(", \"unity\": ").Append(Quote(row.Unity))
                    .Append(", \"packages\": ").Append(QuoteArray(row.Packages))
                    .Append(", \"runId\": ").Append(Quote(row.RunId))
                    .Append('}');
            }
            builder.Append(table.m_Rows.Count == 0 ? "],\n" : "\n  ],\n");

            builder.Append("  \"exclusions\": [");
            for (int index = 0; index < table.m_Exclusions.Count; index++)
            {
                Exclusion exclusion = table.m_Exclusions[index];
                builder.Append(index == 0 ? "\n" : ",\n");
                builder.Append("    {\"family\": ").Append(Quote(exclusion.Family.ToString()))
                    .Append(", \"item\": ").Append(Quote(exclusion.Item))
                    .Append(", \"rule\": ").Append(Quote(exclusion.Rule))
                    .Append(", \"reason\": ").Append(Quote(exclusion.Reason))
                    .Append(", \"runId\": ").Append(Quote(exclusion.RunId))
                    .Append('}');
            }
            builder.Append(table.m_Exclusions.Count == 0 ? "],\n" : "\n  ],\n");

            builder.Append("  \"files\": [");
            for (int index = 0; index < table.m_Files.Count; index++)
            {
                FileEntry file = table.m_Files[index];
                builder.Append(index == 0 ? "\n" : ",\n");
                builder.Append("    {\"family\": ").Append(Quote(file.Family.ToString()))
                    .Append(", \"key\": ").Append(Quote(file.Key))
                    .Append(", \"hash\": ").Append(Quote(file.Hash))
                    .Append('}');
            }
            builder.Append(table.m_Files.Count == 0 ? "]\n" : "\n  ]\n");
            builder.Append("}\n");
            return builder.ToString();
        }

        /// <summary>
        /// 表を書きます。一時ファイルへ書き、読み直して同じ検査と同じ文字列になることを確かめ、個人のパスの印が無いことを確かめてから置き換えます。
        /// 途中で失敗したら元のファイルは変えません。
        /// </summary>
        internal static bool TryWrite(string fullPath, OmniConversionGuaranteeTable table, out string error)
        {
            if (table == null || !table.IsValid)
            {
                error = "Invalid table: " + (table == null ? "null" : table.Error);
                return false;
            }
            if (string.IsNullOrEmpty(fullPath))
            {
                error = "Empty path";
                return false;
            }

            string text = Serialize(table);
            string marker = FindWriterMarker(text);
            if (marker != null)
            {
                error = "Personal path or name in table: '" + marker + "'";
                return false;
            }

            string temporary = fullPath + ".tmp";
            try
            {
                string directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                File.WriteAllBytes(temporary, new UTF8Encoding(false).GetBytes(text));

                string reread = File.ReadAllText(temporary, Encoding.UTF8);
                OmniConversionGuaranteeTable reparsed = Parse(reread, table.m_KnownRules);
                if (!reparsed.IsValid)
                {
                    error = "Re-read table is invalid: " + reparsed.Error;
                    File.Delete(temporary);
                    return false;
                }
                if (!string.Equals(Serialize(reparsed), text, StringComparison.Ordinal))
                {
                    error = "Re-read table differs from the written table";
                    File.Delete(temporary);
                    return false;
                }

                if (File.Exists(fullPath))
                {
                    File.Replace(temporary, fullPath, null);
                }
                else
                {
                    File.Move(temporary, fullPath);
                }
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                try
                {
                    if (File.Exists(temporary))
                    {
                        File.Delete(temporary);
                    }
                }
                catch (Exception)
                {
                    // 一時ファイルが消せなくても、元の表は変えていない。失敗は上の error で返す。
                }
                return false;
            }

            lock (s_CacheLock)
            {
                s_Shipped = null;
            }
            error = null;
            return true;
        }

        private static Dictionary<string, OmniConversionFamily> RegisteredRules()
        {
            var rules = new Dictionary<string, OmniConversionFamily>(StringComparer.Ordinal);
            foreach (OmniConversionRule rule in OmniConversionRuleRegistry.All)
            {
                rules[rule.Id] = rule.Family;
            }
            return rules;
        }

        private static bool SameRules(Dictionary<string, OmniConversionFamily> a, Dictionary<string, OmniConversionFamily> b)
        {
            if (a == null || b == null || a.Count != b.Count)
            {
                return false;
            }
            foreach (KeyValuePair<string, OmniConversionFamily> pair in a)
            {
                if (!b.TryGetValue(pair.Key, out OmniConversionFamily family) || family != pair.Value)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool TryParseFamily(string text, out OmniConversionFamily family)
        {
            // Enum.TryParse は数値や大文字小文字の違いも通すので、名前の完全一致だけを受け付ける。
            foreach (OmniConversionFamily candidate in (OmniConversionFamily[])Enum.GetValues(typeof(OmniConversionFamily)))
            {
                if (string.Equals(candidate.ToString(), text, StringComparison.Ordinal))
                {
                    family = candidate;
                    return true;
                }
            }
            family = default;
            return false;
        }

        private static string CheckFamily(string where, OmniConversionFamily family)
        {
            return Enum.IsDefined(typeof(OmniConversionFamily), family) ? null : where + ".family is unknown";
        }

        private static string CheckFamilyItemRule(string where, OmniConversionFamily family, string item, string rule,
            Dictionary<string, OmniConversionFamily> rules)
        {
            string error = CheckFamily(where, family) ?? CheckText(where + ".item", item);
            if (error != null)
            {
                return error;
            }
            if (string.IsNullOrEmpty(rule) || !rules.TryGetValue(rule, out OmniConversionFamily ruleFamily))
            {
                return where + ".rule '" + rule + "' is not registered";
            }
            if (ruleFamily != family)
            {
                return where + ".rule '" + rule + "' belongs to " + ruleFamily + ", not " + family;
            }
            return null;
        }

        private static string CheckHash(string where, string value)
        {
            return value != null && s_Hash.IsMatch(value) ? null : where + " is not a 64-digit lowercase hex";
        }

        private static string CheckPattern(string where, string value, Regex pattern)
        {
            return value != null && pattern.IsMatch(value) ? null : where + " '" + value + "' has an invalid format";
        }

        private static string CheckKey(string where, string key)
        {
            string error = CheckText(where, key);
            if (error != null)
            {
                return error;
            }
            foreach (string prefix in s_KeyPrefixes)
            {
                if (key.Length > prefix.Length && key.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return null;
                }
            }
            return where + " '" + key + "' has an unknown prefix";
        }

        private static string CheckStrings(string where, IReadOnlyList<string> values)
        {
            for (int index = 0; index < values.Count; index++)
            {
                string error = CheckText(where + "[" + index + "]", values[index]);
                if (error != null)
                {
                    return error;
                }
            }
            return null;
        }

        private static string CheckText(string where, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return where + " is empty";
            }
            Match match = s_PersonalPath.Match(value);
            return match.Success ? where + " contains a personal path ('" + match.Value + "')" : null;
        }

        // 書く側だけが見る印。読む側（利用者の環境）で使うと、利用者の名前が "Lit" などの語と重なったときに同梱の表が無効になる。
        private static string FindWriterMarker(string text)
        {
            Match match = s_PersonalPath.Match(text);
            if (match.Success)
            {
                return match.Value;
            }
            var markers = new List<string>();
            try
            {
                markers.Add(Environment.UserName);
                markers.Add(Directory.GetParent(Application.dataPath)?.FullName);
                markers.Add(OmniProductPaths.AbsoluteRoot);
                markers.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            }
            catch (Exception exception)
            {
                return "environment unavailable: " + exception.Message;
            }
            foreach (string marker in markers)
            {
                if (string.IsNullOrEmpty(marker))
                {
                    continue;
                }
                foreach (string form in new[] { marker, marker.Replace('\\', '/'), marker.Replace('/', '\\') })
                {
                    if (text.IndexOf(form, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return form;
                    }
                }
            }
            return null;
        }

        private static List<string> SortedCopy(IReadOnlyList<string> values)
        {
            var copy = new List<string>();
            if (values != null)
            {
                copy.AddRange(values);
            }
            copy.Sort(StringComparer.Ordinal);
            return copy;
        }

        private static int CompareRows(Row a, Row b)
        {
            int result = string.CompareOrdinal(a.Family.ToString(), b.Family.ToString());
            if (result == 0) result = string.CompareOrdinal(a.Item, b.Item);
            if (result == 0) result = string.CompareOrdinal(a.Rule, b.Rule);
            if (result == 0) result = string.CompareOrdinal(a.Contract, b.Contract);
            if (result == 0) result = string.CompareOrdinal(a.Source, b.Source);
            return result;
        }

        private static int CompareExclusions(Exclusion a, Exclusion b)
        {
            int result = string.CompareOrdinal(a.Family.ToString(), b.Family.ToString());
            if (result == 0) result = string.CompareOrdinal(a.Item, b.Item);
            if (result == 0) result = string.CompareOrdinal(a.Rule, b.Rule);
            return result;
        }

        private static int CompareFiles(FileEntry a, FileEntry b)
        {
            int result = string.CompareOrdinal(a.Family.ToString(), b.Family.ToString());
            if (result == 0) result = string.CompareOrdinal(a.Key, b.Key);
            return result;
        }

        private static string Join(params string[] parts)
        {
            return string.Join("\u0001", parts);
        }

        private static string QuoteArray(IReadOnlyList<string> values)
        {
            if (values.Count == 0)
            {
                return "[]";
            }
            var builder = new StringBuilder("[");
            for (int index = 0; index < values.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append(", ");
                }
                builder.Append(Quote(values[index]));
            }
            return builder.Append(']').ToString();
        }

        private static string Quote(string value)
        {
            var builder = new StringBuilder(value.Length + 2);
            builder.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(c);
                        }
                        break;
                }
            }
            return builder.Append('"').ToString();
        }
    }
}
